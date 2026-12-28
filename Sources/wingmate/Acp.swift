import Foundation
import WingmateCore

/// Command-line AIs that speak the Agent Client Protocol: Qwen Code and Gemini CLI.
/// They bring tools of their own, so those are left out and anything that still asks is refused.
final class AcpBrain: Mind {
    private let engine: Pick.Engine, q: DispatchQueue, onEvent: (Brain.Event) -> Void
    private var model: String, rpc: Rpc?, session = "", ready = Date.distantPast, busyFlag = false, count = 0, said = "", fresh = true
    init(_ e: Pick.Engine, model: String, onEvent: @escaping (Brain.Event) -> Void) { engine = e; self.model = model; self.onEvent = onEvent; q = DispatchQueue(label: "wingmate.\(e.rawValue)") }
    var busy: Bool { q.sync { busyFlag } }

    static func cli(_ e: Pick.Engine) -> String? { Cli.find(e.rawValue) }
    private static let tools = ["apps", "look", "screenshot", "act", "routines", "save_routine", "run_routine", "show"]
    /// Leaves out everything but Wingmate's tools, for this conversation only. The user's own settings stay as they are.
    private static func setup(_ e: Pick.Engine) throws -> (args: [String], env: [String: String]) {
        let common = ["--acp", "--allowed-mcp-server-names", "wingmate", "--extensions", "none"]
        if e == .qwen {
            // Otherwise the model first has to search for the tools.
            let f = CodexBrain.folder.appendingPathComponent("qwen-defaults.json")
            try Data(#"{"tools":{"toolSearch":{"enabled":false}}}"#.utf8).write(to: f, options: .atomic)
            return (common + ["--approval-mode", "default", "--allowed-tools", "mcp__wingmate",
                              "--exclude-tools", "run_shell_command,edit,write_file,read_file,read_many_files,notebook_edit,glob,grep_search,list_directory,web_fetch,web_search,agent,task,skill,save_memory"],
                    ["QWEN_CODE_SYSTEM_DEFAULTS_PATH": f.path])
        }
        // Gemini does not even show a refused tool to the model. Naming only the server is not enough: the tools are then listed but refused.
        let f = CodexBrain.folder.appendingPathComponent("gemini-policy.toml")
        try Data("""
        [[rule]]
        toolName = "*"
        decision = "deny"
        priority = 1
        [[rule]]
        toolName = [\(tools.map { "\"mcp_wingmate_\($0)\"" }.joined(separator: ", "))]
        decision = "allow"
        priority = 900
        """.utf8).write(to: f, options: .atomic)
        // It only starts tools in a trusted folder, and this one is Wingmate's own.
        return (common + ["--admin-policy", f.path], ["GEMINI_CLI_TRUST_WORKSPACE": "true"])
    }
    private static func open(_ e: Pick.Engine, tools: Bool) throws -> (rpc: Rpc, session: String, models: [(id: String, name: String)]) {
        guard let exe = cli(e) else { throw KError("\(e.title) is not installed") }
        guard let me = Bundle.main.executablePath else { throw KError("cannot find my own path") }
        try FileManager.default.createDirectory(at: CodexBrain.folder, withIntermediateDirectories: true)
        let own = try setup(e), r = try Rpc(exe, own.args, in: CodexBrain.folder, name: e.title, env: own.env)
        r.asked = { m in
            guard m["method"] as? String == "session/request_permission", let p = m["params"] as? [String: Any] else { return nil }
            let c = p["toolCall"] as? [String: Any], name = (c?["_meta"] as? [String: Any])?["toolName"] as? String ?? ""
            let want = name.hasPrefix("mcp__wingmate__") || name.hasPrefix("mcp_wingmate_") ? "allow_once" : "reject_once"
            guard let o = (p["options"] as? [[String: Any]])?.first(where: { $0["kind"] as? String == want })?["optionId"] else { return ["outcome": ["outcome": "cancelled"]] }
            return ["outcome": ["outcome": "selected", "optionId": o]]
        }
        do {
            try r.ask("initialize", ["protocolVersion": 1, "clientInfo": ["name": "wingmate", "version": version], "clientCapabilities": ["fs": ["readTextFile": false, "writeTextFile": false], "terminal": false] as [String: Any]])
            let server: [String: Any] = ["name": "wingmate", "command": me, "args": ["mcp"], "env": [["name": "WINGMATE_CHILD", "value": "1"]]]
            let s = try r.ask("session/new", ["cwd": CodexBrain.folder.path, "mcpServers": tools ? [server] : []], timeout: 30)
            guard let id = s["sessionId"] as? String else { throw KError("\(e.title) did not start a conversation") }
            let l = ((s["models"] as? [String: Any])?["availableModels"] as? [[String: Any]] ?? []).compactMap { m in (m["modelId"] as? String).map { ($0, m["name"] as? String ?? $0) } }
            return (r, id, l)
        } catch { r.quit(); throw error }
    }
    static func models(_ e: Pick.Engine) throws -> [(id: String, name: String)] { let o = try open(e, tools: false); o.rpc.quit(); return o.models }

    private func start() throws {
        if rpc?.alive == true { return }
        rpc?.quit(); rpc = nil
        let o = try Self.open(engine, tools: true)
        let r = o.rpc; session = o.session; fresh = true
        // The tools join a moment after the conversation starts, and nothing tells when.
        ready = Date().addingTimeInterval(1.5)
        if !model.isEmpty { do { try r.ask("session/set_model", ["sessionId": session, "modelId": model]) } catch { r.quit(); throw error } }
        r.heard = { [weak self, weak r] m in self?.q.async { if let self, let r, self.rpc === r { self.on(m) } } }
        r.ended = { [weak self, weak r] e in
            self?.q.async {
                guard let self, let r, self.rpc === r else { return }
                self.rpc = nil
                if self.busyFlag { self.finish(e.isEmpty ? "\(self.engine.title) stopped unexpectedly" : e, true) }
            }
        }
        rpc = r
    }
    private func on(_ m: [String: Any]) {
        guard busyFlag, m["method"] as? String == "session/update", let p = m["params"] as? [String: Any], p["sessionId"] as? String == session, let u = p["update"] as? [String: Any] else { return }
        switch u["sessionUpdate"] as? String {
        case "agent_message_chunk": said += (u["content"] as? [String: Any])?["text"] as? String ?? ""
        case "tool_call":
            speak()
            let n = (u["_meta"] as? [String: Any])?["toolName"] as? String ?? u["title"] as? String ?? ""
            onEvent(.working(n.replacingOccurrences(of: "mcp__wingmate__", with: "").replacingOccurrences(of: " (wingmate MCP Server)", with: "")))
        default: break
        }
    }
    /// The words come in pieces; they are read out once something else follows.
    private func speak() {
        let t = said.trimmingCharacters(in: .whitespacesAndNewlines); said = ""
        if !t.isEmpty { onEvent(.say(t)) }
    }
    private func finish(_ s: String, _ failed: Bool) { busyFlag = false; said = ""; onEvent(.done(s, failed: failed)) }
    func warmUp() { q.async { do { try self.start() } catch { self.onEvent(.done("\(error)", failed: true)) } } }
    func ask(_ text: String) {
        q.async { [self] in
            busyFlag = true; count += 1; said = ""; let c = count
            do {
                try start()
                let left = ready.timeIntervalSinceNow; if left > 0 { usleep(UInt32(left * 1e6)) }
                // There is no place for instructions, so they come with the first request.
                let full = fresh ? "[How to act in this conversation]\n\(Brain.persona)\n\n\(guide)\n[The user's first request]\n\(text)" : text
                fresh = false
                try rpc!.post("session/prompt", ["sessionId": session, "prompt": [["type": "text", "text": full]]]) { [weak self] m in
                    self?.q.async {
                        guard let self, self.busyFlag, self.count == c else { return }
                        let why = (m["result"] as? [String: Any])?["stopReason"] as? String
                        if why == "end_turn" { self.speak(); return self.finish("", false) }
                        self.finish(why == "cancelled" ? "stopped" : oneLine((m["error"] as? [String: Any])?["message"] as? String ?? why ?? "\(self.engine.title) stopped", max: 200), true)
                    }
                }
            } catch { finish("\(error)", true) }
        }
    }
    func interrupt() {
        q.async { [self] in
            guard busyFlag, let r = rpc else { return }
            let c = count
            try? r.tell("session/cancel", ["sessionId": session])
            q.asyncAfter(deadline: .now() + 3) {
                guard self.busyFlag, self.count == c, self.rpc === r else { return }
                r.quit(); self.rpc = nil; self.finish("stopped", true)
            }
        }
    }
    func use(_ m: String) {
        q.async { [self] in
            model = m
            if !m.isEmpty, let r = rpc { _ = try? r.ask("session/set_model", ["sessionId": session, "modelId": m]) }
        }
    }
    func quit() { q.sync { rpc?.quit(); rpc = nil } }
}

/// Where commands live. An app starts with a short PATH, so the usual places are added.
enum Cli {
    static var places: [String] {
        let h = NSHomeDirectory(), node = h + "/.nvm/versions/node"
        let nvm = ((try? FileManager.default.contentsOfDirectory(atPath: node)) ?? []).sorted { $0.compare($1, options: .numeric) == .orderedDescending }.map { "\(node)/\($0)/bin" }
        return ["\(h)/.local/bin", "/opt/homebrew/bin", "/usr/local/bin", "\(h)/.claude/local", "\(h)/.bun/bin", "\(h)/.volta/bin", "\(h)/.npm-global/bin"] + nvm
            + (ProcessInfo.processInfo.environment["PATH"] ?? "").split(separator: ":").map(String.init)
    }
    static func find(_ name: String) -> String? { places.map { $0 + "/" + name }.first { FileManager.default.isExecutableFile(atPath: $0) } }
    static func app(_ name: String) -> Bool { ["/Applications/", NSHomeDirectory() + "/Applications/"].contains { FileManager.default.fileExists(atPath: $0 + name + ".app") } }
}
