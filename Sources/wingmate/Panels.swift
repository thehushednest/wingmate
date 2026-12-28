import SwiftUI
import WingmateCore

/// A list that is as tall as its rows, up to a limit; then it scrolls.
private struct Rows<C: View>: View {
    let count: Int, row: CGFloat, content: () -> C
    init(_ count: Int, row: CGFloat, @ViewBuilder _ content: @escaping () -> C) { self.count = count; self.row = row; self.content = content }
    var body: some View { ScrollView { VStack(spacing: 0) { content() } }.frame(height: min(CGFloat(count) * row, 300)) }
}
private func hint(_ t: String) -> some View {
    Text(t).font(.system(size: 12)).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true).frame(maxWidth: .infinity, alignment: .leading)
}

/// Saved work, started with one click and without an AI.
struct RoutineList: View {
    @ObservedObject var face: Face
    var body: some View {
        if face.routines.isEmpty {
            hint("Nothing saved yet. Ask your AI to do something once, then say \u{201C}save that as a routine\u{201D}. It appears here and runs with one click.")
        } else {
            Rows(face.routines.count, row: 44) {
                ForEach(face.routines, id: \.name) { r in
                    let on = face.running == r.name
                    HStack(spacing: 10) {
                        Button { face.play(r) } label: {
                            Image(systemName: on ? "stop.fill" : "play.fill").font(.system(size: 11, weight: .bold)).foregroundStyle(.white)
                                .frame(width: 28, height: 28).background(Circle().fill(Color(nsColor: Glow.color)))
                        }.buttonStyle(.plain).disabled(face.running != nil && !on).accessibilityLabel(on ? "Stop \(r.title)" : "Run \(r.title)")
                        VStack(alignment: .leading, spacing: 1) {
                            Text(r.title).font(.system(size: 13, weight: .semibold)).lineLimit(1)
                            if !r.about.isEmpty { Text(r.about).font(.system(size: 11)).foregroundStyle(.secondary).lineLimit(1) }
                        }
                        Spacer(minLength: 4)
                        Button { face.remove(r) } label: { Image(systemName: "trash").font(.system(size: 12)).foregroundStyle(.secondary).frame(width: 24, height: 28).contentShape(Rectangle()) }
                            .buttonStyle(.plain).disabled(on).accessibilityLabel("Delete \(r.title)")
                    }.frame(height: 44)
                }
            }
        }
    }
}

/// What was read, clicked and typed, newest first.
struct ActivityList: View {
    @ObservedObject var face: Face
    private static let clock: DateFormatter = { let f = DateFormatter(); f.dateFormat = "HH:mm:ss"; return f }()
    var body: some View {
        if face.activity.isEmpty { hint("Nothing yet. Everything an AI reads, clicks or types through Wingmate is listed here.") } else {
            Rows(face.activity.count, row: 36) {
                ForEach(Array(face.activity.enumerated()), id: \.offset) { _, a in
                    HStack(alignment: .top, spacing: 8) {
                        Text(Self.clock.string(from: a.time)).font(.system(size: 11).monospacedDigit()).foregroundStyle(.secondary).padding(.top, 1)
                        VStack(alignment: .leading, spacing: 1) {
                            Text(a.what).font(.system(size: 12, weight: .medium)).foregroundStyle(a.ok ? .primary : Color.red).lineLimit(1)
                            Text(a.app.isEmpty ? a.who : "\(a.app) \u{00B7} \(a.who)").font(.system(size: 11)).foregroundStyle(.secondary).lineLimit(1)
                        }
                        Spacer(minLength: 0)
                    }.frame(height: 36, alignment: .top).accessibilityElement(children: .combine)
                }
            }
            HStack {
                hint("The last 300 actions, only on this Mac. Typed text is not kept.")
                Button("Clear", action: face.clear).controlSize(.small)
            }
        }
    }
}

