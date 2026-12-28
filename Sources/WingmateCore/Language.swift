import NaturalLanguage

/// The language an answer is written in, as "id" or "en". Short or unclear text counts as the user's own language.
public func languageOf(_ t: String, usual: String) -> String {
    let own = String(usual.prefix(2)).lowercased(), r = NLLanguageRecognizer()
    r.languageHints = [NLLanguage(own): 0.6, .english: 0.3]
    r.processString(t)
    guard let (l, p) = r.languageHypotheses(withMaximum: 1).first, p > 0.6 else { return own }
    // Malay and Indonesian look the same to it.
    let code = l == .malay && own == "id" ? "id" : String(l.rawValue.prefix(2))
    return code != own && t.count < 8 ? own : code
}
