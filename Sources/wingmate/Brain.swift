import Foundation
import WingmateCore

struct VoiceConfig {
    var model: String?, language = Locale.preferredLanguages.first ?? "en-US", speak = true
    /// With an address, any model behind an OpenAI-style API answers instead of the command-line AI. `context` is in characters.
    var api: String?, keyFile: String?, vision = false, context = 40000, voice: [String] = []
    /// The languages the extra voice program speaks, such as "id,en". Empty means all.
    var voiceLanguages: [String] = []
    /// The AI chosen in Setup. It goes before `api` and `model`, which stay as the user wrote them.
    var brain: String?
    private var file: URL?
    /// The voice program to use: the user's own, or the downloaded one.
    var speaker: (command: [String], languages: [String]) { voice.isEmpty ? (Pack.command, ["id", "en"]) : (voice, voiceLanguages) }
    /// Changes one setting and leaves the rest of the file as it is.
    mutating func speak(in l: String) { language = l; save("language", l) }
    mutating func think(with p: Pick) { brain = p.engine == .own ? nil : p.id; save("brain", brain) }
    var pick: Pick {
        if let p = brain.flatMap(Pick.init), p.engine != .own { return p }
        if api != nil { return Pick(.own, model ?? "") }
        return Brain.cli() == nil && CodexBrain.cli() != nil ? Pick(.codex) : Pick(.claude, model ?? "sonnet")
    }
    private func save(_ key: String, _ value: String?) {
        guard let file else { return }
        var d: [String: Any] = [:]
        if let old = try? Data(contentsOf: file) {
            // A file that cannot be read is the user's to repair, not ours to overwrite.
            guard let o = (try? JSONSerialization.jsonObject(with: old)) as? [String: Any] else { return }
            d = o
        }
        d[key] = value
        try? FileManager.default.createDirectory(at: file.deletingLastPathComponent(), withIntermediateDirectories: true)
        try? JSONSerialization.data(withJSONObject: d, options: [.prettyPrinted, .sortedKeys, .withoutEscapingSlashes]).write(to: file, options: .atomic)
    }
    init(_ url: URL) {
        file = url
        guard let d = (try? Data(contentsOf: url)).flatMap({ try? JSONSerialization.jsonObject(with: $0) }) as? [String: Any] else { return }
        voice = (d["voice"] as? [String: Any])?["command"] as? [String] ?? []
        voiceLanguages = ((d["voice"] as? [String: Any])?["language"] as? String ?? "").lowercased().split(separator: ",").map { String($0.trimmingCharacters(in: .whitespaces).prefix(2)) }
        api = d["api"] as? String; keyFile = d["apiKeyFile"] as? String; vision = d["vision"] as? Bool ?? false
        if let n = d["context"] as? Int { context = min(max(n, 6000), 2_000_000) }
        if let m = d["model"] as? String { model = m }
        brain = d["brain"] as? String
        if let l = d["language"] as? String { language = l }
        if let s = d["speak"] as? Bool { speak = s }
    }
}

/// A command-line AI process that stays warm between requests. It gets Wingmate's tools and nothing else: no shell, no files.
final class Brain {
    enum Event { case working(String), say(String), done(String, failed: Bool) }
    private var proc: Process?, input: FileHandle?, errors = "", busyFlag = false
    private var model: String
    private let q = DispatchQueue(label: "wingmate.brain"), onEvent: (Event) -> Void
    init(model: String, onEvent: @escaping (Event) -> Void) { self.model = model; self.onEvent = onEvent }
    var busy: Bool { q.sync { busyFlag } }

    static let persona = role("first say in a few words what you will do (\"Oke, saya buka Safari\"), then do it, then say briefly how it went.")
    /// Small models stop after announcing, so they have to start with the tool.
    static let direct = role("call the tool in your very first reply, without announcing it. After the result, say briefly how it went.")
    private static func role(_ way: String) -> String { """
    You are Wingmate, helping the user at their Mac by voice. Answer in the user's language, in one or two short spoken sentences, \
    without markdown. When a request needs work on the Mac, \(way) Requests come from speech recognition: if one makes no sense, ask instead of guessing. "This" and "here" mean the front app named in the message. \
    People talk casually and mix languages, such as "tolong search-in" or "yang tadi aja": take it as meant, and answer in the same relaxed tone. \
    A new message during your work changes or replaces the request; do not start over what is already done. \
    When the user wants to keep or repeat what you just did, use save_routine; they can then start it from the Routines button.
    """ }
    static func cli() -> String? { Cli.find("claude") }

