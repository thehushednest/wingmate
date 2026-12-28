import AppKit

/// A neon frame around every screen, so it is always obvious that Wingmate is on or using the Mac.
final class Glow {
    enum Mood { case off, calm, busy }
    static let shared = Glow()
    /// The voice app already draws the frame for the server it starts itself.
    static let quiet = ProcessInfo.processInfo.environment["WINGMATE_CHILD"] != nil
    static let color = NSColor(calibratedRed: 1.0, green: 0.42, blue: 0.13, alpha: 1)
    private var panels: [NSPanel] = [], mood = Mood.off, generation = 0, watching = false

    func set(_ m: Mood) {
        DispatchQueue.main.async { [self] in generation += 1; apply(m) }
    }
    /// Lights up for a while and goes out by itself unless it is called again.
    func hold(_ seconds: Double) {
        if Self.quiet { return }
        DispatchQueue.main.async { [self] in
            generation += 1; let g = generation
            apply(.busy)
            DispatchQueue.main.asyncAfter(deadline: .now() + seconds) { [self] in if g == generation { apply(.off) } }
        }
    }
    private func apply(_ m: Mood) {
        if !watching {
            watching = true
            NotificationCenter.default.addObserver(forName: NSApplication.didChangeScreenParametersNotification, object: nil, queue: .main) { [weak self] _ in
                guard let self, self.mood != .off else { return }
                self.build(); self.animate()
            }
        }
        if m == mood { return }
        let before = mood; mood = m
        if m == .off { panels.forEach { $0.orderOut(nil) }; panels = []; return }
        if before == .off { build() }
        animate()
    }
    private func build() {
        panels.forEach { $0.orderOut(nil) }
        panels = NSScreen.screens.map { s in
            let p = NSPanel(contentRect: s.frame, styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
            p.isOpaque = false; p.backgroundColor = .clear; p.ignoresMouseEvents = true; p.hasShadow = false; p.isReleasedWhenClosed = false
            p.level = .screenSaver; p.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary, .ignoresCycle]
            p.setFrame(s.frame, display: false)
            let v = NSView(frame: NSRect(origin: .zero, size: s.frame.size))
            v.wantsLayer = true; v.setAccessibilityElement(false)
            v.layer?.addSublayer(Self.neon(v.bounds, scale: s.backingScaleFactor))
            p.contentView = v; p.orderFrontRegardless()
            return p
        }
    }
    /// A wide soft halo, a coloured tube and a hot, nearly white core.
    static func neon(_ b: CGRect, scale: CGFloat) -> CALayer {
        let all = CALayer(); all.frame = b; all.name = "neon"
        for (width, color, blur, strength) in [(10.0, Self.color.withAlphaComponent(0.55), 26.0, 1.0), (5.0, Self.color, 9.0, 1.0),
                                               (1.6, NSColor(calibratedRed: 1, green: 0.9, blue: 0.8, alpha: 0.95), 2.0, 0.8)] {
            let l = CAShapeLayer(); l.frame = b; l.contentsScale = scale
            l.path = CGPath(roundedRect: b.insetBy(dx: 4, dy: 4), cornerWidth: 14, cornerHeight: 14, transform: nil)
            l.fillColor = nil; l.strokeColor = color.cgColor; l.lineWidth = width
            l.shadowColor = Self.color.cgColor; l.shadowOffset = .zero; l.shadowRadius = blur; l.shadowOpacity = Float(strength)
            all.addSublayer(l)
        }
        return all
    }
    private func animate() {
        let still = NSWorkspace.shared.accessibilityDisplayShouldReduceMotion
        for l in panels.compactMap({ $0.contentView?.layer?.sublayers?.first(where: { $0.name == "neon" }) }) {
            l.removeAnimation(forKey: "breathe")
            let (low, high, time): (Float, Float, Double) = mood == .busy ? (0.3, 1, 0.9) : (0.12, 0.5, 2.4)
            l.opacity = high
            if still { continue }
            let a = CABasicAnimation(keyPath: "opacity")
            a.fromValue = low; a.toValue = high; a.duration = time; a.autoreverses = true; a.repeatCount = .infinity
            a.timingFunction = CAMediaTimingFunction(name: .easeInEaseOut)
            l.add(a, forKey: "breathe")
        }
    }
}
