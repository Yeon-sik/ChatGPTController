# 실험 노트북에서 Codex에 전달할 프롬프트

아래 내용을 노트북의 Codex에 전달한다. 실제 HTTPS 주소와 인증 정보는 미리 채우지 않는다.

```text
이 Windows 노트북에서 Yeon-sik/ChatGPTController의 총합 관제탑을 TEST로 설치하고 원격으로 사용할 준비까지 해 줘. 기본 브랜치 대신 origin/feat/experiment-desktop을 기준으로 진행해.

1. 기존 저장소가 있으면 origin URL, git status, worktree, 브랜치를 확인하고 git fetch origin을 실행해. 로컬 수정은 그대로 두고 원격 기능 브랜치의 최신 SHA를 별도 작업 폴더로 체크아웃해. 저장소가 없으면 git clone --branch feat/experiment-desktop https://github.com/Yeon-sik/ChatGPTController.git 을 사용해. 실제 HEAD가 원격과 같은지 확인해.
2. README.md, docs/experiment-setup.md, docs/experiment-remote.md를 읽어. 기존 YeonsikPresence와 ExperimentController 프로세스, 설치 경로, 자동 시작 등록, 포트, TEST/LIVE 설정만 점검해. 비밀번호, API 키, DPAPI, 쿠키, 설정 원문을 출력하거나 채팅에 남기지 마. LIVE나 운영 중인 작업·녹화가 있으면 중지하거나 덮어쓰지 말고 사용자에게 상태와 필요한 조치만 알려 줘.
3. 기존 설정과 실험 기록을 보존해. 업데이트 시 종료된 상태에서 기존 데이터와 설정을 동기화되지 않는 사용자 전용 로컬 폴더에 백업해. PowerShell 7에서 .\scripts\Install-Experiment.ps1을 실행해. SDK가 없으면 동일 커밋의 성공한 GitHub Actions 실행에서 GPT-Controller-win-x64 아티팩트를 받아 내부 ZIP까지 풀고 같은 설치 명령을 실행해. 시스템 실행 정책 변경, -AutoStart, 비밀번호 초기화는 하지 마.
4. 설치된 새 GPT Controller 바로가기의 대상과 인자를 확인해. 트레이에 실행 모드 변경 메뉴가 없는 구버전이 남아 있으면 Exit로 정상 종료한 후 새 바로가기를 열어. 전송 모드에서 기존 세 탭이 보이고 실험 서버가 새로 시작되지 않는지 확인해. 트레이의 실행 모드 변경으로 총합 관제탑을 선택해. 수익화 실험 탭이 먼저 열리고 서버 실행 중·TEST 표시, 로컬 화면과 비로그인 /api/state HTTP 401을 확인해. 창을 닫아도 서버가 유지되고 다시 총합으로 열면 중복 기동하지 않는지 확인해. 새 TEST 환경에서만 별도 서버 종료와 재시작을 시험해. 실제 로그인 비밀번호는 사용자가 별도 비공개 창에서 직접 확인하고 입력하도록 해.
5. Tailscale 설치·로그인, Serve와 Funnel 상태 및 기존 443 경로를 확인해. 기존 서비스와 접근 규칙을 임의로 변경하지 마. 승인된 관리자 기기에 한정한 tailnet 전용 HTTPS 연결만 사용해. 기존 허용 범위를 넓히거나 새 네트워크 공유와 인증서 발급이 필요하면 먼저 범위와 영향을 설명하고 승인을 받아. 공개 포트, 방화벽 개방, Funnel은 사용하지 마. 실제 Serve HTTPS 주소만 EXP_REMOTE_ORIGIN에 등록하고 서버를 정상 재시작해. 표시 주소와 복사한 값이 일치하는지 확인해.
6. 가능하면 같은 tailnet의 다른 PC나 모바일 데이터로 연결한 휴대폰에서 로그인 전 401, 로그인 후 동일한 TEST 화면과 마지막 갱신 시각을 확인해. 다른 기기에서 확인하지 못했으면 원격 접속 미검증으로 남겨. 정상 검증 후 TEST 서버는 켜 둬. 최종 보고에는 사용한 SHA, 설치 경로, 모드별 결과, 서버 상태, 외부 주소 설정 여부와 실제 원격 검증 여부를 구분해. 유료 API나 실제 지갑 작업, LIVE 전환, GitHub 변경은 하지 마.
```
