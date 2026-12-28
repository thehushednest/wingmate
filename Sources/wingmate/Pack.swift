import Foundation

/// The natural voices, Indonesian and English. They are large and have their own license, so they are only downloaded when the user asks for them.
final class Pack {
    enum State: Equatable { case none, unsupported, working(Int, String), ready, failed(String) }
    static let dir = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0].appendingPathComponent("Wingmate/voice")
    /// The voice program, if the download was completed.
    static var command: [String] {
        let c = [dir.appendingPathComponent("env/bin/python").path, dir.appendingPathComponent("speak.py").path]
        let done = FileManager.default.isExecutableFile(atPath: c[0]) && FileManager.default.fileExists(atPath: dir.appendingPathComponent("done").path)
        return done ? c : []
    }
    /// The voices in the download: the name it knows, and what the user reads.
    static let styles = ["F", "M"].flatMap { g in (1...5).map { (id: "\(g)\($0)", title: "\(g == "F" ? "Woman" : "Man") \($0)") } }
    static var style: String {
        get { let s = UserDefaults.standard.string(forKey: "voiceStyle") ?? ""; return styles.contains { $0.id == s } ? s : styles[0].id }
        set { UserDefaults.standard.set(newValue, forKey: "voiceStyle") }
    }
    /// Lets the user hear a voice. It runs by itself, so it also works while Wingmate is off.
    static func sample(_ indonesian: Bool, _ play: @escaping (URL) -> Void) {
        let c = command, f = FileManager.default.temporaryDirectory.appendingPathComponent("wingmate-voice-\(UUID().uuidString).wav")
        guard !c.isEmpty else { return }
        let p = Process()
        p.executableURL = URL(fileURLWithPath: c[0]); p.arguments = Array(c.dropFirst()) + ["--sample", style, indonesian ? "id" : "en", f.path]
        p.standardInput = FileHandle.nullDevice; p.standardOutput = FileHandle.nullDevice; p.standardError = FileHandle.nullDevice
        p.terminationHandler = { dead in DispatchQueue.main.async { if dead.terminationStatus == 0 { play(f) }; try? FileManager.default.removeItem(at: f) } }
        try? p.run()
    }
    private(set) var state: State
    var changed: (State) -> Void = { _ in }
    private var proc: Process?, rest = Data()
    init() {
        #if arch(arm64)
        state = Self.command.isEmpty ? .none : .ready
        #else
        state = .unsupported
        #endif
    }
    private func set(_ s: State) { state = s; changed(s) }
    func install() {
        guard proc == nil, state != .unsupported, let sh = Bundle.main.url(forResource: "install", withExtension: "sh", subdirectory: "voice") else { return }
        let p = Process(), o = Pipe()
        p.executableURL = URL(fileURLWithPath: "/bin/sh"); p.arguments = [sh.path, Self.dir.path]
        p.standardOutput = o; p.standardError = FileHandle.nullDevice; p.standardInput = FileHandle.nullDevice
        o.fileHandleForReading.readabilityHandler = { [weak self] h in
            let d = h.availableData
            if d.isEmpty { h.readabilityHandler = nil; return }
            DispatchQueue.main.async { self?.got(d) }
        }
        p.terminationHandler = { [weak self] dead in
            // A moment for the last line to arrive.
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.3) {
                guard let self, self.proc === dead else { return }
                self.proc = nil
                if dead.terminationStatus == 0, !Self.command.isEmpty { return self.set(.ready) }
                if case .failed = self.state { return }
                self.set(.failed("The download stopped. Try again; it continues where it was."))
            }
        }
        do { try p.run(); proc = p; rest = Data(); set(.working(0, "Starting")) } catch { set(.failed("\(error.localizedDescription)")) }
    }
    private func got(_ d: Data) {
        rest.append(d)
        while let n = rest.firstIndex(of: 10) {
            let l = String(decoding: rest[rest.startIndex..<n], as: UTF8.self); rest = Data(rest[(n + 1)...])
            guard proc != nil, l.hasPrefix("@"), let s = l.firstIndex(of: " "), let k = Int(l[l.index(after: l.startIndex)..<s]) else { continue }
            let t = String(l[l.index(after: s)...])
            set(k == 0 ? .failed(t) : .working(min(k, 100), t))
        }
    }
    func cancel() {
        guard let p = proc else { return }
        proc = nil
        // The download itself is a child of the script.
        let k = Process(); k.executableURL = URL(fileURLWithPath: "/usr/bin/pkill"); k.arguments = ["-P", "\(p.processIdentifier)"]
        try? k.run(); k.waitUntilExit(); p.terminate()
        set(.none)
    }
}
