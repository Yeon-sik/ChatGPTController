package com.yeonsik.chatgptcontroller.mobile

import com.yeonsik.chatgptcontroller.fleet.DeviceCodeAuthorization
import com.yeonsik.chatgptcontroller.fleet.FleetQuotaSnapshot
import com.yeonsik.chatgptcontroller.fleet.FleetQuotaWindow
import com.yeonsik.chatgptcontroller.fleet.MobileFleetAccount
import com.yeonsik.chatgptcontroller.fleet.MobileFleetAuthState
import com.yeonsik.chatgptcontroller.fleet.MobileFleetCoordinator
import com.yeonsik.chatgptcontroller.fleet.MobileFleetRuntime
import com.yeonsik.chatgptcontroller.fleet.MobileFleetSnapshot
import com.yeonsik.chatgptcontroller.fleet.QuotaResetTimingState
import com.yeonsik.chatgptcontroller.fleet.currentUnixSeconds
import java.text.DecimalFormat
import java.text.DecimalFormatSymbols
import java.time.Instant
import java.time.OffsetDateTime
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.util.Locale
import kotlin.math.roundToInt
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow

/** Android presentation owner; it has no Android View or lifecycle dependency. */
class FleetViewModel private constructor(
    private val fleet: MobileFleetCoordinator,
) {
    private val formatter = FleetPresentationFormatter()
    private val state = MutableStateFlow(FleetUiState())
    private var pendingLogin: PendingLogin? = null
    private var loginPolling = false
    private var manualConfirmationEnabled = false

    val uiState: StateFlow<FleetUiState> = state.asStateFlow()

    companion object {
        fun create(context: Any?): FleetViewModel =
            FleetViewModel(MobileFleetRuntime.createCoordinator(context))
    }

    suspend fun restoreAndQuery(): FleetUiState {
        val snapshot = fleet.restoreAndQuery()
        val message = if (snapshot.accounts.isEmpty()) {
            "계정을 추가하면 PC 없이 직접 조회합니다."
        } else {
            "계정 복원 및 Account Fleet 조회 완료"
        }
        return publish(snapshot, message)
    }

    suspend fun beginAccountLogin(
        displayName: String,
        existingProfileId: String?,
        launchMode: LoginLaunchMode,
    ): FleetUiState {
        publish(fleet.currentSnapshot(), "기기 코드 인증을 준비하는 중...")
        val started = fleet.beginAccountLogin(displayName, existingProfileId)
        val authorization = started.authorization
        val profileId = started.profileId
        if (!started.succeeded || authorization == null || profileId == null) {
            return publish(
                fleet.currentSnapshot(),
                "로그인 실패: ${started.failure?.safeMessage ?: "인증을 시작할 수 없습니다."}",
            )
        }

        pendingLogin = PendingLogin(profileId, authorization, launchMode)
        manualConfirmationEnabled = launchMode == LoginLaunchMode.LinkShare
        return publish(fleet.currentSnapshot(), "기기 코드 인증을 준비했습니다.")
    }

    fun onBrowserLaunchResult(opened: Boolean): FleetUiState {
        val pending = pendingLogin ?: return state.value
        manualConfirmationEnabled = !opened
        return publish(
            fleet.currentSnapshot(),
            if (opened) {
                "브라우저에서 승인한 뒤 이 앱으로 돌아오면 자동으로 확인합니다."
            } else {
                "URL을 열어 승인한 뒤 연결 확인을 누르세요."
            },
            pending,
        )
    }

    fun onVerificationLinkShareResult(shared: Boolean): FleetUiState {
        val pending = pendingLogin ?: return state.value
        return publish(
            fleet.currentSnapshot(),
            if (shared) {
                "공유한 링크를 원하는 계정의 브라우저에서 열고, 이 화면의 코드를 직접 입력한 뒤 연결 확인을 누르세요."
            } else {
                "공유 창을 열 수 없습니다. 표시된 Verification URL을 직접 여세요."
            },
            pending,
        )
    }

    fun shouldCompleteAfterBrowserReturn(browserOpened: Boolean): Boolean =
        browserOpened && !loginPolling &&
            pendingLogin?.launchMode == LoginLaunchMode.ThisDevice

    suspend fun completePendingLogin(): FleetUiState {
        val pending = pendingLogin ?: return state.value
        if (loginPolling) return state.value

        loginPolling = true
        manualConfirmationEnabled = false
        publish(fleet.currentSnapshot(), "승인 상태를 확인하는 중...", pending)
        try {
            val snapshot = fleet.completeAccountLogin(pending.profileId, pending.authorization)
            val account = snapshot.accounts.firstOrNull { it.profileId == pending.profileId }
            pendingLogin = null
            return publish(
                snapshot,
                if (account?.authState == MobileFleetAuthState.Connected) {
                    "로그인 및 Account Fleet 조회 완료"
                } else {
                    "로그인 실패: ${account?.error?.safeMessage ?: "인증 결과를 확인할 수 없습니다."}"
                },
            )
        } finally {
            loginPolling = false
            if (pendingLogin != null) {
                manualConfirmationEnabled = true
                publish(fleet.currentSnapshot(), state.value.statusText, pendingLogin)
            }
        }
    }

    suspend fun cancelPendingLogin(): FleetUiState {
        val pending = pendingLogin ?: return state.value
        if (loginPolling) return state.value
        loginPolling = true
        manualConfirmationEnabled = false
        publish(fleet.currentSnapshot(), "인증을 취소하는 중...", pending)
        return try {
            val snapshot = fleet.cancelAccountLogin(pending.profileId)
            pendingLogin = null
            publish(snapshot, "인증을 취소했습니다. 일회용 코드는 저장되지 않았습니다.")
        } finally {
            loginPolling = false
        }
    }

    suspend fun refreshAll(): FleetUiState {
        return publish(fleet.refreshAll(), "전체 계정 새로고침 완료", pendingLogin)
    }

    fun startRefreshAll(): FleetUiState =
        publish(
            fleet.currentSnapshot(),
            "전체 계정을 새로고침하는 중...",
            pendingLogin,
            isRefreshAllEnabled = false,
        )

    suspend fun refreshAccount(profileId: String): FleetUiState {
        publish(fleet.currentSnapshot(), "계정 새로고침 중...", pendingLogin)
        return publish(fleet.refreshAccount(profileId), "계정 새로고침 완료", pendingLogin)
    }

    suspend fun queryAccount(profileId: String): FleetUiState {
        publish(fleet.currentSnapshot(), "Account Fleet 조회 중...", pendingLogin)
        return publish(fleet.queryAccount(profileId), state.value.statusText, pendingLogin)
    }

    suspend fun renameAccount(profileId: String, displayName: String): FleetUiState {
        val renamed = fleet.renameAccount(profileId, displayName)
        return publish(
            fleet.currentSnapshot(),
            if (renamed) "표시 이름을 변경했습니다." else "표시 이름은 1~80자로 입력해야 합니다.",
            pendingLogin,
        )
    }

    suspend fun logoutAccount(profileId: String): FleetUiState =
        publish(fleet.logoutAccount(profileId), state.value.statusText, pendingLogin)

    suspend fun removeAccount(profileId: String): FleetUiState =
        publish(fleet.removeAccount(profileId), state.value.statusText, pendingLogin)

    fun refreshCountdown(): FleetUiState =
        publish(fleet.currentSnapshot(), state.value.statusText, pendingLogin)

    private fun publish(
        snapshot: MobileFleetSnapshot,
        status: String,
        pending: PendingLogin? = pendingLogin,
        isRefreshAllEnabled: Boolean = true,
    ): FleetUiState {
        val next = FleetUiState(
            accounts = snapshot.accounts.map(formatter::account),
            statusText = snapshot.storageError ?: status,
            pendingLogin = pending?.toUiState(),
            isRefreshAllEnabled = isRefreshAllEnabled,
        )
        state.value = next
        return next
    }

    private fun PendingLogin.toUiState(): PendingLoginUiState = PendingLoginUiState(
        profileId = profileId,
        verificationUrl = authorization.verificationUrl,
        shareText = authorization.linkShare().text,
        userCode = authorization.userCode,
        launchMode = launchMode,
        canComplete = !loginPolling && manualConfirmationEnabled,
        isPolling = loginPolling,
    )

    private data class PendingLogin(
        val profileId: String,
        val authorization: DeviceCodeAuthorization,
        val launchMode: LoginLaunchMode,
    )
}

