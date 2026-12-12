import Foundation
import Testing
@testable import KeyDance

private final class ExperienceDefaults: UserDefaults {
    private var values: [String: Any]
    init(_ values: [String: Any] = [:]) {
        self.values = values
        super.init(suiteName: "KeyWooExperience-\(UUID().uuidString)")!
    }
    override func object(forKey key: String) -> Any? { values[key] }
    override func string(forKey key: String) -> String? { values[key] as? String }
    override func double(forKey key: String) -> Double { (values[key] as? NSNumber)?.doubleValue ?? 0 }
    override func bool(forKey key: String) -> Bool { (values[key] as? NSNumber)?.boolValue ?? false }
    override func set(_ value: Any?, forKey key: String) { values[key] = value }
    override func set(_ value: Double, forKey key: String) { values[key] = value }
    override func set(_ value: Bool, forKey key: String) { values[key] = value }
}

private final class ExperienceMusicPlayer: MusicPlayback {
    var duration: TimeInterval = 100
    var currentTime: TimeInterval = 0
    var isPlaying = false
    var volume: Float = 0
    var attacks = 0
    var active = Set<UInt32>()
    func prepare() -> Bool { true }
    func play() -> Bool { isPlaying = true; return true }
    func pause() { isPlaying = false }
    func stop() { isPlaying = false; active.removeAll() }
    func measuredRMS() -> Double { 0 }
    func perform(key: UInt32, note: UInt8?, velocity: UInt8, richness: Double, heldCount: Int) { attacks += 1; active.insert(key) }
    func release(key: UInt32, heldCount: Int) { active.remove(key) }
    func releaseInteraction() { active.removeAll() }
}

struct AppExperienceTests {
    @Test @MainActor func boostPersistsAndLegacySpatialSettingCannotColorTheRecording() throws {
        let defaults = ExperienceDefaults(["experienceMode": "keyboardSounds", "keyboardVolume": 1.6, "keyboardSpatialEnabled": true])
        let (model, _, root) = try fixture(defaults)
        defer { model.shutdown(); try? FileManager.default.removeItem(at: root) }
        #expect(model.keyboardVolume == 1.6 && model.keyboardAudio.volume == 1.6)
        let musicVolume = model.musicVolume
        model.keyboardVolume = 20
        #expect(model.keyboardVolume == 16 && model.keyboardAudio.volume == 16)
        model.keyboardVolume = .nan
        #expect(model.keyboardVolume == 0.5)
        model.keyboardVolume = 12.5
        let (restored, _, restoredRoot) = try fixture(defaults)
        defer { restored.shutdown(); try? FileManager.default.removeItem(at: restoredRoot) }
        #expect(restored.keyboardVolume == 12.5)
        #expect(model.musicVolume == musicVolume)
        // A persisted 2.7 spatial preference has no audio path after rollback.
        let dry = KeyboardSoundEngine(audioDeviceEnabled: false)
        defer { dry.stop() }
        dry.style = restored.keyboardSoundStyle
        dry.volume = restored.keyboardVolume
        restored.keyboardAudio.start(); dry.start()
        restored.keyboardAudio.noteOn(keyCode: 49); dry.noteOn(keyCode: 49)
        #expect(restored.keyboardAudio.renderForVerification(frames: 8192) == dry.renderForVerification(frames: 8192))
    }

    @MainActor private func fixture(_ defaults: UserDefaults = ExperienceDefaults(), musicModeAvailable: Bool = true) throws -> (AppModel, ExperienceMusicPlayer, URL) {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent("KeyWooExperience-\(UUID().uuidString)")
        try FileManager.default.createDirectory(at: root, withIntermediateDirectories: true)
        let player = ExperienceMusicPlayer()
        let music = SoundEngine(audioDeviceEnabled: false, musicFactory: { _ in player })
        let keyboard = KeyboardSoundEngine(audioDeviceEnabled: false)
        return (AppModel(defaults: defaults, statistics: StatisticsStore(storageURL: root.appendingPathComponent("stats.json")),
                         music: LocalMusicStore(directory: root.appendingPathComponent("Music")), audioEngine: music,
                         keyboardAudioEngine: keyboard, startsKeyboardMonitor: false,
                         musicModeAvailable: musicModeAvailable,
                         remapController: RemapController(store: RemapStore(url: root.appendingPathComponent("remap.json")))), player, root)
    }

