import Foundation
import Security
import SwiftUI
import WidgetKit

// The optional relay holds a scoped read key, separate from all on-device provider sessions.
private struct Relay: Codable {
    let origin: URL
    let key: String

    init(address: String, key: String) throws {
        let text = address.trimmingCharacters(in: .whitespacesAndNewlines)
        guard var url = URLComponents(string: text), url.scheme?.lowercased() == "https",
              let host = url.host, !host.isEmpty, !host.contains("%"),
              url.user == nil, url.password == nil, url.query == nil, url.fragment == nil,
              url.path == "" || url.path == "/" else { throw FleetProblem.address }
        url.path = ""
        guard let origin = url.url else { throw FleetProblem.address }
        let secret = key.trimmingCharacters(in: .whitespacesAndNewlines)
        guard (32...128).contains(secret.utf8.count), Set(secret.utf8).count >= 12,
              secret.utf8.allSatisfy({ (65...90).contains($0) || (97...122).contains($0) ||
                  (48...57).contains($0) || $0 == 45 || $0 == 95 }) else { throw FleetProblem.key }
        self.origin = origin
        self.key = secret
    }

    func request(refresh: Bool, id: String? = nil) async throws -> FleetSnapshot {
        let base = origin.appendingPathComponent("api").appendingPathComponent("ios").appendingPathComponent("fleet")
        let endpoint = refresh ? base.appendingPathComponent("refresh") : base
        var request = URLRequest(url: endpoint, cachePolicy: .reloadIgnoringLocalCacheData, timeoutInterval: 40)
        request.setValue("Bearer " + key, forHTTPHeaderField: "Authorization")
        request.setValue("application/json", forHTTPHeaderField: "Accept")
        request.setValue("1", forHTTPHeaderField: "X-Experiment")
        if refresh {
            request.httpMethod = "POST"
            request.setValue("application/json", forHTTPHeaderField: "Content-Type")
            let body: [String:String] = id.map { ["id": $0] } ?? [:]
            request.httpBody = try JSONEncoder().encode(body)
        }

        let config = URLSessionConfiguration.ephemeral
        config.urlCache = nil
        config.httpCookieStorage = nil
        config.urlCredentialStorage = nil
        config.httpShouldSetCookies = false
        config.timeoutIntervalForResource = 45
        let session = URLSession(configuration: config, delegate: DenyRedirect(), delegateQueue: nil)
        defer { session.invalidateAndCancel() }
        let (data, response) = try await session.data(for: request)
        guard let http = response as? HTTPURLResponse else { throw FleetProblem.invalid }
        switch http.statusCode {
        case 200: break
        case 401, 403: throw FleetProblem.denied
        case 404, 405, 503: throw FleetProblem.unavailable
        case 409, 423: throw FleetProblem.busy
        case 429: throw FleetProblem.cooldown
        default: throw FleetProblem.offline
        }
        guard data.count <= 1_048_576, let result = try? FleetSnapshot.decode(data) else {
            throw FleetProblem.invalid
        }
        return result
    }
}

private final class DenyRedirect: NSObject, URLSessionTaskDelegate {
    func urlSession(_ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse,
                    newRequest request: URLRequest, completionHandler: @escaping (URLRequest?) -> Void) {
        completionHandler(nil)
    }
}

private struct SavedFleet: Codable {
    let relay: Relay
    var snapshot: FleetSnapshot
    var aliases: [String:String] = [:]
}

// A single Keychain item keeps the credential, aliases and cached observations scoped to the same host.
private enum DeviceVault {
    // The local signer appends its team ID to the bundle. This matches the
    // installed application-identifier and isolates sessions from the widget.
    static let privateGroup: String? = {
        let prefix = "com.yeonsik.chatgptcontroller.mobile."
        guard let bundle = Bundle.main.bundleIdentifier, bundle.hasPrefix(prefix) else { return nil }
        let team = String(bundle.dropFirst(prefix.count))
        guard team.range(of: "^[A-Z0-9]{10}$", options: .regularExpression) != nil else { return nil }
        return team + "." + bundle
    }()

