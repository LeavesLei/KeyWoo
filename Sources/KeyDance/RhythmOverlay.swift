import AppKit
import SwiftUI
import Combine

/// A desktop companion which never becomes the keyboard's destination.
@MainActor
final class RhythmOverlayController: NSObject, NSWindowDelegate {
    private let feedback: RhythmFeedbackModel
    private let defaults: UserDefaults
    private let onClose: () -> Void
    private var panel: NSPanel?
    private var clickThrough = false
    private var visualStyle: RhythmVisualStyle
    private var normalFrame: NSRect?
    private var applyingGeometry = false
    private var screenObserver: NSObjectProtocol?
    private var inputObservation: AnyCancellable?
    private var lastRoutedHit: TimeInterval?
    private let size = NSSize(width: 340, height: 224)
    private let edgeHeight: CGFloat = 144
    private let positionKey = "rhythmOverlayPosition"
    // Embedders and native integration tests can supply a target rectangle and
    // a real panel factory. Normal desktop presentation uses the live screens.
    private let screenFrame: (() -> NSRect)?
    private let makePanel: ((NSRect) -> NSPanel)?

    init(feedback: RhythmFeedbackModel, defaults: UserDefaults,
         screenFrame: (() -> NSRect)? = nil, makePanel: ((NSRect) -> NSPanel)? = nil,
         onClose: @escaping () -> Void) {
        self.screenFrame = screenFrame
        self.makePanel = makePanel
        self.feedback = feedback
        self.defaults = defaults
        self.onClose = onClose
        visualStyle = feedback.visualStyle
        super.init()
        inputObservation = feedback.$dynamics.sink { [weak self] state in
            guard let self, let hit = state.lastHit, hit != self.lastRoutedHit else { return }
            self.lastRoutedHit = hit
            if self.visualStyle == .edgeGlow, self.panel?.isVisible == true { self.positionAtScreenBottom() }
        }
    }

    func show() {
        if panel == nil { createPanel() }
        guard let panel else { return }
        if visualStyle == .edgeGlow { positionAtScreenBottom() }
        else { constrainToScreen(panel) }
        panel.orderFrontRegardless()
    }

    func hide() {
        panel?.orderOut(nil)
        feedback.reset()
        lastRoutedHit = nil
    }

    /// Geometry belongs to the controller, separate from the shared renderer.
    func setVisualStyle(_ style: RhythmVisualStyle) {
        guard style != visualStyle else { return }
        let wasEdge = visualStyle == .edgeGlow
        if !wasEdge, let panel { normalFrame = panel.frame }
        visualStyle = style
        guard let panel else { return }
        // Ordinary style changes redraw through feedback; only entering or
        // leaving the screen-edge mode requires native content/geometry changes.
        guard wasEdge || style == .edgeGlow else { return }
        if style == .edgeGlow {
            panel.ignoresMouseEvents = true
            panel.acceptsMouseMovedEvents = false
        }
        applyingGeometry = true
        if style == .edgeGlow {
            positionAtScreenBottom()
        } else {
            let restored = normalFrame ?? NSRect(origin: defaultOrigin(), size: size)
            panel.setFrame(NSRect(origin: restored.origin, size: size), display: true)
            constrainToScreen(panel)
        }
        applyingGeometry = false
        panel.ignoresMouseEvents = style == .edgeGlow || clickThrough
        panel.acceptsMouseMovedEvents = style != .edgeGlow
        installContent()
        if style != .edgeGlow { normalFrame = panel.frame; savePosition(panel) }
    }

    func setClickThrough(_ value: Bool) {
        clickThrough = value
        panel?.ignoresMouseEvents = visualStyle == .edgeGlow || value
        if visualStyle != .edgeGlow { installContent() }
    }

    func resetPosition() {
        defaults.removeObject(forKey: positionKey)
        let restored = NSRect(origin: defaultOrigin(), size: size)
        normalFrame = restored
        guard let panel else { return }
        if visualStyle == .edgeGlow { positionAtScreenBottom() }
        else { panel.setFrame(restored, display: true); savePosition(panel) }
    }

    private func createPanel() {
        let frame = NSRect(origin: defaultOrigin(), size: size)
        let panel = makePanel?(frame) ?? RhythmPanel(contentRect: frame,
                                styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = false
        panel.level = .floating
        panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary]
        panel.hidesOnDeactivate = false
        panel.isReleasedWhenClosed = false
        panel.isMovableByWindowBackground = false
        panel.acceptsMouseMovedEvents = visualStyle != .edgeGlow
        panel.ignoresMouseEvents = visualStyle == .edgeGlow || clickThrough
        panel.animationBehavior = .none
        panel.title = L("律动悬浮窗")
        panel.delegate = self
        self.panel = panel
        if let position = defaults.array(forKey: positionKey) as? [Double], position.count == 2,
           position.allSatisfy(\.isFinite) {
            applyingGeometry = true
            panel.setFrameOrigin(NSPoint(x: position[0], y: position[1]))
            applyingGeometry = false
        }
        normalFrame = panel.frame
        if visualStyle == .edgeGlow { positionAtScreenBottom() }
        installContent()
        screenObserver = NotificationCenter.default.addObserver(
            forName: NSApplication.didChangeScreenParametersNotification, object: nil, queue: .main
        ) { [weak self] _ in
            MainActor.assumeIsolated {
                guard let self, let panel = self.panel else { return }
                if self.visualStyle == .edgeGlow { self.positionAtScreenBottom() }
                else { self.constrainToScreen(panel) }
            }
        }
    }

    private func installContent() {
        guard let panel else { return }
        if visualStyle == .edgeGlow {
            // No interaction wrapper: no 0.004-alpha hit backing, tracking area,
            // close button, or hover chrome spans the user's desktop.
            let host = NSHostingView(rootView: RhythmOverlayView(feedback: feedback))
            host.frame = NSRect(origin: .zero, size: panel.frame.size)
            host.autoresizingMask = [.width, .height]
            panel.contentView = host
        } else {
            panel.contentView = RhythmInteractionView(
                feedback: feedback, clickThrough: clickThrough, onClose: { [weak self] in self?.onClose() })
        }
    }

    private func positionAtScreenBottom() {
        guard let panel else { return }
        let pointer = NSEvent.mouseLocation
        let screen = NSScreen.screens.first { $0.frame.contains(pointer) }
            ?? NSApplication.shared.keyWindow?.screen ?? NSScreen.main ?? NSScreen.screens.first
        guard let screenBounds = screenFrame?() ?? screen?.frame else { return }
        // The physical frame includes the Dock region; visibleFrame would float
        // the glow above it. Keep the normal floating level and click-through.
        let frame = NSRect(x: screenBounds.minX, y: screenBounds.minY,
                           width: screenBounds.width, height: min(edgeHeight, screenBounds.height))
        guard panel.frame != frame else { return }
        let wasApplying = applyingGeometry
        applyingGeometry = true
        panel.setFrame(frame, display: true)
        applyingGeometry = wasApplying
    }

    private func defaultOrigin() -> NSPoint {
        let screen = screenFrame?() ?? NSScreen.main?.visibleFrame ?? NSRect(x: 0, y: 0, width: 1280, height: 800)
        return NSPoint(x: screen.maxX - size.width - 24, y: screen.minY + 24)
    }

