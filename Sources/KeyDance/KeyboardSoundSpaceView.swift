import SwiftUI

enum KeyboardSoundLibraryTab: String, CaseIterable, Identifiable {
    case recorded, fun, favorites

    init(_ category: KeyboardSoundCategory) {
        switch category {
        case .recorded: self = .recorded
        case .fun: self = .fun
        }
    }

    var id: String { rawValue }
    var title: String {
        switch self {
        case .recorded: return KeyboardSoundCategory.recorded.title
        case .fun: return KeyboardSoundCategory.fun.title
        case .favorites: return L("收藏")
        }
    }
}

/// Browsing and disclosure state survive navigation and language changes.
@MainActor
final class KeyboardSoundPresentationState: ObservableObject {
    @Published var category: KeyboardSoundLibraryTab
    @Published var query = ""
    @Published var soundSettingsExpanded = false
    @Published var mixExpanded = false
    @Published var keyboardExpanded = false
    @Published var extraKeysExpanded = false

    init(category: KeyboardSoundCategory = .recorded) {
        self.category = KeyboardSoundLibraryTab(category)
    }
}

enum KeyboardSoundCatalog {
    private static let presetOrder = Dictionary(uniqueKeysWithValues: [
        "hhkbHybrid", "keychronK10", "leopoldFC980M", "appleAlpsOrange",
        "uhkSilentPink", "nuphyRaspberry", "hi75Reaper", "gateronRed", "cherryClear", "kailhWhite", "kailhBlue", "modelF",
        "rainy75", "whiteFox", "unicomp", "technicsYellow", "laneAlps", "macbookPro", "topre", "oreo", "panda", "purple", "red", "blue", "brown", "black",
        "streetBeat", "mahjongTiles", "hermes", "woodDesk", "mahjong"
    ].enumerated().map { ($0.element, $0.offset) })
    private static func sortedStyles(language: AppLanguage) -> [KeyboardSoundStyle] {
        let titles = KeyboardSoundStyle.allCases.map { ($0, AppLocalization.localized($0.title, language: language)) }
        return titles.sorted {
            let lhs = presetOrder[$0.0.rawValue, default: .max]
            let rhs = presetOrder[$1.0.rawValue, default: .max]
            if lhs != rhs { return lhs < rhs }
            return $0.1.localizedStandardCompare($1.1) == .orderedAscending
        }.map(\.0)
    }
    private static let englishOrder = sortedStyles(language: .english)
    private static let chineseOrder = sortedStyles(language: .simplifiedChinese)
    private static let searchableLabels = Dictionary(uniqueKeysWithValues: KeyboardSoundStyle.allCases.map { style in
        let labels = [style.title, style.subtitle] + style.characterTags
        let bilingual = labels.flatMap { label in
            [AppLocalization.localized(label, language: .simplifiedChinese),
             AppLocalization.localized(label, language: .english)]
        }
        let titles = [style.title, AppLocalization.localized(style.title, language: .english),
                      AppLocalization.localized(style.title, language: .simplifiedChinese)]
        return (style, (labels + bilingual + titles.map(compactName) + [style.rawValue]).joined(separator: " "))
    })

    private static func compactName(_ value: String) -> String {
        value.filter { $0.isLetter || $0.isNumber }
    }

    static var orderedStyles: [KeyboardSoundStyle] {
        AppLocalization.resolvedLanguage(AppLocalization.language) == .english ? englishOrder : chineseOrder
    }

    static func matches(_ style: KeyboardSoundStyle, terms: [String]) -> Bool {
        guard !terms.isEmpty else { return true }
        let searchable = searchableLabels[style] ?? style.rawValue
        return terms.allSatisfy { term in
            if searchable.localizedStandardContains(term) { return true }
            let compact = compactName(term)
            return compact.count >= 3 && compact != term && searchable.localizedStandardContains(compact)
        }
    }
}

