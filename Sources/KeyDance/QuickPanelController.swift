import AppKit
import Combine
import SwiftUI

/// One status item and one presentation at a time. Only an explicit request
/// to open the main window should activate KeyWoo.
@MainActor
final class QuickPanelController: NSObject, NSPopoverDelegate {
    private static let pinnedKey = "quickPanelPinned"
    private static let frameName = "KeyWooQuickPanel"
    private static let windowInset: CGFloat = 14

    private weak var model: AppModel?
    private var openPage: ((AppPage) -> Void)?
    private var statusItem: NSStatusItem?
    private var popover: NSPopover?
    private var desktopPanel: NSPanel?
    private var subscriptions = Set<AnyCancellable>()

    private var isPinned: Bool {
        UserDefaults.standard.bool(forKey: Self.pinnedKey)
    }

    func attach(model: AppModel, openPage: @escaping (AppPage) -> Void) {
        self.openPage = openPage
        guard statusItem == nil else { return }
        self.model = model

        let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        statusItem = item
        if let button = item.button {
            button.image = MenuBarGlyph.image
            button.target = self
            button.action = #selector(statusItemPressed)
            button.sendAction(on: [.leftMouseUp, .rightMouseUp])
            button.setAccessibilityIdentifier("quick-panel-status-item")
            updateStatusItem(for: model.language)
        }
        model.$language.dropFirst().sink { [weak self] language in
            self?.updateStatusItem(for: language)
        }.store(in: &subscriptions)
        model.$appearance.dropFirst().sink { [weak self] appearance in
            self?.applyAppearance(appearance)
        }.store(in: &subscriptions)
        NotificationCenter.default.addObserver(self, selector: #selector(screenParametersChanged),
                                               name: NSApplication.didChangeScreenParametersNotification, object: nil)

        if isPinned {
            showDesktopPanel()
        }
    }

    func tearDown() {
        saveAndCloseDesktopPanel()
        closeMenuPanel()
        if let statusItem { NSStatusBar.system.removeStatusItem(statusItem) }
        statusItem = nil
        openPage = nil
        model = nil
        subscriptions.removeAll()
        NotificationCenter.default.removeObserver(self)
    }

    func showPanel() {
        if let desktopPanel {
            constrainToScreen(desktopPanel)
            desktopPanel.orderFrontRegardless()
            return
        }
        if isPinned {
            showDesktopPanel()
            return
        }
        guard let model, let button = statusItem?.button, button.window != nil,
              popover?.isShown != true else { return }
        let controller = NSHostingController(rootView: content(model: model, pinned: false))
        let next = NSPopover()
        next.delegate = self
        next.behavior = .applicationDefined
        next.contentViewController = controller
        next.contentSize = fittingSize(of: controller.view)
        next.appearance = nativeAppearance(model.appearance)
        popover = next
        next.show(relativeTo: button.bounds, of: button, preferredEdge: .minY)
    }

    func popoverDidClose(_ notification: Notification) {
        guard let closedPopover = notification.object as? NSPopover,
              popover === closedPopover else { return }
        // A closed popup should not keep observing keystrokes or statistics.
        popover = nil
    }

    private func closeMenuPanel() {
        guard let popover else { return }
        // Explicit dismissal completes before another presentation can open.
        popover.animates = false
        popover.close()
        self.popover = nil
    }

    @objc private func statusItemPressed() {
        let event = NSApp.currentEvent
        if event?.type == .rightMouseUp ||
            (event?.type == .leftMouseUp && event?.modifierFlags.contains(.control) == true) {
            showStatusMenu()
        } else if desktopPanel != nil {
            // Retain the pin and placement, release observers while hidden.
            saveAndCloseDesktopPanel()
        } else if popover?.isShown == true {
            closeMenuPanel()
        } else {
            showPanel()
        }
    }

    private func content(model: AppModel, pinned: Bool) -> QuickPanelView {
        QuickPanelView(
            model: model, isPinned: pinned,
            onPinToggle: { [weak self] in self?.togglePin(returnToStatusItem: true) },
            onOpenStudio: { [weak self] in self?.open(.studio) },
            onOpenStatistics: { [weak self] in self?.open(.statistics) },
            onClose: { [weak self] in self?.closeActivePanel() },
            onMediaAction: SystemMediaControls.send,
            onOpenMediaPermission: { [weak model] in model?.remapping.openAccessibilitySettings() }
        )
    }

    private func togglePin(returnToStatusItem: Bool) {
        if isPinned {
            UserDefaults.standard.set(false, forKey: Self.pinnedKey)
            saveAndCloseDesktopPanel()
            if returnToStatusItem { showPanel() }
        } else {
            closeMenuPanel()
            showDesktopPanel()
            if desktopPanel != nil { UserDefaults.standard.set(true, forKey: Self.pinnedKey) }
        }
    }

    private func closeActivePanel() {
        if desktopPanel != nil {
            saveAndCloseDesktopPanel()
            UserDefaults.standard.set(false, forKey: Self.pinnedKey)
        } else {
            closeMenuPanel()
        }
    }

