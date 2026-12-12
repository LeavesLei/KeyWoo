import SwiftUI

struct KeyboardSoundSettings: View {
    @ObservedObject var model: AppModel
    @ObservedObject var routing: KeyboardAudioRouting
    @Binding var isExpanded: Bool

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
                outputRow
            }
            .padding(.bottom, 2)
        } label: {
            Text(L("声音设置"))
                .font(.system(size: 13, weight: .semibold))
            Spacer(minLength: 6)
            if !isExpanded {
                Text(collapsedOutput)
                    .font(.system(size: 12))
                    .lineLimit(1)
                    .truncationMode(.middle)
                    .foregroundStyle(Palette.muted)
            }
        }
        .disclosureGroupStyle(FullRowDisclosureStyle())
        .accessibilityIdentifier("keyboard-sound-settings")
    }

    private var weightSelection: Binding<LargeKeyWeight> {
        Binding(get: { model.largeKeyWeight }, set: { value in
            guard value != model.largeKeyWeight else { return }
            model.largeKeyWeight = value
            if model.canPreviewKeyboardSound { model.keyboardAudio.preview(keyCode: 49) }
        })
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
