// Compile alongside RemapModels.swift, KeyLayout.swift, AudioSpectrum.swift, RhythmFeedback.swift and RhythmOverlay.swift.
// Deterministic rendering of the production painter, without a keyboard monitor.
// --music adds synthetic three-band music to edgeGlow; --music-only-sheet also
// renders an edgeGlow contact sheet with music and no keyboard events.
// --transport-focus adds controlled keyboard/audio comparisons and a GIF;
// --transport-focus-only renders only these focused artifacts.
// --transport-followup adds matched-time Space / Space + next-key comparisons;
// --transport-followup-only skips regular previews; --transport-followup-gif
// additionally exports a three-second side-by-side fixed-spectrum animation.
// --redesign-qa replays deterministic 48 kHz PCM through the production analyzer
// and presentation model, exporting audio, spectra, all-style sheets and GIFs.
import AppKit
import SwiftUI
import ImageIO
import UniformTypeIdentifiers

func L(_ value: String) -> String { value }

/// A musical PCM fixture, not manually assigned visualization values. The WAV
/// and the analyzer receive the same quantized samples. Capture permissions and
/// the system-audio transport remain outside this offline rendering check.
private struct PCMPreviewFixture {
    let sampleRate = 48_000.0
    let duration = 10.5
    let pcm: [Int16]
    let spectra: [AudioSpectrum]
    let events: [(Double, UInt16)] = [
        (0.90, 0), (1.12, 37), (1.35, 0), (1.45, 1), (1.55, 2), (1.65, 3), (1.75, 5),
        (1.90, 49), (1.98, 37), (2.08, 0), (2.68, 36), (2.76, 4),
        (3.20, 0), (3.30, 1), (3.40, 2), (3.50, 3), (3.62, 49), (3.70, 37)
    ]

    init() {
        func ease(_ value: Double) -> Double {
            let x = min(1, max(0, value)); return x * x * (3 - 2 * x)
        }
        let count = Int(sampleRate * duration)
        var samples: [Int16] = []
        samples.reserveCapacity(count)
        var random: UInt32 = 0x4B455957
        var previousNoise = 0.0
        let notes = [55.0, 65.406, 73.416, 61.735]
        for index in 0..<count {
            let time = Double(index) / sampleRate
            let gate = ease((time - 0.35) / 0.30) * (1 - ease((time - 7.2) / 0.70))
            let bassWeight = 1 - ease((time - 2.6) / 0.8)
            let middleWeight = ease((time - 2.3) / 0.6) * (1 - ease((time - 5.0) / 0.7))
            let highWeight = ease((time - 4.8) / 0.7)
            let age = time.truncatingRemainder(dividingBy: 0.5)
            let note = notes[Int(time / 0.5) % notes.count]
            let noteEnvelope = ease(age / 0.008) * exp(-age / 0.32)
            let bass = sin(2 * Double.pi * note * age) * noteEnvelope
            let kickPhase = 45 * age + 55 * 0.022 * (1 - exp(-age / 0.022))
            let kick = sin(2 * Double.pi * kickPhase) * ease(age / 0.003) * exp(-age / 0.085)
            let chord = (sin(2 * Double.pi * 330 * time) + sin(2 * Double.pi * 440 * time)
                         + sin(2 * Double.pi * 660 * time)) / 3
            let chordEnvelope = 0.38 + 0.62 * noteEnvelope
            random ^= random << 13; random ^= random >> 17; random ^= random << 5
            let noise = Double(random) / Double(UInt32.max) * 2 - 1
            let highNoise = (noise - previousNoise) * 0.5
            previousNoise = noise
            let hatAge = time.truncatingRemainder(dividingBy: 0.25)
            let hat = highNoise * ease(hatAge / 0.002) * exp(-hatAge / 0.045)
            let tone = (0.035 + bassWeight * 0.17) * bass + 0.065 * kick
                + (0.008 + middleWeight * 0.15) * chord * chordEnvelope
                + (0.008 + highWeight * 0.13) * hat
            samples.append(Int16(max(-32_767, min(32_767, (tone * gate * 32_767).rounded()))))
        }
        pcm = samples
        var analyzer = AudioSpectrumAnalyzer()
        var motion = AudioSpectrumMotion()
        var target = AudioSpectrum.silent
        var offset = 0
        var frames: [AudioSpectrum] = []
        for frame in 0...Int(duration * 60) {
            let available = min(count, Int(Double(frame) / 60 * sampleRate + 0.0001))
            while offset + 512 <= available {
                let block = samples[offset..<(offset + 512)].map { Float($0) / 32_768 }
                target = analyzer.process(block, sampleRate: sampleRate)
                offset += 512
            }
            frames.append(motion.advance(towards: target, elapsed: frame == 0 ? 0 : 1.0 / 60))
        }
        spectra = frames
    }