    private func constrainToScreen(_ panel: NSPanel) {
        let screens = screenFrame.map { [$0()] } ?? NSScreen.screens.map(\.visibleFrame)
        let screen = screens.max { a, b in
            let ia = a.intersection(panel.frame), ib = b.intersection(panel.frame)
            return max(0, ia.width) * max(0, ia.height) < max(0, ib.width) * max(0, ib.height)
        } ?? NSScreen.main?.visibleFrame
        guard let screen else { return }
        let origin = NSPoint(x: min(max(panel.frame.minX, screen.minX), max(screen.minX, screen.maxX - size.width)),
                             y: min(max(panel.frame.minY, screen.minY), max(screen.minY, screen.maxY - size.height)))
        if origin != panel.frame.origin { panel.setFrameOrigin(origin) }
    }

    private func savePosition(_ panel: NSWindow) {
        guard visualStyle != .edgeGlow, !applyingGeometry else { return }
        defaults.set([panel.frame.origin.x, panel.frame.origin.y], forKey: positionKey)
    }

    func windowDidMove(_ notification: Notification) {
        guard let panel, visualStyle != .edgeGlow, !applyingGeometry else { return }
        normalFrame = panel.frame
        savePosition(panel)
    }

    deinit {
        if let screenObserver { NotificationCenter.default.removeObserver(screenObserver) }
    }
}

private final class RhythmPanel: NSPanel {
    override var canBecomeKey: Bool { false }
    override var canBecomeMain: Bool { false }
}

/// AppKit owns the entire hit surface. SwiftUI is only a renderer here: neither
/// hosting-view event routing nor key-window hover behavior can intercept drags.
private final class RhythmInteractionView: NSView {
    private let hosting: NSHostingView<RhythmOverlayView>
    private let controls = RhythmControlBar()
    private let label = NSTextField(labelWithString: "")
    private let closeButton = RhythmCloseButton()
    private let clickThrough: Bool
    private let onClose: () -> Void
    private var tracking: NSTrackingArea?
    private var languageObservation: AnyCancellable?

    init(feedback: RhythmFeedbackModel, clickThrough: Bool, onClose: @escaping () -> Void) {
        hosting = NSHostingView(rootView: RhythmOverlayView(feedback: feedback))
        self.clickThrough = clickThrough
        self.onClose = onClose
        super.init(frame: NSRect(x: 0, y: 0, width: 340, height: 224))
        autoresizingMask = [.width, .height]
        wantsLayer = true
        // A virtually clear backing gives WindowServer a continuous hit region,
        // including the gaps between the translucent filaments.
        layer?.backgroundColor = NSColor.black.withAlphaComponent(0.004).cgColor
        hosting.frame = bounds
        hosting.autoresizingMask = [.width, .height]
        addSubview(hosting)

        controls.isHidden = true
        addSubview(controls)
        let hand = NSImageView()
        hand.image = NSImage(systemSymbolName: "hand.draw", accessibilityDescription: nil)
        hand.contentTintColor = NSColor.white.withAlphaComponent(0.86)
        hand.frame = NSRect(x: 10, y: 7, width: 14, height: 14)
        controls.addSubview(hand)

        label.font = .systemFont(ofSize: 10, weight: .medium)
        label.textColor = NSColor.white.withAlphaComponent(0.86)
        label.isSelectable = false
        label.setAccessibilityElement(false)
        controls.addSubview(label)

        closeButton.bezelStyle = .inline
        closeButton.isBordered = false
        closeButton.image = NSImage(systemSymbolName: "xmark", accessibilityDescription: nil)
        closeButton.imageScaling = .scaleProportionallyDown
        closeButton.contentTintColor = NSColor.white.withAlphaComponent(0.9)
        closeButton.target = self
        closeButton.action = #selector(closeOverlay)
        closeButton.setAccessibilityIdentifier("rhythm-overlay-close")
        controls.addSubview(closeButton)
        updateLabels()
        languageObservation = feedback.objectWillChange.sink { [weak self] _ in
            self?.updateLabels()
        }
        setAccessibilityLabel(L("律动悬浮窗"))
    }

    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }
    override var isOpaque: Bool { false }
    override var acceptsFirstResponder: Bool { false }
    override var mouseDownCanMoveWindow: Bool { false }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }

    override func hitTest(_ point: NSPoint) -> NSView? {
        let local = convert(point, from: superview)
        guard !clickThrough, !isHidden, bounds.contains(local) else { return nil }
        if !controls.isHidden {
            let inControls = controls.convert(local, from: self)
            if closeButton.frame.contains(inControls) { return closeButton }
        }
        return self
    }

    override func layout() {
        super.layout()
        placeControls()
    }

    private func updateLabels() {
        let text = L("拖动以移动")
        guard label.stringValue != text else { return }
        label.stringValue = text
        label.sizeToFit()
        label.frame.origin = NSPoint(x: 30, y: 7)
        closeButton.toolTip = L("关闭律动悬浮窗")
        closeButton.setAccessibilityLabel(L("关闭律动悬浮窗"))
        setAccessibilityLabel(L("律动悬浮窗"))
        placeControls()
    }

    private func placeControls() {
        let width = max(128, label.frame.width + 66)
        controls.frame = NSRect(x: (bounds.width - width) / 2, y: 9, width: width, height: 28)
        closeButton.frame = NSRect(x: width - 29, y: 3, width: 23, height: 22)
        controls.needsDisplay = true
    }

    override func viewDidMoveToWindow() {
        super.viewDidMoveToWindow()
        updateTrackingAreas()
    }

    override func updateTrackingAreas() {
        super.updateTrackingAreas()
        if let tracking { removeTrackingArea(tracking) }
        let area = NSTrackingArea(rect: .zero,
                                  options: [.activeAlways, .inVisibleRect, .mouseEnteredAndExited, .mouseMoved, .cursorUpdate],
                                  owner: self, userInfo: nil)
        tracking = area
        addTrackingArea(area)
    }

    override func resetCursorRects() {
        super.resetCursorRects()
        if !clickThrough { addCursorRect(bounds, cursor: .openHand) }
    }

    override func cursorUpdate(with event: NSEvent) { NSCursor.openHand.set() }
    override func mouseEntered(with event: NSEvent) { controls.isHidden = clickThrough }
    override func mouseExited(with event: NSEvent) { controls.isHidden = true }
    override func mouseMoved(with event: NSEvent) { controls.isHidden = clickThrough }

    override func mouseDown(with event: NSEvent) {
        guard !clickThrough, let window else { return }
        controls.isHidden = false
        NSCursor.closedHand.set()
        window.performDrag(with: event)
        let location = convert(window.mouseLocationOutsideOfEventStream, from: nil)
        controls.isHidden = !bounds.contains(location)
        NSCursor.openHand.set()
    }

    @objc private func closeOverlay() { onClose() }
}

private final class RhythmCloseButton: NSButton {
    override var acceptsFirstResponder: Bool { false }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
}

private final class RhythmControlBar: NSView {
    override func draw(_ dirtyRect: NSRect) {
        let capsule = NSBezierPath(roundedRect: bounds.insetBy(dx: 0.5, dy: 0.5), xRadius: 14, yRadius: 14)
        NSColor.black.withAlphaComponent(0.62).setFill()
        capsule.fill()
        NSColor.white.withAlphaComponent(0.16).setStroke()
        capsule.lineWidth = 0.5
        capsule.stroke()
        let separator = NSBezierPath()
        separator.move(to: NSPoint(x: bounds.width - 33, y: 8))
        separator.line(to: NSPoint(x: bounds.width - 33, y: 20))
        NSColor.white.withAlphaComponent(0.2).setStroke()
        separator.lineWidth = 0.5
        separator.stroke()
    }
}

