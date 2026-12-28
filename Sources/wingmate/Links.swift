import Foundation
import WingmateCore

/// Which AI apps have Wingmate open right now. Each server holds a lock on its own small file,
/// so an AI that quits or crashes disappears by itself.
enum Links {
    private static let dir = Power.dir.appendingPathComponent("links")
    private static var held: Int32 = -1

    /// Called by the server once the AI has said who it is.
    static func join(_ client: String) {
        // The brain that the voice app starts for itself is not an AI app the user connected.
        guard held < 0, !Glow.quiet else { return }
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        // Locked under a hidden name first, so nobody finds it unlocked and takes it for a leftover.
        let hidden = dir.appendingPathComponent(".\(getpid())").path
        let f = open(hidden, O_CREAT | O_RDWR | O_TRUNC | O_CLOEXEC, 0o600)
        guard f >= 0, flock(f, LOCK_EX | LOCK_NB) == 0 else { if f >= 0 { close(f) }; return }
        _ = agentName(client).withCString { write(f, $0, strlen($0)) }
        guard rename(hidden, dir.appendingPathComponent("\(getpid())").path) == 0 else { close(f); return }
        held = f
    }
    static func now() -> Set<String> {
        var out = Set<String>()
        for u in (try? FileManager.default.contentsOfDirectory(at: dir, includingPropertiesForKeys: nil, options: .skipsHiddenFiles)) ?? [] {
            let f = open(u.path, O_RDONLY | O_CLOEXEC)
            guard f >= 0 else { continue }
            defer { close(f) }
            if flock(f, LOCK_SH | LOCK_NB) == 0 { unlink(u.path); continue }
            if let n = try? String(contentsOf: u, encoding: .utf8), !n.isEmpty { out.insert(n) }
        }
        return out
    }
}
