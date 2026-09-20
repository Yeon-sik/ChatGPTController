# Mobile Account Fleet M0 Direct Query PoC

This is an isolated Kotlin Multiplatform start for iOS and Android. It does
not modify the Windows GPTController project and does not introduce a backend.

## Contract verified before implementation

The current openai/codex backend client uses the ChatGPT API base
https://chatgpt.com/backend-api with:

- GET /wham/usage
- GET /wham/rate-limit-reset-credits
- Authorization: Bearer ...
- ChatGPT-Account-Id: ...

The direct HTTP response is snake_case. The usage payload's canonical bucket is
rate_limit; additional_rate_limits is retained in the DTO but never mapped
into the Account Fleet 5-hour/weekly snapshot. The reset-credit detail DTO does
not retain opaque credit IDs.

## M0 boundary

EphemeralFleetCredential exists only as an in-memory object passed to
DirectUsageClient. No token, auth file, refresh flow, account transfer, local
storage, background refresh, cookie jar, or server fallback is included. The
Android and iOS screens are DEBUG-only runtime-input shells and clear their
fields when the screen is destroyed/disappears.

Window classification uses exact server duration: 300 minutes is FiveHour
and 10080 minutes is Weekly. Primary/secondary position is not used. An
unused bucket whose reset timestamp moves by more than 30 seconds between
observations becomes NotStartedUnknown; its raw observed timestamp is kept
only for the next in-memory comparison.

## Local verification

From mobile/:

    gradlew.bat :shared:jvmTest
    gradlew.bat :shared:compileDebugKotlinAndroid :androidApp:assembleDebug

On this Windows checkout, the JVM test worker cannot load KMP common-test
classes through the non-ASCII repository path. If that occurs, use a temporary
ASCII drive mapping for the test command, then remove it:

    subst X: C:\Github\디스코드표시용
    X:\mobile\gradlew.bat :shared:jvmTest
    subst X: /d

The iOS source and iosMain engine are present, but this Windows host has no
macOS/Xcode runtime. iOS runtime verification is therefore pending.
