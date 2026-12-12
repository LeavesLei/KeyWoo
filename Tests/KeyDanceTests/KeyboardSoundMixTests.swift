import Testing
@testable import KeyDance

@Suite(.serialized)
@MainActor
struct KeyboardSoundMixTests {
    private func engine(_ style: KeyboardSoundStyle,
                        overrides: [MixedSoundKey: KeyboardSoundStyle] = [:],
                        quality: KeyboardSoundQuality = .original,
                        releaseGain: Double = 1) -> KeyboardSoundEngine {
        let result = KeyboardSoundEngine(audioDeviceEnabled: false)
        result.style = style
        result.soundOverrides = overrides
        result.quality = quality
        result.releaseGain = releaseGain
        result.volume = 0.1
        result.start()
        return result
    }

    private func tap(_ engine: KeyboardSoundEngine, key: UInt16, heldFrames: Int = 3_360) -> [Float] {
        engine.noteOn(keyCode: key)
        let down = engine.renderForVerification(frames: heldFrames)
        engine.noteOff(keyCode: key)
        return down + engine.renderForVerification(frames: 12_000)
    }

    @Test func aMixUsesTheChosenRecordingForEachPhysicalKeyAndQuality() {
        let overrides: [MixedSoundKey: KeyboardSoundStyle] = [
            .space: .panda, .returnKey: .uhkSilentPink, .backspace: .laser,
        ]
        let keys: [(UInt16, KeyboardSoundStyle)] = [
            (49, .panda), (36, .uhkSilentPink), (76, .uhkSilentPink),
            (51, .laser), (0, .rainy75), (48, .rainy75), (117, .rainy75),
        ]
        for quality in [KeyboardSoundQuality.original, .hiFi] {
            for (key, source) in keys {
                let mix = engine(.rainy75, overrides: overrides, quality: quality)
                let reference = engine(source, quality: quality)
                defer { mix.stop(); reference.stop() }
                let samples = tap(mix, key: key)
                let matches = samples == tap(reference, key: key)
                #expect(matches, "Unexpected source for key \(key) at \(quality)")
                #expect(samples.contains { $0 != 0 })
                #expect(mix.diagnostics.attacks == 1 && mix.diagnostics.releases == 1)
            }
        }
    }

    @Test func changingAnOverrideWhileHeldFinishesTheOriginalRecordingPair() {
        let mix = engine(.rainy75, overrides: [.space: .panda])
        let original = engine(.panda)
        let next = engine(.uhkSilentPink, quality: .hiFi)
        defer { mix.stop(); original.stop(); next.stop() }
        mix.noteOn(keyCode: 49)
        original.noteOn(keyCode: 49)
        let downMatches = mix.renderForVerification(frames: 24_000) == original.renderForVerification(frames: 24_000)
        #expect(downMatches)

        mix.soundOverrides = [.space: .uhkSilentPink]
        mix.quality = .hiFi
        #expect(mix.heldKeyCount == 1)
        mix.noteOff(keyCode: 49)
        original.noteOff(keyCode: 49)
        let up = mix.renderForVerification(frames: 12_000)
        let upMatches = up == original.renderForVerification(frames: 12_000)
        #expect(upMatches && up.contains { $0 != 0 })

        // Align the deterministic sample variation for the next contact.
        _ = tap(next, key: 49)
        _ = next.renderForVerification(frames: 48_000)
        let nextMatches = tap(mix, key: 49) == tap(next, key: 49)
        #expect(nextMatches)
    }

    @Test func releaseGainLeavesTheAttackIntactAndScalesOnlyTheIsolatedReturn() {
        let original = engine(.rainy75, overrides: [.space: .panda])
        let soft = engine(.rainy75, overrides: [.space: .panda], releaseGain: 0.5)
        let muted = engine(.rainy75, overrides: [.space: .panda], releaseGain: 0)
        defer { original.stop(); soft.stop(); muted.stop() }
        for e in [original, soft, muted] { e.noteOn(keyCode: 49) }
        let down = original.renderForVerification(frames: 24_000)
        let softDownMatches = down == soft.renderForVerification(frames: 24_000)
        let mutedDownMatches = down == muted.renderForVerification(frames: 24_000)
        #expect(softDownMatches && mutedDownMatches && down.contains { $0 != 0 })
        for e in [original, soft, muted] { e.noteOff(keyCode: 49) }
        let up = original.renderForVerification(frames: 48)
        let softUp = soft.renderForVerification(frames: 48)
        let mutedUp = muted.renderForVerification(frames: 48)
        #expect(up.contains { $0 != 0 })
        let halfGain = zip(softUp, up).allSatisfy { abs($0 - $1 * 0.5) < 0.000001 }
        #expect(halfGain)
        #expect(mutedUp.allSatisfy { $0 == 0 })
        #expect(muted.diagnostics.releases == 1 && muted.heldKeyCount == 0)
        #expect(muted.diagnostics.activeVoices == 0)
    }

    @Test func previewsAndPhysicalTapsUseTheSameSourceAndReleaseLevel() {
        for gain in [0.0, 0.5, 1.0] {
            let preview = engine(.rainy75, overrides: [.backspace: .panda], quality: .hiFi, releaseGain: gain)
            let actual = engine(.panda, quality: .hiFi, releaseGain: gain)
            defer { preview.stop(); actual.stop() }
            preview.preview(keyCode: 51)
            // The preview plays its paired release 70 ms after the press.
            let samples = preview.renderForVerification(frames: 3_360 + 12_000)
            let matches = samples == tap(actual, key: 51)
            #expect(matches)
            #expect(preview.heldKeyCount == 0)
        }
    }

    @Test func wholeStrokesStayCompleteAndOnlyActuallyAssignedReleaseSamplesEnableControl() {
        let oneShot = engine(.panda, overrides: [.space: .rainy75], releaseGain: 0)
        let reference = engine(.rainy75)
        defer { oneShot.stop(); reference.stop() }
        let matches = tap(oneShot, key: 49, heldFrames: 96) == tap(reference, key: 49, heldFrames: 96)
        #expect(matches)
        for quality in [KeyboardSoundQuality.original, .hiFi] {
            #expect(!oneShot.supportsReleaseControl(overrides: [:], base: .rainy75, quality: quality))
            // Keychron K10 has release samples for letters, but its space is a complete one-shot.
            #expect(!oneShot.supportsReleaseControl(overrides: [.space: .keychronK10], base: .rainy75, quality: quality))
            #expect(oneShot.supportsReleaseControl(overrides: [.space: .panda], base: .rainy75, quality: quality))
            #expect(oneShot.supportsReleaseControl(overrides: [.space: .rainy75], base: .keychronK10, quality: quality))
        }
    }
}
