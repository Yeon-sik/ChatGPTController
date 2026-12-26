import Foundation
import Security
import SwiftUI

// The phone holds one scoped relay credential. It never handles a provider session or admin password.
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
        let fields: [String:Any] = [
            kSecValueData as String: try JSONEncoder().encode(value),
            kSecAttrAccessible as String: kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly
        ]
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

@MainActor
final class FleetConnection: ObservableObject {
    @Published private var saved: SavedFleet?
    @Published private(set) var busy = false
    @Published private(set) var message: String?
    @Published private(set) var cached = true
    @Published private(set) var alerts = FleetAlerts.enabled

    var snapshot: FleetSnapshot? { saved?.snapshot }
    var address: String? { saved?.relay.origin.absoluteString }
    var connected: Bool { saved != nil }

    init() {
        do { saved = try DeviceVault.read() }
        catch { message = FleetProblem.storage.localizedDescription }
    }

    func title(_ account: FleetAccount) -> String { saved?.aliases[account.id] ?? account.name }

    func rename(_ id: String, to value: String) {
        guard !busy, var next = saved else { return }
        let text = String(value.trimmingCharacters(in: .whitespacesAndNewlines).prefix(48))
        next.aliases[id] = text.isEmpty ? nil : text
        do { try DeviceVault.write(next); saved = next; message = nil }
        catch { message = FleetProblem.storage.localizedDescription }
    }

    func connect(address: String, key: String) async -> Bool {
        guard !busy else { return false }
        busy = true
        message = nil
        defer { busy = false }
        do {
            let relay = try Relay(address: address, key: key)
            // Verify the key with a cache-only read before persisting it.
            let snapshot = try await relay.request(refresh: false)
            try Task.checkCancellation()
            let sameHost = relay.origin == saved?.relay.origin
            let next = SavedFleet(relay: relay, snapshot: snapshot, aliases: sameHost ? saved?.aliases ?? [:] : [:])
            try DeviceVault.write(next)
            if !sameHost {
                FleetAlerts.clear()
                BackgroundRefreshScheduler.cancel()
                alerts = false
            }
            saved = next
            cached = true
            return true
        } catch {
            message = (error as? FleetProblem ?? .offline).localizedDescription
            return false
        }
    }

    @discardableResult
    func refresh(id: String? = nil) async -> Bool {
        guard !busy, var next = saved else { return false }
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
            await FleetAlerts.observe(snapshot)
            let targets = snapshot.accounts.filter { id == nil || $0.id == id }
            let ok = !targets.isEmpty && targets.allSatisfy { $0.status == "CONNECTED" && !$0.stale }
            if !ok { message = targets.isEmpty ? "노트북에서 조회할 프로필을 지정하세요." : "일부 계정의 최신 한도를 확인하지 못했습니다." }
            return ok
        } catch {
            cached = true
            message = (error as? FleetProblem ?? .offline).localizedDescription
            return false
        }
    }

    func setAlerts(_ enabled: Bool) async {
        guard connected, !busy else { return }
        busy = true
        defer { busy = false }
        alerts = await FleetAlerts.setEnabled(enabled)
        if enabled && !alerts { message = "iPhone 설정에서 알림 권한을 확인하세요." }
        if alerts, let snapshot, !cached { await FleetAlerts.observe(snapshot) }
    }

    func unlink() {
        guard !busy else { return }
        do {
            try DeviceVault.clear()
            FleetAlerts.clear()
            BackgroundRefreshScheduler.cancel()
            saved = nil
            alerts = false
            message = nil
            cached = true
        } catch { message = FleetProblem.storage.localizedDescription }
    }
}
