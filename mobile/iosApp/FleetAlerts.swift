import Foundation
import UserNotifications

/// A reset is reported only after a fresh query. A countdown reaching zero is not evidence.
@MainActor
enum FleetAlerts {
    private static let storageKey = "fleet.fiveHourAlerts.v1"
    private static var generation = UUID()

    // Keys are local profile UUIDs or relay aliases. Never persist FleetAccount or its name.
    private struct State: Codable {
        var capturedAt: Date?
        var profiles: [String: Observation] = [:]
    }

    private struct Observation: Codable {
        let queryAt: Date
        let remaining: Double?
        let exact: Date?
        let awaitingExact: Bool
        let lastAlertExact: Date?
        let notificationID: String?
    }

    private struct Notice {
        let profile: String
        let identifier: String
        let direct: Bool
    }

    private static var state: State? {
        guard let data = UserDefaults.standard.data(forKey: storageKey) else { return nil }
        return try? PropertyListDecoder().decode(State.self, from: data)
    }

    // An absent preference is opt-out. Enabling starts with an empty baseline.
    static var enabled: Bool { state != nil }

    static func setEnabled(_ value: Bool) async -> Bool {
        guard value else {
            clear()
            return false
        }
        let request = UUID()
        generation = request
        let granted = try? await UNUserNotificationCenter.current()
            .requestAuthorization(options: [.alert, .sound])
        guard request == generation else { return enabled }
        guard granted == true else {
            clear()
            return false
        }
        return enabled || save(State())
    }

    static func clear() {
        generation = UUID()
        let identifiers = state?.profiles.values.compactMap { $0.notificationID } ?? []
        UserDefaults.standard.removeObject(forKey: storageKey)
        remove(identifiers)
    }

    static func resetBaseline() {
        guard enabled else { return }
        clear()
        _ = save(State())
    }

    static func observe(_ snapshot: FleetSnapshot) async {
        let now = Date()
        guard var current = state, fresh(snapshot.capturedAt, at: now),
              snapshot.capturedAt >= (current.capturedAt ?? .distantPast),
              !snapshot.accounts.isEmpty else { return }

        let profiles = Set(snapshot.accounts.map { $0.id })

        var notices: [Notice] = []
        var obsolete: [String] = []
        for (alias, previous) in current.profiles where !profiles.contains(alias) {
            if let identifier = previous.notificationID { obsolete.append(identifier) }
            current.profiles.removeValue(forKey: alias)
        }
        current.capturedAt = snapshot.capturedAt
        for account in snapshot.accounts {
            let previous = current.profiles[account.id]
            guard let next = evaluate(account, previous: previous, capturedAt: snapshot.capturedAt, now: now)
            else { continue }
            current.profiles[account.id] = next.observation
            if let notice = next.notice {
                notices.append(notice)
                if let identifier = previous?.notificationID { obsolete.append(identifier) }
            }
        }

        // Consume observations before asking the OS to dispatch, even when permission was revoked.
        guard save(current) else { return }
        remove(obsolete)
        guard !notices.isEmpty else { return }
        let session = generation
        let center = UNUserNotificationCenter.current()
        let settings = await center.notificationSettings()
        guard settings.authorizationStatus == .authorized || settings.authorizationStatus == .provisional
        else { return }

        for notice in notices {
            guard generation == session, !Task.isCancelled else { return }
            guard let account = snapshot.accounts.first(where: { $0.id == notice.profile }),
                  account.current(at: Date()),
                  state?.profiles[notice.profile]?.notificationID == notice.identifier else { continue }
            let content = UNMutableNotificationContent()
            content.title = notice.direct ? "5시간 한도 회복 확인" : "5시간 한도 초기화 추정"
            content.body = notice.direct
                ? "최근 조회에서 한도가 전부 회복됐습니다."
                : "확정된 초기화 시각이 바뀌었습니다. 앱에서 잔여 한도를 확인하세요."
            content.sound = .default
            let request = UNNotificationRequest(identifier: notice.identifier, content: content, trigger: nil)
            try? await center.add(request)
            // Unlink, opt-out, or a newer observation could have run while add was suspended.
            if generation != session || state?.profiles[notice.profile]?.notificationID != notice.identifier {
                remove([notice.identifier])
            }
        }
    }

    private static func evaluate(
        _ account: FleetAccount, previous: Observation?, capturedAt: Date, now: Date
    ) -> (observation: Observation, notice: Notice?)? {
        guard account.valid, account.current(at: now),
              let query = account.lastSuccessAt, query <= capturedAt,
              query > (previous?.queryAt ?? .distantPast),
              let window = account.fiveHour else { return nil }
        if let used = window.used, let left = window.remaining, (used == 0) != (left == 100) { return nil }
        let remaining = window.remaining ?? window.used.map { 100 - $0 }
        let exact = window.exactReset
        guard remaining != nil || exact != nil else { return nil }

        let changed = previous?.exact != nil && exact != nil && previous?.exact != exact
        let direct = (previous?.remaining ?? 100) < 100 && (remaining == 100 || window.used == 0)
        // A direct recovery with no new cycle timestamp consumes the next assigned identity.
        let assign = previous?.awaitingExact == true && exact != nil &&
            (changed || (remaining ?? 100) < 100 || (window.used ?? 0) > 0)
        let inferred = changed && !assign && previous?.lastAlertExact != exact
        let alert = direct || inferred
        let notice = alert ? Notice(profile: account.id, identifier: "fleet.reset." + UUID().uuidString,
                                    direct: direct) : nil
        let observation = Observation(
            queryAt: query, remaining: remaining, exact: exact ?? previous?.exact,
            awaitingExact: direct ? !changed : (!assign && previous?.awaitingExact == true),
            lastAlertExact: (alert && changed) || assign ? exact : previous?.lastAlertExact,
            notificationID: notice?.identifier ?? previous?.notificationID
        )
        return (observation, notice)
    }

    private static func fresh(_ date: Date, at now: Date) -> Bool {
        (0...900).contains(now.timeIntervalSince(date))
    }

    private static func save(_ value: State) -> Bool {
        guard let data = try? PropertyListEncoder().encode(value) else { return false }
        UserDefaults.standard.set(data, forKey: storageKey)
        return true
    }

    private static func remove(_ identifiers: [String]) {
        guard !identifiers.isEmpty else { return }
        let center = UNUserNotificationCenter.current()
        center.removePendingNotificationRequests(withIdentifiers: identifiers)
        center.removeDeliveredNotifications(withIdentifiers: identifiers)
    }
}
