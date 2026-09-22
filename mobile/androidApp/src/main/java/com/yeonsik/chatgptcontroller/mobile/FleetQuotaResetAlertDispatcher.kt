package com.yeonsik.chatgptcontroller.mobile

import android.Manifest
import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.content.SharedPreferences
import android.content.pm.PackageManager
import android.os.Build
import com.yeonsik.chatgptcontroller.fleet.FleetQuotaWindow
import com.yeonsik.chatgptcontroller.fleet.MobileFleetAccount
import com.yeonsik.chatgptcontroller.fleet.MobileFleetAuthState
import com.yeonsik.chatgptcontroller.fleet.MobileFleetSnapshot
import com.yeonsik.chatgptcontroller.fleet.QuotaResetTimingState
import com.yeonsik.chatgptcontroller.fleet.QuotaWindowKind
import com.yeonsik.chatgptcontroller.fleet.currentUnixSeconds
import kotlin.math.max
import kotlin.math.roundToInt

/**
 * Observes successful background snapshots and posts one local notification for
 * each newly observed five-hour reset cycle. Only non-secret profile/cycle data
 * is persisted; credentials and quota payloads remain in the secure Fleet store.
 */
internal class FleetQuotaResetAlertDispatcher(
    private val context: Context,
    private val preferences: SharedPreferences = context.getSharedPreferences(
        PREFERENCES_NAME,
        Context.MODE_PRIVATE,
    ),
    private val nowUnixSeconds: () -> Long = ::currentUnixSeconds,
) {
    fun observe(snapshot: MobileFleetSnapshot) {
        val now = nowUnixSeconds()
        val pendingEdits = preferences.edit()
        var hasPendingEdits = false
        val alerts = mutableListOf<FleetQuotaResetAlert>()

        snapshot.accounts.forEach { account ->
            val key = observedResetKey(account.profileId) ?: return@forEach
            val previousResetAt = if (preferences.contains(key)) {
                preferences.getLong(key, 0L)
            } else {
                null
            }
            val decision = FleetQuotaResetAlertEvaluator.evaluate(account, previousResetAt, now)
            decision.observedFiveHourResetAtUnixSeconds?.let { observedResetAt ->
                if (previousResetAt != observedResetAt) {
                    pendingEdits.putLong(key, observedResetAt)
                    hasPendingEdits = true
                }
            }
            decision.alert?.let(alerts::add)
        }

        if (hasPendingEdits) {
            // Persist before posting so a process restart cannot duplicate an alert cycle.
            pendingEdits.apply()
        }
        if (!notificationsAllowed()) return

        val manager = context.getSystemService(NotificationManager::class.java) ?: return
        ensureChannel(manager)
        alerts.forEach { alert -> post(manager, alert, now) }
    }

    private fun notificationsAllowed(): Boolean =
        Build.VERSION.SDK_INT < Build.VERSION_CODES.TIRAMISU ||
            context.checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) ==
            PackageManager.PERMISSION_GRANTED

    private fun ensureChannel(manager: NotificationManager) {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.O) return
        manager.createNotificationChannel(
            NotificationChannel(
                CHANNEL_ID,
                "FLEET 한도 초기화",
                NotificationManager.IMPORTANCE_DEFAULT,
            ).apply {
                description = "5시간 한도 초기화 알림"
            },
        )
    }

    private fun post(
        manager: NotificationManager,
        alert: FleetQuotaResetAlert,
        now: Long,
    ) {
        val launchIntent = Intent(context, MainActivity::class.java).apply {
            flags = Intent.FLAG_ACTIVITY_CLEAR_TOP or Intent.FLAG_ACTIVITY_SINGLE_TOP
        }
        val contentIntent = PendingIntent.getActivity(
            context,
            alert.profileId.hashCode(),
            launchIntent,
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE,
        )
        val body = FleetQuotaResetAlertText.formatBody(alert, now)
        val notification = Notification.Builder(context, CHANNEL_ID)
            .setSmallIcon(R.drawable.ic_fleet_notification)
            .setContentTitle("${alert.displayName} 5시간 초기화")
            .setContentText(body)
            .setStyle(Notification.BigTextStyle().bigText(body))
            .setContentIntent(contentIntent)
            .setAutoCancel(true)
            .setCategory(Notification.CATEGORY_STATUS)
            .build()

        manager.notify("fleet-five-hour-reset:${alert.profileId}", NOTIFICATION_ID, notification)
    }

    private fun observedResetKey(profileId: String): String? =
        profileId.takeIf { it.isNotBlank() }?.let { "$OBSERVED_RESET_PREFIX$it" }

    private companion object {
        const val CHANNEL_ID = "fleet_quota_reset"
        const val NOTIFICATION_ID = 0x46524C
        const val PREFERENCES_NAME = "fleet_quota_reset_alerts"
        const val OBSERVED_RESET_PREFIX = "five_hour_reset_at:"
    }
}

