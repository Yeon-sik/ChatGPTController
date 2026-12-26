import Foundation

// The app orders the favorite first and supplies an anonymous label unless names are enabled.
// Only the projected values below cross into the extension. No account or credential types.
struct WidgetAccount: Codable {
    let label: String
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

    private static var file: URL? {
        FileManager.default.containerURL(
            forSecurityApplicationGroupIdentifier: "group.com.yeonsik.chatgptcontroller.mobile"
        )?.appendingPathComponent("fleet-widget-v1.json", isDirectory: false)
    }

    private var projection: WidgetSnapshot? {
        guard source == "iPhone" || source == "노트북" else { return nil }
        return WidgetSnapshot(accounts: accounts.map { $0.sanitized }, updatedAt: updatedAt, source: source)
    }

    @discardableResult
    func save() -> Bool {
        guard var url = Self.file, let safe = projection else {
            Self.clear()
            return false
        }
        do {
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
        guard let url = file, let data = try? Data(contentsOf: url),
              let snapshot = try? JSONDecoder().decode(Self.self, from: data) else { return nil }
        return snapshot.projection
    }

    static func clear() {
        guard let url = file else { return }
        try? FileManager.default.removeItem(at: url)
    }
}