struct KeyboardSoundSpaceView: View {
    @ObservedObject var model: AppModel
    @ObservedObject var presentation: KeyboardSoundPresentationState
    let scroll: ScrollViewProxy
    @State private var soundToLocate: KeyboardSoundStyle?
    @State private var showingSource = false
    @FocusState private var practiceFocused: Bool
    @FocusState private var searchFocused: Bool
    @FocusState private var previewFocused: Bool

    init(model: AppModel, presentation: KeyboardSoundPresentationState, scroll: ScrollViewProxy) {
        self.model = model
        self.presentation = presentation
        self.scroll = scroll
    }

    private var canPreview: Bool { model.canPreviewKeyboardSound }
    private var previewUnavailableReason: String? {
        if !model.isEnabled { return L("已暂停 · 点击右上角继续") }
        if model.monitor.secureInputActive { return L("键盘反馈已暂停 · 安全输入") }
        if model.keyboardMuted { return L("静音 · 仍会统计") }
        if model.keyboardVolume == 0 { return L("音效音量为 0%") }
        return nil
    }

    private var searchTerms: [String] {
        presentation.query.split(whereSeparator: \.isWhitespace).map(String.init)
    }

    private func styles(in category: KeyboardSoundLibraryTab, matching terms: [String]) -> [KeyboardSoundStyle] {
        KeyboardSoundCatalog.orderedStyles.filter { style in
            let inCategory = category == .favorites ? model.favoriteKeyboardSounds.contains(style) :
                KeyboardSoundLibraryTab(style.category) == category
            return inCategory && KeyboardSoundCatalog.matches(style, terms: terms)
        }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 22) {
            currentSound
            catalog.id("sound-library")
        }
    }

    private var currentSound: some View {
        let style = model.keyboardSoundStyle
        return VStack(alignment: .leading, spacing: 14) {
            HStack(alignment: .center, spacing: 14) {
                Image(systemName: style.category == .recorded ? "keyboard" : "speaker.wave.2")
                    .font(.system(size: 22, weight: .medium))
                    .frame(width: 54, height: 54)
                    .foregroundStyle(Palette.accent)
                    .background(Palette.accent.opacity(0.09), in: RoundedRectangle(cornerRadius: 12))
                    .accessibilityHidden(true)
                VStack(alignment: .leading, spacing: 4) {
                    HStack(spacing: 4) {
                        Text(L("当前音色"))
                            .font(.system(size: 11, weight: .medium))
                        Button { showingSource.toggle() } label: {
                            Image(systemName: "info.circle")
                                .frame(width: 26, height: 24)
                                .contentShape(Rectangle())
                        }
                        .buttonStyle(.plain)
                        .accessibilityLabel(L("声音细节"))
                        .accessibilityIdentifier("sound-recording-details")
                        .help(L("声音细节"))
                        .popover(isPresented: $showingSource) {
                            VStack(alignment: .leading, spacing: 12) {
                                HStack {
                                    Text(style.title).font(.headline)
                                    Spacer()
                                    Button { showingSource = false } label: {
                                        Image(systemName: "xmark").frame(width: 24, height: 24)
                                    }
                                    .buttonStyle(.plain)
                                    .keyboardShortcut(.cancelAction)
                                    .accessibilityLabel(L("关闭说明"))
                                }
                                source
                            }
                            .padding(18)
                            .frame(width: 320, alignment: .leading)
                            .foregroundStyle(Palette.ink)
                        }
                    }
                    .foregroundStyle(Palette.muted)
                    Text(style.title)
                        .font(.system(size: 23, weight: .semibold))
                        .tracking(-0.35)
                        .lineLimit(2)
                        .accessibilityAddTraits(.isHeader)
                    Text(style.subtitle)
                        .font(.system(size: 12))
                        .foregroundStyle(Palette.muted)
                        .lineLimit(2)
                        .fixedSize(horizontal: false, vertical: true)
                }
                .frame(maxWidth: .infinity, alignment: .leading)
                HStack(spacing: 8) {
                    KeyboardSoundFavoriteButton(style: style, isFavorite: model.favoriteKeyboardSounds.contains(style),
                                                showsTitle: true, identifier: "sound-favorite-current") {
                        model.toggleFavoriteKeyboardSound(style)
                    }
                    previewButton
                }
            }
            if let reason = previewUnavailableReason {
                Label(reason, systemImage: !model.isEnabled ? "pause.circle" : model.monitor.secureInputActive ? "lock" : "speaker.slash")
                    .font(.system(size: 12))
                    .foregroundStyle(Palette.muted)
                    .accessibilityIdentifier("keyboard-sound-preview-status")
            }
            Divider().overlay(Palette.line.opacity(0.60)).accessibilityHidden(true)
            ViewThatFits(in: .horizontal) {
                HStack(spacing: 16) {
                    volume.frame(minWidth: 350)
                    if model.canChooseKeyboardSoundQuality {
                        Rectangle().fill(Palette.line.opacity(0.6)).frame(width: 1, height: 22)
                            .accessibilityHidden(true)
                        qualityControl
                    }
                }
                VStack(alignment: .leading, spacing: 8) {
                    volume
                    if model.canChooseKeyboardSoundQuality { qualityControl }
                }
            }
            practice
            if presentation.keyboardExpanded { practiceKeyboard }
            VStack(spacing: 2) {
                Divider().accessibilityHidden(true)
                KeyboardSoundSettings(
                    model: model, routing: model.keyboardAudio.routing,
                    isExpanded: $presentation.soundSettingsExpanded, mixExpanded: $presentation.mixExpanded
                )
            }
        }
        .padding(20)
        .cardStyle()
    }

    private var previewButton: some View {
        Button { model.previewSound() } label: {
            Label(L("试听"), systemImage: "play.fill")
                .font(.system(size: 13, weight: .semibold))
                .foregroundStyle(canPreview ? Palette.onAccent : Palette.muted)
                .padding(.horizontal, 15)
                .frame(minHeight: 34)
                .background(canPreview ? Palette.accent : Palette.raisedSurface,
                            in: RoundedRectangle(cornerRadius: 8))
                .overlay {
                    RoundedRectangle(cornerRadius: 8)
                        .strokeBorder(Palette.onAccent.opacity(previewFocused ? 0.8 : 0), lineWidth: 1.5)
                        .allowsHitTesting(false)
                }
                .contentShape(Rectangle())
        }
        .buttonStyle(KeyboardSoundPresetButtonStyle())
        .focused($previewFocused)
        .disabled(!canPreview)
        .accessibilityLabel(L("试听当前音效"))
        .accessibilityIdentifier("keyboard-sound-preview")
        .help(previewUnavailableReason ?? L("同一段短打字 · 不计入统计"))
    }

    private var qualityControl: some View {
        HStack(spacing: 2) {
            Picker(L("录音版本"), selection: $model.keyboardSoundQuality) {
                ForEach(KeyboardSoundQuality.allCases) { quality in Text(quality.title).tag(quality) }
            }
            .pickerStyle(.segmented)
            .labelsHidden()
            .frame(width: 165)
            .accessibilityIdentifier("keyboard-sound-quality")
            InfoHelpButton(title: "录音版本", message: "原音保留录音原貌；Hi-Fi 减少低频杂音和尾部底噪。切换时可试听同一段按键。", identifier: "keyboard-sound-quality-help")
        }
    }

    private var catalog: some View {
        let terms = searchTerms
        let visibleStyles = styles(in: presentation.category, matching: terms)
        return VStack(alignment: .leading, spacing: 12) {
            HStack(spacing: 4) {
                HStack(spacing: 3) {
                    Text(L("音色库"))
                        .font(.system(size: 17, weight: .semibold))
                        .accessibilityAddTraits(.isHeader)
                    InfoHelpButton(title: "选择音色", message: "点击卡片选用并试听。点击星标收藏，可在菜单栏快速切换。", identifier: "sound-catalog-help")
                }
                Spacer()
                Button {
                    let selected = model.keyboardSoundStyle
                    if visibleStyles.contains(selected) {
                        scroll.scrollTo(selected.id, anchor: .center)
                    } else {
                        soundToLocate = selected
                        if presentation.category != .favorites || !model.favoriteKeyboardSounds.contains(selected) {
                            presentation.category = KeyboardSoundLibraryTab(selected.category)
                        }
                        if !KeyboardSoundCatalog.matches(selected, terms: terms) { presentation.query = "" }
                    }
                } label: {
                    Text(L("定位当前音色"))
                }
                .buttonStyle(.bordered)
                .controlSize(.small)
                .accessibilityIdentifier("sound-category-current")
            }
            HStack(spacing: 12) {
                Picker(L("音色分类"), selection: $presentation.category) {
                    ForEach(KeyboardSoundLibraryTab.allCases) { item in
                        Text(item.title).tag(item)
                    }
                }
                .pickerStyle(.segmented)
                .frame(minWidth: 276)
                .fixedSize()
                .labelsHidden()
                .accessibilityIdentifier("sound-category")
                Spacer(minLength: 0)
                soundSearch(singleMatch: !terms.isEmpty && visibleStyles.count == 1 ? visibleStyles.first : nil)
                    .frame(maxWidth: 260)
            }
            if visibleStyles.isEmpty {
                emptyCatalog(matching: terms)
            } else {
                LazyVGrid(columns: [GridItem(.adaptive(minimum: 196), spacing: 8)], spacing: 8) {
                    ForEach(visibleStyles) { style in
                        KeyboardSoundPresetCard(style: style, selected: model.keyboardSoundStyle == style,
                                                canPreview: canPreview, isFavorite: model.favoriteKeyboardSounds.contains(style)) {
                            selectFromLibrary(style)
                        } toggleFavorite: {
                            model.toggleFavoriteKeyboardSound(style)
                        }
                        .id(style.id)
                    }
                }
                .accessibilityIdentifier("sound-catalog")
            }
        }
        .onChange(of: visibleStyles) { _, styles in
            guard let style = soundToLocate, styles.contains(style) else { return }
            soundToLocate = nil
            scroll.scrollTo(style.id, anchor: .center)
        }
    }

    private func emptyCatalog(matching terms: [String]) -> some View {
        let favorites = presentation.category == .favorites
        let needsFavorites = favorites && terms.isEmpty
        let alternative = [KeyboardSoundLibraryTab.recorded, .fun].first { tab in
            tab != presentation.category && !styles(in: tab, matching: terms).isEmpty
        }
        return VStack(spacing: 9) {
            Label(L(needsFavorites ? "还没有收藏音色" : "没有匹配的音色"), systemImage: needsFavorites ? "star" : "magnifyingglass")
                .font(.system(size: 14, weight: .semibold))
            if needsFavorites {
                Text(L("点击音色卡片上的星标，把常用音色放在这里。"))
                    .font(.system(size: 12)).foregroundStyle(Palette.muted)
                Button(L("浏览音色")) { presentation.category = .recorded }
                    .accessibilityIdentifier("sound-browse-all")
            } else {
                HStack(spacing: 8) {
                    if let alternative, !terms.isEmpty {
                        Button(Lf("在“%@”中搜索", alternative.title)) { presentation.category = alternative }
                            .accessibilityIdentifier("sound-search-other-category")
                    }
                    Button(L("清除搜索"), action: clearSearch)
                        .accessibilityIdentifier("sound-catalog-empty-clear")
                }
            }
        }
        .buttonStyle(.bordered)
        .frame(maxWidth: .infinity, minHeight: 146)
        .padding(.horizontal, 16)
        .multilineTextAlignment(.center)
        .cardStyle()
        .accessibilityElement(children: .contain)
        .accessibilityIdentifier("sound-catalog-empty")
    }

    private func clearSearch() {
        presentation.query = ""
        searchFocused = true
    }

    private func selectFromLibrary(_ style: KeyboardSoundStyle) {
        if model.keyboardSoundStyle != style { model.keyboardSoundStyle = style }
        if canPreview { model.previewSound() }
    }

    private func soundSearch(singleMatch: KeyboardSoundStyle?) -> some View {
        HStack(spacing: 6) {
            Button {
                scroll.scrollTo("sound-library", anchor: .top)
                searchFocused = true
            } label: {
                Image(systemName: "magnifyingglass")
                    .frame(width: 22, height: 28)
                    .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .foregroundStyle(Palette.muted)
            .keyboardShortcut("f", modifiers: .command)
            .help(L("搜索音色") + " · ⌘F")
            .accessibilityLabel(L("搜索音色"))
            TextField(Lf("在“%@”中搜索", presentation.category.title), text: $presentation.query)
                .textFieldStyle(.plain)
                .focused($searchFocused)
                .onSubmit { if let singleMatch { selectFromLibrary(singleMatch) } }
                .accessibilityLabel(L("搜索音色"))
                .accessibilityHint(L("按回车选用唯一匹配的音色。"))
                .help(L("按回车选用唯一匹配的音色。"))
                .accessibilityIdentifier("sound-catalog-search")
            if !presentation.query.isEmpty {
                Button(action: clearSearch) {
                    Image(systemName: "xmark.circle.fill").frame(width: 26, height: 28).contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .foregroundStyle(Palette.muted)
                .accessibilityLabel(L("清除搜索"))
                .accessibilityIdentifier("sound-search-clear")
                .help(L("清除搜索"))
            }
        }
        .font(.system(size: 12))
        .padding(.leading, 10)
        .padding(.trailing, 4)
        .frame(minHeight: 32)
        .background(Palette.surface, in: RoundedRectangle(cornerRadius: 8))
        .overlay {
            RoundedRectangle(cornerRadius: 8)
                .strokeBorder(searchFocused ? Palette.accent.opacity(0.75) : Palette.line, lineWidth: searchFocused ? 1.2 : 0.7)
                .allowsHitTesting(false)
        }
        .contentShape(Rectangle())
        .simultaneousGesture(TapGesture().onEnded { searchFocused = true })
        .onExitCommand {
            if presentation.query.isEmpty { searchFocused = false }
            else { presentation.query = "" }
        }
    }

    private var volume: some View {
        let percent = ControlScale.keyboardVolume.displayValue(for: model.keyboardVolume)
            .formatted(.percent.precision(.fractionLength(0...2)).locale(AppLocalization.locale))
        return HStack(spacing: 12) {
            HStack(spacing: 2) {
                Button { model.toggleKeyboardSound() } label: {
                    Image(systemName: model.keyboardOutputIsSilent ? "speaker.slash.fill" : "speaker.wave.2")
                        .font(.system(size: 14, weight: .medium))
                        .foregroundStyle(model.keyboardOutputIsSilent ? Palette.accent : Palette.ink)
                        .frame(width: 32, height: 30)
                        .background(Palette.raisedSurface, in: RoundedRectangle(cornerRadius: 6))
                        .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .accessibilityLabel(L(model.keyboardOutputIsSilent ? "取消静音" : "键盘音效静音"))
                .accessibilityValue(L(model.keyboardOutputIsSilent ? "键盘音效已静音" : "键盘音效未静音"))
                .accessibilityIdentifier("keyboard-sound-mute")
                .help(L(model.keyboardOutputIsSilent ? "取消静音" : "键盘音效静音"))
                InfoHelpButton(title: "音量", message: "音量从 0% 到 100% 均匀调节，不同音色已做音量平衡。右侧按钮恢复推荐音量（6.25%）。调到 0% 只会静音，按键仍会统计。", identifier: "sound-volume-help")
            }
            Slider(value: volumePosition, in: ControlScale.keyboardVolume.displayRange, onEditingChanged: model.keyboardVolumeEditing)
                .onDisappear { model.keyboardVolumeEditing(false) }
                .accessibilityLabel(L("音效音量"))
                .accessibilityValue(Text(percent))
                .accessibilityIdentifier("keyboard-sound-volume")
            Text(percent)
                .font(.system(size: 12, weight: .medium))
                .monospacedDigit()
                .foregroundStyle(Palette.muted)
                .frame(width: 60, alignment: .trailing)
            Button {
                model.keyboardVolume = 1
            } label: {
                Text(L("重置"))
                    .font(.system(size: 11, weight: .medium))
                    .padding(.horizontal, 9)
                    .frame(height: 30)
                    .background(Palette.raisedSurface, in: RoundedRectangle(cornerRadius: 6))
                    .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .foregroundStyle(Palette.muted)
            .disabled(abs(model.keyboardVolume - 1) < 0.0001)
            .help(L("恢复推荐音量（6.25%）"))
            .accessibilityLabel(L("恢复推荐音量（6.25%）"))
            .accessibilityIdentifier("keyboard-sound-volume-reset")
        }
    }

    private var volumePosition: Binding<Double> {
        Binding {
            ControlScale.keyboardVolume.displayValue(for: model.keyboardVolume)
        } set: { position in
            model.keyboardVolume = ControlScale.keyboardVolume.storedValue(for: position)
        }
    }

    private var practice: some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack(spacing: 8) {
                HStack(spacing: 0) {
                    Text(L("试打"))
                        .font(.system(size: 12, weight: .medium))
                    InfoHelpButton(title: "试打", message: "在输入框打字，试听字母、空格、回车等按键的声音。实体键盘输入会正常计入统计；点击下方屏幕键盘只试听，不计入统计。", identifier: "sound-practice-help")
                }
                HStack(spacing: 4) {
                    TextField(L("在这里打字试听"), text: $model.practiceText,
                              prompt: Text(L("在这里打字试听")).foregroundStyle(Palette.muted))
                        .textFieldStyle(.plain)
                        .font(.system(size: 13))
                        .focused($practiceFocused)
                        .accessibilityIdentifier("practice-input")
                    Button {
                        model.practiceText = ""
                        practiceFocused = true
                    } label: {
                        Image(systemName: "xmark.circle.fill")
                            .font(.system(size: 13))
                            .frame(width: 30, height: 30)
                            .contentShape(Rectangle())
                    }
                    .buttonStyle(.plain)
                    .foregroundStyle(Palette.muted)
                    .disabled(model.practiceText.isEmpty)
                    .opacity(model.practiceText.isEmpty ? 0.35 : 1)
                    .accessibilityLabel(L("清空"))
                    .help(L("清空"))
                }
                .padding(.leading, 12)
                .padding(.trailing, 4)
                .frame(minHeight: 42)
                .background(Palette.raisedSurface.opacity(practiceFocused ? 0.55 : 1), in: RoundedRectangle(cornerRadius: 8))
                .overlay {
                    RoundedRectangle(cornerRadius: 8)
                        .strokeBorder(practiceFocused ? Palette.accent.opacity(0.75) : Palette.line,
                                      lineWidth: practiceFocused ? 1.2 : 0.7)
                        .allowsHitTesting(false)
                }
                .contentShape(Rectangle())
                .simultaneousGesture(TapGesture().onEnded { practiceFocused = true })
                Button { presentation.keyboardExpanded.toggle() } label: {
                    Image(systemName: "keyboard")
                        .font(.system(size: 16, weight: .medium))
                        .foregroundStyle(presentation.keyboardExpanded ? Palette.accent : Palette.muted)
                        .frame(width: 38, height: 38)
                        .background(presentation.keyboardExpanded ? Palette.accent.opacity(0.10) : Palette.raisedSurface, in: RoundedRectangle(cornerRadius: 8))
                        .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .accessibilityLabel(L("屏幕键盘"))
                .accessibilityValue(L(presentation.keyboardExpanded ? "已展开" : "已收起"))
                .accessibilityIdentifier("sound-screen-keyboard")
                .help(L("屏幕键盘"))
                KeyboardSoundOutputMeter(audio: model.keyboardAudio, enabled: canPreview)
                    .frame(width: 44)
                    .padding(.leading, 4)
            }
        }
    }

    private var practiceKeyboard: some View {
        VStack(alignment: .leading, spacing: 10) {
            KeyboardView(pressed: model.pressedKeys, counts: [:], heatmap: false, action: model.previewKey)
                .frame(height: 133)
                .disabled(!canPreview)
                .help(L("点击试听 · 不计入统计"))
            DisclosureGroup(L("更多按键"), isExpanded: $presentation.extraKeysExpanded) { extraKeys.padding(.top, 8) }
                .disclosureGroupStyle(FullRowDisclosureStyle())
        }
    }

    private var extraKeys: some View {
        LazyVGrid(columns: [GridItem(.adaptive(minimum: 76), spacing: 6)], spacing: 6) {
            ForEach(KeyLayout.extra) { key in
                let pressed = model.pressedKeys.contains(key.code)
                Button { model.previewKey(key.code) } label: {
                    Text(key.label)
                        .font(.system(size: 10, design: .monospaced))
                        .lineLimit(1)
                        .minimumScaleFactor(0.75)
                        .frame(maxWidth: .infinity)
                        .padding(.vertical, 8)
                        .foregroundStyle(pressed ? Palette.keyInk : Palette.ink)
                        .background(pressed ? Palette.mint : Palette.raisedSurface,
                                    in: RoundedRectangle(cornerRadius: 6))
                        .overlay(RoundedRectangle(cornerRadius: 6).strokeBorder(Palette.line, lineWidth: 0.7))
                        .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .disabled(!canPreview)
                .accessibilityLabel(Lf("%@ 键，点击试听", key.label))
            }
        }
    }

    private var source: some View {
        VStack(alignment: .leading, spacing: 8) {
            Text(model.keyboardSoundStyle.sourceLabel)
                .font(.system(size: 12, weight: .medium))
                .foregroundStyle(Palette.ink)
            Text(model.keyboardSoundStyle.sourceDescription)
                .font(.system(size: 12)).lineSpacing(3).fixedSize(horizontal: false, vertical: true)
            if let value = model.keyboardSoundStyle.sourceURL, let url = URL(string: value) {
                Link(destination: url) {
                    Label(model.keyboardSoundStyle.sourceTitle, systemImage: "arrow.up.right")
                        .font(.system(size: 11))
                }.tint(Palette.accent)
                    .accessibilityLabel(Lf("查看 %@ 的原始来源", model.keyboardSoundStyle.sourceTitle))
            } else {
                Text(L(model.keyboardSoundStyle.sourceTitle)).font(.system(size: 10))
            }
        }.frame(maxWidth: .infinity, alignment: .leading)
    }
}

private struct KeyboardSoundPresetCard: View {
    let style: KeyboardSoundStyle
    let selected: Bool
    let canPreview: Bool
    let isFavorite: Bool
    let select: () -> Void
    let toggleFavorite: () -> Void
    @State private var hovered = false
    @FocusState private var focused: Bool
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        HStack(spacing: 0) {
            Button(action: select) {
                HStack(spacing: 6) {
                    VStack(alignment: .leading, spacing: 4) {
                        Text(style.title)
                            .font(.system(size: 13, weight: selected ? .semibold : .medium))
                            .foregroundStyle(selected ? Palette.accent : Palette.ink)
                            .lineLimit(2)
                            .frame(maxWidth: .infinity, alignment: .leading)
                        Text((style.category == .recorded ? Array(style.characterTags.prefix(1)) : style.characterTags).joined(separator: " · "))
                            .font(.system(size: 11))
                            .foregroundStyle(Palette.muted)
                            .lineLimit(1)
                    }
                    if selected {
                        Image(systemName: "checkmark")
                            .font(.system(size: 11, weight: .semibold))
                            .foregroundStyle(Palette.accent)
                            .accessibilityHidden(true)
                    }
                }
                .padding(.leading, 12)
                .padding(.trailing, 4)
                .frame(maxWidth: .infinity, minHeight: 65, alignment: .leading)
                .contentShape(Rectangle())
            }
            .buttonStyle(KeyboardSoundPresetButtonStyle())
            .focused($focused)
            .accessibilityAddTraits(selected ? .isSelected : [])
            .accessibilityLabel(Lf("%@ 音效", style.title))
            .accessibilityValue(selected ? L("已选择") : L("未选择"))
            .accessibilityHint(Text("\(style.sourceLabel). \(style.subtitle)"))
            .accessibilityIdentifier("keyboard-preset-\(style.rawValue)")
            .help(L(canPreview ? "试听并选用" : "选用音色，暂不试听"))

            KeyboardSoundFavoriteButton(style: style, isFavorite: isFavorite,
                                        identifier: "sound-favorite-\(style.rawValue)", action: toggleFavorite)
                .padding(.trailing, 5)
        }
        .background(selected ? Palette.accent.opacity(0.07) : hovered ? Palette.raisedSurface : Palette.surface,
                    in: RoundedRectangle(cornerRadius: 10))
        .overlay {
            RoundedRectangle(cornerRadius: 10)
                .strokeBorder(borderColor, lineWidth: focused ? 1.4 : 0.8)
                .allowsHitTesting(false)
        }
        .onHover { hovered = $0 }
        .animation(reduceMotion ? nil : .easeOut(duration: 0.13), value: selected)
    }

    private var borderColor: Color {
        if focused { return Palette.accent }
        if selected { return Palette.accent.opacity(0.55) }
        return Palette.line
    }
}

private struct KeyboardSoundFavoriteButton: View {
    let style: KeyboardSoundStyle
    let isFavorite: Bool
    var showsTitle = false
    let identifier: String
    let action: () -> Void
    @FocusState private var focused: Bool
    @State private var hovered = false

    var body: some View {
        let label = Lf(isFavorite ? "取消收藏 %@" : "收藏 %@", style.title)
        let shape = RoundedRectangle(cornerRadius: 8)
        Button(action: action) {
            HStack(spacing: 5) {
                Image(systemName: isFavorite ? "star.fill" : "star")
                    .accessibilityHidden(true)
                if showsTitle { Text(L(isFavorite ? "已收藏" : "加收藏")) }
            }
            .font(.system(size: 12, weight: .medium))
            .foregroundStyle(isFavorite ? Palette.accent : Palette.muted)
            .padding(.horizontal, showsTitle ? 10 : 0)
            .frame(minWidth: 32, minHeight: 34)
            .background(showsTitle || hovered ? Palette.raisedSurface : .clear, in: shape)
            .overlay { shape.strokeBorder(focused ? Palette.accent : .clear, lineWidth: 1.4).allowsHitTesting(false) }
            .contentShape(Rectangle())
        }
        .buttonStyle(KeyboardSoundPresetButtonStyle())
        .focused($focused)
        .onHover { hovered = $0 }
        .accessibilityLabel(label)
        .accessibilityValue(L(isFavorite ? "已收藏" : "未收藏"))
        .accessibilityIdentifier(identifier)
        .help(label)
    }
}

private struct KeyboardSoundPresetButtonStyle: ButtonStyle {
    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .opacity(configuration.isPressed ? 0.72 : 1)
    }
}

private struct KeyboardSoundOutputMeter: View {
    @ObservedObject var audio: KeyboardSoundEngine
    let enabled: Bool
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    var body: some View {
        GeometryReader { geometry in
            ZStack(alignment: .leading) {
                Capsule().fill(Palette.line)
                Capsule().fill(Palette.accent)
                    .frame(width: enabled ? geometry.size.width * min(1, max(0, audio.outputLevel)) : 0)
            }
        }.frame(height: 4)
            .animation(reduceMotion ? nil : .easeOut(duration: 0.10), value: audio.outputLevel)
            .task(id: enabled) {
                guard enabled else { return }
                while !Task.isCancelled {
                    audio.refreshMeter()
                    do { try await Task.sleep(for: .milliseconds(100)) }
                    catch { return }
                }
            }
            .accessibilityLabel(L("击键反馈"))
            .accessibilityValue(L(!enabled ? "已暂停" : audio.outputLevel > 0.02 ? "正在发声" : "安静"))
    }
}
