import AppKit
import ServiceManagement

@MainActor
final class Preferences: NSObject, NSWindowDelegate {
    private let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 474, height: 424),
                                  styleMask: [.titled, .closable, .miniaturizable],
                                  backing: .buffered, defer: false)
    private let hint = NSTextField(wrappingLabelWithString: "")
    private let access = NSTextField(labelWithString: "")
    private let login = NSButton(checkboxWithTitle: "登录后启动轻截", target: nil, action: nil)
    private let hotkeys: Hotkeys

    init(_ hotkeys: Hotkeys) {
        self.hotkeys = hotkeys
        super.init()
        window.delegate = self
        window.title = "轻截设置"
        window.isReleasedWhenClosed = false
        window.titlebarAppearsTransparent = true
        window.titleVisibility = .hidden
        let column = NSStackView()
        column.orientation = .vertical
        column.alignment = .leading
        column.spacing = 12
        column.translatesAutoresizingMaskIntoConstraints = false
        let body = window.contentView!
        body.addSubview(column)
        NSLayoutConstraint.activate([
            column.leadingAnchor.constraint(equalTo: body.leadingAnchor, constant: 28),
            column.trailingAnchor.constraint(equalTo: body.trailingAnchor, constant: -28),
            column.topAnchor.constraint(equalTo: body.topAnchor, constant: 4),
            column.bottomAnchor.constraint(lessThanOrEqualTo: body.bottomAnchor, constant: -18)
        ])

        func row(_ items: NSView...) {
            let stack = NSStackView(views: items)
            stack.alignment = .centerY
            stack.spacing = 10
            column.addArrangedSubview(stack)
            stack.widthAnchor.constraint(equalTo: column.widthAnchor).isActive = true
        }
        func rule() {
            let line = NSBox()
            line.boxType = .separator
            column.addArrangedSubview(line)
            line.widthAnchor.constraint(equalTo: column.widthAnchor).isActive = true
        }
        let logo = NSImageView(image: NSApp.applicationIconImage)
        logo.widthAnchor.constraint(equalToConstant: 48).isActive = true
        logo.heightAnchor.constraint(equalToConstant: 48).isActive = true
        let name = NSTextField(labelWithString: "轻截")
        name.font = .systemFont(ofSize: 22, weight: .semibold)
        let version = NSTextField(labelWithString: Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "")
        version.textColor = .secondaryLabelColor
        row(logo, name, version, NSView(), NSButton(title: "恢复默认快捷键", target: self, action: #selector(reset)))
        rule()
        for mode in ShotMode.allCases {
            let image = NSImageView(image: NSImage(systemSymbolName: mode.symbol, accessibilityDescription: nil) ?? NSImage())
            image.contentTintColor = .secondaryLabelColor
            image.widthAnchor.constraint(equalToConstant: 22).isActive = true
            let button = hotkeys.recorder(mode) { [weak self] failure in self?.message(failure ?? "", saved: true) }
            button.widthAnchor.constraint(equalToConstant: 175).isActive = true
            row(image, NSTextField(labelWithString: mode.title), NSView(), button)
        }
        hint.font = .systemFont(ofSize: 12)
        hint.maximumNumberOfLines = 3
        column.addArrangedSubview(hint)
        hint.widthAnchor.constraint(equalTo: column.widthAnchor).isActive = true
        hint.heightAnchor.constraint(greaterThanOrEqualToConstant: 32).isActive = true
        rule()
        row(access, NSView(), NSButton(title: "查看权限…", target: self, action: #selector(privacy)))
        login.target = self
        login.action = #selector(toggleLogin)
        row(login, NSView(), NSButton(title: "完成", target: self, action: #selector(done)))
        window.center()
    }

    func show(message info: String = "") {
        message(info)
        refresh()
        NSApp.activate(ignoringOtherApps: true)
        window.makeKeyAndOrderFront(nil)
    }

    func hide() { window.orderOut(nil) }
    func windowDidBecomeKey(_ notification: Notification) { refresh() }

    private func refresh() {
        let allowed = CGPreflightScreenCaptureAccess()
        access.stringValue = allowed ? "屏幕录制权限已开启" : "首次截图需允许屏幕录制"
        access.textColor = allowed ? .secondaryLabelColor : .labelColor
        let status = SMAppService.mainApp.status
        login.state = status == .enabled || status == .requiresApproval ? .on : .off
    }

    private func message(_ text: String, saved: Bool = false) {
        hint.textColor = text.isEmpty ? .secondaryLabelColor : .systemOrange
        hint.stringValue = text.isEmpty
            ? (saved ? "已保存，新的组合键立即生效。" : "点击右侧按钮，按下新的组合键。按 Esc 取消，修改后自动保存。")
            : text
    }

    @objc private func reset() { message(hotkeys.reset() ?? "", saved: true) }
    @objc private func done() { window.close() }
    @objc private func privacy() {
        if !CGPreflightScreenCaptureAccess() { _ = CGRequestScreenCaptureAccess() }
        if let url = URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_ScreenCapture") {
            NSWorkspace.shared.open(url)
        }
        refresh()
    }
    @objc private func toggleLogin() {
        let shouldEnable = login.state == .on
        login.isEnabled = false
        Task { @MainActor in
            defer { login.isEnabled = true; refresh() }
            do {
                if shouldEnable {
                    try SMAppService.mainApp.register()
                    if SMAppService.mainApp.status == .requiresApproval {
                        SMAppService.openSystemSettingsLoginItems()
                    }
                } else {
                    try await SMAppService.mainApp.unregister()
                }
                message("")
            } catch {
                message("无法更改登录项，请把轻截移到“应用程序”，并检查系统的登录项设置。")
            }
        }
    }
}
