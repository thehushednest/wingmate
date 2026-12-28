import Foundation

public let knownAgents = ["Claude", "Codex", "Hermes", "Qwen", "Gemini", "Cursor", "LM Studio", "Goose", "Copilot", "OpenCode", "Ollama", "Jan"]

/// The name shown for the client that connected, which calls itself things like "codex-mcp-client".
public func agentName(_ client: String) -> String {
    let c = client.lowercased().replacingOccurrences(of: "-", with: " ").replacingOccurrences(of: "_", with: " ")
    if let k = knownAgents.first(where: { c.contains($0.lowercased()) || c.contains($0.lowercased().replacingOccurrences(of: " ", with: "")) }) { return k }
    let t = client.components(separatedBy: .controlCharacters).joined().trimmingCharacters(in: .whitespaces)
    return t.isEmpty ? "AI" : String(t.prefix(20))
}
