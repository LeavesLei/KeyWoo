import Combine
import SwiftUI

@MainActor
struct QuickPanelView: View {
    static let width: CGFloat = 304

    @StateObject private var controls: QuickPanelControls
    let isPinned: Bool
    let onPinToggle: () -> Void
    let onOpenStudio: () -> Void
    let onOpenStatistics: () -> Void
    let onClose: () -> Void
    let onMediaAction: (RemapMediaAction) -> Bool
    let onOpenMediaPermission: () -> Void

    @State private var today: (presses: Int, activeMinutes: Int)
    @State private var mediaCommandFailed = false

    init(model: AppModel, isPinned: Bool, onPinToggle: @escaping () -> Void,
         onOpenStudio: @escaping () -> Void, onOpenStatistics: @escaping () -> Void,
         onClose: @escaping () -> Void, onMediaAction: @escaping (RemapMediaAction) -> Bool,
         onOpenMediaPermission: @escaping () -> Void) {
        _controls = StateObject(wrappedValue: QuickPanelControls(model: model))
        _today = State(initialValue: model.todayQuickStatistics)
        self.isPinned = isPinned
        self.onPinToggle = onPinToggle
        self.onOpenStudio = onOpenStudio
        self.onOpenStatistics = onOpenStatistics
        self.onClose = onClose
        self.onMediaAction = onMediaAction
        self.onOpenMediaPermission = onOpenMediaPermission
    }

    private var model: AppModel { controls.model }

    var body: some View {
        let panelShape = RoundedRectangle(cornerRadius: isPinned ? 16 : 0, style: .continuous)
        VStack(alignment: .leading, spacing: 0) {
            header
                .padding(.bottom, 14)
            soundRow
                .padding(.bottom, 10)
            mediaRow
                .padding(.bottom, 8)
            Rectangle()
                .fill(Palette.line.opacity(0.7))
                .frame(height: 1)
                .accessibilityHidden(true)
            statisticsButton
                .padding(.top, 4)
        }
        .padding(16)
        .frame(width: Self.width)
        .fixedSize(horizontal: false, vertical: true)
        .foregroundStyle(Palette.ink)
        .tint(Palette.accent)
        .background(Palette.surface, in: panelShape)
        .overlay {
            if isPinned {
                panelShape.strokeBorder(Palette.line, lineWidth: 1)
                    .allowsHitTesting(false)
                    .accessibilityHidden(true)
            }
        }
        .environment(\.locale, AppLocalization.locale)
        .preferredColorScheme(model.appearance.preferredColorScheme)
        .onExitCommand(perform: onClose)
        .onReceive(model.$now.receive(on: RunLoop.main)) { _ in
            let snapshot = model.todayQuickStatistics
            if snapshot != today { today = snapshot }
        }
    }

    private var header: some View {
        HStack(spacing: 8) {
            Button(action: onOpenStudio) {
                HStack(spacing: 7) {
                    BrandMark().frame(width: 26, height: 26)
                        .accessibilityHidden(true)
                    Text(AppLocalization.appName)
                        .font(.system(size: 15, weight: .semibold))
                }
                .padding(.trailing, 4)
                .frame(minHeight: 30)
                .contentShape(Rectangle())
            }
            .buttonStyle(QuickPanelButtonStyle())
            .accessibilityLabel(Lf("打开 %@", AppLocalization.appName))
            .accessibilityIdentifier("quick-panel-open-studio")
            .help(Lf("打开 %@", AppLocalization.appName))
            if !model.isEnabled {
                Button { model.isEnabled = true } label: {
                    Label(L("继续"), systemImage: "play.fill")
                        .font(.system(size: 10, weight: .medium))
                        .padding(.horizontal, 8)
                        .frame(minHeight: 26)
                        .contentShape(Rectangle())
                }
                .buttonStyle(QuickPanelButtonStyle(fill: Palette.raisedSurface))
                .accessibilityLabel(L("恢复键舞"))
                .accessibilityIdentifier("quick-panel-resume")
                .help(L("恢复键舞"))
            }
            Spacer(minLength: 4)
            headerButton(isPinned ? "取消固定" : "固定到桌面",
                         symbol: isPinned ? "pin.fill" : "pin",
                         identifier: "quick-panel-pin", emphasized: isPinned, action: onPinToggle)
            headerButton("关闭小面板", symbol: "xmark", identifier: "quick-panel-close", action: onClose)
        }
    }

