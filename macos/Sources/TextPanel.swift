import AppKit
import SwiftUI
import Vision
#if canImport(Translation)
import Translation
#endif

private enum TextDirection: Int {
    case automatic, toChinese, toEnglish

    func resolved(for text: String) -> TextDirection {
        guard self == .automatic else { return self }
        var han = 0, other = 0
        for scalar in text.unicodeScalars {
            switch scalar.value {
            case 0x3400...0x9FFF, 0xF900...0xFAFF, 0x20000...0x323AF: han += 1
            case 0x3040...0x30FF, 0xAC00...0xD7AF: return .toChinese
            default: if CharacterSet.letters.contains(scalar) { other += 1 }
            }
        }
        return han > 0 && 2 * han >= other ? .toEnglish : .toChinese
    }
}

private struct TextJob: Identifiable {
    let id: UUID
    let text: String
    let direction: TextDirection
    var english: Bool { direction == .toEnglish }
    var pair: String { english ? "中文 → 英语" : "英语 → 中文" }
}

// A separate request per capture lets the UI cancel Vision immediately. Serial
// execution also prevents rapid recaptures from running several recognizers at once.
private final class TextRecognition: @unchecked Sendable {
    let image: CGImage
    let request = VNRecognizeTextRequest()

    init(_ image: CGImage) {
        self.image = image
        request.recognitionLevel = .accurate
        request.recognitionLanguages = ["zh-Hans", "zh-Hant", "en-US"]
        request.usesLanguageCorrection = true
        request.minimumTextHeight = 0.003
    }
}

private actor VisionReader {
    func read(_ work: TextRecognition) throws -> String {
        try Task.checkCancellation()
        try VNImageRequestHandler(cgImage: work.image, options: [:]).perform([work.request])
        try Task.checkCancellation()
        return (work.request.results ?? []).compactMap {
            $0.topCandidates(1).first?.string
        }.joined(separator: "\n")
    }
}

@MainActor
final class TextPanel: NSObject, ObservableObject, NSWindowDelegate {
    private let reader = VisionReader()
    private var window: NSWindow?
    private var work: TextRecognition?
    private var task: Task<Void, Never>?
    private var generation = UUID()
    @Published fileprivate var source = ""
    @Published fileprivate var output = ""
    @Published fileprivate var direction = TextDirection.automatic
    @Published fileprivate var busy = false
    @Published fileprivate var status = ""
    @Published fileprivate var localJob: TextJob?
    @Published fileprivate var confirmation: TextJob?

