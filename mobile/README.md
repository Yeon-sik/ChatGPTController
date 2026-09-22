# Mobile Account Fleet

Kotlin Multiplatform Android/iOS client for direct ChatGPT Account Fleet usage and reset-credit reads. It has no backend and does not change the Windows GPTController path.

## Authentication and endpoints

The mobile client follows the current `openai/codex` device-code OAuth contract:

- `POST https://auth.openai.com/api/accounts/deviceauth/usercode`
- poll `POST https://auth.openai.com/api/accounts/deviceauth/token` until authorization completes
- exchange the authorization code at `POST https://auth.openai.com/oauth/token` with form encoding and PKCE verifier
- refresh at the same token endpoint with JSON `grant_type=refresh_token`
- derive `chatgpt_account_id` from the `https://api.openai.com/auth` ID-token claim

Direct Fleet reads use the isolated endpoint catalog in `shared`:

- `GET https://chatgpt.com/backend-api/wham/usage`
- `GET https://chatgpt.com/backend-api/wham/rate-limit-reset-credits`
- `Authorization: Bearer ...`
- `ChatGPT-Account-Id: ...`

The canonical `rate_limit` bucket is mapped by server duration (`300` minutes and `10080` minutes). `additional_rate_limits` is not used for the core 5-hour/weekly values. Server timestamps and reset timing state are retained; an unused moving reset timestamp is shown as `NotStartedUnknown`.

## Secure storage and account isolation

Each local profile owns its display name, secure credential, latest non-secret snapshot, and successful-operation timestamps. Profile IDs are locally generated and are not account IDs.

- Android: AES-GCM ciphertext in private preferences; the encryption key is non-exportable Android Keystore material.
- iOS: Keychain generic-password item.
- JVM tests: in-memory fake store only.

Raw access tokens, refresh tokens, ID tokens, account IDs, response bodies, cookies, and device-code internals are not rendered, logged, serialized into fixtures, or included in exception text. The secure platform store is the only production persistence boundary. Logout/removal clears the mobile credential and the associated profile state.

Desktop and mobile use independent OAuth sessions. The mobile client never reads, copies, or writes Desktop `auth.json`.

## Runtime behavior

The foreground UI supports adding, renaming, refreshing, reauthenticating, logging out, and removing accounts. It shows only display names and quota projections. Reset countdowns are calculated locally from the server-provided `resetAt`; no server polling is used for the countdown.

When starting a device-code login, the user selects either **Log in on this device** or **Share link**. Share link emits only the public verification URL; it never includes the one-time user code, device-auth identifier, profile ID, token, or account ID. The one-time code remains visible only in the originating app and must be typed manually into the browser opened from the shared URL. Android applies `FLAG_SECURE` while this panel is visible to exclude it from screenshots and recent-app previews. Cancelling a new login removes its transient profile; no device-code state is persisted.

A usage `401` performs at most one refresh and one usage retry. Successful refresh rotation replaces the stored refresh token when the issuer returns one. Expired, reused/exhausted, revoked, invalid-grant, account-mismatch, and invalid-identity failures require reauthentication. Transport and other retryable failures keep the last snapshot marked stale.

Android `JobScheduler` and iOS `BGAppRefreshTask` request best-effort refresh at a six-hour minimum interval. The OS may defer or skip background work; this is not a guarantee and is not a tight polling loop.

## Local verification

From `mobile/`:

```text
gradlew.bat --no-daemon :shared:jvmTest :shared:compileDebugKotlinAndroid :androidApp:assembleDebug
```

On this Windows checkout, Gradle JVM test workers can fail to load KMP test classes through the non-ASCII repository path. If that occurs, use a temporary ASCII drive mapping for the test command:

```text
subst X: C:\Github\디스코드표시용
X:\mobile\gradlew.bat --no-daemon :shared:jvmTest
subst X: /d
```

`.github/workflows/mobile-kmp.yml` runs the common JVM tests and Android debug build on Linux. iOS source/Keychain code is included; iOS compile/runtime verification requires macOS/Xcode and must not be reported as passed from this Windows host.

## Security boundary

This repository contains only fake test credentials. Never paste a real token, refresh token, `auth.json`, or account ID into source, fixtures, issue text, screenshots, logs, or commit messages. Device-code values are one-time secrets and must be used only in the browser flow started by this app.