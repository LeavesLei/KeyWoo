import CoreGraphics

@MainActor
enum SystemMediaControls {
    /// Reports whether the pair was submitted to macOS. The system chooses the
    /// media player that receives it, and the player decides how to respond.
    static func send(_ action: RemapMediaAction) -> Bool {
        send(action, hasPostAccess: CGPreflightPostEventAccess) { event in
            event.post(tap: .cgSessionEventTap)
        }
    }

    static func send(_ action: RemapMediaAction, hasPostAccess: () -> Bool,
                     post: (CGEvent) -> Void) -> Bool {
        guard [.previousTrack, .playPause, .nextTrack].contains(action),
              hasPostAccess(),
              let pressed = RemapEventCodec.outputEvent(.media(action, isDown: true), source: nil),
              let released = RemapEventCodec.outputEvent(.media(action, isDown: false), source: nil) else {
            return false
        }
        post(pressed)
        post(released)
        return true
    }
}
