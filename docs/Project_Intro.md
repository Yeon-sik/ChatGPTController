# Yeonsik Presence | Codex 상태를 읽고 Discord에 사실만 전달하는 Windows 관제탑

> Codex 작업·계정 한도·선택적 Cloud 상태를 한 화면에 모으고, 확인된 정보만 Discord Rich Presence로 투영하는 개인용 Windows 데스크톱 도구다.

| 항목 | 내용 |
| --- | --- |
| 개발 기간 | 2026-07 ~ 진행 중 |
| 프로젝트 형태 | 개인 프로젝트 |
| 담당 역할 | 제품 범위 정의, WinForms UI, Codex/Discord 연동, 로컬 저장·운영, 테스트와 문서 자동화 |
| 현재 상태 | MVP+ · Windows 로컬 실행형 도구, Account Fleet 기반 구현 |
| 문서 기준 | `origin/main` 기준 `6b42d6a` + 2026-08-31 현재 작업 트리 |
| 주요 기술 | C# 12, .NET 8, WinForms, stdio JSON-RPC, Discord RPC, GitHub Actions |
| Demo | 공개 데모 없음 · 로컬 Codex CLI와 Discord 데스크톱 환경이 필요함 |
| Repository | 비공개 GitHub 저장소 |
| 상세 문서 | [Project_Detail.md](./Project_Detail.md) |

---

## 1. 30초 요약

- **문제**: Codex 로컬 작업, 계정 한도, Cloud 작업과 Discord 활동 표시가 서로 분리되어 있어 현재 상태를 빠르게 파악하고 공유하기 어렵다.
- **해결**: 현재 작업용 `ControlTowerSnapshot`과 계정 전용 `AccountFleetSnapshot`을 분리하고, 후자는 profile별 격리 `CODEX_HOME`에서 계정·quota만 bounded polling한다.
- **핵심 결과**: Windows용 작업 관제탑, N개 계정 Fleet 카드, 상태 필터, 사용량·한도 화면, 트레이·최소 모드, Discord 자동 갱신과 단일 파일 배포 경로가 구현되어 있다.
- **기술적 차별점**: 데이터가 없을 때 `0`이나 완료 상태를 추정하지 않고 `Live`, `Observed`, `Persisted`, `Cloud`, `정보 없음`으로 출처와 신뢰도를 보존한다.

## 2. 문제와 해결

| 사용자 문제 | 해결 방식 | 사용자에게 주는 가치 |
| --- | --- | --- |
| 작업 상태가 Codex 앱·CLI·Cloud에 흩어짐 | 로컬 App Server를 기본 신호로 사용하고 Cloud CLI 결과를 선택적으로 병합 | 한 화면에서 진행·대기·완료·실패 상태를 확인 |
| 저장된 작업을 현재 실행 중인 작업으로 오인할 수 있음 | 동일 transport 이벤트만 `Live`, 최근 파일 메타데이터는 `Observed`, 나머지는 `Persisted`로 분리 | 거짓 진행 상태와 잘못된 완료 판단 감소 |
| 한도 정보가 없을 때 숫자로 보이기 쉬움 | 공식 응답에 없는 값은 `정보 없음`으로 유지하고 기본 `codex` 버킷만 표시 | 계정·모델 버킷 혼동 방지 |
| 여러 ChatGPT/Codex 계정을 번갈아 관리해야 함 | profile UUID와 독립 `CODEX_HOME`을 Registry로 관리하고 `account/read`·`account/rateLimits/read`만 bounded polling | 계정별 인증·한도·정렬을 한 화면에서 확인 |
| Discord 활동 내용을 수동으로 바꿔야 함 | 공유 포맷터가 진행 작업 수와 한도·초기화 시간을 Presence 내용으로 투영 | 관제 화면과 외부 표시의 의미를 일치시킴 |
| 데스크톱 도구를 계속 띄우기 번거로움 | 최소 모드, 시스템 트레이, 단일 인스턴스, Windows 시작 등록 제공 | 개인 운영 도구로 지속 사용 가능 |

