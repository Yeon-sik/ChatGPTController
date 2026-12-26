package com.yeonsik.chatgptcontroller.fleet

import kotlin.math.abs

/**
 * Maps only the canonical default rate_limit bucket. Additional/model-specific
 * buckets are deliberately not candidates for Account Fleet's two core values.
 */
public object QuotaWindowMapper {
    public const val FiveHourWindowMinutes: Long = 300L
    public const val WeeklyWindowMinutes: Long = 10080L
    private const val MovingResetThresholdSeconds: Long = 30L
    private const val CanonicalLimitId: String = "codex"

    public fun map(
        usage: DirectUsageResponseDto,
        resetCredits: ResetCreditSummaryDto?,
        previous: FleetQuotaSnapshot? = null,
    ): FleetQuotaSnapshot {
        val canonical = usage.rateLimit
        val fiveHour = canonical?.canonicalPrimaryWindow?.let {
            createWindow(it, QuotaWindowKind.FiveHour, previous?.fiveHour)
        } ?: canonical?.canonicalSecondaryWindow?.let {
            createWindow(it, QuotaWindowKind.FiveHour, previous?.fiveHour)
        }
        val weekly = canonical?.canonicalPrimaryWindow?.let {
            createWindow(it, QuotaWindowKind.Weekly, previous?.weekly)
        } ?: canonical?.canonicalSecondaryWindow?.let {
            createWindow(it, QuotaWindowKind.Weekly, previous?.weekly)
        }

        val mappedResetCredits = mapResetCredits(
            usage.rateLimitResetCredits,
            resetCredits,
        )

        return FleetQuotaSnapshot(
            fiveHour = fiveHour,
            weekly = weekly,
            resetCredits = mappedResetCredits,
            planType = usage.planType?.trim()?.takeIf { it.isNotEmpty() && !it.equals("unknown", true) },
        )
    }

    private fun createWindow(
        source: DirectRateLimitWindowDto,
        kind: QuotaWindowKind,
        previous: FleetQuotaWindow?,
    ): FleetQuotaWindow? {
        val durationMinutes = source.normalizedWindowDurationMinutes()
        if (durationMinutes != expectedDuration(kind)) {
            return null
        }

        val usedPercent = source.normalizedUsedPercent()
        val reportedRemaining = source.normalizedRemainingPercent()
        // Desktop exposes the mathematical complement when the backend only
        // supplies used_percent. Unknown used_percent remains unknown.
        val remainingPercent = reportedRemaining
            ?: usedPercent?.let { (100.0 - it).coerceIn(0.0, 100.0) }
        val observedReset = source.normalizedResetAtUnixSeconds()

        if (observedReset == null) {
            return FleetQuotaWindow(
                kind = kind,
                sourceLimitId = CanonicalLimitId,
                windowDurationMins = durationMinutes,
                usedPercent = usedPercent,
                remainingPercent = remainingPercent,
                resetsAtUnixSeconds = null,
                observedResetsAtUnixSeconds = null,
                resetTimingState = QuotaResetTimingState.Unknown,
            )
        }

        val previousObservedReset = previous?.observedResetsAtUnixSeconds
            ?: previous?.resetsAtUnixSeconds
        val isMovingUnusedWindow = usedPercent == 0.0 &&
            previous?.usedPercent == 0.0 &&
            (previous.resetTimingState == QuotaResetTimingState.NotStartedUnknown ||
                previousObservedReset != null &&
                abs(observedReset - previousObservedReset) > MovingResetThresholdSeconds)

        return if (isMovingUnusedWindow) {
            FleetQuotaWindow(
                kind = kind,
                sourceLimitId = CanonicalLimitId,
                windowDurationMins = durationMinutes,
                usedPercent = usedPercent,
                remainingPercent = remainingPercent,
                resetsAtUnixSeconds = null,
                observedResetsAtUnixSeconds = observedReset,
                resetTimingState = QuotaResetTimingState.NotStartedUnknown,
                resetTimingNote = "not-started / reset time unknown",
            )
        } else {
            FleetQuotaWindow(
                kind = kind,
                sourceLimitId = CanonicalLimitId,
                windowDurationMins = durationMinutes,
                usedPercent = usedPercent,
                remainingPercent = remainingPercent,
                resetsAtUnixSeconds = observedReset,
                observedResetsAtUnixSeconds = observedReset,
                resetTimingState = QuotaResetTimingState.Exact,
            )
        }
    }

    private fun expectedDuration(kind: QuotaWindowKind): Long? = when (kind) {
        QuotaWindowKind.FiveHour -> FiveHourWindowMinutes
        QuotaWindowKind.Weekly -> WeeklyWindowMinutes
        QuotaWindowKind.Other -> null
    }

    private fun mapResetCredits(
        usageSummary: ResetCreditSummaryDto?,
        details: ResetCreditSummaryDto?,
    ): FleetResetCredits? {
        val availableCount = details?.normalizedAvailableCount()
            ?: usageSummary?.normalizedAvailableCount()
        val detailItems = details?.normalizedCredits()
        if (availableCount == null && detailItems == null) {
            return null
        }

        return FleetResetCredits(
            availableCount = availableCount,
            credits = detailItems?.map { detail ->
                FleetResetCredit(
                    status = detail.status,
                    resetType = detail.resetType,
                    grantedAt = detail.normalizedGrantedAt(),
                    expiresAt = detail.normalizedExpiresAt(),
                    title = detail.title,
                )
            },
        )
    }
}
