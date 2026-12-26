import SwiftUI

struct ContentView: View {
    @EnvironmentObject private var fleet: FleetConnection
    @Environment(\.scenePhase) private var phase
    @State private var settings = false
    @State private var renaming: FleetAccount?
    @State private var alias = ""

    var body: some View {
        NavigationStack {
            List {
                Section {
                    if fleet.connected {
                        LabeledContent("연결 대상", value: fleet.address ?? "—")
                            .font(.footnote).privacySensitive()
                        if let date = fleet.snapshot?.capturedAt {
                            LabeledContent("서버 기록", value: date.formatted(date: .abbreviated, time: .standard))
                                .font(.footnote)
                        }
                        Button {
                            Task { await fleet.refresh() }
                        } label: {
                            HStack {
                                Label("전체 새로고침", systemImage: "arrow.clockwise")
                                Spacer()
                                if fleet.busy { ProgressView() }
                            }.frame(minHeight: 44)
                        }
                        .disabled(fleet.busy)
                    } else {
                        Label("노트북의 Codex 한도 연결", systemImage: "laptopcomputer.and.iphone")
                            .font(.headline)
                        Text("읽기 전용 키로 계정별 5시간·주간 잔여량과 초기화 예정 시각을 확인합니다.")
                            .foregroundStyle(.secondary)
                        Button("노트북 연결") { settings = true }.frame(minHeight: 44)
                    }
                    if let message = fleet.message {
                        Text(message).font(.footnote).foregroundStyle(.secondary)
                    }
                } footer: {
                    if fleet.connected {
                        Text("Codex 한도 기준입니다. 5분이 지나거나 초기화 예정 시각이 되면 기록으로 표시합니다.")
                    }
                }

                if let accounts = fleet.snapshot?.accounts {
                    if accounts.isEmpty {
                        Text("전체 새로고침을 눌러 보세요. 계정이 없으면 노트북의 프로필 설정을 확인하세요.")
                            .foregroundStyle(.secondary)
                    }
                    ForEach(accounts) { account in
                        Section {
                            TimelineView(.periodic(from: .now, by: 1)) { tick in
                                FleetCard(account: account, now: tick.date) {
                                    alias = fleet.title(account)
                                    renaming = account
                                }
                            }
                        }
                    }
                }
            }
            .navigationTitle("계정 한도")
            .refreshable { if fleet.connected { await fleet.refresh() } }
            .toolbar {
                ToolbarItem(placement: .navigationBarTrailing) {
                    Button { settings = true } label: {
                        Image(systemName: "gearshape").frame(minWidth: 44, minHeight: 44)
                    }.accessibilityLabel("연결 설정")
                }
            }
            .alert("이 iPhone에서 쓸 이름", isPresented: Binding(
                get: { renaming != nil }, set: { if !$0 { renaming = nil } }
            ), presenting: renaming) { account in
                TextField("표시 이름", text: $alias)
                Button("저장") { fleet.rename(account.id, to: alias) }
                Button("취소", role: .cancel) {}
            } message: { _ in Text("비우면 노트북에서 받은 기본 이름을 사용합니다.") }
        }
        .sheet(isPresented: $settings) { ConnectionSettings() }
        .overlay {
            if phase != .active {
                Color(uiColor: .systemBackground).ignoresSafeArea()
                    .overlay(Image(systemName: "lock.fill").foregroundStyle(.secondary))
            }
        }
    }
}

private struct ConnectionSettings: View {
    @EnvironmentObject private var fleet: FleetConnection
    @Environment(\.dismiss) private var dismiss
    @Environment(\.scenePhase) private var phase
    @State private var address = ""
    @State private var key = ""
    @State private var confirmUnlink = false

    var body: some View {
        NavigationStack {
            Form {
                Section {
                    TextField("https://노트북의-전용-주소", text: $address)
                        .textInputAutocapitalization(.never)
                        .keyboardType(.URL)
                        .autocorrectionDisabled()
                    SecureField("iOS 전용 조회 키", text: $key)
                        .textInputAutocapitalization(.never)
                        .autocorrectionDisabled()
                        .privacySensitive()
                    Button(fleet.connected ? "연결 변경" : "연결 확인") {
                        Task {
                            let accepted = await fleet.connect(address: address, key: key)
                            key = ""
                            if accepted {
                                dismiss()
                                await fleet.refresh()
                            }
                        }
                    }
                    .disabled(fleet.busy || key.isEmpty || address.isEmpty)
                    if let message = fleet.message {
                        Text(message).font(.footnote).foregroundStyle(.secondary)
                    }
                } header: { Text("실험 노트북") } footer: {
                    Text("신뢰하는 노트북의 HTTPS 주소를 확인하세요. 관리자 비밀번호나 ChatGPT 인증 정보를 입력하지 마세요.")
                }
                if fleet.connected {
                    Section {
                        Toggle("5시간 한도 회복 알림", isOn: Binding(
                            get: { fleet.alerts },
                            set: { value in
                                Task {
                                    await fleet.setAlerts(value)
                                    BackgroundRefreshScheduler.schedule(fleet)
                                }
                            }
                        )).disabled(fleet.busy)
                    } footer: {
                        Text("켜면 iOS에 백그라운드 갱신을 요청합니다. 실행 시각은 시스템이 정합니다. 첫 조회는 비교 기준으로만 사용합니다.")
                    }
                    Section {
                        Button("연결 해제", role: .destructive) { confirmUnlink = true }
                            .disabled(fleet.busy)
                    } footer: {
                        Text("이 기기의 조회 키, 표시 이름과 한도 기록을 지웁니다. 노트북의 계정은 유지됩니다.")
                    }
                }
            }
            .navigationTitle("연결 설정")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .confirmationAction) {
                    Button("닫기") { dismiss() }.disabled(fleet.busy)
                }
            }
            .confirmationDialog("이 기기의 연결을 해제할까요?", isPresented: $confirmUnlink) {
                Button("연결 해제", role: .destructive) { fleet.unlink(); if !fleet.connected { dismiss() } }
                Button("취소", role: .cancel) {}
            }
            .onAppear { address = fleet.address ?? "" }
            .onDisappear { key = "" }
            .interactiveDismissDisabled(fleet.busy)
        }
        .overlay { if phase != .active { Color(uiColor: .systemBackground).ignoresSafeArea() } }
    }
}