## 3. 핵심 기능과 결과

| 영역 | 구현 결과 | 현재 근거 |
| --- | --- | --- |
| 로컬 Codex 관제 | `thread/list`, `thread/read`, `thread/loaded/list`, `thread/goal/get`과 상태 이벤트를 정규화 | 추적 소스와 콘솔 회귀 검사 |
| 작업 관제탑 계정·사용량 | 현재 사용 중인 기본 CLI에서 `account/read`, `account/rateLimits/read`, 지원 시 `account/usage/read`를 표시 | 기존 parser·실패 격리 검사 |
| Account Fleet | `CodexAccountProfile`, `QuotaAccountSnapshot`, `AccountRegistry`, bounded App Server quota read와 카드 관리 UI | identity dedupe, duration 분류, 144개 로컬 검사 |
| 선택적 Cloud 연동 | `codex cloud list --json` 지원 여부를 확인하고 페이지 결과를 병합 | CLI 파서·중복 cursor 검사 |
| 초기화권 상세 | 공식 Rate Limit을 우선하고 상세가 없을 때 내부 backend 조회를 best-effort로 수행 | 인증 헤더·응답 변형·오류 처리 검사 |
| Discord Rich Presence | 진행 작업 수와 기본 계정 한도를 기존 elapsed timer·이미지·버튼 설정과 함께 갱신 | 공유 projection·formatter 회귀 검사 |
| Windows 운영 | 설정 파일, 로그, 트레이, 최소 모드, 단일 인스턴스, 사용자별 시작 등록 | 서비스 코드와 UI contract 검사 |
| 문서 공급망 | Git Markdown을 원본으로 검증하고 승인된 `main`만 Notion 미러로 발행 | 저장소 내 GitHub Actions와 project-docs 런타임 |

## 4. 담당 범위와 기여

- **제품**: 개인 관제 도구라는 범위를 유지하고, 전체 히스토리 수집이나 일반 ChatGPT 대화 조회를 제외했다.
- **데스크톱 UI**: 관제탑·작업/사용량/진단 탭, 상태 필터, 최소 모드와 트레이 흐름을 구현했다.
- **연동**: Codex App Server JSON-RPC, 선택적 Cloud CLI, Discord 로컬 RPC를 독립 경계로 연결했다.
- **데이터·보안**: token/cookie는 설정·Registry·로그에 남기지 않고 Codex가 profile별 `CODEX_HOME`에서 관리한다. Registry에는 profile metadata와 account ID/email 및 중복 검사용 identity fingerprint만 남기며, 알 수 없는 값은 추정하지 않도록 했다.
- **품질·운영**: 콘솔 회귀 검사, UI 렌더 프로브, 격리 Release 빌드, 단일 파일 publish 스크립트와 문서 자동화를 구성했다.
- **AI 활용**: 코드 탐색·초안·반복 검증을 보조 도구로 사용하고, 최종 주장은 저장소와 실행 결과로 다시 확인한다.

## 5. 핵심 사용자 흐름

```text
[앱 실행]
  → [Codex CLI/App Server 연결과 선택적 Cloud 지원 확인]
  → [작업·계정·한도·사용량을 ControlTowerSnapshot으로 정규화]
  → [관제탑 또는 최소 모드에서 상태 확인]
  → [검증된 진행 수·한도를 Discord Presence에 갱신]
```

연동 하나가 실패해도 전체 앱 상태를 성공으로 덮어쓰지 않는다. Cloud 또는 초기화권 상세 조회가 실패하면 로컬 작업과 공식 Rate Limit을 유지하고 진단 정보만 별도로 노출한다.

Account Fleet의 흐름은 작업 관제탑과 독립적이다.

```text
[+ 계정 추가]
  → [profile UUID + 독립 CODEX_HOME 생성]
  → [Codex login 창에서 사용자 인증]
  → [account/read + account/rateLimits/read 검증]
  → [MultiAccountQuotaCoordinator / QuotaPollScheduler]
  → [Account Fleet 카드: quota·reset credit·재인증·정렬·제거]
```