/** Pure reset-cycle rule, kept outside Android APIs for deterministic tests. */
internal object FleetQuotaResetAlertEvaluator {
    fun evaluate(
        account: MobileFleetAccount,
        previouslyObservedFiveHourResetAtUnixSeconds: Long?,
        nowUnixSeconds: Long,
    ): FleetQuotaResetAlertDecision {
        if (account.authState != MobileFleetAuthState.Connected || account.isStale) {
            return FleetQuotaResetAlertDecision()
        }
        val snapshot = account.snapshot ?: return FleetQuotaResetAlertDecision()
        val fiveHour = snapshot.fiveHour ?: return FleetQuotaResetAlertDecision()
        val nextResetAt = fiveHour.resetsAtUnixSeconds
        if (fiveHour.kind != QuotaWindowKind.FiveHour ||
            fiveHour.resetTimingState != QuotaResetTimingState.Exact ||
            nextResetAt == null ||
            nextResetAt <= nowUnixSeconds) {
            return FleetQuotaResetAlertDecision()
        }

        val isFullyReset = fiveHour.usedPercent == 0.0 && fiveHour.remainingPercent == 100.0
        val isNewCycle = previouslyObservedFiveHourResetAtUnixSeconds != null &&
            previouslyObservedFiveHourResetAtUnixSeconds != nextResetAt
        val alert = if (isNewCycle && isFullyReset) {
            FleetQuotaResetAlert(
                profileId = account.profileId,
                displayName = account.displayName,
                weekly = snapshot.weekly,
            )
        } else {
            null
        }
        return FleetQuotaResetAlertDecision(nextResetAt, alert)
    }
}

internal data class FleetQuotaResetAlertDecision(
    val observedFiveHourResetAtUnixSeconds: Long? = null,
    val alert: FleetQuotaResetAlert? = null,
)

internal data class FleetQuotaResetAlert(
    val profileId: String,
    val displayName: String,
    val weekly: FleetQuotaWindow?,
)

internal object FleetQuotaResetAlertText {
    fun formatBody(alert: FleetQuotaResetAlert, nowUnixSeconds: Long): String {
        val weekly = alert.weekly
        val remaining = weekly?.remainingPercent
            ?.roundToInt()
            ?.coerceIn(0, 100)
            ?.let { "$it%" }
            ?: "—"
        val reset = weekly?.takeIf {
            it.kind == QuotaWindowKind.Weekly &&
                it.resetTimingState == QuotaResetTimingState.Exact
        }?.resetsAtUnixSeconds?.takeIf { it > nowUnixSeconds }
            ?.let { "초기화까지 ${formatHoursAndMinutes(it - nowUnixSeconds)}" }
            ?: "초기화 시각 미확정"
        return "7일 한도 $remaining, $reset"
    }

    private fun formatHoursAndMinutes(remainingSeconds: Long): String {
        val totalMinutes = (max(0L, remainingSeconds) + 59L) / 60L
        return "${totalMinutes / 60L}시간 ${totalMinutes % 60L}분"
    }
}
