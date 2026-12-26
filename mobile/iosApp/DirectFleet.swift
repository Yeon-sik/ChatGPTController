import Foundation
import FleetShared

/// Keep Kotlin objects and the one-use approval strictly in the foreground app.
@MainActor
final class DirectFleet {
    struct Approval {
        let id: String
        fileprivate let isNew: Bool
        fileprivate let authorization: DeviceCodeAuthorization
        let url: URL
        var code: String { authorization.userCode }
    }

    enum Action {
        case restore, query(String?), complete(Approval), cancel(Approval)
        case rename(String, String), logout(String), remove(String)
    }

    enum Failure: LocalizedError {
        case login, disabled, unavailable, invalidName, storage

        var errorDescription: String? {
            switch self {
            case .login: return "기기 로그인을 시작하지 못했습니다. 네트워크와 계정의 기기 인증 허용 여부를 확인하세요."
            case .disabled: return "이 계정에서는 기기 코드 로그인을 사용할 수 없습니다."
            case .unavailable: return "iPhone에서 사용량을 확인하지 못했습니다. 잠시 후 다시 시도하세요."
            case .invalidName: return "표시 이름을 확인하세요. 빈 이름은 저장할 수 없습니다."
            case .storage: return "iPhone 보안 저장소를 읽거나 변경하지 못했습니다. 잠금 해제 후 계정을 다시 불러오세요."
            }
        }
    }

    private let session: IosFleetSession
    init(privateGroup: String?) {
        session = IosFleetSession(privateGroup: privateGroup)
    }
    private var coordinator: MobileFleetCoordinator { session.coordinator }

    func cancelActive() { session.cancelActive() }

    func start(name: String, existing: String?) async throws -> Approval {
        let started: MobileFleetLoginStart? = await withCheckedContinuation { continuation in
            coordinator.beginAccountLogin(displayName: name, existingProfileId: existing) { result, _ in
                continuation.resume(returning: result)
            }
        }
        guard let started, started.succeeded, let id = started.profileId,
              let auth = started.authorization, !auth.userCode.isEmpty,
              auth.verificationUrl == "https://auth.openai.com/codex/device",
              let url = URL(string: auth.verificationUrl) else {
            if let id = started?.profileId {
                let _: MobileFleetSnapshot? = await withCheckedContinuation { continuation in
                    coordinator.cancelAccountLogin(profileId: id) { value, _ in
                        continuation.resume(returning: value)
                    }
                }
            }
            if started?.failure?.kind.name == "DeviceCodeDisabled" { throw Failure.disabled }
            throw Failure.login
        }
        return Approval(id: id, isNew: existing == nil, authorization: auth, url: url)
    }

    func perform(_ action: Action) async throws -> FleetSnapshot {
        let coordinator = self.coordinator
        var result: MobileFleetSnapshot? = await withCheckedContinuation { continuation in
            let finish: (MobileFleetSnapshot?, Error?) -> Void = { snapshot, _ in
                continuation.resume(returning: snapshot)
            }
            switch action {
            case .restore:
                session.read(restore: true, profileId: nil, completionHandler: finish)
            case .query(let id):
                // Querying normally lets KMP renew a session only when required.
                session.read(restore: false, profileId: id, completionHandler: finish)
            case .complete(let approval):
                session.approve(profileId: approval.id, authorization: approval.authorization, completionHandler: finish)
            case .cancel(let approval):
                coordinator.cancelAccountLogin(profileId: approval.id, completionHandler: finish)
            case .rename(let id, let name):
                coordinator.renameAccount(profileId: id, displayName: name) { changed, _ in
                    continuation.resume(returning: changed?.boolValue == true ? coordinator.currentSnapshot() : nil)
                }
            case .logout(let id):
                coordinator.logoutAccount(profileId: id, completionHandler: finish)
            case .remove(let id):
                coordinator.removeAccount(profileId: id, completionHandler: finish)
            }
        }
        // Wait for the cancelled Kotlin operation to release its account mutex
        // before undoing an unfinished login. Never remove a pre-existing profile.
        if result == nil, case .complete(let approval) = action {
            result = await withCheckedContinuation { continuation in
                if approval.isNew {
                    coordinator.removeAccount(profileId: approval.id) { value, _ in
                        continuation.resume(returning: value)
                    }
                } else {
                    coordinator.cancelAccountLogin(profileId: approval.id) { value, _ in
                        continuation.resume(returning: value)
                    }
                }
            }
        }
        guard let result else {
            if case .rename = action { throw Failure.invalidName }
            throw Failure.unavailable
        }
        guard result.storageError == nil else { throw Failure.storage }
        let accounts = result.accounts.map(Self.project)
        guard Set(accounts.map(\.id)).count == accounts.count,
              accounts.allSatisfy({ !$0.id.isEmpty && $0.valid }) else { throw Failure.unavailable }
        return FleetSnapshot(capturedAt: Date(), accounts: accounts)
    }

    private static func project(_ value: MobileFleetAccount) -> FleetAccount {
        let state = value.authState.name
        let signedOut = state == "LoginRequired" || state == "AuthenticationRequired"
        let quota = signedOut ? nil : value.snapshot
        let hasWindow = quota?.fiveHour != nil || quota?.weekly != nil
        let connected = state == "Connected" && value.error == nil && hasWindow
        let stamp = signedOut ? nil : value.lastSuccessfulQueryAtUnixSeconds?.int64Value
        return FleetAccount(
            id: value.profileId, name: value.displayName, plan: quota?.planType?.capitalized,
            status: connected ? "CONNECTED" : (signedOut ? "UNKNOWN" : "ERROR"),
            stale: !connected || value.isStale, lastSuccessAt: stamp.flatMap(date),
            fiveHour: quota?.fiveHour.map(window), weekly: quota?.weekly.map(window),
            credits: quota?.resetCredits.map(credits), localState: state
        )
    }

    private static func date(_ epoch: Int64) -> Date? {
        guard (1...253402300799).contains(epoch) else { return nil }
        return Date(timeIntervalSince1970: TimeInterval(epoch))
    }

    private static func window(_ item: FleetQuotaWindow) -> FleetWindow {
        let timing: String
        switch item.resetTimingState.name {
        case "Exact": timing = "EXACT"
        case "NotStartedUnknown": timing = "NOT_STARTED"
        default: timing = "UNKNOWN"
        }
        return FleetWindow(used: item.usedPercent?.doubleValue, remaining: item.remainingPercent?.doubleValue,
                           resetAt: item.resetsAtUnixSeconds.flatMap { date($0.int64Value) }, timing: timing)
    }

    private static func credits(_ item: FleetResetCredits) -> FleetCredits {
        let precise = ISO8601DateFormatter()
        precise.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        let seconds = ISO8601DateFormatter()
        let expiries = (item.credits ?? []).compactMap { credit -> Date? in
            guard let raw = credit.expiresAt else { return nil }
            if let seconds = Int64(raw) { return date(seconds) }
            return precise.date(from: raw) ?? seconds.date(from: raw)
        }
        return FleetCredits(available: item.availableCount?.intValue, expiries: expiries)
    }
}
