import SwiftUI

struct FleetCard: View {
    @EnvironmentObject private var fleet: FleetConnection
    let account: FleetAccount
    let now: Date
    let rename: () -> Void
    @State private var destructiveAction: Removal?

    private enum Removal: String { case logout = "로그아웃", remove = "이 기기에서 제거" }

    private var current: Bool { !fleet.cached && account.current(at: now) }

    private var status: String {
        if account.needsLogin { return "로그인 필요" }
        if account.localState == "Offline" { return "오프라인" }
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
                        HStack {
                            Text(account.plan ?? "요금제 미확인")
                            if account.id == fleet.pinnedID && !account.needsLogin {
                                Label("위젯", systemImage: "pin.fill")
                            }
                        }.font(.caption).foregroundStyle(.secondary)
                    }
                    Spacer()
                    Label(status, systemImage: current ? "checkmark.circle.fill" : "clock")
                        .font(.caption.weight(.medium))
                        .foregroundColor(current ? .teal : .secondary)
                }
                if account.needsLogin {
                    Text("이 계정의 사용량을 보려면 기기 로그인을 승인하세요.")
                        .font(.subheadline).foregroundStyle(.secondary)
                } else {
                    QuotaMeter(title: "5시간", window: account.fiveHour, now: now, current: current)
                    QuotaMeter(title: "주간", window: account.weekly, now: now, current: current)
                    creditInfo
                }
                if let date = account.lastSuccessAt {
                    Text("마지막 정상 조회 \(date.formatted(date: .abbreviated, time: .standard))")
                        .font(.caption).foregroundStyle(.secondary)
                }
            }
            .padding(.vertical, 6)
            Divider()
            HStack {
                if account.needsLogin {
                    Button(action: login) { Label("로그인", systemImage: "person.badge.key").frame(minHeight: 44) }
                } else {
                    Button { Task { await fleet.refresh(id: account.id) } } label: {
                        Label("새로고침", systemImage: "arrow.clockwise").frame(minHeight: 44)
                    }
                }
                Spacer()
                Menu {
                    Button(action: rename) { Label("이름 변경", systemImage: "pencil") }
                    if !account.needsLogin {
                        Button { fleet.pin(fleet.pinnedID == account.id ? nil : account.id) } label: {
                            Label(fleet.pinnedID == account.id ? "위젯 고정 해제" : "위젯에 우선 표시", systemImage: "pin")
                        }
                    }
                    if fleet.source == .phone {
                        if !account.needsLogin {
                            Button("다시 로그인", action: login)
                            Button("로그아웃", role: .destructive) { destructiveAction = .logout }
                        }
                        Button("이 기기에서 제거", role: .destructive) { destructiveAction = .remove }
                    }
                } label: {
                    Label("계정 관리", systemImage: "ellipsis.circle").frame(minHeight: 44)
                }
            }
            .buttonStyle(.borderless)
            .disabled(fleet.locked)
            .confirmationDialog("iPhone 계정 관리", isPresented: Binding(
                get: { destructiveAction != nil }, set: { if !$0 { destructiveAction = nil } }
            ), titleVisibility: .visible, presenting: destructiveAction) { action in
                Button(action.rawValue, role: .destructive) {
                    Task { await fleet.signOut(account.id, remove: action == .remove) }
                }
                Button("취소", role: .cancel) {}
            } message: { action in
                Text(action == .remove
                     ? "이 iPhone에 저장된 계정과 사용량 기록을 삭제합니다. ChatGPT 계정은 유지됩니다."
                     : "이 기기의 세션을 지우고 위젯에서 숨깁니다. 계정 이름과 이전 사용량 기록은 보관합니다.")
            }
        }
    }

    private func login() {
        Task { await fleet.beginLogin(name: account.name, existing: account.id) }
    }

    @ViewBuilder private var creditInfo: some View {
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
