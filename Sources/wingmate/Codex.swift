import Foundation
import WingmateCore

/// A program that speaks JSON-RPC, one message per line. Requests wait for their answer; everything else goes to `heard`.
final class Rpc {
    private let proc = Process(), input = Pipe(), lock = NSLock(), name: String
    private var waiting: [Int: ([String: Any]) -> Void] = [:], n = 0, buf = Data(), errs = "", over = false
    var heard: ([String: Any]) -> Void = { _ in }, ended: (String) -> Void = { _ in }
    /// Answers what the program asks. Without an answer it is told no.
    var asked: ([String: Any]) -> [String: Any]? = { _ in nil }
    init(_ exe: String, _ args: [String], in dir: URL, name: String, env: [String: String] = [:]) throws {
        self.name = name
        let o = Pipe(), e = Pipe()
        proc.executableURL = URL(fileURLWithPath: exe); proc.arguments = args; proc.currentDirectoryURL = dir
        proc.environment = Brain.env(exe).merging(env) { $1 }; proc.standardInput = input; proc.standardOutput = o; proc.standardError = e
        o.fileHandleForReading.readabilityHandler = { [weak self] h in
            let d = h.availableData
            guard let self, !d.isEmpty else { h.readabilityHandler = nil; self?.close(); return }
            self.buf.append(d)
            while let i = self.buf.firstIndex(of: 10) {
                let line = self.buf[self.buf.startIndex..<i]; self.buf = Data(self.buf[(i + 1)...])
                guard let m = try? JSONSerialization.jsonObject(with: line) as? [String: Any] else { continue }
                if m["method"] == nil, let id = m["id"] as? Int {
                    self.lock.lock(); let f = self.waiting.removeValue(forKey: id); self.lock.unlock(); f?(m)
                } else if let id = m["id"] {
                    // It asks for something, such as an approval. Wingmate has its own dialogs for risky steps, so nothing is granted here.
                    try? self.write(self.asked(m).map { ["id": id, "result": $0] } ?? ["id": id, "error": ["code": -32601, "message": "not available"]])
                } else { self.heard(m) }
            }
        }
        e.fileHandleForReading.readabilityHandler = { [weak self] h in
            let d = h.availableData
            guard let self, !d.isEmpty else { h.readabilityHandler = nil; return }
            self.lock.lock(); self.errs = String((self.errs + String(decoding: d, as: UTF8.self)).suffix(500)); self.lock.unlock()
        }
        try proc.run()
    }
    var alive: Bool { proc.isRunning }
    private func close() {
        lock.lock(); let w = waiting, e = errs, first = !over; waiting = [:]; over = true; lock.unlock()
        w.values.forEach { $0([:]) }
        if first { ended(e) }
    }
    private func write(_ o: [String: Any]) throws {
        let d = try JSONSerialization.data(withJSONObject: o.merging(["jsonrpc": "2.0"]) { a, _ in a }) + Data("\n".utf8)
        try input.fileHandleForWriting.write(contentsOf: d)
    }
    func tell(_ method: String, _ params: [String: Any] = [:]) throws { try write(["method": method, "params": params]) }
    /// `reply` gets the whole answer, or an empty one when the program ends first.
    @discardableResult func post(_ method: String, _ params: [String: Any], reply: @escaping ([String: Any]) -> Void) throws -> Int {
        lock.lock()
        if over { lock.unlock(); throw KError("\(name) stopped") }
        n += 1; let id = n; waiting[id] = reply; lock.unlock()
        try write(["id": id, "method": method, "params": params])
        return id
    }
    @discardableResult func ask(_ method: String, _ params: [String: Any] = [:], timeout: Double = 20) throws -> [String: Any] {
        let s = DispatchSemaphore(value: 0); var got: [String: Any] = [:]
        let id = try post(method, params) { got = $0; s.signal() }
        if s.wait(timeout: .now() + timeout) == .timedOut { lock.lock(); waiting[id] = nil; lock.unlock(); throw KError("\(name) did not answer in time") }
        if let r = got["result"] as? [String: Any] { return r }
        throw KError("\(name): " + oneLine((got["error"] as? [String: Any])?["message"] as? String ?? "stopped", max: 200))
    }
    func quit() { ended = { _ in }; try? input.fileHandleForWriting.close(); if proc.isRunning { proc.terminate() } }
}

