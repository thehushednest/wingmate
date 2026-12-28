import AppKit
import Carbon.HIToolbox
import IOKit.pwr_mgt

/// Away mode: the session stays open so an AI can work, but the screens are black and the Mac stays awake.
/// Any touch by a person locks the Mac. It is weaker than the real lock screen, which no AI can work behind.
final class Away {
    enum End { case touched, quiet, locked }
    /// Locks after this long without any request from an AI, so a finished job does not leave the Mac open.
    /// 30 minutes, unless the user chose otherwise in Setup. At most 12 hours.
    static var minutes: Int {
        get { let m = UserDefaults.standard.integer(forKey: "awayMinutes"); return m > 0 ? min(m, 720) : 30 }
        set { UserDefaults.standard.set(newValue, forKey: "awayMinutes") }
    }
    static var patience: TimeInterval { TimeInterval(minutes) * 60 }
    static func text(_ m: Int) -> String { m % 60 == 0 ? (m == 60 ? "1 hour" : "\(m / 60) hours") : "\(m) minutes" }
    var ended: (End) -> Void = { _ in }
    private(set) var on = false
    private var covers: [NSPanel] = [], tap: CFMachPort?, source: CFRunLoopSource?, awake: IOPMAssertionID = 0, timer: Timer?, watcher: Process?, pipe: Pipe?
    private var began = Date(), closing: End?, tries = 0, observer: NSObjectProtocol?
    private let note: String
    init(note: String) { self.note = note }

    /// Locks at once. The public ways either wait for the screen saver delay or need another permission.
    private static let sac: (@convention(c) () -> Int32)? = {
        guard let h = dlopen("/System/Library/PrivateFrameworks/login.framework/Versions/Current/login", RTLD_NOW), let f = dlsym(h, "SACLockScreenImmediate") else { return nil }
        return unsafeBitCast(f, to: (@convention(c) () -> Int32).self)
    }()
    static func lock() { _ = sac?() }
    static var locked: Bool { (CGSessionCopyCurrentDictionary() as? [String: Any])?["CGSSessionScreenIsLocked"] as? Bool ?? false }

    /// Returns why it cannot start, or nil once the screens are black.
    func start() -> String? {
        guard !on else { return nil }
        guard Self.sac != nil else { return "This Mac cannot be locked automatically, so away mode is off." }
        // While an app hides typing, nobody can see that keys are pressed.
        guard !IsSecureEventInputEnabled() else { return "A password field is in use. Close it and try again." }
        guard listen(), watch(), IOPMAssertionCreateWithName(kIOPMAssertPreventUserIdleDisplaySleep as CFString, IOPMAssertionLevel(kIOPMAssertionLevelOn), "Wingmate away mode" as CFString, &awake) == kIOReturnSuccess else {
            stop(); return "Away mode could not start."
        }
        on = true; closing = nil; tries = 0; began = Date(); cover()
        observer = NotificationCenter.default.addObserver(forName: NSApplication.didChangeScreenParametersNotification, object: nil, queue: .main) { [weak self] _ in self?.cover() }
        let t = Timer(timeInterval: 0.5, repeats: true) { [weak self] _ in self?.tick() }
        RunLoop.main.add(t, forMode: .common); timer = t
        return nil
    }
    private func tick() {
        guard on else { return }
        if Self.locked { let e = closing ?? .locked; stop(); return ended(e) }
        if closing != nil { return Self.lock() } // stays black until the Mac is really locked
        // Nobody can see key presses while a password field is in use, so that counts as a touch.
        if IsSecureEventInputEnabled() { return finish(.touched) }
        if Date().timeIntervalSince(max(began, Power.used)) > Self.patience { finish(.quiet) }
    }
    private func finish(_ e: End) {
        guard on, closing == nil else { return }
        closing = e; Power.set(false); Self.lock()
    }
    /// The app is quitting or was switched off by something else.
    func abandon() { if on { finish(.locked) } }