    func spectrum(at time: Double) -> AudioSpectrum {
        spectra[min(spectra.count - 1, max(0, Int(time * 60 + 0.000001)))]
    }

    func writeArtifacts(to directory: URL) throws {
        var wav = Data()
        func append<T: FixedWidthInteger>(_ value: T) {
            var littleEndian = value.littleEndian
            withUnsafeBytes(of: &littleEndian) { wav.append(contentsOf: $0) }
        }
        wav.append(contentsOf: "RIFF".utf8); append(UInt32(36 + pcm.count * 2))
        wav.append(contentsOf: "WAVEfmt ".utf8); append(UInt32(16)); append(UInt16(1)); append(UInt16(1))
        append(UInt32(sampleRate)); append(UInt32(sampleRate * 2)); append(UInt16(2)); append(UInt16(16))
        wav.append(contentsOf: "data".utf8); append(UInt32(pcm.count * 2))
        for sample in pcm { append(sample) }
        try wav.write(to: directory.appendingPathComponent("redesign-input.wav"))
        var csv = "time,low,mid,high,level,beat,contour_low,contour_mid,contour_high,contour_level,contour_beat\n"
        for (frame, spectrum) in spectra.enumerated() {
            let contour = spectrum.contour ?? .silent
            let values = [Double(frame) / 60, spectrum.low, spectrum.mid, spectrum.high, spectrum.level, spectrum.beat,
                          contour.low, contour.mid, contour.high, contour.level, contour.beat]
            csv += values.map { String(format: "%.7f", $0) }.joined(separator: ",") + "\n"
        }
        try csv.write(to: directory.appendingPathComponent("redesign-spectrum.csv"), atomically: true, encoding: .utf8)
        let keyCSV = "time,physical_key_code\n" + events.map { String(format: "%.3f,%d", $0.0, $0.1) }.joined(separator: "\n") + "\n"
        try keyCSV.write(to: directory.appendingPathComponent("redesign-keys.csv"), atomically: true, encoding: .utf8)
    }
}

