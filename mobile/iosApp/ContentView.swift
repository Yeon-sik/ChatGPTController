import SwiftUI

struct ContentView: View {
    @EnvironmentObject private var fleet: FleetConnection
    @Environment(\.scenePhase) private var phase
    @State private var settings = false
    @State private var adding = false
    @State private var renaming: FleetAccount?
    @State private var alias = ""

    var body: some View {
        NavigationStack {
            List {
                Section {
                    Picker("조회 위치", selection: Binding(
                        get: { fleet.source },
                        set: { next in Task { await fleet.select(next) } }
                    )) {
                        Text("iPhone 단독").tag(FleetSource.phone)
                        Text("노트북").tag(FleetSource.relay)
                    }
                    .pickerStyle(.segmented)
                    .disabled(fleet.locked)
                    sourceActions
                    if let message = fleet.message {
                        Label(message, systemImage: "exclamationmark.circle")
                            .font(.footnote).foregroundStyle(.secondary)
                    }
                    if fleet.widgetProblem {
                        Text("위젯용 기록을 저장하지 못했습니다. 잠금 해제 후 다시 조회하세요.")
                            .font(.footnote).foregroundStyle(.secondary)
                    }
                } footer: {
                    if !fleet.accounts.isEmpty {
                        Text("Codex 한도 기준입니다. 조회 후 5분이 지나거나 초기화 시각이 되면 이전 기록으로 표시합니다.")
                    }
                }

                ForEach(fleet.accounts) { account in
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
            .navigationTitle("계정 한도")
            .refreshable { if fleet.connected { await fleet.refresh() } }
            .toolbar {
                ToolbarItem(placement: .navigationBarTrailing) {
                    Button { settings = true } label: {
                        Image(systemName: "gearshape").frame(minWidth: 44, minHeight: 44)
                    }
                    .disabled(fleet.locked)
                    .accessibilityLabel("위젯 및 연결 설정")
                }
            }
            .alert("iPhone에 계정 추가", isPresented: $adding) {
                TextField("표시 이름", text: $alias)
                Button("기기 코드 받기") {
                    let name = String(alias.trimmingCharacters(in: .whitespacesAndNewlines).prefix(48))
                    Task { await fleet.beginLogin(name: name) }
                }
                Button("취소", role: .cancel) {}
            } message: {
                Text("Android와 같은 Codex 기기 인증을 사용합니다. 이 조회 경로는 제3자 앱에 대한 공식 지원이 확인되지 않아 변경되거나 제한될 수 있습니다.")
            }
            .alert("이 iPhone에서 쓸 이름", isPresented: Binding(
                get: { renaming != nil }, set: { if !$0 { renaming = nil } }
            ), presenting: renaming) { account in
                TextField("표시 이름", text: $alias)
                Button("저장") {
                    let name = alias
                    Task { await fleet.rename(account.id, to: name) }
                }
                Button("취소", role: .cancel) {}
            } message: { _ in
                Text(fleet.source == .phone ? "계정을 구분할 별명을 입력하세요." : "비우면 노트북의 기본 이름을 사용합니다.")
            }
        }
        .sheet(isPresented: $settings) { ConnectionSettings() }
        .sheet(isPresented: Binding(get: { fleet.pending != nil }, set: { _ in })) {
            DeviceApprovalView().interactiveDismissDisabled()
        }
        .overlay {
            if phase != .active {
                Color(uiColor: .systemBackground).ignoresSafeArea()
                    .overlay(Image(systemName: "lock.fill").foregroundStyle(.secondary))
            }
        }
    }

    @ViewBuilder private var sourceActions: some View {
        if fleet.source == .phone {
            if fleet.snapshot == nil {
                if fleet.busy {
                    ProgressView("계정 불러오는 중")
                } else {
                    Button("계정 다시 불러오기") { Task { await fleet.restoreIfNeeded() } }
                }
            } else {
                if fleet.accounts.isEmpty {
                    Label("iPhone에서 직접 조회", systemImage: "iphone")
                        .font(.headline)
                    Text("브라우저에서 계정을 승인하면 노트북 없이 5시간·주간 잔여 한도와 초기화 시각을 확인할 수 있습니다.")
                        .font(.subheadline).foregroundStyle(.secondary)
                }
                Button {
                    alias = "계정 \(fleet.accounts.count + 1)"
                    adding = true
                } label: {
                    HStack {
                        Label("ChatGPT 계정 추가", systemImage: "person.badge.plus")
                        Spacer()
                        if fleet.busy && !fleet.connected { ProgressView() }
                    }.frame(minHeight: 44)
                }
                .disabled(fleet.locked)
            }
        } else if let address = fleet.address {
            LabeledContent("연결 대상", value: address).font(.footnote).privacySensitive()
            if let date = fleet.snapshot?.capturedAt {
                LabeledContent("서버 기록", value: date.formatted(date: .abbreviated, time: .standard))
                    .font(.footnote)
            }
        } else {
            Text("연결한 노트북의 프로필을 읽기 전용으로 조회합니다. iPhone 계정은 따로 보관됩니다.")
                .font(.subheadline).foregroundStyle(.secondary)
            Button("노트북 연결") { settings = true }.frame(minHeight: 44)
        }
        if fleet.connected {
            Button {
                Task { await fleet.refresh() }
            } label: {
                HStack {
                    Label("전체 새로고침", systemImage: "arrow.clockwise")
                    Spacer()
                    if fleet.busy { ProgressView() }
                }.frame(minHeight: 44)
            }
            .disabled(fleet.locked)
        }
    }
}

private struct DeviceApprovalView: View {
    @EnvironmentObject private var fleet: FleetConnection
    @Environment(\.scenePhase) private var phase

    var body: some View {
        NavigationStack {
            Form {
                if let approval = fleet.pending {
                    Section {
                        Text("iPhone 또는 PC에서 로그인할 계정을 확인하고 아래 일회용 코드를 직접 입력하세요.")
                        if phase == .active {
                            Text(approval.code)
                                .font(.title2.monospaced().weight(.semibold))
                                .frame(maxWidth: .infinity)
                                .privacySensitive()
                        }
                        Link(destination: approval.url) {
                            Label("이 iPhone에서 로그인", systemImage: "iphone")
                        }
                        ShareLink(item: approval.url) {
                            Label("PC에서 열 링크 공유", systemImage: "square.and.arrow.up")
                        }
                        Text(verbatim: approval.url.absoluteString)
                            .font(.footnote).foregroundStyle(.secondary).textSelection(.enabled)
                    } footer: {
                        Text("공유되는 항목은 OpenAI 인증 주소뿐입니다. 일회용 코드는 누구에게도 보내지 마세요.")
                    }
                    Section {
                        if fleet.busy {
                            ProgressView(fleet.cancellingLogin ? "취소 중" : "승인 확인 중")
                            Button("확인 중단", role: .cancel) { fleet.cancelActiveRequest() }
                                .disabled(fleet.cancellingLogin)
                        } else {
                            Button("승인 완료 · 사용량 조회") { Task { await fleet.finishLogin(approved: true) } }
                            Button("로그인 취소", role: .cancel) { Task { await fleet.finishLogin(approved: false) } }
                        }
                    } footer: {
                        Text("브라우저에서 승인한 뒤 앱으로 돌아와 확인하세요. 승인 전에는 확인이 지연될 수 있습니다.")
                    }
                }
            }
            .navigationTitle("기기 로그인")
            .navigationBarTitleDisplayMode(.inline)
        }
        .overlay { if phase != .active { Color(uiColor: .systemBackground).ignoresSafeArea() } }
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
                    if !fleet.widgetAccounts.isEmpty {
                        Picker("우선 계정", selection: Binding(
                            get: { fleet.widgetAccounts.first { $0.id == fleet.pinnedID }?.id ?? "" },
                            set: { fleet.pin($0.isEmpty ? nil : $0) }
                        )) {
                            Text("첫 계정").tag("")
                            ForEach(fleet.widgetAccounts) { account in
                                Text(fleet.title(account)).tag(account.id)
                            }
                        }.privacySensitive()
                    }
                    if WidgetSnapshot.hasSharedContainer {
                        Toggle("홈 화면에 계정 이름 표시", isOn: Binding(
                            get: { fleet.widgetNames }, set: { fleet.setWidgetNames($0) }
                        ))
                    } else {
                        Text("이 서명에서는 위젯에 이름 대신 계정 번호를 사용합니다. 앱과 위젯의 Keychain 공유 권한이 일치해야 합니다.")
                            .font(.footnote).foregroundStyle(.secondary)
                    }
                    Toggle("위젯 백그라운드 갱신", isOn: Binding(
                        get: { fleet.widgetRefresh }, set: { fleet.setWidgetRefresh($0) }
                    ))
                } header: { Text("위젯 · \(fleet.source.label)") } footer: {
                    Text("홈 화면이나 잠금 화면에서 GPT Controller의 ‘계정 한도’를 추가하세요. 잠금 화면은 이름을 숨깁니다. 갱신 시각은 iOS가 결정합니다.")
                }
                .disabled(fleet.locked)
                Section {
                    Toggle("5시간 한도 회복 알림", isOn: Binding(
                        get: { fleet.alerts }, set: { value in Task { await fleet.setAlerts(value) } }
                    )).disabled(fleet.locked || (!fleet.connected && !fleet.alerts))
                } footer: {
                    Text("선택한 조회 위치만 백그라운드에서 확인합니다. 첫 조회는 비교 기준으로 사용합니다.")
                }
                if fleet.source == .relay { relaySettings }
                if let message = fleet.message { Text(message).font(.footnote).foregroundStyle(.secondary) }
            }
            .navigationTitle("위젯 및 연결 설정")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .confirmationAction) {
                    Button("닫기") { dismiss() }.disabled(fleet.busy)
                }
            }
            .confirmationDialog("이 기기의 노트북 연결을 해제할까요?", isPresented: $confirmUnlink) {
                Button("연결 해제", role: .destructive) {
                    fleet.unlink()
                    if fleet.address == nil { dismiss() }
                }
                Button("취소", role: .cancel) {}
            }
            .onAppear { address = fleet.address ?? "" }
            .onDisappear { key = "" }
            .interactiveDismissDisabled(fleet.busy)
        }
        .overlay { if phase != .active { Color(uiColor: .systemBackground).ignoresSafeArea() } }
    }

    @ViewBuilder private var relaySettings: some View {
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
        } header: { Text("실험 노트북") } footer: {
            Text("신뢰하는 노트북의 HTTPS 주소를 확인하세요. 관리자 비밀번호나 ChatGPT 인증 정보를 입력하지 마세요.")
        }
        if fleet.connected {
            Section {
                Button("노트북 연결 해제", role: .destructive) { confirmUnlink = true }
                    .disabled(fleet.busy)
            } footer: {
                Text("이 기기의 노트북 조회 키, 별명과 기록을 지웁니다. iPhone 단독 계정과 노트북 원본은 유지됩니다.")
            }
        }
    }
}
