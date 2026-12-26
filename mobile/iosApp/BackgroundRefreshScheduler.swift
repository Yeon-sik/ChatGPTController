import BackgroundTasks
import Foundation

@MainActor
enum BackgroundRefreshScheduler {
    static let identifier = "com.yeonsik.chatgptcontroller.mobile.fleet-refresh"

    @MainActor
    private final class Completion {
        private(set) var finished = false
        var started = false
        func finish(_ task: BGAppRefreshTask, success: Bool) {
            guard !finished else { return }
            finished = true
            task.expirationHandler = nil
            task.setTaskCompleted(success: success)
        }
    }

    static func register(_ fleet: FleetConnection) {
        BGTaskScheduler.shared.register(forTaskWithIdentifier: identifier, using: .main) { task in
            guard let refresh = task as? BGAppRefreshTask else {
                task.setTaskCompleted(success: false)
                return
            }
            Task { @MainActor in start(refresh, fleet: fleet) }
        }
    }

    private static func start(_ refresh: BGAppRefreshTask, fleet: FleetConnection) {
        let completion = Completion()
        let operation = Task { @MainActor in
            // A cold phone launch must restore Keychain profiles before it knows their count.
            guard !Task.isCancelled, fleet.backgroundEnabled, !fleet.locked else {
                schedule(fleet)
                completion.finish(refresh, success: false)
                return
            }
            // Schedule a successor before iOS can suspend this process.
            schedule(fleet)
            completion.started = true
            let succeeded = await fleet.refresh()
            guard !completion.finished else { return }
            schedule(fleet)
            completion.finish(refresh, success: succeeded && !Task.isCancelled)
        }
        refresh.expirationHandler = {
            Task { @MainActor in
                guard !completion.finished else { return }
                operation.cancel()
                if completion.started { fleet.cancelActiveRequest() }
                completion.finish(refresh, success: false)
            }
        }
    }

    static func cancel() {
        BGTaskScheduler.shared.cancel(taskRequestWithIdentifier: identifier)
    }

    static func schedule(_ fleet: FleetConnection) {
        cancel()
        let restoring = fleet.source == .phone && fleet.snapshot == nil
        guard fleet.backgroundEnabled, fleet.connected || restoring else { return }
        let now = Date()
        let fallback = now.addingTimeInterval(fleet.widgetRefresh ? 30 * 60 : 6 * 3600)
        let firstReset = fleet.snapshot?.accounts
            .filter { $0.status == "CONNECTED" && !$0.stale }
            .flatMap { [$0.fiveHour?.exactReset, $0.weekly?.exactReset].compactMap { $0 } }
            .filter { $0 > now }
            .min()
        let request = BGAppRefreshTaskRequest(identifier: identifier)
        request.earliestBeginDate = min(firstReset?.addingTimeInterval(30) ?? fallback, fallback)
        // Scheduling is opportunistic. Pull-to-refresh remains available if iOS defers or denies it.
        try? BGTaskScheduler.shared.submit(request)
    }
}