private struct RhythmOverlayView: View {
    @ObservedObject var feedback: RhythmFeedbackModel
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        TimelineView(.animation(minimumInterval: 1.0 / 60,
                                paused: !feedback.isAnimating
                                    && max(feedback.musicSpectrum.level, feedback.musicSpectrum.contour?.level ?? 0) < 0.001)) { timeline in
            // The frame date is a value input to the Canvas view. Reading uptime
            // only inside its drawing closure can leave SwiftUI caching one frame.
            // Convert this scheduled frame using a fresh clock pair, so sleep
            // and wall-clock corrections cannot stale a persistent anchor.
            let frameTime = ProcessInfo.processInfo.systemUptime
                - max(0, Date().timeIntervalSince(timeline.date))
            RhythmFrameCanvas(dynamics: feedback.dynamics, time: frameTime,
                              intensity: feedback.intensity, reducedMotion: reduceMotion,
                              style: feedback.visualStyle, flashesEnabled: feedback.flashesEnabled,
                              spectrum: feedback.musicSpectrum)
                .opacity(feedback.opacity)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .allowsHitTesting(false)
        .accessibilityHidden(true)
    }
}

private struct RhythmFrameCanvas: View {
    let dynamics: RhythmDynamics
    let time: TimeInterval
    let intensity: Double
    let reducedMotion: Bool
    let style: RhythmVisualStyle
    let flashesEnabled: Bool
    let spectrum: AudioSpectrum

    var body: some View {
        Canvas { context, size in
            RhythmPainter.draw(context: &context, size: size, dynamics: dynamics,
                               time: time, intensity: intensity, reducedMotion: reducedMotion, style: style, flashesEnabled: flashesEnabled, spectrum: spectrum)
        }
    }
}

/// Spectral envelopes for the two sides of the bottom light.
enum EdgeMusicGeometry {
    enum Profile: Equatable { case bass, detail }

    struct Region: Equatable {
        let centerX: Double
        let radiusX: Double
        let bodyHeight: Double
        let bodyOpacity: Double
        let crestX: Double
        let crestRadiusX: Double
        let crestHeight: Double
        let crestOpacity: Double
        let hue: Double
        let innerHue: Double
        let innerHeightRatio: Double
        let innerLight: Double
        let profile: Profile
        let shoulder: Double
    }

    static func regions(spectrum: AudioSpectrum, time: TimeInterval, intensity: Double,
                        keyboardDrive: Double, reducedMotion: Bool, keyboardEnergy: Double? = nil) -> [Region] {
        let low = spectrum.low, mid = spectrum.mid, high = spectrum.high
        let level = max(spectrum.level, low * 0.55 + mid * 0.30 + high * 0.15)
        let beat = spectrum.beat
        // Static fixtures can omit the contour. Its live beat has already been
        // perceptually mapped before smoothing; never exponentiate it again.
        let shape = spectrum.contour ?? AudioContour(low: low, mid: mid, high: high,
                                                     level: level, beat: pow(beat, 0.70))
        let shapeLevel = max(shape.level, shape.low * 0.55 + shape.mid * 0.30 + shape.high * 0.15)
        guard max(max(level, beat), max(shapeLevel, shape.beat)) > 0.001 else { return [] }
        let gain = min(1.35, max(0.4, intensity))
        // Live rendering supplies the continuous typing envelope. The fallback
        // keeps standalone geometry callers independent of keyboard dynamics.
        let engagement = min(1, max(0, keyboardEnergy ?? keyboardDrive))
        let room = 1 - engagement * 0.65
        let typingComfort = 1 - engagement * 0.28
        // Anchors never follow beat or time. Each side gets its own spectral
        // shape; total loudness must not overwrite the difference between them.
        let transient = pow(beat, 0.70) * sqrt(level)
        // A floor keeps tiny differences near silence from swinging the palette.
        let totalBand = 0.22 + shape.low + shape.mid + shape.high
        let bassShare = shape.low / totalBand
        let midShare = shape.mid / totalBand
        let highShare = shape.high / totalBand
        // Shape follows the slower spectral contour, never the immediate
        // brightness or a free-running clock. Opposing band balances fold each
        // side differently even when its weighted energy remains unchanged.
        let shapePresence = shapeLevel / (shapeLevel + 0.12)
        let bodyFold = tanh((shape.mid - shape.low) * 2.6) * shapePresence
        let detailFold = tanh((shape.mid - shape.high) * 2.8) * shapePresence
        func band(low: Double, mid: Double, high: Double, left: Bool) -> Double {
            // The normalized soft mapping leaves headroom in loud mixtures.
            let right = (low * 0.08 + mid * 0.48 + high * 0.68) / 1.24
            return left ? low * 0.86 + mid * 0.12 + high * 0.02
                        : right * 1.20 / (1 + right * 0.20)
        }
        return (0..<2).map { side in
            let left = side == 0
            let rawBand = band(low: low, mid: mid, high: high, left: left)
            let shapeBand = band(low: shape.low, mid: shape.mid, high: shape.high, left: left)
            let rawBody = pow(max(0, (rawBand - 0.025) / 0.975), 1.22)
            let body = pow(max(0, (shapeBand - 0.025) / 0.975), 1.22)
            let center = left ? 0.16 : 0.84
            // Bass spreads the left base while midrange raises its shoulder.
            // On the right, midrange opens the shape and treble draws it in.
            // The anchors stay fixed; only the contour's proportions change.
            let widthBend = reducedMotion ? 0 : (left ? -0.014 * bodyFold : 0.012 * detailFold)
            let radius = reducedMotion ? (left ? 0.12 : 0.10)
                : (left ? 0.105 + body * 0.048 : 0.090 + body * 0.037) + widthBend * 0.70
            let steadyLight = 0.26 * pow(rawBody, 0.72)
            let localBeat = transient * (0.22 + 0.78 * sqrt(rawBand))
            let shapeBeat = shape.beat * sqrt(shapeLevel) * (0.22 + 0.78 * sqrt(shapeBand))
            // Onsets lift the existing rounded contour vertically. No control
            // point travels sideways. Continuous typing energy gently reduces
            // the motion, without letting an individual key jerk its height.
            let rawLift = (left ? 22 : 20) * shapeBeat * sqrt(gain)
            // Enter the upper range with a continuous slope instead of hitting
            // a flat cap and suddenly releasing all its velocity at once.
            let excess = min(12, max(0, rawLift - 16))
            let softLift = rawLift <= 16 ? rawLift : 16 + excess - excess * excess / 24
            let beatLift = reducedMotion ? 0 : softLift * typingComfort
            let shoulder = reducedMotion ? (left ? 0.48 : 0.46)
                : (left ? 0.44 + shape.mid * 0.14 + bodyFold * 0.13
                        : 0.31 + 0.31 * shape.mid / (shape.mid + shape.high + 0.10) + detailFold * 0.10)
            return Region(centerX: center, radiusX: radius,
                          bodyHeight: reducedMotion ? 24 : (left ? 14 + body * 42 : 12 + body * 36) + beatLift * 0.42,
                          bodyOpacity: min(0.23, 0.22 * pow(rawBody, 0.80) * gain * room),
                          crestX: center,
                          crestRadiusX: reducedMotion ? (left ? 0.11 : 0.095)
                              : (left ? 0.106 + body * 0.038 : 0.080 + body * 0.037) + widthBend,
                          crestHeight: reducedMotion ? 19
                              : (left ? 10 + body * 48 : 12 + body * 43) * sqrt(gain) + beatLift,
                          crestOpacity: min(0.54, (steadyLight + localBeat * 0.26) * gain * room),
                          hue: left ? 0.51 - 0.09 * bassShare + 0.10 * midShare
                                    : 0.70 + 0.22 * highShare - 0.06 * midShare,
                          innerHue: left ? 0.59 + 0.12 * midShare - 0.12 * bassShare
                                         : 0.74 + 0.14 * midShare + 0.13 * highShare,
                          innerHeightRatio: reducedMotion ? 0.57
                              : (left ? 0.48 + 0.22 * midShare + bodyFold * 0.055
                                      : 0.46 + 0.23 * midShare - 0.07 * highShare),
                          innerLight: 0.20 + 0.60 * midShare + 0.28 * highShare,
                          profile: left ? .bass : .detail, shoulder: shoulder)
        }
    }
}