    private func headerButton(_ title: String, symbol: String, identifier: String,
                              emphasized: Bool = false, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Image(systemName: symbol)
                .font(.system(size: 12, weight: .medium))
                .foregroundStyle(emphasized ? Palette.accent : Palette.muted)
                .frame(width: 30, height: 30)
                .contentShape(Rectangle())
        }
        .buttonStyle(QuickPanelButtonStyle(fill: emphasized ? Palette.accent.opacity(0.1) : .clear))
        .accessibilityLabel(L(title))
        .accessibilityIdentifier(identifier)
        .help(L(title))
    }

    private var soundRow: some View {
        HStack(spacing: 2) {
            soundSelector
                .layoutPriority(1)
            Rectangle()
                .fill(Palette.line)
                .frame(width: 1, height: 22)
                .accessibilityHidden(true)
            muteButton
        }
        .padding(6)
        .background(Palette.raisedSurface, in: RoundedRectangle(cornerRadius: 12, style: .continuous))
    }

    private var soundSelector: some View {
        let favorites = KeyboardSoundStyle.allCases.filter { model.favoriteKeyboardSounds.contains($0) }
        return Group {
            if favorites.isEmpty {
                Button(action: onOpenStudio) { soundLabel(symbol: "chevron.right") }
                    .buttonStyle(QuickPanelButtonStyle())
                    .accessibilityLabel(L("浏览音色"))
                    .accessibilityValue(model.keyboardSoundStyle.title)
                    .accessibilityIdentifier("quick-panel-sound-library")
                    .help(L("先到音色库收藏喜欢的音色"))
            } else {
                Menu {
                    ForEach(favorites) { style in
                        Button {
                            guard model.keyboardSoundStyle != style else { return }
                            model.keyboardSoundStyle = style
                            if model.canPreviewKeyboardSound {
                                model.keyboardAudio.preview(keyCode: 0)
                            }
                        } label: {
                            if style == model.keyboardSoundStyle {
                                Label(style.title, systemImage: "checkmark")
                            } else {
                                Text(style.title)
                            }
                        }
                        .accessibilityIdentifier("quick-panel-sound-\(style.rawValue)")
                    }
                    Divider()
                    Button(L("浏览音色"), action: onOpenStudio)
                } label: {
                    soundLabel(symbol: "chevron.up.chevron.down")
                }
                .menuStyle(.button)
                .menuIndicator(.hidden)
                .buttonStyle(QuickPanelButtonStyle())
                .accessibilityLabel(L("收藏音色"))
                .accessibilityValue(model.keyboardSoundStyle.title)
                .accessibilityIdentifier("quick-panel-favorites")
                .help(Lf("切换收藏音色 · %@", model.keyboardSoundStyle.title))
            }
        }
    }

    private func soundLabel(symbol: String) -> some View {
        HStack(spacing: 8) {
            Image(systemName: "keyboard")
                .font(.system(size: 14, weight: .medium))
                .foregroundStyle(Palette.accent)
                .accessibilityHidden(true)
            VStack(alignment: .leading, spacing: 3) {
                Text(L(model.favoriteKeyboardSounds.isEmpty ? "浏览音色" : "当前音色"))
                    .font(.system(size: 10, weight: .medium))
                    .foregroundStyle(Palette.muted)
                Text(model.keyboardSoundStyle.title)
                    .font(.system(size: 13, weight: .semibold))
                    .lineLimit(1)
                    .truncationMode(.tail)
            }
            Spacer(minLength: 0)
            Image(systemName: symbol)
                .font(.system(size: 9, weight: .semibold))
                .foregroundStyle(Palette.muted)
                .accessibilityHidden(true)
        }
        .padding(.horizontal, 7)
        .frame(maxWidth: .infinity, minHeight: 42, alignment: .leading)
        .contentShape(Rectangle())
    }

    private var muteButton: some View {
        let muted = model.keyboardOutputIsSilent
        return Button {
            model.toggleKeyboardSound()
        } label: {
            HStack(spacing: 5) {
                Image(systemName: muted ? "speaker.slash" : "speaker.wave.2")
                    .font(.system(size: 12, weight: .medium))
                    .accessibilityHidden(true)
                Text(L(muted ? "取消静音" : "静音"))
                    .font(.system(size: 10, weight: .medium))
            }
            .foregroundStyle(muted ? Palette.accent : Palette.ink)
            .padding(.horizontal, 8)
            .frame(minWidth: 74, minHeight: 32)
            .contentShape(Rectangle())
        }
        .buttonStyle(QuickPanelButtonStyle(fill: muted ? Palette.accent.opacity(0.12) : .clear))
        .accessibilityLabel(L(muted ? "取消静音" : "键盘音效静音"))
        .accessibilityValue(L(muted ? "键盘音效已静音" : "键盘音效未静音"))
        .accessibilityIdentifier("quick-panel-mute")
        .help(L("只切换键盘音效，统计和改键照常运行。"))
    }

    private var mediaRow: some View {
        HStack(spacing: 8) {
            VStack(alignment: .leading, spacing: 3) {
                Text(L("媒体播放"))
                    .font(.system(size: 12, weight: .semibold))
                mediaCaption
                    .frame(height: 13, alignment: .leading)
            }
            Spacer(minLength: 0)
            HStack(spacing: 4) {
                mediaButton(.previousTrack, symbol: "backward.end.fill")
                mediaButton(.playPause, symbol: "playpause.fill", primary: true)
                mediaButton(.nextTrack, symbol: "forward.end.fill")
            }
        }
        .padding(.horizontal, 3)
        .frame(minHeight: 44)
    }

    @ViewBuilder private var mediaCaption: some View {
        if mediaCommandFailed {
            Button(action: onOpenMediaPermission) {
                Label(L("检查权限"), systemImage: "arrow.up.right")
                    .labelStyle(.titleAndIcon)
                    .font(.system(size: 10, weight: .medium))
                    .foregroundStyle(Palette.accent)
                    .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .accessibilityLabel(L("打开辅助功能设置"))
            .accessibilityIdentifier("quick-panel-media-permission")
            .help(L("未能发送媒体命令。请检查键舞的辅助功能权限。"))
        } else {
            Text(L("系统播放器"))
                .font(.system(size: 10))
                .foregroundStyle(Palette.muted)
        }
    }

    private func mediaButton(_ action: RemapMediaAction, symbol: String, primary: Bool = false) -> some View {
        Button {
            mediaCommandFailed = !onMediaAction(action)
        } label: {
            Image(systemName: symbol)
                .font(.system(size: primary ? 14 : 12, weight: .semibold))
                .foregroundStyle(primary ? Palette.accent : Palette.ink)
                .frame(width: primary ? 45 : 34, height: 33)
                .contentShape(Rectangle())
        }
        .buttonStyle(QuickPanelButtonStyle(fill: primary ? Palette.accent.opacity(0.1) : .clear))
        .accessibilityLabel(L(action.title))
        .accessibilityIdentifier("quick-panel-media-\(action.rawValue)")
        .help(L(action.title))
    }

    private var statisticsButton: some View {
        let presses = today.presses.formatted(.number.locale(AppLocalization.locale))
        let minutes = today.activeMinutes.formatted(.number.locale(AppLocalization.locale))
        return Button(action: onOpenStatistics) {
            HStack(spacing: 9) {
                Text(L("今日"))
                    .font(.system(size: 11, weight: .medium))
                    .foregroundStyle(Palette.muted)
                    .fixedSize(horizontal: true, vertical: false)
                Spacer(minLength: 0)
                metric(presses, unit: "次")
                metric(minutes, unit: "活跃分钟")
                Image(systemName: "chevron.right")
                    .font(.system(size: 9, weight: .semibold))
                    .foregroundStyle(Palette.muted)
                    .accessibilityHidden(true)
            }
            .padding(.horizontal, 4)
            .frame(maxWidth: .infinity, minHeight: 35, alignment: .leading)
            .contentShape(Rectangle())
        }
        .buttonStyle(QuickPanelButtonStyle())
        .accessibilityLabel(L("打开今日统计"))
        .accessibilityValue(Lf("今日敲击 %@ 次，活跃 %@ 分钟", presses, minutes))
        .accessibilityIdentifier("quick-panel-statistics")
        .help(L("打开今日统计"))
    }

    private func metric(_ value: String, unit: String) -> some View {
        HStack(alignment: .firstTextBaseline, spacing: 3) {
            Text(value)
                .font(.system(size: 12, weight: .semibold))
                .monospacedDigit()
                .lineLimit(1)
                .minimumScaleFactor(0.7)
            Text(L(unit))
                .font(.system(size: 10))
                .foregroundStyle(Palette.muted)
                .lineLimit(1)
                .minimumScaleFactor(0.78)
        }
    }
}

