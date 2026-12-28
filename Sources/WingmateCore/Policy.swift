import Foundation

/// Decides what may run freely, what needs the user's OK, and what is refused.
/// Pure logic: no macOS UI calls, so it can be unit tested.
public struct Policy {
    public var noRead: Set<String>
    public var noAct: Set<String>
    public var confirmAlways: Bool

    static let defaultNoRead: Set<String> = [
        "com.apple.keychainaccess", "com.apple.passwords", "com.1password.1password",
        "com.agilebits.onepassword7", "com.bitwarden.desktop", "com.dashlane.dashlanephonefinal",
        "com.lastpass.lastpassmacdesktop", "org.keepassxc.keepassxc",
    ]
    /// Shells and editors would sidestep the agent's own command permissions; AI desktop apps and the
    /// system dialogs would let it approve its own requests.
    static let defaultNoAct: Set<String> = [
        "com.apple.terminal", "com.googlecode.iterm2", "dev.warp.warp-stable", "com.mitchellh.ghostty",
        "net.kovidgoyal.kitty", "org.alacritty", "io.alacritty", "com.github.wez.wezterm", "co.zeit.hyper",
        "com.apple.scripteditor2", "com.apple.automator", "com.apple.shortcuts",
        "com.microsoft.vscode", "com.todesktop.230313mzl4w4u92", "dev.zed.zed",
        "com.anthropic.claudefordesktop",
        "com.apple.systempreferences", "com.apple.securityagent", "com.apple.usernotificationcenter",
        "com.apple.coreservices.uiagent",
    ]
    static let messaging: Set<String> = [
        "com.apple.mobilesms", "com.apple.mail", "net.whatsapp.whatsapp", "ru.keepcoder.telegram",
        "org.telegram.desktop", "com.tdesktop.telegram", "com.tinyspeck.slackmacgap", "com.hnc.discord",
        "com.microsoft.teams2", "com.microsoft.outlook", "org.whispersystems.signal-desktop", "jp.naver.line.mac",
    ]
    static let riskyWords = [
        "send", "reply", "post", "publish", "share", "submit", "tweet", "delete", "erase", "remove", "discard",
        "trash", "pay", "buy", "purchase", "order", "checkout", "transfer", "confirm", "subscribe", "unsubscribe",
        "install", "shut down", "restart", "force quit", "matikan", "mulai ulang", "sign out", "log out", "reset", "authorize", "allow", "accept", "don't save", "overwrite", "replace",
        "kirim", "balas", "posting", "terbitkan", "publikasikan", "bagikan", "hapus", "buang", "bayar", "beli",
        "pesan sekarang", "konfirmasi", "langganan", "pasang", "keluar", "izinkan", "setuju", "timpa", "ganti",
    ]

    public init(noRead: [String] = [], noAct: [String] = [], allow: [String] = [], confirmAlways: Bool = false) {
        let allowed = Set(allow.map { $0.lowercased() })
        self.noRead = Self.defaultNoRead.union(noRead.map { $0.lowercased() }).subtracting(allowed)
        self.noAct = Self.defaultNoAct.union(noAct.map { $0.lowercased() }).subtracting(allowed)
        self.confirmAlways = confirmAlways
    }

    /// ~/.config/wingmate/config.json. A broken file is an error: silently ignoring it could drop a block the user set.
    public static func load(from url: URL) throws -> Policy {
        guard FileManager.default.fileExists(atPath: url.path) else { return Policy() }
        let obj = try JSONSerialization.jsonObject(with: Data(contentsOf: url))
        guard let d = obj as? [String: Any] else { throw KError("config.json must be a JSON object") }
        func list(_ k: String) throws -> [String] {
            guard let v = d[k] else { return [] }
            guard let l = v as? [String] else { throw KError("config.json: \(k) must be a list of bundle ids") }
            return l
        }
        let mode = d["confirm"] as? String ?? "risky"
        guard ["risky", "always"].contains(mode) else { throw KError("config.json: confirm must be risky or always") }
        return try Policy(noRead: list("blockReading"), noAct: list("blockActions"), allow: list("allowApps"),
                          confirmAlways: mode == "always")
    }

    public func canRead(_ bundle: String) -> Bool { !noRead.contains(bundle.lowercased()) }
    public func canAct(_ bundle: String) -> Bool { canRead(bundle) && !noAct.contains(bundle.lowercased()) }

    public static func isRisky(label: String) -> Bool {
        let s = label.lowercased().replacingOccurrences(of: "’", with: "'")
        return riskyWords.contains { w in
            s.range(of: "(?<![\\p{L}])" + NSRegularExpression.escapedPattern(for: w) + "(?![\\p{L}])",
                    options: .regularExpression) != nil
        }
    }

    /// Whether pressing this chord may send or delete something. `context` holds labels of the
    /// focused element and the window's default button, which Return would trigger.
    public static func isRisky(key: KeyChord, bundle: String, context: [String]) -> Bool {
        if key.isReturn {
            return messaging.contains(bundle.lowercased()) || key.command || key.control || context.contains(where: isRisky(label:))
        }
        if key.isSpace && !key.command { return context.contains(where: isRisky(label:)) }
        if key.isDelete && key.command { return true }
        return false
    }
}

public struct KError: Error, CustomStringConvertible {
    public let description: String
    public init(_ d: String) { description = d }
}
