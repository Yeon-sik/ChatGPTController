# 다른 PC와 모바일에서 대시보드 접속하기

실험 노트북에서 먼저 **TEST** 모드로 로그인과 새로고침을 확인하세요. 원격 연결에는 [Tailscale Serve](https://tailscale.com/docs/features/tailscale-serve)를 사용합니다. 관리 기기의 브라우저가 전용 네트워크인 tailnet을 통해 노트북의 HTTPS 443에 접속하면, Serve가 같은 노트북의 `http://127.0.0.1:5138`로 요청을 전달합니다.

관제 앱은 IPv4 루프백에서만 수신합니다. 공유기 포트 포워딩, Windows 방화벽의 5138 인바운드 허용, 인터넷에 공개하는 Tailscale Funnel은 사용하지 마세요. 원격 접속에는 tailnet 접근 권한과 관제 앱 로그인이 모두 필요합니다. PC와 모바일은 동일한 관리자 권한을 갖습니다.

## 1. 노트북에서 로컬 접속 확인

노트북의 **GPT Controller → 총합 관제탑 → 수익화 실험**에서 서버 실행 상태를 확인합니다. 서버만 별도로 시작하려면 설치한 Windows 계정에서 아래 명령을 사용합니다. 이미 실행 중이면 건너뜁니다.

```powershell
$launcher = Join-Path $env:LOCALAPPDATA 'YeonsikPresence\ExperimentApp\Start-Experiment.ps1'
& $launcher
```

노트북에서 [로컬 대시보드](http://127.0.0.1:5138)를 엽니다. 비밀번호가 필요하면 녹화와 화면 공유를 끄고 **별도 PowerShell 창**에서 다음 명령으로 확인합니다.

```powershell
& "$env:LOCALAPPDATA\YeonsikPresence\ExperimentApp\Start-Experiment.ps1" -ShowPassword
```

비밀번호를 URL, Discord, 설정 파일, 동기화 폴더에 넣지 마세요. 확인 후 해당 창을 닫습니다. 로그인한 화면에 TEST가 표시되는지 확인합니다. 새로고침 후 마지막 갱신 시각이 바뀌어야 합니다.

## 2. 관리자 기기만 연결

1. 노트북과 관리용 PC 또는 휴대폰에 [Tailscale](https://tailscale.com/download)을 설치하고 같은 tailnet에 연결합니다. 두 기기 모두 본인이 관리하는 계정과 화면 잠금을 사용합니다.
2. Tailscale 관리자 콘솔에서 [접근 규칙](https://tailscale.com/docs/features/access-control/grants)을 확인합니다. 관리자 계정 또는 승인한 기기만 노트북의 TCP 443에 접근하게 합니다. 이미 전체 접속을 허용하는 규칙이나 외부 기기 공유가 있다면 함께 검토합니다. 제한적인 규칙 하나를 추가해도 기존 허용 권한은 유지될 수 있습니다.
3. [MagicDNS와 HTTPS 인증서](https://tailscale.com/docs/how-to/set-up-https-certificates)를 활성화합니다. 인증서 발급 시 노트북의 전체 도메인 이름이 공개 인증서 투명성 로그에 기록됩니다. 이름에 민감 정보가 있는지 먼저 확인합니다.
4. 노트북의 PowerShell에서 현재 구성을 확인합니다. 이미 443이나 루트 경로에 다른 서비스가 연결돼 있으면 덮어쓰지 말고 기존 운영자와 경로를 조정합니다. 이 대시보드는 루트 경로 전체를 사용합니다.

```powershell
tailscale status
tailscale serve status
tailscale funnel status
```

등록할 주소가 비어 있고 외부 공개 설정이 없으면 노트북에서 다음 명령을 실행합니다.

```powershell
tailscale serve --bg --https=443 http://127.0.0.1:5138
tailscale serve status
```

출력에 tailnet 전용 HTTPS 주소와 `/ → http://127.0.0.1:5138` 연결이 표시되는지 확인합니다. [Serve 명령 설명](https://tailscale.com/docs/reference/tailscale-cli/serve)에 따르면 `--bg` 설정은 재부팅 후에도 유지됩니다. 관제 앱의 자동 시작은 별도입니다. 설치 시 `-AutoStart`를 사용했다면 해당 Windows 사용자로 로그인해야 앱이 시작됩니다.

## 3. 앱에 HTTPS 주소 등록

노트북에서 `%LOCALAPPDATA%\YeonsikPresence\Experiments\controller.env` 파일의 기존 항목을 수정합니다. 아래 도메인은 예시이므로 반드시 **Serve가 출력한 실제 주소**로 바꾸세요. 따옴표와 끝의 `/`, 경로, 쿼리, 기본 포트 `:443`을 붙이지 않습니다.

```dotenv
EXP_MODE=TEST
EXP_PORT=5138
EXP_REMOTE_ORIGIN=https://lab-notebook.example.ts.net
```

실행 중인 작업과 녹화가 없는지 확인한 뒤 **서버 종료**를 누르고 설정을 저장한 다음 **서버 시작**을 누릅니다. 창을 닫아도 서버는 계속 실행됩니다. 설치본은 기존 `EXP_*` 환경 변수를 지우고 위 파일을 읽습니다. 설정 파일은 다른 기기로 복사하지 마세요. 실험 탭의 **주소 복사**로 설정값을 가져올 수 있습니다.

앱은 원격 요청의 `Host`를 사용해 만든 HTTPS 주소와 `EXP_REMOTE_ORIGIN`이 정확히 일치할 때만 원격 주소를 허용합니다. 브라우저가 보낸 API `Origin`도 같은 주소여야 합니다. 현재 [Tailscale Serve의 HTTP 프록시 구현](https://github.com/tailscale/tailscale/blob/main/ipn/ipnlocal/serve.go#L983-L1003)은 이 구성에서 원래 `Host`를 유지합니다. 중간 프록시에서 호스트를 `127.0.0.1:5138`로 바꾸거나 출처 검사를 해제하지 마세요.

## 4. 원격 접속 검증

1. 관리용 PC 또는 휴대폰에서 Tailscale 연결을 켭니다. 브라우저의 새 비공개 창으로 Serve의 전체 HTTPS 주소를 엽니다. 인증서 경고가 있으면 비밀번호를 입력하지 말고 주소와 인증서 설정을 확인합니다. 휴대폰의 `127.0.0.1`은 휴대폰 자신을 가리킵니다.
2. 로그인 화면을 확인합니다. PC에서는 로그인 전 아래 명령으로 API 응답 코드만 확인할 수 있습니다. 실제 주소로 바꿔 실행하면 **401**이 정상입니다. 인증 없이 200으로 실험 데이터가 보이면 즉시 5단계에 따라 공유를 중단합니다.

   ```powershell
   curl.exe -sS -o NUL -w "%{http_code}" https://lab-notebook.example.ts.net/api/state
   ```

3. 관제 앱 비밀번호로 로그인하고 TEST 표시, 마지막 갱신 시각, 작업 목록을 노트북과 대조합니다. 원격에서 새로고침을 누른 뒤 갱신 시각이 바뀌는지 확인합니다. 작업이 없는 TEST 환경에서만 비상 정지를 시험하고, 노트북을 새로고침해 정지 상태를 확인한 뒤 해제합니다. 정지 해제는 취소된 작업을 다시 실행하지 않습니다.
4. 로그아웃 후 다시 로그인해야 실험 데이터가 열리는지 확인합니다. 휴대폰은 Wi-Fi를 끄고 모바일 데이터와 Tailscale 연결만으로 다시 확인합니다. Tailscale을 끄고 새 창에서 접속이 차단되는지도 확인합니다.

원격 세션 쿠키는 `Secure`, `HttpOnly`, `SameSite=Strict`이며 `/api`에서 사용합니다. 세션은 로그인 후 8시간 또는 서버 재시작 시 만료됩니다. 상태 변경 요청에는 대시보드가 세션별 CSRF 값을 붙입니다. 기기별로 직접 로그인하고 쿠키나 요청 헤더를 공유하지 마세요.

## 5. 원격 접속 끄기

관리 기기에서 로그아웃합니다. 노트북에서 아래 명령으로 이번에 등록한 연결만 해제합니다. 다른 Serve 구성을 함께 지우는 `reset`은 사용하지 않습니다.

```powershell
tailscale serve --bg --https=443 http://127.0.0.1:5138 off
tailscale serve status
```

실험 작업을 확인하고 서버를 종료한 뒤 `controller.env`에서 `EXP_REMOTE_ORIGIN=`으로 비우고 서버를 다시 시작합니다. 로컬 로그인은 가능하고 원격 주소는 열리지 않는지 확인합니다. 분실한 기기가 있다면 Tailscale 관리자 콘솔에서 해당 기기의 접근 권한도 해제합니다. 비밀번호 유출이 의심되면 서버와 관제 앱을 모두 종료한 후 저장소 루트에서 `.\scripts\Install-Experiment.ps1 -RotatePassword`로 비밀번호를 교체하고 다시 실행합니다.

## 연결 문제 진단

| 증상 | 먼저 확인할 항목 |
| --- | --- |
| 주소를 찾지 못함 또는 시간 초과 | 노트북 절전과 Windows 로그인 상태, 두 기기의 Tailscale 연결, MagicDNS, 접근 규칙, Serve의 전체 HTTPS 주소를 확인합니다. |
| 502 또는 503 | 노트북에서 로컬 주소를 먼저 확인합니다. `EXP_PORT`와 Serve의 대상 포트가 같아야 합니다. |
| 403 | Serve 주소와 설정값, 앱 재시작 여부, 원래 Host와 Origin 유지 여부를 확인합니다. 다른 탭에서 재로그인했다면 페이지를 새로 엽니다. |
| 401 또는 429 | 401이면 다시 로그인합니다. 1분 안에 로그인 실패가 8회 누적되면 429가 발생할 수 있습니다. 1분 후 비밀번호를 확인하고 재시도합니다. |
| 연결 확인 실패 또는 Runner 응답 지연 | 화면은 마지막으로 조회된 상태입니다. 새로고침하고 시스템 화면의 마지막 연결 확인 시각을 봅니다. Runner 확인 시각이 15초 이상 오래되면 지연으로 표시합니다. |

연결이 끊겨도 노트북의 작업은 계속될 수 있습니다. **비상 정지 요청 후 응답을 받지 못했다면 정지 여부는 미확인입니다.** 노트북에서 직접 확인하고 외부 서비스가 이미 받은 작업의 처리 여부도 별도로 점검하세요.