/// OpenAI's Codex, through the interface it offers other apps. Like the other command-line AI it gets Wingmate's tools and nothing else.
final class CodexBrain: Mind {
    private let q = DispatchQueue(label: "wingmate.codex"), onEvent: (Brain.Event) -> Void
    private var model: String, rpc: Rpc?, thread = "", turn = "", busyFlag = false, count = 0
    init(model: String, onEvent: @escaping (Brain.Event) -> Void) { self.model = model; self.onEvent = onEvent }
    var busy: Bool { q.sync { busyFlag } }

    static func cli() -> String? {
        let h = NSHomeDirectory()
        let apps = ["/Applications", h + "/Applications"].flatMap { a in ["\(a)/ChatGPT.app/Contents/Resources/codex-cli/CodexCLI.app/Contents/MacOS/codex", "\(a)/ChatGPT.app/Contents/Resources/codex", "\(a)/Codex.app/Contents/Resources/codex"] }
        return Cli.find("codex") ?? apps.first { FileManager.default.isExecutableFile(atPath: $0) }
    }
    static var folder: URL { FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0].appendingPathComponent("Wingmate") }
    /// Everything that is not talking: a shell, files, the web, other apps and helpers.
    private static let unwanted: Set<String> = ["shell_tool", "unified_exec", "apps", "plugins", "remote_plugin", "hooks", "multi_agent", "multi_agent_v2", "goals", "image_generation", "browser_use",
        "browser_use_external", "computer_use", "in_app_browser", "view_image", "sleep_tool", "tool_suggest", "skill_mcp_dependency_install", "workspace_dependencies", "shell_snapshot"]
    static func open() throws -> Rpc {
        guard let exe = cli() else { throw KError("Codex is not installed") }
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        // It refuses to start when told to turn off something it does not know, so ask first.
        let p = Process(), o = Pipe()
        p.executableURL = URL(fileURLWithPath: exe); p.arguments = ["features", "list"]; p.currentDirectoryURL = folder; p.environment = Brain.env(exe)
        p.standardInput = FileHandle.nullDevice; p.standardOutput = o; p.standardError = FileHandle.nullDevice
        try p.run()
        let known = Set(String(decoding: o.fileHandleForReading.readDataToEndOfFile(), as: UTF8.self).split(separator: "\n").compactMap { $0.split(separator: " ").first.map(String.init) })
        guard known.contains("shell_tool") else { throw KError("this version of Codex does not work with Wingmate. Update Codex and try again") }
        let r = try Rpc(exe, ["app-server"] + unwanted.intersection(known).sorted().flatMap { ["--disable", $0] }, in: folder, name: "Codex")
        do {
            try r.ask("initialize", ["clientInfo": ["name": "wingmate", "title": "Wingmate", "version": version]])
            try r.tell("initialized")
        } catch { r.quit(); throw error }
        return r
    }
    /// The models of this account, or nil when nobody is signed in.
    static func models() throws -> [(id: String, name: String, note: String)]? {
        let r = try open(); defer { r.quit() }
        let a = try r.ask("account/read")
        if a["account"] as? [String: Any] == nil, a["requiresOpenaiAuth"] as? Bool ?? true { return nil }
        return (try r.ask("model/list")["data"] as? [[String: Any]] ?? []).filter { $0["hidden"] as? Bool != true }.compactMap {
            guard let id = $0["id"] as? String else { return nil }
            return (id, $0["displayName"] as? String ?? id, $0["description"] as? String ?? "")
        }
    }

    private func start() throws {
        if rpc?.alive == true, !thread.isEmpty { return }
        rpc?.quit(); rpc = nil; thread = ""
        guard let me = Bundle.main.executablePath else { throw KError("cannot find my own path") }
        let r = try Self.open()
        do {
            var servers: [String: Any] = [:]
            for s in ((try r.ask("config/read")["config"] as? [String: Any])?["mcp_servers"] as? [String: Any] ?? [:]).keys { servers[s] = ["enabled": false] }
            servers["wingmate"] = ["enabled": true, "command": me, "args": ["mcp"], "env": ["WINGMATE_CHILD": "1"], "default_tools_approval_mode": "approve"] as [String: Any]
            var o: [String: Any] = ["ephemeral": true, "sandbox": "read-only", "approvalPolicy": "never", "cwd": Self.folder.path, "developerInstructions": Brain.persona + "\n\n" + guide,
                                    "config": ["mcp_servers": servers, "web_search": "disabled", "project_doc_max_bytes": 0] as [String: Any]]
            if !model.isEmpty { o["model"] = model }
            guard let id = (try r.ask("thread/start", o)["thread"] as? [String: Any])?["id"] as? String else { throw KError("Codex did not start a conversation") }
            // The user's other tools must stay out of this conversation.
            let others = (try r.ask("mcpServerStatus/list", ["threadId": id])["data"] as? [[String: Any]] ?? []).filter { $0["name"] as? String != "wingmate" && $0["runtimeStatus"] as? String != "disabled" }
            guard others.isEmpty else { throw KError("Codex would not leave out its other tools: " + others.compactMap { $0["name"] as? String }.joined(separator: ", ")) }
            thread = id
        } catch { r.quit(); throw error }
        r.heard = { [weak self, weak r] m in self?.q.async { if let self, let r, self.rpc === r { self.on(m) } } }
        r.ended = { [weak self, weak r] e in
            self?.q.async {
                guard let self, let r, self.rpc === r else { return }
                self.rpc = nil; self.thread = ""
                if self.busyFlag { self.finish(e.isEmpty ? "Codex stopped unexpectedly" : e, true) }
            }
        }
        rpc = r
    }
    private func on(_ m: [String: Any]) {
        guard let p = m["params"] as? [String: Any], p["threadId"] as? String == thread else { return }
        let i = p["item"] as? [String: Any] ?? [:]
        switch m["method"] as? String {
        case "item/started" where i["type"] as? String == "mcpToolCall": onEvent(.working(i["tool"] as? String ?? ""))
        case "item/completed" where i["type"] as? String == "agentMessage":
            if let t = i["text"] as? String, !t.isEmpty { onEvent(.say(t)) }
        case "turn/completed":
            let t = p["turn"] as? [String: Any] ?? [:], s = t["status"] as? String
            guard busyFlag, turn.isEmpty || t["id"] as? String == turn else { return }
            finish(s == "completed" ? "" : (t["error"] as? [String: Any])?["message"] as? String ?? "stopped", s != "completed")
        default: break
        }
    }
    private func finish(_ s: String, _ failed: Bool) { busyFlag = false; turn = ""; onEvent(.done(s, failed: failed)) }
    func warmUp() { q.async { do { try self.start() } catch { self.onEvent(.done("\(error)", failed: true)) } } }
    func ask(_ text: String) {
        q.async { [self] in
            busyFlag = true; turn = ""; count += 1
            do {
                try start()
                // Low effort keeps a spoken conversation quick.
                var o: [String: Any] = ["threadId": thread, "input": [["type": "text", "text": text]], "effort": "low"]
                if !model.isEmpty { o["model"] = model }
                turn = (try rpc!.ask("turn/start", o)["turn"] as? [String: Any])?["id"] as? String ?? ""
            } catch { finish("\(error)", true) }
        }
    }
    func interrupt() {
        q.async { [self] in
            guard busyFlag, let r = rpc else { return }
            let c = count
            _ = try? r.ask("turn/interrupt", ["threadId": thread, "turnId": turn], timeout: 3)
            q.asyncAfter(deadline: .now() + 3) {
                guard self.busyFlag, self.count == c, self.rpc === r else { return }
                r.quit(); self.rpc = nil; self.thread = ""; self.finish("stopped", true)
            }
        }
    }
    func use(_ m: String) { q.async { self.model = m } }
    func quit() { q.sync { rpc?.quit(); rpc = nil } }
}

