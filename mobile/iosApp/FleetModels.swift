import Foundation

struct FleetSnapshot: Codable {
    let capturedAt: Date
    let accounts: [FleetAccount]

    // ASP.NET Core can emit a whole second or a fractional second with a UTC offset.
    static func decode(_ data: Data) throws -> FleetSnapshot {
        let decoder = JSONDecoder()
        let precise = ISO8601DateFormatter()
        precise.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        let seconds = ISO8601DateFormatter()
        decoder.dateDecodingStrategy = .custom { decoder in
            let text = try decoder.singleValueContainer().decode(String.self)
            guard let date = precise.date(from: text) ?? seconds.date(from: text) else {
                throw FleetProblem.invalid
            }
            return date
        }
        let snapshot = try decoder.decode(Self.self, from: data)
        guard Set(snapshot.accounts.map(\.id)).count == snapshot.accounts.count,
              snapshot.accounts.allSatisfy({ !$0.id.isEmpty && $0.valid }) else {
            throw FleetProblem.invalid
        }
        return snapshot
    }
}

struct FleetAccount: Codable, Identifiable {
    let id: String
    let name: String
    let plan: String?
    let status: String
    let stale: Bool
    let lastSuccessAt: Date?
    let fiveHour: FleetWindow?
    let weekly: FleetWindow?
    let credits: FleetCredits?
    var localState: String? = nil

    // A relay response cannot set the local sign-in state.
    private enum CodingKeys: String, CodingKey {
        case id, name, plan, status, stale, lastSuccessAt, fiveHour, weekly, credits
    }

    var needsLogin: Bool { localState == "LoginRequired" || localState == "AuthenticationRequired" }

    var valid: Bool {
        (fiveHour?.valid ?? true) && (weekly?.valid ?? true) && (credits?.available ?? 0) >= 0
    }

    func current(at now: Date) -> Bool {
        guard !stale, status == "CONNECTED", let lastSuccessAt,
              (0..<300).contains(now.timeIntervalSince(lastSuccessAt)) else { return false }
        let targets = [fiveHour?.exactReset, weekly?.exactReset].compactMap { $0 }
        return targets.allSatisfy { $0 > now } && !(credits?.expiries.contains { $0 <= now && $0 > lastSuccessAt } ?? false)
    }
}

struct FleetWindow: Codable {
    let used: Double?
    let remaining: Double?
    let resetAt: Date?
    let timing: String

    var valid: Bool {
        [used, remaining].compactMap { $0 }.allSatisfy { $0.isFinite && (0...100).contains($0) }
    }

    var exactReset: Date? { timing == "EXACT" ? resetAt : nil }

    func resetLabel(at now: Date) -> String {
        if timing == "NOT_STARTED" { return "미개시 · 초기화 시각 미확정" }
        guard let target = exactReset else { return "초기화 시각 미확인" }
        let interval = target.timeIntervalSince(now)
        guard interval > 0 else { return "초기화 예정 시각 경과 · 재조회 필요" }
        let seconds = Int(ceil(interval))
        let d = seconds / 86400
        let h = seconds / 3600 % 24
        let m = seconds / 60 % 60
        let s = seconds % 60
        if d > 0 { return "\(d)일 \(h)시간 후 초기화" }
        if h > 0 { return "\(h)시간 \(m)분 후 초기화" }
        if m > 0 { return "\(m)분 \(s)초 후 초기화" }
        return "\(s)초 후 초기화"
    }
}

struct FleetCredits: Codable {
    let available: Int?
    let expiries: [Date]

    func upcoming(at now: Date) -> [Date] { expiries.filter { $0 > now }.sorted() }
}

enum FleetProblem: LocalizedError {
    case address, key, denied, unavailable, invalid, cooldown, busy, storage, offline

    var errorDescription: String? {
        switch self {
        case .address: return "경로가 없는 노트북의 HTTPS 주소를 입력하세요."
        case .key: return "노트북에서 발급한 iOS 전용 조회 키를 확인하세요."
        case .denied: return "연결 거부 · 전용 키와 허용된 HTTPS 주소를 확인하세요."
        case .unavailable: return "iOS 조회 기능을 사용할 수 없습니다. 서버 버전과 LIVE 설정을 확인하세요."
        case .invalid: return "사용량 응답을 확인할 수 없습니다. 서버 버전을 확인하세요."
        case .cooldown: return "조회 간격이 짧습니다. 15초 뒤에 다시 시도하세요."
        case .busy: return "실행이 중지되었거나 다른 조회가 진행 중입니다."
        case .storage: return "기기 보안 저장소를 사용할 수 없습니다. 잠금을 해제하고 다시 시도하세요."
        case .offline: return "노트북에 연결하지 못했습니다. 사설망 연결과 서버 실행 상태를 확인하세요."
        }
    }
}