/// The music footprint and keyboard deformation share the same horizontal
/// domain. Transport samples the existing light (including its color) at the
/// inverse of the push; it does not draw a second wave at the destination.
struct EdgeLightField {
    struct Sample {
        let height: Double
        let opacity: Double
        let hue: Double
        let sourceX: Double
        let innerHeight: Double
        let innerHue: Double
        let innerLight: Double
        let crestLight: Double
    }

    private struct Disturbance {
        let x: Double
        let radius: Double
        let strength: Double
        let followsLight: Bool
    }

    private let afterglow: [Double]
    private let stillAfterglow: Double
    private let keyGain: Double
    private let regions: [EdgeMusicGeometry.Region]
    private let bass: Double
    private let mids: Double
    private let treble: Double
    private let beat: Double
    private let expansion: Double
    private let fronts: [Disturbance]
    private let disturbances: [Disturbance]
    private let reducedMotion: Bool
    let musicPresence: Double

    init(spectrum: AudioSpectrum, dynamics: RhythmDynamics, time: TimeInterval, intensity: Double, reducedMotion: Bool) {
        let shape = spectrum.contour ?? AudioContour(low: spectrum.low, mid: spectrum.mid, high: spectrum.high,
                                                     level: spectrum.level, beat: spectrum.beat)
        let bands = 0.22 + shape.low + shape.mid + shape.high
        bass = shape.low / bands
        mids = shape.mid / bands
        treble = shape.high / bands
        beat = shape.beat
        let level = max(shape.level, max(shape.low, max(shape.mid, shape.high)) * 0.65)
        musicPresence = Self.ease((level - 0.008) / 0.17)
        self.reducedMotion = reducedMotion
        // Typing leaves room for its own deformations while the footprint
        // remains visible enough to carry light into and out of them.
        let engagement = dynamics.meterEnergy(at: time) * 0.55
        regions = EdgeMusicGeometry.regions(spectrum: spectrum, time: time, intensity: intensity,
                                            keyboardDrive: 0, reducedMotion: reducedMotion,
                                            keyboardEnergy: engagement)
        afterglow = reducedMotion ? [] : dynamics.edgeAfterglow.levels(at: time)
        let hasRecentKey = dynamics.lastHit.map { time - $0 < RhythmDynamics.settleDelay } ?? false
        stillAfterglow = reducedMotion && hasRecentKey ? dynamics.meterEnergy(at: time) : 0
        keyGain = sqrt(min(1.5, max(0.4, intensity)))
        expansion = reducedMotion ? 0 : EdgeLightTransport.expansion(dynamics.recentAccents, at: time)
        var movingFronts: [Disturbance] = []
        if !reducedMotion {
            for pulse in dynamics.recentAccents where pulse.profile.kind == .space {
                let age = time - pulse.time
                guard age > 0, age < 0.56 else { continue }
                let strength = Self.ease(age / 0.085) * (1 - Self.ease((age - 0.30) / 0.26))
                    * min(1, EdgeLightTransport.strength(pulse) / 0.88)
                let x = 0.63 + 0.29 * Self.ease(age / 0.39)
                movingFronts.append(Disturbance(x: x, radius: 0.115, strength: strength, followsLight: false))
            }
        }
        var local: [Disturbance] = []
        for pulse in dynamics.pulses {
            let age = time - pulse.time
            guard age >= 0, age < 0.305 else { continue }
            let gain = min(1.8, pulse.strength / pulse.profile.impact)
            switch pulse.profile.kind {
            case .space, .returnKey:
                let space = pulse.profile.kind == .space
                let strike = Self.ease(age / 0.030) * (1 - Self.ease((age - 0.04) / 0.12))
                if strike > 0 {
                    local.append(Disturbance(x: 0.5, radius: space ? 0.15 : 0.13,
                                             strength: (space ? 0.75 : 0.64) * strike * gain,
                                             followsLight: false))
                }
            default:
                let strike = Self.ease(age / 0.035) * (1 - Self.ease((age - 0.045) / 0.26))
                let birth = reducedMotion ? 0 : EdgeLightTransport.expansion(dynamics.recentAccents, at: pulse.time)
                let source = EdgeLightTransport.source(EdgeLightTransport.lane(pulse.profile), expansion: birth)
                local.append(Disturbance(x: source, radius: 0.082 + 0.040 * Self.ease(age / 0.27),
                                         strength: 0.66 * strike * gain * pulse.profile.impact / 0.24,
                                         followsLight: true))
            }
        }
        fronts = movingFronts
        disturbances = local
    }

    func sample(at x: Double) -> Sample {
        let source = EdgeLightTransport.source(x, expansion: expansion)
        var height = 0.0
        var opacity = 0.0
        var innerHeight = 0.0
        var innerLight = 0.0
        var hueWeight = 0.0
        var mixedHue = 0.0
        var mixedInnerHue = 0.0
        for region in regions {
            let left = region.profile == .bass
            let u = (source - region.centerX) / region.crestRadiusX
            let mainCenter = left ? -0.20 + mids * 0.29 : 0.22 + treble * 0.24
            let mainWidth = left ? 0.76 + bass * 0.53 + beat * 0.15
                                 : 0.81 - treble * 0.43 + mids * 0.12 + beat * 0.09
            let shapeCenter = reducedMotion ? (left ? -0.18 : 0.25) : mainCenter
            let shapeWidth = reducedMotion ? 0.86 : mainWidth
            let sideCenter = left ? 0.51 : -0.43
            let sideWidth = reducedMotion ? 0.62 : 0.61 + mids * 0.27
            let sideLevel = reducedMotion ? 0.40 : region.shoulder * 0.58 + mids * 0.68
            let peak = Self.hill((u - shapeCenter) / shapeWidth)
            let shoulder = Self.hill((u - sideCenter) / sideWidth) * sideLevel
            // Let the inward slope run down into a thin foot of light. Its
            // width and colour are carried through the same transport as the peak.
            let inward = left ? source - region.centerX : region.centerX - source
            let foot = Self.hill((inward - 0.055) / (region.radiusX * 1.58)) * (0.16 + region.shoulder * 0.10)
            let ridge = peak + (1 - peak) * shoulder
            let contour = ridge + (1 - ridge) * foot
            let light = region.crestOpacity * contour + region.bodyOpacity * (foot + shoulder) * (1 - peak) * 0.27
            height += region.crestHeight * contour * musicPresence
            opacity += light
            innerHeight += region.crestHeight * (peak * region.innerHeightRatio + shoulder * (1 - peak) * 0.76 + foot * (1 - ridge) * 0.68) * musicPresence
            innerLight += light * region.innerLight
            hueWeight += light
            mixedHue += light * region.hue
            mixedInnerHue += light * region.innerHue
        }

        // A small key starts at its screen position, then follows the same
        // part of the light it touched as the surface continues to move.
        let key = tanh(disturbances.reduce(0.0) { sum, hit in
            let position = hit.followsLight ? source : x
            return sum + hit.strength * Self.hill((position - hit.x) / hit.radius)
        })
        opacity *= musicPresence
        innerLight *= musicPresence

        // During musical rests the remaining light belongs to the keys that
        // warmed this part of the ribbon. As the music returns it illuminates
        // the same shape, using the same transport and painting path throughout.
        let rest = 1 - musicPresence
        var warmth = stillAfterglow
        if afterglow.count > 1 {
            let index = source * Double(afterglow.count - 1)
            let lower = min(afterglow.count - 2, max(0, Int(index)))
            warmth = afterglow[lower] + (afterglow[lower + 1] - afterglow[lower]) * (index - Double(lower))
        }
        let ember = warmth * rest * keyGain
        let localStrike = key * keyGain
        if reducedMotion && (stillAfterglow > 0 || localStrike > 0) {
            // Fade a fixed contour, including for a lone keystroke.
            height += (13 + 3 * Self.hill((x - 0.5) / 0.45)) * rest
        } else if !reducedMotion {
            height += ember * 26 + localStrike * (14 + 14 * rest + 9 * min(1, opacity * 3))
        }
        innerHeight += ember * 10 + (reducedMotion ? 0 : localStrike * (9 + 7 * rest))
        opacity += ember * 0.39 + (0.18 + rest * 0.23 + opacity * 0.13) * localStrike
        innerLight += ember * 0.16 + (0.14 + rest * 0.10) * localStrike
        // When a key lights a quiet part of the field, use the local spectral
        // palette as its base. A small prior avoids jumps at the lobe boundary.
        let position = min(1, max(0, (source - 0.16) / 0.68))
        let leftHue = 0.52 + ((regions.first?.hue ?? 0.52) - 0.52) * musicPresence
        let rightHue = 0.77 + ((regions.last?.hue ?? 0.77) - 0.77) * musicPresence
        let palette = leftHue + (rightHue - leftHue) * position
        let tintFloor = 0.035
        let edge = Self.ease(min(x, 1 - x) / 0.035)
        // The outward moving highlight is gated by existing musical light,
        // so it can reveal the motion without drawing a separate bright pulse.
        let rightHalfX = 0.5 + abs(x - 0.5)
        let front = tanh(fronts.reduce(0.0) { sum, glow in
            sum + Self.hill((rightHalfX - glow.x) / glow.radius) * glow.strength
        })
        let crestLight = opacity * 0.88 + front * min(0.24, (hueWeight * musicPresence + ember) * 0.88)
        return Sample(height: height * edge, opacity: min(0.68, opacity) * edge,
                      hue: (mixedHue + tintFloor * palette) / (hueWeight + tintFloor),
                      sourceX: source, innerHeight: min(height, innerHeight) * edge,
                      innerHue: (mixedInnerHue + tintFloor * (palette + 0.06)) / (hueWeight + tintFloor),
                      innerLight: min(0.39, innerLight) * edge,
                      crestLight: min(0.72, crestLight) * edge)
    }