/// Only refresh the panel for settings it displays. Keyboard input can publish
/// many other AppModel changes per press, especially while a panel is pinned.
@MainActor
private final class QuickPanelControls: ObservableObject {
    let model: AppModel
    private var updates: AnyCancellable?

    init(model: AppModel) {
        self.model = model
        updates = Publishers.MergeMany([
            Self.changes(model.$keyboardMuted),
            model.$keyboardVolume.map { $0 == 0 }.removeDuplicates()
                .dropFirst().map { _ in () }.eraseToAnyPublisher(),
            Self.changes(model.$keyboardSoundStyle),
            Self.changes(model.$favoriteKeyboardSounds),
            Self.changes(model.$appearance),
            Self.changes(model.$language),
            Self.changes(model.$isEnabled)
        ])
        // @Published emits in willSet. Refresh after the model commits the
        // value so the body can read a coherent set of controls.
        .receive(on: RunLoop.main)
        .sink { [weak self] _ in self?.objectWillChange.send() }
    }

    private static func changes<Value: Equatable>(_ value: Published<Value>.Publisher) -> AnyPublisher<Void, Never> {
        value.removeDuplicates().dropFirst().map { _ in () }.eraseToAnyPublisher()
    }
}

private struct QuickPanelButtonStyle: ButtonStyle {
    var fill: Color = .clear
    @State private var hovered = false

