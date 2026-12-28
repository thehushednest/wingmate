import AppKit
import AVFoundation
import Carbon.HIToolbox
import Speech
import WingmateCore

/// The app with the small window. Start is the main switch: before it, no assistant can see or do anything.
/// With the microphone on it is a conversation: it listens, works, answers out loud and listens again.
/// Control+Option+Space asks one thing without starting a conversation, or cuts in.
final class Talk: NSObject, NSApplicationDelegate, AVSpeechSynthesizerDelegate {
    var config: VoiceConfig, voiceProgram: Voice?, runner: Process?, seenActivity = Date.distantPast
    let hud = HUD(), face: Face, bubble: Bubble, speaker = AVSpeechSynthesizer(), audio = Audio(), pack = Pack()
    lazy var brain: Mind = newBrain()
    /// What was said before the user chose another AI, for its first request.
    var earlier = ""
    private var brains = 0
    func newBrain() -> Mind {
        brains += 1; let mine = brains
        // The last words of an AI that was replaced are not for this conversation.
        return makeMind(config) { [weak self] e in DispatchQueue.main.async { if let self, self.brains == mine { self.on(e) } } }
    }
    var item: NSStatusItem!, request: SFSpeechAudioBufferRecognitionRequest?, task: SFSpeechRecognitionTask?
    var quiet: Timer?, heard = "", front = "", pending: String?, mute: Bool
    var on = false, once = false, halted = false, cutting = false, spoken = 0, heardAt = Date(), failures = 0, setup: Timer?, askedFor = Set<Permit>()
    private lazy var away = Away(note: "Wingmate is working.\nThis Mac locks when touched.")
    /// The sound for "your turn" plays when the turn changes, not each time silence restarts the listening.
    private var cue = true
    /// While Wingmate speaks in a conversation: what it is saying, and the listener that notices the user cutting in.
    private var saying = "", over: SFSpeechAudioBufferRecognitionRequest?, overTask: SFSpeechRecognitionTask?, barged = false
    private var leaving: Timer?, watching: Timer?
    /// A voice the user is trying out in Setup.
    var sample: NSSound?
    private var live: Bool { on && !once && face.mic }
    /// A forgotten conversation should not keep the microphone open forever.
    static let patience: TimeInterval = 180
    static let goodbyes: Set<String> = ["selesai", "berhenti", "sudah cukup", "stop", "goodbye", "that's all"]
    init(_ c: VoiceConfig) {
        voiceProgram = Voice(c.speaker.command); config = c; mute = !c.speak; face = Face(language: c.language); bubble = Bubble(face)
        super.init()
        speaker.delegate = self
        audio.started = { [weak self] in if self?.face.preparing == true { self?.face.preparing = false } }
        face.start = { [weak self] in self?.begin() }
        face.stop = { [weak self] in self?.end() }
        face.cut = { [weak self] in self?.toggle() }
        face.ask = { $0.ask(settings: false) }
        face.talk = { [weak self] in self?.switchMic() }
        face.connect = { [weak self] name in
            guard let self else { return }
            if ["Ollama", "LM Studio", "Jan"].contains(name) { self.open(.guide); self.face.text = "Start \(name) and choose its model under Your AI."; self.bubble.fit(); return }
            // Any AI that may edit its own settings can do the rest.
            NSPasteboard.general.clearContents()
            NSPasteboard.general.setString("Connect yourself to Wingmate. Add an MCP server named \"wingmate\" to your own settings, with the command \(NSHomeDirectory())/.local/bin/wingmate and the argument mcp. Change nothing else. Then tell me how to restart you.", forType: .string)
            self.face.text = "Copied. Paste it into \(name), then restart \(name)."; self.bubble.fit()
        }
        face.away = { [weak self] in self?.leave() }
        face.shrink = { [weak self] in guard let self else { return }; self.bubble.release(); self.face.dressing = false; self.face.small = true; self.bubble.fit() }
        // Nothing may listen or work without a window that shows it.
        face.close = { [weak self] in guard let self else { return }; self.end(); self.bubble.release(); self.bubble.hide(); self.face.small = false; self.face.dressing = false }
        away.ended = { [weak self] e in
            guard let self else { return }
            self.end(e == .quiet ? "The Mac was locked after \(Away.text(Away.minutes)) without work. Press Start to go on."
                                 : "The Mac was locked and your AI stopped. Press Start to go on.")
        }
        panels()
        face.typed = { [weak self] t in self?.typed(t) }
        face.mic = UserDefaults.standard.bool(forKey: "mic")
        if face.mic, !mute { voiceProgram?.warmUp() }
        face.text = "Press Start to let your AI work."
    }

