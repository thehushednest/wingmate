import AppKit
import ApplicationServices
import WingmateCore

struct AXKey: Hashable {
    let el: AXUIElement
    static func == (a: AXKey, b: AXKey) -> Bool { CFEqual(a.el, b.el) }
    func hash(into h: inout Hasher) { h.combine(CFHash(el)) }
}

struct Node {
    let id: Int, el: AXUIElement, role: String, label: String, value: String, frame: CGRect
}

struct Snapshot {
    let app: NSRunningApplication, window: String, windowFrame: CGRect?, lines: [Line], nodes: [Node], truncated: Bool
}

enum AX {
    static func get(_ el: AXUIElement, _ name: String) -> AnyObject? {
        var v: CFTypeRef?
        return AXUIElementCopyAttributeValue(el, name as CFString, &v) == .success ? v : nil
    }
    static func element(_ v: AnyObject?) -> AXUIElement? {
        guard let v, CFGetTypeID(v) == AXUIElementGetTypeID() else { return nil }
        return (v as! AXUIElement)
    }
    static func string(_ v: AnyObject?) -> String {
        if let s = v as? String { return s }
        if let n = v as? NSNumber { return n.stringValue }
        return ""
    }
    static func rect(_ p: AnyObject?, _ s: AnyObject?) -> CGRect? {
        guard let p, let s, CFGetTypeID(p) == AXValueGetTypeID(), CFGetTypeID(s) == AXValueGetTypeID() else { return nil }
        var o = CGPoint.zero, z = CGSize.zero
        guard AXValueGetValue(p as! AXValue, .cgPoint, &o), AXValueGetValue(s as! AXValue, .cgSize, &z) else { return nil }
        return CGRect(origin: o, size: z)
    }
    static func frame(_ el: AXUIElement) -> CGRect? { rect(get(el, "AXPosition"), get(el, "AXSize")) }
    static func pid(_ el: AXUIElement) -> pid_t { var p: pid_t = 0; AXUIElementGetPid(el, &p); return p }
    static func isSecure(_ el: AXUIElement) -> Bool { string(get(el, "AXSubrole")) == "AXSecureTextField" }
    static func label(_ el: AXUIElement) -> String {
        for a in ["AXTitle", "AXDescription", "AXPlaceholderValue", "AXHelp", "AXIdentifier"] {
            let s = string(get(el, a)); if !s.isEmpty { return oneLine(s) }
        }
        return ""
    }
    static func actions(_ el: AXUIElement) -> [String] {
        var n: CFArray?
        return AXUIElementCopyActionNames(el, &n) == .success ? (n as? [String] ?? []) : []
    }
    static func at(_ p: CGPoint) -> AXUIElement? {
        var e: AXUIElement?
        return AXUIElementCopyElementAtPosition(AXUIElementCreateSystemWide(), Float(p.x), Float(p.y), &e) == .success ? e : nil
    }
    static func focused(_ app: NSRunningApplication) -> AXUIElement? {
        element(get(AXUIElementCreateApplication(app.processIdentifier), "AXFocusedUIElement"))
    }
}

/// Reads an app's front window into compact lines with ids that stay the same between reads.
final class Reader {
    private var ids: [AXKey: Int] = [:]
    private var els: [Int: AXUIElement] = [:]
    private var next = 1
    static let attrs = ["AXRole", "AXSubrole", "AXTitle", "AXDescription", "AXPlaceholderValue", "AXHelp", "AXValue",
                        "AXPosition", "AXSize", "AXEnabled", "AXSelected", "AXChildren"] as CFArray
    static let interactive: Set<String> = [
        "AXButton", "AXTextField", "AXTextArea", "AXCheckBox", "AXRadioButton", "AXPopUpButton", "AXMenuButton", "AXComboBox",
        "AXLink", "AXSlider", "AXMenuItem", "AXMenuBarItem", "AXTab", "AXDisclosureTriangle", "AXIncrementor", "AXSearchField",
    ]

    func element(_ id: Int) throws -> AXUIElement {
        guard let e = els[id] else { throw KError("no element [\(id)]; call look again") }
        return e
    }
    private func id(for el: AXUIElement) -> Int {
        let k = AXKey(el: el)
        if let i = ids[k] { return i }
        let i = next; next += 1; ids[k] = i; els[i] = el
        return i
    }

