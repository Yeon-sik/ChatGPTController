package com.yeonsik.chatgptcontroller.fleet

public enum class QuotaWindowKind {
    FiveHour,
    Weekly,
    Other,
}

public enum class QuotaResetTimingState {
    Exact,
    NotStartedUnknown,
    Unknown,
}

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

public data class FleetResetCredit(
    public val status: String?,
    public val resetType: String?,
    public val grantedAt: String?,
    public val expiresAt: String?,
    public val title: String?,
)

public data class FleetResetCredits(
    public val availableCount: Long?,
    public val credits: List<FleetResetCredit>?,
)

public data class FleetQuotaSnapshot(
    public val fiveHour: FleetQuotaWindow?,
    public val weekly: FleetQuotaWindow?,
    public val resetCredits: FleetResetCredits?,
)
