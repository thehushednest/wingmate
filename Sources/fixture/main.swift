import AppKit

/// Draws everything itself, like a game or a drawing app, so only its picture tells what is there.
final class Canvas: NSView {
    var dots = 0, wheel = 0, hits = 0, down: Date?, held = 0.0
    override var acceptsFirstResponder: Bool { true }
    override var isFlipped: Bool { true }
    private func tell() { window?.title = "dots \(dots) wheel \(wheel) hits \(hits) held \(String(format: "%.1f", held))" }
    override func mouseDragged(with e: NSEvent) { dots += 1; tell() }
    override func scrollWheel(with e: NSEvent) { wheel += 1; tell() }
    override func mouseDown(with e: NSEvent) {
        if NSRect(x: 100, y: 40, width: 140, height: 50).contains(convert(e.locationInWindow, from: nil)) { hits += 1; tell() }
    }
    override func keyDown(with e: NSEvent) { if down == nil { down = Date() } }
    override func keyUp(with e: NSEvent) { if let d = down { held = Date().timeIntervalSince(d); down = nil; tell() } }
    override func draw(_ r: NSRect) {
        NSColor.white.setFill(); bounds.fill()
        NSColor.systemOrange.setFill(); NSRect(x: 100, y: 40, width: 140, height: 50).fill()
        ("LEVEL UP" as NSString).draw(at: NSPoint(x: 118, y: 52), withAttributes: [.font: NSFont.boldSystemFont(ofSize: 20), .foregroundColor: NSColor.black])
    }
}
final class Delegate: NSObject, NSApplicationDelegate {
    let field = NSTextField(frame: NSRect(x: 20, y: 130, width: 300, height: 24))
    let secret = NSSecureTextField(frame: NSRect(x: 20, y: 95, width: 300, height: 24))
    let label = NSTextField(labelWithString: "count 0")
    var window: NSWindow!, count = 0
    func applicationDidFinishLaunching(_ n: Notification) {
        window = NSWindow(contentRect: NSRect(x: 200, y: 200, width: 340, height: 180), styleMask: [.titled], backing: .buffered, defer: false)
        window.title = "Wingmate Fixture"
        field.setAccessibilityLabel("Name"); secret.setAccessibilityLabel("Secret"); secret.stringValue = "hunter2"
        let b = NSButton(title: "Add", target: self, action: #selector(add)); b.frame = NSRect(x: 20, y: 50, width: 80, height: 30)
        label.frame = NSRect(x: 20, y: 15, width: 300, height: 24)
        let l = NSButton(title: "Later", target: self, action: #selector(later)); l.frame = NSRect(x: 110, y: 50, width: 80, height: 30)
        if CommandLine.arguments.contains("canvas") {
            let c = Canvas(frame: NSRect(x: 0, y: 0, width: 340, height: 180)); c.setAccessibilityElement(false)
            window.contentView = c; window.title = "dots 0"; window.makeKeyAndOrderFront(nil); window.makeFirstResponder(c)
            return NSApp.activate(ignoringOtherApps: true)
        }
        let bar = NSMenu(), top = NSMenuItem(), view = NSMenuItem(title: "View", action: nil, keyEquivalent: ""), deep = NSMenuItem(title: "Developer", action: nil, keyEquivalent: "")
        let first = NSMenu(), sub = NSMenu(title: "View"), leaf = NSMenu(title: "Developer")
        leaf.addItem(withTitle: "Bump", action: #selector(add), keyEquivalent: "").target = self
        deep.submenu = leaf; sub.addItem(deep); view.submenu = sub; top.submenu = first; bar.addItem(top); bar.addItem(view); NSApp.mainMenu = bar
        [field, secret, b, l, label].forEach { window.contentView!.addSubview($0) }
        window.makeKeyAndOrderFront(nil); NSApp.activate(ignoringOtherApps: true)
    }
    @objc func later() { DispatchQueue.main.asyncAfter(deadline: .now() + 1) { self.label.stringValue = "Ready" } }
    @objc func add() { count += 1; label.stringValue = "count \(count) \(field.stringValue)" }
}
let app = NSApplication.shared, d = Delegate()
app.setActivationPolicy(.regular); app.delegate = d
DispatchQueue.main.asyncAfter(deadline: .now() + 60) { exit(0) }
app.run()
