import AVFoundation

/// The microphone, and in a conversation also Wingmate's voice. Both run through one engine, so macOS can take
/// the voice out of what the microphone hears, and the user can cut in while Wingmate speaks.
final class Audio {
    private var engine = AVAudioEngine(), player = AVAudioPlayerNode(), writer = AVSpeechSynthesizer()
    private let voice = AVAudioFormat(standardFormatWithSampleRate: 24000, channels: 1)!
    private let lock = NSLock()
    private var _sink: ((AVAudioPCMBuffer) -> Void)?, round = 0, open = [Int: () -> Void](), count = 0, mode = Mode.off
    /// Only listening, only speaking, or both at once.
    enum Mode { case off, listen, speak, both }
    /// True when it can listen and speak at the same time.
    private(set) var duplex = false
    /// Gets the microphone's sound on an audio thread. Nothing is kept while this is nil.
    var sink: ((AVAudioPCMBuffer) -> Void)? {
        get { lock.lock(); defer { lock.unlock() }; return _sink }
        set { lock.lock(); _sink = newValue; lock.unlock() }
    }
    struct NoMicrophone: Error {}

    func start(_ want: Mode) throws {
        // Another microphone or headphones stop the engine; then it starts again with the new ones.
        if engine.isRunning, mode == want { return }
        stop()
        do { try run(want) } catch { stop(); guard want == .both else { throw error }; try run(.listen) }
        mode = want
    }
    private func run(_ m: Mode) throws {
        engine = AVAudioEngine(); player = AVAudioPlayerNode(); duplex = false
        if m == .speak {
            engine.attach(player); engine.connect(player, to: engine.mainMixerNode, format: voice)
            engine.prepare(); return try engine.start()
        }
        let mic = engine.inputNode, both = m == .both
        if both {
            try mic.setVoiceProcessingEnabled(true)
            mic.voiceProcessingOtherAudioDuckingConfiguration = .init(enableAdvancedDucking: false, duckingLevel: .min)
            // Read before anything is connected; afterwards it says 0.
            let rate = [mic.outputFormat(forBus: 0).sampleRate, engine.outputNode.outputFormat(forBus: 0).sampleRate].first { $0 > 0 } ?? 48000
            engine.attach(player); engine.connect(player, to: engine.mainMixerNode, format: voice)
            // Without this explicit connection the engine refuses to start (-10875).
            guard let f = AVAudioFormat(standardFormatWithSampleRate: rate, channels: 2) else { throw NoMicrophone() }
            engine.connect(engine.mainMixerNode, to: engine.outputNode, format: f)
        }
        let f = mic.outputFormat(forBus: 0)
        guard f.sampleRate > 0, f.channelCount > 0 else { throw NoMicrophone() }
        mic.installTap(onBus: 0, bufferSize: 2048, format: f) { [weak self] b, _ in
            guard let give = self?.sink, let one = Self.mono(b) else { return }
            give(one)
        }
        engine.prepare(); try engine.start()
        duplex = both
    }
    func stop() {
        hush(); sink = nil
        if mode == .listen || mode == .both { engine.inputNode.removeTap(onBus: 0) }
        engine.stop(); duplex = false; mode = .off
    }
    /// With echo removal on, a Mac microphone has several channels. Speech recognition needs the first.
    private static func mono(_ b: AVAudioPCMBuffer) -> AVAudioPCMBuffer? {
        guard b.format.channelCount > 1 else { return b }
        guard let from = b.floatChannelData, let f = AVAudioFormat(standardFormatWithSampleRate: b.format.sampleRate, channels: 1),
              let o = AVAudioPCMBuffer(pcmFormat: f, frameCapacity: b.frameLength), let to = o.floatChannelData else { return nil }
        o.frameLength = b.frameLength
        for i in 0..<Int(b.frameLength) { to[0][i] = from[0][i * b.stride] }
        return o
    }

