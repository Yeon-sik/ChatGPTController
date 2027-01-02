import Foundation
import Security

// The app orders the favorite first and supplies an anonymous label unless names are enabled.
// Only the projected values below cross into the extension. No account or credential types.
struct WidgetAccount: Codable {
    let label: String
    var number: Int? = nil
    let fiveHour: Double?
    let weekly: Double?
    let resetAt: Date?
    let weeklyResetAt: Date?
    let credits: Int?
    let creditExpiry: Date?
    let observedAt: Date?
    let stale: Bool

    var historyAt: Date? {
        guard !stale, let observedAt = observedAt else { return nil }
        return [observedAt.addingTimeInterval(300), resetAt, weeklyResetAt, creditExpiry].compactMap { $0 }.min()
    }

    func current(at date: Date) -> Bool {
        guard let observedAt = observedAt, let end = historyAt else { return false }
        return observedAt <= date && date < end
    }

    fileprivate var sanitized: WidgetAccount {
        func percent(_ value: Double?) -> Double? {
            guard let value = value, value.isFinite, (0...100).contains(value) else { return nil }
            return value
        }
        let title = label.trimmingCharacters(in: .whitespacesAndNewlines)
        let privateLabel = title.contains("@") || title.contains("://") ||
            UUID(uuidString: title) != nil || title.rangeOfCharacter(from: .controlCharacters) != nil
        return WidgetAccount(
            label: privateLabel ? "" : String(title.prefix(32)),
            number: number,
            fiveHour: percent(fiveHour), weekly: percent(weekly),
            resetAt: resetAt, weeklyResetAt: weeklyResetAt,
            credits: credits.flatMap { $0 >= 0 ? $0 : nil }, creditExpiry: creditExpiry,
            observedAt: observedAt, stale: stale
        )
    }
}

struct WidgetSnapshot: Codable {
    let accounts: [WidgetAccount]
    let updatedAt: Date
    let source: String

    private static let file: URL? =
        FileManager.default.containerURL(
            forSecurityApplicationGroupIdentifier: "group.com.yeonsik.chatgptcontroller.mobile"
        )?.appendingPathComponent("fleet-widget-v1.json", isDirectory: false)

    static var hasSharedContainer: Bool { file != nil }

    private var projection: WidgetSnapshot? {
        guard source == "iPhone" || source == "노트북" else { return nil }
        return WidgetSnapshot(accounts: accounts.map { $0.sanitized }, updatedAt: updatedAt, source: source)
    }

    @discardableResult
    func save() -> Bool {
        guard let safe = projection else {
            Self.clear()
            return false
        }
        do {
            guard var url = Self.file else {
                // A re-signed build can lack App Groups. Use only a small anonymous
                // summary in the default group if iOS grants both targets access.
                let visible = safe.accounts.prefix(4).enumerated().map { index, account in
                    let number = account.label.range(of: #"^계정 [1-9][0-9]*$"#, options: .regularExpression)
                    return WidgetAccount(
                        label: number != nil ? account.label : "계정 \(index + 1)",
                        number: account.number,
                        fiveHour: account.fiveHour, weekly: account.weekly,
                        resetAt: account.resetAt, weeklyResetAt: account.weeklyResetAt,
                        credits: account.credits, creditExpiry: account.creditExpiry,
                        observedAt: account.observedAt, stale: account.stale
                    )
                }
                let anonymous = WidgetSnapshot(accounts: visible, updatedAt: updatedAt, source: source)
                return WidgetKeychain.save(try JSONEncoder().encode(anonymous))
            }
            let data = try JSONEncoder().encode(safe)
            try data.write(to: url, options: [.atomic, .completeFileProtectionUntilFirstUserAuthentication])
            var values = URLResourceValues()
            values.isExcludedFromBackup = true
            try url.setResourceValues(values)
            return true
        } catch {
            // Do not leave an earlier opt-in label in place after a failed privacy change.
            Self.clear()
            return false
        }
    }

    static func read() -> WidgetSnapshot? {
        let bytes: Data?
        if let file { bytes = try? Data(contentsOf: file) }
        else { bytes = WidgetKeychain.read() }
        guard let data = bytes,
              let snapshot = try? JSONDecoder().decode(Self.self, from: data) else { return nil }
        return snapshot.projection
    }

    static func clear() {
        if let url = file { try? FileManager.default.removeItem(at: url) }
        else { WidgetKeychain.clear() }
    }
}

/// Only the anonymous widget projection uses this exact service and account.
/// No session identifier, auth code, relay address, or provider response is stored here.
private enum WidgetKeychain {
    static var selector: [String: Any] {
        [kSecClass as String: kSecClassGenericPassword,
         kSecAttrService as String: "com.yeonsik.chatgptcontroller.mobile.widget.v1",
         kSecAttrAccount as String: "quota-summary",
         kSecAttrSynchronizable as String: false]
    }

    static func save(_ data: Data) -> Bool {
        let fields: [String: Any] = [
            kSecValueData as String: data,
            kSecAttrAccessible as String: kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly
        ]
        var result = SecItemUpdate(selector as CFDictionary, fields as CFDictionary)
        if result == errSecItemNotFound {
            result = SecItemAdd(selector.merging(fields) { _, new in new } as CFDictionary, nil)
        }
        if result != errSecSuccess { clear() }
        return result == errSecSuccess
    }

    static func read() -> Data? {
        var query = selector
        query[kSecReturnData as String] = true
        query[kSecMatchLimit as String] = kSecMatchLimitOne
        var value: CFTypeRef?
        guard SecItemCopyMatching(query as CFDictionary, &value) == errSecSuccess else { return nil }
        return value as? Data
    }

    static func clear() {
        SecItemDelete(selector as CFDictionary)
    }
}
