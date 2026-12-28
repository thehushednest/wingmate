import Foundation
import WingmateCore

/// What the voice app needs from a model.
protocol Mind: AnyObject {
    var busy: Bool { get }
    func warmUp()
    func ask(_ text: String)
    func interrupt()
    /// Changes the model and keeps the conversation.
    func use(_ m: String)
    func quit()
}
extension Brain: Mind {}
func makeMind(_ c: VoiceConfig, onEvent: @escaping (Brain.Event) -> Void) -> Mind {
    let p = c.pick
    switch p.engine {
    case .claude: return Brain(model: p.model, onEvent: onEvent)
    case .codex: return CodexBrain(model: p.model, onEvent: onEvent)
    case .qwen, .gemini: return AcpBrain(p.engine, model: p.model, onEvent: onEvent)
    case .own: return AnyBrain(c, onEvent: onEvent)
    default:
        // A program on this Mac needs no key, so the user's own is not sent to it.
        var l = c; l.api = p.engine.address; l.model = p.model; l.keyFile = nil; l.vision = false
        return AnyBrain(l, onEvent: onEvent)
    }
}

/// Runs `wingmate mcp` and calls its tools, just as an outside agent would.
final class Tools {
    private let proc = Process(), input = Pipe(), output = Pipe(), lock = NSLock()
    private var waiting: [Int: (Result<[String: Any], Error>) -> Void] = [:], n = 0, buf = Data(), last = 0
    init() throws {
        guard let me = Bundle.main.executablePath else { throw KError("cannot find my own path") }
        proc.executableURL = URL(fileURLWithPath: me); proc.arguments = ["mcp"]
        proc.environment = ProcessInfo.processInfo.environment.merging(["WINGMATE_CHILD": "1"]) { $1 }
        proc.standardInput = input; proc.standardOutput = output; proc.standardError = FileHandle.nullDevice
        output.fileHandleForReading.readabilityHandler = { [weak self] h in
            let d = h.availableData
            guard let self, !d.isEmpty else { h.readabilityHandler = nil; self?.fail(); return }
            self.lock.lock(); self.buf.append(d)
            var done: [() -> Void] = []
            while let i = self.buf.firstIndex(of: 10) {
                let line = self.buf[self.buf.startIndex..<i]; self.buf = Data(self.buf[(i + 1)...])
                guard let m = try? JSONSerialization.jsonObject(with: line) as? [String: Any], let id = m["id"] as? Int, let f = self.waiting.removeValue(forKey: id) else { continue }
                let r: Result<[String: Any], Error> = (m["result"] as? [String: Any]).map { .success($0) } ?? .failure(KError("tool error"))
                done.append { f(r) }
            }
            self.lock.unlock(); done.forEach { $0() }
        }
        try proc.run()
    }
    var alive: Bool { proc.isRunning }
    private func fail() {
        lock.lock(); let w = waiting; waiting = [:]; lock.unlock()
        w.values.forEach { $0(.failure(KError("Wingmate's tools stopped"))) }
    }
    private func write(_ o: [String: Any]) throws {
        try input.fileHandleForWriting.write(contentsOf: JSONSerialization.data(withJSONObject: o) + Data("\n".utf8))
    }
    func request(_ method: String, _ params: [String: Any], timeout: Double = 240) throws -> [String: Any] {
        let s = DispatchSemaphore(value: 0); var out: Result<[String: Any], Error> = .failure(KError("the tool took too long"))
        lock.lock(); n += 1; let id = n; last = id; waiting[id] = { out = $0; s.signal() }; lock.unlock()
        try write(["jsonrpc": "2.0", "id": id, "method": method, "params": params])
        if s.wait(timeout: .now() + timeout) == .timedOut { lock.lock(); waiting[id] = nil; lock.unlock() }
        return try out.get()
    }
    func cancel() { try? write(["jsonrpc": "2.0", "method": "notifications/cancelled", "params": ["requestId": last]]) }
    func quit() { output.fileHandleForReading.readabilityHandler = nil; try? input.fileHandleForWriting.close(); if proc.isRunning { proc.terminate() } }
}