    private static let ease = EdgeLightTransport.smooth
    private static let hill = EdgeLightTransport.footprint
}

/// Desktop forms share the same clock and bounded key dynamics.
/// Neither form stacks independently drawn key paths or leaves a scrolling trail.
enum RhythmPainter {
    private static let cyan = Color(red: 0.31, green: 0.89, blue: 0.94)
    private static let violet = Color(red: 0.64, green: 0.59, blue: 0.97)

    static func draw(context: inout GraphicsContext, size: CGSize, dynamics: RhythmDynamics,
                     time: TimeInterval, intensity: Double, reducedMotion: Bool,
                     style: RhythmVisualStyle = .energy, flashesEnabled: Bool = true, spectrum: AudioSpectrum = .silent) {
        switch style {
        case .energy:
            drawEnergy(context: &context, size: size, dynamics: dynamics, time: time, intensity: intensity,
                       movingLight: flashesEnabled && !reducedMotion)
        case .pulse:
            drawPulse(context: &context, size: size, dynamics: dynamics, time: time,
                      intensity: intensity, reducedMotion: reducedMotion,
                      flashesEnabled: flashesEnabled)
        case .burst:
            drawBurst(context: &context, size: size, dynamics: dynamics, time: time,
                      intensity: intensity, reducedMotion: reducedMotion, flashesEnabled: flashesEnabled)
        case .edgeGlow:
            drawEdgeGlow(context: &context, size: size, dynamics: dynamics, time: time,
                         intensity: intensity, reducedMotion: reducedMotion, flashesEnabled: flashesEnabled, spectrum: spectrum)
        }
    }

    /// The haze, translucent fold and narrow reflection are sections of one
    /// sampled surface. All three take their position and colour from the same
    /// material coordinate, including during silence and Space transport.
    private static func drawEdgeGlow(context: inout GraphicsContext, size: CGSize, dynamics: RhythmDynamics,
                                     time: TimeInterval, intensity: Double, reducedMotion: Bool, flashesEnabled: Bool,
                                     spectrum: AudioSpectrum) {
        guard size.width > 0, size.height > 1,
              dynamics.lastHit != nil || max(spectrum.level, spectrum.contour?.level ?? 0,
                                              spectrum.low, spectrum.mid, spectrum.high) > 0.001 else { return }
        let field = EdgeLightField(spectrum: spectrum, dynamics: dynamics, time: time,
                                   intensity: intensity, reducedMotion: reducedMotion)
        // Use more points on wide displays; 10–14 pt spacing keeps the short
        // indentations around letter strikes round at native screen sizes.
        let count = min(256, max(80, Int(ceil(size.width / 12))))
        let bottom = size.height
        var rim = Path(), fold = Path()
        var lowerSeam: [CGPoint] = []
        var bodyStops: [Gradient.Stop] = [], filmStops: [Gradient.Stop] = [], rimStops: [Gradient.Stop] = []
        let shine = flashesEnabled && !reducedMotion ? 1.0 : 0.67
        for index in 0...count {
            let t = Double(index) / Double(count)
            let sample = field.sample(at: t)
            let x = t * size.width
            let height = min(bottom - 1, sample.height)
            let top = CGPoint(x: x, y: bottom - height)
            // The brightest thread sits just inside the fold. A thicker body
            // leaves more room between the reflected thread and the upper rim.
            let seamHeight = min(height, sample.innerHeight)
            let thread = CGPoint(x: x, y: bottom - (height * 0.79 + seamHeight * 0.21))
            let lower = CGPoint(x: x, y: bottom - (height * 0.28 + seamHeight * 0.57))
            if index == 0 {
                rim.move(to: thread)
                fold.move(to: top)
            } else {
                rim.addLine(to: thread)
                fold.addLine(to: top)
            }
            lowerSeam.append(lower)

            let light = sample.opacity
            let base = Color(hue: sample.hue, saturation: 0.80, brightness: 0.99)
            let film = Color(hue: sample.innerHue, saturation: 0.56, brightness: 1)
            let pearl = Color(hue: sample.hue * 0.76 + sample.innerHue * 0.24,
                              saturation: 0.32 + light * 0.12, brightness: 1)
            bodyStops.append(.init(color: base.opacity(min(0.80, light * 1.36)), location: t))
            filmStops.append(.init(color: film.opacity(min(0.62, (light * 0.37 + sample.innerLight * 1.16) * shine)), location: t))
            rimStops.append(.init(color: pearl.opacity(min(0.82, sample.crestLight * 1.60 * shine)), location: t))
        }

        var body = fold
        body.addLine(to: CGPoint(x: size.width, y: bottom + 12))
        body.addLine(to: CGPoint(x: 0, y: bottom + 12))
        body.closeSubpath()
        for point in lowerSeam.reversed() { fold.addLine(to: point) }
        fold.closeSubpath()
        let start = CGPoint(x: 0, y: bottom), end = CGPoint(x: size.width, y: bottom)
        let color = GraphicsContext.Shading.linearGradient(Gradient(stops: bodyStops), startPoint: start, endPoint: end)
        let sheen = GraphicsContext.Shading.linearGradient(Gradient(stops: filmStops), startPoint: start, endPoint: end)
        let reflection = GraphicsContext.Shading.linearGradient(Gradient(stops: rimStops), startPoint: start, endPoint: end)
        context.drawLayer { layer in
            layer.addFilter(.blur(radius: 9))
            layer.fill(body, with: color)
        }
        context.drawLayer { layer in
            layer.addFilter(.blur(radius: 3.1))
            layer.fill(fold, with: sheen)
        }
        context.drawLayer { layer in
            layer.addFilter(.blur(radius: 1.15))
            layer.stroke(rim, with: reflection,
                         style: StrokeStyle(lineWidth: 2.4, lineCap: .round, lineJoin: .round))
        }
    }

