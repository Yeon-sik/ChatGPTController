# ChatGPTController | Project Detail

2026-10-05 (Asia/Seoul) 갱신. Primary source boundary는 [main@77f7e66](https://github.com/Yeon-sik/ChatGPTController/tree/77f7e667f70a09cd18b77894bfa5d9f451a24280)이다. source 설명과 실제 검증 결과를 구분한다. [빠른 소개](./Project_Intro.md)를 참고한다.

## 1. 문서 목적과 범위

Windows .NET 도구는 Codex 작업·계정 Fleet를 조회하고 Discord Presence에 요약을 보낸다. 별도 Kotlin Multiplatform 모바일 클라이언트는 Android/iOS 계정 인증과 quota·reset-credit 조회를 다룬다.

Windows는 App Server·지원 Cloud CLI와 profile별 bounded 조회를 사용한다. 모바일은 독립 OAuth·secure credential store와 공통 Fleet 계약으로 quota를 표현하고 미개시·누락은 unknown으로 보존한다.

- 최근 main에는 모바일 auth lifecycle·background refresh·secure login link 공유, Windows/mobile Fleet 계약 정합과 런처 아이콘이 반영됐다.

미병합 branch, 사용자 미커밋 작업과 명시하지 않은 운영 검증은 기능 완료 근거에 포함하지 않는다.

## 2. 시스템 아키텍처

```text
Windows WinForms -> Control Tower projector / snapshot
  -> Codex App Server JSON-RPC + supported Cloud CLI
  -> Fleet coordinator -> per-profile reader / process cleanup
  -> Discord formatter -> local Discord RPC
mobile/shared -> OAuth lifecycle / direct usage adapters
  -> common Fleet quota/reset-credit projection / secure-store interface
mobile/androidApp -> Compose / Keystore / JobScheduler
mobile/iosApp -> SwiftUI / Keychain / BGAppRefreshTask
Desktop·mobile 인증 session과 credential persistence는 독립
```

## 3. 데이터 모델과 불변식

- 누락 quota·usage·reset 시각은 0이 아닌 unknown이다. windowDurationMins로 5시간/주간을 분류한다.
- 직접 이벤트가 있는 상태만 Live다. 파일 수정은 Observed 근거이며 Persisted/notLoaded를 실행·완료로 추정하지 않는다.
- Fleet는 계정·quota만 읽고 concurrency slot은 transport cleanup 이후 반환한다.
- 모바일은 Desktop auth.json을 읽거나 복사하지 않는다. credential은 platform secure store가 소유하며 logout/removal 때 제거한다.
- usage 401은 최대 한 번의 refresh와 한 번의 재조회로 처리한다. terminal auth 오류는 재인증 상태로 전환한다.
- 공유 링크에 one-time code·token·profile/account ID를 넣지 않는다. countdown은 서버 timestamp에서 계산한다.
- 내부 backend direct endpoint의 변경·실패 가능성을 공식 제품 가용성 보장처럼 기술하지 않는다.

## 4. 핵심 기술 의사결정

### 결정 1. 플랫폼별 transport와 공통 의미

Windows App Server와 모바일 HTTPS를 같은 credential 경로로 합치지 않고 Fleet 표시 계약을 맞춘다.

### 결정 2. 재시도·unknown 명시

조회 실패가 마지막 snapshot을 가짜 최신 값으로 바꾸지 않도록 auth/stale/unknown을 구분한다.

### 결정 3. Discord 책임 보존

Fleet·모바일 추가가 기존 formatter와 Presence 계약을 변경하지 않도록 경계를 유지한다.


## 5. 테스트와 검증 전략

| 검사 | 결과 | 근거·환경과 한계 |
| --- | --- | --- |
| 현재 main 모바일 CI | 통과 | [Mobile Account Fleet](https://github.com/Yeon-sik/ChatGPTController/actions/runs/37117867013): common JVM tests와 Android compilation/build. iOS runtime 증거는 아니다. |
| 현재 main .NET CI | 실패 | [.NET Account Fleet](https://github.com/Yeon-sik/ChatGPTController/actions/runs/37117866844): app/test Release build는 통과, Fleet 카드 클릭으로 상세와 기존 관리 action을 여는 테스트가 실패. |
| 실계정·설치·표시 | 이번 갱신에서 미실행 | 실제 OAuth·quota·Discord 표시, Android/iOS 설치·background 동작은 별도 검증한다. |

이번 문서 변경의 순차 검증 명령은 다음과 같다.

```text
node .github/project-docs/validate-project-docs.mjs --config project-docs.config.json --require-tracked
node .github/project-docs/sync-project-docs-to-notion.mjs --config project-docs.config.json
```

두 번째 명령은 render-only dry run이다. source·required sections·Git tracked links와 렌더링을 검증하며 Notion에 쓰지 않는다. 과거 테스트 수와 운영 상태를 현재 revision의 성공 수치로 재사용하지 않는다. 실제 기기·원격 권한·사용자 흐름은 표에 명시한 환경에서 따로 확인한다.

## 6. 배포·운영·복구

- Windows gate는 dotnet build와 YeonsikPresence.Tests console harness다. publish.ps1은 win-x64 단일 파일을 만든다.
- 모바일 gate는 mobile/의 shared:jvmTest, shared:compileDebugKotlinAndroid, androidApp:assembleDebug다. iOS는 macOS/Xcode에서 따로 검증한다.
- profile 제거는 owned-home 확인과 process 정리 이후 수행한다. 기본 CODEX_HOME과 unrelated data를 삭제하지 않는다.

**문서 발행**: main에 병합한 뒤 workflow_dispatch에서 operation=publish와 정확한 PUBLISH 확인으로 발행한다. GitHub Environment는 notion-production이고 canonical branch는 main이다. 발행용 token과 page map은 Environment secret으로 관리하고 Git에 넣지 않는다. 신규 연결은 dedicated mirror를 만들고 본문 갱신은 설정된 GitHub Actions 정책을 따른다.

발행은 모든 페이지 preflight 뒤 configured Intro·Detail만 교체한다. 동일 source SHA·fingerprint면 skip하고 일부 실패는 같은 revision을 재실행해 수렴시킨다. 수동 메모와 원본 데이터는 미러 밖에 둔다.

## 7. 한계, 기술 부채, 다음 단계

- 현재 main의 .NET 전체 검사 성공을 주장할 수 없다. Fleet 카드 실패 재현·해결이 우선이다.
- iOS 코드와 Android CI는 iOS build/runtime 완료를 의미하지 않는다.
- 내부 direct API와 OS background scheduling 변화에 대비해 마지막 snapshot과 실패 진단을 유지한다.

## 8. 근거와 관련 문서

- [기준 source revision](https://github.com/Yeon-sik/ChatGPTController/tree/77f7e667f70a09cd18b77894bfa5d9f451a24280)
- [Project Intro](./Project_Intro.md)
- [README](../README.md)
- [모바일 인증·저장·조회 계약](../mobile/README.md)
