# Yeonsik Presence | Project Detail

> 이 문서는 Yeonsik Presence의 구현 근거, 아키텍처, 데이터 신뢰도, 실패 격리와 현재 검증 결과를 설명한다. 빠른 소개는 [Project_Intro.md](./Project_Intro.md)를 참고한다.

| 항목 | 내용 |
| --- | --- |
| 문서 상태 | Active |
| 적용 범위 | `origin/main` 기준 `6b42d6a` + 2026-08-31 현재 작업 트리 |
| 최종 갱신 | 2026-08-31 |
| 최종 검증 기준 | 2026-08-31 로컬 Release 빌드와 콘솔 회귀 실행 |
| 문서 진실 원천 | Git 저장소의 `docs/Project_Detail.md` |
| 담당자 | Yeon-sik |

---

## 1. 문서 목적과 범위

### 포함

- .NET 8 WinForms 애플리케이션 셸과 Windows 로컬 운영 경계
- Codex App Server 기반 로컬 작업·계정·Rate Limit·사용량 수집
- 독립 `CODEX_HOME`을 사용하는 N개 계정 Fleet의 계정·quota·reset-credit 수집
- 선택적 Codex Cloud CLI 수집과 실패 격리
- 관제탑, 최소 모드와 Discord Rich Presence로의 상태 투영
- 설정·로그·시작 등록, 단일 인스턴스와 단일 파일 배포 경로
- Git Markdown에서 승인된 Notion 미러로 이어지는 문서 공급망

### 제외

- 일반 ChatGPT 대화와 예약 작업 수집
- 전체 Codex 히스토리 또는 하위 에이전트 세션 순회
- 브라우저 프로필·쿠키 기반 인증 수집
- 중앙 서버, 데이터베이스, 다중 사용자 권한과 원격 제어
- 이번 갱신에서 실행하지 않은 실제 Discord 표시·다중 실계정·패키지 실행을 완료로 주장하는 것

## 2. 문제 맥락과 제약

### 문제

개인 개발자는 여러 Codex 작업의 진행 상태와 계정 한도를 확인하면서 Discord 활동도 별도로 관리해야 한다. 서로 다른 소스에서 온 상태를 하나의 숫자나 “진행 중”으로 단순화하면 저장된 채팅, 실제 실행, 최근 파일 활동과 Cloud 작업이 섞여 잘못된 판단을 만들 수 있다.

### 핵심 제약

- Windows 10/11 x64와 데스크톱 상주 사용을 우선한다.
- Codex App Server는 stdio JSON-RPC 연결 단위로 이벤트 가시성이 달라질 수 있다.
- Cloud 작업은 설치된 CLI가 해당 명령과 JSON 출력을 지원할 때만 읽을 수 있다.
- Discord Presence는 로컬 Discord 데스크톱 RPC와 Developer Portal Application ID가 필요하다.
- 초기화권 상세 endpoint는 내부 backend 경로이므로 호환성이 보장되지 않는다.
- 개인 정보와 인증 값은 원본 보존보다 최소 수집·비기록을 우선한다.

### 성공 기준

| 기준 | 판정 방법 |
| --- | --- |
| 로컬 작업이 과장 없이 표시됨 | Live/Observed/Persisted 신뢰도와 상태 전이 검사 |
| 선택적 연동 실패가 핵심 흐름을 중단하지 않음 | App Server·Cloud·초기화권 실패 격리 검사 |
| 화면과 Discord가 같은 의미를 사용함 | 공유 snapshot projection과 formatter 검사 |
| Windows 로컬 도구로 복구 가능함 | 설정 저장, 재연결, 트레이, 시작 등록, 단일 인스턴스 검사 |
| 문서 발행이 Git 원본을 벗어나지 않음 | canonical branch·수동 `PUBLISH`·Notion 사전 검증 정책 |

## 3. 사용자와 핵심 흐름

