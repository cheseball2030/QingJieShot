@preconcurrency import AppKit
import CoreText

enum ShotAction { case copy, save, pin, ocr, translate }

private enum ShotTool: Int { case move, box, arrow, pen, text, cover }

// All drawing coordinates are local to one display, measured in points from
// its top-left corner. Captured image pixels may have a non-integral scale.
private struct ShotMark {
    let tool: ShotTool
    var points: [CGPoint]
    var text = ""

    func paint(in context: CGContext) {
        guard let a = points.first, let b = points.last else { return }
        context.saveGState()
        defer { context.restoreGState() }
        let red = CGColor(srgbRed: 1, green: 0.22, blue: 0.28, alpha: 1)
        context.setStrokeColor(red)
        context.setFillColor(red)
        context.setLineWidth(3)
        context.setLineCap(.round)
        context.setLineJoin(.round)
        switch tool {
        case .box:
            context.stroke(ShotCrop.rect(a, b))
        case .cover:
            // Opaque, outward-rounded at the final output scale.
            context.setFillColor(CGColor(gray: 0, alpha: 1))
            let pixels = ShotCrop.outward(ShotCrop.rect(a, b).applying(context.ctm))
            context.fill(pixels.applying(context.ctm.inverted()))
        case .arrow:
            let angle = atan2(b.y - a.y, b.x - a.x)
            let size = min(16, hypot(b.x - a.x, b.y - a.y) * 0.5)
            context.move(to: a)
            context.addLine(to: b)
            for t in [angle - 0.48, angle + 0.48] {
                context.move(to: b)
                context.addLine(to: CGPoint(x: b.x - cos(t) * size, y: b.y - sin(t) * size))
            }
            context.strokePath()
        case .pen:
            context.addLines(between: points)
            context.strokePath()
        case .text:
            // CoreText baselines point up even though the canvas points down.
            let font = CTFontCreateUIFontForLanguage(.emphasizedSystem, 18, nil)
                ?? CTFontCreateWithName("Helvetica-Bold" as CFString, 18, nil)
            let attrs: [NSAttributedString.Key: Any] = [
                NSAttributedString.Key(kCTFontAttributeName as String): font,
                NSAttributedString.Key(kCTForegroundColorAttributeName as String): red
            ]
            let value = NSAttributedString(string: text, attributes: attrs)
            let line = CTLineCreateWithAttributedString(value as CFAttributedString)
            context.translateBy(x: a.x, y: a.y + CTFontGetAscent(font))
            context.scaleBy(x: 1, y: -1)
            context.textMatrix = .identity
            context.textPosition = .zero
            CTLineDraw(line, context)
        case .move: break
        }
    }
}

private enum ShotCrop {
    static func rect(_ a: CGPoint, _ b: CGPoint) -> CGRect {
        CGRect(x: min(a.x, b.x), y: min(a.y, b.y), width: abs(a.x - b.x), height: abs(a.y - b.y))
    }

    // A pixel-aligned point divided by a fractional scale can land just
    // past its original pixel when transformed back. Preserve real fractions.
    static func outward(_ rect: CGRect) -> CGRect {
        func snap(_ x: CGFloat) -> CGFloat {
            abs(x - x.rounded()) < 1e-7 ? x.rounded() : x
        }
        let x = floor(snap(rect.minX)), y = floor(snap(rect.minY))
        return CGRect(x: x, y: y, width: ceil(snap(rect.maxX)) - x, height: ceil(snap(rect.maxY)) - y)
    }

    static func pixels(_ rect: CGRect, _ size: CGSize, _ image: CGImage) -> CGRect {
        guard size.width > 0, size.height > 0 else { return .null }
        let extent = CGRect(x: 0, y: 0, width: CGFloat(image.width), height: CGFloat(image.height))
        let scale = CGAffineTransform(scaleX: extent.width / size.width, y: extent.height / size.height)
        return outward(rect.applying(scale)).intersection(extent)
    }

    static func render(_ image: CGImage, _ size: CGSize, _ rect: CGRect, _ marks: [ShotMark]) -> CGImage? {
        let px = pixels(rect, size, image)
        guard !px.isEmpty, let source = image.cropping(to: px) else { return nil }
        guard !marks.isEmpty else { return source }
        guard let c = bitmap(source.width, source.height) else { return nil }
        c.interpolationQuality = .none
        c.draw(source, in: CGRect(origin: .zero, size: px.size))
        c.translateBy(x: -px.minX, y: px.maxY)
        c.scaleBy(x: CGFloat(image.width) / size.width, y: -CGFloat(image.height) / size.height)
        for mark in marks { mark.paint(in: c) }
        return c.makeImage()
    }