/// Any model behind an OpenAI-style chat API: Ollama, LM Studio, llama.cpp, vLLM, or a hosted one.
final class AnyBrain: Mind {
    private var c: VoiceConfig; private let onEvent: (Brain.Event) -> Void, q = DispatchQueue(label: "wingmate.anybrain"), lock = NSLock()
    private var tools: Tools?, list: [[String: Any]] = [], talk: [[String: Any]] = [], call: URLSessionDataTask?
    private var _busy = false, _stop = false
    init(_ c: VoiceConfig, onEvent: @escaping (Brain.Event) -> Void) { self.c = c; self.onEvent = onEvent }
    private func sync<T>(_ f: () -> T) -> T { lock.lock(); defer { lock.unlock() }; return f() }
    var busy: Bool { sync { _busy } }
    private var stop: Bool { sync { _stop } }

    private func start() throws {
        if let t = tools, t.alive { return }
        let t = try Tools()
        _ = try t.request("initialize", ["protocolVersion": "2025-06-18"], timeout: 15)
        let all = try t.request("tools/list", [:], timeout: 15)["tools"] as? [[String: Any]] ?? []
        list = all.filter { c.vision || $0["name"] as? String != "screenshot" }.map {
            ["type": "function", "function": ["name": $0["name"]!, "description": $0["description"] ?? "", "parameters": $0["inputSchema"] ?? [:]]]
        }
        tools = t
        if talk.isEmpty { talk = [["role": "system", "content": Brain.direct + "\n\n" + guide + "\n\n" + Self.lesson]] }
    }
    /// Smaller models do much better with one worked example.
    static let lesson = """
    IMPORTANT: you know nothing about this Mac until a tool tells you. Before you answer anything about it, call a tool in this turn: \
    apps for what is running, look for what a window shows, act to do something. Never answer such a question from memory and never invent names. \
    Never claim something was done unless a tool result shows it. Always name the app. Example, to add an item in Reminders: \
    call act with {"app":"Reminders","steps":[{"do":"open","app":"Reminders"},{"do":"click","target":"New Reminder"},{"do":"type","text":"Beli susu"}]}. \
    If a label is not found, call look with {"app":"Reminders"} and use an id from the result. Keep answers short.
    """
    func warmUp() { q.async { do { try self.start() } catch { self.onEvent(.done("\(error)", failed: true)) } } }
    func use(_ m: String) { q.async { self.c.model = m } }
    func quit() { sync { _stop = true }; sync { call }?.cancel(); tools?.quit() }
    func interrupt() {
        guard busy else { return }
        sync { _stop = true }; sync { call }?.cancel(); tools?.cancel()
    }
    func ask(_ text: String) {
        sync { _busy = true; _stop = false }
        q.async { [self] in
            var answer = "", bad = false
            do { try start(); talk.append(["role": "user", "content": text]); answer = try turn() }
            catch { bad = true; answer = stop ? "stopped" : "\(error)"; repair() }
            sync { _busy = false }
            onEvent(.done(answer, failed: bad))
        }
    }
    /// A stopped turn may leave a call without its result, which the next request would trip over.
    private func repair() {
        while let r = talk.last?["role"] as? String, r != "user", r != "system" { talk.removeLast() }
        if talk.last?["role"] as? String == "user" { talk.append(["role": "assistant", "content": "(stopped)"]) }
    }
    /// Added to the request itself: as a message of its own it made Qwen send broken tool calls.
    static let nudge = "\n\n[Automatic check: nothing has been done yet, because no valid tool call arrived. Call the right tool in this very reply, without announcing it.]"
    static let claimWork = "Does the assistant say in this reply that it did, is doing or will now do something on the computer itself, such as opening, typing, clicking, saving, sending or playing? Describing what is on the screen, or what the user can do, does not count."
    static let claimAny = "Does the assistant say in this reply that it did, is doing or will now do something on the computer, or does it state anything about what is on or running on the computer?"
    /// Small models like to announce or even claim work without doing it. A separate short question judges the reply, since the model defends its own.
    private func unproven(_ request: String, _ reply: String, looked: Bool) throws -> Bool {
        let q = "Request: \(request)\n\nReply: \(reply)\n\n\(looked ? Self.claimWork : Self.claimAny) Asking the user a question is not a claim. Answer with only YES or NO."
        let v = Chat.spoken(try post([["role": "user", "content": q]], tools: false)["content"] as? String ?? "").uppercased()
        let words = v.split { !$0.isLetter }
        return words.contains("YES") || !words.contains("NO")
    }
    private func reminded() -> [[String: Any]] {
        var t = talk
        if let i = t.lastIndex(where: { $0["role"] as? String == "user" && $0["content"] is String }) { t[i]["content"] = (t[i]["content"] as! String) + Self.nudge }
        return t
    }
    private func turn() throws -> String {
        var used = Set<String>(), misses = 0; let request = talk.last?["content"] as? String ?? ""
        for _ in 0..<30 {
            if stop { throw KError("stopped") }
            let m = try post(misses > 0 ? reminded() : talk, tools: true), text = Chat.spoken(m["content"] as? String ?? ""), calls = m["tool_calls"] as? [[String: Any]] ?? []
            if stop { throw KError("stopped") }
            let idle = calls.isEmpty && used.isDisjoint(with: ["act", "run_routine"])
            if calls.isEmpty, text.isEmpty, !idle { throw KError("the model gave no answer") }
            // An empty reply is usually a tool call that the server could not read.
            if idle, try text.isEmpty || unproven(request, text, looked: !used.isEmpty) {
                misses += 1
                if misses > 2 { throw KError("nothing was done. The model answered without using its tools. Try saying it differently.") }
                continue
            }
            if !calls.isEmpty { misses = 0 }
            var keep: [String: Any] = ["role": "assistant", "content": text]
            if !calls.isEmpty { keep["tool_calls"] = calls }
            talk.append(keep)
            // Words next to a call announce it, so they can be said at once.
            if !text.isEmpty { onEvent(.say(text)) }
            if calls.isEmpty { return text }
            var pictures: [[String: Any]] = []
            for k in calls {
                let f = k["function"] as? [String: Any] ?? [:], name = f["name"] as? String ?? ""
                var out = ""
                if stop { out = "stopped by the user" } else {
                    onEvent(.working(name))
                    do {
                        let args = try Chat.arguments(f["arguments"]); used.insert(name) // unreadable arguments mean nothing ran
                        let r = try tools!.request("tools/call", ["name": name, "arguments": args])
                        for p in r["content"] as? [[String: Any]] ?? [] {
                            if let t = p["text"] as? String { out += t }
                            if let d = p["data"] as? String { pictures.append(["type": "image_url", "image_url": ["url": "data:image/jpeg;base64," + d]]) }
                        }
                        if r["isError"] as? Bool == true { out = "ERROR: " + out }
                    } catch { out = "ERROR: \(error)" }
                }
                talk.append(["role": "tool", "tool_call_id": k["id"] as? String ?? "", "name": name, "content": String(out.prefix(c.context / 2))])
            }
            if !pictures.isEmpty { talk.append(["role": "user", "content": [["type": "text", "text": "The picture(s) from that tool:"]] + pictures]) }
        }
        throw KError("too many steps for one request")
    }
    private func post(_ messages: [[String: Any]], tools withTools: Bool) throws -> [String: Any] {
        guard let base = c.api, let u = URL(string: base.hasSuffix("/") ? String(base.dropLast()) : base) else { throw KError("config.json: api is not a valid address") }
        guard let model = c.model else { throw KError("config.json: set model, such as qwen3:30b") }
        var r = URLRequest(url: u.appendingPathComponent("chat/completions"), timeoutInterval: 180)
        r.httpMethod = "POST"; r.setValue("application/json", forHTTPHeaderField: "Content-Type")
        if let f = c.keyFile {
            guard let k = try? String(contentsOfFile: (f as NSString).expandingTildeInPath, encoding: .utf8) else { throw KError("cannot read the key file \(f)") }
            r.setValue("Bearer " + k.trimmingCharacters(in: .whitespacesAndNewlines), forHTTPHeaderField: "Authorization")
        }
        var body: [String: Any] = ["model": model, "messages": Chat.trimmed(messages, budget: c.context), "stream": false]
        if withTools { body["tools"] = list }
        r.httpBody = try JSONSerialization.data(withJSONObject: body)
        let s = DispatchSemaphore(value: 0); var got: (Data?, URLResponse?, Error?)
        let t = URLSession.shared.dataTask(with: r) { got = ($0, $1, $2); s.signal() }
        sync { call = t }; t.resume(); s.wait(); sync { call = nil }
        if let e = got.2 { throw KError("cannot reach the model at \(base): \(e.localizedDescription)") }
        let code = (got.1 as? HTTPURLResponse)?.statusCode ?? 0, d = got.0 ?? Data()
        let j = (try? JSONSerialization.jsonObject(with: d)) as? [String: Any]
        guard code == 200, let m = (j?["choices"] as? [[String: Any]])?.first?["message"] as? [String: Any] else {
            throw KError("the model answered \(code): " + oneLine(String(decoding: d, as: UTF8.self), max: 200))
        }
        return m
    }
}
