import AppKit
import WingmateCore

let knockNote = Notification.Name("dev.wingmate.app.knock")
let stopNote = Notification.Name("dev.wingmate.app.stop")

/// The main switch. Nothing is seen or done on this Mac until the user presses Start in the small window.
/// The app holds a file lock while it is on, so it is off again even if the app crashes.
enum Power {
    static let dir: URL = {
        let d = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0].appendingPathComponent("Wingmate")
        try? FileManager.default.createDirectory(at: d, withIntermediateDirectories: true)
        return d
    }()
    private static let path = dir.appendingPathComponent("on.lock").path
    private static let work = dir.appendingPathComponent("used").path
    private static var held: Int32 = -1
    /// When an assistant last asked for something.
    static var used: Date { (try? FileManager.default.attributesOfItem(atPath: work)[.modificationDate]) as? Date ?? .distantPast }

    /// Only for the app with the Start button.
    static func set(_ on: Bool) {
        if !on { if held >= 0 { close(held); held = -1 }; return }
        guard held < 0 else { return }
        let f = open(path, O_CREAT | O_RDWR | O_CLOEXEC, 0o600)
        // Someone who is just checking holds it for a moment, so this waits.
        guard f >= 0, flock(f, LOCK_EX) == 0 else { if f >= 0 { close(f) }; return }
        ftruncate(f, 0); _ = UUID().uuidString.withCString { write(f, $0, strlen($0)) }
        held = f
    }
    static var on: Bool {
        if held >= 0 { return true }
        let f = open(path, O_RDONLY | O_CLOEXEC)
        guard f >= 0 else { return false }
        defer { close(f) }
        return flock(f, LOCK_SH | LOCK_NB) != 0 && errno == EWOULDBLOCK
    }
    /// Changes with every Start.
    static var round: String { (try? String(contentsOfFile: path, encoding: .utf8)) ?? "" }

    /// Refuses while off, and shows the user where the button is.
    static func check() throws {
        if on { let f = open(work, O_CREAT | O_WRONLY | O_TRUNC | O_CLOEXEC, 0o600); if f >= 0 { futimes(f, nil); close(f) }; return }
        knock()
        throw KError("Wingmate is off, so nothing was seen or done. Ask the user to press Start in Wingmate's small window, then try again. Do not try another way.")
    }
    private static func knock() {
        let f = open(dir.appendingPathComponent("app.lock").path, O_CREAT | O_RDWR | O_CLOEXEC, 0o600)
        let running = f >= 0 && flock(f, LOCK_EX | LOCK_NB) != 0
        if f >= 0 { close(f) }
        if running { return DistributedNotificationCenter.default().postNotificationName(knockNote, object: nil, userInfo: nil, deliverImmediately: true) }
        guard Bundle.main.bundleURL.pathExtension == "app" else { return }
        let c = NSWorkspace.OpenConfiguration(), s = DispatchSemaphore(value: 0)
        c.createsNewApplicationInstance = true; c.activates = false; c.arguments = ["--knock"]
        NSWorkspace.shared.openApplication(at: Bundle.main.bundleURL, configuration: c) { _, _ in s.signal() }
        _ = s.wait(timeout: .now() + 4)
    }
}
