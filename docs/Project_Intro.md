# ChatGPTController | Windows 관제탑과 모바일 Account Fleet

Windows .NET 도구는 Codex 작업·계정 Fleet를 조회하고 Discord Presence에 요약을 보낸다. 별도 Kotlin Multiplatform 모바일 클라이언트는 Android/iOS 계정 인증과 quota·reset-credit 조회를 다룬다.

| 항목 | 내용 |
| --- | --- |
| 문서 갱신 | 2026-10-30 (Asia/Seoul) |
| 최신 감사 revision | [main@01b6d46](https://github.com/Yeon-sik/ChatGPTController/tree/01b6d46bef2efd76e49f1579d11b28a6c618141b) |
| 구현 기준 | [main@77f7e66](https://github.com/Yeon-sik/ChatGPTController/tree/77f7e667f70a09cd18b77894bfa5d9f451a24280) — 이후 main 변경은 Intro/Detail 문서 갱신뿐 |
| 저장소 | [Yeon-sik/ChatGPTController](https://github.com/Yeon-sik/ChatGPTController) |

## 1. 30초 요약

Windows .NET 도구는 Codex 작업·계정 Fleet를 조회하고 Discord Presence에 요약을 보낸다. 모바일 클라이언트는 Desktop credential을 복사하지 않고 독립 OAuth·secure storage를 사용한다.

- 2026-10-30 감사에서 `77f7e66..01b6d46` diff는 `docs/Project_Intro.md`, `docs/Project_Detail.md`만 변경된 것으로 확인됐다. 구현 설명은 기존 기준과 동일하다.
- Windows/mobile은 Fleet 표시 계약을 공유하지만 credential persistence와 transport는 독립이다.
- portfolio 표시명은 GPT CONTROLLER로 사용해도 GitHub canonical repository 명은 `ChatGPTController`다.

## 2. 문제와 해결

**문제**: 여러 Codex 계정·작업의 상태와 quota를 수동 확인하면 전환 비용이 커진다. 저장된 작업을 실행 중으로 추정하거나 Desktop 인증 파일을 모바일로 복사하면 상태·보안 경계가 깨진다.

**해결**: Windows는 App Server·지원 Cloud CLI와 profile별 bounded 조회를 사용하고, 모바일은 독립 OAuth·secure credential store를 사용한다. 두 클라이언트는 credential을 공유하지 않고 Fleet 표시 계약만 맞춘다.

## 3. 핵심 기능과 결과

| 영역 | 현재 source에서 확인한 범위 |
| --- | --- |
| Windows 작업 | Live 이벤트와 Persisted/Observed 상태 구분, App Server/지원 Cloud 결과와 진단 조회. |
| Windows Fleet | 독립 CODEX_HOME profile, 로그인·이름·순서·조회·제거, bounded concurrency와 process cleanup. |
| Discord | 작업·canonical quota 요약을 로컬 Discord RPC로 송신. |
| 모바일 Fleet | KMP 모델, device-code login·refresh·재인증·제거, Android Keystore와 iOS Keychain adapter. |
| 모바일 동작 | 공개 verification URL 공유, 로컬 countdown, OS background refresh best-effort 요청. |

## 4. 불변식

- 누락 quota·usage·reset 시각을 0으로 만들지 않고 unknown으로 보존한다.
- 직접 runtime event가 없는 저장 상태를 Live로 가장하지 않는다.
- 모바일은 Desktop `auth.json`을 읽거나 복사하지 않는다.
- profile 제거는 owned home/process cleanup 경계를 확인하고 unrelated data를 삭제하지 않는다.
- 인증 code·token·profile/account identifier를 공유 링크나 문서에 넣지 않는다.

## 5. 검증 현황

| 항목 | 상태 | 근거와 한계 |
| --- | --- | --- |
| 구현 이후 변경 | 저장소 검증 | `77f7e66..01b6d46`은 문서-only 변경이다. |
| 모바일 CI | 통과 기록 | [Mobile Account Fleet](https://github.com/Yeon-sik/ChatGPTController/actions/runs/37117867013): common JVM tests와 Android compilation/build. iOS runtime 증거는 아니다. |
| .NET CI | 실패 기록 | [.NET Account Fleet](https://github.com/Yeon-sik/ChatGPTController/actions/runs/37117866844): app/test Release build 후 Fleet 카드 click test 실패. 전체 성공으로 주장하지 않는다. |
| 실계정·설치·표시 | 미검증 | 실제 OAuth·quota·Discord 표시, Android/iOS 설치·background 동작은 이번 갱신에서 재실행하지 않았다. |

## 6. 현재 한계와 다음 단계

- .NET Fleet 카드 실패를 재현·해결하기 전 전체 .NET 품질 gate 성공을 주장할 수 없다.
- Android build 기록을 iOS runtime 완료로 확대하지 않는다.
- 다음 우선 검증은 실제 계정으로 Windows/mobile Fleet 조회와 Discord projection을 서로 독립된 credential 경계에서 확인하는 것이다.

## 7. 관련 문서

- [프로젝트 상세](./Project_Detail.md)
- [README](../README.md)

Git Markdown이 원본이며 Notion은 생성 미러다.