    func show(_ image: CGImage, translate: Bool) {
        stop()
        source = ""
        output = ""
        direction = .automatic
        status = "正在本机识别文字…"
        busy = true
        let panel: NSWindow
        if let existing = window {
            if let sheet = existing.attachedSheet { existing.endSheet(sheet, returnCode: .cancel) }
            panel = existing
        } else {
            panel = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 800, height: 460),
                             styleMask: [.titled, .closable, .miniaturizable, .resizable],
                             backing: .buffered, defer: false)
            panel.title = "轻截 · 识字与翻译"
            panel.isReleasedWhenClosed = false
            panel.delegate = self
            panel.center()
            window = panel
        }
        // A fresh hosting view also clears the prior editors' undo and selection state.
        panel.contentView = NSHostingView(rootView: TextResultView(model: self))
        panel.contentMinSize = NSSize(width: 650, height: 340)
        panel.makeKeyAndOrderFront(nil)
        NSApp.activate(ignoringOtherApps: true)

        let id = generation, input = TextRecognition(image)
        work = input
        task = Task { [weak self, reader] in
            let text: String
            do {
                text = try await reader.read(input)
            } catch {
                self?.finish(id, message: "识别失败，请放大文字后重新框选。")
                return
            }
            guard let self, self.generation == id else { return }
            let clean = text.trimmingCharacters(in: .whitespacesAndNewlines)
            self.source = clean
            self.finish(id, message: clean.isEmpty
                ? "未找到文字，请缩小选区或放大文字后重试。"
                : "本机已识别 \(clean.count) 个字符，可编辑原文。")
            if translate && !clean.isEmpty { self.translate() }
        }
    }

    func windowWillClose(_ notification: Notification) {
        stop()
        window?.contentView = nil
        window = nil
        source = ""
        output = ""
    }

    fileprivate func stop() {
        generation = UUID()
        confirmation = nil
        localJob = nil
        task?.cancel()
        work?.request.cancel()
        task = nil
        work = nil
        busy = false
        status = "已取消"
    }

    fileprivate var cleanSource: String {
        source.trimmingCharacters(in: .whitespacesAndNewlines)
    }

    fileprivate func setDirection(_ value: TextDirection) {
        let previous = job().direction
        direction = value
        if !cleanSource.isEmpty && previous != job().direction {
            output = ""
            status = "翻译方向已更改，可重新翻译。"
        }
    }

    fileprivate func job() -> TextJob {
        let text = cleanSource
        return TextJob(id: generation, text: text, direction: direction.resolved(for: text))
    }

    fileprivate func translate() {
        guard !busy else { return }
        generation = UUID()
        let item = job()
        guard !item.text.isEmpty else { return }
        #if canImport(Translation)
        if #available(macOS 15.0, *) {
            busy = true
            status = "本机翻译中 · \(item.pair) · 首次请按系统提示下载语言包。"
            localJob = item
            return
        }
        #endif
        status = "本机翻译需要 macOS 15 或更高版本。也可手动选择“在线翻译”。"
    }

    fileprivate func finish(_ id: UUID, message: String, translation: String? = nil) {
        guard generation == id else { return }
        work = nil
        task = nil
        localJob = nil
        busy = false
        if let translation { output = translation }
        status = message
    }

    // Only the affirmative action of the per-request permission dialog calls this.
    fileprivate func translateOnline(_ permitted: TextJob) {
        guard !busy, permitted.id == generation, !permitted.text.isEmpty,
              permitted.text == job().text, permitted.direction == job().direction else { return }
        generation = UUID()
        let id = generation
        busy = true
        status = "MyMemory 在线翻译中 · \(permitted.pair)"
        task = Task { [weak self] in
            do {
                let text = try await TextNetwork.translate(permitted)
                self?.finish(id, message: "MyMemory · \(permitted.pair) · 译文可编辑", translation: text)
            } catch TextNetwork.Failure.limit {
                self?.finish(id, message: "MyMemory 免费额度已用完，请稍后再试或改用本机翻译。")
            } catch {
                self?.finish(id, message: "在线翻译未完成，请检查网络或缩短原文后重试。")
            }
        }
    }

    fileprivate func copy(_ text: String, name: String) {
        let board = NSPasteboard.general
        board.clearContents()
        status = board.setString(text, forType: .string) ? "已复制\(name)" : "复制失败，请重试。"
    }

    static func selfTest() -> Bool {
        let model = TextPanel()
        model.source = " \n "
        guard model.cleanSource.isEmpty else { return false }
        model.source = "Open settings"
        model.output = "打开设置"
        model.setDirection(.toChinese)
        guard model.output == "打开设置" else { return false }
        model.setDirection(.toEnglish)
        guard model.output.isEmpty else { return false }
        let sample = String(repeating: "Hello 中文 + 42. ", count: 70)
        let parts = TextNetwork.chunks(sample)
        return TextDirection.automatic.resolved(for: "复制选区文字") == .toEnglish
            && TextDirection.automatic.resolved(for: "Copy selected text") == .toChinese
            && TextDirection.toChinese.resolved(for: "中文") == .toChinese
            && parts.count > 1 && parts.joined() == sample
            && parts.allSatisfy { !$0.isEmpty && $0.utf8.count <= 500 }
    }

    // Exercise the same Vision settings as the result window without reading
    // the display, clipboard or user documents.
    static func visionTest() -> Bool {
        guard let context = CGContext(data: nil, width: 840, height: 160, bitsPerComponent: 8,
            bytesPerRow: 0, space: CGColorSpaceCreateDeviceRGB(),
            bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) else { return false }
        context.setFillColor(gray: 1, alpha: 1)
        context.fill(CGRect(x: 0, y: 0, width: 840, height: 160))
        NSGraphicsContext.saveGraphicsState()
        NSGraphicsContext.current = NSGraphicsContext(cgContext: context, flipped: false)
        ("打开设置  Open settings" as NSString).draw(at: NSPoint(x: 45, y: 45), withAttributes: [
            .font: NSFont.systemFont(ofSize: 56, weight: .medium), .foregroundColor: NSColor.black
        ])
        NSGraphicsContext.restoreGraphicsState()
        guard let image = context.makeImage() else { return false }
        let input = TextRecognition(image)
        do {
            try VNImageRequestHandler(cgImage: image, options: [:]).perform([input.request])
            let text = (input.request.results ?? []).compactMap { $0.topCandidates(1).first?.string }
                .joined().replacingOccurrences(of: " ", with: "").lowercased()
            print("Vision fixture: \(text)")
            return text.contains("设置") && text.contains("settings")
        } catch { print("Vision error: \(error)"); return false }
    }
}

