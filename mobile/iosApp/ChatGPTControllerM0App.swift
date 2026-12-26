import SwiftUI

@main
@MainActor
struct GPTControllerApp: App {
    @Environment(\.scenePhase) private var phase
    @StateObject private var fleet: FleetConnection

    init() {
        let connection = FleetConnection()
        _fleet = StateObject(wrappedValue: connection)
        BackgroundRefreshScheduler.register(connection)
    }

    var body: some Scene {
        WindowGroup {
            ContentView()
                .environmentObject(fleet)
                .tint(.teal)
                .task {
                    if phase == .active { await fleet.restoreIfNeeded() }
                }
                .onChange(of: phase) { next in
                    if next == .active { Task { await fleet.restoreIfNeeded() } }
                    if next == .background { BackgroundRefreshScheduler.schedule(fleet) }
                }
        }
    }
}