@main @MainActor
enum RenderRhythmPreview {
    static func main() throws {
        let output = URL(fileURLWithPath: CommandLine.arguments[1], isDirectory: true)
        let includesMusic = CommandLine.arguments.contains("--music")
        let includesMusicOnlySheet = CommandLine.arguments.contains("--music-only-sheet")
            || CommandLine.arguments.contains("--music-only")
        let focusOnly = CommandLine.arguments.contains("--transport-focus-only")
        let includesTransportFocus = focusOnly || CommandLine.arguments.contains("--transport-focus")
        let followupOnly = CommandLine.arguments.contains("--transport-followup-only")
        let includesFollowupGIF = CommandLine.arguments.contains("--transport-followup-gif")
        let includesFollowup = followupOnly || includesFollowupGIF || CommandLine.arguments.contains("--transport-followup")
        let includesRedesignQA = CommandLine.arguments.contains("--redesign-qa")
        let styles: [RhythmVisualStyle]
        if let index = CommandLine.arguments.firstIndex(of: "--style") {
            guard CommandLine.arguments.count > index + 1,
                  let style = RhythmVisualStyle(rawValue: CommandLine.arguments[index + 1]) else {
                throw NSError(domain: "RhythmPreview", code: 3,
                              userInfo: [NSLocalizedDescriptionKey: "--style requires one of: \(RhythmVisualStyle.allCases.map(\.rawValue).joined(separator: ", "))"])
            }
            styles = [style]
        } else {
            styles = RhythmVisualStyle.allCases
        }
        try FileManager.default.createDirectory(at: output, withIntermediateDirectories: true)
        let hits: [(Double, UInt16)] = [(0.1, 0), (0.4, 1), (0.55, 2), (0.68, 3), (0.80, 5),
                                      (0.92, 4), (1.10, 49), (1.18, 0), (1.28, 37), (1.38, 40),
                                      (1.48, 38), (1.58, 2), (1.7, 0), (1.8, 1), (1.9, 3),
                                      (2.0, 36), (2.12, 4), (2.22, 5), (2.32, 38), (2.42, 40),
                                      (2.52, 0), (2.62, 1), (2.72, 49), (2.81, 2), (2.92, 3)]
        let fullRow: [UInt16] = [0, 1, 2, 3, 5, 4, 38, 40, 37, 18]
        let burstHits = hits + fullRow.enumerated().map { (6.1 + Double($0.offset) * 0.1, $0.element) }
            + [(7.08, 49), (7.12, 8), (7.19, 49), (7.24, 9)]
        func samples(style: RhythmVisualStyle) -> [(String, Double)] {
            switch style {
            case .energy:
                return [("Rest", 0), ("Building", 0.99), ("Full energy", 2.8),
                        ("Holding after typing", 3.75), ("Fading", 5.1), ("Settled", 9.5)]
            case .pulse:
                return [("Rest", 0), ("Small key", 0.73), ("Space attack", 1.15),
                        ("Space + next key", 1.22), ("Return attack", 2.05), ("Settled", 9.5)]
            case .burst:
                return [("First glyph", 0.25), ("Building the row", 1.06), ("Space fractures", 1.145),
                        ("Sparks + next key", 1.22), ("Return sweep", 2.08), ("Fades without Space", 5.45)]
            case .edgeGlow:
                return [("Before Space · 1.06 s", 1.06), ("Space +25 ms · center ignition", 1.125),
                        ("Space +75 ms · spreading outward", 1.175), ("Space +145 ms · next key layered", 1.245),
                        ("Space +380 ms · continued typing", 1.48), ("Afterglow · no keys since 2.92 s", 4.8)]
            }
        }
        func state(at time: Double, style: RhythmVisualStyle) -> RhythmDynamics {
            var state = RhythmDynamics()
            for (instant, code) in (style == .burst ? burstHits : hits) where instant <= time {
                state.receiveKey(code, at: instant, tracksKeyQueue: style == .burst)
            }
            if let last = state.lastHit, time - last > RhythmDynamics.settleDelay { state.reset() }
            return state
        }
        // These are deterministic envelope fixtures, not a recording or a
        // measurement of the system-audio capture path. Each band varies
        // continuously, with a short attack and a longer musical release.
        func musicSpectrum(at time: Double) -> AudioSpectrum {
            func smooth(_ x: Double) -> Double {
                let p = min(1, max(0, x))
                return p * p * (3 - 2 * p)
            }
            func beats(period: Double, offset: Double, attack: Double, release: Double) -> Double {
                guard time >= offset else { return 0 }
                let peakTime = log(release / attack) / (1 / attack - 1 / release)
                let normalization = exp(-peakTime / release) - exp(-peakTime / attack)
                var sum = 0.0
                for beat in 0...Int((time - offset) / period) {
                    let age = time - offset - Double(beat) * period
                    sum += (exp(-age / release) - exp(-age / attack)) / normalization
                }
                return min(1, max(0, sum))
            }
            let quietPhrase = 1 - 0.73 * smooth((time - 3.2) / 0.45) * (1 - smooth((time - 5.8) / 0.45))
            let gate = smooth((time - 0.08) / 0.20) * (1 - smooth((time - 7.6) / 0.8)) * quietPhrase
            let kick = beats(period: 0.50, offset: 0.10, attack: 0.018, release: 0.19)
            let beat = 0.92 * beats(period: 0.50, offset: 0.10, attack: 0.010, release: 0.13)
            let low = 0.14 + 0.72 * kick
            let mid = 0.30 + 0.15 * sin(time * 0.92) + 0.13 * (1 + sin(time * 3.1)) / 2
            let high = 0.08 + 0.52 * beats(period: 0.25, offset: 0.22, attack: 0.008, release: 0.065)
            return AudioSpectrum(low: low, mid: mid, high: high, level: low * 0.55 + mid * 0.30 + high * 0.15, beat: beat)
                .scaled(by: gate)
        }
        // Replay the production 60 Hz presentation state up to each requested
        // instant. This keeps arbitrary contact-sheet times deterministic while
        // including both immediate light and the independently eased contour.
        func presentedMusicSpectrum(at time: Double) -> AudioSpectrum {
            guard time > 0 else { return .silent }
            var motion = AudioSpectrumMotion()
            let frameCount = Int(floor(time * 60))
            if frameCount > 0 {
                for frame in 1...frameCount {
                    _ = motion.advance(towards: musicSpectrum(at: Double(frame) / 60), elapsed: 1.0 / 60)
                }
            }
            let remaining = time - Double(frameCount) / 60
            if remaining > 0.000001 {
                _ = motion.advance(towards: musicSpectrum(at: time), elapsed: remaining)
            }
            return motion.value
        }
        func artwork(time: Double, style: RhythmVisualStyle = .energy, musicOnly: Bool = false,
                     spectrumOverride: AudioSpectrum? = nil) -> some View {
            let spectrum = spectrumOverride ?? (style == .edgeGlow && (includesMusic || musicOnly) ? presentedMusicSpectrum(at: time) : .silent)
            let keyboard = musicOnly ? RhythmDynamics() : state(at: time, style: style)
            return Canvas { context, size in
                RhythmPainter.draw(context: &context, size: size, dynamics: keyboard,
                                   time: time, intensity: 1, reducedMotion: false, style: style, spectrum: spectrum)
            }.frame(width: style == .edgeGlow ? 760 : 340, height: style == .edgeGlow ? 140 : 224)
        }
        func renderedImage<V: View>(_ view: V, scale: Double = 2) throws -> CGImage {
            let renderer = ImageRenderer(content: view)
            renderer.scale = scale
            guard let cgImage = renderer.cgImage else { throw NSError(domain: "RhythmPreview", code: 1) }
            return cgImage
        }
        func save<V: View>(_ view: V, name: String, scale: Double = 2) throws {
            let cgImage = try renderedImage(view, scale: scale)
            let bitmap = NSBitmapImageRep(cgImage: cgImage)
            guard let png = bitmap.representation(using: .png, properties: [:]) else { throw NSError(domain: "RhythmPreview", code: 2) }
            try png.write(to: output.appendingPathComponent(name))
        }
        func saveAnimation<V: View>(name: String, framePrefix: String, frameCount: Int,
                                    frameView: (Int) -> V) throws {
            let gifURL = output.appendingPathComponent(name)
            guard let gif = CGImageDestinationCreateWithURL(gifURL as CFURL, UTType.gif.identifier as CFString, frameCount, nil) else {
                throw NSError(domain: "RhythmPreview", code: 4)
            }
            CGImageDestinationSetProperties(gif, [kCGImagePropertyGIFDictionary as String:
                [kCGImagePropertyGIFLoopCount as String: 0]] as CFDictionary)
            for frame in 0..<frameCount {
                let image = try renderedImage(frameView(frame), scale: 1)
                let duration = frame % 3 == 2 ? 0.04 : 0.03
                CGImageDestinationAddImage(gif, image, [kCGImagePropertyGIFDictionary as String:
                    [kCGImagePropertyGIFDelayTime as String: duration]] as CFDictionary)
                let bitmap = NSBitmapImageRep(cgImage: image)
                guard let png = bitmap.representation(using: .png, properties: [:]) else { throw NSError(domain: "RhythmPreview", code: 2) }
                try png.write(to: output.appendingPathComponent(String(format: "\(framePrefix)-%03d.png", frame)))
            }
            guard CGImageDestinationFinalize(gif) else { throw NSError(domain: "RhythmPreview", code: 5) }
        }
        let musicSamples: [(String, Double)] = [
            ("Beat arrives · light responds", 0.625),
            ("Contour follows · fixed side anchors", 0.73),
            ("Between beats · calm broad glow", 1.04),
            ("Soft phrase · gentle side breathing", 4.635),
            ("Strong phrase · rounded low waves", 6.73),
            ("Music stopped · no keyboard input", 9.5)
        ]
        // Equal overall level in the first three fixtures exposes spectral
        // differences in the production renderer, not just loudness changes.
        let musicProfiles: [(name: String, title: String, spectrum: AudioSpectrum)] = [
            ("bass-heavy", "Bass-heavy · broad left wave",
             AudioSpectrum(low: 0.86, mid: 0.22, high: 0.12, level: 0.72, beat: 0.10)),
            ("treble-heavy", "Treble-heavy · layered right wave",
             AudioSpectrum(low: 0.16, mid: 0.57, high: 0.87, level: 0.72, beat: 0.10)),
            ("beat", "Strong beat · colored contour, fixed anchors",
             AudioSpectrum(low: 0.80, mid: 0.58, high: 0.43, level: 0.72, beat: 0.94)),
            ("quiet", "Quiet phrase · restrained light",
             AudioSpectrum(low: 0.10, mid: 0.12, high: 0.08, level: 0.12, beat: 0.015))
        ]
        func musicProfileSheet() -> some View { VStack(spacing: 0) {
            ForEach(0..<2) { row in
                HStack(spacing: 0) {
                    ForEach(0..<2) { column in
                        let sample = musicProfiles[row * 2 + column]
                        VStack(spacing: 0) {
                            artwork(time: 1, style: .edgeGlow, musicOnly: true, spectrumOverride: sample.spectrum)
                            Text(sample.title).font(.system(size: 12, weight: .medium))
                                .foregroundStyle(.white.opacity(0.6)).padding(.bottom, 18)
                        }
                    }
                }
            }
        }.background(Color(white: 0.065)) }
        // Holding all bands constant isolates the vertical onset response from
        // spectral changes. These fixtures expose an alpha-only beat regression.
        let musicBeatStages: [(String, Double)] = [
            ("Fixed bands · between beats", 0),
            ("Fixed bands · attack", 0.25),
            ("Fixed bands · peak", 1),
            ("Fixed bands · settling", 0.35)
        ]
        func musicBeatSheet() -> some View { VStack(spacing: 0) {
            ForEach(0..<2) { row in
                HStack(spacing: 0) {
                    ForEach(0..<2) { column in
                        let sample = musicBeatStages[row * 2 + column]
                        VStack(spacing: 0) {
                            artwork(time: 1, style: .edgeGlow, musicOnly: true,
                                    spectrumOverride: AudioSpectrum(low: 0.70, mid: 0.65, high: 0.55,
                                                                    level: 0.75, beat: sample.1))
                            Text(sample.0).font(.system(size: 12, weight: .medium))
                                .foregroundStyle(.white.opacity(0.6)).padding(.bottom, 18)
                        }
                    }
                }
            }
        }.background(Color(white: 0.065)) }
        func sheet(style: RhythmVisualStyle, musicOnly: Bool = false) -> some View { VStack(spacing: 0) {
            ForEach(0..<2) { row in
                HStack(spacing: 0) {
                    ForEach(0..<3) { column in
                        let sample = (musicOnly ? musicSamples : samples(style: style))[row * 3 + column]
                        VStack(spacing: 0) {
                            artwork(time: sample.1, style: style, musicOnly: musicOnly)
                            Text(sample.0 + (includesMusic && style == .edgeGlow && !musicOnly ? " · synthetic music + keys" : "")).font(.system(size: 12, weight: .medium))
                                .foregroundStyle(.white.opacity(0.6)).padding(.bottom, 18)
                        }
                    }
                }
            }
        }.background(Color(white: 0.065)) }
        // Every keyboard comparison receives the exact same presented spectrum
        // and clock time. Events are physical keys, ordered as real typing:
        // small keys charge an accent, Space follows, then a new key joins it.
        let chargeHits: [(Double, UInt16)] = [(1.45, 0), (1.55, 1), (1.65, 2), (1.75, 3), (1.85, 5)]
        let spaceHits = chargeHits + [(2.0, UInt16(49))]
        let followingHits = spaceHits + [(2.08, UInt16(37))]
        let focusHits: [(Double, UInt16)] = [(0.65, 0), (1.08, 37)] + followingHits
            + [(2.18, 0), (2.48, 36), (2.58, 4)]
        func focusState(at time: Double, events: [(Double, UInt16)]) -> RhythmDynamics {
            var keyboard = RhythmDynamics()
            for (instant, code) in events where instant <= time { keyboard.receiveKey(code, at: instant) }
            if let last = keyboard.lastHit, time - last > RhythmDynamics.settleDelay { keyboard.reset() }
            return keyboard
        }
        func focusArtwork(time: Double, spectrum: AudioSpectrum, events: [(Double, UInt16)]) -> some View {
            let keyboard = focusState(at: time, events: events)
            return Canvas { context, size in
                RhythmPainter.draw(context: &context, size: size, dynamics: keyboard,
                                   time: time, intensity: 1, reducedMotion: false, style: .edgeGlow, spectrum: spectrum)
            }.frame(width: 760, height: 140)
        }
        let focusTime = 2.12
        let focusSpectrum = presentedMusicSpectrum(at: focusTime)
        let focusCases: [(String, [(Double, UInt16)])] = [
            ("Same audio · no keys", []),
            ("Same audio · local A key +80 ms", [(2.04, 0)]),
            ("Same audio · charged Space +120 ms", spaceHits),
            ("Same audio · Space, then L +40 ms", followingHits)
        ]
        func transportFocusSheet() -> some View { VStack(spacing: 0) {
            ForEach(0..<2) { row in
                HStack(spacing: 0) {
                    ForEach(0..<2) { column in
                        let sample = focusCases[row * 2 + column]
                        VStack(spacing: 0) {
                            focusArtwork(time: focusTime, spectrum: focusSpectrum, events: sample.1)
                            Text(sample.0).font(.system(size: 12, weight: .medium))
                                .foregroundStyle(.white.opacity(0.6)).padding(.bottom, 18)
                        }
                    }
                }
            }
        }.background(Color(white: 0.065)) }
        let transportTimes = [2.025, 2.09, 2.18, 2.35]
        func transportSequenceSheet() -> some View { VStack(spacing: 0) {
            ForEach(0..<2) { row in
                HStack(spacing: 0) {
                    ForEach(0..<2) { column in
                        let time = transportTimes[row * 2 + column]
                        VStack(spacing: 0) {
                            focusArtwork(time: time, spectrum: focusSpectrum, events: spaceHits)
                            Text(String(format: "Fixed audio · Space +%.0f ms", (time - 2) * 1_000))
                                .font(.system(size: 12, weight: .medium)).foregroundStyle(.white.opacity(0.6)).padding(.bottom, 18)
                        }
                    }
                }
            }
        }.background(Color(white: 0.065)) }
        let focusBands: [(String, AudioSpectrum)] = [
            ("Bass · level 0.72 / beat 0.30", AudioSpectrum(low: 0.86, mid: 0.22, high: 0.12, level: 0.72, beat: 0.30)),
            ("Mids · level 0.72 / beat 0.30", AudioSpectrum(low: 0.20, mid: 0.86, high: 0.26, level: 0.72, beat: 0.30)),
            ("Treble · level 0.72 / beat 0.30", AudioSpectrum(low: 0.14, mid: 0.30, high: 0.86, level: 0.72, beat: 0.30))
        ]
        func settledSpectrum(_ target: AudioSpectrum) -> AudioSpectrum {
            var motion = AudioSpectrumMotion()
            for _ in 0..<180 { _ = motion.advance(towards: target, elapsed: 1.0 / 60) }
            return motion.value
        }
        func spectrumFocusSheet() -> some View { HStack(spacing: 0) {
            ForEach(0..<focusBands.count, id: \.self) { index in
                let sample = focusBands[index]
                VStack(spacing: 0) {
                    focusArtwork(time: focusTime, spectrum: settledSpectrum(sample.1), events: [])
                    Text(sample.0).font(.system(size: 12, weight: .medium))
                        .foregroundStyle(.white.opacity(0.6)).padding(.bottom, 18)
                }
            }
        }.background(Color(white: 0.065)) }
        // Both columns share an immutable presented spectrum, the identical
        // charging sequence and the same clock. Only the L at Space +80 ms
        // differs; the first sample deliberately precedes that next key.
        let followupTimes = [2.04, 2.12, 2.28, 2.50]
        func followupPair(time: Double) -> some View { HStack(spacing: 0) {
            ForEach(0..<2) { column in
                VStack(spacing: 0) {
                    focusArtwork(time: time, spectrum: focusSpectrum,
                                 events: column == 0 ? spaceHits : followingHits)
                    Text(String(format: "%@ · Space %+.0f ms", column == 0 ? "Space alone" : "Space + L at 80 ms", (time - 2) * 1_000))
                        .font(.system(size: 12, weight: .medium)).foregroundStyle(.white.opacity(0.6)).padding(.bottom, 18)
                }
            }
        }.background(Color(white: 0.065)) }
        func followupSheet() -> some View { VStack(spacing: 0) {
            ForEach(0..<followupTimes.count, id: \.self) { index in
                followupPair(time: followupTimes[index])
            }
        } }
        if includesFollowup {
            try save(followupSheet(), name: "edgeGlow-space-followup-focus.png")
            for (index, time) in followupTimes.enumerated() {
                try save(focusArtwork(time: time, spectrum: focusSpectrum, events: spaceHits),
                         name: "edgeGlow-followup-space-\(index).png", scale: 1)
                try save(focusArtwork(time: time, spectrum: focusSpectrum, events: followingHits),
                         name: "edgeGlow-followup-next-key-\(index).png", scale: 1)
            }
            if includesFollowupGIF {
                try saveAnimation(name: "edgeGlow-space-followup-fixed-spectrum.gif",
                                  framePrefix: "edgeGlow-followup-frame", frameCount: 90) { frame in
                    followupPair(time: 1.80 + Double(frame) / 30)
                }
            }
            print("Rendered matched-time, fixed-spectrum Space / following-key comparisons to \(output.path)")
        }
        if includesTransportFocus {
            try save(transportFocusSheet(), name: "edgeGlow-transport-focus.png")
            try save(transportSequenceSheet(), name: "edgeGlow-transport-sequence.png")
            try save(spectrumFocusSheet(), name: "edgeGlow-spectrum-focus.png")
            // Individual transparent PNGs allow geometric and image comparisons
            // without measuring labels or inferring motion from one screenshot.
            for (index, sample) in focusCases.enumerated() {
                try save(focusArtwork(time: focusTime, spectrum: focusSpectrum, events: sample.1),
                         name: "edgeGlow-transport-case-\(index).png", scale: 1)
            }
            for (index, time) in transportTimes.enumerated() {
                try save(focusArtwork(time: time, spectrum: focusSpectrum, events: spaceHits),
                         name: "edgeGlow-transport-step-\(index).png", scale: 1)
            }
            try saveAnimation(name: "edgeGlow-transport-demo.gif", framePrefix: "edgeGlow-transport-frame", frameCount: 285) { frame in
                let time = Double(frame) / 30
                return focusArtwork(time: time, spectrum: presentedMusicSpectrum(at: time), events: focusHits)
                    .background(Color(white: 0.065))
            }
            print("Rendered controlled transport sheets and 9.5-second production GIF to \(output.path)")
        }
        if includesRedesignQA {
            let fixture = PCMPreviewFixture()
            try fixture.writeArtifacts(to: output)
            func pcmArtwork(time: Double, style: RhythmVisualStyle, musicOnly: Bool = false) -> some View {
                var keyboard = RhythmDynamics()
                if !musicOnly {
                    for (instant, code) in fixture.events where instant <= time {
                        keyboard.receiveKey(code, at: instant, tracksKeyQueue: style == .burst)
                    }
                    if let last = keyboard.lastHit, time - last > RhythmDynamics.settleDelay { keyboard.reset() }
                }
                let spectrum = style == .edgeGlow ? fixture.spectrum(at: time) : .silent
                return Canvas { context, size in
                    RhythmPainter.draw(context: &context, size: size, dynamics: keyboard,
                                       time: time, intensity: 1, reducedMotion: false, style: style, spectrum: spectrum)
                }.frame(width: style == .edgeGlow ? 760 : 340, height: style == .edgeGlow ? 140 : 224)
            }
            func pcmSamples(style: RhythmVisualStyle) -> [(String, Double)] {
                switch style {
                case .edgeGlow:
                    return [("PCM · bass / typing", 1.80), ("PCM · Space +40 ms", 1.94),
                            ("PCM · next key +40 ms", 2.02), ("PCM · mids / second Space", 3.66),
                            ("PCM · treble / afterglow", 5.70), ("PCM · silence / settled", 10.4)]
                case .energy:
                    return [("Rest", 0), ("Typing builds", 1.70), ("Space", 1.94),
                            ("Continued typing", 3.74), ("Afterglow", 5.5), ("Settled", 10.4)]
                case .pulse:
                    return [("Rest", 0), ("Small key +30 ms", 1.68), ("Space +40 ms", 1.94),
                            ("Space + following key", 2.02), ("Return +40 ms", 2.72), ("Settled", 10.4)]
                case .burst:
                    return [("First keys", 1.25), ("Charged row", 1.82), ("Space +40 ms", 1.94),
                            ("Following key", 2.02), ("Return +40 ms", 2.72), ("Idle fade", 6.8)]
                }
            }
            func pcmSheet(style: RhythmVisualStyle, musicOnly: Bool = false) -> some View { VStack(spacing: 0) {
                ForEach(0..<2) { row in
                    HStack(spacing: 0) {
                        ForEach(0..<3) { column in
                            let sample = pcmSamples(style: style)[row * 3 + column]
                            VStack(spacing: 0) {
                                pcmArtwork(time: sample.1, style: style, musicOnly: musicOnly)
                                Text(sample.0 + (musicOnly ? " · audio only" : ""))
                                    .font(.system(size: 12, weight: .medium)).foregroundStyle(.white.opacity(0.6)).padding(.bottom, 18)
                            }
                        }
                    }
                }
            }.background(Color(white: 0.065)) }
            for style in RhythmVisualStyle.allCases {
                try save(pcmSheet(style: style), name: "redesign-\(style.rawValue)-contact-sheet.png")
                try save(pcmArtwork(time: 1.94, style: style).background(Color(white: 0.97)),
                         name: "redesign-\(style.rawValue)-light-background.png")
                for (index, sample) in pcmSamples(style: style).enumerated() {
                    try save(pcmArtwork(time: sample.1, style: style),
                             name: "redesign-\(style.rawValue)-sample-\(index).png", scale: 1)
                }
            }
            try save(pcmSheet(style: .edgeGlow, musicOnly: true), name: "redesign-edgeGlow-music-only-contact-sheet.png")
            for musicOnly in [false, true] {
                let name = musicOnly ? "music-only" : "mixed"
                try saveAnimation(name: "redesign-edgeGlow-\(name).gif", framePrefix: "redesign-edgeGlow-\(name)-frame",
                                  frameCount: Int(fixture.duration * 30)) { frame in
                    pcmArtwork(time: Double(frame) / 30, style: .edgeGlow, musicOnly: musicOnly)
                        .background(Color(white: 0.065))
                }
            }
            print("Rendered identical PCM through production analysis/presentation, all-style keyframes and 10.5-second GIFs to \(output.path)")
        }
        let regularStyles = focusOnly || followupOnly || includesRedesignQA ? [] : styles
        for style in regularStyles {
            try save(sheet(style: style), name: "\(style.rawValue)-contact-sheet.png")
            try save(artwork(time: 1.22, style: style), name: "\(style.rawValue)-transparent.png")
            try save(artwork(time: 1.22, style: style).background(Color(white: 0.97)), name: "\(style.rawValue)-light-background.png")
            for frame in 0..<285 {
                try save(artwork(time: Double(frame) / 30, style: style).background(Color(white: 0.065)),
                         name: String(format: "\(style.rawValue)-frame-%03d.png", frame), scale: 1)
            }
        }
        if includesMusicOnlySheet {
            try save(sheet(style: .edgeGlow, musicOnly: true), name: "edgeGlow-music-only-contact-sheet.png")
            try save(musicProfileSheet(), name: "edgeGlow-music-profile-sheet.png")
            try save(musicBeatSheet(), name: "edgeGlow-music-beat-height-sheet.png")
            for sample in musicProfiles {
                let view = artwork(time: 1, style: .edgeGlow, musicOnly: true, spectrumOverride: sample.spectrum)
                try save(view.background(Color(white: 0.065)), name: "edgeGlow-music-\(sample.name).png")
                try save(view.background(Color(white: 0.97)), name: "edgeGlow-music-\(sample.name)-light.png")
            }
        }
        if !regularStyles.isEmpty {
            print("Rendered \(regularStyles.map(\.rawValue).joined(separator: ", ")) and 285 frames each to \(output.path)\(includesMusic ? " (edgeGlow: synthetic music + keyboard)" : "")")
        }
    }
}
