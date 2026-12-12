import SwiftUI
import AppKit

struct PreferencesView: View {
    @ObservedObject var model: AppModel
    @ObservedObject private var remapping: RemapController
    private var appVersion: String { Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "" }

    init(model: AppModel) {
        self.model = model
        self.remapping = model.remapping
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 22) {
            displaySettings
            inputSettings
            HStack(spacing: 10) {
                BrandMark().frame(width: 23, height: 23)
                Text([AppLocalization.appName, appVersion].filter { !$0.isEmpty }.joined(separator: "  "))
                    .font(.caption)
                    .foregroundStyle(Palette.muted)
            }
            .padding(.leading, 4)
        }
        .frame(maxWidth: .infinity, alignment: .leading)
    }

    private var displaySettings: some View {
        VStack(alignment: .leading, spacing: 8) {
            sectionTitle("显示与语言")
            VStack(spacing: 0) {
                HStack(spacing: 12) {
                    rowLabel("外观", symbol: "circle.lefthalf.filled")
                    Spacer(minLength: 0)
                    appearanceOptions
                }
                .padding(16)
                Divider().padding(.leading, 48)
                HStack(spacing: 12) {
                    rowLabel("语言", symbol: "globe")
                    Spacer(minLength: 0)
                    languageOptions
                }
                .padding(16)
            }
            .cardStyle()
        }
    }

    private var appearanceOptions: some View {
        Picker(L("外观"), selection: $model.appearance) {
            ForEach(AppAppearance.allCases) { option in
                Text(option.title).tag(option)
                    .accessibilityIdentifier("appearance-\(option.rawValue)")
            }
        }
        .pickerStyle(.segmented)
        .labelsHidden()
        .frame(width: 248)
        .accessibilityIdentifier("app-appearance")
    }

    private var languageOptions: some View {
        Picker(L("语言"), selection: $model.language) {
            ForEach(AppLanguage.allCases) { option in
                Text(option.title).tag(option)
                    .accessibilityIdentifier("language-\(option.rawValue)")
            }
        }
        .pickerStyle(.segmented)
        .labelsHidden()
        .frame(width: 248)
        .accessibilityIdentifier("app-language")
    }

    private var inputSettings: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack(spacing: 4) {
                sectionTitle("使用与隐私")
                InfoHelpButton(title: "跨应用使用", message: "允许“输入监控”后，在其他应用中打字也能播放音效、显示动画并统计次数。改键还需要单独允许“辅助功能”。这些权限都由你在系统设置中开启。", identifier: "preferences-monitoring-help")
            }
            VStack(alignment: .leading, spacing: 0) {
                permissionRow("跨应用使用", status: monitoringStatus, symbol: "keyboard",
                              actionTitle: model.monitor.hasGlobalAccess ? "系统设置" : "去开启",
                              opensSettings: true, identifier: "input-monitoring-settings") {
                    if model.monitor.hasGlobalAccess { model.monitor.openPermissionSettings() }
                    else { model.monitor.requestPermission() }
                }
                Divider().padding(.leading, 48)
                permissionRow("改键权限", status: L(remapping.hasAccessibilityAccess ? "辅助功能已授权" : "尚未授权辅助功能"),
                              symbol: "arrow.left.arrow.right", actionTitle: "管理改键",
                              opensSettings: false, identifier: "preferences-remapping-access") {
                    model.page = .remapping
                }
                Divider().padding(.leading, 48)
                InfoHelpButton(title: "隐私", message: "统计只保存在这台电脑，按分钟保存每个物理键的累计次数。不保存输入文字、按键顺序、剪贴板或其他应用的内容。改键配置也只保存在本机。", identifier: "preferences-privacy-help", rowSymbol: "lock", rowDetail: "只记次数，不记文字")
                Divider().padding(.leading, 48)
                InfoHelpButton(title: "菜单栏与后台运行", message: "关闭主窗口后，键舞会继续运行。点菜单栏图标打开小面板；右键点图标，选择“打开键舞”返回主窗口。按 ⌘Q 退出键舞。", identifier: "preferences-background-help", rowSymbol: "menubar.rectangle", rowDetail: "从菜单栏打开小面板或主窗口")
            }
            .cardStyle()
        }
    }

    private func permissionRow(_ title: String, status: String, symbol: String,
                               actionTitle: String, opensSettings: Bool, identifier: String,
                               action: @escaping () -> Void) -> some View {
        Button(action: action) {
            HStack(spacing: 12) {
                rowLabel(title, symbol: symbol, detail: status)
                Spacer(minLength: 12)
                Text(L(actionTitle))
                    .font(.system(size: 12))
                    .foregroundStyle(Palette.accent)
                Image(systemName: opensSettings ? "arrow.up.forward" : "chevron.right")
                    .font(.system(size: 11, weight: .medium))
                    .foregroundStyle(Palette.muted)
                    .accessibilityHidden(true)
            }
            .frame(minHeight: 32)
            .padding(16)
            .contentShape(Rectangle())
        }
        .buttonStyle(SettingsActionRowStyle())
        .accessibilityLabel(L(title))
        .accessibilityValue(Text(status))
        .accessibilityHint(L(actionTitle))
        .accessibilityIdentifier(identifier)
    }

    private var monitoringStatus: String {
        if !model.isEnabled {
            return L(model.monitor.hasGlobalAccess ? "已授权，当前暂停" : "已暂停 · 尚未开启全局权限")
        }
        if model.monitor.secureInputActive { return L("安全输入中，键盘反馈暂停") }
        if model.monitor.isGlobalActive { return L("已开启") }
        return L(model.monitor.hasGlobalAccess ? "已授权，当前仅应用内" : "尚未开启，仅应用内可用")
    }

    private func sectionTitle(_ title: String) -> some View {
        Text(L(title))
            .font(.system(size: 14, weight: .semibold))
            .accessibilityAddTraits(.isHeader)
    }

    private func rowLabel(_ title: String, symbol: String, detail: String? = nil) -> some View {
        HStack(spacing: 12) {
            Image(systemName: symbol)
                .font(.system(size: 14))
                .foregroundStyle(Palette.muted)
                .frame(width: 20)
                .accessibilityHidden(true)
            VStack(alignment: .leading, spacing: 3) {
                Text(L(title)).font(.system(size: 13, weight: .medium))
                if let detail {
                    Text(detail).font(.system(size: 12)).foregroundStyle(Palette.muted)
                }
            }
        }
    }
}

