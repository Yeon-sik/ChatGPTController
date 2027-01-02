# Yeonsik Presence

Windows 10/11 x64용 개인 Codex 관제탑 겸 Discord Rich Presence 도구입니다.

- **작업 관제탑**: 현재 사용 중인 Codex CLI의 공식 App Server(stdio JSON-RPC)와 지원되는 Cloud CLI 결과를 읽기 전용으로 표시합니다.
- **계정 Fleet 관제탑**: 독립 `CODEX_HOME`을 가진 N개 ChatGPT/Codex 계정을 계정·한도·초기화권 중심으로 bounded polling합니다.
- **디스코드 송신**: 기존 Discord 데스크톱 클라이언트의 로컬 RPC로 진행 작업 수와 계정 한도를 자동 표시합니다.

관제탑 연결에 실패해도 Discord 연결 자체는 유지되며, 확인할 수 없는 동적 값은 `—`로 표시해 추정값을 송신하지 않습니다.

## 프로젝트 문서

- [iPhone 계정 한도 앱과 위젯](mobile/iosApp/README.md) · iOS 16 이상, 단독 조회 기본, 노트북 연결 선택, 무서명 패키지 빌드 확인
- [GPT Controller 실험 노트북 설치와 실행](docs/experiment-setup.md) · Windows x64, 기본 TEST, 관리자 1명
- [관제 아키텍처와 복구](docs/experiment-architecture.md) · [원격 접속](docs/experiment-remote.md) · [AI 연동 범위](docs/experiment-agents.md) · [공개 지갑과 장부](docs/experiment-finance.md) · [녹화와 Drive](docs/experiment-archive.md)
- [Project Intro](docs/Project_Intro.md): 문제, 사용자 가치, 핵심 기능과 현재 검증 상태
- [Project Detail](docs/Project_Detail.md): 아키텍처, 데이터 경계, 기술 의사결정, 운영과 기술 부채

Git의 두 Markdown 문서가 원본이며, Notion 페이지는 승인된 `main` revision에서 생성되는 미러입니다.

## 실행

실험 노트북에서는 PowerShell 7로 `./scripts/Install-Experiment.ps1`을 실행하고 새 **GPT Controller** 바로가기를 엽니다. [설치 및 로그인](docs/experiment-setup.md) · [원격 접속](docs/experiment-remote.md) · [노트북 Codex 인계 프롬프트](docs/experiment-notebook-handoff.md)

| 실행 모드 | 사용할 수 있는 기능 | 실험 서버 |
| --- | --- | --- |
| 전송 모드 | 작업 관제탑, 계정 Fleet, 디스코드 송신 | 시작하거나 중지하지 않음 |
| 총합 관제탑 | 전송 기능과 수익화 실험 탭 | 실행 중인 서버에 연결하거나 새로 시작. LIVE 시작은 추가 확인 |

수동 실행 때마다 모드를 선택합니다. 실행 중에는 트레이 아이콘을 오른쪽 클릭하고 **실행 모드 변경**을 선택하세요. **수익화 실험 → 서버 종료**에서만 관제탑이 서버에 종료를 요청합니다. 창 종료와 전송 모드 전환 후에도 원격 관제는 계속됩니다.

1. Codex 관제탑을 사용하려면 Codex CLI를 설치하고 로그인합니다.
2. Discord 송신을 사용하려면 Discord 데스크톱 앱을 실행합니다.
3. `YeonsikPresence.exe`를 실행하고 위 두 모드 중 하나를 선택합니다.
4. Discord를 처음 설정할 때 Application ID를 입력하고 저장합니다.
5. 설정은 `%LocalAppData%\YeonsikPresence\settings.json`, 로그는 `%LocalAppData%\YeonsikPresence\logs\app.log`에 저장됩니다. Application ID 전체, 인증 토큰, 원문 프롬프트는 로그에 기록하지 않습니다.
6. 설정에서 **Windows 시작 시 자동 실행**을 켜면 Windows 로그인 시 전송 모드가 최소 창으로 시작됩니다. 서버 자동 실행 등록은 별도입니다.

Discord가 꺼져 있어도 앱은 계속 실행되며 5초마다 같은 RPC 클라이언트로 재연결을 시도합니다. 메인 창을 최소화하거나 **최소 모드**를 누르면 항상 위에 표시되는 작은 창으로 전환되어 `진행 작업 수`, `CLI Codex 남은 한도 + 게이지`, `초기화까지 남은 시간`만 보여줍니다. 작은 창의 **전체 보기**와 **트레이**로 표시 방식을 바꿀 수 있습니다. 트레이 메뉴에서도 Show, 최소 모드, Apply Presence, Stop Presence, Settings, Exit를 쓸 수 있으며, 메인 창의 X와 Exit는 Presence를 지운 뒤 프로세스를 종료합니다.