    private static func drawEnergy(context: inout GraphicsContext, size: CGSize, dynamics: RhythmDynamics,
                                   time: TimeInterval, intensity: Double, movingLight: Bool) {
        let storedMeter = min(1, max(0, dynamics.meterEnergy(at: time)))
        let meter = 1 - pow(1 - storedMeter, intensity)
        let high = dynamics.highEnergyLevel(at: time)
        let fullWidth = min(246, max(8, size.width - 72))
        let width = 8 + (fullWidth - 8) * meter
        let thickness = 6.5 + high * 1.5
        let fill = CGRect(x: (size.width - fullWidth) / 2, y: size.height * 0.47 - thickness / 2,
                          width: width, height: thickness)
        let shape = Path(roundedRect: fill, cornerRadius: thickness / 2)
        let start = CGPoint(x: fill.minX, y: fill.midY)
        let end = CGPoint(x: fill.minX + fullWidth, y: fill.midY)
        let base = GraphicsContext.Shading.linearGradient(
            Gradient(colors: [Color(red: 0.17, green: 0.80, blue: 0.94),
                              Color(red: 0.37, green: 0.64, blue: 1),
                              Color(red: 0.66, green: 0.43, blue: 0.98)]), startPoint: start, endPoint: end)
        // Only the colored beam is drawn. Its empty portion is fully transparent;
        // there is no track, outline, gray bed, or hard-edged surrounding card.
        context.drawLayer { layer in
            layer.addFilter(.blur(radius: 4.5 + high * 2.5))
            layer.opacity = 0.14 + meter * 0.10 + high * 0.14
            layer.fill(shape, with: base)
        }
        context.fill(shape, with: base)

        if high > 0.001 {
            // A constant-speed phase survives both subsequent keys and short
            // high-mode reentries; the independent high-level envelope fades it.
            let phase = movingLight ? time.truncatingRemainder(dividingBy: 5.2) * .pi * 2 / 5.2 : 0
            let stops = (0...10).map { index -> Gradient.Stop in
                let position = Double(index) / 10
                let hue = 0.61 + 0.11 * sin(phase - position * 3.8)
                return .init(color: Color(hue: hue, saturation: 0.63, brightness: 1), location: position)
            }
            let flow = GraphicsContext.Shading.linearGradient(Gradient(stops: stops), startPoint: start, endPoint: end)
            context.drawLayer { layer in
                layer.opacity = high * 0.78
                layer.fill(shape, with: flow)
            }
            if movingLight {
                // A soft highlight passes once every 3.8 seconds. The
                // whole strip never strobes or flashes on and off.
                let progress = time.truncatingRemainder(dividingBy: 3.8) / 3.8
                let glintX = fill.minX - 42 + progress * (fullWidth + 84)
                context.drawLayer { layer in
                    layer.clip(to: shape)
                    layer.fill(Path(fill), with: .linearGradient(
                        Gradient(colors: [.clear, .white.opacity(high * 0.24), .clear]),
                        startPoint: CGPoint(x: glintX - 34, y: fill.minY),
                        endPoint: CGPoint(x: glintX + 34, y: fill.maxY)))
                }
            }
        }
        // A shallow change of light across the beam gives it a rounded surface;
        // it follows the filled length and never draws an empty track or border.
        context.fill(shape, with: .linearGradient(Gradient(stops: [
            .init(color: .white.opacity(0.19), location: 0),
            .init(color: .clear, location: 0.48),
            .init(color: .black.opacity(0.08), location: 1)
        ]), startPoint: CGPoint(x: fill.midX, y: fill.minY),
            endPoint: CGPoint(x: fill.midX, y: fill.maxY)))
        if movingLight {
            let accent = accentLight(dynamics: dynamics, at: time) * min(1.2, intensity)
            if accent > 0.002 {
                let cap = CGPoint(x: fill.maxX - thickness / 2, y: fill.midY)
                let radius = 4 + accent * 4
                context.fill(Path(ellipseIn: CGRect(x: cap.x - radius, y: cap.y - radius,
                                                   width: radius * 2, height: radius * 2)),
                             with: .radialGradient(Gradient(colors: [cyan.opacity(accent * 0.26), .clear]),
                                                   center: cap, startRadius: 0, endRadius: radius))
            }
        }
    }

    private static func drawPulse(context: inout GraphicsContext, size: CGSize, dynamics: RhythmDynamics,
                                  time: TimeInterval, intensity: Double, reducedMotion: Bool, flashesEnabled: Bool) {
        var ordinary = 0.0, accents = 0.0
        for pulse in dynamics.pulses {
            let age = max(0, time - pulse.time)
            guard time >= pulse.time else { continue }
            let capturedGain = pulse.strength / pulse.profile.impact
            switch pulse.profile.kind {
            case .space:
                accents += 38 * capturedGain * petStrikeEnvelope(age, attack: 0.018, release: 0.22)
            case .returnKey:
                accents += 28 * capturedGain * petStrikeEnvelope(age, attack: 0.016, release: 0.19)
            default:
                ordinary += (5.5 + pulse.profile.lane)
                    * petStrikeEnvelope(age, attack: 0.010, release: 0.10 + pulse.profile.frequency * 0.005)
            }
        }
        // All ordinary input shares a small bounce budget. Accents lift that
        // same body, preserving its current motion instead of replacing it.
        let smallBounce = 10 * tanh(ordinary / 10)
        let maximum = min(62, 52 * intensity)
        let amplitude = maximum * tanh((smallBounce + accents) * intensity / max(1, maximum))
        let activity = tanh((smallBounce + accents) / 18)
        // Reduced motion retains the typing signal in the light, with a fixed
        // baseline instead of a smaller but still repeatedly jumping peak.
        let height = reducedMotion ? 0 : amplitude
        let center = CGPoint(x: size.width / 2, y: size.height * 0.47)
        let halfWidth = 31 + height * 0.28
        let left = center.x - 123, right = center.x + 123
        func profile(at x: Double) -> Double {
            let u = (x - center.x) / halfWidth
            let main = abs(u) < 1 ? pow(0.5 + 0.5 * cos(.pi * u), 1.6) : 0
            let v = (u - 0.98) / 0.48
            let shoulder = abs(v) < 1 ? pow(0.5 + 0.5 * cos(.pi * v), 2) : 0
            return main - shoulder * (0.07 + activity * 0.035)
        }
        var line = Path()
        let samples = 164
        for index in 0...samples {
            let x = left + (right - left) * Double(index) / Double(samples)
            let point = CGPoint(x: x, y: center.y - height * profile(at: x))
            if index == 0 { line.move(to: point) }
            else { line.addLine(to: point) }
        }
        let gradient = GraphicsContext.Shading.linearGradient(
            Gradient(stops: [
                .init(color: cyan.opacity(0.06), location: 0),
                .init(color: cyan.opacity(0.58 + activity * 0.30), location: 0.30),
                .init(color: Color(red: 0.54, green: 0.85, blue: 1).opacity(0.66 + activity * 0.34), location: 0.52),
                .init(color: violet.opacity(0.60 + activity * 0.28), location: 0.74),
                .init(color: violet.opacity(0.06), location: 1)
            ]), startPoint: CGPoint(x: left, y: center.y), endPoint: CGPoint(x: right, y: center.y))
        if height > 0.1 {
            var wash = line
            wash.addLine(to: CGPoint(x: right, y: center.y))
            wash.addLine(to: CGPoint(x: left, y: center.y))
            wash.closeSubpath()
            context.fill(wash, with: .linearGradient(Gradient(colors: [cyan.opacity(0.12 * activity), .clear]),
                         startPoint: CGPoint(x: center.x, y: center.y - height),
                         endPoint: CGPoint(x: center.x, y: center.y)))
        }
        context.drawLayer { layer in
            layer.addFilter(.blur(radius: 2))
            layer.stroke(line, with: .color(.black.opacity(0.20)), lineWidth: 3)
        }
        context.drawLayer { layer in
            layer.addFilter(.blur(radius: 3))
            layer.opacity = 0.16 + activity * 0.14
            layer.stroke(line, with: gradient, lineWidth: 2.5)
        }
        context.stroke(line, with: gradient, style: StrokeStyle(lineWidth: 1.85, lineCap: .round, lineJoin: .round))
        let accent = flashesEnabled && !reducedMotion ? accentLight(dynamics: dynamics, at: time) : 0
        if accent > 0.002 {
            let apex = CGPoint(x: center.x, y: center.y - height)
            let radius = 5 + accent * 6
            context.fill(Path(ellipseIn: CGRect(x: apex.x - radius, y: apex.y - radius,
                                               width: radius * 2, height: radius * 2)),
                         with: .radialGradient(Gradient(colors: [cyan.opacity(accent * 0.24), .clear]),
                                               center: apex, startRadius: 0, endRadius: radius))
            var tip = Path()
            for index in 0...12 {
                let x = center.x - 5 + Double(index) * 10 / 12
                let y = center.y - height * profile(at: x)
                if index == 0 { tip.move(to: CGPoint(x: x, y: y)) }
                else { tip.addLine(to: CGPoint(x: x, y: y)) }
            }
            context.stroke(tip, with: .color(.white.opacity(accent * 0.38)),
                           style: StrokeStyle(lineWidth: 1.2, lineCap: .round))
        }
    }

