package com.yeonsik.chatgptcontroller.fleet

import kotlinx.serialization.SerialName
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonPrimitive

/** Wire DTOs for the current ChatGPT /wham/usage response. */
@Serializable
public data class DirectUsageResponseDto(
    @SerialName("plan_type") public val planType: String? = null,
    @SerialName("rate_limit") public val rateLimit: DirectRateLimitDto? = null,
    @SerialName("additional_rate_limits")
    public val additionalRateLimits: List<AdditionalRateLimitDto>? = null,
    @SerialName("rate_limit_reset_credits")
    public val rateLimitResetCredits: ResetCreditSummaryDto? = null,
)

/**
 * The direct HTTP payload calls the default bucket rate_limit. The optional
 * camelCase fields let tests compare captured app-server-shaped samples without
 * changing the production endpoint or mixing sources.
 */
@Serializable
public data class DirectRateLimitDto(
    @SerialName("allowed") public val allowed: Boolean? = null,
    @SerialName("limit_reached") public val limitReached: Boolean? = null,
    @SerialName("primary_window") public val primaryWindow: DirectRateLimitWindowDto? = null,
    @SerialName("secondary_window") public val secondaryWindow: DirectRateLimitWindowDto? = null,
    @SerialName("primary") public val primaryAppServerWindow: DirectRateLimitWindowDto? = null,
    @SerialName("secondary") public val secondaryAppServerWindow: DirectRateLimitWindowDto? = null,
) {
    public val canonicalPrimaryWindow: DirectRateLimitWindowDto?
        get() = primaryWindow ?: primaryAppServerWindow

    public val canonicalSecondaryWindow: DirectRateLimitWindowDto?
        get() = secondaryWindow ?: secondaryAppServerWindow
}

@Serializable
public data class AdditionalRateLimitDto(
    @SerialName("metered_feature") public val meteredFeature: String? = null,
    @SerialName("limit_name") public val limitName: String? = null,
    @SerialName("normal_model_slug") public val normalModelSlug: String? = null,
    @SerialName("rate_limit") public val rateLimit: DirectRateLimitDto? = null,
)

@Serializable
public data class DirectRateLimitWindowDto(
    @SerialName("used_percent") public val usedPercent: Double? = null,
    @SerialName("usedPercent") public val usedPercentCamel: Double? = null,
    @SerialName("remaining_percent") public val remainingPercent: Double? = null,
    @SerialName("remainingPercent") public val remainingPercentCamel: Double? = null,
    @SerialName("limit_window_seconds") public val limitWindowSeconds: Long? = null,
    @SerialName("window_duration_mins") public val windowDurationMins: Long? = null,
    @SerialName("windowDurationMins") public val windowDurationMinsCamel: Long? = null,
    @SerialName("reset_at") public val resetAtUnixSeconds: Long? = null,
    @SerialName("resets_at") public val resetsAtUnixSeconds: Long? = null,
    @SerialName("resetsAt") public val resetsAtUnixSecondsCamel: Long? = null,
) {
    public fun normalizedUsedPercent(): Double? = usedPercent ?: usedPercentCamel

    public fun normalizedRemainingPercent(): Double? =
        remainingPercent ?: remainingPercentCamel

    /**
     * Seconds are converted only when they describe an exact whole number of
     * minutes. A fractional/unknown duration remains unknown.
     */
    public fun normalizedWindowDurationMinutes(): Long? {
        val explicitMinutes = windowDurationMins ?: windowDurationMinsCamel
        if (explicitMinutes != null) {
            return explicitMinutes
        }

        val seconds = limitWindowSeconds ?: return null
        return if (seconds >= 0 && seconds % 60L == 0L) seconds / 60L else null
    }

    public fun normalizedResetAtUnixSeconds(): Long? =
        resetAtUnixSeconds ?: resetsAtUnixSeconds ?: resetsAtUnixSecondsCamel
}

@Serializable
public data class ResetCreditSummaryDto(
    @SerialName("available_count") public val availableCount: Long? = null,
    @SerialName("availableCount") public val availableCountCamel: Long? = null,
    @SerialName("credits") public val credits: List<ResetCreditDetailDto>? = null,
    @SerialName("reset_credits") public val resetCredits: List<ResetCreditDetailDto>? = null,
    @SerialName("total_earned_count") public val totalEarnedCount: Long? = null,
) {
    public fun normalizedAvailableCount(): Long? = availableCount ?: availableCountCamel

    public fun normalizedCredits(): List<ResetCreditDetailDto>? = credits ?: resetCredits
}

@Serializable
public data class ResetCreditDetailDto(
    // The opaque id is intentionally not modeled or retained.
    @SerialName("status") public val status: String? = null,
    @SerialName("reset_type") public val resetType: String? = null,
    @SerialName("granted_at") public val grantedAt: JsonElement? = null,
    @SerialName("grantedAt") public val grantedAtCamel: JsonElement? = null,
    @SerialName("expires_at") public val expiresAt: JsonElement? = null,
    @SerialName("expiresAt") public val expiresAtCamel: JsonElement? = null,
    @SerialName("title") public val title: String? = null,
    @SerialName("description") public val description: String? = null,
) {
    public fun normalizedGrantedAt(): String? =
        rawTimestamp(grantedAt ?: grantedAtCamel)

    public fun normalizedExpiresAt(): String? =
        rawTimestamp(expiresAt ?: expiresAtCamel)

    private fun rawTimestamp(value: JsonElement?): String? =
        (value as? JsonPrimitive)?.content
}
