import Foundation

public struct KeyChord: Equatable {
    public var code: UInt16
    public var command = false, shift = false, option = false, control = false
    public var isReturn: Bool { code == 36 || code == 76 }
    public var isDelete: Bool { code == 51 || code == 117 }
    public var isSpace: Bool { code == 49 }

    /// US ANSI virtual key codes.
    static let codes: [String: UInt16] = [
        "a": 0, "s": 1, "d": 2, "f": 3, "h": 4, "g": 5, "z": 6, "x": 7, "c": 8, "v": 9, "b": 11, "q": 12, "w": 13,
        "e": 14, "r": 15, "y": 16, "t": 17, "1": 18, "2": 19, "3": 20, "4": 21, "6": 22, "5": 23, "=": 24, "9": 25,
        "7": 26, "-": 27, "8": 28, "0": 29, "]": 30, "o": 31, "u": 32, "[": 33, "i": 34, "p": 35, "l": 37, "j": 38,
        "'": 39, "k": 40, ";": 41, "\\": 42, ",": 43, "/": 44, "n": 45, "m": 46, ".": 47, "`": 50,
        "return": 36, "enter": 36, "tab": 48, "space": 49, "delete": 51, "backspace": 51, "escape": 53, "esc": 53,
        "forwarddelete": 117, "home": 115, "end": 119, "pageup": 116, "pagedown": 121,
        "left": 123, "right": 124, "down": 125, "up": 126,
        "f1": 122, "f2": 120, "f3": 99, "f4": 118, "f5": 96, "f6": 97, "f7": 98, "f8": 100, "f9": 101, "f10": 109,
        "f11": 103, "f12": 111,
    ]

    public init(_ text: String) throws {
        var parts = text.lowercased().split(separator: "+", omittingEmptySubsequences: true).map {
            $0.trimmingCharacters(in: .whitespaces)
        }
        guard let last = parts.popLast(), let c = Self.codes[last] else { throw KError("unknown key: \(text)") }
        code = c
        for p in parts {
            switch p {
            case "cmd", "command": command = true
            case "shift": shift = true
            case "opt", "option", "alt": option = true
            case "ctrl", "control": control = true
            default: throw KError("unknown modifier: \(p)")
            }
        }
    }
}

/// Splits text into pieces a single keyboard event can carry, without cutting an emoji in half.
public func typingChunks(_ text: String, limit: Int = 16) -> [String] {
    var out: [String] = [], cur = ""
    for ch in text.replacingOccurrences(of: "\r\n", with: "\n") {
        if ch == "\n" || ch == "\t" {
            if !cur.isEmpty { out.append(cur); cur = "" }
            out.append(String(ch))
        } else {
            if !cur.isEmpty && cur.utf16.count + String(ch).utf16.count > limit { out.append(cur); cur = "" }
            cur.append(ch)
        }
    }
    if !cur.isEmpty { out.append(cur) }
    return out
}