| 사용자 | 목표 | 핵심 흐름 |
| --- | --- | --- |
| 1인 개발자 | 진행 중인 Codex 작업과 계정 한도를 빠르게 확인 | 실행 → 자동 연결 → 상태 필터 → 상세/진단 확인 |
| Discord 사용자 | 현재 진행 수와 한도 정보를 활동 상태로 공유 | 설정 저장 → Apply → snapshot 변경 시 내용 갱신 |
| 운영자 본인 | 창을 방해받지 않고 계속 실행 | 최소 모드 또는 트레이 → 재연결·수동 새로고침 → 정상 종료 |

```text
[Codex CLI 발견]
  → [App Server initialize + initialized]
  → [작업·계정·한도·사용량 요청과 이벤트 수신]
  → [CodexDataParser + 신뢰도 projection]
  → [ControlTowerCoordinator가 snapshot 발행]
  ├─→ [ControlTowerView / MinimalModeForm]
  └─→ [DiscordPresenceContentFormatter → DiscordPresenceService]

[Cloud CLI / 초기화권 상세]
  → [지원될 때만 보강]
  → [실패하면 진단만 남기고 핵심 snapshot 유지]

[Account Fleet Registry]
  → [profile UUID + 전용 CODEX_HOME]
  → [Codex login]
  → [계정별 1회성 App Server: account/read + account/rateLimits/read]
  → [QuotaPollScheduler + bounded MultiAccountQuotaCoordinator]
  → [Account Fleet cards]
```

## 4. 범위와 구현 현황

구현 상태와 검증 수준을 분리한다. “저장소 검증”은 코드와 로컬 명령 근거이며 실제 사용자 화면이나 외부 서비스 동작을 뜻하지 않는다.

| 기능 | 구현 상태 | 검증 수준 | 환경·기준 | 확인된 근거 | 남은 위험 |
| --- | --- | --- | --- | --- | --- |
| Windows 앱 셸 | 구현 완료 | 저장소 검증 | `6b42d6a` + 현재 작업 트리, Windows/.NET | WinForms 코드와 Release 빌드 | 실제 장시간 상주 재검증 필요 |
| App Server JSON-RPC | 구현 완료 | 저장소 검증 | console harness | initialize, 요청 ID, 알림, stderr, fault 검사 | CLI 프로토콜 변경 가능성 |
| 로컬 작업 추적 | 구현 완료 | 저장소 검증 | console harness | 20건 탐색, 10건 추적, Live/Observed/Persisted 검사 | 데스크톱 소유 채팅 이벤트 제한 |
| 계정·Rate Limit·사용량 | 구현 완료 | 저장소 검증 | parser/failure tests | 공식 메서드 파싱과 미지원 처리 | 설치 CLI 버전별 메서드 차이 |
| Account Fleet | 구현 완료 | 저장소 검증 | 2026-08-31 console harness | profile UUID, isolated `CODEX_HOME`, identity dedupe, duration windows, bounded polling, card actions | 실제 다중 계정 로그인·응답 변형 미실행 |
| Codex Cloud 작업 | 부분 구현 | 저장소 검증 | CLI parser tests | 지원 확인, pagination, cursor 방어 | 실제 Cloud 계정 미실행 |
| 초기화권 상세 | 부분 구현 | 저장소 검증 | HTTP doubles | bearer/account 헤더, cookie 차단, 응답 변형 처리 | 비공식 endpoint 변경 가능성 |
| Discord Presence | 구현 완료 | 저장소 검증 | projection/service tests | 재연결, content update, null buttons 처리 | 실제 두 번째 계정 표시 미실행 |
| 최소 모드·트레이·시작 등록 | 구현 완료 | 저장소 검증 | UI/service tests | 폼 구조, timer, registry 명령 검사 | 로그인 후 자동 시작 실환경 미실행 |
| 단일 파일 배포 | 구현 경로 존재 | 미검증 | current docs run | `publish.ps1`의 win-x64 self-contained 설정 | 현재 기준 publish/launch 미실행 |
| Notion 문서 미러 | 자동화 설치 | 저장소 검증 | docs branch | validator 0 errors/0 warnings와 두 문서 render-only 통과 | 실제 연결·발행은 병합 뒤 외부 검증 필요 |

## 5. 시스템 아키텍처

### 계층과 경계

