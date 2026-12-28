import AppKit
import WingmateCore

/// The buttons under the conversation: saved routines, what was done, and the setup.
extension Talk {
    func panels() {
        face.ownVoice = !config.voice.isEmpty
        face.pack = pack.state; styled()
        pack.changed = { [weak self] s in
            guard let self else { return }
            self.face.pack = s
            if s == .ready { self.newVoice() }
            DispatchQueue.main.async { self.bubble.fit() }
        }
        face.open = { [weak self] p in self?.open(p) }
        face.play = { [weak self] r in self?.play(r) }
        face.remove = { [weak self] r in
            let a = NSAlert(); a.messageText = "Delete \u{201C}\(r.title)\u{201D}?"; a.informativeText = "It goes to the Trash."
            a.addButton(withTitle: "Delete"); a.addButton(withTitle: "Cancel"); NSApp.activate(ignoringOtherApps: true)
            guard a.runModal() == .alertFirstButtonReturn else { return }
            do { try store.remove(r.name) } catch { self?.face.text = "\(error)" }
            self?.open(.routines)
        }
        face.clear = { [weak self] in Agent.diary.clear(); self?.open(.activity) }
        face.speak = { [weak self] id in
            guard let self else { return }
            self.config.speak(in: id ? "id-ID" : "en-US"); self.face.indonesian = id
        }
        face.model = config.pick.id
        face.think = { [weak self] id in if let p = Pick(id) { self?.think(with: p) } }
        face.download = { [weak self] in self?.pack.install() }
        face.stopDownload = { [weak self] in self?.pack.cancel() }
        face.hear = { [weak self] in
            // During a conversation the microphone would hear it; the next answer uses the new voice anyway.
            guard let self, !self.face.mic, !self.mute else { return }
            Pack.sample(self.face.indonesian) { [weak self] f in self?.sample?.stop(); self?.sample = NSSound(contentsOf: f, byReference: false); self?.sample?.play() }
        }
        face.getBrain = { NSWorkspace.shared.open(URL(string: "https://claude.com/claude-code")!) }
    }
    /// Another model of the same AI keeps the conversation. Another AI starts fresh, so it is told what was said.
    private func think(with p: Pick) {
        let old = config.pick
        guard p != old, !brain.busy, runner == nil else { return }
        config.think(with: p); face.model = config.pick.id; refresh()
        if p.engine == old.engine, p.engine != .own { return brain.use(p.model) }
        brain.quit(); brain = newBrain(); brain.warmUp()
        let said = face.chat.suffix(12).map { ($0.mine ? "User: " : "You: ") + oneLine($0.text, max: 400) }.joined(separator: "\n")
        earlier = said.isEmpty ? "" : "[Earlier in this conversation, for context only:\n\(said)\n]\n"
    }
    private func find() {
        guard !face.looking else { return }
        face.looking = true
        DispatchQueue.global(qos: .userInitiated).async { [weak self] in
            let r = Finder.look()
            DispatchQueue.main.async {
                guard let self else { return }
                var l = r.choices
                if self.config.api != nil { l.append(Choice(pick: Pick(.own, self.config.model ?? ""), title: self.config.model ?? "Your model")) }
                self.face.choices = l; self.face.found = r.note; self.face.looking = false; self.bubble.fit()
            }
        }
    }
    @objc func guide() { open(.guide); whole() }
    func open(_ p: Face.Panel) {
        if face.panel == .guide, p != .guide { UserDefaults.standard.set(true, forKey: "guided") }
        face.panel = p; seenActivity = .distantPast
        if p == .guide { find() }
        if p == .routines { face.routines = store.all() }
        refresh()
        DispatchQueue.main.async { self.bubble.fit() }
    }
    /// Once a second, and only for the list that is open.
    func refresh() {
        switch face.panel {
        case .none, .chat: return
        case .routines:
            let now = store.all()
            guard now.map(\.name) != face.routines.map(\.name) else { return }
            face.routines = now
        case .activity:
            let t = Agent.diary.changed
            guard t != seenActivity else { return }
            seenActivity = t; face.activity = Agent.diary.last(300).reversed()
        case .guide:
            Permit.talking = face.mic
            let m = Permit.missing, e = config.pick.engine, b = (name: e == .own ? config.model ?? "Your model" : e.title, ok: e == .claude ? Brain.cli() != nil : e == .codex ? CodexBrain.cli() != nil : e == .qwen || e == .gemini ? AcpBrain.cli(e) != nil : true)
            guard m != face.missing || b != face.brain else { return }
            face.missing = m; face.brain = b
        }
        DispatchQueue.main.async { self.bubble.fit() }
    }
    /// The user's own voice program chooses for itself.
    func styled() { if config.voice.isEmpty { voiceProgram?.style = { Pack.style } } }
    private func newVoice() {
        guard config.voice.isEmpty else { return }
        voiceProgram?.quit(); voiceProgram = Voice(config.speaker.command); styled()
        if face.mic, !mute { voiceProgram?.warmUp() }
    }
    /// Runs a saved routine as its own process, so that it can be stopped like everything else.
    private func play(_ r: Routine) {
        if face.running == r.name { runner?.terminate(); return }
        guard runner == nil, !brain.busy else { return }
        guard AXIsProcessTrusted() else { return permissions() }
        var values: [String] = []
        if !r.params.isEmpty {
            let a = NSAlert(), box = NSStackView(frame: NSRect(x: 0, y: 0, width: 300, height: CGFloat(r.params.count) * 50)), fields = r.params.map { p -> NSTextField in
                let f = NSTextField(); f.placeholderString = p.replacingOccurrences(of: "_", with: " "); f.widthAnchor.constraint(equalToConstant: 300).isActive = true; return f
            }
            box.orientation = .vertical; box.alignment = .leading; box.spacing = 4
            for (p, f) in zip(r.params, fields) { box.addArrangedSubview(NSTextField(labelWithString: p.replacingOccurrences(of: "_", with: " "))); box.addArrangedSubview(f) }
            a.messageText = r.title; a.informativeText = r.about; a.accessoryView = box
            a.addButton(withTitle: "Run"); a.addButton(withTitle: "Cancel"); a.window.initialFirstResponder = fields.first
            NSApp.activate(ignoringOtherApps: true)
            guard a.runModal() == .alertFirstButtonReturn else { return }
            values = zip(r.params, fields).map { "\($0)=\($1.stringValue)" }
        }
        guard let me = Bundle.main.executablePath else { return }
        hush(); endListening(); single()
        let p = Process(), e = Pipe()
        p.executableURL = URL(fileURLWithPath: me); p.arguments = ["run", r.name] + values
        p.standardOutput = FileHandle.nullDevice; p.standardError = e; p.standardInput = FileHandle.nullDevice
        p.terminationHandler = { [weak self] dead in
            let why = String(decoding: e.fileHandleForReading.readDataToEndOfFile(), as: UTF8.self)
            DispatchQueue.main.async { self?.played(r, dead, why) }
        }
        do { try p.run() } catch { face.text = "\(error.localizedDescription)"; return next() }
        runner = p; face.running = r.name; set(.working, "Running \(r.title)")
    }
    private func played(_ r: Routine, _ p: Process, _ why: String) {
        guard runner === p else { return }
        runner = nil; face.running = nil
        let stop = why.split(separator: "\n").last { $0.contains("STOPPED: ") }.map { String($0.components(separatedBy: "STOPPED: ").last ?? "") }
        let end = p.terminationStatus == 0 ? "\(r.title): done." : p.terminationReason == .uncaughtSignal ? "\(r.title): stopped." : "\(r.title) stopped: \(oneLine(stop ?? why, max: 160))"
        guard on else { return }
        next()
        // The user may have cut in and be talking already.
        if !face.text.hasPrefix("\u{201C}") { face.text = end; bubble.fit() }
    }
}