    static var selector: [String:Any] {
        [kSecClass as String: kSecClassGenericPassword,
         kSecAttrService as String: "com.yeonsik.chatgptcontroller.mobile.fleet-reader.v1",
         kSecAttrAccount as String: "laptop"]
    }

    static func read() throws -> SavedFleet? {
        var query = selector
        query[kSecReturnData as String] = true
        query[kSecMatchLimit as String] = kSecMatchLimitOne
        var item: CFTypeRef?
        let status = SecItemCopyMatching(query as CFDictionary, &item)
        if status == errSecItemNotFound { return nil }
        guard status == errSecSuccess, let data = item as? Data,
              let result = try? JSONDecoder().decode(SavedFleet.self, from: data) else { throw FleetProblem.storage }
        return result
    }

    static func write(_ value: SavedFleet) throws {
        var fields: [String:Any] = [
            kSecValueData as String: try JSONEncoder().encode(value),
            kSecAttrAccessible as String: kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly
        ]
        if let privateGroup { fields[kSecAttrAccessGroup as String] = privateGroup }
        var status = SecItemUpdate(selector as CFDictionary, fields as CFDictionary)
        if status == errSecItemNotFound {
            status = SecItemAdd(selector.merging(fields) { _, new in new } as CFDictionary, nil)
        }
        guard status == errSecSuccess else { throw FleetProblem.storage }
    }

    static func clear() throws {
        let status = SecItemDelete(selector as CFDictionary)
        guard status == errSecSuccess || status == errSecItemNotFound else { throw FleetProblem.storage }
    }
}

enum FleetSource: String {
    case phone, relay
    var label: String { self == .phone ? "iPhone" : "노트북" }
    var pinKey: String { "fleet.widget.pin." + rawValue }
}

@MainActor
final class FleetConnection: ObservableObject {
    private let direct = DirectFleet(privateGroup: DeviceVault.privateGroup)
    @Published private var saved: SavedFleet?
    @Published private var phone: FleetSnapshot?
    @Published private(set) var source: FleetSource
    @Published private(set) var pending: DirectFleet.Approval?
    @Published private(set) var cancellingLogin = false
    @Published private(set) var busy = false
    @Published private(set) var message: String?
    @Published private(set) var cached = true
    @Published private(set) var alerts = FleetAlerts.enabled
    @Published private(set) var widgetNames = UserDefaults.standard.bool(forKey: "fleet.widget.names")
    @Published private(set) var widgetRefresh = UserDefaults.standard.bool(forKey: "fleet.widget.background")
    @Published private(set) var widgetProblem = false
    @Published private(set) var pinnedID: String?

    var snapshot: FleetSnapshot? { source == .phone ? phone : saved?.snapshot }
    var accounts: [FleetAccount] { snapshot?.accounts ?? [] }
    var address: String? { saved?.relay.origin.absoluteString }
    var connected: Bool { source == .phone ? accounts.contains { !$0.needsLogin } : saved != nil }
    var locked: Bool { busy || pending != nil }
    var backgroundEnabled: Bool { alerts || widgetRefresh }
    var widgetAccounts: [FleetAccount] { accounts.filter { !$0.needsLogin } }

    init() {
        let defaults = UserDefaults.standard
        let mode = FleetSource(rawValue: defaults.string(forKey: "fleet.source") ?? "") ?? .phone
        source = mode
        pinnedID = defaults.string(forKey: mode.pinKey)
        if mode == .relay { loadRelay() }
    }

    private func loadRelay() {
        do { saved = try DeviceVault.read() }
        catch { message = FleetProblem.storage.localizedDescription }
    }

    func title(_ account: FleetAccount) -> String {
        source == .phone ? account.name : (saved?.aliases[account.id] ?? account.name)
    }

    func select(_ next: FleetSource) async {
        guard !locked, next != source else { return }
        BackgroundRefreshScheduler.cancel()
        FleetAlerts.resetBaseline()
        source = next
        UserDefaults.standard.set(next.rawValue, forKey: "fleet.source")
        pinnedID = UserDefaults.standard.string(forKey: next.pinKey)
        phone = nil
        saved = nil
        cached = true
        message = nil
        publishWidget()
        if next == .phone {
            await restoreIfNeeded()
        } else {
            loadRelay()
            publishWidget()
        }
    }

