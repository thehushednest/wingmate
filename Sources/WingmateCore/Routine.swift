import Foundation

/// A saved list of steps that can be replayed without a model. `{{name}}` marks a value filled in at run time.
public struct Routine {
    public let name: String, about: String, app: String?, steps: [[String: Any]]

    public init(name: String, about: String, app: String?, steps: [[String: Any]]) throws {
        guard name.range(of: "^[a-z0-9][a-z0-9-]{0,39}$", options: .regularExpression) != nil else {
            throw KError("routine names use a-z, 0-9 and dashes, up to 40 characters")
        }
        guard !steps.isEmpty, steps.count <= 40 else { throw KError("give 1 to 40 steps") }
        let nested = steps.enumerated().flatMap { i, s in
            [(i, s)] + (s["rules"] as? [[String: Any]] ?? []).flatMap { ($0["steps"] as? [[String: Any]] ?? []).map { (i, $0) } }
        }
        for (i, s) in nested where ["id", "x", "y", "to_x", "to_y", "points"].contains(where: { s[$0] != nil }) {
            throw KError("step \(i + 1) uses an id or coordinates, which will not be valid later; use target with the element's label")
        }
        self.name = name; self.about = about; self.app = app; self.steps = steps
    }

    public var params: [String] {
        var out: [String] = []
        for v in [app].compactMap({ $0 }) + steps.flatMap(Self.strings) {
            for p in Self.names(in: v) where !out.contains(p) { out.append(p) }
        }
        return out
    }
    private static func strings(_ v: Any) -> [String] {
        if let s = v as? String { return [s] }
        if let l = v as? [Any] { return l.flatMap(strings) }
        if let d = v as? [String: Any] { return d.keys.sorted().flatMap { strings(d[$0]!) } }
        return []
    }
    private static func fillAll(_ v: Any, _ values: [String: String]) -> Any {
        if let s = v as? String { return fill(s, values) }
        if let l = v as? [Any] { return l.map { fillAll($0, values) } }
        if let d = v as? [String: Any] { return d.mapValues { fillAll($0, values) } }
        return v
    }
    private static let pattern = try! NSRegularExpression(pattern: "\\{\\{([a-zA-Z0-9_]+)\\}\\}")
    private static func names(in s: String) -> [String] {
        pattern.matches(in: s, range: NSRange(s.startIndex..., in: s)).map { String(s[Range($0.range(at: 1), in: s)!]) }
    }
    /// One pass, so a value that itself contains {{x}} is left as plain text.
    private static func fill(_ s: String, _ v: [String: String]) -> String {
        var out = s
        for m in pattern.matches(in: s, range: NSRange(s.startIndex..., in: s)).reversed() {
            out.replaceSubrange(Range(m.range, in: s)!, with: v[String(s[Range(m.range(at: 1), in: s)!])] ?? "")
        }
        return out
    }
    public func filled(_ values: [String: String]) throws -> (app: String?, steps: [[String: Any]]) {
        let need = params, missing = need.filter { values[$0] == nil }, extra = values.keys.filter { !need.contains($0) }.sorted()
        guard missing.isEmpty else { throw KError("missing values: " + missing.joined(separator: ", ")) }
        guard extra.isEmpty else { throw KError("unknown values: " + extra.joined(separator: ", ")) }
        return (app.map { Self.fill($0, values) }, steps.map { $0.mapValues { Self.fillAll($0, values) } })
    }
}

public struct RoutineStore {
    let dir: URL
    public init(dir: URL) { self.dir = dir }
    public func save(_ r: Routine, replace: Bool) throws {
        let u = dir.appendingPathComponent(r.name + ".json")
        guard replace || !FileManager.default.fileExists(atPath: u.path) else { throw KError("\(r.name) already exists; pass replace to overwrite it") }
        var d: [String: Any] = ["about": r.about, "steps": r.steps]
        if let a = r.app { d["app"] = a }
        try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        try JSONSerialization.data(withJSONObject: d, options: [.prettyPrinted, .sortedKeys, .withoutEscapingSlashes]).write(to: u, options: .atomic)
    }
    public func load(_ name: String) throws -> Routine {
        // Validates the name before it becomes part of a path.
        _ = try Routine(name: name, about: "", app: nil, steps: [["do": "wait"]])
        guard let data = try? Data(contentsOf: dir.appendingPathComponent(name + ".json")) else { throw KError("no routine named \(name)") }
        guard let d = try JSONSerialization.jsonObject(with: data) as? [String: Any], let s = d["steps"] as? [[String: Any]] else { throw KError("\(name).json is not a routine") }
        return try Routine(name: name, about: d["about"] as? String ?? "", app: d["app"] as? String, steps: s)
    }
    /// Every routine that can be read, for a list with buttons.
    public func all() -> [Routine] {
        ((try? FileManager.default.contentsOfDirectory(atPath: dir.path)) ?? []).filter { $0.hasSuffix(".json") }.sorted().compactMap { try? load(String($0.dropLast(5))) }
    }
    public func remove(_ name: String) throws { _ = try load(name); try FileManager.default.trashItem(at: dir.appendingPathComponent(name + ".json"), resultingItemURL: nil) }
    public func list() -> String {
        let files = ((try? FileManager.default.contentsOfDirectory(atPath: dir.path)) ?? []).filter { $0.hasSuffix(".json") }.sorted()
        let l = files.map { f -> String in
            let n = String(f.dropLast(5))
            do { let r = try load(n); return n + (r.params.isEmpty ? "" : " (" + r.params.joined(separator: ", ") + ")") + (r.about.isEmpty ? "" : ": " + r.about) }
            catch { return "\(n): unreadable, \(error)" }
        }
        return l.isEmpty ? "no routines saved" : l.joined(separator: "\n")
    }
}

public enum Match: Equatable { case one(Int), none, many([Int]) }

/// Finds the element a label refers to. An exact match beats a partial one; a tie is reported, never guessed.
public func matchLabel(_ target: String, kind: String?, in items: [(role: String, label: String)]) -> Match {
    let t = target.lowercased(), k = kind?.lowercased()
    let pool = items.indices.filter { k == nil || items[$0].role.lowercased() == "ax" + k! || items[$0].role.lowercased() == k! }
    for test in [{ $0 == t }, { $0.contains(t) }] as [(String) -> Bool] {
        let hit = pool.filter { test(items[$0].label.lowercased()) }
        if hit.count == 1 { return .one(hit[0]) }
        if hit.count > 1 { return .many(hit) }
    }
    return .none
}
