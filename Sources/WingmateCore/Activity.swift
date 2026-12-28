import Foundation

/// What an assistant did on this Mac, one line per action. Typed text is never part of it, only its length.
public struct Activity: Codable, Equatable {
    public let time: Date, who: String, app: String, what: String, ok: Bool
    public init(time: Date = Date(), who: String, app: String, what: String, ok: Bool) {
        self.time = time; self.who = who; self.app = app; self.what = String(what.prefix(160)); self.ok = ok
    }
}
/// A small file that several servers append to. Only this user can read it.
public struct ActivityLog {
    let file: URL
    public init(file: URL) { self.file = file }
    public func add(_ a: Activity) {
        guard let d = try? JSONEncoder().encode(a) else { return }
        let f = open(file.path, O_CREAT | O_WRONLY | O_APPEND | O_CLOEXEC, 0o600)
        guard f >= 0 else { return }
        // One write per line, so lines of different servers do not mix.
        _ = (d + Data("\n".utf8)).withUnsafeBytes { write(f, $0.baseAddress, $0.count) }
        close(f)
    }
    public func last(_ n: Int) -> [Activity] {
        guard let d = try? Data(contentsOf: file) else { return [] }
        return d.split(separator: 10).suffix(n).compactMap { try? JSONDecoder().decode(Activity.self, from: $0) }
    }
    public var changed: Date { (try? FileManager.default.attributesOfItem(atPath: file.path)[.modificationDate]) as? Date ?? .distantPast }
    public func clear() { try? FileManager.default.removeItem(at: file) }
    /// Old actions are forgotten.
    public func trim(_ n: Int) {
        guard let d = try? Data(contentsOf: file), d.split(separator: 10).count > n else { return }
        let keep = last(n)
        clear(); keep.forEach(add)
    }
}
