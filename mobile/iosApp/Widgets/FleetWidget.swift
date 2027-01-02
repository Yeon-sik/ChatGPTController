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
        let now = Date()
        let snapshot = context.isPreview ? preview(at: now) : WidgetSnapshot.read()
        completion(FleetEntry(date: now, snapshot: snapshot))
    }

    private func preview(at now: Date) -> WidgetSnapshot {
        let samples: [(Double, Double, Int)] = [(76, 48, 2), (35, 82, 1), (92, 65, 0), (58, 27, 3)]
        let accounts = samples.enumerated().map { index, sample in
            WidgetAccount(label: "계정 \(index + 1)", number: index + 1,
                          fiveHour: sample.0, weekly: sample.1,
                          resetAt: now.addingTimeInterval(7200), weeklyResetAt: now.addingTimeInterval(86400),
                          credits: sample.2, creditExpiry: nil, observedAt: now, stale: false)
        }
        return WidgetSnapshot(accounts: accounts, updatedAt: now, source: "iPhone")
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

private struct LargeHome: View {
    let accounts: [WidgetAccount]
    let date: Date

    var body: some View {
        VStack(spacing: 8) {
            ForEach(0..<((accounts.count + 1) / 2), id: \.self) { row in
                HStack(spacing: 8) {
                    ForEach(0..<2, id: \.self) { column in
                        let index = row * 2 + column
                        if index < accounts.count {
                            QuotaCard(account: accounts[index], index: index, date: date)
                        }
                    }
                }
            }
        }
        .privacySensitive()
    }
}

private struct QuotaCard: View {
    let account: WidgetAccount
    let index: Int
    let date: Date

    // Android FleetWidgetCardMeter and fleet_widget_card_0...3.
    private static let backgrounds: [Color] = [
        Color(red: 1, green: 205/255, blue: 210/255),
        Color(red: 1, green: 224/255, blue: 178/255),
        Color(red: 1, green: 245/255, blue: 157/255),
        Color(red: 200/255, green: 230/255, blue: 201/255)
    ]
    private let ink = Color(red: 28/255, green: 28/255, blue: 30/255)

    var body: some View {
        VStack(alignment: .leading, spacing: 5) {
            HStack(spacing: 4) {
                Text(account.title(index)).font(.system(size: 14, weight: .bold))
                Spacer(minLength: 0)
                Text(account.status(at: date)).font(.system(size: 10))
            }
            Spacer(minLength: 0)
            meter("5시간", account.fiveHour)
            meter("주간", account.weekly)
            Spacer(minLength: 0)
            Text("초기화권 \(account.credits.map { "\($0)개" } ?? "—")")
                .font(.system(size: 12, weight: .medium))
            Text("5시간 초기화 \(resetText(account.resetAt, at: date))")
                .font(.system(size: 10))
        }
        .lineLimit(1)
        .minimumScaleFactor(0.72)
        .monospacedDigit()
        .foregroundStyle(ink)
        .padding(10)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .leading)
        .background(Self.backgrounds[index], in: RoundedRectangle(cornerRadius: 16, style: .continuous))
    }

    private func meter(_ title: String, _ value: Double?) -> some View {
        VStack(spacing: 3) {
            HStack(spacing: 4) {
                Text(title)
                Spacer(minLength: 0)
                Text(percent(value)).fontWeight(.semibold)
            }
            .font(.system(size: 12))
            if let value {
                GeometryReader { proxy in
                    Capsule().fill(ink.opacity(0.2))
                        .overlay(alignment: .leading) {
                            Capsule().fill(ink).frame(width: proxy.size.width * CGFloat(value / 100))
                        }
                }
                .frame(height: 4)
                .accessibilityHidden(true)
            }
        }
        .accessibilityElement(children: .combine)
        .accessibilityLabel("\(title) 잔여 \(percent(value))")
    }
}

private struct AccountTable: View {
    let accounts: [WidgetAccount]
    let date: Date
    let family: WidgetFamily

    private var small: Bool { family == .systemSmall }

    var body: some View {
        VStack(spacing: 0) {
            row("계정", "5시간", "주간", status: "조회", header: true)
                .foregroundStyle(.secondary)
                .font(.system(size: small ? 10 : 12, weight: .medium))
            ForEach(accounts.indices, id: \.self) { index in
                let item = accounts[index]
                Divider()
                row(item.title(index), percent(item.fiveHour), percent(item.weekly),
                    status: item.status(at: date))
                .font(.system(size: small ? 11 : 14, weight: .semibold))
                .foregroundColor(item.current(at: date) ? .primary : .secondary)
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

private struct LockQuota: View {
    let account: WidgetAccount
    let date: Date
    let family: WidgetFamily

    private var credits: String { account.credits.map { "\($0)" } ?? "—" }
    private var marker: String { account.current(at: date) ? "" : "◷ " }
    private var fiveHour: String { account.fiveHour.map { percent($0) } ?? "—" }
    private var weekly: String { account.weekly.map { percent($0) } ?? "—" }

    var body: some View {
        Group {
            switch family {
            case .accessoryInline:
                Text("\(marker)5h \(fiveHour) · 7d \(weekly) · 권 \(credits)")
            case .accessoryCircular:
                VStack(spacing: 1) {
                    Text("\(marker)5h \(fiveHour)")
                    Text("7d \(weekly)")
                    Text("권 \(credits)")
                }
                .font(.system(size: 10, weight: .semibold))
            default:
                VStack(alignment: .leading, spacing: 3) {
                    Text("\(marker)5시간 잔여 \(fiveHour)")
                    Text("주간 잔여 \(weekly)")
                    Text("초기화권 \(account.credits.map { "\($0)개" } ?? "—")")
                }
                .font(.caption.weight(.semibold))
            }
        }
        .lineLimit(1)
        .minimumScaleFactor(0.7)
        .monospacedDigit()
        .privacySensitive()
        .accessibilityElement(children: .combine)
        .accessibilityLabel("5시간 잔여 \(fiveHour), 주간 잔여 \(weekly), 초기화권 \(credits), \(account.status(at: date))")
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
            if accessory {
                // The home screen can be pinned. The Lock Screen uses the original account order.
                let first = visible.min { ($0.number ?? Int.max) < ($1.number ?? Int.max) } ?? account
                LockQuota(account: first, date: now, family: family)
            } else if family == .systemLarge {
                LargeHome(accounts: visible, date: now)
            } else {
                AccountTable(accounts: visible, date: now, family: family)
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
        .description("홈 화면은 최대 4개 계정의 잔여 한도를, 잠금 화면은 첫 계정의 한도와 초기화권을 표시합니다.")
        .supportedFamilies([.systemSmall, .systemMedium, .systemLarge,
                            .accessoryInline, .accessoryRectangular, .accessoryCircular])
    }
}
