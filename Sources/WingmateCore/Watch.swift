import Foundation

/// "When this text appears, do these steps." Runs on the Mac itself, so a reaction does not wait for the model.
public struct Watch {
    public struct Rule { public let when: String, steps: [[String: Any]]; public var left: Int }
    public var rules: [Rule]
    public let until: String?, seconds: Double
    private var known: Set<String>

    public init(_ s: [String: Any], baseline: [String]) throws {
        let raw = s["rules"] as? [[String: Any]] ?? []
        guard (1...8).contains(raw.count) else { throw KError("watch needs 1 to 8 rules") }
        rules = try raw.map { r in
            guard let w = r["when"] as? String, !w.isEmpty else { throw KError("each rule needs \"when\"") }
            guard let st = r["steps"] as? [[String: Any]], (1...10).contains(st.count) else { throw KError("each rule needs 1 to 10 steps") }
            guard !st.contains(where: { $0["do"] as? String == "watch" }) else { throw KError("a watch cannot contain another watch") }
            return Rule(when: w.lowercased(), steps: st, left: min(max(r["times"] as? Int ?? 1, 1), 100))
        }
        until = (s["until"] as? String)?.lowercased()
        seconds = min(max((s["seconds"] as? NSNumber)?.doubleValue ?? 30, 1), 120)
        known = Set(baseline)
    }
    public func finished(_ lines: [String]) -> Bool {
        if let u = until { return lines.contains { $0.lowercased().contains(u) } }
        return rules.allSatisfy { $0.left == 0 }
    }
    /// The rules set off by lines that were not there on the previous check. Text that leaves and returns counts again.
    /// A reading that was cut short says nothing about what is missing, so then nothing is forgotten.
    public mutating func fire(_ lines: [String], complete: Bool = true) -> [Int] {
        let fresh = lines.filter { !known.contains($0) }.map { $0.lowercased() }
        known = complete ? Set(lines) : known.union(lines)
        let hit = rules.indices.filter { i in rules[i].left > 0 && fresh.contains { $0.contains(rules[i].when) } }
        for i in hit { rules[i].left -= 1 }
        return hit
    }
}
