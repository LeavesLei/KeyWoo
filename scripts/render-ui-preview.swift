// Render every production page with an isolated, device-free model.
// Build the debug module first with scripts/test.sh, then compile this file with
// -enable-testing -I .build/arm64-apple-macosx/debug/Modules and link the app's
// object files except Launcher.swift.o, plus AudioAtomics.build/*.o. Include the
// generated AudioAtomics module-map directory through -I as well.
import AppKit
import SwiftUI
@testable import KeyDance

private final class PreviewDefaults: UserDefaults {
    private var values: [String: Any]

    init(_ values: [String: Any]) {
        self.values = values
        super.init(suiteName: "KeyWooStatisticsPreview-\(UUID().uuidString)")!
    }

    override func object(forKey key: String) -> Any? { values[key] }
    override func string(forKey key: String) -> String? { values[key] as? String }
    override func double(forKey key: String) -> Double { (values[key] as? NSNumber)?.doubleValue ?? 0 }
    override func bool(forKey key: String) -> Bool { (values[key] as? NSNumber)?.boolValue ?? false }
    override func set(_ value: Any?, forKey key: String) { values[key] = value }
    override func set(_ value: Double, forKey key: String) { values[key] = value }
    override func set(_ value: Bool, forKey key: String) { values[key] = value }
    override func removeObject(forKey key: String) { values.removeValue(forKey: key) }
}

@main @MainActor
enum RenderInterfacePreview {
    private struct Scenario {
        let name: String
        let width: CGFloat
        let language: AppLanguage
        let appearance: AppAppearance
        var page: AppPage = .studio
        var statisticsSection: StatisticsSection = .trend
        var paused = false
        var effectStyle: RhythmVisualStyle = .edgeGlow
        var effectsEnabled = false
        var detailsExpanded = false
        var empty = false
        var week = false
        var pinnedKey: UInt16?
        var search = ""
        var invalidRange = false
        var oneMinute = false
        var showAllKeys = false
    }

