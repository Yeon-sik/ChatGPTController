import BackgroundTasks
import FleetShared

enum BackgroundRefreshScheduler {
    static let identifier = "com.yeonsik.chatgptcontroller.mobile.fleet-refresh"

    static func register() {
        BGTaskScheduler.shared.register(forTaskWithIdentifier: identifier, using: nil) { task in
            guard let refreshTask = task as? BGAppRefreshTask else {
                task.setTaskCompleted(success: false)
                return
            }
            handle(refreshTask)
        }
    }

    static func schedule() {
        let request = BGAppRefreshTaskRequest(identifier: identifier)
        request.earliestBeginDate = Date(timeIntervalSinceNow: 6 * 60 * 60)
        try? BGTaskScheduler.shared.submit(request)
    }

    private static func handle(_ task: BGAppRefreshTask) {
        schedule()
        let coordinator = MobileFleetRuntime.shared.createCoordinator(context: nil)
        task.expirationHandler = {
            task.setTaskCompleted(success: false)
        }
        coordinator.restoreAndQuery { _, _ in
            task.setTaskCompleted(success: true)
        }
    }
}
