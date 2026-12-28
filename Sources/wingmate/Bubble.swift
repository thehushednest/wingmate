import AppKit
import SwiftUI
import WingmateCore

/// What the small window shows. Changed on the main thread only.
final class Face: ObservableObject {
    enum Phase { case off, setup, ready, listening, working, speaking }
    @Published var phase = Phase.off
    @Published var text = ""
    @Published var level: CGFloat = 0
    /// The conversation so far. Kept only in memory until Wingmate quits, just like the AI's own memory of it.
    @Published private(set) var chat: [Line] = []
    private(set) var chatHeight: CGFloat = 0
    struct Line: Identifiable, Equatable { let id: Int, mine: Bool, text: String }
    private var lines = 0
    func add(_ t: String, mine: Bool) {
        let t = t.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !t.isEmpty else { return }
        lines += 1
        if small, !mine { unseen = true }
        let new = Array((chat + [Line(id: lines, mine: mine, text: t)]).suffix(60))
        // A scroll view has no height of its own, so the window follows the measured conversation up to a limit.
        chatHeight = min(NSHostingView(rootView: ChatLines(chat: new).frame(width: BubbleView.width - 24)).fittingSize.height, BubbleView.tallest)
        chat = new
    }
    @Published var missing: [Permit] = []
    @Published var mic = false
    /// The user cannot hear the answers.
    @Published var silent = false
    /// The user can talk over the answer.
    @Published var barge = false
    /// The user can talk while Wingmate works.
    @Published var steer = false
    /// The answer is still being turned into speech, so nothing is heard yet.
    @Published var preparing = false
    /// AI apps and whether each one has Wingmate open.
    @Published var links: [(name: String, on: Bool)] = []
    /// What is open below the conversation buttons.
    enum Panel { case none, chat, routines, activity, guide }
    @Published var panel = Panel.chat
    @Published var routines: [Routine] = []
    @Published var activity: [Activity] = []
    /// The routine that is running now.
    @Published var running: String?
    @Published var brain: (name: String, ok: Bool) = ("", true)
    /// The chosen AI, such as "codex/gpt-6", and everything found on this Mac.
    @Published var model = ""
    @Published var choices: [Choice] = []
    @Published var looking = false
    @Published var found = ""
    @Published var pack = Pack.State.none
    @Published var ownVoice = false
    /// Which of the downloaded voices speaks. Choosing one lets the user hear it.
    @Published var voiceStyle = Pack.style { didSet { Pack.style = voiceStyle; if voiceStyle != oldValue { hear() } } }
    var hear: () -> Void = {}
    @Published var indonesian: Bool
    var open: (Panel) -> Void = { _ in }, play: (Routine) -> Void = { _ in }, remove: (Routine) -> Void = { _ in }, clear: () -> Void = {}
    var think: (String) -> Void = { _ in }, speak: (Bool) -> Void = { _ in }, download: () -> Void = {}, stopDownload: () -> Void = {}, getBrain: () -> Void = {}
    var start: () -> Void = {}, stop: () -> Void = {}, cut: () -> Void = {}, ask: (Permit) -> Void = { _ in }
    /// Only the newest message shows; the words being heard stay visible either way.
    @Published var folded = UserDefaults.standard.bool(forKey: "folded") { didSet { UserDefaults.standard.set(folded, forKey: "folded") } }
    /// Follows the Mac unless the user chose.
    enum Look: String, CaseIterable { case day, auto, night }
    @Published var look = Look(rawValue: UserDefaults.standard.string(forKey: "look") ?? "") ?? .auto { didSet { UserDefaults.standard.set(look.rawValue, forKey: "look"); dress(look) } }
    var dress: (Look) -> Void = { _ in }
    /// How long away mode waits without work before it locks the Mac.
    @Published var awayMinutes = Away.minutes { didSet { Away.minutes = awayMinutes } }
    /// The slider for it is open.
    @Published var dressing = false
    /// Only the wing and what Wingmate is doing show. A new start always opens the whole window.
    @Published var small = false { didSet { if !small { unseen = false } } }
    /// An answer came while the window was small.
    @Published var unseen = false
    /// Off and out of sight; the wing in the menu bar stays.
    var close: () -> Void = {}, shrink: () -> Void = {}
    /// Counts the wishes to start typing, so that each one moves the cursor there.
    @Published var typing = 0
    var typed: (String) -> Void = { _ in }, resize: () -> Void = {}
    var talk: () -> Void = {}, drag: (Bool) -> Void = { _ in }, away: () -> Void = {}, connect: (String) -> Void = { _ in }
    init(language: String) { indonesian = language.lowercased().hasPrefix("id") }
    /// The window is always in English. Only what is read out follows the spoken language.
    func spoken(_ id: String, _ en: String) -> String { indonesian ? id : en }
}

