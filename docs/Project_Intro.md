# ChatGPTController | Windows 관제탑과 모바일 Account Fleet

Windows .NET 도구는 Codex 작업·계정 Fleet를 조회하고 Discord Presence에 요약을 보낸다. 별도 Kotlin Multiplatform 모바일 클라이언트는 Android/iOS 계정 인증과 quota·reset-credit 조회를 다룬다.

| 항목 | 내용 |
| --- | --- |
| 문서 갱신 | 2026-10-05 (Asia/Seoul) |
| 기준 소스 | [main@77f7e66](https://github.com/Yeon-sik/ChatGPTController/tree/77f7e667f70a09cd18b77894bfa5d9f451a24280) |
| 저장소 | [Yeon-sik/ChatGPTController](https://github.com/Yeon-sik/ChatGPTController) |
| 범위 | 병합된 main의 source와 명시한 검증 근거. 개발 branch·미커밋 작업은 제외. |

## 1. 30초 요약

Windows .NET 도구는 Codex 작업·계정 Fleet를 조회하고 Discord Presence에 요약을 보낸다. 별도 Kotlin Multiplatform 모바일 클라이언트는 Android/iOS 계정 인증과 quota·reset-credit 조회를 다룬다.

- 최근 main에는 모바일 auth lifecycle·background refresh·secure login link 공유, Windows/mobile Fleet 계약 정합과 런처 아이콘이 반영됐다.

## 2. 문제와 해결

**문제**: 여러 계정·작업의 상태와 한도를 수동 확인하면 전환 비용이 커진다. 저장된 작업을 실행 중으로 추정하거나 Desktop 인증 파일을 모바일로 복사하면 상태·보안 경계가 깨진다.

**해결**: Windows는 App Server·지원 Cloud CLI와 profile별 bounded 조회를 사용한다. 모바일은 독립 OAuth·secure credential store와 공통 Fleet 계약으로 quota를 표현하고 미개시·누락은 unknown으로 보존한다.

## 3. 핵심 기능과 결과

| 영역 | 현재 source에서 확인한 범위 |
| --- | --- |
| Windows 작업 | Live 이벤트와 Persisted/Observed 상태 구분, 지원 Cloud 결과와 진단 조회. |
| Windows Fleet | 독립 CODEX_HOME profile, 로그인·이름·순서·조회·제거, bounded concurrency와 process cleanup. |
| Discord | 작업·canonical quota 요약을 기존 로컬 RPC로 송신. 관제탑과 Discord 연결 실패는 별도 경계. |
| 모바일 Fleet | KMP 모델, device-code login·refresh·재인증·제거, Android Keystore와 iOS Keychain adapter. |
| 모바일 동작 | 공개 verification URL만 공유, 로컬 countdown, OS background refresh의 best-effort 요청. |

## 4. 검증 현황

| 항목 | 상태 | 근거와 한계 |
| --- | --- | --- |
| 현재 main 모바일 CI | 통과 | [Mobile Account Fleet](https://github.com/Yeon-sik/ChatGPTController/actions/runs/37117867013): common JVM tests와 Android compilation/build. iOS runtime 증거는 아니다. |
| 현재 main .NET CI | 실패 | [.NET Account Fleet](https://github.com/Yeon-sik/ChatGPTController/actions/runs/37117866844): app/test Release build는 통과, Fleet 카드 클릭으로 상세와 기존 관리 action을 여는 테스트가 실패. |
| 실계정·설치·표시 | 이번 갱신에서 미실행 | 실제 OAuth·quota·Discord 표시, Android/iOS 설치·background 동작은 별도 검증한다. |

위 결과는 연결한 기준 source revision의 증거다. 이번 변경은 문서·게시 설정만 갱신하며 제품 runtime을 새로 검증한 작업으로 설명하지 않는다. 문서 validator, tracked path·link 검사와 Notion render-only dry run을 수행한다. 병합 뒤 반영은 별도 게시 workflow와 source fingerprint로 확인한다.

## 5. 현재 한계와 다음 단계

- 현재 main의 .NET 전체 검사 성공을 주장할 수 없다. Fleet 카드 실패 재현·해결이 우선이다.
- iOS 코드와 Android CI는 iOS build/runtime 완료를 의미하지 않는다.
- 내부 direct API와 OS background scheduling 변화에 대비해 마지막 snapshot과 실패 진단을 유지한다.

## 6. 관련 문서

- [프로젝트 상세](./Project_Detail.md)
- [README](../README.md)

Git Markdown이 원본이며 Notion은 생성 미러다. main에 병합한 뒤 workflow_dispatch에서 operation=publish와 정확한 PUBLISH 확인으로 발행한다. 개인 원본과 인증 정보는 게시하지 않는다.
