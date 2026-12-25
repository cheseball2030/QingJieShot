@preconcurrency import AppKit
import Carbon.HIToolbox

enum ShotMode: String, CaseIterable {
    case capture, ocr, translate

    fileprivate var shortcutLabel: String {
        switch self {
        case .capture: return "截图"
        case .ocr: return "提取文字"
        case .translate: return "翻译"
        }
    }
}

fileprivate struct ShotShortcut: Hashable, Codable {
    let key: UInt32
    let modifiers: UInt32

    private static let symbols: [(NSEvent.ModifierFlags, UInt32, String)] = [
        (.control, UInt32(controlKey), "⌃"), (.option, UInt32(optionKey), "⌥"),
        (.shift, UInt32(shiftKey), "⇧"), (.command, UInt32(cmdKey), "⌘")
    ]
    private static let mask = UInt32(controlKey | optionKey | shiftKey | cmdKey)

    // Carbon virtual key codes are physical keys. Option and the active input
    // method must not turn the recorded letter into an accented character.
    private static let keyNames: [UInt32: String] = [
        0:"A", 1:"S", 2:"D", 3:"F", 4:"H", 5:"G", 6:"Z", 7:"X", 8:"C", 9:"V",
        11:"B", 12:"Q", 13:"W", 14:"E", 15:"R", 16:"Y", 17:"T", 18:"1", 19:"2",
        20:"3", 21:"4", 22:"6", 23:"5", 24:"=", 25:"9", 26:"7", 27:"-", 28:"8",
        29:"0", 30:"]", 31:"O", 32:"U", 33:"[", 34:"I", 35:"P", 36:"↩", 37:"L",
        38:"J", 39:"'", 40:"K", 41:";", 42:"\\", 43:",", 44:"/", 45:"N", 46:"M",
        47:".", 48:"⇥", 49:"空格", 50:"｀", 51:"⌫", 117:"⌦",
        122:"F1", 120:"F2", 99:"F3", 118:"F4", 96:"F5", 97:"F6", 98:"F7",
        100:"F8", 101:"F9", 109:"F10", 103:"F11", 111:"F12", 105:"F13",
        107:"F14", 113:"F15", 106:"F16", 64:"F17", 79:"F18", 80:"F19", 90:"F20",
        123:"←", 124:"→", 125:"↓", 126:"↑", 115:"↖", 119:"↘", 116:"⇞", 121:"⇟"
    ]

    init(_ code: Int, flags: NSEvent.ModifierFlags) {
        key = UInt32(code)
        modifiers = Self.symbols.reduce(UInt32(0)) { flags.contains($1.0) ? $0 | $1.1 : $0 }
    }

    var title: String {
        let prefix = Self.symbols.filter { modifiers & $0.1 != 0 }.map { $0.2 }.joined()
        return prefix + (Self.keyNames[key] ?? "?")
    }

    var validationError: String? {
        guard Self.keyNames[key] != nil, modifiers & ~Self.mask == 0 else {
            return "不支持这个键，请换一个。"
        }
        guard modifiers & UInt32(controlKey | optionKey | cmdKey) != 0 else {
            return "请同时按住 ⌃、⌥ 或 ⌘ 中的至少一个键。"
        }
        // Essential app commands may not be listed in Keyboard Settings.
        if ["⌘Q", "⌘W", "⌘H", "⌘M", "⌘,", "⌘A", "⌘C", "⌘X", "⌘V", "⌘Z", "⌘S",
            "⌘⇥", "⇧⌘⇥", "⌘空格", "⌥⌘空格", "⌃⌘Q", "⇧⌘Q",
            "⇧⌘3", "⇧⌘4", "⇧⌘5", "⇧⌘6", "⌃⇧⌘3", "⌃⇧⌘4"].contains(title) {
            return "\(title) 是系统或应用常用快捷键，请换一个。"
        }
        return nil
    }

    var reservedBySystem: Bool {
        var list: Unmanaged<CFArray>?
        guard CopySymbolicHotKeys(&list) == noErr,
              let entries = list?.takeRetainedValue() as? [[String: Any]] else { return false }
        return entries.contains { item in
            guard item[kHISymbolicHotKeyEnabled] as? Bool == true,
                  let code = item[kHISymbolicHotKeyCode] as? Int,
                  let flags = item[kHISymbolicHotKeyModifiers] as? Int else { return false }
            return code == Int(key) && (UInt32(truncatingIfNeeded: flags) & Self.mask) == modifiers
        }
    }
}

private let shotKeySignature: OSType = 0x514A5348  // QJSH
private let shotKeyHandler: EventHandlerUPP = { _, event, context in
    guard let event = event, let context = context else { return OSStatus(eventNotHandledErr) }
    var key = EventHotKeyID()
    let status = GetEventParameter(event, EventParamName(kEventParamDirectObject),
                                   EventParamType(typeEventHotKeyID), nil,
                                   MemoryLayout<EventHotKeyID>.size, nil, &key)
    guard status == noErr, key.signature == shotKeySignature else { return OSStatus(eventNotHandledErr) }
    let manager = Unmanaged<Hotkeys>.fromOpaque(context).takeUnretainedValue()
    return manager.receive(key.id) ? noErr : OSStatus(eventNotHandledErr)
}