    func applicationDidFinishLaunching(_ n: Notification) {
        item = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
        item.button?.image = Wing.menuBar
        let m = NSMenu()
        for (t, a, k) in [("Start", #selector(begin), ""), ("Show Window", #selector(showBubble), ""),
                          ("Ask Once   ⌃⌥Space", #selector(toggle), ""), ("Type a Request…", #selector(typeIt), "t"),
                          ("Away Mode", #selector(leave), ""), ("Stop", #selector(stopAll), "."), ("Mute Replies", #selector(muteIt), ""),
                          ("Setup Guide", #selector(guide), ""), ("Request Permissions", #selector(permissions), ""), ("Quit Wingmate", #selector(bye), "q")] {
            let i = m.addItem(withTitle: t, action: a, keyEquivalent: k); i.target = self
            if a == #selector(muteIt) { i.state = mute ? .on : .off }
        }
        m.addItem(.separator()); m.addItem(withTitle: "Version \(wingmate.version)", action: nil, keyEquivalent: "").isEnabled = false
        item.menu = m
        var spec = EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyPressed)), ref: EventHotKeyRef?
        InstallEventHandler(GetApplicationEventTarget(), { _, _, me in
            Unmanaged<Talk>.fromOpaque(me!).takeUnretainedValue().toggle(); return noErr
        }, 1, &spec, Unmanaged.passUnretained(self).toOpaque(), nil)
        let ok = RegisterEventHotKey(UInt32(kVK_Space), UInt32(controlKey | optionKey), EventHotKeyID(signature: 0x574E474D, id: 1), GetApplicationEventTarget(), 0, &ref)
        if ok != noErr { hud.show("Another app uses ⌃⌥Space. Use Wingmate's small window instead.", fade: 5) }
        if !UserDefaults.standard.bool(forKey: "guided") { guide() }
        Agent.diary.trim(300)
        showBubble()
        DistributedNotificationCenter.default().addObserver(self, selector: #selector(showBubble), name: showNote, object: nil)
        DistributedNotificationCenter.default().addObserver(self, selector: #selector(permissions), name: setupNote, object: nil)
        DistributedNotificationCenter.default().addObserver(self, selector: #selector(knock), name: knockNote, object: nil)
        DistributedNotificationCenter.default().addObserver(self, selector: #selector(escaped), name: stopNote, object: nil)
        if CommandLine.arguments.contains("--knock") { knock() }
        if CommandLine.arguments.contains("--setup") { permissions() }
        brain.warmUp()
        links(); let t = Timer(timeInterval: 1, repeats: true) { [weak self] _ in self?.links() }
        RunLoop.main.add(t, forMode: .common); watching = t
    }
    func applicationWillTerminate(_ n: Notification) { away.abandon(); runner?.terminate(); pack.cancel(); brain.quit(); voiceProgram?.quit() }

    func set(_ p: Face.Phase, _ text: String? = nil) {
        face.phase = p
        if p != .listening { face.level = 0; cue = true }
        if [.off, .ready, .setup].contains(p) { endOver(); audio.stop() }
        if let text { face.text = text }
        face.steer = p == .working && live
        if p == .working { bubble.release(); overhear() }
        Glow.shared.set(p == .working ? .busy : on ? .calm : .off)
        DispatchQueue.main.async { self.bubble.fit() }
    }
    private var here: [String] = [], looked = Date.distantPast
    /// The AIs on this Mac: green for the one that answers and for each that has Wingmate open, red for the others.
    private func links() {
        let quiet = Sound.silent
        if quiet != face.silent { face.silent = quiet; DispatchQueue.main.async { self.bubble.fit() } }
        refresh()
        if Date().timeIntervalSince(looked) > 10 { looked = Date(); here = Finder.installed() }
        var now = Links.now()
        let e = config.pick.engine
        if e != .own, e.address != nil || here.contains(e.agent) { now.insert(e.agent) }
        let all = here + now.sorted().filter { !here.contains($0) }
        let new = all.map { (name: $0, on: now.contains($0)) }
        if !new.elementsEqual(face.links, by: ==) { face.links = new; DispatchQueue.main.async { self.bubble.fit() } }
    }
    /// The hands need a moment to let go of the mouse, so away mode starts after a countdown.
    @objc private func leave() {
        guard !away.on, leaving == nil else { return }
        if !on || once { begin() }
        guard on, !once else { return }
        var left = 5; bubble.show()
        let count = { [weak self] in
            guard let self else { return }
            guard self.on else { self.leaving?.invalidate(); self.leaving = nil; return }
            if left == 0 {
                self.leaving?.invalidate(); self.leaving = nil
                if let why = self.away.start() { self.face.text = why } else { self.face.text = "" }
            } else { self.face.text = "Black screen in \(left) seconds. Let go of the mouse and keyboard." }
            self.bubble.fit(); left -= 1
        }
        count()
        let t = Timer(timeInterval: 1, repeats: true) { _ in count() }; RunLoop.main.add(t, forMode: .common); leaving = t
    }
    @objc private func showBubble() { whole() }
    /// Brings back the whole window, also when it was small or closed.
    func whole() { face.small = false; bubble.show() }
    func applicationShouldHandleReopen(_ a: NSApplication, hasVisibleWindows: Bool) -> Bool { whole(); return false }
    /// Asks for what is missing, one permission at a time, and starts as soon as the needed ones are there.
    @objc func permissions() { askedFor = []; prepare(thenStart: false) }
    /// An assistant tried to work while everything is off.
    @objc private func knock() {
        guard !on, face.phase == .off else { return bubble.show() }
        set(.off, "An AI wants to work. Press Start to allow it."); whole()
    }
    @objc private func escaped() { if on { end("Stopped. Press Start to go on.") } }
    private func power(_ p: Bool) { on = p; if !p { once = false }; Power.set(p) }
    private func switchMic() {
        face.mic.toggle(); if face.mic, !mute { voiceProgram?.warmUp() }
        UserDefaults.standard.set(face.mic, forKey: "mic")
        guard on, !once else { return }
        if face.mic { heardAt = Date(); failures = 0; face.text = "Go ahead, I'm listening."; if face.phase == .working { set(.working, "") } else { begin() } }
        else if face.phase == .listening { endListening(); set(.ready, "Microphone off. Your AI may still work.") }
        else { endOver(); if spoken == 0 { audio.stop() }; face.steer = false; face.barge = false }
    }
    private func prepare(thenStart: Bool) {
        Permit.talking = face.mic; whole(); set(.setup); setup?.invalidate()
        let check = { [weak self] in
            guard let self else { return }
            Permit.talking = self.face.mic; let m = Permit.missing
            if m != self.face.missing { self.face.missing = m; self.bubble.fit() }
            if m.isEmpty || (thenStart && Permit.ready && self.askedFor.contains(.screen)) {
                self.setup?.invalidate(); self.setup = nil
                thenStart ? self.begin() : self.set(self.on ? .ready : .off, "All permissions are set. Press Start.")
            } else if let next = m.first(where: { $0.needed || !self.askedFor.contains($0) }), !self.askedFor.contains(next) {
                self.askedFor.insert(next); next.ask()
            }
        }
        setup = Timer.scheduledTimer(withTimeInterval: 1, repeats: true) { _ in check() }
        check()
    }
    @objc private func begin() {
        Permit.talking = face.mic
        guard Permit.ready else { return prepare(thenStart: true) }
        setup?.invalidate(); setup = nil
        if on { return next() }
        power(true); halted = false; heardAt = Date(); failures = 0
        bubble.show()
        guard live else { return set(.ready, "On. Your AI may work now.") }
        set(.speaking)
        let hello = face.spoken("Halo, saya siap. Mau dibantu apa?", "Hi, I'm ready. What can I do?")
        face.text = ""; face.add(hello, mine: false); say(hello); next()
    }
    private func end(_ bye: String? = nil) {
        power(false); setup?.invalidate(); setup = nil
        endListening(); pending = nil; spoken = 0; hush(); cut(); halted = true
        set(.off, bye ?? "See you.")
    }
    /// The stopped turn still reports back once, and that must not look like a failure.
    private func cut() { runner?.terminate(); if brain.busy { cutting = true; brain.interrupt() } }
    /// Decides what comes next in a conversation once the AI is done and nothing is being read out.
    func next() {
        guard spoken == 0, !brain.busy, runner == nil, request == nil else { return }
        if once || !on { power(false); return set(.off) }
        guard live else { return set(.ready) }
        if Date().timeIntervalSince(heardAt) > Self.patience {
            return deaf("Microphone off for now. Your AI may still work.")
        }
        listen()
    }
    func speechSynthesizer(_ s: AVSpeechSynthesizer, didFinish u: AVSpeechUtterance) { quieter() }
    func speechSynthesizer(_ s: AVSpeechSynthesizer, didCancel u: AVSpeechUtterance) { quieter() }
    private func quieter() {
        DispatchQueue.main.async { [self] in
            spoken = max(0, spoken - 1)
            if spoken == 0 { saying = ""; endOver() }
            guard spoken == 0, request == nil, !halted else { return }
            if brain.busy { set(.working) } else { heardAt = max(heardAt, Date().addingTimeInterval(-60)); next() }
        }
    }
    @objc private func bye() { NSApp.terminate(nil) }
    @objc private func muteIt(_ i: NSMenuItem) { mute.toggle(); i.state = mute ? .on : .off; if mute { hush() } }
    @objc private func stopAll() {
        end("Stopped.")
    }
    @objc private func typeIt() {
        if face.phase == .setup { return whole() }
        open(.chat); whole(); face.typing += 1
    }
    /// A typed message works like a spoken one: it also cuts in on an answer or on work.
    private func typed(_ t: String) {
        bubble.release()
        guard AXIsProcessTrusted() else { return prepare(thenStart: false) }
        endListening(); heard = ""; barged = false; heardAt = Date(); hush(); cut()
        noteFront(); single(); send(t)
    }
    /// One request without Start is the user's own wish, so it switches on just for that.
    func single() { if !on { power(true); once = true } }
    private func noteFront() { front = NSWorkspace.shared.frontmostApplication.map(Apps.name) ?? "" }

    /// The same shortcut starts, finishes, and cuts in: pressing it while the AI works stops that turn and listens.
    @objc private func toggle() {
        if request != nil { return submit() }
        bubble.show(); heardAt = Date(); failures = 0
        hush()
        cut()
        noteFront()
        SFSpeechRecognizer.requestAuthorization { s in
            AVCaptureDevice.requestAccess(for: .audio) { mic in
                DispatchQueue.main.async {
                    guard s == .authorized, mic, AXIsProcessTrusted() else { return self.prepare(thenStart: false) }
                    self.single()
                    self.listen()
                }
            }
        }
    }
    private func listen() {
        guard request == nil else { return }
        guard let rec = SFSpeechRecognizer(locale: Locale(identifier: config.language)), rec.isAvailable else {
            return deaf("Speech recognition for \(config.language) is not available.")
        }
        endOver()
        do { try audio.start(live ? .both : .listen) }
        catch is Audio.NoMicrophone { return deaf("No microphone found.") }
        catch { return deaf("Microphone failed: " + error.localizedDescription) }
        let r = microphone(rec)
        request = r; heard = ""; hearing = Hearing(); barged = false; let began = Date()
        set(.listening, live ? nil : "")
        if cue { cue = false; Sound.yourTurn() }
        wait(8)
        task = rec.recognitionTask(with: r) { [weak self] res, err in
            DispatchQueue.main.async { self?.got(r, res, err, began, "") }
        }
    }
    private func microphone(_ rec: SFSpeechRecognizer) -> SFSpeechAudioBufferRecognitionRequest {
        let r = SFSpeechAudioBufferRecognitionRequest()
        r.shouldReportPartialResults = true
        // App names are often English in the middle of another language.
        r.contextualStrings = Self.names
        r.requiresOnDeviceRecognition = rec.supportsOnDeviceRecognition
        audio.sink = { [weak self] b in
            r.append(b)
            let l = Self.loudness(b)
            DispatchQueue.main.async { if self?.request === r { self?.face.level = l } }
        }
        return r
    }
    private func got(_ r: SFSpeechAudioBufferRecognitionRequest, _ res: SFSpeechRecognitionResult?, _ err: Error?, _ began: Date, _ own: String) {
        guard request === r else { return }
        if let res, !res.bestTranscription.formattedString.isEmpty {
            hearing.add(res.bestTranscription.formattedString, end: res.speechRecognitionMetadata != nil)
            heard = withoutEcho(hearing.text, of: own)
            heardAt = Date(); failures = 0
            face.text = "“\(heard)”"; bubble.fit(); wait(pause(after: heard))
            if res.isFinal { submit() }
        } else if err != nil {
            // Silence also ends with an error. Only quick, repeated ones mean that listening is broken.
            if Date().timeIntervalSince(began) < 1 { failures += 1 }
            submit()
        }
    }
    /// Listens while Wingmate speaks or works. When the user starts talking, Wingmate is silent and stops at once, and the same listener goes on, so no word is lost.
    private func overhear() {
        guard live, over == nil, request == nil, spoken > 0 ? audio.duplex : face.phase == .working, let rec = SFSpeechRecognizer(locale: Locale(identifier: config.language)), rec.isAvailable else { return }
        if spoken == 0 { try? audio.start(.both) }
        let r = microphone(rec), began = Date()
        over = r; hearing = Hearing()
        overTask = rec.recognitionTask(with: r) { [weak self] res, err in
            DispatchQueue.main.async {
                guard let self else { return }
                guard self.over === r else { return self.got(r, res, err, began, self.own) }
                if let res { self.hearing.add(res.bestTranscription.formattedString, end: res.speechRecognitionMetadata != nil) }
                if res != nil, cutsIn(self.hearing.text, over: self.saying) {
                    self.own = self.saying
                    self.over = nil; self.request = r; self.task = self.overTask; self.overTask = nil
                    self.barged = true; self.pending = nil
                    self.hush(); self.cut(); self.noteFront(); self.set(.listening); self.cue = false
                    self.got(r, res, err, began, self.own)
                } else if err != nil || res?.isFinal == true {
                    self.endOver()
                    DispatchQueue.main.asyncAfter(deadline: .now() + 0.5) { self.overhear() }
                }
            }
        }
    }
    private static let names: [String] = {
        let fm = FileManager.default
        let apps = ["/Applications", NSHomeDirectory() + "/Applications", "/System/Applications"].flatMap { (try? fm.contentsOfDirectory(atPath: $0)) ?? [] }
        return ["Wingmate", "Google Drive", "Gmail", "YouTube", "WhatsApp", "screenshot", "download", "upload", "folder", "tab"] + apps.filter { $0.hasSuffix(".app") }.map { String($0.dropLast(4)) }.prefix(85)
    }()
    private var own = "", hearing = Hearing()
    private func endOver() {
        guard over != nil else { return }
        over?.endAudio(); overTask?.cancel(); over = nil; overTask = nil
        if request == nil { audio.sink = nil }
    }
    func hush() {
        speaker.stopSpeaking(at: .immediate)
        voiceProgram?.cancel(); audio.hush()
    }
    /// A conversation cannot go on without ears, so the microphone goes off with the reason, instead of hanging.
    private func deaf(_ why: String) {
        endListening()
        if once { power(false) } else { face.mic = false }
        set(on ? .ready : .off, why)
    }
    private func wait(_ s: Double) {
        quiet?.invalidate()
        quiet = Timer.scheduledTimer(withTimeInterval: s, repeats: false) { [weak self] _ in self?.submit() }
    }
    func endListening() {
        quiet?.invalidate(); quiet = nil
        guard request != nil else { return }
        audio.sink = nil; if !live { audio.stop() }
        request?.endAudio(); task?.cancel(); request = nil; task = nil
    }
    private func submit() {
        guard request != nil else { return }
        endListening()
        if barged, onlyHush(heard) { heard = ""; face.text = "Okay, go ahead." }
        barged = false
        if !heard.isEmpty {
            Sound.heard()
            if live, Self.goodbyes.contains(heard.lowercased().trimmingCharacters(in: .punctuationCharacters.union(.whitespaces))) { return end() }
            return send(heard)
        }
        guard live else {
            if once { power(false) }
            return set(on ? .ready : .off, "I heard nothing.")
        }
        if failures >= 5 { return deaf("Speech recognition is not working. Try again later.") }
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.3) { [weak self] in self?.next() }
    }
    private static func loudness(_ b: AVAudioPCMBuffer) -> CGFloat {
        guard let d = b.floatChannelData?[0], b.frameLength > 0 else { return 0 }
        var sum: Float = 0
        for i in 0..<Int(b.frameLength) { sum += d[i] * d[i] }
        return CGFloat(min(1, max(0, (20 * log10(max((sum / Float(b.frameLength)).squareRoot(), 1e-6)) + 50) / 40)))
    }
    private func send(_ text: String) {
        guard !text.trimmingCharacters(in: .whitespaces).isEmpty else { return }
        if live { noteFront() }
        // Talking on after a look at the setup brings the conversation back.
        if face.panel == .guide { open(.chat) }
        halted = false; face.add(text, mine: true); set(.working, "")
        let full = earlier + (front.isEmpty ? "" : "[front app: \(front)]\n") + text
        earlier = ""
        // An interrupted turn has to finish first; its result must not be mistaken for this answer.
        if brain.busy { pending = full } else { brain.ask(full) }
    }
    private func on(_ e: Brain.Event) {
        if case .done = e, let p = pending { pending = nil; cutting = false; brain.ask(p); return }
        var stopped = false
        if case .done = e { stopped = cutting; cutting = false }
        guard request == nil, pending == nil, !halted, !cutting else { return }
        switch e {
        case .working: if spoken == 0 { set(.working) }
        case .say(let t): face.text = ""; face.add(t, mine: false); bubble.fit(); say(t)
        case .done(let t, let failed):
            if failed && !stopped { return deaf("Stopped: " + oneLine(t)) }
            next()
        }
    }
    private func say(_ t: String) {
        guard !mute else { return }
        let spokenIn = languageOf(t, usual: config.language), voice = voice(spokenIn)
        let extra = config.speaker.languages.isEmpty || config.speaker.languages.contains(spokenIn) ? voiceProgram : nil
        let make = { (s: String) in let u = AVSpeechUtterance(string: s); u.voice = voice; return u }
        // The frame keeps pulsing while the AI is still working during the sentence.
        face.preparing = spoken == 0 && extra?.ready == true
        spoken += 1; set(.speaking); if brain.busy { Glow.shared.set(.busy) }
        saying += " " + t
        if live { try? audio.start(.both) } else if extra?.ready == true { try? audio.start(.speak) }
        face.barge = live && audio.duplex
        // Without echo removal it would hear itself.
        if !face.barge { endOver() }
        if face.barge || audio.speaking { audio.speak(sentences(t), other: extra, language: spokenIn, make) { [weak self] in self?.quieter() }; overhear() } else { face.preparing = false; speaker.speak(make(t)) }
    }
    /// The best installed voice; nicer ones can be downloaded in System Settings > Accessibility > Spoken Content.
    private func voice(_ code: String) -> AVSpeechSynthesisVoice? {
        if let v = voices[code] { return v }
        let base = AVSpeechSynthesisVoice(language: config.language.lowercased().hasPrefix(code) ? config.language : code == "en" ? "en-US" : code) ?? AVSpeechSynthesisVoice(language: config.language)
        let same = AVSpeechSynthesisVoice.speechVoices().filter { $0.language == (base?.language ?? config.language) }
        let best = same.max { $0.quality.rawValue < $1.quality.rawValue }.flatMap { $0.quality.rawValue > (base?.quality.rawValue ?? 0) ? $0 : nil } ?? base
        voices[code] = best
        return best
    }
    private var voices: [String: AVSpeechSynthesisVoice] = [:]
}

/// A click-through caption at the top of the screen.
final class HUD {
    private let panel = NSPanel(contentRect: .zero, styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
    private let label = NSTextField(wrappingLabelWithString: ""), back = NSVisualEffectView()
    private var generation = 0
    init() {
        panel.level = .statusBar; panel.isOpaque = false; panel.backgroundColor = .clear; panel.ignoresMouseEvents = true
        panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary]
        back.material = .hudWindow; back.state = .active; back.wantsLayer = true; back.layer?.cornerRadius = 14; back.layer?.masksToBounds = true
        label.font = .systemFont(ofSize: 15, weight: .medium); label.alignment = .center; label.maximumNumberOfLines = 5
        back.addSubview(label); panel.contentView = back
    }
    func show(_ s: String, fade seconds: Double? = nil) {
        generation += 1
        guard let v = NSScreen.main?.visibleFrame else { return }
        label.stringValue = s
        let z = label.sizeThatFits(NSSize(width: 480, height: 200)), w = min(max(z.width, 120), 480)
        panel.setFrame(NSRect(x: v.midX - w / 2 - 18, y: v.maxY - z.height - 34, width: w + 36, height: z.height + 24), display: true)
        label.frame = NSRect(x: 18, y: 12, width: w, height: z.height)
        panel.orderFrontRegardless()
        if let seconds { fade(seconds) }
    }
    func fade(_ s: Double) {
        let g = generation
        DispatchQueue.main.asyncAfter(deadline: .now() + s) { [self] in if g == generation { panel.orderOut(nil) } }
    }
}
