import SwiftUI

struct ContentView: View {
    @ObservedObject var engine: SyncEngine
    @ObservedObject var lifecycle: RenderLifecycle

    var body: some View {
        SoundIsle(engine: engine, active: lifecycle.tier == .foregroundActive)
            .frame(minWidth: 760, idealWidth: 1060, minHeight: 540, idealHeight: 686)
            .onAppear { lifecycle.evaluate(delayed: false) }
    }
}
