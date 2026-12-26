import Foundation
import SwiftUI
import WidgetKit

private struct FleetEntry: TimelineEntry {
    let date: Date
    let snapshot: WidgetSnapshot?
}

private struct FleetProvider: TimelineProvider {
    func placeholder(in context: Context) -> FleetEntry {
        FleetEntry(date: Date(), snapshot: nil)
    }

    func getSnapshot(in context: Context, completion: @escaping (FleetEntry) -> Void) {
        completion(FleetEntry(date: Date(), snapshot: context.isPreview ? nil : WidgetSnapshot.read()))
    }

    func getTimeline(in context: Context, completion: @escaping (Timeline<FleetEntry>) -> Void) {
        let now = Date()
        let snapshot = WidgetSnapshot.read()
        var dates: Set<Date> = [now]
        // These entries retire old readings, never refill a quota or query a provider.
        if let snapshot = snapshot {
            for account in snapshot.accounts.prefix(4) {
                if let end = account.historyAt, end > now { dates.insert(end) }
            }
            if let first = snapshot.accounts.first {
                for reset in [first.resetAt, first.weeklyResetAt].compactMap({ $0 }) where reset > now {
                    dates.insert(reset)
                }
            }
        }
        let entries = dates.sorted().map { FleetEntry(date: $0, snapshot: snapshot) }
        // The host asks WidgetCenter to reload after every write and unlink.
        // Retry a missing cache later in case the phone has not yet been unlocked after reboot.
        let policy: TimelineReloadPolicy = snapshot == nil ? .after(now.addingTimeInterval(3600)) : .never
        completion(Timeline(entries: entries, policy: policy))
    }
}

private func percent(_ value: Double?) -> String {
    guard let value = value else { return "UNKNOWN" }
    return value.formatted(.number.precision(.fractionLength(0...1))) + "%"
}

private func resetText(_ date: Date?, at now: Date) -> String {
    guard let date = date else { return "시각 미확인" }
    if date <= now { return "경과 · 재조회" }
    return date.formatted(.dateTime.month(.twoDigits).day(.twoDigits).hour().minute())
}

private extension WidgetAccount {
    func status(at now: Date) -> String {
        if observedAt == nil { return "미확인" }
        return current(at: now) ? "최근 확인" : "이전 기록"
    }

    func title(_ index: Int) -> String {
        label.isEmpty ? "계정 \(index + 1)" : label
    }
}

private struct QuotaLine: View {
    let title: String
    let remaining: Double?
    let current: Bool

    var body: some View {
        VStack(alignment: .leading, spacing: 4) {
            HStack(spacing: 3) {
                Text(title).font(.caption)
                Spacer(minLength: 1)
                Text(percent(remaining)).font(.subheadline.weight(.semibold)).monospacedDigit()
            }
            if let remaining = remaining {
                ProgressView(value: remaining, total: 100)
                    .tint(current ? Color.teal : Color.secondary)
                    .accessibilityHidden(true)
            }
        }
        .lineLimit(1)
        .minimumScaleFactor(0.8)
        .accessibilityElement(children: .combine)
        .accessibilityLabel("\(title) 잔여 \(percent(remaining))")
    }
}

private struct HomeQuota: View {
    let snapshot: WidgetSnapshot
    let account: WidgetAccount
    let date: Date
    let family: WidgetFamily

    var body: some View {
        ViewThatFits(in: .vertical) {
            if family == .systemLarge && snapshot.accounts.count == 1 {
                VStack(alignment: .leading, spacing: 19) {
                    heading
                    meter("5시간 잔여", account.fiveHour, account.resetAt)
                    meter("주간 잔여", account.weekly, account.weeklyResetAt)
                    Divider()
                    metadata
                }
                .fixedSize(horizontal: false, vertical: true)
            }
            if family != .systemSmall {
                detail.fixedSize(horizontal: false, vertical: true)
            }
            compact
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .leading)
        .lineLimit(1)
        .monospacedDigit()
        .privacySensitive()
    }

    private var heading: some View {
        HStack(spacing: 5) {
            Text(account.title(0)).font(.subheadline.weight(.semibold))
            Spacer(minLength: 0)
            Text(account.status(at: date))
                .font(.caption2.weight(.medium))
                .foregroundStyle(.secondary)
                .layoutPriority(1)
        }
    }