```text
[Program / MainForm]
   │
   ├─ [SettingsService / WindowsStartupService / SingleInstanceService]
   ├─ [DiscordPresenceService]
   │
   └─ [ControlTowerCoordinator]
       ├─ IWorkSource  ─ [CodexAppServerClient] ─ [JsonRpcTransport] ─ codex app-server
       ├─ IUsageSource ┘
       ├─ IWorkSource  ─ [CodexCloudClient] ─ codex cloud list --json
       └─ IResetCreditSource ─ [ChatGptResetCreditClient] ─ best-effort backend GET

[ControlTowerSnapshot]
   ├─ ControlTowerView
   ├─ MinimalModeForm
   └─ DiscordPresenceContentFormatter → DiscordPresenceService

[MultiAccountQuotaCoordinator]
   ├─ AccountRegistry ─ registry.json + profile UUID/CODEX_HOME/metadata
   ├─ QuotaPollScheduler ─ periodic/manual coalesced polling
   ├─ AccountQuotaAppServerClient ─ one process per bounded account read
   ├─ QuotaWindowMapper ─ windowDurationMins → 5h/weekly/other
   └─ AccountFleetView ─ account cards and lifecycle actions
```

### 컴포넌트 책임

| 컴포넌트 | 책임 | 의존성 | 실패 시 영향 |
| --- | --- | --- | --- |
| `MainForm` | 생명주기, 화면 전환, 서비스 연결 | Coordinator, Discord, settings | UI 갱신·종료 흐름 영향 |
| `ControlTowerCoordinator` | 소스 조회, 실패 격리, snapshot 발행 | work/usage/reset-credit interfaces | 진단 상태로 강등하고 재시도 |
| `JsonRpcTransport` | JSONL 요청·응답 ID 매칭과 알림 라우팅 | stdio process | App Server 데이터 offline/protocol error |
| `CodexAppServerClient` | 공식 로컬 메서드와 실시간 projection | transport, parsers | 로컬 관제 핵심 신호 중단 |
| `CodexCloudClient` | Cloud CLI 지원 확인과 pagination | command runner | Cloud 영역만 사용 불가 |
| `ChatGptResetCreditClient` | 상세 초기화권 보강 | auth file, HTTPS endpoint | 상세만 사용 불가; 공식 한도 유지 |
| `AccountRegistry` | profile UUID·표시명·순서·전용 `CODEX_HOME`과 account ID/email/Plan 같은 비민감 metadata 저장 | `%LocalAppData%\YeonsikPresence\codex-accounts` | 계정 카드/검증 대상에서 제외될 수 있음 |
| `AccountQuotaAppServerClient` | profile별 `account/read`·`account/rateLimits/read` 1회성 조회 | Codex CLI, profile `CODEX_HOME` | 해당 카드만 조회 실패 |
| `MultiAccountQuotaCoordinator` | N개 계정의 identity 검증, 공식 reset-credit 우선 병합과 bounded fan-out | Registry, quota reader, fallback | 실패한 카드만 stale/인증 필요 |
| `QuotaPollScheduler` | 30초 주기와 수동 새로고침 신호 coalescing | coordinator | Fleet 갱신 지연 |
| `AccountFleetView` | 계정별 quota/reset/auth 상태와 이름·순서·재로그인·제거 액션 표시 | Account Fleet snapshot | Fleet UI만 영향 |
| `DiscordPresenceContentFormatter` | snapshot을 짧은 Discord 문구로 변환 | projector | 화면·Discord 의미 불일치 위험 |
| `DiscordPresenceService` | RPC 연결, 재연결, 갱신과 제거 | Discord desktop | Presence만 중단; 관제탑 유지 |
| `SettingsService` | 사용자 설정의 임시 파일 후 교체 저장 | `%LocalAppData%` | 설정 재입력 필요 |

### 데이터 흐름