    /// A temporary line of physical key glyphs. One short outgoing group and
    /// a bounded set of colored fragments leave room for the next input.
    private static func drawBurst(context: inout GraphicsContext, size: CGSize, dynamics: RhythmDynamics,
                                  time: TimeInterval, intensity: Double, reducedMotion: Bool, flashesEnabled: Bool) {
        let baseline = Double(size.height) * 0.55
        let inset = 24.0

        func ease(_ value: Double) -> Double {
            let p = min(1, max(0, value))
            return 1 - pow(1 - p, 3)
        }
        func arrival(_ key: RhythmPulse, at timestamp: Double) -> Double {
            guard !reducedMotion else { return 1 }
            let p = min(1, max(0, timestamp - key.time) / 0.11)
            return p * p * (3 - 2 * p)
        }
        func presence(_ key: RhythmPulse, at timestamp: Double) -> Double {
            // With reduced motion, glyphs fade in their existing slots without
            // sliding or growing as older entries become transparent.
            reducedMotion ? 1 : arrival(key, at: timestamp) * RhythmDynamics.keyOpacity(key, at: timestamp)
        }
        func capSize(_ count: Double) -> Double { 42 - min(7, max(0, count - 1)) * 2 }
        func layout(_ keys: [RhythmPulse], index: Int, at timestamp: Double) -> (CGPoint, Double, Double) {
            // Count arriving and fading glyphs continuously. The first key is
            // large, but adding a key cannot restart a whole-row size animation.
            // Size reaches its lower bound before capacity, so eviction is stable.
            let effectiveCount = max(1, keys.reduce(0) { $0 + presence($1, at: timestamp) })
            let edge = capSize(effectiveCount)
            let gap = 5 - min(1, (effectiveCount - 1) / 7) * 3.8
            let newer = keys.dropFirst(index + 1).reduce(0) { $0 + presence($1, at: timestamp) }
            let key = keys[index]
            let jitter = reducedMotion ? 0 : Double(Int(key.profile.code) % 5 - 2) * 0.25
            let angle = reducedMotion ? 0 : Double(Int(key.profile.code) % 7 - 3) * 0.35
            // A fixed incoming edge lets every older glyph slide by the sum of
            // later arrivals. Removing the oldest glyph changes no survivor's slot.
            return (CGPoint(x: size.width - inset - edge / 2 - newer * (edge + gap),
                            y: baseline - edge / 2 + jitter), edge, angle)
        }
        func keyColor(_ key: RhythmPulse) -> Color {
            let hues = [0.49, 0.58, 0.69, 0.78, 0.89, 0.10]
            let index = (Int(key.profile.code) * 7) % hues.count
            return Color(hue: hues[index], saturation: 0.72, brightness: 1)
        }
        func label(_ code: UInt16) -> String {
            switch code {
            case 49: return "␣"
            case 36, 76: return "↵"
            case 51, 117: return "⌫"
            case 48: return "⇥"
            case 53: return "esc"
            case 56, 60: return "⇧"
            case 57: return "⇪"
            case 54, 55: return "⌘"
            case 58, 61: return "⌥"
            case 59, 62: return "⌃"
            case 63: return "fn"
            default:
                let value = KeyLayout.label(for: code)
                if value.hasPrefix("keypad ") { return String(value.dropFirst(7)) }
                if value.hasPrefix("key ") { return "•" }
                return value.count <= 3 ? value.uppercased() : "◇"
            }
        }
        func placement(_ keys: [RhythmPulse], index: Int, at timestamp: Double) -> (CGPoint, Double, Double, Double, Double) {
            var (center, edge, angle) = layout(keys, index: index, at: timestamp)
            let entered = arrival(keys[index], at: timestamp)
            if !reducedMotion {
                center.x += (1 - entered) * 4
                center.y += (1 - entered) * 5
            }
            return (center, edge, angle, reducedMotion ? 1 : 0.92 + entered * 0.08, entered)
        }
        func drawGlyph(_ key: RhythmPulse, center: CGPoint, edge: Double, angle: Double,
                       opacity: Double, glow: Double, scale: Double = 1) {
            guard opacity > 0.002 else { return }
            var layer = context
            layer.opacity *= opacity
            layer.translateBy(x: center.x, y: center.y)
            layer.rotate(by: .degrees(angle))
            layer.scaleBy(x: scale, y: scale)
            let color = keyColor(key)
            let text = label(key.profile.code)
            let fontSize = min(edge * 0.68, edge * 1.55 / Double(max(1, text.count)))
            let glyph = Text(text).font(.system(size: fontSize, weight: .semibold, design: .rounded))
            // A fine ink edge defines saturated glyphs on white desktops;
            // every layer follows the glyph itself, with no keycap or backdrop.
            layer.drawLayer { shadow in
                shadow.addFilter(.blur(radius: 0.7))
                shadow.draw(glyph.foregroundColor(.black.opacity(0.65)), at: CGPoint(x: 0, y: 0.6))
            }
            for offset in [CGPoint(x: -0.45, y: 0), CGPoint(x: 0.45, y: 0), CGPoint(x: 0, y: -0.45)] {
                layer.draw(glyph.foregroundColor(.black.opacity(0.30)), at: offset)
            }
            layer.drawLayer { light in
                light.addFilter(.blur(radius: 2.6 + glow * 1.2))
                light.draw(glyph.foregroundColor(color.opacity(0.26 + glow * 0.18)), at: .zero)
            }
            layer.draw(glyph.foregroundColor(color), at: .zero)
            layer.draw(glyph.foregroundColor(.white.opacity(0.06 + glow * 0.08)), at: .zero)
        }

        // The old glyphs break down in under 100ms; sparse shards finish within
        // 260ms. The next queue is drawn last and never waits for this group.
        if let burst = dynamics.keyBurst {
            let age = max(0, time - burst.strike.time)
            let isSpace = burst.strike.profile.kind == .space
            let charge = burst.strike.accentCharge
            let keys = burst.keys.isEmpty ? [burst.strike] : burst.keys
            let snapshotTime = burst.keys.isEmpty ? burst.strike.time + 0.11 : burst.strike.time
            let glyphLifetime = reducedMotion ? 0.22 : (isSpace ? 0.095 : 0.14)
            let p = min(1, age / glyphLifetime)
            let rowCenter = keys.indices.map { placement(keys, index: $0, at: snapshotTime).0.x }
                .reduce(0, +) / Double(keys.count)
            if p < 1 {
                for index in keys.indices {
                    let key = keys[index]
                    let (origin, edge, angle, entryScale, entryOpacity) = placement(keys, index: index, at: snapshotTime)
                    let direction = keys.count > 1 ? Double(index) / Double(keys.count - 1) * 2 - 1 : 0
                    let travel = ease(p)
                    var center = origin
                    var rotation = angle
                    if !reducedMotion {
                        if isSpace {
                            center.x += direction * (8 + charge * 9) * travel
                            center.y -= (12 + charge * 10) * travel
                            rotation += direction * 14 * travel
                        } else {
                            center.x += (rowCenter - origin.x) * 0.17 * travel
                            center.y -= (13 + charge * 6) * travel
                            rotation += direction * 5 * travel
                        }
                    }
                    let flash = flashesEnabled && !reducedMotion
                        ? min(1, age / 0.018) * (1 - p) * (0.18 + charge * 0.28) : 0
                    let opacity = RhythmDynamics.keyOpacity(key, at: burst.strike.time) * entryOpacity * pow(1 - p, 1.45)
                    drawGlyph(key, center: center, edge: edge, angle: rotation, opacity: opacity,
                              glow: 0.18 + flash, scale: entryScale * (reducedMotion ? 1 : 1 - travel * 0.40))
                }
            }
            if isSpace && !reducedMotion && age < 0.26 {
                let count = min(16, max(6, keys.count * 2))
                let fragmentProgress = min(1, age / 0.26)
                let travel = ease(fragmentProgress)
                let fade = min(1, age / 0.018) * pow(1 - fragmentProgress, 1.4)
                let force = min(1.3, intensity) * (0.72 + charge * 0.50)
                for fragment in 0..<count {
                    let index = min(keys.count - 1, fragment * keys.count / count)
                    let key = keys[index]
                    let seed = fragment * 17 + key.id * 7 + Int(key.profile.code)
                    let (origin, edge, _, entryScale, entryOpacity) = placement(keys, index: index, at: snapshotTime)
                    let position = count > 1 ? Double(fragment) / Double(count - 1) * 2 - 1 : 0
                    let jitter = Double(seed % 7 - 3) / 3
                    let start = CGPoint(x: origin.x + jitter * edge * 0.13 * entryScale,
                                        y: origin.y + Double(seed % 5 - 2) * edge * 0.065 * entryScale)
                    // Clamp the destination, not each moving frame, so shards
                    // approach the visible edge smoothly without sudden stops.
                    let endX = min(size.width - 12, max(12, start.x + (position * 0.82 + jitter * 0.35) * (35 + charge * 35) * force))
                    let endY = max(18, start.y - (30 + Double(seed % 5) * 7 + charge * 20) * force)
                    let point = CGPoint(x: start.x + (endX - start.x) * travel,
                                        y: start.y + (endY - start.y) * travel + 10 * fragmentProgress * fragmentProgress)
                    let opacity = fade * RhythmDynamics.keyOpacity(key, at: burst.strike.time) * entryOpacity
                    guard opacity > 0.002 else { continue }
                    let angle = atan2(endY - start.y, endX - start.x)
                    let length = (2.4 + Double(seed % 3) * 1.05) * (1 - fragmentProgress * 0.30)
                    var shard = Path()
                    shard.move(to: CGPoint(x: point.x - cos(angle) * length / 2, y: point.y - sin(angle) * length / 2))
                    shard.addLine(to: CGPoint(x: point.x + cos(angle) * length / 2, y: point.y + sin(angle) * length / 2))
                    context.stroke(shard, with: .color(.black.opacity(opacity * 0.22)),
                                   style: StrokeStyle(lineWidth: 2.4, lineCap: .round))
                    context.stroke(shard, with: .color(keyColor(key).opacity(opacity * 0.94)),
                                   style: StrokeStyle(lineWidth: 1.35, lineCap: .round))
                    if flashesEnabled && age < 0.07 && fragment % 4 == 0 {
                        context.stroke(shard, with: .color(.white.opacity(opacity * (1 - age / 0.07) * 0.52)),
                                       style: StrokeStyle(lineWidth: 0.6, lineCap: .round))
                    }
                }
            }
        }

        for index in dynamics.queuedKeys.indices {
            let key = dynamics.queuedKeys[index]
            let (center, edge, angle, scale, opacity) = placement(dynamics.queuedKeys, index: index, at: time)
            let age = max(0, time - key.time)
            let fresh = flashesEnabled && !reducedMotion ? max(0, 1 - age / 0.18) * 0.30 : 0
            drawGlyph(key, center: center, edge: edge, angle: angle,
                      opacity: RhythmDynamics.keyOpacity(key, at: time) * opacity, glow: 0.18 + fresh, scale: scale)
        }
        let outgoingVisible = dynamics.keyBurst.map { max(0, time - $0.strike.time) < (reducedMotion ? 0.22 : 0.26) } ?? false
        let queuedVisible = dynamics.queuedKeys.contains { RhythmDynamics.keyOpacity($0, at: time) > 0.01 }
        if !queuedVisible && !outgoingVisible {
            // A quiet three-light placeholder keeps the transparent widget findable.
            for index in 0..<3 {
                let dot = CGRect(x: size.width - inset - 29 + Double(index) * 7, y: baseline - 23, width: 3, height: 3)
                context.fill(Path(ellipseIn: dot), with: .color((index == 1 ? violet : cyan).opacity(0.38)))
            }
        }
    }

    /// A zero-slope onset keeps the small desktop forms responsive without
    /// snapping their contour or highlight on the first animation frame.
    private static func petStrikeEnvelope(_ age: Double, attack: Double, release: Double) -> Double {
        guard age >= 0, age < 2 else { return 0 }
        let peak = attack * log(1 + 2 * release / attack)
        let normalizer = pow(1 - exp(-peak / attack), 2) * exp(-peak / release)
        return pow(1 - exp(-age / attack), 2) * exp(-age / release) / normalizer
    }

    private static func accentLight(dynamics: RhythmDynamics, at time: TimeInterval) -> Double {
        var total = 0.0
        for pulse in dynamics.pulses where pulse.profile.kind == .space || pulse.profile.kind == .returnKey {
            let age = time - pulse.time
            guard age >= 0, age < 0.5 else { continue }
            let emphasis = pulse.profile.kind == .space ? 1.0 : 0.74
            total += emphasis * (0.25 + pulse.accentCharge * 0.4)
                * petStrikeEnvelope(age, attack: 0.012, release: 0.12) * pow(1 - age / 0.5, 2)
        }
        return tanh(total)
    }
}
