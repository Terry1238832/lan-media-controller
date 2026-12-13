import SwiftUI

@main
struct LanMediaControllerApp: App {
    @StateObject private var engine = MediaRemoteBridge.shared
    @Environment(\.scenePhase) private var phase

    var body: some Scene {
        WindowGroup {
            SoundIsle(engine: engine, active: phase == .active)
                .onAppear {
                    #if DEBUG
                    if CommandLine.arguments.contains("--preview-coast") { return }
                    #endif
                    engine.start()
                    engine.setForegroundUIActive(phase == .active)
                }
                .onChange(of: phase) { engine.setForegroundUIActive($0 == .active) }
        }
    }
}