계정 Fleet에서 **+ 계정 추가**를 누르면 앱이 `%LocalAppData%\YeonsikPresence\codex-accounts\{profile-uuid}`를 만들고 그 경로를 `CODEX_HOME`으로 지정한 Codex 로그인 절차를 엽니다. 로그인 뒤 Fleet poll이 `account/read`와 `account/rateLimits/read`로 계정을 검증하고 자동 등록합니다. 기존 기본 `~/.codex` 로그인 계정이 첫 실행에서 발견되면 **기존 기본 계정 가져오기**로 전용 profile에 복사해 검증할 수 있습니다. 카드에서 이름 변경, 위/아래 순서 변경, 새로고침, 다시 로그인, 제거를 수행할 수 있습니다.

## 관제탑 데이터 경계

- 로컬 목록은 시작 시 최신 대화형 채팅 1건만 표시한 뒤, 새로 생성되거나 다시 활동한 채팅을 ID 기준으로 한 번씩 자동 추가합니다. 최신 20건만 가볍게 탐색하고 화면에는 최대 10개를 유지하므로 전체 히스토리와 하위 에이전트 세션을 순회하지 않습니다.
- 작업 상태는 `전체 → 진행·실행/최근 활동 → 대기·입력 필요 → 대기·승인 필요 → 종료·완료 → 문제·실패 → 기타·상태 불명` 순서의 버튼으로 필터링하며, 선택 상태와 작업 행의 상태 색상을 구분해 표시합니다.
- 이 앱이 연 App Server 연결에서 상태 이벤트를 받은 작업만 **Live**입니다.
- Codex 데스크톱이 소유한 채팅은 별도 App Server 연결에 실시간 이벤트가 전달되지 않을 수 있습니다. 이 경우 최근 60초 안에 채팅의 rollout 파일 수정 시각 또는 공식 `updatedAt`이 갱신되면 **Observed / 최근 활동**으로 표시합니다. rollout 파일 내용은 읽지 않습니다.
- 새 App Server에서 `notLoaded`로 보이는 저장 작업은 완료나 대기로 추정하지 않고 **Persisted / 상태 불명**으로 표시합니다.
- Cloud 작업은 현재 CLI가 `codex cloud list --json`을 지원할 때만 표시합니다.
- 토큰, 예산, 사용량 정보가 공식 응답에 없으면 `0`으로 추정하지 않고 **정보 없음**으로 표시합니다.
- 초기화권은 App Server의 공식 응답을 우선 사용합니다. 공식 응답에 없거나 상세 목록이 비어 있을 때만 profile별 Codex `auth.json`의 현재 ChatGPT 인증으로 조회 전용 `GET /backend-api/wham/rate-limit-reset-credits`를 best-effort 호출해 개수·상태·지급 시각·정확한 만료 시각을 보강합니다. access/refresh token과 cookie는 설정/Registry/로그에 저장하지 않으며, Registry에는 중복 검사용 비밀값이 아닌 identity fingerprint만 기록합니다.
- 위 상세 경로는 ChatGPT 내부 backend 경로이므로 변경되거나 실패할 수 있습니다. 실패해도 작업 목록과 기존 Rate Limit은 유지하고 진단/사용량 화면에 상세 조회 상태만 표시합니다.
- 작업 관제탑·최소 모드·Discord Presence의 한도는 현재 사용 중인 기본 Codex CLI 계정의 canonical bucket(`codex`)을 유지합니다. 계정 Fleet는 작업 목록/Cloud/usage를 수집하지 않고 계정별 `account/read`, `account/rateLimits/read`, reset-credit만 조회합니다. Fleet의 5시간/주간 구분은 `primary`/`secondary` 위치가 아니라 서버가 준 `windowDurationMins`(300/10080)로 분류하며, 모델별 보조 버킷은 섞지 않습니다.
- Fleet countdown은 저장된 `resetsAt`을 기준으로 로컬 1초 timer에서 계산합니다. 서버가 값을 주지 않으면 `정보 없음`이고, 사용하지 않은 quota의 reset 시각이 조회마다 움직이면 `미개시 / 초기화 시각 미확정`으로 표시합니다.
- 일반 ChatGPT 대화와 예약 작업은 공식 외부 조회 수단이 확인되지 않아 읽지 않습니다.
- 설치된 CLI 버전이 `account/usage/read`를 지원하지 않으면 해당 통계만 사용 불가로 표시하며, 작업 목록과 rate limit은 계속 갱신합니다.