@MainActor
private struct TextResultView: View {
    @ObservedObject var model: TextPanel

    var body: some View {
        VStack(alignment: .leading, spacing: 15) {
            HStack(spacing: 12) {
                Label("文字识别", systemImage: "text.viewfinder").font(.headline)
                Spacer()
                Picker("翻译方向", selection: Binding(get: { model.direction }, set: { model.setDirection($0) })) {
                    Text("智能互译").tag(TextDirection.automatic)
                    Text("译成中文").tag(TextDirection.toChinese)
                    Text("译成英语").tag(TextDirection.toEnglish)
                }
                .labelsHidden().frame(width: 126).disabled(model.busy)
                Button("在线翻译…") { model.confirmation = model.job() }
                    .help("MyMemory 免费在线翻译，每次发送前均需许可")
                    .disabled(model.busy || model.cleanSource.isEmpty)
                Button("翻译") { model.translate() }
                    .buttonStyle(.borderedProminent)
                    .keyboardShortcut(.return, modifiers: .command)
                    .help("Apple 本机中英互译 · ⌘ Return")
                    .disabled(model.busy || model.cleanSource.isEmpty)
            }
            HStack(spacing: 16) {
                editor("原文", text: Binding(get: { model.source }, set: { value in
                    if model.source != value {
                        model.source = value
                        model.output = ""
                        model.status = "原文已更新，可重新翻译。"
                    }
                }))
                editor("译文", text: $model.output)
            }
            HStack(spacing: 8) {
                if model.busy { ProgressView().controlSize(.small) }
                Text(model.status).font(.callout).foregroundColor(.secondary).lineLimit(2)
                Spacer()
                if model.busy { Button("取消") { model.stop() }.keyboardShortcut(.cancelAction) }
            }.frame(minHeight: 26)
        }
        .padding(20)
        .tint(Color(red: 0.03, green: 0.52, blue: 0.30))
        .background { translationAnchor }
        .alert(item: $model.confirmation) { item in
            Alert(title: Text("允许本次使用 MyMemory 在线翻译？"),
                  message: Text("将当前原文的 \(item.text.count) 个字符发送给 MyMemory 及其翻译合作方。仅发送文字，不上传截图。免费服务有每日限额，请勿发送敏感信息。"),
                  primaryButton: .cancel(Text("取消")),
                  secondaryButton: .default(Text("允许本次发送")) { model.translateOnline(item) })
        }
    }

