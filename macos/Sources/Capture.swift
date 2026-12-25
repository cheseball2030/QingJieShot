import AppKit
import ScreenCaptureKit
import UniformTypeIdentifiers

@MainActor
enum ShotFiles {
    private static func png(_ image: CGImage) -> Data? {
        NSBitmapImageRep(cgImage: image).representation(using: .png, properties: [:])
    }

    static func copy(_ image: CGImage) {
        guard let data = png(image) else { NSSound.beep(); return }
        let board = NSPasteboard.general
        board.clearContents()
        if !board.setData(data, forType: .png) { NSSound.beep() }
    }

    static func save(_ image: CGImage) {
        let panel = NSSavePanel()
        panel.allowedContentTypes = [.png]
        let formatter = DateFormatter()
        formatter.dateFormat = "yyyy-MM-dd HH.mm.ss"
        panel.nameFieldStringValue = "轻截 \(formatter.string(from: Date())).png"
        NSApp.activate(ignoringOtherApps: true)
        guard panel.runModal() == .OK, let url = panel.url else { return }
        do {
            guard let data = png(image) else { throw CocoaError(.fileWriteUnknown) }
            try data.write(to: url, options: .atomic)
        } catch {
            NSAlert(error: error).runModal()
        }
    }

    static func selfTest() -> Bool {
        guard let ctx = CGContext(data: nil, width: 120, height: 60, bitsPerComponent: 8,
            bytesPerRow: 0, space: CGColorSpaceCreateDeviceRGB(),
            bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) else { return false }
        ctx.setFillColor(red: 0, green: 0.8, blue: 0.5, alpha: 1)
        ctx.fill(CGRect(x: 0, y: 0, width: 120, height: 60))
        guard let image = ctx.makeImage(), let data = png(image),
              let result = NSBitmapImageRep(data: data) else { return false }
        return result.pixelsWide == 120 && result.pixelsHigh == 60
    }
}

@MainActor
enum DesktopCapture {
    static func frames() async throws -> [(NSScreen, CGImage)] {
        let screens: [(NSScreen, CGDirectDisplayID)] = NSScreen.screens.compactMap { screen in
            guard let number = screen.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? NSNumber
                else { return nil }
            return (screen, number.uint32Value)
        }
        var result: [(NSScreen, CGImage)] = []
        if #available(macOS 14, *) {
            let content = try await SCShareableContent.excludingDesktopWindows(false, onScreenWindowsOnly: true)
            for (screen, id) in screens {
                guard let display = content.displays.first(where: { $0.displayID == id }) else { continue }
                let filter = SCContentFilter(display: display, excludingWindows: [])
                let config = SCStreamConfiguration()
                let bounds = screen.convertRectToBacking(NSRect(origin: .zero, size: screen.frame.size))
                config.width = Int(bounds.width.rounded())
                config.height = Int(bounds.height.rounded())
                config.showsCursor = false
                let frame = try await SCScreenshotManager.captureImage(contentFilter: filter, configuration: config)
                result.append((screen, frame))
            }
        } else {
            // macOS 13 predates the one-shot ScreenCaptureKit API.
            for (screen, id) in screens {
                if let frame = CGDisplayCreateImage(id) { result.append((screen, frame)) }
            }
        }
        guard !result.isEmpty else { throw CocoaError(.fileReadUnknown) }
        return result
    }
}