1. 시작 시 Codex CLI 실행 파일을 찾고 App Server transport를 만든다.
2. 연결마다 `initialize`를 한 번 보내고 `initialized` notification 뒤 공식 메서드를 호출한다.
3. parser가 JSON을 nullable 모델로 바꾸고, 없는 값은 `0`이 아니라 `null`로 유지한다.
4. 동일 transport 이벤트, 최근 메타데이터, 저장 상태를 서로 다른 신뢰도로 projection한다.
5. Coordinator는 5초 작업 탐색, 30초 전체 갱신과 이벤트 기반 debounce를 조정한다.
6. snapshot을 관제 UI와 최소 모드에 렌더링하고, 같은 projection을 Discord 문구에 사용한다.

## 6. 도메인 모델과 불변식

### 핵심 모델

| 모델 | 식별·진실 원천 | 주요 의미 |
| --- | --- | --- |
| `TaskSnapshot` | thread/task ID, App Server 또는 Cloud CLI | 상태, 신뢰도, goal, token, 시간과 오류 요약 |
| `ControlTowerSnapshot` | Coordinator의 현재 projection | 작업·계정·한도·사용량·진단의 단일 화면 모델 |
| `CodexAccountProfile` | 영구 profile UUID와 Registry | 표시명, 정렬 순서, 전용 `CODEX_HOME`, account ID/email/Plan, identity fingerprint |
| `QuotaAccountSnapshot` | profile + 공식 account/rate-limit read | 5시간/주간 duration-classified quota, reset-credit, 인증·조회 상태와 stale 경계 |
| `AccountFleetSnapshot` | Fleet coordinator의 현재 projection | N개 계정 카드 목록과 poll/Registry 진단 |
| `RateLimitCollection` | 공식 account 응답 | 기본 `codex` 버킷과 선택적 초기화권 상세 |
| `PresenceSettings` | 사용자별 `settings.json` | Application ID, 이미지, elapsed timer, 버튼, 시작 등록 |
| `ControlTowerDiagnostics` | 각 소스의 마지막 조회 결과 | 연결·인증·지원 여부와 정제된 오류 |

### 불변식

1. 동일 App Server transport에서 직접 받은 상태 이벤트만 `Live`로 승격한다.
2. `notLoaded`는 완료나 대기로 추정하지 않고 `Persisted / 상태 불명`으로 유지한다.
3. 기본 계정 한도 표시에는 `codex` 버킷만 사용하고 모델별 보조 버킷을 섞지 않는다.
4. 사용량·토큰·예산이 없으면 `0`을 만들지 않고 `정보 없음`으로 표시한다.
5. access/refresh token과 cookie는 설정·Registry·로그에 보존하지 않고, profile별 Codex `CODEX_HOME`은 Codex가 관리한다. Registry에는 profile metadata와 비밀값이 아닌 identity fingerprint만 저장한다.
6. 선택적 Cloud·초기화권 상세 실패가 로컬 작업과 Discord 설정을 무효화하지 않는다.
7. 정상 종료 경로는 Presence를 지우지만 강제 종료·전원 차단까지 제거를 보장하지 않는다.
8. Fleet의 5시간/주간 quota는 `primary`/`secondary` 위치가 아니라 서버 `windowDurationMins` 300/10080으로 식별한다.
9. 서버가 제공하지 않은 값은 `null`/`정보 없음`으로 유지하며, 사용하지 않은 window의 reset 시각이 조회마다 이동하면 `미개시 / 초기화 시각 미확정`으로 강등한다.
10. Fleet App Server는 계정별 조회 중에만 실행하고, 동시 조회 수를 제한하며 작업 목록·Cloud·usage를 수집하지 않는다.

## 7. 핵심 기술 의사결정

### 결정 1. 화면 scraping 대신 App Server stdio JSON-RPC 사용

- **상황**: 로컬 Codex 작업을 읽되 브라우저나 데스크톱 UI 구조에 결합하고 싶지 않았다.
- **선택**: 설치된 CLI의 App Server를 별도 프로세스로 실행하고 JSONL transport를 구현했다.
- **근거**: 요청 ID, 알림, 오류와 기능 미지원 상태를 명시적으로 처리할 수 있다.
- **결과**: 공식 메서드 경계와 테스트 가능한 transport가 생겼다.
- **비용과 위험**: 연결별 이벤트 가시성과 CLI 버전 차이를 앱에서 다뤄야 한다.

