import SwiftUI

struct KeyboardSoundSettings: View {
    @ObservedObject var model: AppModel
    @ObservedObject var routing: KeyboardAudioRouting
    @Binding var isExpanded: Bool
    @Binding var mixExpanded: Bool
    @State private var releaseAtDragStart: Double?

    var body: some View {
        DisclosureGroup(isExpanded: $isExpanded) {
            VStack(alignment: .leading, spacing: 0) {
                Toggle(isOn: $model.adaptiveTypingEnabled) {
                    settingLabel("自适应快打", detail: L("快打时轻收尾音，让每一下更清楚。"))
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .contentShape(Rectangle())
                }
                .toggleStyle(.switch)
                .accessibilityLabel(L("自适应快打"))
                .accessibilityHint(L("快打时轻收尾音，让每一下更清楚。"))
                .accessibilityIdentifier("keyboard-adaptive-typing")
                .padding(.vertical, 8)
                Divider()
                HStack(spacing: 16) {
                    settingLabel("大键轻重", detail: L("调整空格、回车和退格的声音。"))
                    Spacer(minLength: 6)
                    Picker(L("大键轻重"), selection: weightSelection) {
                        Text(L("轻柔")).tag(LargeKeyWeight.light)
                        Text(L("原声")).tag(LargeKeyWeight.original)
                        Text(L("突出")).tag(LargeKeyWeight.strong)
                    }
                    .pickerStyle(.segmented)
                    .labelsHidden()
                    .frame(width: 208)
                    .accessibilityHint(L("调整空格、回车和退格的声音。"))
                    .accessibilityIdentifier("keyboard-large-key-weight")
                }
                .padding(.vertical, 8)
                Divider()
                releaseRow
                Divider()
                mixSection
                Divider()
                outputRow
            }
            .padding(.bottom, 2)
        } label: {
            Text(L("声音设置"))
                .font(.system(size: 13, weight: .semibold))
            Spacer(minLength: 6)
            if !isExpanded {
                let summary = model.soundOverrides.isEmpty ? L("混搭音色") : Lf("已单独设置 %d 个键位", model.soundOverrides.count)
                Text(verbatim: "\(summary) · \(collapsedOutput)")
                    .font(.system(size: 12))
                    .lineLimit(1)
                    .truncationMode(.tail)
                    .foregroundStyle(Palette.muted)
            }
        }
        .disclosureGroupStyle(FullRowDisclosureStyle(headerIdentifier: "keyboard-sound-settings"))
    }

    private var weightSelection: Binding<LargeKeyWeight> {
        Binding(get: { model.largeKeyWeight }, set: { value in
            guard value != model.largeKeyWeight else { return }
            model.largeKeyWeight = value
            model.previewMixedKey(.space)
        })
    }

    private var releaseRow: some View {
        let supported = model.supportsReleaseControl
        let description = L(supported ? "调整有独立松键声的按键。" : "试试 Holy Panda，或在混搭中把它分给一个大键。")
        let percent = model.releaseGain.formatted(.percent.precision(.fractionLength(0)))
        return HStack(spacing: 16) {
            settingLabel("回弹声", detail: description)
            Spacer(minLength: 6)
            if supported {
                HStack(spacing: 8) {
                    Slider(value: $model.releaseGain, in: 0...1, onEditingChanged: { editing in
                        if editing {
                            releaseAtDragStart = model.releaseGain
                        } else {
                            if let start = releaseAtDragStart, start != model.releaseGain {
                                model.previewReleaseControl()
                            }
                            releaseAtDragStart = nil
                        }
                    })
                        .accessibilityLabel(L("回弹声"))
                        .accessibilityValue(Text(percent))
                        .accessibilityHint(description)
                        .accessibilityIdentifier("keyboard-release-gain")
                    Text(percent)
                        .font(.system(size: 12))
                        .monospacedDigit()
                        .foregroundStyle(Palette.muted)
                        .frame(width: 40, alignment: .trailing)
                        .accessibilityHidden(true)
                    auditionButton(title: L("试听回弹声"), identifier: "keyboard-release-preview") {
                        model.previewReleaseControl()
                    }
                }
                .frame(width: 208)
            } else if mixExpanded {
                Text(L("整段音效"))
                    .font(.system(size: 12))
                    .foregroundStyle(Palette.muted)
                    .accessibilityLabel(L("回弹声") + " · " + description)
            } else {
                Button(L("混搭音色")) { mixExpanded = true }
                    .controlSize(.small)
                    .accessibilityHint(description)
                    .accessibilityIdentifier("keyboard-release-open-mix")
            }
        }
        .padding(.vertical, 8)
    }

    private var mixSection: some View {
        DisclosureGroup(isExpanded: $mixExpanded) {
            ForEach(MixedSoundKey.allCases) { key in
                mixedKeyRow(key)
            }
            .padding(.bottom, 4)
        } label: {
            HStack {
                Text(L("混搭音色"))
                    .font(.system(size: 13, weight: .medium))
                Spacer(minLength: 8)
                Text(model.soundOverrides.isEmpty ? L("跟随当前音色") : Lf("已单独设置 %d 个键位", model.soundOverrides.count))
                    .font(.system(size: 12))
                    .foregroundStyle(Palette.muted)
                    .lineLimit(1)
            }
            .frame(maxWidth: .infinity)
            .layoutPriority(1)
        }
        .disclosureGroupStyle(FullRowDisclosureStyle(headerIdentifier: "keyboard-mix-settings"))
    }

