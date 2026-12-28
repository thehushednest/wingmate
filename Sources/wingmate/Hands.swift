import AppKit
import WingmateCore

/// Posts keyboard and mouse events, all tagged so Guard can tell them from the user's.
enum Hands {
    private static func post(_ e: CGEvent?) { e?.setIntegerValueField(.eventSourceUserData, value: Guard.tag); e?.post(tap: .cghidEventTap) }
    static func key(_ k: KeyChord) {
        var f: CGEventFlags = []
        if k.command { f.insert(.maskCommand) }; if k.shift { f.insert(.maskShift) }
        if k.option { f.insert(.maskAlternate) }; if k.control { f.insert(.maskControl) }
        for down in [true, false] {
            let e = CGEvent(keyboardEventSource: nil, virtualKey: k.code, keyDown: down); e?.flags = f; post(e); usleep(4000)
        }
    }
    static func chunk(_ s: String) {
        if s == "\n" { return key(try! KeyChord("return")) }
        if s == "\t" { return key(try! KeyChord("tab")) }
        let u = Array(s.utf16)
        for down in [true, false] {
            let e = CGEvent(keyboardEventSource: nil, virtualKey: 0, keyDown: down); e?.flags = []
            e?.keyboardSetUnicodeString(stringLength: u.count, unicodeString: u); post(e); usleep(4000)
        }
    }
    static func click(_ p: CGPoint, right: Bool, count: Int) {
        let b: CGMouseButton = right ? .right : .left
        post(CGEvent(mouseEventSource: nil, mouseType: .mouseMoved, mouseCursorPosition: p, mouseButton: b)); usleep(15000)
        for i in 1...max(1, min(count, 3)) {
            for t: CGEventType in right ? [.rightMouseDown, .rightMouseUp] : [.leftMouseDown, .leftMouseUp] {
                let e = CGEvent(mouseEventSource: nil, mouseType: t, mouseCursorPosition: p, mouseButton: b)
                e?.setIntegerValueField(.mouseEventClickState, value: Int64(i)); post(e); usleep(12000)
            }
        }
    }
    static func drag(_ a: CGPoint, _ b: CGPoint) {
        post(CGEvent(mouseEventSource: nil, mouseType: .leftMouseDown, mouseCursorPosition: a, mouseButton: .left)); usleep(60000)
        for i in 1...15 {
            let t = CGFloat(i) / 15, p = CGPoint(x: a.x + (b.x - a.x) * t, y: a.y + (b.y - a.y) * t)
            post(CGEvent(mouseEventSource: nil, mouseType: .leftMouseDragged, mouseCursorPosition: p, mouseButton: .left)); usleep(12000)
        }
        post(CGEvent(mouseEventSource: nil, mouseType: .leftMouseUp, mouseCursorPosition: b, mouseButton: .left))
    }
    /// Freehand: one press that follows every point. `go` is asked along the way, so the user can stop it.
    static func path(_ pts: [CGPoint], _ go: () -> Bool) -> Bool {
        post(CGEvent(mouseEventSource: nil, mouseType: .mouseMoved, mouseCursorPosition: pts[0], mouseButton: .left)); usleep(15000)
        post(CGEvent(mouseEventSource: nil, mouseType: .leftMouseDown, mouseCursorPosition: pts[0], mouseButton: .left)); usleep(40000)
        var last = pts[0], whole = true
        outer: for p in pts.dropFirst() {
            let n = max(1, Int(hypot(p.x - last.x, p.y - last.y) / 8))
            for i in 1...n {
                guard go() else { whole = false; break outer }
                let t = CGFloat(i) / CGFloat(n), q = CGPoint(x: last.x + (p.x - last.x) * t, y: last.y + (p.y - last.y) * t)
                post(CGEvent(mouseEventSource: nil, mouseType: .leftMouseDragged, mouseCursorPosition: q, mouseButton: .left)); usleep(5000)
            }
            last = p
        }
        post(CGEvent(mouseEventSource: nil, mouseType: .leftMouseUp, mouseCursorPosition: last, mouseButton: .left))
        return whole
    }
    /// Keeps a key down, as games and some editors need.
    static func hold(_ k: KeyChord, _ seconds: Double, _ go: () -> Bool) {
        post(CGEvent(keyboardEventSource: nil, virtualKey: k.code, keyDown: true))
        let end = Date().addingTimeInterval(seconds)
        while Date() < end && go() { usleep(20000) }
        post(CGEvent(keyboardEventSource: nil, virtualKey: k.code, keyDown: false))
    }
    static func scroll(_ p: CGPoint, dy: Int, dx: Int) {
        post(CGEvent(mouseEventSource: nil, mouseType: .mouseMoved, mouseCursorPosition: p, mouseButton: .left)); usleep(15000)
        post(CGEvent(scrollWheelEvent2Source: nil, units: .line, wheelCount: 2, wheel1: Int32(clamping: -dy), wheel2: Int32(clamping: -dx), wheel3: 0))
    }
}
