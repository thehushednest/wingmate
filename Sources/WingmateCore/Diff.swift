import Foundation

/// One line per element, keyed by a stable id, so the agent only needs to read what changed.
public struct Line: Equatable {
    public let id: Int
    public let text: String
    public init(id: Int, text: String) { self.id = id; self.text = text }
}

public func diffLines(old: [Line], new: [Line]) -> String {
    let before = Dictionary(old.map { ($0.id, $0.text) }, uniquingKeysWith: { a, _ in a })
    let ids = Set(new.map(\.id))
    var out: [String] = []
    for l in new {
        if let b = before[l.id] { if b != l.text { out.append("~ " + l.text) } } else { out.append("+ " + l.text) }
    }
    let gone = old.map(\.id).filter { !ids.contains($0) }
    if !gone.isEmpty { out.append("- gone: " + gone.map { "[\($0)]" }.joined(separator: " ")) }
    return out.isEmpty ? "(no visible change)" : out.joined(separator: "\n")
}

public func oneLine(_ s: String, max: Int = 160) -> String {
    let t = s.split(whereSeparator: { $0.isWhitespace }).joined(separator: " ")
    return t.count > max ? String(t.prefix(max)) + "…" : t
}