    @Test @MainActor func releaseHidesMusicEvenWhenPreviousVersionSavedIt() throws {
        let defaults = ExperienceDefaults(["experienceMode": "music", "musicWantsPlayback": true])
        let (model, player, root) = try fixture(defaults, musicModeAvailable: false)
        defer { model.shutdown(); try? FileManager.default.removeItem(at: root) }
        #expect(!model.musicModeAvailable && model.isKeyboardSoundMode)
        model.start()
        #expect(!player.isPlaying)
        model.experienceMode = .music
        #expect(model.experienceMode == .keyboardSounds)
    }

    @Test @MainActor func preferencesPersistIndependentlyAndInvalidValuesMigrateSafely() throws {
        let defaults = ExperienceDefaults(["appLanguage": "unknown", "appAppearance": "unknown", "experienceMode": "unknown", "keyboardVolume": Double.nan])
        let (model, _, root) = try fixture(defaults)
        defer { model.shutdown(); try? FileManager.default.removeItem(at: root); AppLocalization.language = .simplifiedChinese }
        #expect(model.language == .simplifiedChinese && model.appearance == .system && model.experienceMode == .music)
        #expect(model.keyboardSoundStyle == .red && model.keyboardVolume == 0.5 && model.keyboardSoundQuality == .original)
        let oldMusicVolume = model.musicVolume, oldImpact = model.hitVolume
        model.language = .english
        model.appearance = .dark
        model.experienceMode = .keyboardSounds
        #expect(model.canChooseKeyboardSoundQuality)
        model.keyboardSoundQuality = .hiFi
        model.keyboardSoundStyle = .mahjong
        #expect(!model.canChooseKeyboardSoundQuality && model.keyboardAudio.quality == .hiFi)
        model.keyboardVolume = 0.27
        #expect(AppLocalization.appName == "KeyWoo")
        #expect(defaults.string(forKey: "appLanguage") == "en")
        #expect(defaults.object(forKey: "AppleLanguages") as? [String] == ["en"])
        #expect(defaults.string(forKey: "appAppearance") == "dark")
        #expect(defaults.string(forKey: "experienceMode") == "keyboardSounds")
        #expect(defaults.string(forKey: "keyboardSoundStyle") == "mahjong")
        #expect(defaults.string(forKey: "keyboardSoundQuality") == "hiFi")
        #expect(defaults.double(forKey: "keyboardVolume") == 0.27)
        #expect(model.musicVolume == oldMusicVolume && model.hitVolume == oldImpact)
        #expect(!model.keyboardAudio.isRunning && !model.audio.isEnabled)
        model.language = .system
        #expect(defaults.object(forKey: "AppleLanguages") == nil)
        let (restored, _, restoredRoot) = try fixture(defaults)
        defer { restored.shutdown(); try? FileManager.default.removeItem(at: restoredRoot) }
        restored.keyboardSoundStyle = .red
        #expect(restored.canChooseKeyboardSoundQuality && restored.keyboardSoundQuality == .hiFi)
        #expect(restored.keyboardAudio.quality == .hiFi)
    }

    @Test @MainActor func keyboardModeCountsEveryKeyWithoutPlayingMusicAndDeduplicatesHeldKeys() throws {
        let (model, player, root) = try fixture(ExperienceDefaults(["experienceMode": "keyboardSounds"]))
        defer { model.shutdown(); try? FileManager.default.removeItem(at: root) }
        model.start()
        #expect(model.keyboardAudio.isRunning)
        #expect(!model.audio.isEnabled && !model.audio.isMusicPlaying && !player.isPlaying)
        for code in UInt16(0)..<128 {
            model.receiveKey(code)
            model.receiveKey(code)
            model.releaseKey(code)
        }
        #expect(model.sessionTotal == 128)
        #expect(model.strikeCount == 128 && player.attacks == 0)
        #expect(model.heldKeys.isEmpty && model.keyboardAudio.heldKeyCount == 0)
        #expect((UInt16(0)..<128).allSatisfy { model.statistics.sessionCounts[$0] == 1 })
    }