data class FleetUiState(
    val accounts: List<AccountUiState> = emptyList(),
    val statusText: String = "",
    val pendingLogin: PendingLoginUiState? = null,
    val isRefreshAllEnabled: Boolean = true,
)

data class AccountUiState(
    val profileId: String,
    val displayName: String,
    val authText: String,
    val fiveHour: QuotaUiState,
    val weekly: QuotaUiState,
    val resetCreditCountText: String,
    val resetCreditExpiryText: String,
    val lastUpdatedText: String,
    val errorText: String?,
    val requiresReauthentication: Boolean,
)

data class QuotaUiState(
    val title: String,
    val usedText: String,
    val remainingText: String,
    val remainingPercent: Int?,
    val resetText: String,
    val detailText: String,
)

data class PendingLoginUiState(
    val profileId: String,
    val verificationUrl: String,
    val shareText: String,
    val userCode: String,
    val launchMode: LoginLaunchMode,
    val canComplete: Boolean,
    val isPolling: Boolean,
) {
    val warningText: String
        get() = if (launchMode == LoginLaunchMode.LinkShare) {
            "보안: 공유되는 내용에는 링크만 있습니다. 이 코드는 누구에게도 보내지 말고, 링크를 연 브라우저에 직접 입력하세요."
        } else {
            "보안: 이 일회용 코드는 이 기기에만 표시됩니다."
        }
}