// AppKit and the Carbon application target both deliver their events on the main thread.
final class Hotkeys {
    private static let storage = "globalShortcuts.v1"
    private static let defaults: [ShotMode: ShotShortcut] = [
        .capture: ShotShortcut(kVK_ANSI_A, flags: .option),
        .ocr: ShotShortcut(kVK_ANSI_S, flags: .option),
        .translate: ShotShortcut(kVK_ANSI_D, flags: .option)
    ]
    private let onTrigger: (ShotMode) -> Void
    private var shortcuts = Hotkeys.defaults
    private var handler: EventHandlerRef?
    private var nextID: UInt32 = 0
    private var registrations: [ShotShortcut: (id: UInt32, ref: EventHotKeyRef)] = [:]
    private let buttons = NSHashTable<ShotRecorderButton>.weakObjects()
    fileprivate weak var recording: ShotRecorderButton?

    init(onTrigger: @escaping (ShotMode) -> Void) {
        self.onTrigger = onTrigger
    }

    deinit {
        for entry in registrations.values { UnregisterEventHotKey(entry.ref) }
        if let handler = handler { RemoveEventHandler(handler) }
    }

    private func install(_ key: ShotShortcut) -> String? {
        if let error = key.validationError { return error }
        if key.reservedBySystem { return "\(key.title) 已被 macOS 使用，请换一个。" }
        if registrations[key] != nil { return nil }
        let target = GetApplicationEventTarget()
        if handler == nil {
            var spec = EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyPressed))
            let context = Unmanaged.passUnretained(self).toOpaque()
            let status = InstallEventHandler(target, shotKeyHandler, 1, &spec, context, &handler)
            guard status == noErr, handler != nil else { return "无法监听快捷键（\(status)）。" }
        }
        nextID &+= 1
        let id = EventHotKeyID(signature: shotKeySignature, id: nextID)
        var ref: EventHotKeyRef?
        let status = RegisterEventHotKey(key.key, key.modifiers, id, target, UInt32(kEventHotKeyExclusive), &ref)
        guard status == noErr, let handle = ref else {
            return "\(key.title) 已被占用或无法注册（\(status)），请换一个。"
        }
        registrations[key] = (id.id, handle)
        return nil
    }

    private func keepOnly(_ keys: Set<ShotShortcut>) {
        for key in Array(registrations.keys) where !keys.contains(key) {
            if let entry = registrations.removeValue(forKey: key) { UnregisterEventHotKey(entry.ref) }
        }
    }

    fileprivate func receive(_ id: UInt32) -> Bool {
        guard let key = registrations.first(where: { $0.value.id == id })?.key,
              let mode = shortcuts.first(where: { $0.value == key })?.key else { return false }
        // Already-registered shortcuts bypass keyDown. Route them to the recorder
        // instead of unregistering them and risking a race when restoring them.
        if let button = recording { MainActor.assumeIsolated { button.accept(key) } }
        else { onTrigger(mode) }
        return true
    }

    func registerSaved() -> [String] {
        MainActor.assumeIsolated { recording?.cancel() }
        var issues = [String]()
        shortcuts = Self.defaults
        if let data = UserDefaults.standard.data(forKey: Self.storage) {
            if let saved = try? JSONDecoder().decode([String: ShotShortcut].self, from: data),
               let checked = Self.validated(saved) {
                shortcuts = checked
            } else {
                issues.append("保存的快捷键无效，本次使用默认组合。")
            }
        }
        keepOnly(Set(shortcuts.values))
        for mode in ShotMode.allCases {
            if let key = shortcuts[mode], let error = install(key) {
                issues.append("\(mode.shortcutLabel) · \(error)")
            }
        }
        refresh()
        return issues
    }

    private static func validated(_ saved: [String: ShotShortcut]) -> [ShotMode: ShotShortcut]? {
        var result = [ShotMode: ShotShortcut]()
        for mode in ShotMode.allCases {
            guard let key = saved[mode.rawValue], key.validationError == nil,
                  !result.values.contains(key) else { return nil }
            result[mode] = key
        }
        return result
    }

    func display(_ mode: ShotMode) -> String {
        guard let key = shortcuts[mode] else { return "未设置" }
        return registrations[key] == nil ? "\(key.title)（未生效）" : key.title
    }

    func recorder(_ mode: ShotMode, onChange: @escaping (String?) -> Void) -> NSView {
        MainActor.assumeIsolated {
            let button = ShotRecorderButton(frame: NSRect(x: 0, y: 0, width: 180, height: 32))
            button.mode = mode
            button.owner = self
            button.onChange = onChange
            button.target = button
            button.action = #selector(ShotRecorderButton.toggleRecording)
            button.bezelStyle = .rounded
            button.controlSize = .large
            button.title = display(mode)
            button.toolTip = "点击后按新组合键，按 Esc 取消"
            button.setAccessibilityLabel("\(mode.shortcutLabel)快捷键")
            buttons.add(button)
            return button
        }
    }

    private func refresh() {
        MainActor.assumeIsolated {
            for button in buttons.allObjects { button.title = display(button.mode) }
        }
    }

    fileprivate func change(_ mode: ShotMode, to key: ShotShortcut) -> String? {
        if let conflict = ShotMode.allCases.first(where: { $0 != mode && shortcuts[$0] == key }) {
            return "\(key.title) 已用于“\(conflict.shortcutLabel)”。"
        }
        if let error = install(key) { return error }
        shortcuts[mode] = key
        keepOnly(Set(shortcuts.values))
        let saved = Dictionary(uniqueKeysWithValues: shortcuts.map { ($0.key.rawValue, $0.value) })
        if let data = try? JSONEncoder().encode(saved) { UserDefaults.standard.set(data, forKey: Self.storage) }
        refresh()
        return nil
    }

    func reset() -> String? {
        MainActor.assumeIsolated { recording?.cancel() }
        // Acquire every new combination before releasing a single working shortcut.
        let previous = Set(registrations.keys)
        for mode in ShotMode.allCases {
            if let key = Self.defaults[mode], let error = install(key) {
                keepOnly(previous)
                return "\(mode.shortcutLabel) · \(error)"
            }
        }
        shortcuts = Self.defaults
        keepOnly(Set(shortcuts.values))
        UserDefaults.standard.removeObject(forKey: Self.storage)
        refresh()
        return nil
    }

    static func selfTest() -> Bool {
        var saved = Dictionary(uniqueKeysWithValues: defaults.map { ($0.key.rawValue, $0.value) })
        guard ShotMode.allCases.compactMap({ defaults[$0]?.title }) == ["⌥A", "⌥S", "⌥D"],
              ShotShortcut(kVK_ANSI_F, flags: [.control, .option, .shift, .command, .capsLock]).title == "⌃⌥⇧⌘F",
              ShotShortcut(kVK_ANSI_Q, flags: .command).validationError != nil,
              ShotShortcut(kVK_ANSI_A, flags: .shift).validationError != nil,
              ShotShortcut(kVK_ANSI_4, flags: [.command, .shift]).validationError != nil,
              let data = try? JSONEncoder().encode(saved),
              let decoded = try? JSONDecoder().decode([String: ShotShortcut].self, from: data),
              validated(decoded) == defaults else { return false }
        saved["ocr"] = saved["capture"]
        return validated(saved) == nil
    }
}