    static func bitmap(_ width: Int, _ height: Int) -> CGContext? {
        CGContext(data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: 0,
                  space: CGColorSpace(name: CGColorSpace.sRGB) ?? CGColorSpaceCreateDeviceRGB(),
                  bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue | CGBitmapInfo.byteOrder32Big.rawValue)
    }
}

@MainActor
final class SelectionSession {
    private let images: [(NSScreen, CGImage)]
    private let mode: ShotMode
    private var completion: ((CGImage?, ShotAction) -> Void)?
    private var windows = [ShotWindow]()
    private var keyMonitor: Any?
    private var observers = [NSObjectProtocol]()
    private weak var active: ShotCanvas?

    init(images: [(NSScreen, CGImage)], mode: ShotMode, completion: @escaping (CGImage?, ShotAction) -> Void) {
        self.images = images
        self.mode = mode
        self.completion = completion
    }

    func start() {
        guard windows.isEmpty, completion != nil else { return }
        guard !images.isEmpty else { cancel(); return }
        for (screen, image) in images {
            // This initializer takes global AppKit coordinates, including
            // negative origins on displays to the left or below the primary.
            let frame = screen.frame
            let window = ShotWindow(contentRect: frame, styleMask: .borderless, backing: .buffered, defer: false)
            window.isReleasedWhenClosed = false
            window.level = .screenSaver
            window.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .ignoresCycle]
            window.hasShadow = false
            window.animationBehavior = .none
            window.acceptsMouseMovedEvents = true
            let canvas = ShotCanvas(size: frame.size, image: image, mode: mode)
            canvas.session = self
            window.contentView = canvas
            window.setFrame(frame, display: false)
            windows.append(window)
        }
        NSApp.activate(ignoringOtherApps: true)
        for window in windows { window.orderFrontRegardless() }
        let preferred = windowAtPointer ?? windows[0]
        preferred.makeKeyAndOrderFront(nil)
        if let canvas = preferred.contentView as? ShotCanvas { focus(canvas) }
        keyMonitor = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { [weak self] event in
            guard let self, self.completion != nil else { return event }
            if event.keyCode == 53 {
                if self.active?.discardEditor() != true { self.cancel() }
                return nil
            }
            if event.modifierFlags.contains(.command), event.charactersIgnoringModifiers?.lowercased() == "a",
               self.active?.canUseShortcuts == true, let canvas = self.windowAtPointer?.contentView as? ShotCanvas {
                self.focus(canvas)
            }
            return self.active?.shortcut(event) == true ? nil : event
        }
        for note in [NSApplication.didResignActiveNotification, NSApplication.didChangeScreenParametersNotification] {
            observers.append(NotificationCenter.default.addObserver(forName: note, object: nil, queue: .main) {
                [weak self] _ in MainActor.assumeIsolated { self?.cancel() }
            })
        }
    }

    private var windowAtPointer: ShotWindow? {
        let point = NSEvent.mouseLocation
        return windows.first { $0.frame.contains(point) }
    }

    fileprivate func focus(_ canvas: ShotCanvas) {
        if canvas !== active {
            active?.clear()
            active = canvas
        }
        canvas.window?.makeKey()
        canvas.window?.makeFirstResponder(canvas)
    }

    func cancel() { finish(nil, .copy) }

    fileprivate func finish(_ image: CGImage?, _ action: ShotAction) {
        guard let callback = completion else { return }
        completion = nil
        if let keyMonitor { NSEvent.removeMonitor(keyMonitor) }
        keyMonitor = nil
        for observer in observers { NotificationCenter.default.removeObserver(observer) }
        observers.removeAll()
        for window in windows {
            window.orderOut(nil)
            window.contentView = nil
            window.close()
        }
        windows.removeAll()
        callback(image, action)
    }

    nonisolated static func selfTest() -> Bool {
        let fractional = CGRect(x: 0, y: 0, width: 7 / CGFloat(1.2), height: 5)
        guard let scaled = ShotCrop.bitmap(120, 60)?.makeImage(),
              ShotCrop.pixels(fractional, CGSize(width: 100, height: 50), scaled)
                  == CGRect(x: 0, y: 0, width: 7, height: 6) else { return false }
        let size = CGSize(width: 10, height: 6)
        let rect = ShotCrop.rect(CGPoint(x: 8, y: 5), CGPoint(x: 2, y: 1))
        guard let c = ShotCrop.bitmap(20, 12) else { return false }
        c.setFillColor(CGColor(srgbRed: 1, green: 0, blue: 0, alpha: 1))
        c.fill(CGRect(x: 0, y: 6, width: 20, height: 6))
        c.setFillColor(CGColor(srgbRed: 0, green: 1, blue: 0, alpha: 1))
        c.fill(CGRect(x: 0, y: 0, width: 20, height: 6))
        let mask = ShotMark(tool: .cover, points: [CGPoint(x: 2, y: 1), CGPoint(x: 4, y: 2)])
        guard let original = c.makeImage(),
              ShotCrop.pixels(CGRect(x: -1, y: -2, width: 2.25, height: 3.25), size, original)
                == CGRect(x: 0, y: 0, width: 3, height: 3),
              let crop = ShotCrop.render(original, size, rect, []),
              let marked = ShotCrop.render(original, size, rect, [mask]),
              crop.width == 12, crop.height == 8, marked.width == 12, marked.height == 8,
              let probe = ShotCrop.bitmap(1, 1), let data = probe.data else { return false }
        func sample(_ image: CGImage, _ x: Int, _ y: Int) -> (UInt8, UInt8) {
            guard let pixel = image.cropping(to: CGRect(x: CGFloat(x), y: CGFloat(y), width: 1, height: 1))
                else { return (127, 127) }
            probe.draw(pixel, in: CGRect(x: 0, y: 0, width: 1, height: 1))
            let bytes = data.assumingMemoryBound(to: UInt8.self)
            return (bytes[0], bytes[1])
        }
        return sample(crop, 1, 1).0 > 240 && sample(marked, 1, 1) == (0, 0)
            && sample(marked, 10, 1).0 > 240 && sample(marked, 1, 7).1 > 240
    }
}

