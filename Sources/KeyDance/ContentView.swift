import SwiftUI

struct ContentView: View {
    // The shell deliberately does not observe the model. Hidden windows keep
    // only this background and the AppKit visibility probe in the view graph.
    let model: AppModel
    private let quickPanel: QuickPanelController?
    @Environment(\.openWindow) private var openWindow
    @State private var windowVisible = false
    @StateObject private var presentation: WorkspacePresentationState

    init(model: AppModel, quickPanel: QuickPanelController? = nil) {
        self.model = model
        self.quickPanel = quickPanel
        _presentation = StateObject(wrappedValue: WorkspacePresentationState(category: model.keyboardSoundStyle.category))
    }

    var body: some View {
        ZStack {
            Palette.background
            if windowVisible {
                WorkspaceView(model: model, presentation: presentation)
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .background {
            WindowVisibilityObserver { visible in
                if windowVisible != visible { windowVisible = visible }
            }
            .frame(width: 0, height: 0)
            .allowsHitTesting(false)
            .accessibilityHidden(true)
        }
        .onAppear {
            let statistics = presentation.statistics
            quickPanel?.attach(model: model) { [model, openWindow, statistics] page in
                showWorkspace(page, model: model, openWindow: openWindow) {
                    if page == .statistics {
                        statistics.section = .trend
                        statistics.range = .today
                        statistics.activityDay = nil
                    }
                }
            }
        }
    }
}
