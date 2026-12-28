import AppKit
import WingmateCore

/// Watches the real keyboard and mouse so the user always wins over the agent.
final class Guard {
    static let tag: Int64 = 0x4B454C49 // marks our own events
    private let lock = NSLock()
    private var _stopped = false, _hands = 0, _moved = Date.distantPast, round = "", lastEsc = Date.distantPast, _cancelled = false
    private var tap: CFMachPort?
    private func sync<T>(_ f: () -> T) -> T { lock.lock(); defer { lock.unlock() }; return f() }
    /// Esc twice, or the main switch was turned off.
    var stopped: Bool { sync { _stopped } || !Power.on }
    /// Esc twice, and Start was not pressed since.
    var escaped: Bool { sync { _stopped } && Power.round == sync { round } }
    func forget() { sync { _stopped = false } }
    var cancelled: Bool { get { sync { _cancelled } } set { sync { _cancelled = newValue } } }
    /// Counts the user's own key presses and clicks.
    var hands: Int { sync { _hands } }
    var idle: TimeInterval { sync { Date().timeIntervalSince(_moved) } }

    /// Call off the main thread. Without the tap there is no emergency stop, so acting must be refused.
    func start() -> Bool { DispatchQueue.main.sync { install() } }
    private func install() -> Bool {
        if tap != nil { return true }
        let types: [CGEventType] = [.keyDown, .leftMouseDown, .rightMouseDown, .mouseMoved, .leftMouseDragged, .scrollWheel]
        let mask = types.reduce(CGEventMask(0)) { $0 | (1 << $1.rawValue) }
        let cb: CGEventTapCallBack = { _, type, event, ctx in
            Unmanaged<Guard>.fromOpaque(ctx!).takeUnretainedValue().saw(type, event)
            return Unmanaged.passUnretained(event)
        }
        guard let t = CGEvent.tapCreate(tap: .cgSessionEventTap, place: .headInsertEventTap, options: .listenOnly,
                                        eventsOfInterest: mask, callback: cb, userInfo: Unmanaged.passUnretained(self).toOpaque())
        else { return false }
        CFRunLoopAddSource(CFRunLoopGetMain(), CFMachPortCreateRunLoopSource(nil, t, 0), .commonModes)
        CGEvent.tapEnable(tap: t, enable: true)
        tap = t
        return true
    }
    private func saw(_ type: CGEventType, _ e: CGEvent) {
        if type == .tapDisabledByTimeout || type == .tapDisabledByUserInput {
            if let tap { CGEvent.tapEnable(tap: tap, enable: true) }
            return
        }
        if e.getIntegerValueField(.eventSourceUserData) == Self.tag { return }
        sync {
            _moved = Date()
            if type == .keyDown || type == .leftMouseDown || type == .rightMouseDown { _hands += 1 }
            if type == .keyDown && e.getIntegerValueField(.keyboardEventKeycode) == 53 && e.getIntegerValueField(.keyboardEventAutorepeat) == 0 {
                if Date().timeIntervalSince(lastEsc) < 1 {
                    _stopped = true; round = Power.round
                    // The app switches off as well, for every assistant.
                    DistributedNotificationCenter.default().postNotificationName(stopNote, object: nil, userInfo: nil, deliverImmediately: true)
                }
                lastEsc = Date()
            }
        }
    }

    /// A native dialog. The agent is blocked while it is open, "No" is the default, and silence means no.
    static func ask(_ title: String, _ body: String) -> Bool {
        var r: CFOptionFlags = 0
        let e = CFUserNotificationDisplayAlert(60, kCFUserNotificationCautionAlertLevel, nil, nil, nil, title as CFString,
                                               body as CFString, "Don't Allow" as CFString, "Allow" as CFString, nil, &r)
        return e == 0 && (r & 3) == kCFUserNotificationAlternateResponse
    }
}
