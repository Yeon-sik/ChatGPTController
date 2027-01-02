# GPT Controller 실험 노트북 설치

**첫 작업은 TEST에서 에이전트 간 위임과 비상 정지를 확인하는 것이다.** 초기 자본은 100 USD로 설정되어 있다. 지갑에 돈이 들어왔다고 가정하지 않는다. 시작일은 해당 모드의 저장소를 처음 초기화한 시각이다.

## 1. Windows 준비

- Windows 10/11 x64의 실험 전용 일반 사용자로 실행한다. 설치는 PowerShell 7을 권장한다. 재부팅 후에는 같은 Windows 계정으로 로그인해야 한다. 내장 화면은 Microsoft Edge WebView2 Runtime을 사용한다. 런타임이 없으면 탭에서 **브라우저로 열기**를 사용한다.
- 배포 ZIP은 .NET과 ASP.NET Core, Windows Desktop 런타임을 포함한다. Actions에서 받았다면 내부의 `GPT-Controller-win-x64.zip`까지 풀고 `app`과 `scripts`, `.env.example`이 나란히 있는 위치에서 PowerShell을 연다.
- 소스에서 직접 설치할 때는 .NET 8 대상 빌드를 지원하는 SDK와 .NET 8 Desktop, ASP.NET Core 런타임이 필요하다. 소스 루트에서 같은 설치 명령을 사용한다. 다른 PC에 옮길 ZIP은 `./scripts/Package-Experiment.ps1`로 만든다.
- 기존 데스크톱 앱의 설정, 모바일 앱, 기본 Codex 프로필과 실험 DB는 각각 별개다. 기존 데스크톱 자동 시작 설정도 바꾸지 않는다.

## 2. 설치와 로그인

```powershell
.\scripts\Install-Experiment.ps1
```

기본 설치는 바탕화면에 **GPT Controller** 바로가기를 만든다. 이름이 겹치면 번호가 붙는다. `-NoShortcut`으로 생성을 생략할 수 있다. 기존 바로가기는 이전 실행 파일을 가리킬 수 있다. 새 바로가기 또는 설치 폴더의 `YeonsikPresence.exe`를 연다.

- **전송 모드**는 기존 사용량 확인과 Discord 전송에 사용한다. 실험 서버를 건드리지 않는다.
- **총합 관제탑**은 **수익화 실험** 탭을 먼저 연다. 설치한 TEST 서버를 시작하거나 기존 서버에 연결한다. LIVE 기동은 확인 후에만 진행한다. 기존 Discord 설정이 없어도 대시보드에 로그인할 수 있다.
- 트레이에서 **실행 모드 변경**을 선택할 수 있다. 창 닫기와 전송 모드 전환 후에도 서버는 유지된다. 실험 탭의 **서버 종료**로 별도 종료한다. 중지한 상태에서 새로고침하면 상태만 조회한다.
- 서버 상태는 10초마다 로컬 로그인 화면과 비인증 API의 401 응답을 확인한다. 상단 **새로고침**은 내장 페이지의 입력 내용을 유지한다. 실험 데이터 갱신은 대시보드 안의 **새로고침**을 사용한다. 외부 접속 주소는 `EXP_REMOTE_ORIGIN`의 설정값이다. **주소 복사**가 가능해도 실제 원격 접속은 다른 기기로 검증해야 한다.

**비밀번호는 사용자 본인만 확인한다.** 녹화와 화면 공유를 끈 뒤 별도 PowerShell 창에서 다음 명령을 실행하고 창을 닫는다. 채팅이나 로그에 출력을 붙여 넣지 않는다.

```powershell
& "$env:LOCALAPPDATA\YeonsikPresence\ExperimentApp\Start-Experiment.ps1" -ShowPassword
```