private final class ShotWindow: NSWindow {
    override var canBecomeKey: Bool { true }
}

private final class ShotButton: NSButton {
    var chosen = false { didSet { needsDisplay = true } }
    var primary = false
    private var hover = false { didSet { needsDisplay = true } }
    private var tracking: NSTrackingArea?

    override func updateTrackingAreas() {
        super.updateTrackingAreas()
        if let tracking { removeTrackingArea(tracking) }
        let area = NSTrackingArea(rect: .zero, options: [.mouseEnteredAndExited, .activeAlways, .inVisibleRect],
                                  owner: self, userInfo: nil)
        addTrackingArea(area)
        tracking = area
    }

    override func mouseEntered(with event: NSEvent) { hover = true }
    override func mouseExited(with event: NSEvent) { hover = false }

    override func draw(_ dirtyRect: NSRect) {
        let green = NSColor(srgbRed: 0.0, green: 0.59, blue: 0.36, alpha: 1)
        let color: NSColor = primary ? green : chosen ? NSColor.systemGreen.withAlphaComponent(0.22)
            : hover && isEnabled ? NSColor.labelColor.withAlphaComponent(0.09) : .clear
        color.setFill()
        NSBezierPath(roundedRect: bounds, xRadius: 7, yRadius: 7).fill()
        super.draw(dirtyRect)
    }
}

private final class ShotCanvas: NSView {
    private enum Gesture {
        case idle, select(CGPoint), move(CGPoint, CGRect), resize(CGPoint), draw
    }
    private let source: CGImage
    private let mode: ShotMode
    fileprivate weak var session: SelectionSession?
    private var selection = CGRect.zero
    private var marks = [ShotMark]()
    private var draft: ShotMark?
    private var gesture = Gesture.idle
    private var tool = ShotTool.move
    private var editor: NSTextField?
    private let palette = NSVisualEffectView()
    private var buttons = [ShotButton]()
    private let accent = NSColor.systemGreen

    init(size: CGSize, image: CGImage, mode: ShotMode) {
        source = image
        self.mode = mode
        super.init(frame: CGRect(origin: .zero, size: size))
        palette.material = .popover
        palette.blendingMode = .withinWindow
        palette.state = .active
        palette.wantsLayer = true
        palette.layer?.cornerRadius = 13
        palette.layer?.masksToBounds = true
        palette.layer?.borderWidth = 0.75
        palette.layer?.borderColor = NSColor.gray.withAlphaComponent(0.28).cgColor
        palette.isHidden = true
        addSubview(palette)
        buildPalette()
    }

