import AppKit
import ServiceManagement

extension ShotMode {
    var title: String {
        switch self {
        case .capture: return "截图"
        case .ocr: return "提取文字"
        case .translate: return "截图翻译"
        }
    }

    var symbol: String {
        switch self {
        case .capture: return "viewfinder"
        case .ocr: return "text.viewfinder"
        case .translate: return "character.bubble"
        }
    }
}

@main @MainActor
final class QingJie: NSObject, NSApplicationDelegate, NSMenuDelegate {
    private let status = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
    private let menu = NSMenu()
    private lazy var hotkeys = Hotkeys { [weak self] mode in self?.capture(mode) }
    private lazy var preferences = Preferences(hotkeys)
    private lazy var textPanel = TextPanel()
    private let pins = Pins()
    private var selection: SelectionSession?
    private var capturing = false

    static func main() {
        let app = NSApplication.shared
        app.setActivationPolicy(.accessory)
        if CommandLine.arguments.contains("--self-test") {
            let checks = [
                ("Hotkeys", Hotkeys.selfTest()), ("Selection", SelectionSession.selfTest()),
                ("Text", TextPanel.selfTest()), ("PNG", ShotFiles.selfTest()),
                ("Vision", TextPanel.visionTest())
            ]
            for (name, passed) in checks { print("\(name): \(passed ? "PASS" : "FAIL")") }
            exit(checks.allSatisfy { $0.1 } ? 0 : 1)
        }
        if let id = Bundle.main.bundleIdentifier,
           let existing = NSRunningApplication.runningApplications(withBundleIdentifier: id)
                .first(where: { $0.processIdentifier != ProcessInfo.processInfo.processIdentifier }) {
            existing.activate(options: [.activateAllWindows])
            return
        }
        let delegate = QingJie()
        app.delegate = delegate
        withExtendedLifetime(delegate) { app.run() }
    }

    func applicationDidFinishLaunching(_ notification: Notification) {
        if let path = Bundle.main.url(forResource: "Menu", withExtension: "png"),
           let symbol = NSImage(contentsOf: path) {
            symbol.isTemplate = true
            symbol.size = NSSize(width: 18, height: 18)
            status.button?.image = symbol
        } else { status.button?.title = "轻截" }
        status.button?.toolTip = "轻截"
        status.menu = menu
        menu.delegate = self
        installEditMenu()
        let failures = hotkeys.registerSaved()
        if !failures.isEmpty || !UserDefaults.standard.bool(forKey: "welcomed") {
            preferences.show(message: failures.joined(separator: "\n"))
            UserDefaults.standard.set(true, forKey: "welcomed")
        }
    }

    private func installEditMenu() {
        // Keep standard macOS responder-chain commands available in the text editor.
        let bar = NSMenu()
        let app = NSMenu()
        app.addItem(withTitle: "退出轻截", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q")
        let appItem = NSMenuItem()
        appItem.submenu = app
        bar.addItem(appItem)
        let edit = NSMenu(title: "编辑")
        for (name, action, key) in [("撤销", "undo:", "z"), ("剪切", "cut:", "x"), ("复制", "copy:", "c"),
                                    ("粘贴", "paste:", "v"), ("全选", "selectAll:", "a")] {
            edit.addItem(withTitle: name, action: NSSelectorFromString(action), keyEquivalent: key)
        }
        let item = NSMenuItem()
        item.submenu = edit
        bar.addItem(item)
        NSApp.mainMenu = bar
    }

    func menuNeedsUpdate(_ menu: NSMenu) {
        menu.removeAllItems()
        func add(_ title: String, _ symbol: String, _ selector: Selector, _ key: String = "") -> NSMenuItem {
            let item = NSMenuItem(title: title, action: selector, keyEquivalent: key)
            item.target = self
            item.image = NSImage(systemSymbolName: symbol, accessibilityDescription: nil)
            menu.addItem(item)
            return item
        }
        for mode in ShotMode.allCases {
            let item = add(mode.title + "     " + hotkeys.display(mode), mode.symbol, #selector(start(_:)))
            item.representedObject = mode.rawValue
        }
        menu.addItem(.separator())
        if pins.count > 0 {
            _ = add("关闭所有贴图（\(pins.count)）", "pin.slash", #selector(clearPins))
        }
        _ = add("轻截设置…", "gearshape", #selector(settings), ",")
        _ = add("退出轻截", "power", #selector(quit), "q")
    }

    @objc private func start(_ item: NSMenuItem) {
        if let raw = item.representedObject as? String, let mode = ShotMode(rawValue: raw) { capture(mode) }
    }
    @objc private func clearPins() { pins.closeAll() }
    @objc private func settings() { preferences.show() }
    @objc private func quit() { NSApp.terminate(nil) }

    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        if !flag { settings() }
        return true
    }

    func applicationDidChangeScreenParameters(_ notification: Notification) { selection?.cancel() }

    private func capture(_ mode: ShotMode) {
        guard !capturing, selection == nil, NSApp.modalWindow == nil else { return }
        guard CGPreflightScreenCaptureAccess() || CGRequestScreenCaptureAccess() else {
            preferences.show(message: "请在系统设置中允许轻截录屏，退出轻截后重新打开。")
            return
        }
        preferences.hide()
        capturing = true
        Task { @MainActor [self] in
            defer { capturing = false }
            do {
                // Wait for the status menu and the settings window to leave the screen.
                try await Task.sleep(nanoseconds: 175_000_000)
                let screens = try await DesktopCapture.frames()
                let session = SelectionSession(images: screens, mode: mode) { [weak self] image, action in
                    guard let self else { return }
                    self.selection = nil
                    guard let image else { return }
                    switch action {
                    case .copy: ShotFiles.copy(image)
                    case .save: ShotFiles.save(image)
                    case .pin: self.pins.show(image)
                    case .ocr, .translate: self.textPanel.show(image, translate: action == .translate)
                    }
                }
                selection = session
                session.start()
            } catch {
                preferences.show(message: "未能读取画面。请检查屏幕录制权限和显示器连接后重试。")
            }
        }
    }
}
