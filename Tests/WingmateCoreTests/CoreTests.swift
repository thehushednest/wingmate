import XCTest
@testable import WingmateCore

final class CoreTests: XCTestCase {
    func testChatHelpers() throws {
        XCTAssertEqual(Chat.spoken("<think>hmm</think>\nHalo"), "Halo")
        XCTAssertEqual(Chat.spoken("lost start</think>Halo"), "Halo")
        XCTAssertEqual(Chat.spoken("<think>never closed"), "")
        XCTAssertEqual(try Chat.arguments("").count, 0)
        XCTAssertEqual((try Chat.arguments("{\"steps\":\"[{\\\"do\\\":\\\"wait\\\"}]\"}")["steps"] as? [Any])?.count, 1)
        XCTAssertThrowsError(try Chat.arguments("{oops"))
        let big = String(repeating: "x", count: 3000)
        var m: [[String: Any]] = [["role": "system", "content": "s"]]
        for i in 0..<4 { m += [["role": "user", "content": "q\(i)"], ["role": "assistant", "content": "", "tool_calls": [["id": "\(i)"]]], ["role": "tool", "tool_call_id": "\(i)", "content": big]] }
        let n = Chat.trimmed([["role": "user", "content": String(repeating: "x", count: 900)], ["role": "assistant", "content": "y"], ["role": "user", "content": "tulis"], ["role": "user", "content": ["z"]]], budget: 300)
        XCTAssertEqual(n.map { $0["content"] as? String }, ["tulis", nil])
        let t = Chat.trimmed(m, budget: 3600)
        XCTAssertEqual(t.first?["role"] as? String, "system")
        XCTAssertEqual(t[1]["role"] as? String, "user")
        XCTAssertEqual(t.last?["content"] as? String, big)
        XCTAssertEqual(Chat.trimmed(m, budget: 1_000_000).count, m.count)
    }
    func testRiskyLabels() {
        for s in ["Send", "Kirim pesan", "Delete…", "Don’t Save", "Bayar Rp50.000"] { XCTAssertTrue(Policy.isRisky(label: s), s) }
        for s in ["Sender name", "Postcode", "Cancel", "Batal", "Search"] { XCTAssertFalse(Policy.isRisky(label: s), s) }
    }
    func testBlockedApps() {
        let p = Policy()
        XCTAssertFalse(p.canRead("com.apple.Passwords"))
        XCTAssertTrue(p.canRead("com.apple.Terminal"))
        XCTAssertFalse(p.canAct("com.apple.Terminal"))
        XCTAssertFalse(p.canAct("com.anthropic.claudefordesktop"))
        XCTAssertTrue(p.canAct("com.apple.TextEdit"))
        XCTAssertTrue(Policy(allow: ["com.microsoft.VSCode"]).canAct("com.microsoft.VSCode"))
    }
    func testReturnIsRiskyWhereItSends() throws {
        let r = try KeyChord("return")
        XCTAssertTrue(Policy.isRisky(key: r, bundle: "net.whatsapp.WhatsApp", context: []))
        XCTAssertFalse(Policy.isRisky(key: r, bundle: "com.apple.TextEdit", context: ["Body"]))
        XCTAssertTrue(Policy.isRisky(key: r, bundle: "com.apple.Safari", context: ["Pay now"]))
        XCTAssertTrue(Policy.isRisky(key: try KeyChord("cmd+backspace"), bundle: "com.apple.finder", context: []))
    }
    func testKeys() throws {
        let k = try KeyChord("Cmd+Shift+T")
        XCTAssertEqual(k.code, 17); XCTAssertTrue(k.command && k.shift); XCTAssertFalse(k.option)
        XCTAssertThrowsError(try KeyChord("hyper+t")); XCTAssertThrowsError(try KeyChord("cmd+nope"))
    }
    func testChunksKeepEmojiWhole() {
        let s = "Halo dunia 👩‍👩‍👧‍👦 apa kabar\nbaris dua"
        let c = typingChunks(s)
        XCTAssertEqual(c.joined(), s); XCTAssertTrue(c.contains("\n"))
        XCTAssertTrue(c.contains { $0.contains("👩‍👩‍👧‍👦") })
    }
    func testDiff() {
        let a = [Line(id: 1, text: "a"), Line(id: 2, text: "b")]
        XCTAssertEqual(diffLines(old: a, new: a), "(no visible change)")
        XCTAssertEqual(diffLines(old: a, new: [Line(id: 1, text: "A"), Line(id: 3, text: "c")]), "~ A\n+ c\n- gone: [2]")
    }
    func testBrokenConfigIsAnError() throws {
        let u = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try Data("{oops".utf8).write(to: u); defer { try? FileManager.default.removeItem(at: u) }
        XCTAssertThrowsError(try Policy.load(from: u))
    }
    func testRoutineFillsValuesOnce() throws {
        let r = try Routine(name: "greet", about: "", app: "TextEdit", steps: [["do": "type", "text": "Hi {{who}}, {{msg}}", "count": 2]])
        XCTAssertEqual(r.params, ["who", "msg"])
        let f = try r.filled(["who": "{{msg}}", "msg": "ok"])
        XCTAssertEqual(f.steps[0]["text"] as? String, "Hi {{msg}}, ok"); XCTAssertEqual(f.steps[0]["count"] as? Int, 2)
        XCTAssertThrowsError(try r.filled(["who": "a"])); XCTAssertThrowsError(try r.filled(["who": "a", "msg": "b", "x": "c"]))
    }
    func testRoutineRejectsFragileStepsAndBadNames() {
        XCTAssertThrowsError(try Routine(name: "a", about: "", app: nil, steps: [["do": "click", "id": 3]]))
        XCTAssertThrowsError(try Routine(name: "../x", about: "", app: nil, steps: [["do": "wait"]]))
    }
    func testRoutineStore() throws {
        let d = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: d) }
        let st = RoutineStore(dir: d), r = try Routine(name: "a-b", about: "x", app: "Notes", steps: [["do": "click", "target": "New {{k}}"]])
        try st.save(r, replace: false)
        XCTAssertThrowsError(try st.save(r, replace: false)); XCTAssertNoThrow(try st.save(r, replace: true))
        XCTAssertEqual(try st.load("a-b").app, "Notes"); XCTAssertEqual(st.list(), "a-b (k): x")
        XCTAssertThrowsError(try st.load("../a-b"))
    }
    func testMatchNeverGuesses() {
        let l = [(role: "AXButton", label: "Save"), (role: "AXButton", label: "Save As"), (role: "AXLink", label: "Save As")]
        XCTAssertEqual(matchLabel("save", kind: nil, in: l), .one(0))
        XCTAssertEqual(matchLabel("save as", kind: nil, in: l), .many([1, 2]))
        XCTAssertEqual(matchLabel("save as", kind: "Link", in: l), .one(2))
        XCTAssertEqual(matchLabel("open", kind: nil, in: l), .none)
    }
    func testWatchFiresOnNewTextOnly() throws {
        var w = try Watch(["rules": [["when": "Ready", "steps": [["do": "wait"]], "times": 2]]], baseline: ["[1] ready"])
        XCTAssertEqual(w.fire(["[1] ready"]), [])
        XCTAssertEqual(w.fire(["[1] ready", "[2] Ready now"]), [0])
        XCTAssertEqual(w.fire(["[1] ready", "[2] Ready now"]), []); XCTAssertFalse(w.finished([]))
        XCTAssertEqual(w.fire([]), []); XCTAssertEqual(w.fire(["[1] ready"]), [0]); XCTAssertTrue(w.finished([]))
        XCTAssertEqual(w.fire(["[9] ready"]), [])
    }
    func testCutShortReadingDoesNotRefire() throws {
        var w = try Watch(["rules": [["when": "ready", "steps": [["do": "wait"]]]]], baseline: ["[1] ready"])
        XCTAssertEqual(w.fire([], complete: false), []); XCTAssertEqual(w.fire(["[1] ready"]), [])
    }
    func testWatchValidation() {
        XCTAssertThrowsError(try Watch([:], baseline: []))
        XCTAssertThrowsError(try Watch(["rules": [["when": "a", "steps": [["do": "watch"]]]]], baseline: []))
    }
    func testRoutineReachesIntoRules() throws {
        let ok: [String: Any] = ["do": "watch", "rules": [["when": "{{w}}", "steps": [["do": "click", "target": "OK"]]]]]
        let r = try Routine(name: "a", about: "", app: "Notes", steps: [ok])
        XCTAssertEqual(r.params, ["w"])
        XCTAssertEqual((try r.filled(["w": "hi"]).steps[0]["rules"] as? [[String: Any]])?[0]["when"] as? String, "hi")
        XCTAssertThrowsError(try Routine(name: "a", about: "", app: nil, steps: [["do": "watch", "rules": [["when": "x", "steps": [["do": "click", "id": 1]]]]]]))
    }
    func testAgentNames() {
        XCTAssertEqual(["claude-code", "claude-ai", "codex-mcp-client", "lmstudio", "LM_Studio", "my-bot", "", "a\nb"].map(agentName), ["Claude", "Claude", "Codex", "LM Studio", "LM Studio", "my-bot", "AI", "ab"])
    }
    func testCutIn() {
        let own = "Oke, saya buka Safari dan cari resepnya."
        for t in ["oke saya buka", "saya buka safari", "Oke saya buka Safari dan cari resep", "", "safari"] { XCTAssertFalse(cutsIn(t, over: own), t) }
        for t in ["stop", "tunggu", "oke saya buka tunggu dulu", "bukan, buka Chrome aja", "Safari dan cari musik jazz"] { XCTAssertTrue(cutsIn(t, over: own), t) }
        XCTAssertEqual(withoutEcho("oke saya buka tunggu dulu", of: own), "tunggu dulu")
        XCTAssertEqual(withoutEcho("buka Safari versi baru", of: own), "buka Safari versi baru")
        XCTAssertTrue(onlyHush("Stop dulu.")); XCTAssertFalse(onlyHush("stop buka Chrome")); XCTAssertFalse(onlyHush(""))
    }
    func testSentences() {
        XCTAssertEqual(sentences("Oke. Saya buka Safari sekarang. Ada 3.500 hasil, mau yang mana?"), ["Oke. Saya buka Safari sekarang.", "Ada 3.500 hasil, mau yang mana?"])
        XCTAssertEqual(sentences("Sudah selesai semua. Oke."), ["Sudah selesai semua. Oke."])
        XCTAssertEqual(sentences("…"), []); XCTAssertEqual(sentences("Halo"), ["Halo"])
    }
    func testLanguage() {
        for t in ["Oke, saya buka Safari.", "Halo, saya siap. Mau dibantu apa?", "Sudah saya kirim ke Google Drive.", "Oke.", "Hasilnya 15.000.", "Ada tiga file di folder Downloads.", "Sudah. Judulnya Breaking Bad."] { XCTAssertEqual(languageOf(t, usual: "id-ID"), "id", t) }
        for t in ["Okay, I'm opening Safari now.", "There are three recipes on the screen. Which one do you want?"] { XCTAssertEqual(languageOf(t, usual: "id-ID"), "en", t) }
        XCTAssertEqual(languageOf("これは日本語の文章です。今日は天気がいいです。", usual: "id-ID"), "ja")
    }
    func testPauses() {
        XCTAssertTrue(cutsIn("yang satunya aja", over: "")); XCTAssertTrue(cutsIn("stop", over: "")); XCTAssertFalse(cutsIn("ya", over: ""))
        XCTAssertTrue(onlyHush("eh tunggu dulu")); XCTAssertFalse(onlyHush("ya")); XCTAssertFalse(onlyHush("eh yang satunya aja"))
        XCTAssertLessThan(pause(after: "Stop dulu"), pause(after: "Buka Safari"))
        XCTAssertLessThan(pause(after: "Buka Safari"), pause(after: "Buka Safari dan cari resep rendang"))
        XCTAssertGreaterThan(pause(after: "Buka Safari terus"), 3)
        // A new text after a pause is added; a growing or corrected text replaces the old one.
        var h = Hearing(); for t in ["Buka", "Buka Safari dan", "Buka Safari dan cari resep", "terus", "terus simpan di Notes"] { h.add(t, end: false) }
        XCTAssertEqual(h.text, "Buka Safari dan cari resep terus simpan di Notes")
        h = Hearing(); h.add("Buka Safari", end: true); h.add("cari resep rendang", end: false); XCTAssertEqual(h.text, "Buka Safari cari resep rendang")
        h = Hearing(); h.add("Buka Safari", end: true); h.add("Buka Safari dan cari resep", end: false); XCTAssertEqual(h.text, "Buka Safari dan cari resep")
        h = Hearing(); h.add("Buka Safari", end: true); h.add("Buka", end: false); h.add("Buka Notes", end: false); XCTAssertEqual(h.text, "Buka Safari Buka Notes")
        h = Hearing(); h.add("Hai Safari", end: false); h.add("Buka Safari dan", end: false); XCTAssertEqual(h.text, "Buka Safari dan")
    }
    func testActivity() throws {
        let u = FileManager.default.temporaryDirectory.appendingPathComponent("wm-\(UUID().uuidString).log"), l = ActivityLog(file: u)
        defer { l.clear() }
        XCTAssertEqual(l.last(5), [])
        for i in 1...12 { l.add(Activity(who: "Codex", app: "Notes", what: "Step \(i)", ok: true)) }
        XCTAssertEqual(l.last(2).map(\.what), ["Step 11", "Step 12"])
        XCTAssertEqual(try FileManager.default.attributesOfItem(atPath: u.path)[.posixPermissions] as? Int, 0o600)
        // A damaged line does not hide the others.
        let h = try FileHandle(forWritingTo: u); h.seekToEndOfFile(); h.write(Data("{broken\n".utf8)); try h.close()
        l.add(Activity(who: "Codex", app: "", what: "Last", ok: false)); XCTAssertEqual(l.last(3).map(\.what), ["Step 12", "Last"])
        l.trim(4); XCTAssertLessThanOrEqual(l.last(100).count, 4); XCTAssertEqual(l.last(1)[0].what, "Last")
    }
    func testPicks() {
        XCTAssertEqual(Pick("claude/opus"), Pick(.claude, "opus")); XCTAssertEqual(Pick("codex/"), Pick(.codex))
        XCTAssertEqual(Pick("lmstudio/qwen/qwen3-30b")?.model, "qwen/qwen3-30b"); XCTAssertEqual(Pick("lmstudio/qwen/qwen3-30b")?.id, "lmstudio/qwen/qwen3-30b")
        for bad in ["", "sonnet", "else/x"] { XCTAssertNil(Pick(bad), bad) }
        XCTAssertEqual(chatModels(Data(#"{"data":[{"id":"qwen3:30b"},{"id":"nomic-embed-text"},{"id":"gemma3"}]}"#.utf8)), ["gemma3", "qwen3:30b"])
        XCTAssertNil(chatModels(Data("404 page not found".utf8))); XCTAssertNil(chatModels(Data(#"{"ok":true}"#.utf8)))
    }
    func testRoutineList() throws {
        let d = FileManager.default.temporaryDirectory.appendingPathComponent("wm-\(UUID().uuidString)"), s = RoutineStore(dir: d)
        defer { try? FileManager.default.removeItem(at: d) }
        XCTAssertTrue(s.all().isEmpty)
        try s.save(Routine(name: "b", about: "", app: "Notes", steps: [["do": "wait"]]), replace: false)
        try s.save(Routine(name: "a", about: "", app: "Notes", steps: [["do": "type", "text": "{{judul}}"]]), replace: false)
        try Data("nope".utf8).write(to: d.appendingPathComponent("c.json"))
        XCTAssertEqual(s.all().map(\.name), ["a", "b"]); XCTAssertEqual(s.all()[0].params, ["judul"])
        XCTAssertThrowsError(try s.remove("../a"))
    }
}