    func restoreIfNeeded() async {
        guard source == .phone, phone == nil, !locked else { return }
        await refresh()
    }

    func beginLogin(name: String, existing: String? = nil) async {
        guard source == .phone, !locked, phone != nil else { return }
        busy = true
        message = nil
        defer { busy = false }
        do {
            pending = try await direct.start(name: name, existing: existing)
        } catch {
            message = error.localizedDescription
        }
    }

    func finishLogin(approved: Bool) async {
        guard !busy, let approval = pending else { return }
        defer {
            pending = nil
            cancellingLogin = false
        }
        if approved {
            FleetAlerts.resetBaseline()
            await performPhone(.complete(approval))
        } else {
            await performPhone(.cancel(approval))
        }
    }

    func cancelActiveRequest() {
        guard busy, source == .phone else { return }
        if pending != nil { cancellingLogin = true }
        direct.cancelActive()
    }

    func signOut(_ id: String, remove: Bool) async {
        guard !locked, source == .phone else { return }
        FleetAlerts.resetBaseline()
        await performPhone(remove ? .remove(id) : .logout(id))
    }

    func rename(_ id: String, to value: String) async {
        guard !locked else { return }
        let text = String(value.trimmingCharacters(in: .whitespacesAndNewlines).prefix(48))
        if source == .phone {
            await performPhone(.rename(id, text))
            return
        }
        guard var next = saved else { return }
        next.aliases[id] = text.isEmpty ? nil : text
        do {
            try DeviceVault.write(next)
            saved = next
            message = nil
            publishWidget()
        } catch { message = FleetProblem.storage.localizedDescription }
    }

    @discardableResult
    private func performPhone(_ action: DirectFleet.Action) async -> Bool {
        guard !busy, source == .phone else { return false }
        busy = true
        message = nil
        defer { busy = false }
        let eligible = Set(widgetAccounts.map(\.id))
        do {
            let fresh = try await direct.perform(action)
            guard !Task.isCancelled else { return false }
            phone = fresh
            cached = false
            publishWidget()
            let targets: [FleetAccount]
            switch action {
            case .query(let id):
                targets = fresh.accounts.filter { account in
                    if let id { return account.id == id }
                    return eligible.contains(account.id)
                }
            case .complete(let approval):
                if cancellingLogin { return false }
                targets = fresh.accounts.filter { $0.id == approval.id }
            case .restore: targets = widgetAccounts
            default: return true
            }
            await FleetAlerts.observe(fresh)
            let ok = targets.allSatisfy { $0.status == "CONNECTED" && !$0.stale }
            if !ok { message = "최신 한도를 확인하지 못한 계정이 있습니다. 계정별 상태를 확인하세요." }
            return ok
        } catch {
            guard !Task.isCancelled else { return false }
            if let failure = error as? DirectFleet.Failure, failure == .storage { phone = nil }
            cached = true
            message = error.localizedDescription
            publishWidget()
            return false
        }
    }

    func connect(address: String, key: String) async -> Bool {
        guard !locked, source == .relay else { return false }
        busy = true
        message = nil
        defer { busy = false }
        do {
            let relay = try Relay(address: address, key: key)
            let snapshot = try await relay.request(refresh: false)
            try Task.checkCancellation()
            let sameHost = relay.origin == saved?.relay.origin
            let next = SavedFleet(relay: relay, snapshot: snapshot, aliases: sameHost ? saved?.aliases ?? [:] : [:])
            try DeviceVault.write(next)
            if !sameHost {
                FleetAlerts.resetBaseline()
                pinnedID = nil
                UserDefaults.standard.removeObject(forKey: source.pinKey)
            }
            saved = next
            cached = true
            publishWidget()
            return true
        } catch {
            message = (error as? FleetProblem ?? .offline).localizedDescription
            return false
        }
    }

