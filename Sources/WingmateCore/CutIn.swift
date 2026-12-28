import Foundation

private func words(_ s: String) -> [String] {
    s.lowercased().components(separatedBy: CharacterSet.alphanumerics.inverted.subtracting(CharacterSet(charactersIn: "'"))).filter { !$0.isEmpty }
}
/// How many words at the start are Wingmate's own sentence, picked up by the microphone.
private func echo(_ h: [String], _ s: [String]) -> Int {
    var best = 0
    for i in s.indices { var k = 0; while k < h.count, i + k < s.count, h[k] == s[i + k] { k += 1 }; best = max(best, k) }
    return best
}
private let hushes: Set<String> = ["stop", "berhenti", "tunggu", "sebentar", "cukup", "diam", "jangan", "bukan", "tidak", "wait", "no", "quiet", "enough", "hold"]

/// Did the user start talking while Wingmate speaks? One word to stop is enough; otherwise two words it is not saying itself.
public func cutsIn(_ heard: String, over said: String) -> Bool {
    let h = words(heard), s = words(said), mine = Set(s), new = h.dropFirst(echo(h, s)).filter { !mine.contains($0) }
    return new.count >= 2 || new.contains(where: hushes.contains)
}
/// The user's words, without a piece of Wingmate's sentence in front. Short matches stay: the user may use the same words.
public func withoutEcho(_ heard: String, of said: String) -> String {
    let n = echo(words(heard), words(said))
    guard n >= 3 else { return heard }
    return heard.split(whereSeparator: \.isWhitespace).dropFirst(n).joined(separator: " ")
}
/// "Stop" in the middle of an answer or of the work means be quiet, not goodbye.
public func onlyHush(_ s: String) -> Bool {
    let w = words(s)
    return w.count <= 4 && w.contains(where: hushes.contains) && w.allSatisfy { hushes.contains($0) || ["dulu", "ya", "eh", "dong", "deh", "please", "on"].contains($0) }
}
private let unfinished: Set<String> = ["dan", "terus", "lalu", "atau", "yang", "di", "ke", "dari", "untuk", "buat", "dengan", "sama", "karena", "kalau", "tapi", "supaya", "eh", "um", "hmm",
                                       "and", "or", "then", "the", "a", "to", "of", "for", "with", "in", "on", "because", "if", "but", "so"]
/// How long the user may be silent before the request counts as finished. Longer sentences come with longer pauses for thought.
public func pause(after heard: String) -> Double {
    let w = words(heard)
    if onlyHush(heard) { return 1 }
    if let l = w.last, unfinished.contains(l) { return 3.5 }
    return w.count <= 4 ? 1.6 : 2.3
}
/// Speech recognition may begin a new text after a pause and forget the first one. This puts them back together.
public struct Hearing {
    private var kept = "", now = "", ended = false
    public init() {}
    public var text: String { kept.isEmpty ? now : now.isEmpty ? kept : kept + " " + now }
    /// `end`: the recognizer says that this piece is complete.
    public mutating func add(_ t: String, end: Bool) {
        let a = words(now), b = words(t)
        guard !b.isEmpty else { return }
        if let x = a.first, ended ? !b.starts(with: a) : x != b[0] && b.count * 2 <= a.count { kept = text }
        now = t; ended = end
    }
}