/// The user on the right, Wingmate on the left.
struct ChatLines: View {
    let chat: [Face.Line]
    var body: some View {
        VStack(spacing: 7) {
            ForEach(chat) { l in
                HStack(spacing: 0) {
                    if l.mine { Spacer(minLength: 44) }
                    Text(l.text).font(.system(size: 14)).fixedSize(horizontal: false, vertical: true)
                        .padding(.horizontal, 11).padding(.vertical, 7)
                        .background(RoundedRectangle(cornerRadius: 13).fill(l.mine ? Color(nsColor: Glow.color).opacity(0.24) : Color.primary.opacity(0.08)))
                        .accessibilityLabel((l.mine ? "You: " : "Wingmate: ") + l.text)
                    if !l.mine { Spacer(minLength: 24) }
                }.id(l.id)
            }
        }
    }
}

/// Apple's glass where the system has it, and otherwise a frosted panel with the same light edge.
struct Glass: ViewModifier {
    let radius: CGFloat
    func body(content: Content) -> some View {
        let shape = RoundedRectangle(cornerRadius: radius, style: .continuous)
        #if compiler(>=6.2)
        if #available(macOS 26, *) {
            // A light veil keeps the text readable over a busy window.
            return AnyView(content.background(shape.fill(Color(nsColor: .windowBackgroundColor).opacity(0.45))).glassEffect(.regular, in: shape))
        }
        #endif
        return AnyView(content.background(shape.fill(.regularMaterial))
            .overlay(shape.strokeBorder(LinearGradient(colors: [.white.opacity(0.5), .white.opacity(0.05)], startPoint: .top, endPoint: .bottom), lineWidth: 1)))
    }
}

struct BubbleView: View {
    static let width: CGFloat = 400, tallest: CGFloat = 340
    @ObservedObject var face: Face
    @Environment(\.colorScheme) private var scheme
    private let orange = Color(nsColor: Glow.color)