    @discardableResult
    func refresh(id: String? = nil) async -> Bool {
        guard !locked else { return false }
        if source == .phone {
            return await performPhone(phone == nil ? .restore : .query(id))
        }
        guard var next = saved else { return false }
        busy = true
        message = nil
        defer { busy = false }
        do {
            let snapshot = try await next.relay.request(refresh: true, id: id)
            try Task.checkCancellation()
            next.snapshot = snapshot
            next.aliases = next.aliases.filter { alias in snapshot.accounts.contains { $0.id == alias.key } }
            try DeviceVault.write(next)
            saved = next
            cached = false
            publishWidget()
            await FleetAlerts.observe(snapshot)
            let targets = snapshot.accounts.filter { id == nil || $0.id == id }
            let ok = !targets.isEmpty && targets.allSatisfy { $0.status == "CONNECTED" && !$0.stale }
            if !ok { message = targets.isEmpty ? "노트북에서 조회할 프로필을 지정하세요." : "일부 계정의 최신 한도를 확인하지 못했습니다." }
            return ok
        } catch {
            guard !Task.isCancelled else { return false }
            cached = true
            message = (error as? FleetProblem ?? .offline).localizedDescription
            publishWidget()
            return false
        }
    }

    func setAlerts(_ enabled: Bool) async {
        guard !locked, !enabled || connected else { return }
        busy = true
        defer { busy = false }
        alerts = await FleetAlerts.setEnabled(enabled)
        if enabled && !alerts { message = "iPhone 설정에서 알림 권한을 확인하세요." }
        if alerts, let snapshot, !cached { await FleetAlerts.observe(snapshot) }
        BackgroundRefreshScheduler.schedule(self)
    }

    func unlink() {
        guard !locked, source == .relay else { return }
        do {
            try DeviceVault.clear()
            FleetAlerts.resetBaseline()
            BackgroundRefreshScheduler.cancel()
            saved = nil
            pinnedID = nil
            UserDefaults.standard.removeObject(forKey: source.pinKey)
            message = nil
            cached = true
            publishWidget()
        } catch { message = FleetProblem.storage.localizedDescription }
    }

    func pin(_ id: String?) {
        guard !locked else { return }
        pinnedID = id
        UserDefaults.standard.set(id, forKey: source.pinKey)
        publishWidget()
    }

    func setWidgetNames(_ enabled: Bool) {
        widgetNames = enabled
        UserDefaults.standard.set(enabled, forKey: "fleet.widget.names")
        publishWidget()
    }

    func setWidgetRefresh(_ enabled: Bool) {
        widgetRefresh = enabled
        UserDefaults.standard.set(enabled, forKey: "fleet.widget.background")
        BackgroundRefreshScheduler.schedule(self)
    }

    private func publishWidget() {
        defer { WidgetCenter.shared.reloadAllTimelines() }
        widgetProblem = false
        guard let snapshot else {
            WidgetSnapshot.clear()
            return
        }
        var projection: [WidgetAccount] = []
        for (index, account) in accounts.enumerated() where !account.needsLogin {
            let item = WidgetAccount(
                label: widgetNames && WidgetSnapshot.hasSharedContainer ? title(account) : "계정 \(index + 1)",
                number: index + 1,
                fiveHour: account.fiveHour?.remaining, weekly: account.weekly?.remaining,
                resetAt: account.fiveHour?.exactReset, weeklyResetAt: account.weekly?.exactReset,
                credits: account.credits?.available, creditExpiry: account.credits?.upcoming(at: Date()).first,
                observedAt: account.lastSuccessAt,
                stale: cached || !account.current(at: Date())
            )
            if account.id == pinnedID { projection.insert(item, at: 0) }
            else { projection.append(item) }
        }
        if let pinnedID, !widgetAccounts.contains(where: { $0.id == pinnedID }) {
            self.pinnedID = nil
            UserDefaults.standard.removeObject(forKey: source.pinKey)
        }
        guard !projection.isEmpty else {
            WidgetSnapshot.clear()
            return
        }
        widgetProblem = !WidgetSnapshot(accounts: projection, updatedAt: snapshot.capturedAt,
                                        source: source.label).save()
    }
}
