# Mobile Account Fleet M1 Auth Lifecycle PoC

This is an isolated Kotlin Multiplatform implementation for iOS and Android. It
does not modify the Windows GPTController project and does not introduce a
backend.

## Contract verified before implementation

The current openai/codex client uses the ChatGPT API base
https://chatgpt.com/backend-api with:

- GET /wham/usage
- GET /wham/rate-limit-reset-credits
- Authorization: Bearer ...
- ChatGPT-Account-Id: ...

The direct HTTP response is snake_case. The usage payload's canonical bucket is
rate_limit; additional_rate_limits is retained in the DTO but never mapped
into the Account Fleet 5-hour/weekly snapshot. The reset-credit detail DTO
does not retain opaque credit IDs.

## Codex OAuth flow used by M1

M1 follows the current openai/codex device-code and OAuth contracts:

- POST /api/accounts/deviceauth/usercode with the Codex client ID.
- Poll POST /api/accounts/deviceauth/token until authorization completes or
  the current Codex timeout is reached.
- Exchange the returned authorization code at POST /oauth/token with
  grant_type=authorization_code, redirect_uri, and PKCE verifier fields.
- Derive the ChatGPT account ID from the namespaced ID-token auth claim
  https://api.openai.com/auth.chatgpt_account_id.
- Refresh at POST /oauth/token with grant_type=refresh_token.
- Preserve the current refresh token when a refresh response omits a replacement;
  replace it when the server returns a new one.
- Classify the current Codex refresh errors as expired, reused/exhausted,
  revoked, or invalid grant without retaining response bodies.

The endpoint strings are isolated in MobileAuthEndpointCatalog so a future
Codex contract change has one update point.

## M1 boundary

MobileAuthSession, DeviceCodeAuthClient, TokenRefreshClient, and
MobileAuthCoordinator keep the single-account session in memory only. The
DEBUG screens show the verification URL and one-time code, open the system
browser, poll for completion, and query usage/reset credits without manual
token input.

There is no Keystore, Keychain, SharedPreferences, UserDefaults, file,
clipboard, analytics, background refresh, account transfer, cookie jar, or
server fallback. Tokens, account IDs, and response bodies are redacted from
toString, exceptions, and logs. The session is cleared when the app screen
is destroyed/disappears.

A usage 401 causes at most one refresh and one usage retry. A refresh failure
returns a safe domain failure and leaves the coordinator requiring login again.

## Quota mapping boundary

Window classification uses exact server duration: 300 minutes is FiveHour and
10080 minutes is Weekly. Primary/secondary position is not used. Only the
canonical rate_limit bucket is mapped. usedPercent, remainingPercent, and
resetsAt are preserved. An unused bucket whose reset timestamp moves by more
than 30 seconds between observations becomes NotStartedUnknown; its raw
observed timestamp is kept only for the next in-memory comparison.

## Local verification

From mobile/:

    gradlew.bat :shared:jvmTest
    gradlew.bat :shared:compileDebugKotlinAndroid :androidApp:assembleDebug

On this Windows checkout, the JVM test worker can fail to load KMP
common-test classes through the non-ASCII repository path. If that occurs, use
a temporary ASCII drive mapping for the test command, then remove it:

    subst X: C:\Github\디스코드표시용
    X:\mobile\gradlew.bat :shared:jvmTest
    subst X: /d

.github/workflows/mobile-kmp.yml runs the common JVM tests, Android shared
compile, and Android debug assemble on a Linux runner. iOS source is included,
but this Windows host has no macOS/Xcode runtime, so the required status is:
iOS runtime verification pending.