    @Test @MainActor func switchingModesStopsTheOtherEngineAndClearsOldHolds() throws {
        let (model, player, root) = try fixture()
        defer { model.shutdown(); try? FileManager.default.removeItem(at: root) }
        model.start()
        #expect(player.isPlaying && !model.keyboardAudio.isRunning)
        model.receiveKey(56)
        model.experienceMode = .keyboardSounds
        #expect(!model.audio.isEnabled && !player.isPlaying && player.active.isEmpty)
        #expect(model.heldKeys.isEmpty && model.keyboardAudio.isRunning)
        model.receiveKey(0)
        #expect(model.keyboardAudio.heldKeyCount == 1)
        model.experienceMode = .music
        #expect(!model.keyboardAudio.isRunning && model.keyboardAudio.heldKeyCount == 0)
        #expect(model.audio.isEnabled && player.isPlaying && model.musicWantsPlayback)
        model.releaseKey(0)
        model.releaseKey(56)
        #expect(model.heldKeys.isEmpty && player.active.isEmpty)
        model.receiveKey(49)
        model.releaseKey(49)
        #expect(player.attacks == 2 && model.sessionTotal == 3)
    }

    @Test @MainActor func musicPauseIntentSurvivesKeyboardModeAndMasterPauseStopsEverything() throws {
        let (model, player, root) = try fixture()
        defer { model.shutdown(); try? FileManager.default.removeItem(at: root) }
        model.start()
        model.toggleMusicPlayback()
        #expect(!model.musicWantsPlayback && !player.isPlaying)
        model.experienceMode = .keyboardSounds
        model.toggleMusicPlayback()
        #expect(!model.musicWantsPlayback && !player.isPlaying && model.keyboardAudio.isRunning)
        model.receiveKey(0)
        model.isEnabled = false
        #expect(!model.keyboardAudio.isRunning && model.heldKeys.isEmpty && !model.audio.isEnabled)
        model.receiveKey(1)
        #expect(model.sessionTotal == 1)
        model.experienceMode = .music
        #expect(!player.isPlaying)
        model.isEnabled = true
        #expect(model.audio.isEnabled && !player.isPlaying && !model.musicWantsPlayback)
    }

    @Test @MainActor func keyboardAuditionsDoNotCountOrReleasePhysicalKeys() throws {
        let (model, player, root) = try fixture(ExperienceDefaults(["experienceMode": "keyboardSounds"]))
        defer { model.shutdown(); try? FileManager.default.removeItem(at: root) }
        model.start()
        model.receiveKey(0)
        let currentPreset = model.keyboardSoundStyle
        model.keyboardSoundStyle = currentPreset
        #expect(model.heldKeys == [0] && model.keyboardAudio.heldKeyCount == 1)
        model.previewKey(49)
        model.previewKey(0)
        model.previewSound()
        #expect(model.sessionTotal == 1 && model.heldKeys == [0])
        #expect(model.keyboardAudio.heldKeyCount == 1 && player.attacks == 0)
        model.releaseKey(0)
        #expect(model.keyboardAudio.heldKeyCount == 0)
    }

    @Test @MainActor func keyboardMutePreservesInputAndConfiguredVolume() throws {
        let defaults = ExperienceDefaults(["keyboardVolume": 1.6])
        let (model, _, root) = try fixture(defaults, musicModeAvailable: false)
        defer { model.shutdown(); try? FileManager.default.removeItem(at: root) }
        model.start()
        model.receiveKey(0)
        #expect(model.keyboardAudio.renderForVerification(frames: 48_000).contains { $0 != 0 })
        model.receiveKey(1)

        model.keyboardMuted = true
        model.keyboardVolume = 2.5
        #expect(model.keyboardVolume == 2.5 && model.keyboardAudio.volume == 0)
        #expect(model.isEnabled && model.keyboardAudio.isRunning)
        model.receiveKey(2)
        model.receiveKey(2)
        model.previewKey(49)
        model.previewSound()
        #expect(model.keyboardAudio.renderForVerification(frames: 12_000).allSatisfy { $0 == 0 })
        #expect(model.sessionTotal == 3 && model.heldKeys == [0, 1, 2])
        #expect(model.keyboardAudio.heldKeyCount == 0)

        let (restored, _, restoredRoot) = try fixture(defaults, musicModeAvailable: false)
        defer { restored.shutdown(); try? FileManager.default.removeItem(at: restoredRoot) }
        #expect(restored.keyboardMuted && restored.keyboardVolume == 2.5 && restored.keyboardAudio.volume == 0)

        model.keyboardMuted = false
        #expect(model.keyboardAudio.volume == 2.5 && !defaults.bool(forKey: "keyboardMuted"))
        for code in UInt16(0)...2 { model.releaseKey(code) }
        #expect(model.keyboardAudio.renderForVerification(frames: 12_000).allSatisfy { $0 == 0 })
        model.receiveKey(3)
        #expect(model.keyboardAudio.renderForVerification(frames: 12_000).contains { $0 != 0 })
        #expect(model.sessionTotal == 4)
    }

