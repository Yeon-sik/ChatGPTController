# Yeonsik Presence

Windows 10/11 x64용 개인 Discord Rich Presence 도구입니다. Discord 데스크톱 클라이언트의 **로컬 RPC**만 사용하며, Discord 로그인·OAuth·봇·웹 서버·토큰·사용자 데이터 수집·텔레메트리는 포함하지 않습니다.

## 실행

1. Discord 데스크톱 앱을 실행합니다.
2. `YeonsikPresence.exe`를 실행합니다.
3. 처음 실행 시 열린 설정 창에서 Discord Application ID를 입력하고 저장합니다.
4. 설정은 `%LocalAppData%\YeonsikPresence\settings.json`, 로그는 `%LocalAppData%\YeonsikPresence\logs\app.log`에 저장됩니다. Application ID 전체나 토큰은 로그에 기록하지 않습니다.

Discord가 꺼져 있어도 앱은 계속 실행되며 5초마다 같은 RPC 클라이언트로 재연결을 시도합니다. 트레이 메뉴에서 Show, Apply Presence, Stop Presence, Settings, Exit를 쓸 수 있습니다. 창 최소화는 트레이로 숨기고, X와 Exit는 Presence를 지운 뒤 프로세스를 종료합니다.

## Discord Developer Portal 설정

1. [Discord Developer Portal](https://discord.com/developers/applications)에서 Application을 새로 만듭니다.
2. Discord에 `Playing with ChatGPT`로 표시하려면 Application 이름을 **`with ChatGPT`**로 지정합니다.
3. **General Information**에서 Application ID를 복사합니다.
4. **Rich Presence → Art Assets**에 권장 크기 1024×1024의 이미지를 올립니다.
5. 기본 키는 `chatgpt`, `yeonsik`입니다. Discord Portal에서 키가 소문자로 정규화될 수 있으므로 코드와 설정에서도 소문자를 사용하세요.
6. Discord 데스크톱 앱을 실행하고 본 앱에 ID를 저장합니다.

기본 Presence는 Details `Playing with ChatGPT`, State `Building the next system`, 큰 이미지 `chatgpt`, 작은 이미지 `yeonsik`, 경과 시간 활성화입니다. 버튼은 label과 http(s) URL이 모두 유효할 때만 적용됩니다.

## 문제 해결

- **Discord not detected / Connection failed**: Discord 데스크톱 앱이 실행 중인지 확인합니다. 재시작 없이 5초마다 재연결합니다.
- **Activity가 보이지 않음**: Discord의 Activity Status 공유 설정과 올바른 Application ID를 확인합니다.
- **이미지가 보이지 않음**: Art Asset 업로드 완료 후 키가 정확히 일치하는지, 모두 소문자인지 확인합니다.
- **관리자 권한 문제**: Discord와 이 앱은 같은 권한 수준으로 실행하세요. Discord만 관리자 권한이면 일반 권한 앱의 RPC 접근이 막힐 수 있습니다.
- **표시가 잠시 캐시됨**: Discord 클라이언트 표시 반영에 시간이 걸릴 수 있습니다. Stop/Apply로 다시 적용할 수 있습니다.
- **두 번째 실행이 종료됨**: 의도된 단일 인스턴스 동작입니다. 기존 창 또는 트레이 아이콘을 사용하세요.

강제 종료나 PC 전원 차단까지 Ghost Presence 제거를 보장하지는 않습니다. 정상적인 종료 경로에서는 Presence를 명시적으로 지웁니다.

## 개발 및 배포

```powershell
dotnet restore .\YeonsikPresence\YeonsikPresence.csproj
dotnet build .\YeonsikPresence\YeonsikPresence.csproj -c Release
dotnet run --project .\YeonsikPresence.Tests\YeonsikPresence.Tests.csproj -c Release
.\publish.ps1
```

최종 단일 실행 파일은 `dist\YeonsikPresence.exe`입니다. 바탕화면에는 이 파일 하나만 복사하면 됩니다.