    private var compact: some View {
        VStack(alignment: .leading, spacing: 7) {
            heading
            QuotaLine(title: "5시간", remaining: account.fiveHour, current: account.current(at: date))
            QuotaLine(title: "주간", remaining: account.weekly, current: account.current(at: date))
            ViewThatFits(in: .horizontal) {
                Text("5시간 초기화 \(resetText(account.resetAt, at: date))")
                Text("초기화 \(resetText(account.resetAt, at: date))")
            }
            .font(.caption2)
            .foregroundStyle(.secondary)
        }
    }

    private var detail: some View {
        VStack(alignment: .leading, spacing: 10) {
            heading
            HStack(spacing: 12) {
                meter("5시간 잔여", account.fiveHour, account.resetAt)
                Divider()
                meter("주간 잔여", account.weekly, account.weeklyResetAt)
            }
            metadata
        }
    }

    private var metadata: some View {
        HStack(spacing: 6) {
            Text(snapshot.source)
            if let observed = account.observedAt {
                Text(observed, format: .dateTime.month(.twoDigits).day(.twoDigits).hour().minute())
            } else {
                Text("조회 시각 미확인")
            }
            Spacer(minLength: 0)
            Text("초기화권 \(account.credits.map { "\($0)개" } ?? "UNKNOWN")")
        }
        .font(.caption2)
        .foregroundStyle(.secondary)
        .minimumScaleFactor(0.85)
    }

    private func meter(_ title: String, _ value: Double?, _ reset: Date?) -> some View {
        VStack(alignment: .leading, spacing: 7) {
            QuotaLine(title: title, remaining: value, current: account.current(at: date))
            Text("초기화 \(resetText(reset, at: date))")
                .font(.caption2)
                .minimumScaleFactor(0.8)
                .foregroundStyle(.secondary)
        }
        .frame(maxWidth: .infinity)
    }

}

private struct AccountTable: View {
    let accounts: [WidgetAccount]
    let date: Date
    let family: WidgetFamily

    private var small: Bool { family == .systemSmall }
    private var large: Bool { family == .systemLarge }

    var body: some View {
        VStack(spacing: 0) {
            row("계정", "5시간", "주간", status: "조회", header: true)
                .foregroundStyle(.secondary)
                .font(.system(size: small ? 10 : 12, weight: .medium))
            ForEach(accounts.indices, id: \.self) { index in
                let item = accounts[index]
                Divider()
                VStack(alignment: .leading, spacing: 4) {
                    row(item.title(index), percent(item.fiveHour), percent(item.weekly),
                        status: item.status(at: date))
                        .font(.system(size: small ? 11 : 14, weight: .semibold))
                        .foregroundColor(item.current(at: date) ? .primary : .secondary)
                    if large {
                        Text("5시간 초기화 \(resetText(item.resetAt, at: date)) · 초기화권 \(item.credits.map { "\($0)개" } ?? "UNKNOWN")")
                            .font(.caption2).foregroundStyle(.secondary)
                    }
                }
                .frame(maxHeight: .infinity)
                .accessibilityElement(children: .combine)
                .accessibilityLabel("\(item.title(index)), 5시간 잔여 \(percent(item.fiveHour)), 주간 잔여 \(percent(item.weekly)), \(item.status(at: date))")
            }
        }
        .lineLimit(1)
        .minimumScaleFactor(0.65)
        .monospacedDigit()
        .privacySensitive()
    }

    private func row(_ name: String, _ fiveHour: String, _ weekly: String,
                     status: String, header: Bool = false) -> some View {
        HStack(spacing: small ? 3 : 8) {
            Text(name)
                .frame(maxWidth: .infinity, alignment: .leading)
            Text(fiveHour).frame(width: small ? 39 : 62, alignment: .trailing)
            Text(weekly).frame(width: small ? 39 : 62, alignment: .trailing)
            if !small {
                Text(status).frame(width: 62, alignment: .trailing)
                    .font(.caption2).foregroundStyle(.secondary)
            } else if !header && status != "최근 확인" {
                Image(systemName: "clock").font(.system(size: 9))
            } else {
                Color.clear.frame(width: 9, height: 9)
            }
        }
    }
}

private struct LockAccounts: View {
    let accounts: [WidgetAccount]
    let date: Date