    @Test @MainActor func silentVolumeCountsKeysWithoutSchedulingAnAudibleRelease() throws {
        let (model, _, root) = try fixture(ExperienceDefaults(), musicModeAvailable: false)
        defer { model.shutdown(); try? FileManager.default.removeItem(at: root) }
        model.start()
        model.receiveKey(0)
        model.keyboardVolume = 0
        #expect(!model.canPreviewKeyboardSound && !model.keyboardMuted)
        model.receiveKey(49)
        model.previewSound()
        #expect(model.keyboardAudio.heldKeyCount == 0 && model.sessionTotal == 2)
        #expect(model.feedbackPulses.isEmpty)
        _ = model.keyboardAudio.renderForVerification(frames: 48_000)
        model.keyboardVolume = 1
        model.releaseKey(0)
        model.releaseKey(49)
        #expect(model.canPreviewKeyboardSound)
        #expect(model.keyboardAudio.renderForVerification(frames: 12_000).allSatisfy { $0 == 0 })
    }

    @Test @MainActor func keyboardSoundPreferencesUseSafeDefaultsAndRestoreIndependently() throws {
        let defaults = ExperienceDefaults(["largeKeyWeight": "old-preset", "keyboardOutputUID": "",
                                           "keyboardOutputName": "Old device", "keyboardVolume": 0.7])
        let (model, _, root) = try fixture(defaults, musicModeAvailable: false)
        defer { model.shutdown(); try? FileManager.default.removeItem(at: root) }
        #expect(model.adaptiveTypingEnabled && model.keyboardAudio.adaptiveTypingEnabled)
        #expect(model.largeKeyWeight == .original && model.keyboardOutputUID == nil && model.keyboardOutputName == nil)

        model.adaptiveTypingEnabled = false
        model.largeKeyWeight = .strong
        let output = KeyboardOutputDevice(id: "offline-test-device", name: "Desk speakers", deviceID: 42)
        model.keyboardAudio.routing.replaceDevices([output], defaultID: output.deviceID)
        model.keyboardOutputUID = output.id
        #expect(model.keyboardOutputName == output.name)
        #expect(!model.keyboardAudio.adaptiveTypingEnabled && model.keyboardAudio.largeKeyWeight == .strong)
        let (restored, _, restoredRoot) = try fixture(defaults, musicModeAvailable: false)
        defer { restored.shutdown(); try? FileManager.default.removeItem(at: restoredRoot) }
        #expect(restored.keyboardOutputUID == output.id && restored.keyboardOutputName == output.name)
        #expect(restored.keyboardAudio.routing.preferredUID == output.id)
        #expect(!restored.adaptiveTypingEnabled && restored.largeKeyWeight == .strong)
        #expect(restored.keyboardAudio.largeKeyWeight == .strong && restored.keyboardVolume == 0.7)
        restored.keyboardOutputUID = nil
        #expect(defaults.string(forKey: "keyboardOutputUID") == nil)
        #expect(restored.keyboardOutputName == nil && restored.largeKeyWeight == .strong)
    }