    private func mixedKeyRow(_ key: MixedSoundKey) -> some View {
        let name: String
        switch key {
        case .space: name = L("空格")
        case .returnKey: name = L("回车")
        case .backspace: name = L("退格")
        }
        let selected = model.soundOverrides[key]
        let follow = L("跟随当前音色")
        let value = selected?.title ?? follow
        return HStack(spacing: 8) {
            Menu {
                mixChoice(follow, style: nil, key: key)
                Divider()
                let ordered = KeyboardSoundCatalog.orderedStyles
                if !model.favoriteKeyboardSounds.isEmpty {
                    Menu(L("收藏")) {
                        ForEach(ordered.filter { model.favoriteKeyboardSounds.contains($0) }) { style in
                            mixChoice(style.title, style: style, key: key)
                        }
                    }
                }
                ForEach(KeyboardSoundCategory.allCases) { category in
                    Menu(category.title) {
                        ForEach(ordered.filter { $0.category == category }) { style in
                            mixChoice(style.title, style: style, key: key)
                        }
                    }
                }
            } label: {
                Text(verbatim: "\(name)  ·  \(value)")
                    .font(.system(size: 13))
                    .lineLimit(1)
                    .truncationMode(.tail)
                    .frame(maxWidth: .infinity, minHeight: 32, alignment: .leading)
                    .contentShape(Rectangle())
            }
            .menuStyle(.borderlessButton)
            .tint(Palette.ink)
            .frame(maxWidth: .infinity)
            .accessibilityLabel(Lf("%@音色", name))
            .accessibilityValue(Text(value))
            .accessibilityIdentifier("keyboard-mix-\(key.rawValue)")
            auditionButton(title: Lf("试听%@", name), identifier: "keyboard-mix-preview-\(key.rawValue)") {
                model.previewMixedKey(key)
            }
        }
    }

    private func mixChoice(_ title: String, style: KeyboardSoundStyle?, key: MixedSoundKey) -> some View {
        Button {
            model.setSoundOverride(style, for: key)
            model.previewMixedKey(key)
        } label: {
            if model.soundOverrides[key] == style {
                Label(title, systemImage: "checkmark")
            } else {
                Text(title)
            }
        }
    }

    private func auditionButton(title: String, identifier: String, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Image(systemName: "play.fill")
                .font(.system(size: 10, weight: .medium))
                .frame(width: 28, height: 28)
                .contentShape(Rectangle())
        }
        .buttonStyle(.borderless)
        .disabled(!model.canPreviewKeyboardSound)
        .help(title)
        .accessibilityLabel(title)
        .accessibilityIdentifier(identifier)
    }

    private var outputRow: some View {
        HStack(spacing: 16) {
            settingLabel("输出设备", detail: outputDetail)
            Spacer(minLength: 6)
            Picker(L("输出设备"), selection: $model.keyboardOutputUID) {
                Text(L("系统默认输出")).tag(nil as String?)
                Divider()
                ForEach(routing.devices) { device in
                    Text(verbatim: device.name).tag(Optional(device.id))
                }
                if let uid = model.keyboardOutputUID, selectedDevice == nil {
                    Divider()
                    Text(disconnectedName)
                        .tag(Optional(uid))
                        .disabled(true)
                }
            }
            .labelsHidden()
            .pickerStyle(.menu)
            .frame(width: 208)
            .accessibilityHint(outputDetail)
            .accessibilityIdentifier("keyboard-output-device")
        }
        .padding(.vertical, 8)
    }

    private var selectedDevice: KeyboardOutputDevice? {
        routing.devices.first { $0.id == model.keyboardOutputUID }
    }

    private var disconnectedName: String {
        Lf("%@（未连接）", model.keyboardOutputName ?? L("已选设备"))
    }

    private var collapsedOutput: String {
        if routing.usingFallback, routing.defaultDeviceName != nil { return L("暂用系统默认输出") }
        if model.keyboardOutputUID != nil { return selectedDevice?.name ?? disconnectedName }
        return routing.defaultDeviceName == nil ? L("无默认输出设备") : L("系统默认输出")
    }

    private var outputDetail: String {
        if routing.usingFallback, routing.defaultDeviceName != nil {
            return L("已选设备暂不可用，当前使用系统默认输出。")
        }
        if model.keyboardOutputUID == nil {
            return routing.defaultDeviceName.map { Lf("跟随系统 · %@", $0) } ?? L("无默认输出设备")
        }
        if selectedDevice == nil {
            return routing.defaultDeviceName == nil ? L("无默认输出设备") : L("设备重新连接后将自动切回。")
        }
        return L("单独设置键盘音效的播放设备。")
    }

    private func settingLabel(_ title: String, detail: String) -> some View {
        VStack(alignment: .leading, spacing: 3) {
            Text(L(title))
                .font(.system(size: 13, weight: .medium))
            Text(detail)
                .font(.system(size: 12))
                .foregroundStyle(Palette.muted)
                .fixedSize(horizontal: false, vertical: true)
        }
        .accessibilityHidden(true)
    }
}