내장 화면 또는 [로컬 대시보드](http://127.0.0.1:5138)에 로그인한다. 비밀번호는 Windows 사용자에게 귀속되는 [DPAPI](https://learn.microsoft.com/en-us/powershell/module/microsoft.powershell.security/convertfrom-securestring)로 보호한다. 다른 노트북에는 설치 명령으로 새 비밀번호를 만든다.

| 로컬 위치 | 역할 |
| --- | --- |
| `%LOCALAPPDATA%\YeonsikPresence\ExperimentApp` | 설치된 프로그램, 실행 스크립트, 선택적으로 실행할 기존 데스크톱 앱 |
| `%LOCALAPPDATA%\YeonsikPresence\Experiments\controller.env` | 첫 설치 때만 복사하는 UTF-8 설정 파일. API 키와 Webhook은 입력한 경우 평문이므로 해당 사용자만 접근하게 한다. |
| `%LOCALAPPDATA%\YeonsikPresence\Experiments\admin.dpapi` | 관리자 비밀번호의 Windows 암호화본 |
| `%LOCALAPPDATA%\YeonsikPresence\Experiments\test` 및 `live` | 모드별 SQLite와 로컬 보관함. `EXP_DATA_ROOT`를 바꾸면 지정한 로컬 디렉터리 아래에 생성 |
| `%LOCALAPPDATA%\YeonsikPresence\Experiments\startup.log` | 실행 파일 비정상 종료 시각과 종료 코드 |

총합 관제탑은 서버 실행 파일에 모드만 넘긴다. 서버가 직접 설정과 DPAPI 비밀번호를 읽는다. 별도 PowerShell에서 `.\scripts\Start-Experiment.ps1 -StopServer`로도 종료할 수 있다. 일반 종료 후 아직 시작되지 않은 배정 작업은 다음 실행에서 재개될 수 있다. 재개를 원하지 않으면 **비상 정지**를 먼저 누른다. 포트를 포함한 설정은 서버 종료 후 변경한다.

- 설치 폴더가 기본값이면 `& "$env:LOCALAPPDATA\YeonsikPresence\ExperimentApp\Start-Experiment.ps1"`로도 실행할 수 있다.
- Windows 자동 실행은 두 가지다. 데스크톱 앱의 **Windows 시작 시 자동 실행**은 전송 모드를 최소 창으로 연다. 설치 스크립트의 `-AutoStart`는 별도 Run 키 `GPTExperiment`로 서버 자체를 시작하므로 앱의 모드 선택 및 LIVE 확인 창을 거치지 않는다. 일반 설치는 이 항목을 새로 등록하거나 해제하지 않는다. 기존 등록을 해제하려면 두 프로그램을 종료한 뒤 설치 시 `-DisableAutoStart`를 사용한다.
- 비밀번호 교체는 종료 후 `-RotatePassword`를 붙여 다시 설치한다. 기존 운영 설정과 DB는 유지된다.
- 소스 실행 시 별도 프로세스 환경에 20~200자의 무작위 `EXP_ADMIN_PASSWORD`를 지정하고 `dotnet run --project ExperimentController`를 사용한다. 이 경로는 설치본의 설정 파일을 자동으로 읽지 않는다. 설치본 런처는 설정 파일의 `EXP_이름=값`만 읽고 관리자 비밀번호는 DPAPI에서 주입한다. 따옴표, 변수 치환, 인라인 주석은 지원하지 않는다.

## 3. TEST 인수 확인

1. 상단 TEST 표시와 노트북 연결 시각을 확인한다. 첫 조회에서 CPU가 UNKNOWN이면 5초 후 수동 새로고침한다.
2. 개요에서 **작업 추가**를 누르고 ChatGPT CEO를 선택한다. 목표에 ‘위임 확인’을 쓰고 자동 위임을 선택하여 배정 및 실행한다. 5초 뒤 새로고침한다. CEO 결과와 자식 작업 1건의 완료 여부를 확인한다. TEST 응답은 전달 경로 검증용으로 고정되어 있다.
3. 작업 목표를 눌러 결과 파일, 선행 작업, 시작 시각을 본다. 다른 작업은 대기열에 저장한 뒤 별도로 실행할 수 있다. 우선순위는 5가 가장 높다. 선행 결과 전송은 체크한 작업에만 적용된다.
4. 새 작업 배정 후 비상 정지를 누른다. 서버를 재시작해 정지 상태가 유지되고, 정지 해제만으로 취소된 작업이 살아나지 않는지 확인한다.
5. 재무에서 수동 평가를 등록하고 활동 기록에서 해당 기간을 조회한다. 녹화 보관함에서 일별 보고서를 내려받는다. TEST에서 Drive, Discord 알림과 외부 API 호출은 꺼져 있다.
6. 다른 기기에서 [원격 접속 안내](experiment-remote.md)를 따라 TEST를 확인한다. 노트북 덮개 닫기와 절전 설정, 디스크 여유, 전원과 인터넷 연결도 확인한다.

## 4. LIVE로 전환

종료 후 `controller.env`의 `EXP_MODE=LIVE`를 설정한다. 처음에는 키 없이 시작해 MANUAL 처리를 확인한다. 화면의 계정 유형은 목표 구성이다. 구독 로그인과 API 실행 권한은 각각 확인해야 한다. LIVE는 별도 DB로 시작한다. TEST에서 작성한 전략과 과제를 자동으로 이전하지 않는다.

- [에이전트 운용](experiment-agents.md)에서 공식 API 또는 수동 처리 방식을 설정한다. API 비용 상한은 제공자 측에서도 관리한다. 실행 결과는 텍스트이며 응답이 파일, 브라우저나 지갑을 직접 조작하지 않는다.
- [지갑 조회](experiment-finance.md)는 Ethereum 메인넷 ETH 범위다. 실험하려는 체인과 자산이 다르면 조회를 켜지 않는다.
- [녹화와 Drive](experiment-archive.md)는 검토한 파일만 공유한다. 전용 영역 밖에도 민감 창을 띄우지 않는 실험 전용 세션이 안전하다. 지갑 시드, 개인키, 계정 비밀번호는 어떤 작업 내용에도 넣지 않는다.
- Discord 상태를 표시하려면 설치된 `YeonsikPresence.exe`를 실행하고 기존 방식으로 Application ID를 설정한다. 예전 버전이 이미 실행 중이면 정상 종료 후 새 버전을 연다. LIVE에서 `EXP_PRESENCE=1`을 설정하면 같은 Windows 계정의 데스크톱 앱이 요약을 읽는다. 상태 버튼은 기존 설정의 URL을 사용한다. 원격 URL은 접근을 허용할 범위를 확인한 뒤 넣는다.
- 알림을 보낼 경우 실험 전용 비공개 채널의 [Discord Webhook](https://docs.discord.com/developers/resources/webhook)을 직접 만들고 `EXP_DISCORD_WEBHOOK`에 넣는다. 설정 시 LIVE 기동부터 알림이 발송될 수 있다. `EXP_REMOTE_ORIGIN`이 있으면 채널에 주소도 표시된다. 알림은 송신 전용이다.

## 5. 업데이트와 보존

API 작업과 녹화를 정지하고 서버를 종료한다. 실행 중인 SQLite 파일 하나만 복사하지 않는다. 종료 후 모드 폴더 전체를 신뢰할 수 있는 로컬 저장소에 백업하고 같은 경로로 새 버전을 설치한다. 임의의 기존 DB를 TEST에서 LIVE로 복사하지 않는다. 로그인 비밀번호 파일이나 API 키 설정, 검토 전 영상을 배포 ZIP 또는 Drive에 넣지 않는다.