    @Test @MainActor func mixOverridesRestoreIndependentlyAndCanFollowTheBaseAgain() throws {
        let saved: [String: Any] = [MixedSoundKey.space.rawValue: "panda",
                                    MixedSoundKey.returnKey.rawValue: "missing-style",
                                    MixedSoundKey.backspace.rawValue: 99, "unexpected": "blue"]
        let defaults = ExperienceDefaults(["keyboardSoundStyle": "rainy75", "keyboardSoundOverrides": saved,
                                           "keyboardReleaseGain": Double.nan])
        let (model, _, root) = try fixture(defaults, musicModeAvailable: false)
        defer { model.shutdown(); try? FileManager.default.removeItem(at: root) }
        #expect(model.soundOverrides == [.space: .panda] && model.releaseGain == 1)
        #expect(model.keyboardAudio.soundOverrides == model.soundOverrides)
        model.setSoundOverride(.rainy75, for: .returnKey)
        model.keyboardSoundStyle = .mahjongTiles
        #expect(model.keyboardAudio.effectiveStyle(for: 76) == .rainy75)
        model.releaseGain = 0.35

        let (restored, _, restoredRoot) = try fixture(defaults, musicModeAvailable: false)
        defer { restored.shutdown(); try? FileManager.default.removeItem(at: restoredRoot) }
        #expect(restored.soundOverrides == [.space: .panda, .returnKey: .rainy75])
        #expect(restored.keyboardAudio.releaseGain == 0.35 && restored.releaseGain == 0.35)
        restored.setSoundOverride(nil, for: .space)
        #expect(!restored.supportsReleaseControl)
        restored.setSoundOverride(nil, for: .returnKey)
        #expect(restored.keyboardAudio.effectiveStyle(for: 76) == .mahjongTiles)
        #expect(defaults.object(forKey: "keyboardSoundOverrides") == nil)
        restored.releaseGain = -1
        #expect(restored.releaseGain == 0 && restored.keyboardAudio.releaseGain == 0)
        restored.releaseGain = 2
        #expect(restored.releaseGain == 1 && restored.keyboardAudio.releaseGain == 1)
    }

    @Test @MainActor func mixAuditionsRespectMuteAndKeepPhysicalStatisticsIndependent() throws {
        let (model, _, root) = try fixture(ExperienceDefaults(["keyboardSoundStyle": "rainy75"]), musicModeAvailable: false)
        defer { model.shutdown(); try? FileManager.default.removeItem(at: root) }
        #expect(model.soundOverrides.isEmpty && model.releaseGain == 1 && !model.supportsReleaseControl)
        model.start()
        model.setSoundOverride(.panda, for: .returnKey)
        #expect(model.supportsReleaseControl && model.keyboardAudio.releasePreviewKeyCode == 36)
        model.previewReleaseControl()
        #expect(model.keyboardAudio.renderForVerification(frames: 24_000).contains { $0 != 0 })
        #expect(model.sessionTotal == 0 && model.heldKeys.isEmpty)
        model.receiveKey(76)
        #expect(model.sessionTotal == 1 && model.lastNote == KeyboardSoundStyle.panda.title)
        model.releaseKey(76)
        model.keyboardMuted = true
        _ = model.keyboardAudio.renderForVerification(frames: 24_000)
        model.previewMixedKey(.returnKey)
        model.previewReleaseControl()
        #expect(model.keyboardAudio.renderForVerification(frames: 24_000).allSatisfy { $0 == 0 })
        #expect(model.sessionTotal == 1 && model.heldKeys.isEmpty)
    }

    @Test @MainActor func zeroVolumeRestoresTheStartOfTheGestureAcrossRelaunch() throws {
        let defaults = ExperienceDefaults(["keyboardVolume": 2.5, "largeKeyWeight": "light"])
        let (model, _, root) = try fixture(defaults, musicModeAvailable: false)
        defer { model.shutdown(); try? FileManager.default.removeItem(at: root) }
        model.keyboardVolumeEditing(true)
        model.keyboardVolume = 0.02
        model.keyboardVolume = 0
        model.keyboardVolumeEditing(false)
        let (restored, _, otherRoot) = try fixture(defaults, musicModeAvailable: false)
        defer { restored.shutdown(); try? FileManager.default.removeItem(at: otherRoot) }
        restored.start()
        #expect(restored.keyboardOutputIsSilent && !restored.canPreviewKeyboardSound)
        restored.toggleKeyboardSound()
        #expect(restored.keyboardVolume == 2.5 && !restored.keyboardMuted && restored.canPreviewKeyboardSound)
        restored.toggleKeyboardSound()
        #expect(restored.keyboardMuted && restored.keyboardVolume == 2.5)
        restored.toggleKeyboardSound()
        #expect(restored.keyboardAudio.volume == 2.5 && restored.largeKeyWeight == .light)
        #expect(restored.sessionTotal == 0)
    }