새 로컬 채팅 탐색은 5초 주기로 수행하고, 현재 App Server 연결에서 `thread/started` 같은 이벤트를 받으면 즉시 재조회를 예약합니다. 계정·사용량·Cloud 전체 갱신은 30초 주기 및 수동 새로고침으로 수행합니다. 로컬 연결, 인증, Cloud 지원 여부, JSON-RPC 오류와 stderr 요약은 **진단** 탭에서 확인할 수 있습니다.

Fleet poll은 모든 profile을 대상으로 하되 동시 계정 조회 수를 제한합니다. 계정별 App Server는 quota 조회 동안만 실행되고 종료됩니다. Registry에는 profile UUID, 표시명, 정렬 순서, 전용 `CODEX_HOME` 경로, account ID/이메일/Plan과 identity fingerprint만 저장됩니다.

## Discord Developer Portal 설정

1. [Discord Developer Portal](https://discord.com/developers/applications)에서 Application을 새로 만듭니다.
2. Discord에 `Playing with ChatGPT`로 표시하려면 Application 이름을 **`with ChatGPT`**로 지정합니다.
3. **General Information**에서 Application ID를 복사합니다.
4. **Rich Presence → Art Assets**에 권장 크기 1024×1024의 이미지를 올립니다.
5. 기본 키는 `chatgpt`, `yeonsik`입니다. Discord Portal에서 키가 소문자로 정규화될 수 있으므로 코드와 설정에서도 소문자를 사용하세요.
6. Discord 데스크톱 앱을 실행하고 본 앱에 ID를 저장합니다.

실행 중 Presence는 Details `진행 N`, State `한도 N% 남음 · 남은 시간 후 초기화`를 사용합니다. 큰 이미지 `chatgpt`, 작은 이미지 `yeonsik`, 경과 시간 설정과 유효한 http(s) URL 버튼은 기존 설정을 유지합니다.

## 문제 해결

- **Discord not detected / Connection failed**: Discord 데스크톱 앱이 실행 중인지 확인합니다. 재시작 없이 5초마다 재연결합니다.
- **Activity가 보이지 않음**: Discord의 Activity Status 공유 설정과 올바른 Application ID를 확인합니다.
- **이미지가 보이지 않음**: Art Asset 업로드 완료 후 키가 정확히 일치하는지, 모두 소문자인지 확인합니다.
- **관리자 권한 문제**: Discord와 이 앱은 같은 권한 수준으로 실행하세요. Discord만 관리자 권한이면 일반 권한 앱의 RPC 접근이 막힐 수 있습니다.
- **표시가 잠시 캐시됨**: Discord 클라이언트 표시 반영에 시간이 걸릴 수 있습니다. Stop/Apply로 다시 적용할 수 있습니다.
- **두 번째 실행이 종료됨**: 의도된 단일 인스턴스 동작입니다. 기존 창 또는 트레이 아이콘을 사용하세요.
- **관제탑에 Codex CLI 없음**: `codex --version`과 PATH를 확인합니다. Windows npm 설치의 `codex.cmd`도 자동 탐지합니다.
- **관제탑 인증 필요**: 터미널에서 Codex CLI 로그인을 완료한 뒤 **수동 새로고침**을 누릅니다.
- **Fleet 계정 인증 필요**: 해당 카드의 **다시 로그인**을 눌러 전용 Codex 로그인 창을 완료한 뒤 카드 상태가 갱신될 때까지 기다립니다.
- **Fleet 계정이 중복으로 보이지 않음**: 같은 서버 account identity를 가진 profile은 기존 profile에 병합되며 새 profile은 중복 등록되지 않습니다.
- **Cloud 기능 미지원**: 현재 CLI의 `codex cloud list --help` 지원 여부를 확인합니다. 미지원이어도 로컬 관제탑과 Discord 기능은 정상 동작합니다.

강제 종료나 PC 전원 차단까지 Ghost Presence 제거를 보장하지는 않습니다. 정상적인 종료 경로에서는 Presence를 명시적으로 지웁니다.

## 개발 및 배포

```powershell
dotnet restore .\YeonsikPresence\YeonsikPresence.csproj
dotnet build .\YeonsikPresence\YeonsikPresence.csproj -c Release
dotnet run --project .\YeonsikPresence.Tests\YeonsikPresence.Tests.csproj -c Release
.\publish.ps1
```

실행 중인 `YeonsikPresence.exe`가 기본 Release 출력 파일을 잠그고 있다면 앱을 정상 종료하거나, 검증용으로 별도 `OutDir`을 지정합니다.

단일 실행 파일은 `dist\YeonsikPresence.exe`입니다. 실험 서버까지 포함하려면 `.\scripts\Package-Experiment.ps1`로 Windows x64 ZIP을 만들고 전체 압축을 푼 뒤 설치하세요.