    private var status: String {
        switch face.phase {
        case .off: return "Off"
        case .ready: return "On"
        case .setup: return "Needs permission"
        case .listening: return "Listening"
        case .working: return "Working"
        case .speaking: return "Speaking"
        }
    }
    /// Whose turn it is in a conversation.
    private var turn: (icon: String, text: String, color: Color)? {
        switch face.phase {
        case .listening: return ("mic.fill", "Your turn: speak now", Color(red: 0.13, green: 0.55, blue: 0.27))
        case .speaking where face.preparing: return ("ellipsis.bubble.fill", "Getting the answer ready", Color(white: 0.38))
        case .speaking: return ("speaker.wave.2.fill", face.barge ? "Wingmate is speaking: cut in anytime" : "Wingmate is speaking: listen", Color(red: 0.80, green: 0.30, blue: 0.05))
        case .working: return ("hourglass", face.steer ? "Working: speak to change it" : "Working: one moment", Color(white: 0.38))
        default: return nil
        }
    }
    private func name(_ p: Permit) -> String {
        switch p {
        case .accessibility: return "Control apps"
        case .microphone: return "Microphone"
        case .speech: return "Speech recognition"
        case .screen: return "See the screen (optional)"
        }
    }
    /// The wing, or a sign of what is going on.
    private var badge: some View {
                ZStack {
                    Circle().fill(orange.opacity(0.28)).scaleEffect(1 + (face.phase == .listening ? face.level * 0.45 : 0))
                    if let w = Wing.image, [.off, .setup, .ready].contains(face.phase) {
                        Circle().fill(Color(red: 35 / 255, green: 31 / 255, blue: 30 / 255)).padding(3)
                        Image(nsImage: w).resizable().renderingMode(.template).foregroundStyle(orange).frame(width: 19, height: 19)
                    } else {
                        Circle().fill(orange).padding(4)
                        Image(systemName: icon).font(.system(size: 13, weight: .bold)).foregroundStyle(.white)
                    }
                }
                .frame(width: 36, height: 36).animation(.easeOut(duration: 0.12), value: face.level)
    }
    var body: some View {
        let edge = RoundedRectangle(cornerRadius: face.small ? 26 : 22, style: .continuous)
        Group { if face.small { pill } else { full } }
            .modifier(Glass(radius: face.small ? 26 : 22))
            .overlay(edge.strokeBorder(orange.opacity(face.phase == .off ? 0.25 : 0.7), lineWidth: 1))
            // A window that moves by its background swallows the clicks on its buttons, so it is moved from here.
            .contentShape(Rectangle())
            .gesture(DragGesture(minimumDistance: 3, coordinateSpace: .global).onChanged { _ in face.drag(true) }.onEnded { _ in face.drag(false) })
    }
    private func grow() { face.small = false; face.resize() }
    private var pill: some View {
        HStack(spacing: 8) {
            HStack(spacing: 8) {
                badge.overlay(alignment: .topTrailing) { if face.unseen { Circle().fill(Color.red).frame(width: 10, height: 10) } }
                Text(status).font(.system(size: 13, weight: .semibold)).lineLimit(1).fixedSize()
            }
            .contentShape(Rectangle()).onTapGesture(perform: grow).help("Open Wingmate")
            .accessibilityElement(children: .ignore).accessibilityLabel("Open Wingmate").accessibilityValue(face.unseen ? status + ", new answer" : status)
            .accessibilityAddTraits(.isButton).accessibilityAction { grow() }
            if face.phase == .working || face.phase == .speaking { round("hand.raised.fill", "Cut in", .secondary, face.cut) }
            if face.phase != .off, face.phase != .setup { round("stop.fill", "Stop", orange, face.stop) }
        }
        .padding(.leading, 8).padding(.trailing, face.phase == .off || face.phase == .setup ? 16 : 10).padding(.vertical, 8).fixedSize()
    }
    private var full: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack(spacing: 8) {
                badge
                VStack(alignment: .leading, spacing: 1) {
                    Text("Wingmate").font(.system(size: 15, weight: .semibold)).lineLimit(1).fixedSize()
                    Text("by The Hushed Nest").font(.system(size: 10)).foregroundStyle(.secondary).lineLimit(1).fixedSize()
                    // The strip below already says it during a conversation.
                    if turn == nil { Text(status).font(.system(size: 11, weight: .medium)).foregroundStyle(.secondary).lineLimit(1).fixedSize() }
                }
                Spacer(minLength: 4)
                if face.phase == .working || face.phase == .speaking {
                    round("hand.raised.fill", "Cut in", .secondary, face.cut)
                }
                if face.phase == .ready { round("lock.fill", "Away mode: black screen, locks when touched", .secondary, face.away) }
                round(face.look == .auto ? "circle.lefthalf.filled" : face.look == .day ? "sun.max.fill" : "moon.fill", "Day or night look", face.dressing ? orange : .secondary) { face.dressing.toggle(); face.resize() }
                round(face.mic ? "mic.fill" : "mic.slash.fill", face.mic ? "Turn the microphone off" : "Turn the microphone on", face.mic ? orange : .secondary, face.talk)
                if face.phase == .off || face.phase == .setup {
                    Button(action: face.start) {
                        Text("Start").font(.system(size: 12, weight: .semibold)).foregroundStyle(.white)
                            .padding(.horizontal, 14).padding(.vertical, 7).background(Capsule().fill(orange))
                    }.buttonStyle(.plain)
                } else { round("stop.fill", "Stop", orange, face.stop) }
                HStack(spacing: 2) {
                    corner("minus", "Make the window small", face.shrink)
                    corner("xmark", "Stop and close the window. The wing in the menu bar opens it again.", face.close)
                }
            }
            if face.dressing { LookSlider(face: face) }
            if let t = turn {
                HStack(spacing: 7) {
                    Image(systemName: t.icon).font(.system(size: 13, weight: .bold))
                    Text(t.text).font(.system(size: 13, weight: .semibold)).lineLimit(1).fixedSize()
                    Spacer(minLength: 0)
                }
                .foregroundStyle(.white).padding(.horizontal, 10).padding(.vertical, 7)
                .background(RoundedRectangle(cornerRadius: 9).fill(t.color)).accessibilityElement(children: .combine)
            }
            if face.silent, face.mic || face.phase == .speaking, face.phase != .setup {
                HStack(spacing: 6) {
                    Label("Your Mac is muted", systemImage: "speaker.slash.fill").font(.system(size: 12)).foregroundStyle(.red)
                    Spacer()
                    Button("Turn sound on") { Sound.unmute() }.controlSize(.small)
                }
            }
            if face.phase != .setup, !face.links.isEmpty {
                LazyVGrid(columns: [GridItem(.adaptive(minimum: 84), alignment: .leading)], alignment: .leading, spacing: 5) {
                    ForEach(face.links, id: \.name) { l in
                        let state = l.on ? "connected" : "not connected"
                        Button { if !l.on { face.connect(l.name) } } label: { HStack(spacing: 5) {
                            Circle().fill(l.on ? Color.green : .red).frame(width: 8, height: 8)
                            Text(l.name).font(.system(size: 12, weight: .medium)).foregroundStyle(l.on ? .primary : .secondary).lineLimit(1)
                        }.contentShape(Rectangle()) }.buttonStyle(.plain).help("\(l.name): \(state)").accessibilityElement(children: .ignore).accessibilityLabel("\(l.name): \(state)")
                    }
                }
            }
            if face.phase != .setup {
                HStack(spacing: 6) {
                    tab("Chat", "bubble.left", .chat)
                    tab("Routines", "play.square.stack", .routines)
                    tab("Activity", "list.bullet", .activity)
                    tab("Setup", "gearshape", .guide)
                    Spacer(minLength: 0)
                    if face.panel == .chat, face.chat.count > 1 {
                        let say = face.folded ? "Show the whole conversation" : "Show only the newest message"
                        Button { face.folded.toggle(); face.resize() } label: {
                            Image(systemName: face.folded ? "chevron.down" : "chevron.up").font(.system(size: 11, weight: .bold)).foregroundStyle(.secondary)
                                .frame(width: 22, height: 22).background(Circle().fill(Color.primary.opacity(0.06))).contentShape(Circle())
                        }.buttonStyle(.plain).help(say).accessibilityLabel(say)
                    }
                }
            }
            if face.phase == .setup {
                ForEach(Permit.wanted, id: \.self) { p in
                    HStack(spacing: 8) {
                        let ok = !face.missing.contains(p)
                        Image(systemName: ok ? "checkmark.circle.fill" : "circle").foregroundStyle(ok ? Color.green : .secondary)
                        Text(name(p)).font(.system(size: 12))
                        Spacer()
                        if !ok { Button("Allow") { face.ask(p) }.controlSize(.small) }
                    }
                }
            } else {
                switch face.panel {
                case .none, .chat: EmptyView()
                case .routines: RoutineList(face: face)
                case .activity: ActivityList(face: face)
                case .guide: GuideView(face: face)
                }
                if face.panel == .chat, face.folded, let l = face.chat.last {
                    Text(l.text).font(.system(size: 14)).lineLimit(3).fixedSize(horizontal: false, vertical: true)
                        .foregroundStyle(l.mine ? .secondary : .primary).frame(maxWidth: .infinity, alignment: .leading)
                        .accessibilityLabel((l.mine ? "You: " : "Wingmate: ") + l.text)
                } else if face.panel == .chat, !face.chat.isEmpty {
                    ScrollViewReader { s in
                        ScrollView { ChatLines(chat: face.chat) }
                            .frame(height: face.chatHeight)
                            .onAppear { DispatchQueue.main.async { s.scrollTo(face.chat.last?.id, anchor: .bottom) } }
                            .onChange(of: face.chat) { DispatchQueue.main.async { withAnimation { s.scrollTo(face.chat.last?.id, anchor: .bottom) } } }
                    }
                }
                if !face.text.isEmpty {
                    // While the user talks for long, the newest words stay in view.
                    Text(face.text).font(.system(size: 14)).lineLimit(8).truncationMode(.head).fixedSize(horizontal: false, vertical: true)
                        .frame(maxWidth: .infinity, alignment: .leading)
                }
                if face.panel == .chat { EntryRow(face: face) }
            }
        }
        .padding(12).frame(width: Self.width)
    }
    private var icon: String {
        switch face.phase {
        case .off, .setup, .ready: return "paperplane.fill"
        case .listening: return "mic.fill"
        case .working: return "cursorarrow.rays"
        case .speaking: return "speaker.wave.2.fill"
        }
    }
    private func tab(_ name: String, _ symbol: String, _ p: Face.Panel) -> some View {
        let on = face.panel == p
        return Button { face.open(on ? .none : p) } label: {
            Label(name, systemImage: symbol).font(.system(size: 12, weight: .medium)).foregroundStyle(on ? orange : .secondary)
                .lineLimit(1).fixedSize().padding(.horizontal, 8).padding(.vertical, 5).background(Capsule().fill(on ? orange.opacity(0.16) : Color.primary.opacity(0.06))).contentShape(Capsule())
        }.buttonStyle(.plain).accessibilityAddTraits(on ? .isSelected : [])
    }
    private func corner(_ symbol: String, _ help: String, _ act: @escaping () -> Void) -> some View {
        Button(action: act) {
            Image(systemName: symbol).font(.system(size: 10, weight: .bold)).foregroundStyle(.secondary).frame(width: 20, height: 28).contentShape(Rectangle())
        }.buttonStyle(.plain).help(help).accessibilityLabel(help)
    }
    private func round(_ symbol: String, _ help: String, _ color: Color, _ act: @escaping () -> Void) -> some View {
        Button(action: act) {
            Image(systemName: symbol).font(.system(size: 11, weight: .bold)).foregroundStyle(.white)
                .frame(width: 28, height: 28).background(Circle().fill(color))
        }.buttonStyle(.plain).help(help).accessibilityLabel(help)
    }
}

