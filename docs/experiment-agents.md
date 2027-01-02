# 실험 에이전트 설정과 검증 범위

처음에는 TEST로 작업 생성, CEO 위임, 취소, 결과 저장을 확인한다. LIVE에서 에이전트별 API 키와 모델 ID를 모두 지정한 경우에만 실제 요청이 나간다. 구독 한도 조회는 별도 설정이다. 계정 종류와 모델 이름은 설정값이며, API 응답을 받기 전에는 로그인이나 요청 성공을 확인할 수 없다.

## 역할과 공식 지원 범위

| 역할 | 자동 작업 실행 | 구독 사용량을 확인하는 경로 |
|---|---|---|
| `ceo` · ChatGPT Pro | 별도 [OpenAI Responses API](https://developers.openai.com/api/reference/resources/responses/methods/create) | 지정한 Pro 프로필의 [Codex App Server](https://developers.openai.com/codex/app-server/)가 반환하는 한도 |
| `gpt` · ChatGPT Plus | 별도 OpenAI Responses API | 지정한 Plus 프로필에 같은 공식 메서드 적용 |
| `claude` · Claude Pro | [Anthropic Messages API](https://platform.claude.com/docs/en/api/messages/create) | 선택적으로 [Claude Code statusLine](https://code.claude.com/docs/en/statusline)의 구독 한도 사용. [Claude 사용량 설정](https://support.claude.com/en/articles/8325606-what-is-the-pro-plan)에서 수동 확인 가능 |
| `gemini` · Antigravity 예정 | [Gemini API generateContent](https://ai.google.dev/api/generate-content) | [Antigravity 설정의 Usage](https://antigravity.google/docs/plans/) 또는 [CLI의 /usage](https://antigravity.google/docs/cli/commands/usage/)에서 모델 그룹과 초기화 시각을 보고 수동 입력 |

OpenAI의 [API 청구](https://help.openai.com/en/articles/9039756-managing-billing-for-chatgpt-and-the-api-platform)는 ChatGPT 구독과 별도다. [Claude Pro](https://support.claude.com/en/articles/8325606-what-is-the-pro-plan)에도 Console API 이용료는 포함되지 않는다. [Gemini API의 한도](https://ai.google.dev/gemini-api/docs/rate-limits)는 프로젝트 단위다. Antigravity 구독, 학생 할인 적용 여부, 사용 가능 모델을 프로그램이 전제하지 않는다. API에서 한 번 처리한 토큰 수를 구독 사용률로 환산하지 않는다.

## 실행 환경 분리

| 역할 | API 실행에 모두 필요한 환경 변수 | 선택적 구독 조회 환경 변수 |
|---|---|---|
| CEO | `EXP_CEO_API_KEY`, `EXP_CEO_MODEL` | `EXP_CEO_CODEX_HOME` |
| GPT | `EXP_GPT_API_KEY`, `EXP_GPT_MODEL` | `EXP_GPT_CODEX_HOME` |
| Claude | `EXP_CLAUDE_API_KEY`, `EXP_CLAUDE_MODEL` | `EXP_CLAUDE_STATUSLINE` |
| Gemini | `EXP_GEMINI_API_KEY`, `EXP_GEMINI_MODEL` | 수동 기록 |

1. Windows의 실험용 사용자 계정에서 에이전트별로 독립된 브라우저 프로필을 만들어 공식 앱에 로그인한다. 브라우저 창 제어, 페이지 수집, 쿠키 복사, 토큰 추출은 지원하지 않는다. [OpenAI 이용 약관](https://openai.com/policies/terms-of-use/)과 각 서비스의 계정 및 자동화 조건을 확인한다.
2. MANUAL 에이전트는 작업 목표를 해당 서비스에서 직접 처리하고 관제 화면에서 결과와 상태를 기록한다. TEST의 답변과 위임 예시는 로컬 실행 경로 검증용이다. 실제 외부 계정이나 판단 근거로 사용하지 않는다.
3. API를 쓸 역할에만 실험 전용 프로젝트와 키를 발급한다. CEO와 GPT에도 서로 다른 프로젝트의 키를 넣으면 비용과 권한을 구분하기 쉽다. Anthropic은 [단일 워크스페이스 범위의 키](https://platform.claude.com/docs/en/manage-claude/api-keys)를 사용한다. Gemini 모델 ID는 `models/`를 뺀 값이다. 모델 ID에는 영문, 숫자, 점, 밑줄, 하이픈만 사용하며 첫 글자는 영문 또는 숫자다. 지원되는 텍스트 모델을 각 서비스 콘솔에서 확인한다.
4. 설정 후 관제 서버를 다시 시작하고 에이전트별 모드를 확인한다. API 모드는 인증 정보가 설정됐다는 뜻이다. 실제 호출 검증은 비밀 정보가 없는 짧은 목표 하나를 전달해 응답과 청구 내역을 점검한다. 먼저 서비스 측 지출 한도와 알림을 설정한다. 관제 화면의 초기 자본 100 USD가 외부 API 지출을 차단하지 않는다.

API 실행은 작업당 1회 텍스트 요청으로 제한된다. 서버가 목표와 명시적으로 공유한 선행 결과를 해당 공급자에게 전송한다. 공급자별 요청 헤더를 분리하고 리다이렉트와 쿠키를 끈다. OpenAI에는 `store: false`를 전달한다. 이 옵션으로 모든 공급자의 서버 보관 정책까지 바뀌지는 않는다. 세션 ID는 응답 식별자가 있을 때만 기록하며 자동 대화 재개 기능은 없다. 출력 상한은 4,096토큰, 요청 대기 한도는 90초다. 중간에 끊긴 응답을 성공 처리하지 않는다. 비상 정지 또는 통신 실패 후에는 이미 접수된 외부 작업과 비용을 공급자 화면에서 확인한다. 자동 재전송은 하지 않는다.

## Codex 공식 한도 조회

기존 Fleet의 계정별 폴더를 지정하거나 [서로 다른 CODEX_HOME](https://developers.openai.com/codex/config-advanced/)을 만든다. 아래는 실험 전용 폴더를 새로 준비하는 예시다. 각 명령을 새 PowerShell 세션에서 실행하고, 브라우저에서 올바른 계정과 요금제를 확인한다.

```powershell
# 첫 번째 세션
$env:CODEX_HOME = Join-Path $env:LOCALAPPDATA 'YeonsikPresence\experiment-ceo'
New-Item -ItemType Directory -Path $env:CODEX_HOME -Force
codex login

# 다른 세션
$env:CODEX_HOME = Join-Path $env:LOCALAPPDATA 'YeonsikPresence\experiment-gpt'
New-Item -ItemType Directory -Path $env:CODEX_HOME -Force
codex login
```

각 절대 경로를 위 표의 변수에 넣고 관제 서버를 재시작한다. 같은 경로를 두 역할에 지정하면 두 조회가 모두 비활성화된다. 수동 조회 시 기존 `AccountQuotaAppServerClient`가 프로필별 CLI를 잠시 실행하고 `account/read`, `account/rateLimits/read`를 호출한다. 내부 크레딧 조회 경로를 사용하지 않는다. 인증 유형과 Pro 또는 Plus 플랜을 확인할 수 없는 경우 값을 채우지 않는다.

기존 `QuotaWindowMapper`가 서버의 실제 창 길이를 기준으로 300분, 없으면 10,080분 창을 선택한다. 모델별 보조 버킷을 합산하지 않는다. 사용량이 0인 동안 초기화 시각이 계속 움직이면 초기화 시각을 비운다. [공식 App Server](https://developers.openai.com/codex/app-server/)가 제공하는 다른 사용량 통계나 ChatGPT 웹 전체 활동을 이 비율로 대체하지 않는다.

## Claude Code 공식 상태줄 연결

기존 앱에서 이미 `claude-usage.json`을 생성한다면 그 파일을 재사용한다. 없다면 PowerShell 7의 `pwsh`가 설치된 PC에서 [Claude Code 사용자 설정](https://code.claude.com/docs/en/statusline)에 아래 항목을 병합한다. 실제 설치 경로로 바꾸고 기존 `statusLine` 명령이 있다면 덮어쓰지 않는다. 스크립트는 [Write-ClaudeUsage.ps1](../ExperimentController/Adapters/Write-ClaudeUsage.ps1)이다.

```json
{
  "statusLine": {
    "type": "command",
    "command": "pwsh -NoProfile -NonInteractive -File \"C:/GPTController/Adapters/Write-ClaudeUsage.ps1\""
  }
}
```

1. Claude Code 구독 계정으로 대화를 시작한다. 공식 상태줄 입력에서 첫 응답 이후 제공되는 `rate_limits.five_hour`와 `rate_limits.seven_day`만 사용한다. 관측 시각, 사용률, 초기화 시각만 로컬 파일에 기록한다.
2. `EXP_CLAUDE_STATUSLINE`에 `%LOCALAPPDATA%\YeonsikPresence\claude-usage.json`의 실제 절대 경로를 지정한다. PowerShell에서 `Join-Path $env:LOCALAPPDATA 'YeonsikPresence\claude-usage.json'`으로 경로를 확인할 수 있다.
3. 재시작 후 수동 조회한다. 첫 응답 이전, 마지막 관측 후 30분 초과, 만료된 창, 잘못된 파일은 현재값으로 쓰지 않는다. 상태줄에는 구독 계정 식별자를 저장하지 않으므로 실험용 Claude Code 프로필에서만 이 파일에 쓰도록 설정한다.

## 해석과 확인 범위

- 수동 기록에는 창의 종류와 실제 확인 시각을 구분한다. 추정이라면 추정으로 표시한다. 미확인 값은 UNKNOWN으로 남긴다. 조회 실패 시 이전 기록의 시각을 확인한다.
- 자동 조회는 한 번에 유효한 한 개의 창을 표시한다. 5시간 창을 우선하고 주간 창을 대체로 사용한다. 별도 API 예산과 제공자별 요청 한도는 각 콘솔을 확인한다.
- [오프라인 테스트](../ExperimentController.Tests/AdapterTests.cs)는 가짜 HTTP 응답과 고정 구독 데이터로 요청 경로, 키 분리, 취소, 위임, 오류, 만료 처리와 응답 필터링을 검증한다. 실제 로그인, 모델 접근 권한, 외부 요청 과금은 배포 환경에서 별도로 확인한다.