    private func stop() {
        on = false; timer?.invalidate(); timer = nil
        if let observer { NotificationCenter.default.removeObserver(observer) }; observer = nil
        covers.forEach { $0.orderOut(nil) }; covers = []
        if let tap { CGEvent.tapEnable(tap: tap, enable: false); CFMachPortInvalidate(tap) }
        if let source { CFRunLoopRemoveSource(CFRunLoopGetMain(), source, .commonModes) }
        tap = nil; source = nil
        if awake != 0 { IOPMAssertionRelease(awake); awake = 0 }
        try? pipe?.fileHandleForWriting.write(contentsOf: Data("ok".utf8)); try? pipe?.fileHandleForWriting.close()
        pipe = nil; watcher = nil
    }
    /// A second process that locks the Mac if this one dies while the screens are black.
    private func watch() -> Bool {
        guard let me = Bundle.main.executableURL else { return false }
        let p = Process(), i = Pipe(); p.executableURL = me; p.arguments = ["--watch"]; p.standardInput = i
        _ = fcntl(i.fileHandleForWriting.fileDescriptor, F_SETFD, FD_CLOEXEC); _ = fcntl(i.fileHandleForWriting.fileDescriptor, F_SETNOSIGPIPE, 1)
        do { try p.run() } catch { return false }
        watcher = p; pipe = i
        return true
    }
    private func listen() -> Bool {
        let types: [CGEventType] = [.keyDown, .flagsChanged, .leftMouseDown, .rightMouseDown, .otherMouseDown, .mouseMoved, .leftMouseDragged, .rightMouseDragged, .scrollWheel]
        let cb: CGEventTapCallBack = { _, type, e, me in
            Unmanaged<Away>.fromOpaque(me!).takeUnretainedValue().saw(type, e); return Unmanaged.passUnretained(e)
        }
        guard let t = CGEvent.tapCreate(tap: .cgSessionEventTap, place: .headInsertEventTap, options: .listenOnly, eventsOfInterest: types.reduce(CGEventMask(0)) { $0 | (1 << $1.rawValue) },
                                        callback: cb, userInfo: Unmanaged.passUnretained(self).toOpaque()) else { return false }
        tap = t; source = CFMachPortCreateRunLoopSource(nil, t, 0)
        CFRunLoopAddSource(CFRunLoopGetMain(), source, .commonModes); CGEvent.tapEnable(tap: t, enable: true)
        return true
    }
    private func saw(_ type: CGEventType, _ e: CGEvent) {
        if type == .tapDisabledByTimeout || type == .tapDisabledByUserInput { if let tap { CGEvent.tapEnable(tap: tap, enable: true) }; return }
        // Wingmate marks everything it presses itself. A mouse report without movement is not a person.
        if e.getIntegerValueField(.eventSourceUserData) == Guard.tag { return }
        if type == .mouseMoved, e.getIntegerValueField(.mouseEventDeltaX) == 0, e.getIntegerValueField(.mouseEventDeltaY) == 0 { return }
        finish(.touched)
    }
    private func cover() {
        guard on else { return }
        let old = covers
        covers = NSScreen.screens.map { s in
            let p = NSPanel(contentRect: s.frame, styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
            // One percent see-through, which looks black: macOS lets apps behind a solid window stop drawing, and then the AI would see old pictures.
            p.isOpaque = false; p.alphaValue = 0.99; p.backgroundColor = .black; p.hasShadow = false; p.isReleasedWhenClosed = false; p.ignoresMouseEvents = true
            p.level = NSWindow.Level(rawValue: Int(CGShieldingWindowLevel())); p.animationBehavior = .none
            p.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary, .ignoresCycle]
            p.setFrame(s.frame, display: false)
            let v = NSView(frame: NSRect(origin: .zero, size: s.frame.size)), l = NSTextField(wrappingLabelWithString: note)
            v.setAccessibilityElement(false)
            l.font = .systemFont(ofSize: 15); l.textColor = NSColor(white: 0.32, alpha: 1); l.alignment = .center
            l.frame = NSRect(x: s.frame.width / 2 - 250, y: s.frame.height / 2 - 40, width: 500, height: 80)
            v.addSubview(l); p.contentView = v; p.orderFrontRegardless()
            return p
        }
        old.forEach { $0.orderOut(nil) }
    }
}
