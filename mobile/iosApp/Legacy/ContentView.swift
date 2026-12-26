import SwiftUI
import UIKit
import FleetShared

struct ContentView: View {
    private enum LoginLaunchMode: Equatable {
        case thisDevice
        case linkShare
    }

    private struct LoginRequest {
        let displayName: String
        let existingProfileId: String?
    }

    private struct SharePayload: Identifiable {
        let id = UUID()
        let linkShare: DeviceCodeLinkShare
    }

    @Environment(\.scenePhase) private var scenePhase
    @State private var coordinator = MobileFleetRuntime.shared.createCoordinator(context: nil)
    @State private var snapshot: MobileFleetSnapshot?
    @State private var status = "계정 복원 중..."
    @State private var displayName = ""
    @State private var loginRequest: LoginRequest?
    @State private var pendingProfileId: String?
    @State private var pendingAuthorization: DeviceCodeAuthorization?
    @State private var pendingLaunchMode: LoginLaunchMode?
    @State private var sharePayload: SharePayload?
    @State private var loginInProgress = false
    @State private var accountToRemove: MobileFleetAccount?
    @State private var accountToRename: MobileFleetAccount?
    @State private var renameText = ""

    var body: some View {
        NavigationStack {
            List {
                Section("Account Fleet") {
                    Text("모바일이 독립 OAuth session으로 ChatGPT/Codex 한도를 직접 조회합니다.")
                        .font(.footnote)
                        .foregroundStyle(.secondary)
                    TextField("표시 이름", text: $displayName)
                    Button("+ 계정 추가") {
                        requestLogin(displayName: displayName, existingProfileId: nil)
                    }
                    Button("전체 새로고침") {
                        refreshAll()
                    }
                    Text(status)
                        .font(.footnote)
                        .foregroundStyle(.secondary)
                }

                if let authorization = pendingAuthorization {
                    Section("로그인 승인") {
                        Text("Verification URL")
                            .font(.caption)
                        Text(authorization.verificationUrl)
                            .font(.footnote)
                            .textSelection(.enabled)
                        Text("One-time code: \(authorization.userCode)")
                            .font(.headline)
                        if pendingLaunchMode == .linkShare {
                            Text("보안: 공유되는 내용에는 링크만 있습니다. 이 코드는 누구에게도 보내지 말고, 링크를 연 브라우저에 직접 입력하세요.")
                                .font(.footnote)
                                .foregroundStyle(.red)
                        } else {
                            Text("보안: 이 일회용 코드는 이 기기에만 표시됩니다.")
                                .font(.footnote)
                                .foregroundStyle(.secondary)
                        }
                        Button("연결 확인") {
                            completeLogin()
                        }
                        .disabled(loginInProgress)
                        Button("인증 취소", role: .destructive) {
                            cancelLogin()
                        }
                        .disabled(loginInProgress)
                    }
                }

                Section("계정") {
                    if let accounts = snapshot?.accounts, !accounts.isEmpty {
                        ForEach(accounts, id: \.profileId) { account in
                            accountCard(account)
                        }
                    } else {
                        Text("등록된 계정이 없습니다.")
                            .foregroundStyle(.secondary)
                    }
                }
            }
            .navigationTitle("Account Fleet")
            .confirmationDialog(
                "ChatGPT 계정 연결",
                isPresented: Binding(
                    get: { loginRequest != nil },
                    set: { if !$0 { loginRequest = nil } }
                ),
                presenting: loginRequest
            ) { _ in
                Button("이 기기에서 로그인") {
                    startLogin(mode: .thisDevice)
                }
                Button("링크 공유") {
                    startLogin(mode: .linkShare)
                }
                Button("취소", role: .cancel) {}
            } message: { _ in
                Text("링크 공유에는 URL만 포함됩니다. 일회용 코드는 이 앱에만 표시되고, 브라우저에 직접 입력해야 합니다.")
            }
            .confirmationDialog(
                "계정을 제거할까요?",
                isPresented: Binding(
                    get: { accountToRemove != nil },
                    set: { if !$0 { accountToRemove = nil } }
                ),
                presenting: accountToRemove
            ) { account in
                Button("계정 제거", role: .destructive) {
                    remove(account)
                }
                Button("취소", role: .cancel) {}
            } message: { _ in
                Text("모바일 secure credential도 함께 제거됩니다.")
            }
            .alert(
                "표시 이름 변경",
                isPresented: Binding(
                    get: { accountToRename != nil },
                    set: { if !$0 { accountToRename = nil } }
                ),
                presenting: accountToRename
            ) { account in
                TextField("표시 이름", text: $renameText)
                Button("저장") {
                    rename(account, name: renameText)
                }
                Button("취소", role: .cancel) {}
            } message: { _ in
                Text("credential과 계정 ID는 변경하지 않습니다.")
            }
        }
        .sheet(item: $sharePayload) { payload in
            DeviceCodeLinkShareSheet(linkShare: payload.linkShare)
        }
        .onAppear { restore() }
        .onChange(of: scenePhase) { phase in
            if phase == .active,
               pendingAuthorization != nil,
               pendingLaunchMode == .thisDevice,
               !loginInProgress {
                completeLogin()
            }
        }
    }

