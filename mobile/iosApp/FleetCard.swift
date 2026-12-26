import SwiftUI

struct FleetCard: View {
    @EnvironmentObject private var fleet: FleetConnection
    let account: FleetAccount
    let now: Date
    let rename: () -> Void

    private var current: Bool { !fleet.cached && account.current(at: now) }

    private var status: String {
        if account.status == "ERROR" { return "조회 실패" }
        if account.lastSuccessAt == nil { return "미조회" }
        return current ? "최근 확인" : "이전 기록"
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            VStack(alignment: .leading, spacing: 18) {
                HStack(alignment: .top) {
                    VStack(alignment: .leading, spacing: 4) {
                        Text(fleet.title(account)).font(.headline).privacySensitive()
                        Text(account.plan ?? "요금제 미확인").font(.subheadline).foregroundStyle(.secondary)
                    }
                    Spacer()
                    Label(status, systemImage: current ? "checkmark.circle.fill" : "clock")
                        .font(.caption.weight(.medium))
                        .foregroundColor(current ? .teal : .secondary)
                }
                QuotaMeter(title: "5시간", window: account.fiveHour, now: now, current: current)
                QuotaMeter(title: "주간", window: account.weekly, now: now, current: current)
                if let credits = account.credits {
                    DisclosureGroup {
                        let upcoming = credits.upcoming(at: now)
                        if upcoming.isEmpty {
                            Text("앞으로의 만료 시각이 확인되지 않았습니다.").foregroundStyle(.secondary)
                        }
                        ForEach(upcoming.indices, id: \.self) { index in
                            HStack {
                                Text("만료")
                                Spacer()
                                Text(upcoming[index], format: .dateTime.month().day().hour().minute())
                                    .foregroundColor(upcoming[index].timeIntervalSince(now) <= 86400 ? .orange : .primary)
                            }
                        }
                    } label: {
                        LabeledContent("초기화권", value: credits.available.map { "\($0)개" } ?? "UNKNOWN")
                    }
                    .font(.subheadline)
                } else {
                    LabeledContent("초기화권", value: "UNKNOWN").font(.subheadline)
                }
                if let date = account.lastSuccessAt {
                    Text("마지막 정상 조회 \(date.formatted(date: .abbreviated, time: .standard))")
                        .font(.caption).foregroundStyle(.secondary)
                }
            }
            .padding(.vertical, 6)
            Divider()
            HStack {
                Button { Task { await fleet.refresh(id: account.id) } } label: {
                    Label("새로고침", systemImage: "arrow.clockwise").frame(minHeight: 44)
                }
                Spacer()
                Button(action: rename) { Text("이름 변경").frame(minHeight: 44) }
            }
            .buttonStyle(.borderless)
            .disabled(fleet.busy)
        }
    }
}

private struct QuotaMeter: View {
    let title: String
    let window: FleetWindow?
    let now: Date
    let current: Bool

    private func percent(_ value: Double?) -> String {
        guard let value else { return "UNKNOWN" }
        return value.formatted(.number.precision(.fractionLength(0...1))) + "%"
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            LabeledContent {
                Text(percent(window?.remaining)).font(.headline.monospacedDigit())
            } label: {
                Text(title + (current ? " 잔여" : " 잔여 기록")).font(.subheadline.weight(.medium))
            }
            if let remaining = window?.remaining {
                ProgressView(value: remaining, total: 100)
                    .tint(current ? Color.teal : Color.secondary)
                    .accessibilityLabel(title + " 잔여 한도")
                    .accessibilityValue(percent(remaining))
            }
            Text("사용 \(percent(window?.used)) · \(window?.resetLabel(at: now) ?? "초기화 시각 미확인")")
                .font(.caption).monospacedDigit().foregroundStyle(.secondary)
            if let reset = window?.exactReset {
                Text(reset, format: .dateTime.month().day().hour().minute().second().timeZone())
                    .font(.caption).foregroundStyle(.secondary)
            }
        }
    }
}
