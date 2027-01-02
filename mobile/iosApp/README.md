# GPT Controller · iPhone 계정 한도와 위젯

실기기 빌드는 `Package GPT Controller for iPhone` 워크플로에서 만든다. macOS와 Xcode가 있는 환경에서는 `bash mobile/iosApp/package-device.sh`로 같은 무서명 IPA와 SHA-256을 만들 수 있다. 기기 서명과 계정 인증은 로컬에서 진행한다.

## iPhone 단독 조회가 기본이다

1. 처음에는 **iPhone 단독**이 선택된다. 인터넷 연결과 계정 승인이 필요하다. 노트북 주소, 조회 키, Windows 프로그램은 필요 없다.
2. **ChatGPT 계정 추가**에서 구분용 별명을 입력하고 **기기 코드 받기**를 누른다. **이 iPhone에서 로그인** 또는 **PC에서 열 링크 공유**를 선택한다. PC에서 직접 [기기 인증 페이지](https://auth.openai.com/codex/device)를 열어도 된다. 본인 브라우저에서 계정을 확인하고 iPhone에 표시된 코드를 직접 입력한다. 공유 링크에는 주소만 포함된다. 타인이 전달한 코드를 입력하거나 이 코드를 공유하지 않는다.
3. 앱에서 **승인 완료 · 사용량 조회**를 누른다. 승인 전에 확인을 시작했다면 **확인 중단**으로 대기를 취소한다. 계정을 추가할 때마다 브라우저의 로그인 계정을 확인한다.
4. 계정별 새로고침, 전체 새로고침, 당겨서 새로고침을 사용할 수 있다. 앱을 새로 시작하면 Keychain에서 등록된 계정을 복원하고 조회한다. 초 단위 카운트다운에는 네트워크를 사용하지 않는다.
5. **계정 관리**에서 표시 이름 변경, 위젯 우선 계정 지정, 다시 로그인, 로그아웃, 기기에서 제거를 선택한다. 로그아웃하면 기기 세션이 지워지고 카드와 위젯에서 한도 값이 숨겨진다. 이름과 이전 기록까지 지울 때는 **이 기기에서 제거**를 사용한다.

선택한 조회 위치는 다음 실행에도 유지된다. 두 위치의 계정과 로그인 정보는 분리된다. 단독 조회가 실패해도 노트북에 자동 연결하지 않는다. 조회 위치를 바꿀 때는 위젯의 이전 데이터와 회복 알림 비교 기준을 지운다.

### 데이터 출처와 한계

| 항목 | 표시 규칙 |
| --- | --- |
| 조회 대상 | Android와 같은 Codex 5시간·주간 잔여율, 사용률, 초기화 예정 시각, 초기화권과 만료 시각이다. 일반 ChatGPT 대화 전체의 메시지 수와는 범위가 다르다. |
| iPhone 단독 | 공용 Kotlin의 기기 코드 인증과 직접 조회를 사용한다. 기존 클라이언트의 Codex OAuth 설정과 ChatGPT 내부 경로에 의존한다. [Sign in with ChatGPT](https://developers.openai.com/siwc/quickstart)에서 이 방식의 제3자 한도 조회 지원을 확인하지 못했다. 서비스가 제한하면 중단하며 지원 여부와 이용 조건은 실제 배포 전에 확인한다. |
| 노트북 선택 | Windows의 [Codex App Server](https://developers.openai.com/codex/app-server/)에서 `account/rateLimits/read`로 읽은 결과를 전용 HTTPS 연결로 받는다. |
| 값이 없을 때 | UNKNOWN 또는 미확인으로 표시한다. 사용률만 제공되면 공용 계산식으로 잔여율을 산출한다. 단독 모드는 사용량 응답에 포함된 요금제만 표시한다. 초기화권 상세 조회가 실패해도 사용량 응답의 유효한 한도와 명시된 개수는 유지한다. |
| 조회 시각 | 계정별 마지막 정상 조회 시각을 기준으로 한다. 실패, 조회 후 5분 경과, 확정 초기화 또는 초기화권 만료 시각 경과 시 이전 기록으로 구분한다. 시간이 지나도 자동으로 100%로 바꾸지 않는다. |
| 회복 알림 | 기본 해제다. 첫 유효 조회를 비교 기준으로 삼는다. 5시간 잔여가 100%로 돌아온 경우와 확정 주기 변경만 확인한 경우를 각각 확인과 추정으로 구분한다. |

## 위젯 사용

앱에서 한 번 조회한 뒤 홈 화면 또는 잠금 화면의 위젯 추가 메뉴에서 **GPT Controller → 계정 한도**를 선택한다. 앱 설정에서 **우선 계정**을 바꿀 수 있다. 처음에는 로그인한 첫 계정이 대상이다.

- 홈 화면은 우선 계정부터 최대 네 계정의 5시간·주간 잔여량을 표시한다. 대형은 계정별 카드에 잔여량 막대와 초기화권을 표시한다. 소형과 중형은 표로 표시한다. 이름 대신 계정 번호를 쓰며 **홈 화면에 계정 이름 표시**를 켜면 별명을 사용한다. 이메일이나 비밀 정보는 별명으로 쓰지 않는다.
- 잠금 화면은 앱 목록에서 로그인된 첫 계정의 5시간·주간 잔여량과 초기화권 개수만 표시한다. 시계 표시는 이전 기록 또는 미확인을 나타낸다. 시스템의 민감한 정보 표시 설정에 따라 수치가 가려질 수 있다.
- 위젯 추가 화면의 예시 수치는 미리보기에서만 사용한다. 실제 위젯은 앱의 마지막 조회 기록을 표시한다.
- 앱에서 조회하거나 계정을 바꾸면 위젯에 갱신을 요청한다. **위젯 백그라운드 갱신**은 기본 해제다. 켜면 다음 초기화 30초 뒤 또는 30분 뒤 중 더 이른 시각에 갱신을 요청한다. 회복 알림만 켰을 때의 기본 간격은 6시간이다. [백그라운드 작업](https://developer.apple.com/documentation/backgroundtasks/bgtaskrequest/earliestbegindate)과 [위젯 표시 갱신](https://developer.apple.com/documentation/widgetkit/keeping-a-widget-up-to-date) 시점은 iOS가 결정한다.
- 앱 전용 Keychain에 계정 세션을 보관한다. 기기 인증 코드는 메모리에만 유지한다. 앱 전용 UserDefaults에는 설정과 알림 비교값을 저장한다. 위젯은 공유 컨테이너의 표시용 JSON만 읽는다. 프로필 ID, 원문 응답, 로그인 코드, 인증 정보, 노트북 주소는 위젯에 전달하지 않는다. 재부팅 후에는 첫 잠금 해제가 필요하다.
- 재서명 과정에서 App Group이 빠지면 계정 이름을 제외한 최대 네 계정의 표시값을 기기 전용 Keychain 항목에 저장한다. [Keychain 접근 그룹](https://developer.apple.com/documentation/security/sharing-access-to-keychain-items-among-a-collection-of-apps)이 일치해야 위젯도 읽을 수 있다. 같은 키체인 그룹으로 서명된 다른 앱도 이 요약을 읽을 수 있다. 권한이 일치하지 않아 UNKNOWN이 계속되면 공통 App Group을 지정해 앱과 위젯을 다시 서명한다.

## 설치 준비

- macOS에서 `GPTController.xcodeproj`와 공유 스킴 `GPTController`를 사용한다. iOS 16 이상, Swift 5 언어 모드다. [기기 서명과 실행 안내](https://developer.apple.com/documentation/xcode/running-your-app-on-simulated-or-physical-devices)를 참고한다. 서명 팀과 App Store 배포용 아이콘은 미설정이다.
- 앱과 `FleetWidget`에 동일한 서명 팀과 허용된 [App Group](https://developer.apple.com/documentation/xcode/configuring-app-groups)을 지정한다. 기본값은 `group.com.yeonsik.chatgptcontroller.mobile`이다. 변경 시 두 entitlements 파일과 `WidgetSnapshot.swift`의 이름을 모두 맞춘다. 위젯의 번들 ID는 앱의 번들 ID로 시작해야 한다.
- `mobile` 프로젝트 전체와 Gradle 래퍼, 호환되는 JDK 및 Xcode가 필요하다. 공유 모듈에서 Android 플러그인도 설정하므로 Android SDK 위치를 요구할 수 있다. 앱 타깃에 [Kotlin Multiplatform 직접 연동](https://kotlinlang.org/docs/multiplatform/multiplatform-direct-integration.html) 단계를 정의했다. 추후 Xcode 빌드 때만 `FleetShared` 정적 프레임워크를 만든다. 위젯은 해당 프레임워크를 사용하지 않는다. 기존 `Legacy/` 셸은 타깃에서 제외한다.

## 선택 사항 · 노트북 연결

기존 설치본과 이전 배포 ZIP에는 iOS 전용 API가 없다. 이 모드에서만 Windows 관제 서버가 필요하다. 계정 등록과 재로그인은 Windows Fleet에서 관리한다. iPhone에서 노트북 계정의 이름을 바꾸거나 연결을 해제해도 노트북 원본에는 영향을 주지 않는다.

1. 추후 **같은 소스 버전**의 Windows 관제 서버를 배포한다. [원격 접속 가이드](../../docs/experiment-remote.md)에 따라 관리자 전용 사설망과 HTTPS 주소를 준비한다. iPhone에 노트북의 127.0.0.1 주소를 입력하지 않는다.
2. 해당 노트북에서 Codex CLI에 로그인한 프로필을 준비한다. Windows Fleet의 등록된 프로필을 쓰려면 `EXP_IOS_INCLUDE_FLEET=1`을 명시한다. 별도 CEO·GPT 역할은 [프로필 설정](../../docs/experiment-agents.md)에 따라 실제로 분리한 두 홈 경로를 지정한다. 동일한 홈을 두 역할에 중복 설정하지 않는다.
3. 노트북의 `%LOCALAPPDATA%\YeonsikPresence\Experiments\controller.env`에 필요한 값만 설정한다. 기존 환경 파일은 업데이트로 덮어쓰지 않으므로 신규 키는 직접 추가한다. iOS 전용 키는 비밀번호 관리자에서 생성한 고유한 무작위 값으로 설정한다. 영문 대소문자, 숫자, 밑줄, 하이픈만 허용하며 32~128자, 서로 다른 문자 12종 이상이어야 한다. 관리자 비밀번호, 제공자 키, 계정 토큰을 재사용하지 않는다.
4. `EXP_MODE=LIVE`는 기존 실험 실행 기능도 활성화할 수 있다. 조회 전용으로 운용할 경우 **유료 모델 키와 Discord Webhook을 비우고**, 별도 빈 실험 데이터 경로를 사용해 기존 승인 작업이 재개되지 않도록 한다. 기존 운영 중인 인스턴스는 사전 확인 없이 바꾸지 않는다.
5. iPhone 앱에서 **노트북 → 노트북 연결**을 선택하고 같은 HTTPS 주소와 전용 조회 키를 입력한다. 최초 연결은 캐시 조회로 검증한 뒤 전체 새로고침을 요청한다. 웹 관리자 로그인이나 ChatGPT 인증 정보를 요구하지 않는다. 앱 안에서는 전체·개별 갱신, 당겨서 새로고침을 지원한다.

```dotenv
# 예시. 아래 빈 키 상태에서는 API가 꺼져 있다.
EXP_MODE=LIVE
EXP_REMOTE_ORIGIN=https://lab-notebook.example.ts.net
EXP_IOS_READ_KEY=
EXP_IOS_INCLUDE_FLEET=1
```

### 노트북 인증과 저장

- TEST, 미설정 키에서는 iOS API가 비활성이다. iOS 키는 사설 HTTPS 프록시의 정확한 Host에서만 허용한다. URL 매개변수, 쿠키, 다른 호스트로의 리디렉션을 사용하지 않는다.
- `GET /api/ios/fleet`는 메모리의 마지막 상태만 반환한다. `POST /api/ios/fleet/refresh`에 빈 JSON 객체 또는 익명 id를 보내면 전체 또는 한 계정을 조회한다. 서버는 동시에 한 번만 조회하고 15초 간격을 둔다. 계정당 8초, 한 번에 30초의 시간 예산이 있어 계정이 많으면 다음 새로고침이 필요할 수 있다. 비상 정지 중에는 새 조회가 차단된다.
- 반환 데이터는 역할 또는 익명 프로필 별칭, 검증한 요금제와 사용량, 시각, 상태로 제한한다. 이메일, 실제 계정 ID, 프로필 경로, 인증 파일, 원문 응답은 iPhone으로 보내지 않는다.
- iPhone의 연결 정보, 별명과 최근 기록은 [이 기기 전용 Keychain](https://developer.apple.com/documentation/security/ksecattraccessibleafterfirstunlockthisdeviceonly)에 저장한다. 기기를 잃어버리면 노트북에서 키를 교체하고 이전 기기의 사설망 접근도 차단한다.

## 설치 승인 후 검증할 항목

- 노트북을 끈 상태에서 첫 기기 로그인, 코드 취소와 재시도, 계정 두 개 등록, 앱 재실행 후 Keychain 복원, Android와 동일 계정 한도 비교
- 초기화권 상세 오류, 네트워크 단절, 인증 만료, 초기화 예정 시각 경과 후 실제 값과 이전 기록 구분
- 홈 화면 세 크기와 잠금 화면 세 형태, 계정 고정·변경, 이름 숨김, 로그아웃·제거 후 이전 표시 제거, 재부팅과 백그라운드 만료 처리
- 선택 연결에서 노트북 인증 실패와 복구, 웹 관리 경로 접근 차단, 연결 해제 후 iPhone 단독 계정 유지, 알림 중복 방지
