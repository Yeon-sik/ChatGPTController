package com.yeonsik.chatgptcontroller.fleet

import kotlinx.serialization.Serializable

@Serializable
public enum class QuotaWindowKind {
    FiveHour,
    Weekly,
    Other,
}

@Serializable
public enum class QuotaResetTimingState {
    Exact,
    NotStartedUnknown,
    Unknown,
}

@Serializable
public data class FleetQuotaWindow(
    public val kind: QuotaWindowKind,
    public val sourceLimitId: String?,
    public val windowDurationMins: Long?,
    public val usedPercent: Double?,
    public val remainingPercent: Double?,
    public val resetsAtUnixSeconds: Long?,
    /** Raw server timestamp retained in memory for the next comparison only. */
    public val observedResetsAtUnixSeconds: Long?,
    public val resetTimingState: QuotaResetTimingState,
    public val resetTimingNote: String? = null,
)

@Serializable
public data class FleetResetCredit(
    public val status: String?,
    public val resetType: String?,
    public val grantedAt: String?,
    public val expiresAt: String?,
    public val title: String?,
)

@Serializable
public data class FleetResetCredits(
    public val availableCount: Long?,
    public val credits: List<FleetResetCredit>?,
)

@Serializable
public data class FleetQuotaSnapshot(
    public val fiveHour: FleetQuotaWindow?,
    public val weekly: FleetQuotaWindow?,
    public val resetCredits: FleetResetCredits?,
    public val planType: String? = null,
)