/// Looks for the AIs on this Mac.
struct Choice: Equatable { let pick: Pick, title: String }
enum Finder {
    /// AI apps on this Mac, by the names the window uses. Only looks at files, so it may run often.
    static func installed() -> [String] {
        let all: [(String, Bool)] = [
            ("Claude", Brain.cli() != nil || Cli.app("Claude")), ("Codex", CodexBrain.cli() != nil), ("Qwen", Cli.find("qwen") != nil), ("Gemini", Cli.find("gemini") != nil),
            ("Hermes", Cli.find("hermes") != nil), ("Cursor", Cli.app("Cursor") || Cli.find("cursor-agent") != nil), ("Copilot", Cli.find("copilot") != nil), ("Goose", Cli.app("Goose") || Cli.find("goose") != nil),
            ("OpenCode", Cli.find("opencode") != nil || Cli.app("OpenCode")), ("Ollama", Cli.app("Ollama") || Cli.find("ollama") != nil), ("LM Studio", Cli.app("LM Studio")), ("Jan", Cli.app("Jan"))]
        return all.filter(\.1).map(\.0)
    }
    static func look() -> (choices: [Choice], note: String) {
        var out = [Pick.Engine: [Choice]](), notes: [String] = []
        let lock = NSLock(), g = DispatchGroup()
        func run(_ f: @escaping () -> Void) { DispatchQueue.global(qos: .userInitiated).async(group: g, execute: f) }
        if Brain.cli() != nil { out[.claude] = [("haiku", "Haiku: fastest"), ("sonnet", "Sonnet: balanced"), ("opus", "Opus: most capable")].map { Choice(pick: Pick(.claude, $0.0), title: $0.1) } }
        if CodexBrain.cli() != nil {
            run {
                var l: [Choice] = [], n = ""
                do {
                    if let m = try CodexBrain.models() { l = m.map { Choice(pick: Pick(.codex, $0.id), title: $0.name) } } else { n = "Codex is installed but not signed in." }
                } catch { n = oneLine("\(error)", max: 120) }
                lock.lock(); out[.codex] = l; if !n.isEmpty { notes.append(n) }; lock.unlock()
            }
        }
        for e in [Pick.Engine.qwen, .gemini] where AcpBrain.cli(e) != nil {
            run {
                var l: [Choice] = [], n = ""
                do { l = try AcpBrain.models(e).map { Choice(pick: Pick(e, $0.id), title: $0.name) }; if l.isEmpty { l = [Choice(pick: Pick(e), title: e.title)] } }
                catch { n = "\(e.title) is installed but not ready: \(oneLine("\(error)".replacingOccurrences(of: "\(e.title): ", with: ""), max: 90))" }
                lock.lock(); out[e] = l; if !n.isEmpty { notes.append(n) }; lock.unlock()
            }
        }
        for e in Pick.Engine.allCases {
            guard let a = e.address, let u = URL(string: a + "/models") else { continue }
            run {
                let s = DispatchSemaphore(value: 0); var d: Data?
                URLSession.shared.dataTask(with: URLRequest(url: u, timeoutInterval: 2)) { b, r, _ in if (r as? HTTPURLResponse)?.statusCode == 200 { d = b }; s.signal() }.resume()
                s.wait()
                guard let l = d.flatMap(chatModels), !l.isEmpty else { return }
                lock.lock(); out[e] = l.map { Choice(pick: Pick(e, $0), title: $0) }; lock.unlock()
            }
        }
        g.wait()
        return (Pick.Engine.allCases.flatMap { out[$0] ?? [] }, notes.joined(separator: " "))
    }
}
