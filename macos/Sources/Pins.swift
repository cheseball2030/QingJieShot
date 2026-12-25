import AppKit

@MainActor
final class Pins: NSObject, NSWindowDelegate {
    private var windows: [NSWindow] = []
    var count: Int { windows.count }

    func show(_ image: CGImage) {
        let pointer = NSEvent.mouseLocation
        guard let screen = NSScreen.screens.first(where: { $0.frame.contains(pointer) }) ?? NSScreen.main,
              image.width > 0, image.height > 0 else { return }
        let window = PinWindow(contentRect: NSRect(origin: pointer, size: NSSize(width: 1, height: 1)),
                               styleMask: .borderless, backing: .buffered, defer: false)
        window.title = "轻截贴图"
        window.isReleasedWhenClosed = false
        window.hasShadow = true
        window.isOpaque = false
        window.backgroundColor = .clear
        window.level = .floating
        window.hidesOnDeactivate = false
        window.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary]
        let view = PinView(image)
        window.contentView = view
        view.fit(on: screen, scale: 1, center: pointer)
        windows.append(window)
        window.delegate = self
        window.makeKeyAndOrderFront(nil)
        window.makeFirstResponder(view)
    }

    func closeAll() {
        // Closing a window synchronously removes it from the live collection.
        let snapshot = windows
        for window in snapshot { window.close() }
    }

    func windowWillClose(_ notification: Notification) {
        guard let window = notification.object as? PinWindow else { return }
        window.delegate = nil
        windows.removeAll { $0 === window }
        window.contentView = nil
    }

    func windowDidChangeScreen(_ notification: Notification) {
        guard let window = notification.object as? PinWindow, let screen = window.screen,
              let view = window.contentView as? PinView else { return }
        view.constrain(to: screen)
    }
}

private final class PinWindow: NSWindow {
    override var canBecomeKey: Bool { true }

    override func performKeyEquivalent(with event: NSEvent) -> Bool {
        if event.modifierFlags.intersection([.command, .option, .shift, .control]) == .command,
           let view = contentView as? PinView {
            switch event.charactersIgnoringModifiers?.lowercased() {
            case "c": view.copyOriginal(); return true
            case "s": view.saveOriginal(); return true
            default: break
            }
        }
        return super.performKeyEquivalent(with: event)
    }
}

private final class PinView: NSView {
    private let image: CGImage
    private var zoom: CGFloat = 1
    private var dragOffset: NSPoint?

    init(_ original: CGImage) {
        image = original
        super.init(frame: NSRect(x: 0, y: 0, width: 1, height: 1))
        autoresizingMask = [.width, .height]
        toolTip = "拖动移动 · 滚轮缩放 · 右键更多 · 双击关闭"
    }

    required init?(coder: NSCoder) { fatalError("PinView is created in code") }
    override var acceptsFirstResponder: Bool { true }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }

    override func draw(_ dirtyRect: NSRect) {
        guard let context = NSGraphicsContext.current?.cgContext else { return }
        context.interpolationQuality = zoom > 1 ? .none : .high
        context.draw(image, in: bounds)
    }

    // The original bitmap is never resampled for copying or saving. At 1x each
    // image pixel corresponds to one backing pixel on the current display.
    func fit(on screen: NSScreen, scale: CGFloat, center: NSPoint, anchor: NSPoint = NSPoint(x: 0.5, y: 0.5)) {
        guard let window else { return }
        let area = screen.visibleFrame
        let w = CGFloat(image.width) / screen.backingScaleFactor
        let h = CGFloat(image.height) / screen.backingScaleFactor
        let maximum = min(12, area.width / w, area.height / h)
        let minimum = min(1, 38 / max(w, h))
        zoom = min(maximum, max(minimum, scale))
        let width = min(area.width, max(1, w * zoom))
        let height = min(area.height, max(1, h * zoom))
        let x = min(area.maxX - width, max(area.minX, center.x - anchor.x * width))
        let y = min(area.maxY - height, max(area.minY, center.y - anchor.y * height))
        let frame = NSRect(x: x, y: y, width: width, height: height)
        if window.frame != frame { window.setFrame(frame, display: true) }
        needsDisplay = true
    }

    func constrain(to screen: NSScreen) {
        guard dragOffset == nil, let window else { return }
        fit(on: screen, scale: zoom, center: NSPoint(x: window.frame.midX, y: window.frame.midY))
    }

    override func mouseDown(with event: NSEvent) {
        guard let window else { return }
        if event.clickCount >= 2 { window.close(); return }
        window.makeKeyAndOrderFront(nil)
        window.makeFirstResponder(self)
        dragOffset = event.locationInWindow
    }

    override func mouseDragged(with event: NSEvent) {
        guard let offset = dragOffset else { return }
        let point = NSEvent.mouseLocation
        window?.setFrameOrigin(NSPoint(x: point.x - offset.x, y: point.y - offset.y))
    }

    override func mouseUp(with event: NSEvent) {
        dragOffset = nil
        if let screen = window?.screen ?? NSScreen.main { constrain(to: screen) }
    }

    override func scrollWheel(with event: NSEvent) {
        guard dragOffset == nil, let window, let screen = window.screen, event.scrollingDeltaY != 0 else { return }
        let amount = event.scrollingDeltaY * (event.hasPreciseScrollingDeltas ? 0.009 : 0.13)
        let p = event.locationInWindow
        let ratio = NSPoint(x: p.x / window.frame.width, y: p.y / window.frame.height)
        fit(on: screen, scale: zoom * exp(min(0.4, max(-0.4, amount))),
            center: window.convertPoint(toScreen: p), anchor: ratio)
    }

    override func keyDown(with event: NSEvent) {
        if event.keyCode == 53 { window?.close(); return }
        if event.charactersIgnoringModifiers == "1" { resetZoom(); return }
        super.keyDown(with: event)
    }

    override func rightMouseDown(with event: NSEvent) {
        let popup = NSMenu()
        func add(_ name: String, _ action: Selector, key: String = "") {
            let item = popup.addItem(withTitle: name, action: action, keyEquivalent: key)
            item.target = self
        }
        add("复制原图", #selector(copyOriginal), key: "c")
        add("另存为…", #selector(saveOriginal), key: "s")
        popup.addItem(.separator())
        add("原始大小    1", #selector(resetZoom))
        add("关闭贴图    Esc", #selector(closePin))
        NSMenu.popUpContextMenu(popup, with: event, for: self)
    }

    @objc func copyOriginal() { ShotFiles.copy(image) }
    @objc func saveOriginal() { ShotFiles.save(image) }
    @objc private func closePin() { window?.close() }
    @objc private func resetZoom() {
        guard let window, let screen = window.screen else { return }
        fit(on: screen, scale: 1, center: NSPoint(x: window.frame.midX, y: window.frame.midY))
    }
}
