import AppKit

struct Mark { let rect: CGRect, label: String } // global coordinates, origin top-left

/// Click-through drawing above everything: highlights plus a small status pill.
final class Overlay {
    static let shared = Overlay()
    private var panels: [NSPanel] = [], generation = 0
    final class Canvas: NSView {
        var marks: [Mark] = [], status = ""
        override func draw(_ r: NSRect) {
            let top = NSScreen.screens.first?.frame.maxY ?? 0, o = window?.frame.origin ?? .zero
            let color = NSColor(calibratedRed: 0.85, green: 0.42, blue: 0.27, alpha: 1)
            for m in marks {
                let b = NSRect(x: m.rect.minX - o.x, y: top - m.rect.maxY - o.y, width: m.rect.width, height: m.rect.height).insetBy(dx: -4, dy: -4)
                color.setStroke()
                let p = NSBezierPath(roundedRect: b, xRadius: 7, yRadius: 7); p.lineWidth = 3; p.stroke()
                if !m.label.isEmpty { pill(m.label, at: NSPoint(x: b.minX, y: b.maxY + 26 < bounds.maxY ? b.maxY + 4 : b.minY - 28), color) }
            }
            if !status.isEmpty && window?.screen == NSScreen.screens.first {
                pill(status, at: NSPoint(x: bounds.midX - 130, y: bounds.maxY - 64), NSColor.black.withAlphaComponent(0.8))
            }
        }
        private func pill(_ s: String, at p: NSPoint, _ bg: NSColor) {
            let t = NSAttributedString(string: s, attributes: [.font: NSFont.systemFont(ofSize: 13, weight: .medium), .foregroundColor: NSColor.white])
            let z = t.size(); bg.setFill()
            NSBezierPath(roundedRect: NSRect(x: p.x, y: p.y, width: z.width + 18, height: z.height + 8), xRadius: 8, yRadius: 8).fill()
            t.draw(at: NSPoint(x: p.x + 9, y: p.y + 4))
        }
    }
    private var kept = Date.distantPast
    /// Keeps a status pill up during long waits without redrawing it on every check.
    func keep(status: String) {
        if Date().timeIntervalSince(kept) > 1.5 { kept = Date(); show([], status: status, seconds: 2.5) }
    }
    func show(_ marks: [Mark], status: String = "", seconds: Double) {
        DispatchQueue.main.async { [self] in
            generation += 1; let g = generation
            panels.forEach { $0.orderOut(nil) }
            panels = NSScreen.screens.map { s in
                let p = NSPanel(contentRect: s.frame, styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
                p.isOpaque = false; p.backgroundColor = .clear; p.ignoresMouseEvents = true; p.hasShadow = false
                p.level = .screenSaver; p.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary]
                p.setFrame(s.frame, display: false)
                let c = Canvas(); c.marks = marks; c.status = status; c.setAccessibilityElement(false); p.contentView = c
                p.orderFrontRegardless()
                return p
            }
            DispatchQueue.main.asyncAfter(deadline: .now() + seconds) { [self] in
                if g == generation { panels.forEach { $0.orderOut(nil) }; panels = [] }
            }
        }
    }
}
