import AppKit
import AVFoundation
import ScreenCaptureKit
import Speech

/// The macOS permissions Wingmate needs. Only the user can grant them; this asks and follows along.
enum Permit: String, CaseIterable {
    case accessibility = "Accessibility", screen = "ScreenCapture", microphone = "Microphone", speech = "SpeechRecognition"
    /// Without Screen Recording only pictures are missing, so talking and clicking still work.
    var needed: Bool { self != .screen }
    /// The microphone is only asked for when the user wants to talk.
    static var talking = false
    static var wanted: [Permit] { allCases.filter { talking || $0 == .accessibility || $0 == .screen } }
    var granted: Bool {
        switch self {
        case .accessibility: return AXIsProcessTrusted()
        case .microphone: return AVCaptureDevice.authorizationStatus(for: .audio) == .authorized
        case .speech: return SFSpeechRecognizer.authorizationStatus() == .authorized
        case .screen: return CGPreflightScreenCaptureAccess()
        }
    }
    private var settled: Bool {
        switch self {
        case .microphone: return AVCaptureDevice.authorizationStatus(for: .audio) != .notDetermined
        case .speech: return SFSpeechRecognizer.authorizationStatus() != .notDetermined
        default: return false
        }
    }
    /// Shows the system prompt. macOS asks only once, so after a refusal this opens the right settings page.
    func ask(settings: Bool = false) {
        if settings || settled { return openSettings() }
        switch self {
        case .accessibility: AXIsProcessTrustedWithOptions(["AXTrustedCheckOptionPrompt": true] as CFDictionary)
        case .microphone: AVCaptureDevice.requestAccess(for: .audio) { _ in }
        case .speech: SFSpeechRecognizer.requestAuthorization { _ in }
        case .screen:
            CGRequestScreenCaptureAccess()
            // A real attempt is what puts Wingmate on the list in System Settings.
            Task { _ = try? await SCShareableContent.excludingDesktopWindows(false, onScreenWindowsOnly: true) }
        }
    }
    private func openSettings() {
        NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_\(rawValue)")!)
    }
    static var missing: [Permit] { wanted.filter { !$0.granted } }
    static var ready: Bool { missing.allSatisfy { !$0.needed } }
}