/// Everything that has to be set up, in order. Opens by itself the first time.
struct GuideView: View {
    @ObservedObject var face: Face
    private func mark(_ ok: Bool, _ n: Int) -> some View {
        Image(systemName: ok ? "checkmark.circle.fill" : "\(n).circle").font(.system(size: 17)).foregroundStyle(ok ? Color.green : .secondary).frame(width: 20)
    }
    private func row<C: View>(_ n: Int, _ ok: Bool, _ title: String, _ note: String, @ViewBuilder _ side: () -> C) -> some View {
        HStack(alignment: .top, spacing: 9) {
            mark(ok, n)
            VStack(alignment: .leading, spacing: 2) {
                Text(title).font(.system(size: 13, weight: .semibold))
                Text(note).font(.system(size: 11)).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            }
            Spacer(minLength: 6)
            side()
        }
    }
    private var hands: Bool { !face.missing.contains(.accessibility) }
    private var voice: (ok: Bool, note: String) {
        if face.ownVoice { return (true, "Using the voice from your settings file.") }
        switch face.pack {
        case .none: return (false, "Optional: natural Indonesian and English voices instead of the Mac\u{2019}s own. Downloads about 0.5 GB. They have their own rules for use.")
        case .unsupported: return (true, "Using the Mac\u{2019}s own voice. The natural ones need Apple silicon.")
        case .working(_, let t): return (false, t + "\u{2026}")
        case .ready: return (true, "Natural voices installed, made by Supertone. Choose one to hear it.")
        case .failed(let t): return (false, t)
        }
    }
    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            row(1, hands, "Permission", hands ? (face.missing.contains(.screen) ? "Wingmate can control apps. Pictures of the screen are optional." : "Wingmate can control apps and see the screen.") : "macOS asks you to allow Wingmate under Accessibility.") {
                if !hands { Button("Allow") { face.ask(.accessibility) }.controlSize(.small) }
                else if face.missing.contains(.screen) { Button("Allow") { face.ask(.screen) }.controlSize(.small) }
            }
            row(2, face.brain.ok, "Your AI", (face.brain.ok ? "\(face.brain.name) answers when you talk. Other AI apps can connect too." : face.choices.isEmpty ? "Talking needs Claude Code, Codex, or a model in Ollama or LM Studio." : "\(face.brain.name) is not on this Mac. Choose another one.")
                + (face.looking ? " Looking for others\u{2026}" : face.found.isEmpty ? "" : " " + face.found)) {
                if !face.brain.ok, face.choices.isEmpty { if !face.looking { Button("Get it", action: face.getBrain).controlSize(.small) } }
                else {
                    Picker("", selection: Binding(get: { face.model }, set: { face.think($0) })) {
                        if !face.choices.contains(where: { $0.pick.id == face.model }), let p = Pick(face.model) { Text(p.model.isEmpty ? p.engine.title : p.model).tag(face.model) }
                        ForEach(Pick.Engine.allCases.filter { e in face.choices.contains { $0.pick.engine == e } }, id: \.self) { e in
                            Section(e.title) { ForEach(face.choices.filter { $0.pick.engine == e }, id: \.pick.id) { Text($0.title).tag($0.pick.id) } }
                        }
                    }.labelsHidden().pickerStyle(.menu).controlSize(.small).frame(maxWidth: 150, alignment: .trailing).disabled(face.phase == .working)
                }
            }
            row(3, true, "Your language", "What you speak, and what Wingmate answers in.") {
                Picker("", selection: Binding(get: { face.indonesian }, set: { face.speak($0) })) { Text("Indonesia").tag(true); Text("English").tag(false) }
                    .labelsHidden().pickerStyle(.menu).controlSize(.small).fixedSize()
            }
            row(4, voice.ok, "Voice", voice.note) {
                if !face.ownVoice {
                    switch face.pack {
                    case .none: Button("Download", action: face.download).controlSize(.small)
                    case .failed: Button("Try again", action: face.download).controlSize(.small)
                    case .ready:
                        Picker("", selection: $face.voiceStyle) { ForEach(Pack.styles, id: \.id) { Text($0.title).tag($0.id) } }
                            .labelsHidden().pickerStyle(.menu).controlSize(.small).fixedSize()
                    case .working: Button("Cancel", action: face.stopDownload).controlSize(.small)
                    default: EmptyView()
                    }
                }
            }
            row(5, true, "Look", "Day, night, or the same as your Mac.") {
                Picker("", selection: $face.look) { Text("Day").tag(Face.Look.day); Text("Auto").tag(Face.Look.auto); Text("Night").tag(Face.Look.night) }
                    .labelsHidden().pickerStyle(.menu).controlSize(.small).fixedSize()
            }
            row(6, true, "Away mode", "Locks the Mac after this long without work. Longer is handy when you are out, but leaves it unlocked behind the black screen until someone touches it.") {
                Picker("", selection: $face.awayMinutes) { ForEach(Set([30, 60, 120, 240, 360, 720, face.awayMinutes]).sorted(), id: \.self) { Text(Away.text($0)).tag($0) } }
                    .labelsHidden().pickerStyle(.menu).controlSize(.small).fixedSize()
            }
            if case .working(let p, _) = face.pack { ProgressView(value: Double(p), total: 100).tint(Color(nsColor: Glow.color)) }
            HStack { hint("Then press Start, and turn the microphone on to talk."); Button("Done") { face.open(.chat) }.controlSize(.small) }
            Text("Wingmate \(version)").font(.system(size: 11)).foregroundStyle(.secondary).textSelection(.enabled).frame(maxWidth: .infinity)
        }.padding(.vertical, 2)
    }
}

extension Routine {
    /// "weekly-report" as "Weekly report".
    var title: String { let t = name.replacingOccurrences(of: "-", with: " "); return t.prefix(1).uppercased() + t.dropFirst() }
}
