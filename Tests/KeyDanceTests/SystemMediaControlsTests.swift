import AppKit
import CoreGraphics
import Testing
@testable import KeyDance

@MainActor
struct SystemMediaControlsTests {
    @Test func playbackControlsSubmitMarkedPairsThatDoNotTriggerKeyboardFeedback() throws {
        let decoder = RemapInputDecoder()
        for action in [RemapMediaAction.previousTrack, .playPause, .nextTrack] {
            var events: [CGEvent] = []
            let sent = SystemMediaControls.send(action, hasPostAccess: { true }) { events.append($0) }
            #expect(sent)
            try #require(events.count == 2)
            for (event, kind) in zip(events, [RemapInput.Kind.down, .up]) {
                #expect(RemapEventMarker.isInjected(event))
                #expect(KeyboardPhysicalEvent(type: event.type, event: event) == nil)
                let auxiliaryKey = try #require(NSEvent(cgEvent: event))
                #expect(decoder.decodeAuxiliary(auxiliaryKey) == RemapInput(kind, keyCode: action.triggerCode))
            }
        }
    }

    @Test func deniedAccessAndUnsupportedActionsNeverPostEvents() {
        var events: [CGEvent] = []
        let denied = SystemMediaControls.send(.playPause, hasPostAccess: { false }) { events.append($0) }
        #expect(!denied)

        let playbackControls: [RemapMediaAction] = [.previousTrack, .playPause, .nextTrack]
        let unsupported = RemapMediaAction.allCases.filter { !playbackControls.contains($0) }
        var permissionChecks = 0
        for action in unsupported {
            let sent = SystemMediaControls.send(action, hasPostAccess: {
                permissionChecks += 1
                return true
            }) { events.append($0) }
            #expect(!sent)
        }
        #expect(permissionChecks == 0)
        #expect(events.isEmpty)
    }
}
