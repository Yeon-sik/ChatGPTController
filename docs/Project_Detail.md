# ChatGPTController | Project Detail

2026-10-30 (Asia/Seoul) 갱신. 최신 감사 revision은 [main@01b6d46](https://github.com/Yeon-sik/ChatGPTController/tree/01b6d46bef2efd76e49f1579d11b28a6c618141b), 구현 기준은 [main@77f7e66](https://github.com/Yeon-sik/ChatGPTController/tree/77f7e667f70a09cd18b77894bfa5d9f451a24280)이다. 두 revision 사이의 main 변경은 Intro/Detail 문서뿐이며 구현 source 차이는 없다. [빠른 소개](./Project_Intro.md)를 참고한다.

## 1. 문서 목적과 범위

Windows .NET 도구는 Codex 작업·계정 Fleet를 조회하고 Discord Presence에 요약을 보낸다. 별도 Kotlin Multiplatform 모바일 클라이언트는 Android/iOS 계정 인증과 quota·reset-credit 조회를 다룬다.

Windows는 App Server·지원 Cloud CLI와 profile별 bounded 조회를 사용한다. 모바일은 독립 OAuth·secure credential store와 공통 Fleet 표시 계약을 사용한다. Desktop과 mobile credential persistence는 합치지 않는다.

## 2. 시스템 아키텍처

```text
Windows WinForms -> Control Tower projector / snapshot
  -> Codex App Server JSON-RPC + supported Cloud CLI
  -> Fleet coordinator -> per-profile reader / process cleanup
  -> Discord formatter -> local Discord RPC

mobile/shared -> OAuth lifecycle / usage adapters
  -> common Fleet quota/reset-credit projection / secure-store interface
mobile/androidApp -> Compose / Keystore / JobScheduler
mobile/iosApp -> SwiftUI / Keychain / BGAppRefreshTask
```

## 3. 데이터 모델과 불변식

- 누락 quota·usage·reset 시각은 0이 아닌 unknown이다.
- 직접 이벤트가 있는 상태만 Live다. 저장된 job이나 마지막 snapshot을 실행 중으로 추정하지 않는다.
- Fleet는 계정·quota를 읽고 concurrency slot은 transport/process cleanup 이후 반환한다.
- 모바일은 Desktop `auth.json`을 읽거나 복사하지 않는다.
- usage 401은 bounded refresh/retry 경계를 유지한다.
- 공유 링크에 one-time code·token·profile/account ID를 넣지 않는다.
- profile 제거는 owned home 확인과 process 정리 이후 수행하며 기본 CODEX_HOME과 unrelated data를 삭제하지 않는다.

## 4. 핵심 기술 의사결정

### 결정 1. Windows와 mobile credential 경로 분리
표시 모델은 공유하되 App Server/CLI credential과 mobile OAuth/secure storage를 합치지 않는다.

### 결정 2. unknown을 값으로 보존
누락 usage/reset을 0이나 성공 상태로 바꾸지 않아 stale/unknown과 실제 quota를 구분한다.

### 결정 3. Discord는 projection
Discord Presence는 관제 상태를 표시하는 projection이며 Fleet/account truth나 process lifecycle authority가 아니다.

## 5. 테스트와 검증 전략

| 검사 | 결과 | 근거·환경과 한계 |
| --- | --- | --- |
| 최신 main diff | 저장소 검증 | `77f7e66..01b6d46`은 `docs/Project_Intro.md`, `docs/Project_Detail.md`만 변경됐다. |
| 모바일 CI | 통과 기록 | [Mobile Account Fleet](https://github.com/Yeon-sik/ChatGPTController/actions/runs/37117867013): common JVM tests와 Android compilation/build. iOS runtime 증거는 아니다. |
| .NET CI | 실패 기록 | [.NET Account Fleet](https://github.com/Yeon-sik/ChatGPTController/actions/runs/37117866844): Release build 후 Fleet 카드 click test 실패. 전체 성공으로 주장하지 않는다. |
| 실계정·설치·표시 | 미검증 | 실제 OAuth·quota·Discord 표시, Android/iOS 설치·background 동작은 이번 갱신에서 재실행하지 않았다. |

## 6. 배포·운영·복구

- Windows는 단일 파일 배포 경로를 갖고, mobile은 Android gate와 iOS 별도 검증을 구분한다.
- profile 제거는 owned-home 확인과 process cleanup 이후 수행한다.
- 마지막 snapshot과 failure diagnostics를 보존해 조회 실패가 가짜 최신 값으로 보이지 않게 한다.

**문서 발행**: Git Markdown이 canonical이고 Notion은 generated mirror다. 문서 발행 성공을 제품 runtime 검증으로 취급하지 않는다.

## 7. 한계, 기술 부채, 다음 단계

- 현재 .NET 전체 검사 성공을 주장할 수 없다. Fleet 카드 click test의 재현·수정·재검증이 우선이다.
- iOS 코드 존재와 Android CI는 iOS build/runtime 완료를 의미하지 않는다.
- 실제 여러 계정 OAuth·quota·Discord 표시와 mobile background 동작은 별도 실환경 검증이 필요하다.

## 8. 근거와 관련 문서

- [최신 감사 revision](https://github.com/Yeon-sik/ChatGPTController/tree/01b6d46bef2efd76e49f1579d11b28a6c618141b)
- [구현 기준 revision](https://github.com/Yeon-sik/ChatGPTController/tree/77f7e667f70a09cd18b77894bfa5d9f451a24280)
- [Project Intro](./Project_Intro.md)
- [README](../README.md)
