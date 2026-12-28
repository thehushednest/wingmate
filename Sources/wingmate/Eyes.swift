import AppKit
import Vision
import WingmateCore

/// Text found in a picture, for apps that do not describe their contents. Runs on this Mac, without the model.
struct Seen { let text: String, box: CGRect } // pixels of the screenshot, origin top-left

func readText(_ s: Shot) throws -> [Seen] {
    let r = VNRecognizeTextRequest()
    r.recognitionLevel = .accurate; r.usesLanguageCorrection = false
    let known = (try? r.supportedRecognitionLanguages()) ?? []
    r.recognitionLanguages = ["en-US", "id-ID"].filter(known.contains)
    try VNImageRequestHandler(cgImage: s.image).perform([r])
    let w = CGFloat(s.width), h = CGFloat(s.height)
    return (r.results ?? []).compactMap { o in
        guard let t = o.topCandidates(1).first, t.confidence > 0.3 else { return nil }
        let b = o.boundingBox
        return Seen(text: oneLine(t.string, max: 160), box: CGRect(x: b.minX * w, y: (1 - b.maxY) * h, width: b.width * w, height: b.height * h))
    }
}

extension AX {
    /// Walks "View > Developer > ..." without opening the menus on screen.
    static func menu(_ path: [String], in a: NSRunningApplication) throws -> AXUIElement {
        guard var at = element(get(AXUIElementCreateApplication(a.processIdentifier), "AXMenuBar")) else { throw KError("\(Apps.name(a)) has no menu bar") }
        for (i, want) in path.enumerated() {
            var kids = get(at, "AXChildren") as? [AXUIElement] ?? []
            if i > 0 { kids = kids.first.flatMap { get($0, "AXChildren") as? [AXUIElement] } ?? [] }
            let names = kids.map { label($0) }
            switch matchLabel(want, kind: nil, in: names.map { ("", $0) }) {
            case .one(let n): at = kids[n]
            case .many(let l): throw KError("menu \"\(want)\" matches several items: " + l.prefix(8).map { names[$0] }.joined(separator: ", "))
            case .none: throw KError("no menu item \"\(want)\"; there is: " + names.filter { !$0.isEmpty && !$0.hasPrefix("_NS:") }.prefix(40).joined(separator: ", "))
            }
        }
        return at
    }
}