/// Day, the Mac's own choice, and night on one track. Drag the knob or click a stop; it closes by itself afterwards.
struct LookSlider: View {
    @ObservedObject var face: Face
    @State private var pull: CGFloat?
    @State private var touched = 0
    private let stops: [(look: Face.Look, icon: String, name: String)] = [(.day, "sun.max.fill", "Day"), (.auto, "circle.lefthalf.filled", "Auto"), (.night, "moon.fill", "Night")]
    private var at: Int { stops.firstIndex { $0.look == face.look } ?? 1 }
    var body: some View {
        GeometryReader { g in
            let step = g.size.width / 3, knob = pull ?? (CGFloat(at) + 0.5) * step
            ZStack(alignment: .leading) {
                Capsule().fill(Color.primary.opacity(0.08))
                Capsule().fill(Color(nsColor: Glow.color)).frame(width: step - 6, height: g.size.height - 6).offset(x: min(max(knob, step / 2), g.size.width - step / 2) - step / 2 + 3)
                    .shadow(color: .black.opacity(0.2), radius: 2, y: 1)
                HStack(spacing: 0) {
                    ForEach(stops.indices, id: \.self) { i in
                        Label(stops[i].name, systemImage: stops[i].icon).font(.system(size: 12, weight: .semibold))
                            .foregroundStyle(i == min(max(Int(knob / step), 0), 2) ? Color.white : .secondary).frame(width: step)
                    }
                }
            }
            .contentShape(Capsule())
            // The window itself moves by dragging, so this one goes first.
            .highPriorityGesture(DragGesture(minimumDistance: 0).onChanged { pull = $0.location.x }.onEnded { e in
                let i = min(max(Int(e.location.x / step), 0), 2)
                withAnimation(.spring(duration: 0.25)) { pull = nil; face.look = stops[i].look }
                touched += 1
            })
        }
        .frame(height: 32)
        .accessibilityElement(children: .ignore).accessibilityLabel("Look").accessibilityValue(stops[at].name)
        .accessibilityAdjustableAction { d in face.look = stops[min(max(at + (d == .increment ? 1 : -1), 0), 2)].look }
        .task(id: touched) {
            try? await Task.sleep(for: .seconds(touched == 0 ? 8 : 2))
            if !Task.isCancelled, pull == nil { face.dressing = false; face.resize() }
        }
    }
}