    @ViewBuilder
    private func accountCard(_ account: MobileFleetAccount) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            Text(account.displayName)
                .font(.headline)
            Text(statusLabel(account))
                .font(.subheadline)
                .foregroundStyle(account.isStale ? .orange : .secondary)
            if let fleetSnapshot = account.snapshot {
                Text(windowLine("5시간", fleetSnapshot.fiveHour, stale: account.isStale))
                Text(windowLine("주간", fleetSnapshot.weekly, stale: account.isStale))
                Text("reset credit: \(formatCreditCount(fleetSnapshot.resetCredits))")
                    .font(.footnote)
            } else {
                Text("quota 정보 없음")
                    .foregroundStyle(.secondary)
            }
            if let error = account.error {
                Text("상태: \(error.safeMessage)")
                    .font(.footnote)
                    .foregroundStyle(.red)
            }
            HStack {
                Button("새로고침") { refresh(account) }
                Button("이름 변경") {
                    renameText = account.displayName
                    accountToRename = account
                }
                Button("재로그인") {
                    requestLogin(displayName: account.displayName, existingProfileId: account.profileId)
                }
                Button("로그아웃") { logout(account) }
                Button("제거", role: .destructive) { accountToRemove = account }
            }
            .buttonStyle(.bordered)
        }
        .padding(.vertical, 6)
    }

    private func restore() {
        status = "계정 복원 및 조회 중..."
        coordinator.restoreAndQuery { restored, _ in
            DispatchQueue.main.async {
                snapshot = restored
                status = restored == nil ? "보안 저장소를 읽지 못했습니다." : "계정 복원 및 조회 완료"
            }
        }
    }

    private func requestLogin(displayName: String, existingProfileId: String?) {
        let name = displayName.trimmingCharacters(in: .whitespacesAndNewlines)
        loginRequest = LoginRequest(
            displayName: name.isEmpty ? "모바일 계정" : name,
            existingProfileId: existingProfileId
        )
    }

    private func startLogin(mode: LoginLaunchMode) {
        guard let request = loginRequest else { return }
        loginRequest = nil
        status = "기기 코드 인증을 준비하는 중..."
        coordinator.beginAccountLogin(
            displayName: request.displayName,
            existingProfileId: request.existingProfileId
        ) { started, _ in
            DispatchQueue.main.async {
                guard let started,
                      started.succeeded,
                      let authorization = started.authorization,
                      let profileId = started.profileId else {
                    status = "로그인 실패"
                    return
                }
                pendingProfileId = profileId
                pendingAuthorization = authorization
                pendingLaunchMode = mode
                if mode == .thisDevice {
                    status = "브라우저에서 승인한 뒤 앱으로 돌아오세요."
                    if let url = URL(string: authorization.verificationUrl) {
                        UIApplication.shared.open(url)
                    }
                } else {
                    sharePayload = SharePayload(linkShare: authorization.linkShare())
                    status = "공유한 링크를 원하는 계정의 브라우저에서 열고, 이 화면의 코드를 직접 입력한 뒤 연결 확인을 누르세요."
                }
            }
        }
    }

    private func clearPendingLogin() {
        pendingProfileId = nil
        pendingAuthorization = nil
        pendingLaunchMode = nil
    }

    private func cancelLogin() {
        guard let profileId = pendingProfileId, !loginInProgress else { return }
        status = "인증을 취소하는 중..."
        coordinator.cancelAccountLogin(profileId: profileId) { updated, _ in
            DispatchQueue.main.async {
                snapshot = updated
                clearPendingLogin()
                status = "인증을 취소했습니다. 일회용 코드는 저장되지 않았습니다."
            }
        }
    }

    private func completeLogin() {
        guard let profileId = pendingProfileId,
              let authorization = pendingAuthorization,
              !loginInProgress else { return }
        loginInProgress = true
        status = "승인 상태를 확인하는 중..."
        coordinator.completeAccountLogin(
            profileId: profileId,
            authorization: authorization
        ) { updated, _ in
            DispatchQueue.main.async {
                loginInProgress = false
                snapshot = updated
                clearPendingLogin()
                let state = updated?.accounts.first(where: { $0.profileId == profileId })
                    .map { String(describing: $0.authState).lowercased() }
                status = state == "connected"
                    ? "로그인 및 Account Fleet 조회 완료"
                    : "로그인 실패"
            }
        }
    }

    private func refresh(_ account: MobileFleetAccount) {
        status = "계정 새로고침 중..."
        coordinator.refreshAccount(profileId: account.profileId) { updated, _ in
            DispatchQueue.main.async {
                snapshot = updated
                status = "새로고침 완료"
            }
        }
    }

    private func rename(_ account: MobileFleetAccount, name: String) {
        let normalized = name.trimmingCharacters(in: .whitespacesAndNewlines)
        accountToRename = nil
        coordinator.renameAccount(profileId: account.profileId, displayName: normalized) { changed, _ in
            DispatchQueue.main.async {
                status = changed ? "표시 이름을 변경했습니다." : "표시 이름은 1~80자로 입력해야 합니다."
                if changed {
                    snapshot = coordinator.currentSnapshot()
                }
            }
        }
    }

    private func logout(_ account: MobileFleetAccount) {
        coordinator.logoutAccount(profileId: account.profileId) { updated, _ in
            DispatchQueue.main.async {
                snapshot = updated
                status = "로그아웃했습니다. 다시 로그인하면 모바일 session을 새로 만듭니다."
            }
        }
    }

    private func refreshAll() {
        status = "전체 계정 새로고침 중..."
        coordinator.refreshAll { updated, _ in
            DispatchQueue.main.async {
                snapshot = updated
                status = "전체 새로고침 완료"
            }
        }
    }

    private func remove(_ account: MobileFleetAccount) {
        accountToRemove = nil
        coordinator.removeAccount(profileId: account.profileId) { updated, _ in
            DispatchQueue.main.async {
                snapshot = updated
                status = "계정을 제거했습니다."
            }
        }
    }

    private func formatCreditCount(_ credits: FleetResetCredits?) -> String {
        guard let count = credits?.availableCount else { return "정보 없음" }
        let expiry = credits?.credits?
            .compactMap { $0.expiresAt }
            .first
            .map { " · 만료 \(String(describing: $0))" } ?? ""
        return "\(String(describing: count))\(expiry)"
    }

    private func formatCountdown(_ target: Int64) -> String {
        let seconds = target - Int64(Date().timeIntervalSince1970)
        if seconds <= 0 { return "이미 지남" }
        let days = seconds / 86_400
        let hours = (seconds % 86_400) / 3_600
        let minutes = (seconds % 3_600) / 60
        let remainingSeconds = seconds % 60
        if days > 0 { return "\(days)일 \(hours)시간 후" }
        if hours > 0 { return "\(hours)시간 \(minutes)분 후" }
        if minutes > 0 { return "\(minutes)분 \(remainingSeconds)초 후" }
        return "\(remainingSeconds)초 후"
    }

    private func statusLabel(_ account: MobileFleetAccount) -> String {
        let raw = String(describing: account.authState).lowercased()
        let base: String
        if raw.contains("loginrequired") {
            base = "로그인 필요"
        } else if raw.contains("connecting") {
            base = "로그인 확인 중"
        } else if raw.contains("connected") {
            base = "정상 연결"
        } else if raw.contains("refreshing") {
            base = "인증 갱신 중"
        } else if raw.contains("authenticationrequired") {
            base = "재로그인 필요"
        } else if raw.contains("offline") {
            base = "네트워크 확인 필요"
        } else if raw.contains("apifailure") {
            base = "응답 해석 실패"
        } else {
            base = "상태 확인 필요"
        }
        return account.isStale ? "\(base) · 마지막 snapshot" : base
    }

    private func windowLine(
        _ label: String,
        _ window: FleetQuotaWindow?,
        stale: Bool
    ) -> String {
        guard let window else { return "\(label): 정보 없음" }
        let remaining = window.remainingPercent.map { String(describing: $0) } ?? "정보 없음"
        let used = window.usedPercent.map { String(describing: $0) } ?? "정보 없음"
        let timing = String(describing: window.resetTimingState).lowercased()
        let reset: String
        if timing.contains("notstartedunknown") {
            reset = "reset 미확정"
        } else {
            reset = window.resetsAtUnixSeconds.map { formatCountdown($0) } ?? "미확정"
        }
        let prefix = stale ? "마지막 확인 " : ""
        return "\(label): \(prefix)잔여 \(remaining) · 사용 \(used) · reset \(reset)"
    }
}