    var body: some View {
        VStack(alignment: .leading, spacing: 2) {
            Text("5시간 잔여 · ◷ 이전 기록").font(.caption2)
            Grid(alignment: .leading, horizontalSpacing: 6, verticalSpacing: 2) {
                ForEach(0..<((accounts.count + 1) / 2), id: \.self) { row in
                    GridRow {
                        ForEach(0..<2, id: \.self) { column in
                            let index = row * 2 + column
                            if index < accounts.count {
                                let item = accounts[index]
                                let label = String(item.number ?? index + 1)
                                Text("\(label) · \(percent(item.fiveHour))\(item.current(at: date) ? "" : " ◷")")
                                    .font(.caption.weight(.semibold))
                                    .accessibilityLabel("계정 \(label), 5시간 잔여 \(percent(item.fiveHour)), \(item.status(at: date))")
                            }
                        }
                    }
                }
            }
        }
        .monospacedDigit().lineLimit(1).minimumScaleFactor(0.65).privacySensitive()
    }
}

private struct LockQuota: View {
    let account: WidgetAccount
    let date: Date
    let family: WidgetFamily

    // Never render a profile label on the Lock Screen, even if Home Screen names are enabled.
    @ViewBuilder var body: some View {
        switch family {
        case .accessoryInline:
            Text("\(account.status(at: date)) · 5h \(percent(account.fiveHour)) · 7d \(percent(account.weekly))")
        case .accessoryCircular:
            if let remaining = account.fiveHour {
                Gauge(value: remaining, in: 0...100) {
                    Text(account.current(at: date) ? "5h" : "5h 이전")
                } currentValueLabel: {
                    Text(percent(remaining)).minimumScaleFactor(0.65)
                }
                .gaugeStyle(.accessoryCircular)
                .accessibilityLabel("5시간 잔여 \(account.status(at: date))")
                .accessibilityValue(percent(remaining))
            } else {
                Image(systemName: "questionmark.circle")
                    .accessibilityLabel("5시간 잔여 UNKNOWN")
            }
        default:
            VStack(alignment: .leading, spacing: 2) {
                Text("\(account.status(at: date)) · 잔여 한도").font(.caption2)
                Text("5h \(percent(account.fiveHour)) · 7d \(percent(account.weekly))")
                    .font(.caption.weight(.semibold)).monospacedDigit()
                Text("5시간 초기화 \(resetText(account.resetAt, at: date))").font(.caption2)
            }
            .lineLimit(1)
            .minimumScaleFactor(0.8)
        }
    }
}

private struct FleetWidgetView: View {
    @Environment(\.widgetFamily) private var family
    let entry: FleetEntry

    private var accessory: Bool {
        family == .accessoryInline || family == .accessoryCircular || family == .accessoryRectangular
    }

    @ViewBuilder var body: some View {
        if #available(iOS 17.0, *) {
            content.containerBackground(for: .widget) { Color(uiColor: .systemBackground) }
        } else if accessory {
            content
        } else {
            content.padding(13).background(Color(uiColor: .systemBackground))
        }
    }

    @ViewBuilder private var content: some View {
        if let snapshot = entry.snapshot, let account = snapshot.accounts.first {
            let now = max(entry.date, Date())
            let visible = Array(snapshot.accounts.prefix(4))
            if family == .accessoryRectangular && visible.count > 1 {
                LockAccounts(accounts: visible, date: now)
            } else if accessory {
                LockQuota(account: account, date: now, family: family).privacySensitive()
            } else if visible.count > 1 {
                AccountTable(accounts: visible, date: now, family: family)
            } else {
                HomeQuota(snapshot: snapshot, account: account, date: now, family: family)
            }
        } else if family == .accessoryCircular {
            Image(systemName: "questionmark.circle").accessibilityLabel("한도 UNKNOWN")
        } else if family == .accessoryInline {
            Text("한도 UNKNOWN")
        } else {
            VStack(alignment: .leading, spacing: 5) {
                Text("한도 UNKNOWN").font(.headline)
                Text("앱에서 새로고침하세요.").font(.caption).foregroundStyle(.secondary)
            }
        }
    }
}

@main
struct FleetWidget: Widget {
    var body: some WidgetConfiguration {
        StaticConfiguration(kind: "com.yeonsik.chatgptcontroller.mobile.fleet", provider: FleetProvider()) { entry in
            FleetWidgetView(entry: entry)
        }
        .configurationDisplayName("계정 한도")
        .description("홈 화면에 최대 4개 계정의 5시간·주간 잔여 한도를 표시합니다.")
        .supportedFamilies([.systemSmall, .systemMedium, .systemLarge,
                            .accessoryInline, .accessoryRectangular, .accessoryCircular])
    }
}