    private func showDesktopPanel() {
        guard let model, desktopPanel == nil else { return }
        let host = NSHostingView(rootView: content(model: model, pinned: true))
        host.appearance = nativeAppearance(model.appearance)
        let size = fittingSize(of: host)
        let panel = QuickDesktopPanel(contentRect: NSRect(origin: .zero, size: size),
                                      styleMask: [.borderless, .nonactivatingPanel],
                                      backing: .buffered, defer: false)
        panel.title = L("快捷面板")
        panel.identifier = NSUserInterfaceItemIdentifier("keywoo-desktop-quick-panel")
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = true
        panel.hidesOnDeactivate = false
        panel.becomesKeyOnlyIfNeeded = true
        panel.isMovableByWindowBackground = true
        panel.isExcludedFromWindowsMenu = true
        panel.isReleasedWhenClosed = false
        panel.level = .floating
        panel.collectionBehavior = [.canJoinAllSpaces, .stationary, .ignoresCycle]
        panel.appearance = nativeAppearance(model.appearance)
        panel.contentView = host

        if panel.setFrameUsingName(Self.frameName, force: true) {
            // A stored origin is useful after an app update. A stored size
            // could clip controls that now need more room.
            let topLeft = NSPoint(x: panel.frame.minX, y: panel.frame.maxY)
            panel.setContentSize(size)
            panel.setFrameTopLeftPoint(topLeft)
        } else if let screen = statusItem?.button?.window?.screen ?? NSScreen.main {
            let area = screen.visibleFrame
            panel.setFrameTopLeftPoint(NSPoint(x: area.maxX - size.width - Self.windowInset,
                                               y: area.maxY - Self.windowInset))
        }
        constrainToScreen(panel)
        desktopPanel = panel
        panel.orderFrontRegardless()
    }

    private func saveAndCloseDesktopPanel() {
        guard let desktopPanel else { return }
        desktopPanel.saveFrame(usingName: Self.frameName)
        desktopPanel.close()
        self.desktopPanel = nil
    }

    @objc private func screenParametersChanged() {
        if let desktopPanel { constrainToScreen(desktopPanel) }
    }

    private func constrainToScreen(_ panel: NSPanel) {
        let frame = panel.frame
        let screens = NSScreen.screens
        if screens.contains(where: { $0.visibleFrame.contains(frame) }) { return }
        let screen = screens.first { $0.visibleFrame.contains(NSPoint(x: frame.midX, y: frame.midY)) }
            ?? NSScreen.main ?? screens.first
        guard let screen else { return }
        let area = screen.visibleFrame.insetBy(dx: Self.windowInset, dy: Self.windowInset)
        let x = min(max(frame.minX, area.minX), max(area.minX, area.maxX - frame.width))
        let y = min(max(frame.minY, area.minY), max(area.minY, area.maxY - frame.height))
        panel.setFrameOrigin(NSPoint(x: x, y: y))
    }

    private func fittingSize(of view: NSView) -> NSSize {
        view.layoutSubtreeIfNeeded()
        let measured = view.fittingSize
        let height = measured.height.isFinite && measured.height > 0 ? ceil(measured.height) : 190
        return NSSize(width: QuickPanelView.width, height: height)
    }

    private func nativeAppearance(_ appearance: AppAppearance) -> NSAppearance? {
        switch appearance {
        case .system: return nil
        case .light: return NSAppearance(named: .aqua)
        case .dark: return NSAppearance(named: .darkAqua)
        }
    }

    private func applyAppearance(_ value: AppAppearance) {
        let appearance = nativeAppearance(value)
        popover?.appearance = appearance
        desktopPanel?.appearance = appearance
        desktopPanel?.contentView?.appearance = appearance
    }

    private func updateStatusItem(for language: AppLanguage) {
        guard let button = statusItem?.button else { return }
        let title = AppLocalization.resolvedLanguage(language) == .english ? "KeyWoo" : "键舞"
        button.setAccessibilityLabel(title)
        button.toolTip = AppLocalization.localized("显示或隐藏小面板", language: language)
        desktopPanel?.title = AppLocalization.localized("快捷面板", language: language)
    }

    private func showStatusMenu() {
        guard let button = statusItem?.button, let model else { return }
        closeMenuPanel()
        let menu = NSMenu()
        menu.autoenablesItems = false
        menu.addItem(menuItem(Lf("打开 %@", AppLocalization.appName), action: #selector(openStudio)))
        menu.addItem(menuItem(L(AppPage.statistics.rawValue), action: #selector(openStatistics)))
        menu.addItem(menuItem(L(isPinned ? "取消固定" : "固定到桌面"), action: #selector(togglePinFromMenu)))
        menu.addItem(.separator())
        let effects = menuItem(L("桌面特效"), action: #selector(toggleEffects))
        effects.state = model.rhythmEnabled ? .on : .off
        menu.addItem(effects)
        menu.addItem(menuItem(L(model.isEnabled ? "暂停" : "继续"), action: #selector(toggleMasterPause)))
        menu.addItem(.separator())
        menu.addItem(menuItem(Lf("退出 %@", AppLocalization.appName), action: #selector(quit)))
        let edge = button.isFlipped ? button.bounds.maxY : button.bounds.minY
        menu.popUp(positioning: nil, at: NSPoint(x: button.bounds.minX, y: edge), in: button)
    }

    private func menuItem(_ title: String, action: Selector) -> NSMenuItem {
        let item = NSMenuItem(title: title, action: action, keyEquivalent: "")
        item.target = self
        return item
    }

    private func open(_ page: AppPage) {
        closeMenuPanel()
        openPage?(page)
    }

    @objc private func openStudio() { open(.studio) }
    @objc private func openStatistics() { open(.statistics) }
    @objc private func togglePinFromMenu() { togglePin(returnToStatusItem: false) }
    @objc private func toggleEffects() { model?.rhythmEnabled.toggle() }
    @objc private func toggleMasterPause() { model?.isEnabled.toggle() }
    @objc private func quit() { NSApp.terminate(nil) }
}

private final class QuickDesktopPanel: NSPanel {
    override var canBecomeKey: Bool { true }
    override var canBecomeMain: Bool { false }
}
