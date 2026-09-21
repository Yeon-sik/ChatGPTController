package com.yeonsik.chatgptcontroller.fleet

/**
 * Authentication endpoint strings are isolated here so a Codex backend path
 * change is a single, reviewable edit. Values mirror the current openai/codex
 * main device-code and ChatGPT OAuth implementation.
 */
public object MobileAuthEndpointCatalog {
    public const val Issuer: String = "https://auth.openai.com"
    public const val DeviceUserCodeUrl: String =
        "$Issuer/api/accounts/deviceauth/usercode"
    public const val DeviceTokenPollUrl: String =
        "$Issuer/api/accounts/deviceauth/token"
    public const val DeviceVerificationUrl: String = "$Issuer/codex/device"
    public const val DeviceCallbackUrl: String = "$Issuer/deviceauth/callback"
    public const val OAuthTokenUrl: String = "$Issuer/oauth/token"
    public const val OAuthClientId: String = "app_EMoamEEZ73f0CkXaXp7hrann"
    public const val OAuthScope: String =
        "openid profile email offline_access api.connectors.read api.connectors.invoke"
    public const val OAuthOriginator: String = "codex_cli_rs"
    public const val DeviceCodeTimeoutMillis: Long = 900_000L
}

public enum class MobileAuthEndpoint {
    DeviceCodeRequest,
    DeviceCodePoll,
    TokenExchange,
    TokenRefresh,
}

public data class MobileAuthEndpointConfig(
    public val deviceUserCodeUrl: String = MobileAuthEndpointCatalog.DeviceUserCodeUrl,
    public val deviceTokenPollUrl: String = MobileAuthEndpointCatalog.DeviceTokenPollUrl,
    public val deviceVerificationUrl: String = MobileAuthEndpointCatalog.DeviceVerificationUrl,
    public val deviceCallbackUrl: String = MobileAuthEndpointCatalog.DeviceCallbackUrl,
    public val oauthTokenUrl: String = MobileAuthEndpointCatalog.OAuthTokenUrl,
    public val oauthClientId: String = MobileAuthEndpointCatalog.OAuthClientId,
)