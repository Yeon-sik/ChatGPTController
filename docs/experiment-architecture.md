# GPT Controller 구조와 검증 경계

기존 Windows 앱은 .NET 8 WinForms, Codex App Server의 표준 입출력 JSON-RPC, 계정별 Fleet, DiscordRichPresence 로컬 RPC를 사용한다. 별도 모바일 KMP 앱은 기존 계약을 계속 사용한다. 실험 서버에는 기존 Windows 프로젝트를 ProjectReference로 연결했다. 노트북에서 브라우저 없이도 큐가 동작하고 기존 데스크톱 UI를 닫아도 작업을 보존하기 위해 서버 수명을 폼에서 분리했다.

```text
관리자 브라우저 → 사설 HTTPS 프록시 → Kestrel 127.0.0.1
                                     ├── Access → /api → Controller → SQLite
                                     ├── LocalRunner → AgentHub → 공식 텍스트 API
                                     ├── Archive → 로컬 검토 → 승인 → Drive 전용 폴더
                                     └── DiscordBridge → 선택적 상태 파일 / Webhook
기존 WinForms → 신선한 상태 파일 또는 기존 Codex 포맷 → Discord RPC
```

## 책임과 데이터 경계

| 모듈 | 동작 |
| --- | --- |
| Access / Program | 셸과 정적 자산만 공개한다. 관리자 로그인은 무작위 세션, HttpOnly, SameSite, 원격 Secure, Origin 검증, 변경 요청의 CSRF 헤더, 분당 로그인 실패 제한을 적용한다. 임의 포트 공개와 전달 헤더 신뢰를 피한다. |
| Store | SQLite WAL, 단일 노트북 쓰기 잠금과 트랜잭션으로 문서 상태와 이벤트를 함께 기록한다. `documents`에는 control, finance.v1, archive-v1, testMode가 있다. `events`는 UTC 밀리초와 순차 ID로 정렬한다. 일반 텍스트 입력은 길이와 민감 패턴을 검사한다. |
| Controller | 작업마다 ID, 생성자, 담당자, 목표, 우선순위, 상태, 선행 ID, 시각, 처리 방식, 결과 텍스트와 제공자 응답 ID, 실패 이력을 유지한다. 결과 경로는 인증이 필요한 `/api/results/{id}`이다. 외부 경로를 실행하지 않는다. |
| LocalRunner | 1초마다 준비 작업을 확인하며 담당자별 1건을 실행한다. CPU는 두 번의 Windows 시스템 시간 표본으로 계산한다. 약 5초마다 heartbeat를 기록하며 15초 초과 시 지연으로 본다. 활성 네트워크 인터페이스는 인터넷 접속 성공을 보장하지 않는다. |
| AgentHub | 별도 프로필의 AccountQuotaAppServerClient, QuotaWindowMapper를 재사용한다. 신규 조회는 계정과 한도 공식 호출로 한정한다. 기존 초기화권 내부 조회 경로와 인증 파일 가져오기를 사용하지 않는다. [연동 범위](experiment-agents.md) 참고. |
| Finance / Archive | [재무](experiment-finance.md)는 수동 기록과 명시적인 조회만 허용한다. [보관함](experiment-archive.md)은 노트북에 지정한 캡처 범위와 로컬 승인 절차를 사용한다. |
| DiscordBridge | 5초 단위 상태 요약에 숫자, 시각, 실행 여부만 담는다. 데스크톱은 30초가 지나면 기존 표시로 돌아간다. Webhook은 주요 이벤트와 전날 집계만 10초마다 확인한다. 묶음당 최대 12건이며 전송 실패를 기록한다. 재시작 시 과거 알림을 재발송하지 않는다. |
| wwwroot | 프레임워크 없이 같은 서버에서 정적 ES 모듈을 제공한다. 수동 갱신과 변경 후 재조회가 기본이다. 1분이 지난 화면은 재확인을 요청한다. 데이터가 없으면 UNKNOWN을 표시하며 그래프는 실제 관측일만 연결한다. |

## 실행과 복구