### 결정 2. 상태와 신뢰도를 분리

- **상황**: 저장된 채팅의 `notLoaded`, 최근 파일 활동과 실제 실행 이벤트가 같은 “진행”으로 보일 수 있었다.
- **선택**: `TaskStatus`와 `DataConfidence`를 별도 모델로 유지한다.
- **근거**: 알 수 없는 상태를 억지로 사용자 친화적 레이블에 끼워 넣지 않기 위해서다.
- **결과**: 필터와 색상은 상태를 보여 주면서도 `Live`, `Observed`, `Persisted`, `Cloud` 출처를 보존한다.
- **비용과 위험**: UI 설명과 테스트 항목이 늘어났다.

### 결정 3. Coordinator에서 선택적 소스 실패를 격리

- **상황**: Cloud CLI나 내부 초기화권 endpoint는 로컬 App Server보다 가용성이 낮다.
- **선택**: 로컬 snapshot을 먼저 발행하고 보강 소스를 나중에 병합한다.
- **근거**: 부가 정보 하나가 실패해 관제탑 전체가 비어 보이는 것을 막는다.
- **결과**: Cloud·상세 조회 실패 시에도 로컬 작업과 공식 한도는 유지된다.
- **비용과 위험**: 한 번의 갱신에서 snapshot 이벤트가 여러 번 발생할 수 있다.

### 결정 4. Discord 갱신과 연결 생명주기를 분리

- **상황**: 작업 수·한도는 자주 바뀌지만 매번 RPC client와 elapsed 시작 시각을 다시 만들면 표시가 흔들린다.
- **선택**: Application ID가 바뀔 때만 client를 재생성하고, snapshot 변경은 `UpdateContent`로 반영한다.
- **근거**: 기존 Discord 설정과 경과 시간 의미를 유지하면서 동적 내용만 바꿀 수 있다.
- **결과**: 관제 상태 갱신과 Discord 연결 실패가 분리된다.
- **비용과 위험**: 실제 Discord 수신·표시는 별도 계정에서 확인해야 한다.

### 결정 5. Git Markdown을 원본, Notion을 생성 미러로 사용

- **상황**: Git과 Notion을 모두 편집하면 내용과 검증 근거가 갈라진다.
- **선택**: `docs/Project_Intro.md`와 `docs/Project_Detail.md`만 수정하고, Notion은 승인된 canonical revision으로 교체한다.
- **근거**: 코드 변경과 문서 근거를 같은 리뷰·커밋 경계에 둔다.
- **결과**: PR에서는 secret 없이 검증하고, 발행은 `main`과 보호 환경으로 제한된다.
- **비용과 위험**: 미러 본문에 수동 메모를 넣을 수 없으며 외부 메모는 별도 페이지가 필요하다.

### 결정 6. 작업 관제탑과 Account Fleet의 생명주기를 분리

- **상황**: 현재 사용 중인 Codex 작업은 실시간 작업·Cloud·Discord projection이 필요하지만, 보조 계정은 작업 목록까지 수집할 필요가 없다.
- **선택**: `AccountRegistry`와 `MultiAccountQuotaCoordinator`를 별도 도메인으로 만들고, profile별 격리 `CODEX_HOME`에서 계정·quota API만 조회한다.
- **근거**: 계정 수가 늘어도 slot별 코드 변경 없이 registry 목록과 bounded concurrency만 확장하면 된다.
- **결과**: 사용자는 로그인으로 계정을 추가하고, 앱은 UUID 식별·중복 방지·정렬·재인증·stale 상태를 관리한다.
- **비용과 위험**: 계정별 App Server 시작 비용과 공식 응답 변형을 다뤄야 하며, 실제 다중 계정 live 검증은 별도다.

## 8. 테스트와 검증 전략

### 검사 구성

콘솔 테스트 프로젝트는 별도 테스트 프레임워크 대신 `Check` 기반 실행 파일이다. 설정 검증, JSON parser, JSON-RPC transport, App Server 상태 projection, Cloud pagination, 실패 격리, Discord formatter와 WinForms UI contract를 한 번에 실행한다. render probe와 live probe는 별도 실행 인자로 분리되어 있다.