    /// Apps start with a short PATH, too short for a command that needs its neighbours.
    static func env(_ exe: String) -> [String: String] {
        var env = ProcessInfo.processInfo.environment
        env["PATH"] = (exe as NSString).deletingLastPathComponent + ":/opt/homebrew/bin:/usr/local/bin:" + (env["PATH"] ?? "/usr/bin:/bin")
        return env
    }
    func warmUp() { q.async { do { try self.start() } catch { self.onEvent(.done("\(error)", failed: true)) } } }
    private func start() throws {
        if proc?.isRunning == true { return }
        guard let exe = Self.cli() else { throw KError("Claude Code is not installed") }
        guard let me = Bundle.main.executablePath else { throw KError("cannot find my own path") }
        let mcp = try JSONSerialization.data(withJSONObject: ["mcpServers": ["wingmate": ["command": me, "args": ["mcp"], "env": ["WINGMATE_CHILD": "1"]] as [String: Any]]])
        let dir = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0].appendingPathComponent("Wingmate")
        try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        let p = Process(), i = Pipe(), o = Pipe(), e = Pipe()
        p.executableURL = URL(fileURLWithPath: exe); p.currentDirectoryURL = dir
        p.arguments = ["-p", "--restricted", "--tools", "", "--strict-mcp-config", "--mcp-config", String(decoding: mcp, as: UTF8.self),
                       "--allowedTools", "mcp__wingmate", "--model", model, "--append-system-prompt", Self.persona, "--no-session-persistence",
                       "--input-format", "stream-json", "--output-format", "stream-json", "--verbose"]
        p.environment = Self.env(exe); p.standardInput = i; p.standardOutput = o; p.standardError = e
        errors = ""
        var buf = Data()
        o.fileHandleForReading.readabilityHandler = { [weak self] h in
            let d = h.availableData
            if d.isEmpty { h.readabilityHandler = nil; return }
            self?.q.async {
                buf.append(d)
                while let n = buf.firstIndex(of: 10) { self?.line(buf[buf.startIndex..<n]); buf = Data(buf[(n + 1)...]) }
            }
        }
        e.fileHandleForReading.readabilityHandler = { [weak self] h in
            let d = h.availableData
            if d.isEmpty { h.readabilityHandler = nil; return }
            self?.q.async { self?.errors = String(((self?.errors ?? "") + String(decoding: d, as: UTF8.self)).suffix(500)) }
        }
        p.terminationHandler = { [weak self] dead in
            // A moment for the last output lines to arrive.
            self?.q.asyncAfter(deadline: .now() + 0.2) {
                guard let self, self.proc === dead else { return }
                self.proc = nil; self.input = nil
                if self.busyFlag { self.finish(self.errors.isEmpty ? "The AI stopped unexpectedly" : self.errors, true) }
            }
        }
        try p.run()
        proc = p; input = i.fileHandleForWriting
    }
    private func finish(_ s: String, _ failed: Bool) { busyFlag = false; onEvent(.done(s, failed: failed)) }
    private func write(_ o: [String: Any]) throws {
        try input?.write(contentsOf: JSONSerialization.data(withJSONObject: o) + Data("\n".utf8))
    }
    /// Counts requests, so that a late stop cannot end the next one.
    private var turn = 0
    func ask(_ text: String) {
        q.async { [self] in
            busyFlag = true; turn += 1
            do { try start(); try write(["type": "user", "message": ["role": "user", "content": text]]) } catch { finish("\(error)", true) }
        }
    }
    /// Stops the current turn but keeps the conversation. If it does not react, the process is ended.
    func interrupt() {
        q.async { [self] in
            guard busyFlag, let p = proc else { return }
            let t = turn
            try? write(["type": "control_request", "request_id": UUID().uuidString, "request": ["subtype": "interrupt"]])
            q.asyncAfter(deadline: .now() + 3) { if self.busyFlag && self.turn == t && self.proc === p { p.terminate() } }
        }
    }
    /// Changes the model and keeps the conversation.
    func use(_ m: String) {
        q.async { [self] in
            model = m
            if proc?.isRunning == true { try? write(["type": "control_request", "request_id": UUID().uuidString, "request": ["subtype": "set_model", "model": m]]) }
        }
    }
    func quit() { q.sync { proc?.terminationHandler = nil; try? input?.close(); proc?.terminate() } }

    private func line(_ d: Data) {
        guard let m = try? JSONSerialization.jsonObject(with: d) as? [String: Any] else { return }
        switch m["type"] as? String {
        case "assistant":
            for c in (m["message"] as? [String: Any])?["content"] as? [[String: Any]] ?? [] {
                if let t = c["text"] as? String, !t.isEmpty { onEvent(.say(t)) }
                if let n = c["name"] as? String { onEvent(.working(n.replacingOccurrences(of: "mcp__wingmate__", with: ""))) }
            }
        case "result":
            let bad = m["is_error"] as? Bool ?? false || m["subtype"] as? String != "success"
            finish(m["result"] as? String ?? (bad ? "stopped" : ""), bad)
        default: break
        }
    }
}
