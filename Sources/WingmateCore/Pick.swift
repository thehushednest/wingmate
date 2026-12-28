import Foundation

/// Which AI answers, written as "claude/sonnet", "codex/gpt-6" or "ollama/qwen3:30b".
public struct Pick: Equatable {
    public enum Engine: String, CaseIterable {
        case claude, codex, qwen, gemini, ollama, lmstudio, jan, llamacpp
        /// The address and model the user wrote in the settings file.
        case own
        public var title: String {
            switch self {
            case .claude: "Claude Code"; case .codex: "Codex"; case .qwen: "Qwen Code"; case .gemini: "Gemini"; case .ollama: "Ollama"; case .lmstudio: "LM Studio"
            case .jan: "Jan"; case .llamacpp: "llama.cpp"; case .own: "Your own model"
            }
        }
        /// The name in the list of AI apps.
        public var agent: String { switch self { case .claude: "Claude"; case .qwen: "Qwen"; default: title } }
        /// Where a program for local models listens, unless the user changed it.
        public var address: String? {
            switch self {
            case .ollama: "http://127.0.0.1:11434/v1"; case .lmstudio: "http://127.0.0.1:1234/v1"
            case .jan: "http://127.0.0.1:1337/v1"; case .llamacpp: "http://127.0.0.1:8080/v1"
            default: nil
            }
        }
    }
    public var engine: Engine, model: String
    public init(_ e: Engine, _ m: String = "") { engine = e; model = m }
    /// Model names may contain a slash themselves, such as "qwen/qwen3-30b".
    public init?(_ id: String) {
        let p = id.split(separator: "/", maxSplits: 1, omittingEmptySubsequences: false)
        guard p.count == 2, let e = Engine(rawValue: String(p[0])) else { return nil }
        self.init(e, String(p[1]))
    }
    public var id: String { engine.rawValue + "/" + model }
}

/// The names in an OpenAI-style model list, without the ones that cannot chat. Nil when it is something else.
public func chatModels(_ d: Data) -> [String]? {
    guard let j = (try? JSONSerialization.jsonObject(with: d)) as? [String: Any], let l = j["data"] as? [[String: Any]] else { return nil }
    let other = ["embed", "bge-", "rerank", "whisper", "tts"]
    return l.compactMap { $0["id"] as? String }.filter { n in !other.contains { n.lowercased().contains($0) } }.sorted()
}
