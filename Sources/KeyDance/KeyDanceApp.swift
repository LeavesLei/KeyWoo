import SwiftUI
import AppKit

struct KeyDanceApp: App {
    @NSApplicationDelegateAdaptor(AppDelegate.self) private var delegate
    @StateObject private var model = AppModel()

    var body: some Scene {
        Window(AppLocalization.appName, id: "main") {
            ContentView(model: model, quickPanel: delegate.quickPanel)
                .frame(minWidth: 920, minHeight: 640)
                .preferredColorScheme(model.appearance.preferredColorScheme)
                .environment(\.locale, AppLocalization.locale)
                .background {
                    WindowTitleSynchronizer(title: AppLocalization.appName)
                        .allowsHitTesting(false)
                        .accessibilityHidden(true)
                }
                .onAppear { model.start() }
        }
        .defaultSize(width: 1100, height: 760)
        .windowStyle(.hiddenTitleBar)
        .commands {
            WorkspaceNavigationCommands(model: model, quickPanel: delegate.quickPanel)
            CommandGroup(replacing: .newItem) {}
            CommandGroup(replacing: .appInfo) {
                Button(Lf("关于 %@", AppLocalization.appName)) { showBilingualAbout() }
            }
            if model.musicModeAvailable { CommandMenu(L("体验模式")) {
                Picker(L("体验模式"), selection: $model.experienceMode) {
                    ForEach(AppExperienceMode.allCases) { mode in Text(mode.title).tag(mode) }
                }
            } }
            CommandMenu(L("声音")) {
                Button(L(model.isEnabled ? "暂停" : "继续")) { model.isEnabled.toggle() }
                    .keyboardShortcut("p", modifiers: [.command, .shift])
                if model.isKeyboardSoundMode {
                    Toggle(L("键盘音效静音"), isOn: Binding(get: { model.keyboardOutputIsSilent }, set: { silent in
                        if silent != model.keyboardOutputIsSilent { model.toggleKeyboardSound() }
                    }))
                    Button(L("试听键盘音效")) { model.previewSound() }
                        .disabled(!model.canPreviewKeyboardSound)
                    Picker(L("键盘音效"), selection: $model.keyboardSoundStyle) {
                        ForEach(KeyboardSoundStyle.allCases) { style in Text(style.title).tag(style) }
                    }
                    if model.canChooseKeyboardSoundQuality {
                        Picker(L("录音版本"), selection: $model.keyboardSoundQuality) {
                            ForEach(KeyboardSoundQuality.allCases) { quality in Text(quality.title).tag(quality) }
                        }
                    }
                } else {
                    Button(L("试听音乐响应")) { model.previewSound() }
                        .disabled(!model.isEnabled || !model.musicWantsPlayback)
                    Button(L(model.musicWantsPlayback ? "暂停音乐" : "播放音乐")) { model.toggleMusicPlayback() }.disabled(!model.isEnabled)
                    Button(L("加入本地音乐…")) { model.importMusic() }.keyboardShortcut("o")
                }
            }
            CommandMenu(L("特效")) {
                Toggle(L("桌面特效"), isOn: $model.rhythmEnabled)
                Picker(L("显示样式"), selection: Binding(get: { model.rhythmStyle }, set: { model.activateRhythmStyle($0) })) {
                    ForEach(RhythmVisualStyle.presentationOrder) { style in Text(style.title).tag(style) }
                }
                Button(L("演示特效")) { model.previewRhythm() }.disabled(!model.isEnabled || model.monitor.secureInputActive)
                if model.rhythmStyle != .edgeGlow {
                    Toggle(L("鼠标穿透"), isOn: $model.rhythmClickThrough)
                    Button(L("重置律动位置")) { model.resetRhythmPosition() }
                }
            }
        }
    }
}

/// SwiftUI's Window title can retain its initial value after a language change.
/// This view stays outside the visible-content shell and touches only its own
/// window, including when that window is attached again after being reopened.
private struct WindowTitleSynchronizer: NSViewRepresentable {
    let title: String

    func makeNSView(context: Context) -> TitleView {
        let view = TitleView(frame: .zero)
        view.synchronize(to: title)
        return view
    }

    func updateNSView(_ nsView: TitleView, context: Context) {
        nsView.synchronize(to: title)
    }

    final class TitleView: NSView {
        private var requestedTitle = ""

        func synchronize(to title: String) {
            requestedTitle = title
            applyTitle()
        }

        override func viewDidMoveToWindow() {
            super.viewDidMoveToWindow()
            applyTitle()
        }

        private func applyTitle() {
            guard let window, window.title != requestedTitle else { return }
            window.title = requestedTitle
        }
    }
}

@MainActor
enum MenuBarGlyph {
    static let image: NSImage = {
        let image = NSImage(size: NSSize(width: 18, height: 18), flipped: true) { _ in
            guard let context = NSGraphicsContext.current?.cgContext else { return false }
            BrandGlyph.draw(in: context, rect: CGRect(x: 0, y: 0, width: 18, height: 18), background: false)
            return true
        }
        image.isTemplate = true
        return image
    }()
}

@MainActor
final class AppDelegate: NSObject, NSApplicationDelegate {
    let quickPanel = QuickPanelController()

    func applicationDidFinishLaunching(_ notification: Notification) {
        NSApplication.shared.setActivationPolicy(.regular)
        NSApplication.shared.activate(ignoringOtherApps: true)
    }
    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { false }
    func applicationWillTerminate(_ notification: Notification) { quickPanel.tearDown() }
}

@MainActor private func showBilingualAbout() {
    NSApplication.shared.orderFrontStandardAboutPanel(options: [
        .applicationName: "键舞 · KeyWoo",
        .credits: NSAttributedString(string: L("让每次敲击，都有喜欢的声音。") + "\n" + L("本机运行 · 不保存输入文字"))
    ])
}

/// Standard Mac navigation remains available after the main window is closed.
private struct WorkspaceNavigationCommands: Commands {
    @ObservedObject var model: AppModel
    let quickPanel: QuickPanelController
    @Environment(\.openWindow) private var openWindow

    var body: some Commands {
        CommandGroup(replacing: .appSettings) {
            Button(L("偏好设置…")) { showWorkspace(.settings, model: model, openWindow: openWindow) }
                .keyboardShortcut(",", modifiers: .command)
        }
        CommandGroup(after: .sidebar) {
            Divider()
            Button(L("打开小面板")) { quickPanel.showPanel() }
            ForEach(AppPage.primaryPages + [.settings], id: \.self) { page in
                Button(page == .studio ? model.studioTitle : L(page.rawValue)) {
                    showWorkspace(page, model: model, openWindow: openWindow)
                }
                .keyboardShortcut(KeyEquivalent(page == .settings ? "4" : page.shortcut), modifiers: .command)
            }
        }
    }
}

@MainActor func showWorkspace(_ page: AppPage, model: AppModel, openWindow: OpenWindowAction,
                              beforeOpening: () -> Void = {}) {
    // Never dismiss a remap editor or other active sheet by changing pages.
    guard NSApp.modalWindow == nil, NSApp.keyWindow?.sheetParent == nil,
          NSApp.mainWindow?.attachedSheet == nil else { return }
    beforeOpening()
    model.page = page
    openWindow(id: "main")
    NSApp.activate()
}
