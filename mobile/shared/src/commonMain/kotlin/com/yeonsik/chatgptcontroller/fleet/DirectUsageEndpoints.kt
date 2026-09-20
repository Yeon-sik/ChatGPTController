package com.yeonsik.chatgptcontroller.fleet

/**
 * The only location where the M0 direct-query endpoint strings live.
 *
 * These are the ChatGPT API paths used by the current openai/codex backend
 * client. Keep this object isolated so a backend path change is one edit.
 */
public object DirectUsageEndpointCatalog {
    public const val ChatGptBackendApiBaseUrl: String =
        "https://chatgpt.com/backend-api"
    public const val UsagePath: String = "/wham/usage"
    public const val ResetCreditsPath: String = "/wham/rate-limit-reset-credits"

    public const val UsageUrl: String =
        "$ChatGptBackendApiBaseUrl$UsagePath"
    public const val ResetCreditsUrl: String =
        "$ChatGptBackendApiBaseUrl$ResetCreditsPath"
}

public data class DirectUsageEndpointConfig(
    public val usageUrl: String = DirectUsageEndpointCatalog.UsageUrl,
    public val resetCreditsUrl: String = DirectUsageEndpointCatalog.ResetCreditsUrl,
)