fileprivate final class ShotRecorderButton: NSButton {
    weak var owner: Hotkeys?
    var mode = ShotMode.capture
    var onChange: ((String?) -> Void)?
    private var monitor: Any?
    override var intrinsicContentSize: NSSize { NSSize(width: 180, height: 32) }

    @objc func toggleRecording() {
        guard let manager = owner, let panel = window else { return }
        if monitor != nil { cancel(); return }
        manager.recording?.cancel()
        manager.recording = self
        title = "按下组合键 · Esc 取消"
        panel.makeFirstResponder(self)
        NotificationCenter.default.addObserver(self, selector: #selector(windowEnded(_:)),
            name: NSWindow.didResignKeyNotification, object: panel)
        // Local monitor only, active solely while this button is recording.
        monitor = NSEvent.addLocalMonitorForEvents(matching: [.keyDown, .leftMouseDown, .rightMouseDown, .otherMouseDown]) { [weak self] event in
            guard let self = self else { return event }
            guard self.window?.isKeyWindow == true else { self.cancel(); return event }
            if event.type != .keyDown {
                if event.window !== self.window || !self.bounds.contains(self.convert(event.locationInWindow, from: nil)) {
                    self.cancel()
                }
                return event
            }
            if event.isARepeat { return nil }
            if event.keyCode == UInt16(kVK_Escape) { self.cancel(); return nil }
            self.accept(ShotShortcut(Int(event.keyCode), flags: event.modifierFlags))
            return nil
        }
        if monitor == nil { cancel(); onChange?("无法录入快捷键，请重新打开设置。") }
    }

    func accept(_ shortcut: ShotShortcut) {
        guard let manager = owner, manager.recording === self else { return }
        cancel()
        onChange?(manager.change(mode, to: shortcut))
    }

    @objc private func windowEnded(_ note: Notification) { cancel() }

    func cancel() {
        if let monitor = monitor { NSEvent.removeMonitor(monitor) }
        monitor = nil
        NotificationCenter.default.removeObserver(self, name: NSWindow.didResignKeyNotification, object: window)
        if let manager = owner {
            if manager.recording === self { manager.recording = nil }
            title = manager.display(mode)
        }
    }

    override func viewWillMove(toWindow newWindow: NSWindow?) {
        if newWindow !== window && monitor != nil { cancel() }
        super.viewWillMove(toWindow: newWindow)
    }
}