### 2026-08-31 실행 결과

| 명령·절차 | 결과 | 실제로 확인한 범위 | 확인하지 않은 범위 |
| --- | --- | --- | --- |
| Release build | 통과 · 경고 0, 오류 0 | `dotnet build YeonsikPresence.Tests/YeonsikPresence.Tests.csproj -c Release --no-restore`와 .NET 8 Windows 대상 컴파일 | 앱 실행, Discord 표시, 장시간 안정성 |
| Release console harness | 통과 · 144개 | `dotnet run --project YeonsikPresence.Tests/YeonsikPresence.Tests.csproj -c Release --no-build` · `All 144 checks passed.` | 실제 계정·네트워크 |
| Account Fleet 계약 | 통과 | UUID dedupe, registry roundtrip/privacy, duration 분류, moving reset 보존, profile `CODEX_HOME`, 2-way bounded polling, 3-tab/card UI | 실제 다중 로그인과 provider 응답 |
| project-docs validator/render | 통과 | validator 0 errors/0 warnings와 두 문서 render-only 검증 통과 | Notion 페이지 쓰기 |
| live control-tower/Fleet probe | 미실행 | 없음 | 실제 계정·Cloud·내부 endpoint와 10개 이상 계정 |
| Discord 두 번째 계정 확인 | 미실행 | 없음 | 실제 profile activity 표시 |
| `publish.ps1` | 미실행 | 스크립트 정적 확인 | self-contained EXE 생성과 launch |

### 자동화 공백

현재 추가된 GitHub Actions는 프로젝트 문서 validation과 Notion 발행 정책을 담당한다. 앱 Release build와 144개 콘솔 회귀는 아직 PR 필수 CI로 연결되지 않았다. 따라서 로컬 결과를 원격 CI 통과로 표현하지 않는다.

## 9. 배포·운영·복구

### 앱 배포

```powershell
dotnet restore .\YeonsikPresence\YeonsikPresence.csproj
dotnet build .\YeonsikPresence\YeonsikPresence.csproj -c Release
dotnet run --project .\YeonsikPresence.Tests\YeonsikPresence.Tests.csproj -c Release
.\publish.ps1
```

`publish.ps1`은 `win-x64`, self-contained, single-file 옵션으로 `dist/YeonsikPresence.exe`를 만든다. 현재 문서 갱신에서는 마지막 publish와 EXE launch를 실행하지 않았으므로 패키징 완료 근거로 사용하지 않는다.

### 로컬 운영

- 설정은 `%LocalAppData%/YeonsikPresence/settings.json`에 임시 파일 후 교체 방식으로 저장한다.
- 로그는 같은 애플리케이션 디렉터리 아래에 두며 인증 값과 원문 프롬프트를 기록하지 않는다.
- Discord가 없으면 5초마다 같은 client의 재연결을 시도한다.
- 전체 데이터는 기본 30초, 새 로컬 채팅 탐색은 5초, countdown UI는 1초 주기로 갱신한다.
- Account Fleet는 모든 profile을 polling하되 동시 quota 조회 수를 제한하고, profile별 App Server를 조회 중에만 실행한다.
- Fleet의 reset countdown은 마지막 서버 `resetsAt`을 사용한 로컬 timer이며, 불안정한 미개시 window는 countdown을 만들지 않는다.
- Windows 시작 등록은 현재 사용자 `Run` key를 사용하고 `--startup` 최소 모드로 시작한다.
- 두 번째 실행은 사용자별 mutex로 종료한다.

### 문서 발행

- `project-docs.config.json`의 canonical branch는 `main`, publication mode는 `manual`이다.
- PR과 일반 push는 secret 없이 문서를 검증한다.
- Notion 쓰기는 `workflow_dispatch`, `operation=publish`, 정확한 `PUBLISH` 확인과 `notion-production` 환경을 통과해야 한다.
- 두 문서 중 하나라도 접근 불가·잘림·알 수 없는 block 상태이면 첫 쓰기 전에 중단한다.
- 부분 실패 시 Notion을 수동 수정하지 않고 같은 Git revision을 다시 발행한다.

