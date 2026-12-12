import Foundation
import Testing
@testable import KeyDance

struct MusicContourShapeTests {
    private func regions(_ spectrum: AudioSpectrum, time: Double = 1,
                         reducedMotion: Bool = false) -> [EdgeMusicGeometry.Region] {
        EdgeMusicGeometry.regions(spectrum: spectrum, time: time, intensity: 1,
                                  keyboardDrive: 0, reducedMotion: reducedMotion)
    }

    @Test func frequencyRedistributionChangesWidthAndShoulderAtTheSameHeight() {
        // Preserve each side's weighted energy. Any width/shoulder change must
        // come from spectral balance, not another vertical loudness response.
        let leftBass = regions(AudioSpectrum(low: 0.65, mid: 0.30, high: 0.35, level: 0.75))[0]
        let leftMid = regions(AudioSpectrum(low: 0.65 - 0.50 * 0.12 / 0.86,
                                           mid: 0.80, high: 0.35, level: 0.75))[0]
        #expect(abs(leftBass.crestHeight - leftMid.crestHeight) < 1e-8)
        #expect(leftBass.crestRadiusX > leftMid.crestRadiusX + 0.008)
        #expect(leftMid.shoulder > leftBass.shoulder + 0.08)

        let rightTreble = regions(AudioSpectrum(low: 0.35, mid: 0.25, high: 0.65, level: 0.75))[1]
        let rightMid = regions(AudioSpectrum(low: 0.35, mid: 0.65,
                                            high: 0.65 - 0.40 * 0.48 / 0.68, level: 0.75))[1]
        #expect(abs(rightTreble.crestHeight - rightMid.crestHeight) < 1e-8)
        #expect(rightMid.crestRadiusX > rightTreble.crestRadiusX + 0.007)
        #expect(rightMid.shoulder > rightTreble.shoulder + 0.08)
        #expect(rightMid.innerHeightRatio > rightTreble.innerHeightRatio + 0.025,
                "The inner contour should unfold with midrange instead of duplicating the outer wave's height.")
        #expect(leftBass.centerX == leftMid.centerX && rightTreble.centerX == rightMid.centerX)
    }

    @Test func fastBrightnessCannotMoveTheSlowerSpectralContour() {
        let contour = AudioContour(low: 0.70, mid: 0.55, high: 0.40, level: 0.78, beat: 0.30)
        let dim = regions(AudioSpectrum(low: 0.15, mid: 0.12, high: 0.08, level: 0.18,
                                        beat: 0.02, contour: contour))
        let bright = regions(AudioSpectrum(low: 0.95, mid: 0.85, high: 0.90, level: 0.98,
                                           beat: 1, contour: contour))
        for side in 0..<2 {
            #expect(dim[side].radiusX == bright[side].radiusX)
            #expect(dim[side].crestRadiusX == bright[side].crestRadiusX)
            #expect(dim[side].crestHeight == bright[side].crestHeight)
            #expect(dim[side].bodyHeight == bright[side].bodyHeight)
            #expect(dim[side].shoulder == bright[side].shoulder)
            #expect(dim[side].innerHeightRatio == bright[side].innerHeightRatio)
            #expect(bright[side].crestOpacity > dim[side].crestOpacity,
                    "Immediate light should remain responsive while geometry waits for the calm contour.")
        }
    }

    @Test func heldMusicDoesNotWanderAndReducedMotionKeepsItsShape() {
        let fixtures = [
            AudioSpectrum(low: 0.01, mid: 0.02, high: 0.01, level: 0.02),
            AudioSpectrum(low: 1, mid: 0.02, high: 0.02, level: 1, beat: 1),
            AudioSpectrum(low: 0.02, mid: 1, high: 0.02, level: 1, beat: 1),
            AudioSpectrum(low: 0.02, mid: 0.02, high: 1, level: 1, beat: 1),
            AudioSpectrum(low: 1, mid: 1, high: 1, level: 1, beat: 1)
        ]
        let reducedBaseline = regions(fixtures[0], reducedMotion: true)
        for spectrum in fixtures {
            let held = regions(spectrum)
            for time in [1.1, 10.0, 10_000.0] { #expect(regions(spectrum, time: time) == held) }
            let reduced = regions(spectrum, reducedMotion: true)
            for side in 0..<2 {
                let region = held[side]
                #expect(region.radiusX > 0 && region.crestRadiusX > 0)
                #expect((0...1).contains(region.shoulder) && (0...1).contains(region.innerHeightRatio))
                #expect(side == 0 ? region.centerX + region.radiusX < 0.36
                                 : region.centerX - region.radiusX > 0.64)
                #expect(reduced[side].radiusX == reducedBaseline[side].radiusX)
                #expect(reduced[side].crestRadiusX == reducedBaseline[side].crestRadiusX)
                #expect(reduced[side].shoulder == reducedBaseline[side].shoulder)
                #expect(reduced[side].innerHeightRatio == reducedBaseline[side].innerHeightRatio)
            }
        }
    }

    @Test func spectralTransitionsReshapeBothSidesWithoutAOneFrameWidthJump() {
        let bass = AudioSpectrum(low: 0.82, mid: 0.30, high: 0.25, level: 0.78)
        let detail = AudioSpectrum(low: 0.25, mid: 0.65, high: 0.80, level: 0.78)
        for (start, destination) in [(bass, detail), (detail, bass)] {
            var motion = AudioSpectrumMotion()
            for _ in 0..<180 { _ = motion.advance(towards: start, elapsed: 1.0 / 60) }
            let initial = regions(motion.value)
            var previous = initial
            for frame in 1...60 {
                let next = regions(motion.advance(towards: destination, elapsed: 1.0 / 60),
                                   time: Double(frame) / 60)
                for side in 0..<2 {
                    let widthStep = abs(next[side].crestRadiusX - previous[side].crestRadiusX) * 1_440
                    #expect(widthStep < 4.2,
                            "A large spectral change should unfold over display frames rather than snap the wave's width.")
                    #expect(abs(next[side].shoulder - previous[side].shoulder) < 0.04)
                    #expect(next[side].centerX == initial[side].centerX)
                }
                previous = next
            }
            for side in 0..<2 {
                #expect(abs(previous[side].crestRadiusX - initial[side].crestRadiusX) > 0.005,
                        "Smoothing must retain a visible horizontal shape change on both sides.")
            }
        }
    }
}