    func read(_ app: NSRunningApplication, limit: Int = 350, menus: Bool = false) throws -> Snapshot {
        guard AXIsProcessTrusted() else { throw KError("Accessibility permission is missing. Ask the user to run: wingmate doctor --request") }
        // Ids are never reused, so dropping old ones can only cause a clear "look again" error.
        if ids.count > 20_000 { ids.removeAll(); els.removeAll() }
        let root = AXUIElementCreateApplication(app.processIdentifier)
        AXUIElementSetMessagingTimeout(root, 0.7)
        AXUIElementSetAttributeValue(root, "AXManualAccessibility" as CFString, kCFBooleanTrue) // wakes up Electron apps
        func front() -> AXUIElement? {
            AX.element(AX.get(root, "AXFocusedWindow")) ?? AX.element(AX.get(root, "AXMainWindow")) ?? (AX.get(root, "AXWindows") as? [AXUIElement])?.first
        }
        var window = front()
        // An app that has just been opened needs a moment, more so when the Mac is busy.
        if window == nil, let born = app.launchDate {
            while window == nil, Date().timeIntervalSince(born) < 8 { usleep(100000); window = front() }
        }
        let bounds = window.flatMap(AX.frame)
        var nodes: [Node] = [], lines: [Line] = [], visited = 0, truncated = false
        let deadline = Date().addingTimeInterval(2.5)

        func walk(_ el: AXUIElement, depth: Int, clip: CGRect?) {
            if nodes.count >= limit || visited > 6000 || Date() > deadline { truncated = true; return }
            if depth > 60 { return }
            visited += 1
            var raw: CFArray?
            guard AXUIElementCopyMultipleAttributeValues(el, Self.attrs, [], &raw) == .success, let v = raw as [AnyObject]?, v.count == 12 else { return }
            let role = AX.string(v[0]), secure = AX.string(v[1]) == "AXSecureTextField"
            let frame = AX.rect(v[7], v[8])
            let isMenu = role.hasPrefix("AXMenu")
            // Skip what is scrolled out of view. Zero-sized groups can still hold visible children.
            if let f = frame, let c = clip, !isMenu, f.width > 0, f.height > 0, !f.intersects(c) { return }
            var label = ""
            for i in 2...5 where label.isEmpty { label = oneLine(AX.string(v[i])) }
            var value = secure ? "(hidden)" : oneLine(AX.string(v[6]))
            if role == "AXStaticText" && label.isEmpty { label = value; value = "" }
            let inter = Self.interactive.contains(role)
            let visible = (frame?.width ?? 0) > 0 && (frame?.height ?? 0) > 0
            if visible && (inter || !label.isEmpty || (!value.isEmpty && role != "AXScrollBar" && role != "AXValueIndicator")) {
                let i = id(for: el)
                var t = "[\(i)] " + (secure ? "SecureField" : String(role.dropFirst(role.hasPrefix("AX") ? 2 : 0)))
                if !label.isEmpty { t += " \"\(label)\"" }
                if !value.isEmpty && value != label { t += " = \"\(value)\"" }
                if (v[9] as? NSNumber)?.boolValue == false && inter { t += " (disabled)" }
                if (v[10] as? NSNumber)?.boolValue == true { t += " (selected)" }
                nodes.append(Node(id: i, el: el, role: role, label: label, value: value, frame: frame!))
                lines.append(Line(id: i, text: t))
            }
            guard let kids = v[11] as? [AXUIElement] else { return }
            let childClip = role == "AXScrollArea" ? (frame.map { f in clip.map { $0.intersection(f) } ?? f } ?? clip) : clip
            for k in kids { walk(k, depth: depth + 1, clip: childClip) }
        }
        if menus, let bar = AX.element(AX.get(root, "AXMenuBar")) { walk(bar, depth: 0, clip: nil) }
        if let window { walk(window, depth: 0, clip: bounds) }
        return Snapshot(app: app, window: window.map { oneLine(AX.string(AX.get($0, "AXTitle"))) } ?? "(no window)",
                        windowFrame: bounds, lines: lines, nodes: nodes, truncated: truncated)
    }
}

enum Apps {
    static func name(_ a: NSRunningApplication) -> String { a.localizedName ?? a.bundleIdentifier ?? "pid \(a.processIdentifier)" }
    /// Apps run outside a bundle have no id; the name keeps them identifiable.
    static func bundle(_ a: NSRunningApplication) -> String { a.bundleIdentifier ?? "unbundled." + name(a) }
    static func running() -> [NSRunningApplication] { NSWorkspace.shared.runningApplications.filter { $0.activationPolicy == .regular } }
    static func find(_ q: String?) throws -> NSRunningApplication {
        guard let q, !q.isEmpty else {
            guard let f = NSWorkspace.shared.frontmostApplication else { throw KError("no frontmost app") }
            return f
        }
        let l = q.lowercased(), all = running()
        if l.hasPrefix("pid:"), let n = Int32(l.dropFirst(4)) {
            guard let a = all.first(where: { $0.processIdentifier == n }) else { throw KError("no app with \(l)") }
            return a
        }
        // Two copies of one app can run (such as an automation browser): prefer the one the user has in front.
        let same = all.filter { name($0).lowercased() == l || $0.bundleIdentifier?.lowercased() == l }
        if same.count == 1 { return same[0] }
        if same.count > 1 {
            let order = stacking()
            return same.min { (order[$0.processIdentifier] ?? .max) < (order[$1.processIdentifier] ?? .max) }!
        }
        let part = all.filter { name($0).lowercased().contains(l) }
        guard part.count == 1 else {
            throw KError(part.isEmpty ? "\(q) is not running; use act with {\"do\":\"open\",\"app\":\"\(q)\"}"
                                      : "\(q) matches several apps: " + part.map(name).joined(separator: ", "))
        }
        return part[0]
    }
    /// How far forward each app's topmost normal window is; 0 is in front. Reads no window titles or contents.
    static func stacking() -> [pid_t: Int] {
        let all = CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements], kCGNullWindowID) as? [[String: Any]] ?? []
        var out: [pid_t: Int] = [:]
        for (i, w) in all.enumerated() where w[kCGWindowLayer as String] as? Int == 0 {
            if let p = w[kCGWindowOwnerPID as String] as? pid_t, out[p] == nil { out[p] = i }
        }
        return out
    }
    static func installed(_ q: String) -> URL? {
        if let u = NSWorkspace.shared.urlForApplication(withBundleIdentifier: q) { return u }
        guard !q.contains("/") else { return nil }
        let dirs = ["/Applications", "/System/Applications", "/Applications/Utilities", "/System/Applications/Utilities",
                    "/System/Library/CoreServices", NSHomeDirectory() + "/Applications"]
        for d in dirs {
            let items = (try? FileManager.default.contentsOfDirectory(atPath: d)) ?? []
            if let m = items.first(where: { $0.lowercased() == q.lowercased() + ".app" }) { return URL(fileURLWithPath: d + "/" + m) }
        }
        return nil
    }
}
