import Foundation

/// Cuts an answer into sentences, so the first one can be spoken while the rest is still being made. Very short ones join the next.
public func sentences(_ t: String) -> [String] {
    var out: [String] = [], now = ""
    let c = Array(t)
    for (i, x) in c.enumerated() {
        now.append(x)
        let last = i + 1 == c.count, gap = last || c[i + 1].isWhitespace
        if (x == "\n" || (".!?…".contains(x) && gap)), now.trimmingCharacters(in: .whitespacesAndNewlines).count >= 12 { out.append(now); now = "" }
        else if now.count > 160, x == "," && gap { out.append(now); now = "" }
    }
    out.append(now)
    out = out.map { $0.trimmingCharacters(in: .whitespacesAndNewlines) }.filter { $0.contains { $0.isLetter || $0.isNumber } }
    if out.count > 1, out[out.count - 1].count < 12 { let l = out.removeLast(); out[out.count - 1] += " " + l }
    return out
}
