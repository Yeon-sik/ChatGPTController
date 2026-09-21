package com.yeonsik.chatgptcontroller.fleet

public enum class MobileAuthFailureKind {
    MissingSession,
    Transport,
    HttpNonSuccess,
    DeviceCodeDisabled,
    PendingTimeout,
    MalformedResponse,
    InvalidIdentityToken,
    AccountIdMissing,
    AccountMismatch,
    Expired,
    ReusedOrExhausted,
    Revoked,
    InvalidGrant,
    Unknown,
}

/** Safe auth failure projection. It never retains response bodies or token text. */
public class MobileAuthFailure(
    public val endpoint: MobileAuthEndpoint,
    public val kind: MobileAuthFailureKind,
    public val statusCode: Int? = null,
    public val safeDiagnostic: String? = null,
) {
    public val safeMessage: String
        get() = when (kind) {
            MobileAuthFailureKind.MissingSession -> "login is required"
            MobileAuthFailureKind.Transport ->
                safeDiagnostic?.let { "authentication transport failure ($it)" }
                    ?: "authentication transport failure"
            MobileAuthFailureKind.HttpNonSuccess -> "HTTP ${statusCode ?: "non-2xx"}"
            MobileAuthFailureKind.DeviceCodeDisabled -> "device code login is not enabled"
            MobileAuthFailureKind.PendingTimeout -> "device authorization timed out"
            MobileAuthFailureKind.MalformedResponse -> "malformed authentication response"
            MobileAuthFailureKind.InvalidIdentityToken -> "invalid identity token"
            MobileAuthFailureKind.AccountIdMissing -> "ChatGPT account ID is missing"
            MobileAuthFailureKind.AccountMismatch -> "authentication account changed; sign in again"
            MobileAuthFailureKind.Expired -> "refresh token expired; sign in again"
            MobileAuthFailureKind.ReusedOrExhausted ->
                "refresh token was already used; sign in again"
            MobileAuthFailureKind.Revoked -> "refresh token was revoked; sign in again"
            MobileAuthFailureKind.InvalidGrant -> "refresh authorization was rejected; sign in again"
            MobileAuthFailureKind.Unknown -> "authentication failed; sign in again"
        }

    /**
     * Whether the current in-memory session must be discarded before another query.
     *
     * This follows the refresh failure boundary used by the current Codex auth
     * manager: known credential/identity terminal failures and HTTP 401 are not
     * retried with the current session, while transport and other HTTP failures
     * remain recoverable.
     */
    public val requiresReauthentication: Boolean
        get() = when (kind) {
            MobileAuthFailureKind.Expired,
            MobileAuthFailureKind.ReusedOrExhausted,
            MobileAuthFailureKind.Revoked,
            MobileAuthFailureKind.InvalidGrant,
            MobileAuthFailureKind.AccountMismatch,
            MobileAuthFailureKind.InvalidIdentityToken,
            MobileAuthFailureKind.AccountIdMissing -> true
            MobileAuthFailureKind.HttpNonSuccess -> statusCode == 401
            else -> false
        }

    override fun toString(): String =
        "MobileAuthFailure(endpoint=$endpoint, kind=$kind, statusCode=$statusCode, safeDiagnostic=$safeDiagnostic)"

    public companion object {
        public fun transport(
            endpoint: MobileAuthEndpoint,
            safeDiagnostic: String? = null,
        ): MobileAuthFailure =
            MobileAuthFailure(
                endpoint = endpoint,
                kind = MobileAuthFailureKind.Transport,
                safeDiagnostic = safeDiagnostic,
            )

        public fun malformed(endpoint: MobileAuthEndpoint): MobileAuthFailure =
            MobileAuthFailure(endpoint, MobileAuthFailureKind.MalformedResponse)

        public fun fromHttp(
            endpoint: MobileAuthEndpoint,
            statusCode: Int,
            errorCode: String?,
        ): MobileAuthFailure {
            val normalized = errorCode?.trim()?.lowercase()
            val kind = when {
                normalized == "refresh_token_expired" -> MobileAuthFailureKind.Expired
                normalized == "refresh_token_reused" -> MobileAuthFailureKind.ReusedOrExhausted
                normalized == "refresh_token_invalidated" -> MobileAuthFailureKind.Revoked
                normalized == "invalid_grant" && statusCode == 400 -> MobileAuthFailureKind.InvalidGrant
                else -> MobileAuthFailureKind.HttpNonSuccess
            }
            return MobileAuthFailure(endpoint, kind, statusCode)
        }
    }
}

internal fun safeTransportDiagnostic(exception: Exception): String =
    exception::class.simpleName?.takeIf { it.isNotBlank() } ?: "Exception"

public class DeviceCodeLoginResult(
    public val authorization: DeviceCodeAuthorization?,
    public val failure: MobileAuthFailure?,
) {
    public val succeeded: Boolean
        get() = authorization != null && failure == null

    override fun toString(): String =
        "DeviceCodeLoginResult(succeeded=$succeeded, authorization=<redacted>, failure=$failure)"
}

public class MobileAuthSessionResult(
    public val session: MobileAuthSession?,
    public val failure: MobileAuthFailure?,
) {
    public val succeeded: Boolean
        get() = session != null && failure == null

    override fun toString(): String =
        "MobileAuthSessionResult(succeeded=$succeeded, session=<redacted>, failure=$failure)"
}

public class MobileFleetQueryResult(
    public val snapshot: FleetQuotaSnapshot?,
    public val usageFailure: DirectUsageFailure?,
    public val authFailure: MobileAuthFailure?,
) {
    public val succeeded: Boolean
        get() = snapshot != null && usageFailure == null && authFailure == null

    override fun toString(): String =
        "MobileFleetQueryResult(succeeded=$succeeded, snapshot=$snapshot, " +
            "usageFailure=$usageFailure, authFailure=$authFailure)"
}