    /// Speaks after what is already being said, sentence by sentence: with `other` when it can, else with the Mac's voice.
    /// `done` always runs once, later, on the main thread, also when it is cut short.
    func speak(_ parts: [String], other: Voice?, language: String, _ utterance: @escaping (String) -> AVSpeechUtterance, _ done: @escaping () -> Void) {
        guard !parts.isEmpty else { return DispatchQueue.main.async(execute: done) }
        count += 1; let id = count; open[id] = done
        let mine = round
        for (n, p) in parts.enumerated() {
            line.append(Part(round: mine, text: p, utterance: utterance(p), done: n == parts.count - 1 ? { [weak self] in self?.open.removeValue(forKey: id)?() } : nil))
        }
        // Everything is asked for at once, so the next sentence is made while this one is heard.
        for p in line where p.sound == nil && !p.asked {
            p.asked = true
            guard let other, other.ready else { p.failed = true; continue }
            other.make(p.text, language) { b in DispatchQueue.main.async { [weak self] in p.sound = b; p.failed = b == nil; self?.play() } }
        }
        play()
    }
    private final class Part {
        let round: Int, text: String, utterance: AVSpeechUtterance, done: (() -> Void)?
        var sound: AVAudioPCMBuffer?, asked = false, failed = false
        init(round: Int, text: String, utterance: AVSpeechUtterance, done: (() -> Void)?) { self.round = round; self.text = text; self.utterance = utterance; self.done = done }
    }
    private var line: [Part] = [], busy = false
    /// Hands the sentences to the player in order.
    private func play() {
        while !busy, let p = line.first {
            guard p.sound != nil || p.failed else { return }
            line.removeFirst()
            if let b = p.sound { queue(b); finish(p, after: Double(b.frameLength) / b.format.sampleRate) }
            else { busy = true; own(p) }
        }
    }
    private func own(_ p: Part) {
        var length = 0.0, over = false
        let end = { [weak self] in
            guard let self, self.round == p.round, !over else { return }
            over = true; self.busy = false; self.finish(p, after: length); self.play()
        }
        writer.write(p.utterance) { [weak self] b in
            guard let b = b as? AVAudioPCMBuffer else { return }
            DispatchQueue.main.async {
                guard let self, self.round == p.round, !over else { return }
                if b.frameLength == 0 { return end() }
                length += Double(b.frameLength) / b.format.sampleRate; self.queue(b)
            }
        }
        DispatchQueue.main.asyncAfter(deadline: .now() + 10) { if length == 0 { end() } }
    }
    /// Called when there is something to hear.
    var started: () -> Void = {}
    private func queue(_ b: AVAudioPCMBuffer) {
        guard speaks, engine.isRunning else { return }
        started()
        var out = b
        if b.format != voice {
            if converter?.inputFormat != b.format { converter = AVAudioConverter(from: b.format, to: voice) }
            guard let c = converter, let o = AVAudioPCMBuffer(pcmFormat: voice, frameCapacity: AVAudioFrameCount(Double(b.frameLength) * voice.sampleRate / b.format.sampleRate) + 64) else { return }
            var given = false
            c.reset(); c.convert(to: o, error: nil) { _, s in if given { s.pointee = .endOfStream; return nil }; given = true; s.pointee = .haveData; return b }
            out = o
        }
        player.scheduleBuffer(out)
        if !player.isPlaying { player.play() }
    }
    /// Reports the end of an answer once its last sound was heard.
    private func finish(_ p: Part, after seconds: Double) {
        guard let done = p.done else { return }
        guard speaks, engine.isRunning, let end = AVAudioPCMBuffer(pcmFormat: voice, frameCapacity: 240) else { return DispatchQueue.main.async(execute: done) }
        end.frameLength = 240
        player.scheduleBuffer(end, completionCallbackType: .dataPlayedBack) { _ in DispatchQueue.main.async(execute: done) }
        // If the sound device disappears, nothing reports back, so this never waits forever.
        DispatchQueue.main.asyncAfter(deadline: .now() + seconds + 30, execute: done)
    }
    private var converter: AVAudioConverter?
    var speaking: Bool { mode == .speak && engine.isRunning }
    private var speaks: Bool { duplex || mode == .speak }
    /// Silent at once.
    func hush() {
        let cut = open.values
        round += 1; open = [:]; line = []; busy = false
        DispatchQueue.main.async { cut.forEach { $0() } }
        if !cut.isEmpty { writer.stopSpeaking(at: .immediate); writer = AVSpeechSynthesizer(); if speaks, engine.isRunning { player.stop() } }
    }
}
