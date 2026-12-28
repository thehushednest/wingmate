import AVFoundation

/// An optional voice program from config.json ("voice": {"command": [...]}). Wingmate starts it, sends one JSON line per sentence
/// and gets back a JSON line with "bytes", followed by that much 16-bit mono sound. No network, and it ends together with Wingmate.
/// Whenever it is missing, slow or broken, the caller uses the Mac's own voice.
final class Voice {
    private let command: [String], q = DispatchQueue(label: "wingmate.voice")
    private var proc: Process?, input: FileHandle?, buffer = Data(), head: [String: Any]?, rate = 24000.0
    private var open: [Int: (AVAudioPCMBuffer?) -> Void] = [:], count = 0, failures = 0, isReady = false
    /// The voice to use, for a program that has several.
    var style: () -> String? = { nil }
    init?(_ c: [String]) { guard let f = c.first, FileManager.default.isExecutableFile(atPath: f) else { return nil }; command = c }
    var ready: Bool { q.sync { isReady } }

    /// Loading takes a while, so this runs when the conversation mode is switched on.
    func warmUp() {
        q.async { [self] in
            guard proc == nil, failures < 3 else { return }
            let p = Process(), i = Pipe(), o = Pipe()
            p.executableURL = URL(fileURLWithPath: command[0]); p.arguments = Array(command.dropFirst())
            p.standardInput = i; p.standardOutput = o; p.standardError = FileHandle.nullDevice
            _ = fcntl(i.fileHandleForWriting.fileDescriptor, F_SETNOSIGPIPE, 1)
            o.fileHandleForReading.readabilityHandler = { [weak self] h in
                let d = h.availableData
                if d.isEmpty { h.readabilityHandler = nil; return }
                self?.q.async { if self?.proc === p { self?.got(d) } }
            }
            p.terminationHandler = { [weak self] dead in self?.q.async { if self?.proc === dead { self?.failures += 1; self?.drop() } } }
            do { try p.run(); proc = p; input = i.fileHandleForWriting } catch { failures = 3 }
        }
    }
    func quit() { q.sync { let p = proc; drop(); try? input?.close(); p?.terminate() } }
    private func drop() {
        proc = nil; isReady = false; buffer = Data(); head = nil
        let o = open.values; open = [:]; o.forEach { $0(nil) }
    }
    private func got(_ d: Data) {
        buffer.append(d)
        while true {
            if head == nil {
                guard let n = buffer.firstIndex(of: 10) else { return }
                head = (try? JSONSerialization.jsonObject(with: buffer[buffer.startIndex..<n])) as? [String: Any]
                buffer = Data(buffer[(n + 1)...])
                if head == nil { continue }
            }
            let h = head!, n = min(max(h["bytes"] as? Int ?? 0, 0), 50_000_000)
            guard buffer.count >= n else { return }
            let sound = Data(buffer.prefix(n)); buffer = Data(buffer.dropFirst(n)); head = nil
            if h["ready"] as? Bool == true { isReady = true; if let r = h["rate"] as? Double, r > 0 { rate = r }; continue }
            if let id = h["id"] as? Int { open.removeValue(forKey: id)?(Self.sound(sound, rate)) }
        }
    }
    private static func sound(_ d: Data, _ rate: Double) -> AVAudioPCMBuffer? {
        let n = d.count / 2
        guard n > 0, let f = AVAudioFormat(standardFormatWithSampleRate: rate, channels: 1), let b = AVAudioPCMBuffer(pcmFormat: f, frameCapacity: AVAudioFrameCount(n)), let to = b.floatChannelData?[0] else { return nil }
        b.frameLength = AVAudioFrameCount(n)
        d.withUnsafeBytes { p in for i in 0..<n { to[i] = Float(Int16(littleEndian: p.loadUnaligned(fromByteOffset: i * 2, as: Int16.self))) / 32768 } }
        return b
    }
    /// The user cut in: sentences that were not made yet are not needed any more.
    func cancel() {
        q.async { [self] in
            guard !open.isEmpty else { return }
            let o = open.values; open = [:]; o.forEach { $0(nil) }
            try? input?.write(contentsOf: Data("{\"cancel\": \(count)}\n".utf8))
        }
    }
    /// Answers once, on its own queue. nil means: use the Mac's voice for this sentence.
    func make(_ text: String, _ language: String, _ done: @escaping (AVAudioPCMBuffer?) -> Void) {
        q.async { [self] in
            guard isReady else { return done(nil) }
            count += 1; let id = count
            open[id] = done
            var d: [String: Any] = ["id": id, "text": text, "language": language]
            if let s = style() { d["voice"] = s }
            do { try input?.write(contentsOf: JSONSerialization.data(withJSONObject: d) + Data("\n".utf8)) }
            catch { open.removeValue(forKey: id)?(nil) }
            // It makes one sentence at a time, so later ones may wait for the ones before.
            q.asyncAfter(deadline: .now() + 15 * Double(open.count)) { self.open.removeValue(forKey: id)?(nil) }
        }
    }
}