    func makeBody(configuration: Configuration) -> some View {
        configuration.label.background(
            configuration.isPressed ? Palette.line : hovered ? Palette.accent.opacity(0.1) : fill,
            in: RoundedRectangle(cornerRadius: 8, style: .continuous)
        )
        .onHover { hovered = $0 }
    }
}

enum QuickPanelTranslations {
    static let english: [String: String] = [
        "恢复键舞": "Resume KeyWoo",
        "显示或隐藏小面板": "Show or hide quick panel",
        "快捷面板": "Quick panel",
        "打开小面板": "Open quick panel",
        "关闭小面板": "Close quick panel",
        "固定到桌面": "Pin to desktop",
        "切换收藏音色": "Switch favorite sounds",
        "切换收藏音色 · %@": "Switch favorite sounds · %@",
        "先到音色库收藏喜欢的音色": "Save sounds in the library to switch between them here",
        "键盘音效静音": "Mute keyboard sounds",
        "键盘音效已静音": "Keyboard sounds muted",
        "键盘音效未静音": "Keyboard sounds unmuted",
        "取消静音": "Unmute",
        "只切换键盘音效，统计和改键照常运行。": "Mute keyboard sounds while continuing to count presses and remap keys.",
        "媒体播放": "Media playback",
        "系统播放器": "System player",
        "检查权限": "Check access",
        "打开辅助功能设置": "Open Accessibility Settings",
        "未能发送媒体命令。请检查键舞的辅助功能权限。": "Couldn’t send the media command. Check KeyWoo’s Accessibility permission.",
        "今日": "Today",
        "打开今日统计": "Open today's statistics",
        "今日敲击 %@ 次，活跃 %@ 分钟": "%@ presses today, %@ active minutes"
    ]
}