enum class LoginLaunchMode {
    ThisDevice,
    LinkShare,
}

/** All display labels and countdown text stay outside the Fleet coordinator. */
private class FleetPresentationFormatter {
    private val dateFormatter = DateTimeFormatter.ofPattern("MM/dd HH:mm:ss")
        .withZone(ZoneId.systemDefault())

    fun account(account: MobileFleetAccount): AccountUiState = AccountUiState(
        profileId = account.profileId,
        displayName = account.displayName,
        authText = formatAuthState(account),
        fiveHour = formatWindow("5시간 한도", account.snapshot?.fiveHour, account.isStale),
        weekly = formatWindow("7일 한도", account.snapshot?.weekly, account.isStale),
        resetCreditCountText = formatCreditCount(account.snapshot?.resetCredits, account.isStale),
        resetCreditExpiryText = formatNearestCreditExpiry(account.snapshot?.resetCredits, account.isStale),
        lastUpdatedText = formatLastUpdated(account),
        errorText = account.error?.safeMessage,
        requiresReauthentication = account.authState == MobileFleetAuthState.AuthenticationRequired ||
            account.authState == MobileFleetAuthState.LoginRequired,
    )

    private fun formatAuthState(account: MobileFleetAccount): String =
        authStateLabel(account.authState) + if (account.isStale) " · 마지막 snapshot" else ""

    private fun authStateLabel(state: MobileFleetAuthState): String = when (state) {
        MobileFleetAuthState.LoginRequired -> "로그인 필요"
        MobileFleetAuthState.Connecting -> "로그인 확인 중"
        MobileFleetAuthState.Connected -> "정상 연결"
        MobileFleetAuthState.Refreshing -> "인증 갱신 중"
        MobileFleetAuthState.AuthenticationRequired -> "재로그인 필요"
        MobileFleetAuthState.Offline -> "네트워크 확인 필요"
        MobileFleetAuthState.ApiFailure -> "응답 해석 실패"
        MobileFleetAuthState.StorageFailure -> "보안 저장소 오류"
    }