    private func editor(_ title: String, text: Binding<String>) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack {
                Text(title).font(.subheadline.weight(.semibold))
                Spacer()
                Button("复制\(title)") { model.copy(text.wrappedValue, name: title) }
                    .disabled(text.wrappedValue.isEmpty || model.busy)
            }
            TextEditor(text: text)
                .font(.system(size: 15))
                .scrollContentBackground(.hidden)
                .padding(10)
                .background(Color(nsColor: .textBackgroundColor), in: RoundedRectangle(cornerRadius: 9))
                .overlay(RoundedRectangle(cornerRadius: 9).stroke(Color.secondary.opacity(0.18)))
                .disabled(model.busy)
                .accessibilityLabel(Text(title))
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }

    // Each job owns its SwiftUI task. Removing this view cancels the session.
    // No Translation types occur in stored properties on macOS 13 or 14.
    @ViewBuilder private var translationAnchor: some View {
        #if canImport(Translation)
        if #available(macOS 15.0, *), let item = model.localJob {
            Color.clear
                .translationTask(source: Locale.Language(identifier: item.english ? "zh-Hans" : "en"),
                                 target: Locale.Language(identifier: item.english ? "en" : "zh-Hans")) { session in
                    do {
                        try Task.checkCancellation()
                        let answer = try await session.translate(item.text)
                        try Task.checkCancellation()
                        let text = answer.targetText
                        guard !text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
                            throw TextNetwork.Failure.empty
                        }
                        await MainActor.run {
                            model.finish(item.id, message: "Apple 本机翻译 · \(item.pair) · 译文可编辑", translation: text)
                        }
                    } catch {
                        await MainActor.run {
                            model.finish(item.id, message: "本机翻译未完成，请检查中英语言包后重试，或手动选择“在线翻译”。")
                        }
                    }
                }
                .id(item.id)
        }
        #endif
    }
}

private enum TextNetwork {
    enum Failure: Error { case limit, empty }
    private final class NoRedirects: NSObject, URLSessionTaskDelegate, @unchecked Sendable {
        func urlSession(_ session: URLSession, task: URLSessionTask,
                        willPerformHTTPRedirection response: HTTPURLResponse, newRequest request: URLRequest,
                        completionHandler: @escaping @Sendable (URLRequest?) -> Void) {
            // Consent is specific to MyMemory; do not forward the text to another URL.
            completionHandler(nil)
        }
    }

    // MyMemory limits each UTF-8 query to 500 bytes. Keep grapheme clusters intact.
    static func chunks(_ text: String) -> [String] {
        var result: [String] = []
        var start = text.startIndex
        while start < text.endIndex {
            var end = start, boundary = start, count = 0
            while end < text.endIndex {
                let ch = text[end]
                count += String(ch).utf8.count
                if count > 500 { break }
                text.formIndex(after: &end)
                if ch.isWhitespace || "。！？；".contains(ch) { boundary = end }
            }
            // Prefer a whole sentence or word; never truncate a grapheme.
            if end == start { return [] }
            if end < text.endIndex && boundary > start { end = boundary }
            result.append(String(text[start..<end]))
            start = end
        }
        return result
    }

    static func translate(_ item: TextJob) async throws -> String {
        let config = URLSessionConfiguration.ephemeral
        config.httpShouldSetCookies = false
        config.urlCache = nil
        config.timeoutIntervalForRequest = 20
        config.urlCredentialStorage = nil
        let session = URLSession(configuration: config, delegate: NoRedirects(), delegateQueue: nil)
        defer { session.invalidateAndCancel() }
        let allowed = CharacterSet(charactersIn: "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-._~")
        var results: [String] = []
        let parts = chunks(item.text)
        guard !parts.isEmpty else { throw Failure.empty }
        for part in parts {
            try Task.checkCancellation()
            let clean = part.trimmingCharacters(in: .whitespacesAndNewlines)
            if clean.isEmpty {
                results.append(part)
                continue
            }
            guard let span = part.range(of: clean),
                  let escaped = clean.addingPercentEncoding(withAllowedCharacters: allowed),
                  let url = URL(string: "https://api.mymemory.translated.net/get?q=\(escaped)&langpair=" +
                                (item.english ? "zh-CN%7Cen" : "en%7Czh-CN")) else { throw Failure.empty }
            let (data, response) = try await session.data(from: url)
            let status = (response as? HTTPURLResponse)?.statusCode
            if status == 429 { throw Failure.limit }
            guard status == 200, let object = try JSONSerialization.jsonObject(with: data) as? [String: Any] else {
                throw Failure.empty
            }
            let code = (object["responseStatus"] as? Int) ?? Int(object["responseStatus"] as? String ?? "")
            if code == 429 || object["quotaFinished"] as? Bool == true { throw Failure.limit }
            guard code == 200, let payload = object["responseData"] as? [String: Any],
                  let value = payload["translatedText"] as? String, !value.isEmpty else { throw Failure.empty }
            results.append(String(part[..<span.lowerBound]) + value + String(part[span.upperBound...]))
        }
        return results.joined()
    }
}
