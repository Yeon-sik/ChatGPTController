import BackgroundTasks
import Foundation

@MainActor
enum BackgroundRefreshScheduler {
    static let identifier = "com.yeonsik.chatgptcontroller.mobile.fleet-refresh"

    static func register(_ fleet: FleetConnection) {
        BGTaskScheduler.shared.register(forTaskWithIdentifier: identifier, using: .main) { task in
            guard let refresh = task as? BGAppRefreshTask else {
                task.setTaskCompleted(success: false)
                return
            }
            // Only this operation completes the task, including after expiration.
            let operation = Task { @MainActor in
                guard !Task.isCancelled, fleet.connected, fleet.alerts else {
                    refresh.setTaskCompleted(success: false)
                    return
                }
                let succeeded = await fleet.refresh()
                schedule(fleet)
                refresh.setTaskCompleted(success: succeeded && !Task.isCancelled)
            }
            refresh.expirationHandler = { operation.cancel() }
        }
    }

    static func cancel() {
        BGTaskScheduler.shared.cancel(taskRequestWithIdentifier: identifier)
    }

    static func schedule(_ fleet: FleetConnection) {
        cancel()
        guard fleet.connected, fleet.alerts else { return }
        let now = Date()
        let fallback = now.addingTimeInterval(6 * 3600)
        let firstReset = fleet.snapshot?.accounts
            .filter { $0.status == "CONNECTED" && !$0.stale }
            .compactMap { $0.fiveHour?.exactReset }
            .filter { $0 > now }
            .min()
        let request = BGAppRefreshTaskRequest(identifier: identifier)
        request.earliestBeginDate = min(firstReset?.addingTimeInterval(30) ?? fallback, fallback)
        // Scheduling is opportunistic. Pull-to-refresh remains available if iOS defers or denies it.
        try? BGTaskScheduler.shared.submit(request)
    }
}