    private fun formatCreditCount(
        credits: com.yeonsik.chatgptcontroller.fleet.FleetResetCredits?,
        stale: Boolean,
    ): String {
        val count = credits?.availableCount
        if (count == null) return if (stale) "마지막 확인 개수 —" else "남은 개수 —"
        return if (stale) "마지막 확인 ${count}개" else "남은 ${count}개"
    }

    private fun formatNearestCreditExpiry(
        credits: com.yeonsik.chatgptcontroller.fleet.FleetResetCredits?,
        stale: Boolean,
    ): String {
        val expiry = credits?.credits
            ?.mapNotNull { credit -> credit.expiresAt?.let(::parseTimestamp) }
            ?.minOrNull()
            ?: return "만료 시각 없음"
        val prefix = if (stale) "이전 만료" else "가까운 만료"
        return "$prefix ${formatTimestamp(expiry)}"
    }

    private fun formatWindow(
        label: String,
        window: FleetQuotaWindow?,
        stale: Boolean,
    ): QuotaUiState {
        val usedValue = window?.usedPercent
        val remainingValue = window?.remainingPercent
        val observedPrefix = if (stale) "마지막 확인 " else ""
        val used = usedValue?.let(::formatPercent) ?: "—"
        val remaining = remainingValue?.let(::formatPercent) ?: "—"
        val reset = formatCardReset(window, stale)
        return QuotaUiState(
            title = label,
            usedText = used,
            remainingText = "${observedPrefix}잔여 $remaining",
            remainingPercent = remainingValue?.roundToInt()?.coerceIn(0, 100),
            resetText = reset,
            detailText = "${observedPrefix}사용률 $used  ·  ${observedPrefix}잔여율 $remaining\n$reset",
        )
    }

    private fun formatCardReset(window: FleetQuotaWindow?, stale: Boolean): String {
        if (window == null) return "리셋 —"
        if (window.resetTimingState == QuotaResetTimingState.NotStartedUnknown) {
            return "리셋 미확정"
        }
        val resetAt = window.resetsAtUnixSeconds ?: return "리셋 시각 없음"
        if (stale) {
            return if (resetAt <= currentUnixSeconds()) {
                "예정 시각 경과 · 현재 미확인"
            } else {
                "이전 예정 ${formatTimestamp(resetAt)}"
            }
        }
        return "리셋 ${formatTimestamp(resetAt)}"
    }

    private fun formatLastUpdated(account: MobileFleetAccount): String {
        val query = account.lastSuccessfulQueryAtUnixSeconds?.let(::formatTimestamp) ?: "없음"
        val refresh = account.lastSuccessfulRefreshAtUnixSeconds?.let(::formatTimestamp) ?: "없음"
        return "마지막 조회 $query · 마지막 인증 갱신 $refresh"
    }

    private fun formatTimestamp(value: Instant): String = dateFormatter.format(value)

    private fun formatTimestamp(unixSeconds: Long): String =
        formatTimestamp(Instant.ofEpochSecond(unixSeconds))

    private fun parseTimestamp(raw: String): Instant? =
        runCatching { Instant.parse(raw) }.getOrElse {
            runCatching { OffsetDateTime.parse(raw).toInstant() }.getOrNull()
        }

    private fun formatCountdown(target: Long): String {
        val seconds = target - currentUnixSeconds()
        if (seconds <= 0) return "이미 지남"
        val days = seconds / 86_400
        val hours = (seconds % 86_400) / 3_600
        val minutes = (seconds % 3_600) / 60
        val remainingSeconds = seconds % 60
        return when {
            days > 0 -> "${days}일 ${hours}시간 후"
            hours > 0 -> "${hours}시간 ${minutes}분 후"
            minutes > 0 -> "${minutes}분 ${remainingSeconds}초 후"
            else -> "${remainingSeconds}초 후"
        }
    }

    private fun formatPercent(value: Double): String =
        DecimalFormat("0.#", DecimalFormatSymbols(Locale.US)).format(value) + "%"
}
