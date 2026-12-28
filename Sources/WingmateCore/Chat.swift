import Foundation

/// Small helpers for talking to any model behind an OpenAI-style chat API.
public enum Chat {
    /// Reasoning models may put their thoughts in the answer; those should not be read out loud.
    public static func spoken(_ s: String) -> String {
        var t = s.replacingOccurrences(of: "(?s)<think>.*?</think>", with: "", options: .regularExpression)
        if let r = t.range(of: "</think>") { t = String(t[r.upperBound...]) }
        if let r = t.range(of: "<think>") { t = String(t[..<r.lowerBound]) }
        return t.trimmingCharacters(in: .whitespacesAndNewlines)
    }
    /// Keeps the system message and the latest turns. It only cuts before a user message, because a tool result
    /// without the call it belongs to is an error. Older tool results shrink first: they are large and outdated.
    public static func trimmed(_ all: [[String: Any]], budget: Int) -> [[String: Any]] {
        func size(_ m: [[String: Any]]) -> Int {
            m.reduce(0) { $0 + ((try? JSONSerialization.data(withJSONObject: $1))?.count ?? 0) }
        }
        var m = all
        if size(m) <= budget { return m }
        let tools = m.indices.filter { m[$0]["role"] as? String == "tool" }
        for i in tools.dropLast(2) where (m[i]["content"] as? String ?? "").count > 300 {
            m[i]["content"] = String((m[i]["content"] as! String).prefix(200)) + " … (older result shortened)"
        }
        while size(m) > budget {
            // Pictures belong to the request before them.
            let users = m.indices.filter { m[$0]["role"] as? String == "user" && m[$0]["content"] is String }
            guard users.count > 1, let first = users.first else { break }
            m.removeSubrange(first..<users[1])
        }
        return m
    }
    /// Models write arguments as text, and small ones sometimes send an object or nothing.
    public static func arguments(_ v: Any?) throws -> [String: Any] {
        if let d = v as? [String: Any] { return d }
        guard let s = v as? String, !s.trimmingCharacters(in: .whitespaces).isEmpty else { return [:] }
        guard var d = (try? JSONSerialization.jsonObject(with: Data(s.utf8))) as? [String: Any] else { throw KError("the arguments are not valid JSON") }
        // A list sent as text is a common slip of small models.
        for (k, x) in d { if let t = x as? String, t.hasPrefix("["), let l = try? JSONSerialization.jsonObject(with: Data(t.utf8)) as? [Any] { d[k] = l } }
        return d
    }
}