    static func main() throws {
        guard CommandLine.arguments.count == 2 else {
            throw NSError(domain: "StatisticsPreview", code: 1,
                          userInfo: [NSLocalizedDescriptionKey: "Provide an output directory."])
        }
        let output = URL(fileURLWithPath: CommandLine.arguments[1], isDirectory: true)
        try FileManager.default.createDirectory(at: output, withIntermediateDirectories: true)
        NSApplication.shared.setActivationPolicy(.prohibited)
        let previousLanguage = AppLocalization.language
        defer { AppLocalization.language = previousLanguage }
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = TimeZone(secondsFromGMT: 8 * 3600)!
        let now = calendar.date(from: DateComponents(year: 2026, month: 11, day: 10, hour: 17, minute: 43))!
        let scenarios = [
            Scenario(name: "sounds-zh-light-920", width: 920, language: .simplifiedChinese, appearance: .light),
            Scenario(name: "sounds-en-dark-1100", width: 1100, language: .english, appearance: .dark),
            Scenario(name: "sounds-en-light-920-paused", width: 920, language: .english, appearance: .light, paused: true),
            Scenario(name: "remap-zh-dark-920", width: 920, language: .simplifiedChinese, appearance: .dark, page: .remapping),
            Scenario(name: "remap-en-light-1100", width: 1100, language: .english, appearance: .light, page: .remapping),
            Scenario(name: "stats-zh-light-1100", width: 1100, language: .simplifiedChinese, appearance: .light, page: .statistics),
            Scenario(name: "stats-en-dark-920", width: 920, language: .english, appearance: .dark, page: .statistics),
            Scenario(name: "stats-activity-en-dark-920", width: 920, language: .english, appearance: .dark,
                     page: .statistics, statisticsSection: .activity),
            Scenario(name: "stats-keys-zh-light-1100", width: 1100, language: .simplifiedChinese, appearance: .light,
                     page: .statistics, statisticsSection: .keys, pinnedKey: 49),
            Scenario(name: "effects-zh-light-920", width: 920, language: .simplifiedChinese, appearance: .light, page: .effects, effectsEnabled: true),
            Scenario(name: "effects-en-dark-920", width: 920, language: .english, appearance: .dark, page: .effects, effectsEnabled: true),
            Scenario(name: "effects-en-light-1100-off", width: 1100, language: .english, appearance: .light, page: .effects, effectStyle: .energy),
            Scenario(name: "effects-zh-dark-1100-paused", width: 1100, language: .simplifiedChinese, appearance: .dark, page: .effects, paused: true, effectsEnabled: true),
            Scenario(name: "effects-en-dark-1400-details", width: 1400, language: .english, appearance: .dark, page: .effects, effectStyle: .burst, effectsEnabled: true, detailsExpanded: true),
            Scenario(name: "settings-zh-light-920", width: 920, language: .simplifiedChinese, appearance: .light, page: .settings),
            Scenario(name: "settings-zh-dark-1100", width: 1100, language: .simplifiedChinese, appearance: .dark, page: .settings),
            Scenario(name: "settings-en-light-920", width: 920, language: .english, appearance: .light, page: .settings),
            Scenario(name: "settings-en-dark-1400", width: 1400, language: .english, appearance: .dark, page: .settings)
        ]
        var rendered: [[String: Any]] = []
        for scenario in scenarios {
            let directory = output.appendingPathComponent("fixture-" + scenario.name, isDirectory: true)
            try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
            let archive = directory.appendingPathComponent("statistics.json")
            try writeArchive(to: archive, now: now, calendar: calendar, empty: scenario.empty)
            let initialData = try Data(contentsOf: archive)
            let model = AppModel(
                defaults: PreviewDefaults(["appLanguage": scenario.language.rawValue,
                                           "appAppearance": scenario.appearance.rawValue]),
                statistics: StatisticsStore(storageURL: archive),
                music: LocalMusicStore(directory: directory.appendingPathComponent("Music")),
                audioEngine: SoundEngine(audioDeviceEnabled: false),
                keyboardAudioEngine: KeyboardSoundEngine(audioDeviceEnabled: false),
                startsKeyboardMonitor: false,
                remapController: RemapController(store: RemapStore(url: directory.appendingPathComponent("remapping.json"))))
            defer { model.shutdown() }
            model.now = now
            model.page = scenario.page
            model.isEnabled = !scenario.paused
            model.rhythmStyle = scenario.effectStyle
            model.rhythmEnabled = scenario.effectsEnabled
            let workspacePresentation = WorkspacePresentationState(category: model.keyboardSoundStyle.category)
            workspacePresentation.effects.detailsExpanded = scenario.detailsExpanded
            let presentation = workspacePresentation.statistics
            presentation.section = scenario.statisticsSection
            if scenario.week { presentation.range = .week }
            presentation.selectedKey = scenario.pinnedKey
            presentation.search = scenario.search
            presentation.showAllKeys = scenario.showAllKeys
            if scenario.invalidRange || scenario.oneMinute {
                presentation.range = .custom
                presentation.from = now.addingTimeInterval(scenario.oneMinute ? -60 : 60)
                presentation.to = now
            }
            let view = WorkspaceView(model: model, presentation: workspacePresentation)
                .frame(width: scenario.width, height: 820)
            let png = output.appendingPathComponent(scenario.name + ".png")
            let size = try capture(view: AnyView(view), width: scenario.width, model: model, now: now, output: png)
            guard try Data(contentsOf: archive) == initialData else {
                throw NSError(domain: "StatisticsPreview", code: 2,
                              userInfo: [NSLocalizedDescriptionKey: "Preview changed its statistics fixture."])
            }
            rendered.append(["file": png.lastPathComponent, "width": size.width, "height": size.height,
                             "empty": scenario.empty, "language": scenario.language.rawValue,
                             "appearance": scenario.appearance.rawValue, "page": scenario.page.rawValue, "paused": scenario.paused, "search": scenario.search,
                             "statisticsSection": scenario.statisticsSection.rawValue,
                             "showAllKeys": scenario.showAllKeys, "invalidRange": scenario.invalidRange,
                             "oneMinute": scenario.oneMinute])
        }
        let manifest: [String: Any] = ["fixtureDate": now.timeIntervalSince1970,
                                        "keyboardMonitoringStarted": false, "audioDeviceStarted": false,
                                        "realPreferencesUsed": false, "renders": rendered]
        try JSONSerialization.data(withJSONObject: manifest, options: [.prettyPrinted, .sortedKeys])
            .write(to: output.appendingPathComponent("preview-manifest.json"))
        print("Rendered \(rendered.count) isolated interface previews in \(output.path)")
    }