/// Where the user types instead of talking.
struct EntryRow: View {
    @ObservedObject var face: Face
    @State private var text = ""
    private var empty: Bool { text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty }
    private func send() { guard !empty else { return }; let t = text; text = ""; face.typed(t) }
    var body: some View {
        HStack(spacing: 6) {
            Entry(text: $text, focus: face.typing, send: send).frame(height: 20)
            Button(action: send) {
                Image(systemName: "arrow.up").font(.system(size: 11, weight: .bold)).foregroundStyle(.white)
                    .frame(width: 24, height: 24).background(Circle().fill(empty ? Color.secondary.opacity(0.5) : Color(nsColor: Glow.color)))
            }.buttonStyle(.plain).disabled(empty).help("Send").accessibilityLabel("Send")
        }
        .padding(.leading, 12).padding(.trailing, 5).padding(.vertical, 5)
        .background(Capsule().fill(Color.primary.opacity(0.07)))
    }
}
/// A text field that takes the keyboard only while the user types in it, without bringing Wingmate to the front.
struct Entry: NSViewRepresentable {
    @Binding var text: String
    let focus: Int, send: () -> Void
    final class Field: NSTextField {
        override func acceptsFirstMouse(for e: NSEvent?) -> Bool { true }
        /// The app has no menu bar of its own, so the usual editing keys are handled here.
        override func performKeyEquivalent(with e: NSEvent) -> Bool {
            guard e.modifierFlags.intersection(.deviceIndependentFlagsMask).subtracting(.capsLock) == .command, let ed = currentEditor() else { return super.performKeyEquivalent(with: e) }
            switch e.charactersIgnoringModifiers?.lowercased() {
            case "v": ed.paste(nil); case "c": ed.copy(nil); case "x": ed.cut(nil); case "a": ed.selectAll(nil); case "z": ed.undoManager?.undo()
            default: return super.performKeyEquivalent(with: e)
            }
            return true
        }
    }
    final class Helper: NSObject, NSTextFieldDelegate {
        var parent: Entry, seen: Int
        init(_ p: Entry) { parent = p; seen = p.focus }
        func controlTextDidChange(_ n: Notification) { if let f = n.object as? NSTextField { parent.text = f.stringValue } }
        func control(_ c: NSControl, textView: NSTextView, doCommandBy s: Selector) -> Bool {
            switch s {
            case #selector(NSResponder.insertNewline): parent.send(); return true
            case #selector(NSResponder.cancelOperation): (c.window as? Bubble.Panel)?.release(); return true
            default: return false
            }
        }
    }
    func makeCoordinator() -> Helper { Helper(self) }
    func makeNSView(context: Context) -> Field {
        let f = Field()
        f.isBordered = false; f.drawsBackground = false; f.focusRingType = .none; f.font = .systemFont(ofSize: 14)
        f.placeholderString = "Message Wingmate"; f.setAccessibilityLabel("Message Wingmate"); f.delegate = context.coordinator
        f.usesSingleLineMode = true; f.cell?.isScrollable = true; f.cell?.wraps = false
        f.setContentHuggingPriority(.defaultLow, for: .horizontal); f.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
        return f
    }
    func updateNSView(_ f: Field, context: Context) {
        context.coordinator.parent = self
        if f.stringValue != text { f.stringValue = text }
        guard context.coordinator.seen != focus else { return }
        context.coordinator.seen = focus
        DispatchQueue.main.async { (f.window as? Bubble.Panel)?.take(); f.window?.makeFirstResponder(f) }
    }
}

