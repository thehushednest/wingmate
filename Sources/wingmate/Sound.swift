import AppKit
import CoreAudio

/// Short sounds that mark whose turn it is, and a check that the user can hear anything at all.
enum Sound {
    private static let yours = NSSound(named: "Glass"), got = NSSound(named: "Pop")
    static func yourTurn() { yours?.stop(); yours?.play() }
    static func heard() { got?.stop(); got?.play() }

    private static func at(_ what: AudioObjectPropertySelector, _ scope: AudioObjectPropertyScope) -> AudioObjectPropertyAddress {
        AudioObjectPropertyAddress(mSelector: what, mScope: scope, mElement: kAudioObjectPropertyElementMain)
    }
    private static func read<T>(_ id: AudioObjectID, _ what: AudioObjectPropertySelector, _ scope: AudioObjectPropertyScope, _ start: T) -> T? {
        var a = at(what, scope), v = start, n = UInt32(MemoryLayout<T>.size)
        guard AudioObjectHasProperty(id, &a) else { return nil }
        return withUnsafeMutablePointer(to: &v) { AudioObjectGetPropertyData(id, &a, 0, nil, &n, $0) } == noErr ? v : nil
    }
    private static var speakers: AudioObjectID? {
        read(AudioObjectID(kAudioObjectSystemObject), kAudioHardwarePropertyDefaultOutputDevice, kAudioObjectPropertyScopeGlobal, AudioObjectID(0)).flatMap { $0 == 0 ? nil : $0 }
    }
    /// True when the speakers are muted or turned all the way down. Devices that do not tell count as audible.
    static var silent: Bool {
        guard let d = speakers else { return false }
        return read(d, kAudioDevicePropertyMute, kAudioObjectPropertyScopeOutput, UInt32(0)) == 1 || read(d, kAudioDevicePropertyVolumeScalar, kAudioObjectPropertyScopeOutput, Float32(1)) == 0
    }
    /// Only when the user clicks the warning.
    static func unmute() {
        guard let d = speakers else { return }
        var a = at(kAudioDevicePropertyMute, kAudioObjectPropertyScopeOutput), off = UInt32(0)
        if AudioObjectHasProperty(d, &a) { AudioObjectSetPropertyData(d, &a, 0, nil, 4, &off) }
        guard read(d, kAudioDevicePropertyVolumeScalar, kAudioObjectPropertyScopeOutput, Float32(1)) == 0 else { return }
        var b = at(kAudioDevicePropertyVolumeScalar, kAudioObjectPropertyScopeOutput), some = Float32(0.4)
        AudioObjectSetPropertyData(d, &b, 0, nil, 4, &some)
    }
}