- `PENDING`은 저장, `ASSIGNED`는 실행 승인이다. 미완료 선행 작업이 있으면 `BLOCKED`로 전환하고 완료 후 자동 배정한다. 이미 존재하는 선행 작업만 선택하므로 새 작업을 추가할 때 순환을 만들 수 없다. 취소된 선행 작업을 가진 항목은 취소 후 새로 생성한다.
- 자동 실행은 `RUNNING`으로 기록한 뒤 해당 담당자의 어댑터만 호출한다. MANUAL은 사용자가 시작과 처리 결과를 입력한다. 정상 결과는 `COMPLETED`, 오류는 `FAILED`이며 재시도는 명시적으로 배정한다. 자동 재시도로 과금을 반복하지 않는다.
- CEO 위임 옵션을 켠 경우에만 반환 JSON 배열을 검증하고 1~4개 하위 작업을 원자적으로 배정한다. CEO 자신을 재배정하거나 하위 작업이 다시 자동 위임할 수 없다. 처리 목표는 모델이나 운영자가 정한다. 이 권한은 유료 호출을 발생시킬 수 있다. 형식 예시는 `[{"agent":"claude","goal":"관리자가 정한 검토 항목","priority":3}]`이다.
- 전략, 판단, 교훈은 관리자가 확인해 CEO 기록으로 저장한다. 명령과 응답, 배정은 자동 연결된다. 전날 완료와 실패 등 운영 건수 요약은 노트북 현지 자정을 기준으로 기록한다. 꺼져 있던 과거 날짜는 보관함에서 지정일 집계를 만든다.
- `POST /api/stop`은 신규 배정을 먼저 차단하고 실행과 대기 승인을 `CANCELLED`로 기록한다. 진행 중인 모델 요청과 사용량 조회, 캡처와 Drive 폴더 복사에 취소를 전달한다. 이미 전송된 API 처리, 요금, 사람이 시작한 외부 앱과 Drive 동기화까지 취소할 권한은 없다. 시세 조회와 상태 열람은 실행 큐에서 분리된다. DB 쓰기 실패 시 현재 프로세스는 정지 차단을 유지한다. 저장 실패 후 재부팅 전에 디스크 상태를 복구하고 정지 기록을 다시 확인한다.
- 정상 종료 또는 재시작 시 미완료 실행은 `BLOCKED`가 된다. 이미 승인된 미시작 작업은 실행 모드와 모델이 같을 때 다시 대기한다. 모드나 모델이 바뀌면 관리자 확인을 요구한다. 로그에 정상 종료가 없으면 오류를 남긴다. `POST /api/resume`은 정지 차단만 해제한다.

## 검증 명령

저장소 루트에서 실행한다. TEST는 유료 호출이나 실계정 로그인이 필요 없다. FFmpeg가 없으면 합성 미디어 검사는 생략된다.

```powershell
dotnet run --project YeonsikPresence.Tests -c Release
$env:EXP_FFMPEG_PATH = (Get-Command ffmpeg.exe).Source
dotnet run --project ExperimentController.Tests -c Release
node scripts/test-experiment.mjs
node scripts/test-dashboard.cjs
```

HTTP 검사는 Node 20 이상을 사용한다. UI 검사는 추가로 Node에서 찾을 수 있는 Playwright와 설치된 Chrome이 필요하다. 임시 DB와 임의 로컬 포트에서 실행한다. PC와 모바일 너비의 캡처는 `.test-output/dashboard`에 저장된다. HTTP의 LIVE 검사는 키가 없는 별도 저장소로 수동 작업 복구만 확인한다.

테스트 범위에는 기존 Windows 앱과 Discord 포맷, 모델별 가짜 HTTP 응답, 작업 경합과 정지, 재시작, 가격 계산, 로컬 승인과 합성 영상, 브라우저 세션과 반응형 동작이 있다. 외부 계정, 원격 네트워크, 거래, 실제 화면, 클라우드 업로드, Discord 도착, Windows 재부팅은 별도 검증이 필요하다.

## 운영 한계

한 관리자와 네 담당자의 단일 노트북용이다. 운영 DB는 평문이므로 전용 계정과 디스크 접근 제어가 필요하다. 자유 입력과 화면의 모든 비밀을 자동 감지할 수 없다. 활동 내보내기는 최근 100,000건으로 제한하므로 대량 자료는 기간을 나눈다. 작업과 결과는 현재 하나의 control 문서에 누적되므로 장기 실행 시 크기와 조회 지연을 확인한다. 영상을 DB에 넣지 않는다. 다중 서버나 장기 대용량 이력으로 확장할 때는 작업과 결과를 개별 행으로 분리하고 페이지 단위로 불러와야 한다.

인증 설계는 [OWASP 세션 관리](https://cheatsheetseries.owasp.org/cheatsheets/Session_Management_Cheat_Sheet.html)와 [CSRF 예방 지침](https://cheatsheetseries.owasp.org/cheatsheets/Cross-Site_Request_Forgery_Prevention_Cheat_Sheet.html)을 참고했다.
