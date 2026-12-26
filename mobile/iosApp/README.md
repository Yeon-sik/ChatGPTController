# GPT Controller · iPhone 계정 한도

**현재 단계는 소스 구현 후 설치 대기다.** 이 변경에서는 Windows 서버와 iOS 앱 모두 빌드하거나 실행하지 않았다. 기존 설치본과 이전 배포 ZIP에는 iOS 전용 API가 없다. 아래 내용은 추후 빌드와 설치를 진행할 때 사용할 인수 기준이다.

## 범위

iPhone용 SwiftUI 프로젝트는 `GPTController.xcodeproj`이고 공유 스킴은 `GPTController`다. iOS 16 이상, Swift 5 언어 모드이며 설치 시 Apple 서명 팀과 사용 가능한 번들 ID를 지정한다. 서명 팀은 저장소에 넣지 않는다. [Apple 기기 실행 안내](https://developer.apple.com/documentation/xcode/running-your-app-on-simulated-or-physical-devices)를 따른다. 현재 App Store용 아이콘과 배포 서명은 준비하지 않았다.

기존 Windows의 계정별 조회 클라이언트와 구간 분류기를 노트북에서 사용한다. iPhone은 사용량만 읽는다. 계정 등록, 재로그인, 제거는 기존 Windows Fleet에 남는다. iPhone의 이름 변경과 연결 해제는 해당 기기에만 적용된다. 웹의 관리자 작업 큐, 지갑, 녹화에는 접근할 수 없다.

| 항목 | 표시 규칙 |
| --- | --- |
| 5시간 / 주간 | [Codex App Server](https://developers.openai.com/codex/app-server/)의 `account/rateLimits/read`에서 300분, 10,080분 구간을 각각 찾는다. 일반 ChatGPT 대화 전체의 사용량을 뜻하지 않는다. |
| 잔여 및 사용률 | 서버 값이 있는 경우에만 백분율로 표시한다. 막대는 잔여량이다. 값이 없으면 UNKNOWN이고 빈 구간을 0%로 표시하지 않는다. |
| 초기화 시간 | 확정 시각만 기기 현지 시간으로 변환한다. 초 단위 카운트다운은 기기에서 계산한다. 미개시와 미확정은 분리한다. |
| 초기화권 | 공식 응답의 개수와 확인된 만료 시각만 보여 준다. 데스크톱 내부 API 보강 경로를 사용하지 않으므로 상세 항목이 다를 수 있다. |
| 마지막 확인 | 시작 시 캐시, 실패, 5분 경과, 초기화 시각 경과 시 이전 기록으로 구분한다. 타이머가 끝나도 100%로 가정하지 않는다. |
| 알림 | 기본 해제다. 첫 유효 조회로 비교 기준을 만든다. 5시간 잔여가 100%로 회복된 경우와 새로운 확정 주기만 관측한 경우를 각각 확인과 추정으로 구분한다. |

## 연결 준비

1. 추후 **같은 소스 버전**의 Windows 관제 서버를 배포한다. [원격 접속 가이드](../../docs/experiment-remote.md)에 따라 관리자 전용 사설망과 HTTPS 주소를 준비한다. iPhone에 노트북의 127.0.0.1 주소를 입력하지 않는다.
2. 해당 노트북에서 Codex CLI에 로그인한 프로필을 준비한다. Windows Fleet의 등록된 프로필을 쓰려면 `EXP_IOS_INCLUDE_FLEET=1`을 명시한다. 별도 CEO·GPT 역할은 [프로필 설정](../../docs/experiment-agents.md)에 따라 실제로 분리한 두 홈 경로를 지정한다. 동일한 홈을 두 역할에 중복 설정하지 않는다.
3. 노트북의 `%LOCALAPPDATA%\YeonsikPresence\Experiments\controller.env`에 필요한 값만 설정한다. 기존 환경 파일은 업데이트로 덮어쓰지 않으므로 신규 키는 직접 추가한다. iOS 전용 키는 비밀번호 관리자에서 생성한 고유한 무작위 값으로 설정한다. 영문 대소문자, 숫자, 밑줄, 하이픈만 허용하며 32~128자, 서로 다른 문자 12종 이상이어야 한다. 관리자 비밀번호, 제공자 키, 계정 토큰을 재사용하지 않는다.
4. `EXP_MODE=LIVE`는 기존 실험 실행 기능도 활성화할 수 있다. 조회 전용으로 운용할 경우 **유료 모델 키와 Discord Webhook을 비우고**, 별도 빈 실험 데이터 경로를 사용해 기존 승인 작업이 재개되지 않도록 한다. 기존 운영 중인 인스턴스는 사전 확인 없이 바꾸지 않는다.
5. iPhone 앱의 연결 설정에 같은 HTTPS 주소와 전용 조회 키를 입력한다. 최초 연결은 캐시 조회로 검증한 뒤 전체 새로고침을 요청한다. 웹 관리자 로그인이나 ChatGPT 인증 정보를 요구하지 않는다. 앱 안에서는 전체·개별 갱신, 당겨서 새로고침을 지원한다.

```dotenv
# 예시. 아래 빈 키 상태에서는 API가 꺼져 있다.
EXP_MODE=LIVE
EXP_REMOTE_ORIGIN=https://lab-notebook.example.ts.net
EXP_IOS_READ_KEY=
EXP_IOS_INCLUDE_FLEET=1
```

## 인증과 저장

- TEST, 미설정 키에서는 iOS API가 비활성이다. iOS 키는 사설 HTTPS 프록시의 정확한 Host에서만 허용한다. URL 매개변수, 쿠키, 다른 호스트로의 리디렉션을 사용하지 않는다.
- `GET /api/ios/fleet`는 메모리의 마지막 상태만 반환한다. `POST /api/ios/fleet/refresh`에 빈 JSON 객체 또는 익명 id를 보내면 전체 또는 한 계정을 조회한다. 서버는 동시에 한 번만 조회하고 15초 간격을 둔다. 계정당 8초, 한 번에 30초의 시간 예산이 있어 계정이 많으면 다음 새로고침이 필요할 수 있다. 비상 정지 중에는 새 조회가 차단된다.
- 반환 데이터는 역할 또는 익명 프로필 별칭, 검증한 요금제와 사용량, 시각, 상태로 제한한다. 이메일, 실제 계정 ID, 프로필 경로, 인증 파일, 원문 응답은 iPhone으로 보내지 않는다.
- iPhone의 연결 정보, 별명과 최근 기록은 [이 기기 전용 Keychain](https://developer.apple.com/documentation/security/ksecattraccessibleafterfirstunlockthisdeviceonly)에 저장한다. 알림 중복 방지용 익명 관측값은 이 앱의 UserDefaults에 저장한다. 기기를 잃어버리면 노트북에서 키를 교체하고 이전 기기의 사설망 접근도 차단한다.
- 알림을 켰을 때만 다음 확정 초기화 30초 뒤 또는 6시간 뒤 중 빠른 시각을 기준으로 갱신을 요청한다. [Apple의 백그라운드 실행 정책](https://developer.apple.com/documentation/backgroundtasks/bgtaskrequest/earliestbegindate)에 따라 해당 시각에 실행된다는 보장은 없다. iPhone 홈 화면 위젯과 잠금 화면 상시 표시는 현재 범위에 포함되지 않는다.

## 이전 소스와 설치 후 확인 항목

기존 Kotlin Multiplatform 기반 SwiftUI 로그인 셸은 `Legacy/`에 보존했다. 해당 구현은 공개 지원을 확인하기 어려운 직접 조회 경로에 의존한다. 새 iPhone 타깃은 이 경로와 FleetShared 프레임워크를 사용하지 않는다. Android 및 공용 Kotlin 소스는 이 변경에서 수정하지 않았다.

추후 설치 승인 후 확인할 항목은 아래와 같다.

- Xcode에서 서명, 실제 기기 설치, 최초 실행과 Keychain 복원
- 권한 없는 요청 차단, 조회 키의 웹 관리 경로 접근 차단, 연결 해제 후 기기 데이터 제거
- 같은 계정의 Windows와 iPhone에서 5시간·주간 잔여율, 초기화 예정 시각, 제공되는 초기화권 일치 여부
- 노트북 연결 끊김과 복구, 만료 후 이전 기록 표시, 알림 중복 방지 및 백그라운드 지연