    required init?(coder: NSCoder) { return nil }
    override var isFlipped: Bool { true }
    override var acceptsFirstResponder: Bool { true }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }

    private func buildPalette() {
        // First six tags map directly to ShotTool.rawValue.
        let commands: [(String, String, String, CGFloat)] = [
            ("arrow.up.and.down.and.arrow.left.and.right", "", "移动  V", 32),
            ("rectangle", "", "矩形  R", 32), ("arrow.up.right", "", "箭头  A", 32),
            ("pencil.tip", "", "画笔  D", 32), ("textformat", "", "文字  W", 32),
            ("rectangle.fill", "", "实色遮盖  B", 32), ("arrow.uturn.backward", "", "撤销  ⌘Z", 32),
            ("text.viewfinder", "提取文字", "提取文字  T", 90),
            ("character.bubble", "翻译", "翻译  F", 66),
            ("pin", "", "贴图  P", 32), ("square.and.arrow.down", "", "保存  ⌘S", 32),
            ("xmark", "", "取消  Esc", 32), ("checkmark", "复制", "复制  ↩", 68)
        ]
        var x: CGFloat = 7, width: CGFloat = 0, row = 0
        for (tag, entry) in commands.enumerated() {
            let (symbol, title, hint, w) = entry
            if x + w + 7 > bounds.width - 12 && x > 7 { x = 7; row += 1 }
            let button = ShotButton(frame: NSRect(x: x, y: CGFloat(row) * 36, width: w, height: 32))
            button.tag = tag
            button.toolTip = hint
            button.setAccessibilityLabel(hint)
            button.target = self
            button.action = #selector(clicked(_:))
            button.isBordered = false
            button.primary = tag == 12
            button.font = .systemFont(ofSize: 13, weight: .medium)
            button.title = title
            button.image = NSImage(systemSymbolName: symbol, accessibilityDescription: hint)?
                .withSymbolConfiguration(.init(pointSize: 15, weight: .medium))
            button.imagePosition = title.isEmpty ? .imageOnly : .imageLeft
            if button.primary {
                button.contentTintColor = .white
                button.attributedTitle = NSAttributedString(string: title, attributes: [
                    .font: NSFont.systemFont(ofSize: 13, weight: .semibold), .foregroundColor: NSColor.white
                ])
            } else if tag == 11 { button.contentTintColor = .systemRed }
            palette.addSubview(button)
            buttons.append(button)
            x += w + (tag == 6 || tag == 8 || tag == 10 ? 8 : 2)
            width = max(width, x + 5)
        }
        let h = CGFloat(row) * 36 + 46
        palette.setFrameSize(CGSize(width: width, height: h))
        for button in buttons {
            button.setFrameOrigin(CGPoint(x: button.frame.minX, y: h - button.frame.minY - 39))
        }
    }

    private func refresh() {
        let visible: Bool
        if case .idle = gesture { visible = !selection.isEmpty && editor == nil } else { visible = false }
        palette.isHidden = !visible
        if visible {
            let w = palette.frame.width, h = palette.frame.height
            let x = max(6, min(selection.maxX - w, bounds.width - w - 6))
            let below = selection.maxY + 12, above = selection.minY - h - 12
            let y = below + h + 6 <= bounds.height ? below : above >= 6 ? above : bounds.height - h - 8
            palette.setFrameOrigin(CGPoint(x: x, y: y))
            for button in buttons where button.tag < 6 { button.chosen = button.tag == tool.rawValue }
            buttons[6].isEnabled = !marks.isEmpty
        }
        window?.invalidateCursorRects(for: self)
        needsDisplay = true
    }

    private var corners: [CGPoint] {
        [CGPoint(x: selection.minX, y: selection.minY), CGPoint(x: selection.maxX, y: selection.minY),
         CGPoint(x: selection.maxX, y: selection.maxY), CGPoint(x: selection.minX, y: selection.maxY)]
    }

    override func resetCursorRects() {
        super.resetCursorRects()
        addCursorRect(bounds, cursor: .crosshair)
        if !selection.isEmpty && tool == .move { addCursorRect(selection, cursor: .openHand) }
        if !palette.isHidden { addCursorRect(palette.frame, cursor: .arrow) }
    }

    private func label(_ text: String, x: CGFloat?, y: CGFloat) {
        let value = NSAttributedString(string: text, attributes: [
            .font: NSFont.systemFont(ofSize: 13, weight: .medium), .foregroundColor: NSColor.white
        ])
        let size = value.size()
        let width = ceil(size.width) + 24
        let origin = max(5, min(x ?? (bounds.width - width) / 2, bounds.width - width - 5))
        let rect = NSRect(x: origin, y: y, width: width, height: ceil(size.height) + 12)
        NSColor.black.withAlphaComponent(0.82).setFill()
        NSBezierPath(roundedRect: rect, xRadius: 8, yRadius: 8).fill()
        value.draw(at: CGPoint(x: origin + 12, y: y + 6))
    }

    override func draw(_ dirtyRect: NSRect) {
        guard let c = NSGraphicsContext.current?.cgContext else { return }
        c.saveGState()
        c.translateBy(x: 0, y: bounds.height)
        c.scaleBy(x: 1, y: -1)
        c.interpolationQuality = .none
        c.draw(source, in: bounds)
        c.restoreGState()

        c.saveGState()
        c.addRect(bounds)
        if !selection.isEmpty { c.addRect(selection) }
        c.setFillColor(CGColor(gray: 0, alpha: 0.43))
        c.drawPath(using: .eoFill)
        c.restoreGState()
        if selection.isEmpty {
            let hint: String
            switch mode {
            case .capture: hint = "拖动框选   ·   ⌘A 全屏   ·   Esc 取消"
            case .ocr: hint = "框选提取文字   ·   ⌘A 全屏   ·   Esc 取消"
            case .translate: hint = "框选翻译   ·   ⌘A 全屏   ·   Esc 取消"
            }
            label(hint, x: nil, y: 48)
            return
        }

        c.saveGState()
        c.clip(to: selection)
        for mark in marks { mark.paint(in: c) }
        draft?.paint(in: c)
        c.restoreGState()
        accent.setStroke()
        let border = NSBezierPath(rect: selection)
        border.lineWidth = 1.5
        border.stroke()
        if case .idle = gesture, tool == .move {
            for p in corners {
                let handle = NSBezierPath(ovalIn: NSRect(x: p.x - 4, y: p.y - 4, width: 8, height: 8))
                NSColor.white.setFill()
                handle.fill()
                handle.stroke()
            }
        }
        let px = ShotCrop.pixels(selection, bounds.size, source)
        let top = selection.minY - 38
        let below = selection.maxY + 8
        if top >= 5 || (palette.isHidden && below + 34 < bounds.height) {
            label("\(Int(px.width)) × \(Int(px.height))", x: selection.minX, y: top >= 5 ? top : below)
        }
    }

    private func point(_ event: NSEvent) -> CGPoint {
        let raw = convert(event.locationInWindow, from: nil)
        let sx = CGFloat(source.width) / bounds.width, sy = CGFloat(source.height) / bounds.height
        return CGPoint(x: max(0, min(bounds.width, (raw.x * sx).rounded() / sx)),
                       y: max(0, min(bounds.height, (raw.y * sy).rounded() / sy)))
    }

    fileprivate func clear() {
        _ = discardEditor()
        gesture = .idle
        marks.removeAll()
        draft = nil
        selection = .zero
        tool = .move
        refresh()
    }

    override func mouseDown(with event: NSEvent) {
        if editor != nil { commitEditor(); return }
        session?.focus(self)
        let p = point(event)
        if !palette.isHidden && palette.frame.contains(p) { return }
        if !selection.isEmpty && tool == .move,
           let i = corners.firstIndex(where: { hypot($0.x - p.x, $0.y - p.y) < 9 }) {
            gesture = .resize(corners[(i + 2) % 4])
        } else if !selection.contains(p) || selection.isEmpty {
            clear()
            gesture = .select(p)
        } else if tool == .move {
            if event.clickCount > 1 { send(.copy); return }
            gesture = .move(p, selection)
        } else if tool == .text {
            beginText(p)
        } else {
            draft = ShotMark(tool: tool, points: [p, p])
            gesture = .draw
        }
        refresh()
    }

    override func mouseDragged(with event: NSEvent) { update(point(event)) }

    private func update(_ p: CGPoint) {
        switch gesture {
        case .select(let start), .resize(let start):
            selection = ShotCrop.rect(start, p)
        case .move(let anchor, let original):
            let x = max(0, min(bounds.width - original.width, original.minX + p.x - anchor.x))
            let y = max(0, min(bounds.height - original.height, original.minY + p.y - anchor.y))
            let dx = x - selection.minX, dy = y - selection.minY
            for i in marks.indices {
                marks[i].points = marks[i].points.map { CGPoint(x: $0.x + dx, y: $0.y + dy) }
            }
            selection.origin = CGPoint(x: x, y: y)
        case .draw:
            let q = CGPoint(x: max(selection.minX, min(selection.maxX, p.x)),
                            y: max(selection.minY, min(selection.maxY, p.y)))
            if tool == .pen { draft?.points.append(q) }
            else { draft?.points[1] = q }
        case .idle: return
        }
        needsDisplay = true
    }

    override func mouseUp(with event: NSEvent) {
        if case .idle = gesture { return }
        update(point(event))
        if let mark = draft, let first = mark.points.first, mark.points.contains(where: { $0 != first }) {
            marks.append(mark)
        }
        draft = nil
        gesture = .idle
        if selection.width < 3 || selection.height < 3 { clear(); return }
        selected()
    }

    private func selected() {
        switch mode {
        case .capture: refresh()
        case .ocr: send(.ocr)
        case .translate: send(.translate)
        }
    }

    override func rightMouseDown(with event: NSEvent) { session?.cancel() }

    private func beginText(_ p: CGPoint) {
        let y = max(selection.minY, min(p.y, selection.maxY - 28))
        let x = max(selection.minX, min(p.x, selection.maxX - 80))
        let field = NSTextField(frame: NSRect(x: x, y: y, width: min(380, selection.maxX - x), height: 28))
        field.font = .systemFont(ofSize: 18, weight: .semibold)
        field.placeholderString = "输入文字，回车确认"
        field.target = self
        field.action = #selector(acceptText(_:))
        editor = field
        addSubview(field)
        window?.makeFirstResponder(field)
    }

    @objc private func acceptText(_ sender: NSTextField) { commitEditor() }

    private func commitEditor() {
        guard let field = editor else { return }
        let text = field.stringValue
        if !text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            marks.append(ShotMark(tool: .text, points: [field.frame.origin], text: text))
        }
        _ = discardEditor()
    }

    fileprivate func discardEditor() -> Bool {
        guard let field = editor else { return false }
        editor = nil
        field.removeFromSuperview()
        window?.makeFirstResponder(self)
        refresh()
        return true
    }

    @objc private func clicked(_ sender: NSButton) { performCommand(sender.tag) }

    private func performCommand(_ code: Int) {
        if let newTool = ShotTool(rawValue: code) {
            tool = newTool
            refresh()
            return
        }
        switch code {
        case 6: _ = marks.popLast(); refresh()
        case 7: send(.ocr)
        case 8: send(.translate)
        case 9: send(.pin)
        case 10: send(.save)
        case 11: session?.cancel()
        case 12: send(.copy)
        default: break
        }
    }

    fileprivate var canUseShortcuts: Bool {
        guard case .idle = gesture else { return false }
        return editor == nil
    }

    fileprivate func shortcut(_ event: NSEvent) -> Bool {
        guard canUseShortcuts else { return false }
        let key = event.charactersIgnoringModifiers?.lowercased() ?? ""
        if event.modifierFlags.contains(.command) {
            switch key {
            case "a": clear(); selection = bounds; selected()
            case "c": send(.copy)
            case "s": send(.save)
            case "z": performCommand(6)
            default: return false
            }
            return true
        }
        guard !selection.isEmpty, event.modifierFlags.intersection([.control, .option]).isEmpty else { return false }
        if event.keyCode == 36 || event.keyCode == 76 { send(.copy); return true }
        if event.keyCode == 99 { send(.pin); return true }
        let codes = ["v": 0, "r": 1, "a": 2, "d": 3, "w": 4, "b": 5, "t": 7, "f": 8, "p": 9]
        guard let code = codes[key] else { return false }
        performCommand(code)
        return true
    }

    private func send(_ action: ShotAction) {
        guard !selection.isEmpty else { return }
        guard let image = ShotCrop.render(source, bounds.size, selection, marks) else {
            NSSound.beep()
            refresh()
            return
        }
        session?.finish(image, action)
    }
}