    private static func capture(view: AnyView, width: CGFloat, model: AppModel,
                                now: Date, output: URL) throws -> CGSize {
        let hosting = NSHostingView(rootView: view)
        hosting.appearance = NSAppearance(named: model.appearance == .dark ? .darkAqua : .aqua)
        hosting.frame = CGRect(x: 0, y: 0, width: width, height: 820)
        let window = NSWindow(contentRect: hosting.frame, styleMask: .borderless, backing: .buffered, defer: false)
        window.contentView = hosting
        // Attaching to an offscreen window supplies native controls and Charts
        // with their usual AppKit context, without showing or activating a window.
        window.setFrameOrigin(NSPoint(x: -20_000, y: -20_000))
        for _ in 0..<4 {
            model.now = now
            hosting.layoutSubtreeIfNeeded()
            RunLoop.current.run(until: Date().addingTimeInterval(0.04))
        }
        model.now = now
        let height: CGFloat = 820
        hosting.frame = CGRect(x: 0, y: 0, width: width, height: height)
        window.setContentSize(hosting.frame.size)
        hosting.layoutSubtreeIfNeeded()
        guard let bitmap = hosting.bitmapImageRepForCachingDisplay(in: hosting.bounds) else {
            throw NSError(domain: "StatisticsPreview", code: 3,
                          userInfo: [NSLocalizedDescriptionKey: "Could not allocate a statistics bitmap."])
        }
        hosting.cacheDisplay(in: hosting.bounds, to: bitmap)
        guard let png = bitmap.representation(using: .png, properties: [:]) else {
            throw NSError(domain: "StatisticsPreview", code: 4,
                          userInfo: [NSLocalizedDescriptionKey: "Could not encode the statistics bitmap."])
        }
        try png.write(to: output)
        window.contentView = nil
        return hosting.frame.size
    }

    private static func writeArchive(to url: URL, now: Date, calendar: Calendar, empty: Bool) throws {
        var records: [[String: Any]] = []
        if !empty {
            let keys: [UInt16] = [0, 1, 2, 3, 5, 4, 38, 40, 37, 14, 13, 15, 17, 31, 32, 49, 36, 51, 55, 56, 123, 124, 122]
            for day in 0..<7 {
                let date = calendar.date(byAdding: .day, value: -day, to: now)!
                let start = calendar.startOfDay(for: date)
                for minuteOfDay in stride(from: 8 * 60, through: 17 * 60 + 42, by: 3) {
                    guard !(minuteOfDay > 11 * 60 + 20 && minuteOfDay < 13 * 60 + 10) else { continue }
                    let instant = start.addingTimeInterval(Double(minuteOfDay * 60))
                    guard instant <= now else { continue }
                    let unixMinute = Int(floor(instant.timeIntervalSince1970 / 60))
                    let wave = 0.45 + 0.55 * abs(sin(Double(minuteOfDay + day * 17) * 0.021))
                    var counts: [String: Int] = [:]
                    for (index, code) in keys.enumerated() {
                        let base = code == 49 ? 23 : max(1, 13 - index / 2)
                        let count = Int(Double(base) * wave) + ((minuteOfDay + index + day) % 5 == 0 ? 3 : 0)
                        if count > 0 { counts[String(code)] = count }
                    }
                    records.append(["minute": unixMinute, "keys": counts])
                }
            }
        }
        let archive: [String: Any] = ["version": 1, "minutes": records]
        try JSONSerialization.data(withJSONObject: archive, options: [.sortedKeys]).write(to: url)
    }
}
