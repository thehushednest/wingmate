import AppKit
import ImageIO
import WingmateCore
import ScreenCaptureKit
import UniformTypeIdentifiers

struct Shot { let image: CGImage, jpeg: Data, width: Int, height: Int, area: CGRect }

private final class Box<T>: @unchecked Sendable { var r: Result<T, Error>? }
private func wait<T>(_ f: @escaping @Sendable () async throws -> T) throws -> T {
    let s = DispatchSemaphore(value: 0), b = Box<T>()
    Task.detached { do { b.r = .success(try await f()) } catch { b.r = .failure(error) }; s.signal() }
    guard s.wait(timeout: .now() + 15) == .success, let r = b.r else { throw KError("screenshot timed out") }
    return try r.get()
}

/// Captures one window's area, or the display under it. Apps that may not be read are left out of the picture.
func takeShot(area: CGRect?, policy: Policy, maxSide: CGFloat = 1400) throws -> Shot {
    guard CGPreflightScreenCaptureAccess() else { throw KError("Screen Recording permission is missing. Ask the user to run: wingmate doctor --request") }
    return try wait {
        let content = try await SCShareableContent.excludingDesktopWindows(false, onScreenWindowsOnly: true)
        let mid = area.map { CGPoint(x: $0.midX, y: $0.midY) }
        guard let d = content.displays.first(where: { d in mid.map { d.frame.contains($0) } ?? (d.displayID == CGMainDisplayID()) }) ?? content.displays.first
        else { throw KError("no display") }
        let hide = content.applications.filter { !policy.canRead($0.bundleIdentifier) || $0.processID == getpid() || $0.bundleIdentifier == "dev.wingmate.app" }
        let filter = SCContentFilter(display: d, excludingApplications: hide, exceptingWindows: [])
        let crop = area.map { $0.intersection(d.frame) } ?? d.frame
        guard crop.width > 1, crop.height > 1 else { throw KError("window is off screen") }
        let scale = min(maxSide / max(crop.width, crop.height), 2)
        let c = SCStreamConfiguration()
        c.sourceRect = crop.offsetBy(dx: -d.frame.minX, dy: -d.frame.minY)
        c.width = Int(crop.width * scale); c.height = Int(crop.height * scale); c.showsCursor = true
        let img = try await SCScreenshotManager.captureImage(contentFilter: filter, configuration: c)
        let data = NSMutableData()
        guard let dest = CGImageDestinationCreateWithData(data, UTType.jpeg.identifier as CFString, 1, nil) else { throw KError("cannot encode image") }
        CGImageDestinationAddImage(dest, img, [kCGImageDestinationLossyCompressionQuality: 0.7] as CFDictionary)
        guard CGImageDestinationFinalize(dest) else { throw KError("cannot encode image") }
        return Shot(image: img, jpeg: data as Data, width: img.width, height: img.height, area: crop)
    }
}
