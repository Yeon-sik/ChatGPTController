package com.yeonsik.chatgptcontroller.mobile

import com.yeonsik.chatgptcontroller.fleet.FleetQuotaSnapshot
import com.yeonsik.chatgptcontroller.fleet.FleetQuotaWindow
import com.yeonsik.chatgptcontroller.fleet.MobileFleetAccount
import com.yeonsik.chatgptcontroller.fleet.MobileFleetAuthState
import com.yeonsik.chatgptcontroller.fleet.QuotaResetTimingState
import com.yeonsik.chatgptcontroller.fleet.QuotaWindowKind
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNotNull
import kotlin.test.assertNull

class FleetQuotaResetAlertEvaluatorTest {
    @Test
    fun firstFullSnapshotOnlyEstablishesTheResetCycleBaseline() {
        val decision = FleetQuotaResetAlertEvaluator.evaluate(
            account(fiveHourResetAt = 20_000L, fiveHourUsedPercent = 0.0),
            previouslyObservedFiveHourResetAtUnixSeconds = null,
            nowUnixSeconds = 10_000L,
        )

        assertEquals(20_000L, decision.observedFiveHourResetAtUnixSeconds)
        assertNull(decision.alert)
    }

    @Test
    fun aNewCyclePostsOneAlertEvenIfSomeQuotaWasUsed() {
        val decision = FleetQuotaResetAlertEvaluator.evaluate(
            account(fiveHourResetAt = 38_000L, fiveHourUsedPercent = 12.0),
            previouslyObservedFiveHourResetAtUnixSeconds = 20_000L,
            nowUnixSeconds = 20_000L,
        )

        assertEquals(38_000L, decision.observedFiveHourResetAtUnixSeconds)
        val alert = assertNotNull(decision.alert)
        assertEquals("업무 계정", alert.displayName)
        assertEquals(
            "7일 한도 64%, 초기화까지 100시간 0분",
            FleetQuotaResetAlertText.formatBody(alert, nowUnixSeconds = 20_000L),
        )
    }

    @Test
    fun staleSnapshotsAndPreviouslyObservedCyclesNeverAlert() {
        val staleDecision = FleetQuotaResetAlertEvaluator.evaluate(
            account(fiveHourResetAt = 38_000L, fiveHourUsedPercent = 0.0, isStale = true),
            previouslyObservedFiveHourResetAtUnixSeconds = 20_000L,
            nowUnixSeconds = 20_000L,
        )
        val repeatedDecision = FleetQuotaResetAlertEvaluator.evaluate(
            account(fiveHourResetAt = 38_000L, fiveHourUsedPercent = 12.0),
            previouslyObservedFiveHourResetAtUnixSeconds = 38_000L,
            nowUnixSeconds = 20_000L,
        )

        assertNull(staleDecision.alert)
        assertNull(staleDecision.observedFiveHourResetAtUnixSeconds)
        assertNull(repeatedDecision.alert)
        assertEquals(38_000L, repeatedDecision.observedFiveHourResetAtUnixSeconds)
    }

    private fun account(
        fiveHourResetAt: Long,
        fiveHourUsedPercent: Double,
        isStale: Boolean = false,
    ): MobileFleetAccount = MobileFleetAccount(
        profileId = "profile-1",
        displayName = "업무 계정",
        authState = MobileFleetAuthState.Connected,
        snapshot = FleetQuotaSnapshot(
            fiveHour = window(
                kind = QuotaWindowKind.FiveHour,
                usedPercent = fiveHourUsedPercent,
                resetAt = fiveHourResetAt,
            ),
            weekly = window(
                kind = QuotaWindowKind.Weekly,
                usedPercent = 36.0,
                resetAt = 380_000L,
            ),
            resetCredits = null,
        ),
        isStale = isStale,
        lastSuccessfulQueryAtUnixSeconds = null,
        lastSuccessfulRefreshAtUnixSeconds = null,
        error = null,
    )

    private fun window(
        kind: QuotaWindowKind,
        usedPercent: Double,
        resetAt: Long,
    ): FleetQuotaWindow = FleetQuotaWindow(
        kind = kind,
        sourceLimitId = "codex",
        windowDurationMins = if (kind == QuotaWindowKind.FiveHour) 300L else 10_080L,
        usedPercent = usedPercent,
        remainingPercent = 100.0 - usedPercent,
        resetsAtUnixSeconds = resetAt,
        observedResetsAtUnixSeconds = resetAt,
        resetTimingState = QuotaResetTimingState.Exact,
    )
}
