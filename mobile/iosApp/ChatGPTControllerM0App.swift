import SwiftUI

@main
struct ChatGPTControllerM0App: App {
    init() {
        BackgroundRefreshScheduler.register()
    }

    var body: some Scene {
        WindowGroup {
            ContentView()
                .onAppear { BackgroundRefreshScheduler.schedule() }
        }
    }
}