    @Test @MainActor func pauseSurvivesRelaunchWithoutConsumingAKeyOrStartingAudio() throws {
        let defaults = ExperienceDefaults()
        let (model, _, root) = try fixture(defaults, musicModeAvailable: false)
        defer { model.shutdown(); try? FileManager.default.removeItem(at: root) }
        model.start()
        model.isEnabled = false
        let (restored, _, otherRoot) = try fixture(defaults, musicModeAvailable: false)
        defer { restored.shutdown(); try? FileManager.default.removeItem(at: otherRoot) }
        restored.start()
        #expect(!restored.isEnabled && !restored.canPreviewKeyboardSound && !restored.keyboardAudio.isRunning)
        restored.receiveKey(49)
        #expect(restored.sessionTotal == 0 && restored.heldKeys.isEmpty)
        restored.retryKeyboardOutput()
        #expect(!restored.keyboardAudio.isRunning)
        restored.isEnabled = true
        #expect(restored.canPreviewKeyboardSound && !defaults.bool(forKey: "feedbackPaused"))
        restored.receiveKey(49)
        restored.releaseKey(49)
        #expect(restored.sessionTotal == 1)
        restored.keyboardAudio.stop()
        #expect(!restored.canPreviewKeyboardSound)
    }

    @Test @MainActor func quickStatisticsFollowTheLocalDay() throws {
        let (model, _, root) = try fixture()
        defer { model.shutdown(); try? FileManager.default.removeItem(at: root) }
        let calendar = Calendar.current
        let start = calendar.startOfDay(for: Date())
        let tomorrow = try #require(calendar.date(byAdding: .day, value: 1, to: start))
        model.statistics.record(keyCode: 0, at: start.addingTimeInterval(-1))
        model.statistics.record(keyCode: 0, at: start.addingTimeInterval(1))
        model.statistics.record(keyCode: 1, at: start.addingTimeInterval(2))
        model.statistics.record(keyCode: 1, at: start.addingTimeInterval(61))
        model.statistics.record(keyCode: 1, at: start.addingTimeInterval(181))
        model.now = start.addingTimeInterval(125)
        let summary = model.todayQuickStatistics
        #expect(summary.presses == 3 && summary.activeMinutes == 2)

        model.now = tomorrow.addingTimeInterval(10)
        let nextDay = model.todayQuickStatistics
        #expect(nextDay.presses == 0 && nextDay.activeMinutes == 0)
    }

    @Test @MainActor func choosingAHealthyPresetRestartsAnInactiveKeyboardEngineWithoutOverridingMasterPause() throws {
        let (model, _, root) = try fixture(ExperienceDefaults(["experienceMode": "keyboardSounds"]))
        defer { model.shutdown(); try? FileManager.default.removeItem(at: root) }
        model.start()
        model.keyboardAudio.stop()
        model.keyboardSoundStyle = .mahjong
        #expect(model.keyboardAudio.isRunning)
        model.isEnabled = false
        model.keyboardSoundStyle = .blue
        #expect(!model.keyboardAudio.isRunning)
        #expect(model.sessionTotal == 0)
    }

    @Test @MainActor func selectingMusicInKeyboardModeDoesNotActivateMusicUntilModeChanges() throws {
        let (model, player, root) = try fixture(ExperienceDefaults(["experienceMode": "keyboardSounds"]))
        defer { model.shutdown(); try? FileManager.default.removeItem(at: root) }
        model.start()
        let next = try #require(model.musicTracks.first { $0.id != model.selectedMusicID && !$0.isGenerative })
        #expect(model.selectMusic(id: next.id))
        #expect(!model.audio.isEnabled && !player.isPlaying && model.keyboardAudio.isRunning)
        model.experienceMode = .music
        #expect(model.audio.currentTrack.id == next.id && player.isPlaying && !model.keyboardAudio.isRunning)
    }
}