### 복구

| 장애 | 복구 절차 |
| --- | --- |
| App Server 연결 실패 | 진단 탭 확인 → CLI 로그인/경로 확인 → 수동 새로고침 또는 backoff 재연결 |
| Discord 연결 실패 | Discord 실행·권한 수준·Application ID 확인 → Stop/Apply 또는 5초 재시도 |
| 설정 손상 | 유효한 설정을 다시 저장; 비밀값은 Git에 복구하지 않음 |
| 잘못된 문서 내용 | Git Markdown 수정 → 리뷰·병합 → 같은 정책으로 Notion 재발행 |
| Notion 부분 발행 | 원격 수동 편집 금지 → 원인 수정 후 동일 revision 재실행 |

## 10. 한계, 기술 부채, 다음 단계

### 확인된 한계

- 실제 Codex 데스크톱이 소유한 채팅은 별도 App Server 연결에 실시간 이벤트를 보내지 않을 수 있다.
- rollout 파일은 내용이 아니라 수정 시각만 읽지만, 이 경로도 관찰 신호일 뿐 실행 증거는 아니다.
- 초기화권 상세는 비공식 backend 경로에 의존한다.
- 일반 ChatGPT 대화와 예약 작업은 공식 외부 조회 수단이 없어 표시하지 않는다.
- 강제 종료와 전원 차단 시 Ghost Presence 제거를 보장하지 않는다.
- 이번 코드 검증 기준에서는 live account, 다중 로그인, Discord UI와 win-x64 패키지 실행을 재검증하지 않았다. Notion 발행 결과는 병합 뒤 GitHub Actions 실행과 원격 read-back으로 별도 확인한다.

### 우선순위가 높은 기술 부채

1. **P0 · CI 연결**: Windows runner에서 Release build와 144개 콘솔 harness를 PR 필수 검사로 실행한다.
2. **P1 · 실제 Fleet 통합 스모크**: 승인된 테스트 계정으로 profile별 login, dedupe, 재인증, 공식 quota 응답을 반복 검증한다.
3. **P1 · 내부 endpoint 격리 강화**: endpoint 변형을 adapter 경계 안에 두고 실패 telemetry를 개인 정보 없이 유지한다.
4. **P2 · 추천 전략**: 저장된 5시간/주간 잔량과 reset timing을 이용한 `추천 다음 계정` 정책을 별도 도메인으로 추가한다.
5. **P2 · 배포 재현성**: publish 산출물 hash와 launch smoke를 릴리스 절차에 추가한다.

### 지금 해야 하는 단 하나

승인된 계정으로 Fleet의 실제 login·quota 응답·재인증 경로를 live smoke로 확인하는 것이다. 현재 로컬 harness는 provider나 실제 계정 인증을 대신하지 않는다.

## 11. 근거 위치

| 근거 | 저장소 위치 |
| --- | --- |
| 사용자 실행·설정·문제 해결 | [README.md](../README.md) |
| 앱 생명주기와 UI 연결 | `YeonsikPresence/MainForm.cs` |
| snapshot 조정과 실패 격리 | `YeonsikPresence/ControlTower/Services/ControlTowerCoordinator.cs` |
| App Server와 상태 projection | `YeonsikPresence/ControlTower/Services/CodexAppServerClient.cs` |
| Account Fleet domain | `YeonsikPresence/AccountFleet/` |
| JSON-RPC transport | `YeonsikPresence/ControlTower/Services/JsonRpcTransport.cs` |
| Discord projection과 RPC | `YeonsikPresence/ControlTower/Services/DiscordPresenceContentFormatter.cs`, `YeonsikPresence/Services/DiscordPresenceService.cs` |
| 회귀·UI·live probe | `YeonsikPresence.Tests/` |
| 패키징 | `publish.ps1` |
| 문서 정책 | `project-docs.config.json`, `.github/workflows/project-docs-notion.yml` |