/// Wingmate's own mark. Missing when the program runs outside Wingmate.app.
enum Wing {
    static let image: NSImage? = Bundle.main.url(forResource: "wing", withExtension: "png").flatMap { NSImage(contentsOf: $0) }
    /// Black or white, following the menu bar.
    static var menuBar: NSImage? {
        guard let i = image?.copy() as? NSImage else { return NSImage(systemSymbolName: "paperplane.fill", accessibilityDescription: "Wingmate") }
        i.size = NSSize(width: 18, height: 18); i.isTemplate = true; i.accessibilityDescription = "Wingmate"
        return i
    }
}

/// The small window itself: starts at the top right, can be dragged anywhere, and remembers where it was left.
final class Bubble: NSObject, NSWindowDelegate {
    /// Has the keyboard only while the user types in the conversation; otherwise keys would miss the app Wingmate works in.
    final class Panel: NSPanel {
        private var wanted = false
        override var canBecomeKey: Bool { wanted }
        func take() { wanted = true; makeKey() }
        /// A click on the text field is the wish to type.
        override func sendEvent(_ e: NSEvent) {
            if e.type == .leftMouseDown, !isKeyWindow {
                var v = contentView?.hitTest(contentView?.superview?.convert(e.locationInWindow, from: nil) ?? e.locationInWindow)
                while let u = v, !(u is Entry.Field) { v = u.superview }
                if v != nil { take() }
            }
            super.sendEvent(e)
        }
        func release() {
            guard wanted else { return }
            makeFirstResponder(nil); wanted = false
            // Only a window that leaves the screen hands the keyboard back to the front app.
            if isKeyWindow { orderOut(nil); orderFrontRegardless() }
        }
        override func resignKey() { super.resignKey(); makeFirstResponder(nil); wanted = false }
    }
    private final class Host: NSHostingView<BubbleView> {
        override func acceptsFirstMouse(for e: NSEvent?) -> Bool { true }
        override var mouseDownCanMoveWindow: Bool { false }
    }
    private let panel: Panel, host: Host, key = "bubble.topRight"
    private var sizing = false, corner: NSPoint?, grab: NSPoint?
    init(_ face: Face) {
        host = Host(rootView: BubbleView(face: face))
        panel = Panel(contentRect: NSRect(x: 0, y: 0, width: 264, height: 60), styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        super.init()
        panel.isOpaque = false; panel.backgroundColor = .clear; panel.hasShadow = true; panel.level = .statusBar
        panel.isMovableByWindowBackground = false; panel.hidesOnDeactivate = false
        panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary]
        panel.contentView = host; panel.delegate = self
        host.postsFrameChangedNotifications = false
        if let s = UserDefaults.standard.string(forKey: key) { corner = NSPointFromString(s) }
        fit()
        face.dress = { [weak self] l in self?.panel.appearance = l == .auto ? nil : NSAppearance(named: l == .day ? .aqua : .darkAqua) }
        face.dress(face.look)
        face.resize = { [weak self] in DispatchQueue.main.async { self?.fit() } }
        face.drag = { [weak self] on in self?.drag(on) }
    }
    private func drag(_ on: Bool) {
        let m = NSEvent.mouseLocation, o = panel.frame.origin
        guard on else {
            if grab != nil { corner = NSPoint(x: panel.frame.maxX, y: panel.frame.maxY); UserDefaults.standard.set(NSStringFromPoint(corner!), forKey: key) }
            grab = nil; return fit()
        }
        if let g = grab { panel.setFrameOrigin(NSPoint(x: m.x - g.x, y: m.y - g.y)) } else { grab = NSPoint(x: m.x - o.x, y: m.y - o.y) }
    }
    func show() { fit(); panel.orderFrontRegardless() }
    var visible: Bool { panel.isVisible }
    func hide() { panel.orderOut(nil) }
    func release() { panel.release() }
    /// Resizes around the top right corner, and comes back on screen if a display was unplugged.
    func fit() {
        let z = host.fittingSize
        let home = NSScreen.main?.visibleFrame ?? .zero
        var c = corner ?? NSPoint(x: home.maxX - 16, y: home.maxY - 12)
        let area = NSScreen.screens.first { $0.frame.insetBy(dx: -1, dy: -1).contains(NSPoint(x: c.x - 20, y: c.y - 20)) }?.visibleFrame ?? home
        c.x = min(max(c.x, area.minX + z.width), area.maxX); c.y = min(max(c.y, area.minY + z.height), area.maxY)
        sizing = true
        panel.setFrame(NSRect(x: c.x - z.width, y: c.y - z.height, width: z.width, height: z.height), display: true)
        panel.invalidateShadow(); sizing = false
    }
    /// SwiftUI also resizes the window on its own, from the left. Only the user's drag may move the corner.
    func windowDidResize(_ n: Notification) { if !sizing, grab == nil { fit() } }
}