## 6. 핵심 기술적 판단

### 상태값보다 출처와 신뢰도를 먼저 보존한다

- **상황**: 별도 App Server 연결은 Codex 데스크톱이 소유한 채팅의 실시간 이벤트를 항상 받지 못할 수 있다.
- **선택**: 동일 연결에서 받은 이벤트만 `Live`로 보고, 최근 60초의 공식 `updatedAt` 또는 rollout 파일 수정 시각은 `Observed`, 그 밖의 `notLoaded` 작업은 `Persisted`로 둔다.
- **이유**: 개인 관제 도구에서 잘못된 “실행 중”·“완료” 표시는 누락보다 더 큰 운영 혼란을 만든다.
- **결과**: 화면과 Discord 모두 확인 가능한 범위만 표시하며, 값이 없을 때 `정보 없음`을 유지한다.

세부 아키텍처와 다른 의사결정은 [Project Detail](./Project_Detail.md)에 정리했다.

## 7. 검증 현황

| 검증 항목 | 상태 | 마지막 확인 | 근거 |
| --- | --- | --- | --- |
| Release 빌드 | 통과 | 2026-08-31 | 현재 작업 트리에서 `dotnet build YeonsikPresence.Tests/YeonsikPresence.Tests.csproj -c Release --no-restore` · 경고 0, 오류 0 |
| 콘솔 회귀 검사 | 통과 | 2026-08-31 | `dotnet run --project YeonsikPresence.Tests/YeonsikPresence.Tests.csproj -c Release --no-build` · `All 144 checks passed.` |
| Account Fleet UI/Registry 계약 | 통과 | 2026-08-31 | 3-tab shell, 카드 필드/액션, UUID dedupe, duration 분류, reset 의미 보존, bounded concurrency 검사 |
| 문서 validation/render | 통과 | 2026-08-31 | `validate-project-docs.mjs` 0 errors/0 warnings와 `sync-project-docs-to-notion.mjs` render-only 검증 통과; Notion 쓰기는 실행하지 않음 |
| 실제 Codex/Cloud 계정·다중 로그인 | 이번 갱신에서 미실행 | 2026-08-31 | 실제 로그인, App Server 응답, 10개 이상 실계정 polling은 실행하지 않음 |
| 실제 Discord 표시 | 이번 갱신에서 미실행 | 2026-08-31 | Discord 데스크톱 UI의 실제 표시를 재확인하지 않음 |
| win-x64 단일 파일 패키징 | 이번 갱신에서 미실행 | 2026-08-31 | `publish.ps1` 실행과 생성 EXE launch는 수행하지 않음 |

## 8. 현재 한계와 다음 단계

- **현재 한계**: Account Fleet의 실제 계정 로그인·공식 App Server 응답·10개 이상 실계정 polling은 이번 로컬 검사에서 실행하지 않았다.
- **현재 한계**: 초기화권 상세 fallback은 공식 App Server API가 아닌 ChatGPT 내부 backend 경로에 의존해 변경될 수 있다.
- **현재 한계**: 일반 ChatGPT 대화·예약 작업은 공식 외부 조회 수단이 확인되지 않아 범위에서 제외했다.
- **다음 한 단계**: 승인된 계정으로 profile별 login/재인증과 공식 응답 변형을 live probe하고, quota 잔량 기반 `추천 다음 계정` 전략을 별도 도메인으로 추가한다.
- **하지 않는 것**: 전체 Codex 히스토리 순회, 브라우저 쿠키 수집, token/cookie의 Registry 저장, 확인 불가능한 상태 추정.

## 9. 관련 문서

- [Project Detail](./Project_Detail.md): 아키텍처, 데이터 경계, 기술 의사결정, 검증과 운영 절차
- [README](../README.md): 설치, Discord Developer Portal 설정과 사용자 문제 해결
