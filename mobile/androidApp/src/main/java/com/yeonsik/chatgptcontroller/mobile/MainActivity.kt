package com.yeonsik.chatgptcontroller.mobile

import android.app.Activity
import android.app.AlertDialog
import android.content.Intent
import android.graphics.Color
import android.graphics.drawable.GradientDrawable
import android.os.Build
import android.os.Bundle
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.view.WindowInsets
import android.view.WindowManager
import android.widget.Button
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import com.yeonsik.chatgptcontroller.fleet.AndroidBrowserLauncher
import com.yeonsik.chatgptcontroller.fleet.DeviceCodeAuthorization
import com.yeonsik.chatgptcontroller.fleet.DeviceCodeLinkShare
import com.yeonsik.chatgptcontroller.fleet.FleetQuotaSnapshot
import com.yeonsik.chatgptcontroller.fleet.FleetQuotaWindow
import com.yeonsik.chatgptcontroller.fleet.MobileFleetAccount
import com.yeonsik.chatgptcontroller.fleet.MobileFleetAuthState
import com.yeonsik.chatgptcontroller.fleet.MobileFleetCoordinator
import com.yeonsik.chatgptcontroller.fleet.MobileFleetError
import com.yeonsik.chatgptcontroller.fleet.MobileFleetSnapshot
import com.yeonsik.chatgptcontroller.fleet.QuotaResetTimingState
import com.yeonsik.chatgptcontroller.fleet.currentUnixSeconds
import com.yeonsik.chatgptcontroller.fleet.platformCredentialStore
import java.time.Instant
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

/** Production mobile Account Fleet dashboard. Credential values never enter the UI. */
class MainActivity : Activity() {
    private val screenScope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private lateinit var fleet: MobileFleetCoordinator
    private var statusText: TextView? = null
    private var accountsContainer: LinearLayout? = null
    private var loginPanel: LinearLayout? = null
    private var loginUrlText: TextView? = null
    private var loginCodeText: TextView? = null
    private var loginWarningText: TextView? = null
    private var approveButton: Button? = null
    private var cancelLoginButton: Button? = null
    private var refreshAllButton: Button? = null
    private var pendingProfileId: String? = null
    private var pendingAuthorization: DeviceCodeAuthorization? = null
    private var pendingLaunchMode: LoginLaunchMode? = null
    private var browserOpened = false
    private var loginPolling = false
    private var loginJob: Job? = null
    private var tickerJob: Job? = null

    private enum class LoginLaunchMode {
        ThisDevice,
        LinkShare,
    }

    private val dateFormatter = DateTimeFormatter.ofPattern("MM/dd HH:mm:ss")
        .withZone(ZoneId.systemDefault())

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        fleet = MobileFleetCoordinator(
            credentialStore = platformCredentialStore(applicationContext),
        )
        FleetRefreshJobService.schedule(applicationContext)
        setContentView(buildContent())
        screenScope.launch {
            val restored = fleet.restoreAndQuery()
            render(restored)
            statusText?.text = if (restored.accounts.isEmpty()) {
                "계정을 추가하면 PC 없이 직접 조회합니다."
            } else {
                "계정 복원 및 Account Fleet 조회 완료"
            }
        }
    }

    private fun buildContent(): View {
        val root = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(24, 24, 24, 24)
        }
        root.addView(TextView(this).apply {
            text = "Account Fleet"
            textSize = 26f
            setTextColor(Color.rgb(28, 28, 30))
        }, matchParentWrapContent())
        root.addView(TextView(this).apply {
            text = "모바일이 독립 OAuth session으로 ChatGPT/Codex 한도를 직접 조회합니다."
            setPadding(0, 8, 0, 16)
        }, matchParentWrapContent())

        val actions = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
        }
        actions.addView(Button(this).apply {
            text = "+ 계정 추가"
            setOnClickListener { showAddAccountDialog() }
        }, weightedButtonParams())
        refreshAllButton = Button(this).apply {
            text = "전체 새로고침"
            setOnClickListener { refreshAll() }
        }
        actions.addView(refreshAllButton, weightedButtonParams())
        root.addView(actions, matchParentWrapContent())

        loginPanel = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            visibility = View.GONE
            setPadding(0, 16, 0, 12)
            background = roundedBackground(Color.rgb(245, 247, 250))
        }
        loginUrlText = TextView(this).apply { setPadding(16, 12, 16, 4) }
        loginCodeText = TextView(this).apply {
            textSize = 18f
            setPadding(16, 4, 16, 4)
        }
        loginWarningText = TextView(this).apply {
            setTextColor(Color.rgb(156, 54, 54))
            setPadding(16, 4, 16, 4)
        }
        approveButton = Button(this).apply {
            text = "연결 확인"
            isEnabled = false
            setOnClickListener { completePendingLogin() }
        }
        cancelLoginButton = Button(this).apply {
            text = "인증 취소"
            setOnClickListener { cancelPendingLogin() }
        }
        val loginActions = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL }
        loginActions.addView(approveButton, weightedButtonParams())
        loginActions.addView(cancelLoginButton, weightedButtonParams())
        loginPanel?.addView(loginUrlText, matchParentWrapContent())
        loginPanel?.addView(loginCodeText, matchParentWrapContent())
        loginPanel?.addView(loginWarningText, matchParentWrapContent())
        loginPanel?.addView(loginActions, matchParentWrapContent())
        root.addView(loginPanel, matchParentWrapContent())

        accountsContainer = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(0, 16, 0, 8)
        }
        root.addView(accountsContainer, matchParentWrapContent())

        statusText = TextView(this).apply {
            setPadding(0, 16, 0, 8)
            setTextColor(Color.DKGRAY)
        }
        root.addView(statusText, matchParentWrapContent())

        val scroll = ScrollView(this).apply { addView(root) }
        applySystemBarInsets(scroll)
        return scroll
    }

    @Suppress("DEPRECATION")
    private fun applySystemBarInsets(view: View) {
        val initialLeft = view.paddingLeft
        val initialTop = view.paddingTop
        val initialRight = view.paddingRight
        val initialBottom = view.paddingBottom
        view.setOnApplyWindowInsetsListener { target, insets ->
            val bars = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
                insets.getInsets(
                    WindowInsets.Type.systemBars() or WindowInsets.Type.displayCutout(),
                )
            } else {
                null
            }
            target.setPadding(
                initialLeft + (bars?.left ?: insets.systemWindowInsetLeft),
                initialTop + (bars?.top ?: insets.systemWindowInsetTop),
                initialRight + (bars?.right ?: insets.systemWindowInsetRight),
                initialBottom + (bars?.bottom ?: insets.systemWindowInsetBottom),
            )
            insets
        }
        view.requestApplyInsets()
    }

    private fun showAddAccountDialog() {
        val input = EditText(this).apply {
            hint = "예: 업무 계정"
            setSingleLine(true)
        }
        AlertDialog.Builder(this)
            .setTitle("계정 추가")
            .setMessage("표시 이름만 입력합니다. 인증 정보는 앱의 보안 저장소에만 저장됩니다.")
            .setView(input)
            .setNegativeButton("취소", null)
            .setPositiveButton("다음", null)
            .create()
            .also { dialog ->
                dialog.setOnShowListener {
                    dialog.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener {
                        val name = input.text.toString().trim()
                        dialog.dismiss()
                        showLoginMethodDialog(name, null)
                    }
                }
                dialog.show()
            }
    }

    private fun showLoginMethodDialog(displayName: String, existingProfileId: String?) {
        AlertDialog.Builder(this)
            .setTitle("ChatGPT 계정 연결")
            .setMessage(
                "이 기기에서 로그인하거나, 원하는 ChatGPT 계정이 로그인된 브라우저에서 " +
                    "검증 링크를 여세요. 링크 공유에는 일회용 코드가 포함되지 않습니다.",
            )
            .setPositiveButton("이 기기에서 로그인") { _, _ ->
                beginLogin(displayName, existingProfileId, LoginLaunchMode.ThisDevice)
            }
            .setNeutralButton("링크 공유") { _, _ ->
                beginLogin(displayName, existingProfileId, LoginLaunchMode.LinkShare)
            }
            .setNegativeButton("취소", null)
            .show()
    }

    private fun beginLogin(
        displayName: String,
        existingProfileId: String?,
        launchMode: LoginLaunchMode,
    ) {
        statusText?.text = "기기 코드 인증을 준비하는 중..."
        screenScope.launch {
            val started = fleet.beginAccountLogin(displayName, existingProfileId)
            val authorization = started.authorization
            val profileId = started.profileId
            if (!started.succeeded || authorization == null || profileId == null) {
                statusText?.text = "로그인 실패: ${started.failure?.safeMessage ?: "인증을 시작할 수 없습니다."}"
                render(fleet.currentSnapshot())
                return@launch
            }
            pendingProfileId = profileId
            pendingAuthorization = authorization
            pendingLaunchMode = launchMode
            showPendingLogin(authorization, launchMode)
            when (launchMode) {
                LoginLaunchMode.ThisDevice -> {
                    val opened = AndroidBrowserLauncher(this@MainActivity)
                        .open(authorization.verificationUrl)
                    browserOpened = opened
                    approveButton?.isEnabled = !opened
                    statusText?.text = if (opened) {
                        "브라우저에서 승인한 뒤 이 앱으로 돌아오면 자동으로 확인합니다."
                    } else {
                        "URL을 열어 승인한 뒤 연결 확인을 누르세요."
                    }
                }
                LoginLaunchMode.LinkShare -> {
                    browserOpened = false
                    approveButton?.isEnabled = true
                    shareVerificationLink(authorization.linkShare())
                    statusText?.text =
                        "공유한 링크를 원하는 계정의 브라우저에서 열고, 이 화면의 코드를 직접 입력한 뒤 연결 확인을 누르세요."
                }
            }
        }
    }

    private fun showPendingLogin(
        authorization: DeviceCodeAuthorization,
        launchMode: LoginLaunchMode,
    ) {
        loginUrlText?.text = "Verification URL: ${authorization.verificationUrl}"
        loginCodeText?.text = "One-time code: ${authorization.userCode}"
        loginWarningText?.text = if (launchMode == LoginLaunchMode.LinkShare) {
            "보안: 공유되는 내용에는 링크만 있습니다. 이 코드는 누구에게도 보내지 말고, 링크를 연 브라우저에 직접 입력하세요."
        } else {
            "보안: 이 일회용 코드는 이 기기에만 표시됩니다."
        }
        loginPanel?.visibility = View.VISIBLE
        window.setFlags(
            WindowManager.LayoutParams.FLAG_SECURE,
            WindowManager.LayoutParams.FLAG_SECURE,
        )
    }

    private fun shareVerificationLink(linkShare: DeviceCodeLinkShare) {
        try {
            startActivity(
                Intent.createChooser(
                    Intent(Intent.ACTION_SEND).apply {
                        type = "text/plain"
                        putExtra(Intent.EXTRA_TEXT, linkShare.text)
                    },
                    "검증 링크 공유",
                ),
            )
        } catch (_: Exception) {
            statusText?.text = "공유 창을 열 수 없습니다. 표시된 Verification URL을 직접 여세요."
        }
    }

    private fun clearPendingLoginUi() {
        pendingProfileId = null
        pendingAuthorization = null
        pendingLaunchMode = null
        browserOpened = false
        loginPanel?.visibility = View.GONE
        window.clearFlags(WindowManager.LayoutParams.FLAG_SECURE)
    }

    private fun cancelPendingLogin() {
        val profileId = pendingProfileId ?: return
        if (loginPolling) return
        approveButton?.isEnabled = false
        cancelLoginButton?.isEnabled = false
        statusText?.text = "인증을 취소하는 중..."
        screenScope.launch {
            val snapshot = fleet.cancelAccountLogin(profileId)
            render(snapshot)
            clearPendingLoginUi()
            statusText?.text = "인증을 취소했습니다. 일회용 코드는 저장되지 않았습니다."
            cancelLoginButton?.isEnabled = true
        }
    }

    private fun completePendingLogin() {
        val profileId = pendingProfileId ?: return
        val authorization = pendingAuthorization ?: return
        if (loginPolling) return

        loginPolling = true
        approveButton?.isEnabled = false
        cancelLoginButton?.isEnabled = false
        statusText?.text = "승인 상태를 확인하는 중..."
        loginJob = screenScope.launch {
            try {
                val snapshot = fleet.completeAccountLogin(profileId, authorization)
                val account = snapshot.accounts.firstOrNull { it.profileId == profileId }
                render(snapshot)
                statusText?.text = if (account?.authState == MobileFleetAuthState.Connected) {
                    "로그인 및 Account Fleet 조회 완료"
                } else {
                    "로그인 실패: ${account?.error?.safeMessage ?: "인증 결과를 확인할 수 없습니다."}"
                }
                clearPendingLoginUi()
            } catch (cancellation: CancellationException) {
                throw cancellation
            } finally {
                loginPolling = false
                loginJob = null
                approveButton?.isEnabled = pendingAuthorization != null
                cancelLoginButton?.isEnabled = pendingAuthorization != null
            }
        }
    }

    private fun refreshAll() {
        refreshAllButton?.isEnabled = false
        statusText?.text = "전체 계정을 새로고침하는 중..."
        screenScope.launch {
            val snapshot = fleet.refreshAll()
            render(snapshot)
            statusText?.text = "전체 계정 새로고침 완료"
            refreshAllButton?.isEnabled = true
        }
    }

    private fun refreshAccount(profileId: String) {
        statusText?.text = "계정 새로고침 중..."
        screenScope.launch {
            render(fleet.refreshAccount(profileId))
            statusText?.text = "계정 새로고침 완료"
        }
    }

    private fun queryAccount(profileId: String) {
        statusText?.text = "Account Fleet 조회 중..."
        screenScope.launch { render(fleet.queryAccount(profileId)) }
    }

    private fun renameAccount(account: MobileFleetAccount) {
        val input = EditText(this).apply {
            setSingleLine(true)
            setText(account.displayName)
        }
        AlertDialog.Builder(this)
            .setTitle("표시 이름 변경")
            .setView(input)
            .setNegativeButton("취소", null)
            .setPositiveButton("저장") { _, _ ->
                screenScope.launch { renderAfterRename(account.profileId, input.text.toString()) }
            }
            .show()
    }

    private suspend fun renderAfterRename(profileId: String, name: String) {
        if (fleet.renameAccount(profileId, name)) {
            statusText?.text = "표시 이름을 변경했습니다."
        } else {
            statusText?.text = "표시 이름은 1~80자로 입력해야 합니다."
        }
        render(fleet.currentSnapshot())
    }

    private fun logoutAccount(account: MobileFleetAccount) {
        AlertDialog.Builder(this)
            .setTitle("로그아웃")
            .setMessage("이 계정의 모바일 credential을 보안 저장소에서 제거합니다.")
            .setNegativeButton("취소", null)
            .setPositiveButton("로그아웃") { _, _ ->
                screenScope.launch { render(fleet.logoutAccount(account.profileId)) }
            }
            .show()
    }

    private fun removeAccount(account: MobileFleetAccount) {
        AlertDialog.Builder(this)
            .setTitle("계정 제거")
            .setMessage("이 계정과 모바일 credential을 완전히 제거합니다.")
            .setNegativeButton("취소", null)
            .setPositiveButton("제거") { _, _ ->
                screenScope.launch { render(fleet.removeAccount(account.profileId)) }
            }
            .show()
    }

    private fun render(snapshot: MobileFleetSnapshot) {
        val container = accountsContainer ?: return
        container.removeAllViews()
        if (snapshot.accounts.isEmpty()) {
            container.addView(TextView(this).apply {
                text = "등록된 계정이 없습니다. + 계정 추가를 눌러 시작하세요."
                setPadding(0, 12, 0, 12)
            }, matchParentWrapContent())
        } else {
            snapshot.accounts.forEach { account ->
                container.addView(buildAccountCard(account), matchParentWrapContent())
            }
        }
        snapshot.storageError?.let { statusText?.text = it }
    }

    private fun buildAccountCard(account: MobileFleetAccount): View {
        val card = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(16, 14, 16, 14)
            background = roundedBackground(Color.rgb(248, 249, 251))
        }
        card.addView(TextView(this).apply {
            text = account.displayName
            textSize = 19f
            setTextColor(Color.rgb(28, 28, 30))
        }, matchParentWrapContent())
        card.addView(TextView(this).apply {
            text = formatAuthState(account)
            setPadding(0, 4, 0, 10)
        }, matchParentWrapContent())
        card.addView(TextView(this).apply {
            text = formatQuota(account.snapshot, account.isStale)
            setTextIsSelectable(false)
        }, matchParentWrapContent())
        card.addView(TextView(this).apply {
            text = formatLastUpdated(account)
            setPadding(0, 8, 0, 8)
            setTextColor(Color.DKGRAY)
        }, matchParentWrapContent())
        account.error?.let { error ->
            card.addView(TextView(this).apply {
                text = "상태: ${error.safeMessage}"
                setTextColor(Color.rgb(156, 54, 54))
                setPadding(0, 0, 0, 8)
            }, matchParentWrapContent())
        }

        val firstRow = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL }
        firstRow.addView(Button(this).apply {
            text = "새로고침"
            setOnClickListener { refreshAccount(account.profileId) }
        }, weightedButtonParams())
        firstRow.addView(Button(this).apply {
            text = "이름 변경"
            setOnClickListener { renameAccount(account) }
        }, weightedButtonParams())
        card.addView(firstRow, matchParentWrapContent())

        val secondRow = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL }
        secondRow.addView(Button(this).apply {
            text = if (account.authState == MobileFleetAuthState.AuthenticationRequired ||
                account.authState == MobileFleetAuthState.LoginRequired) {
                "다시 로그인"
            } else {
                "로그아웃"
            }
            setOnClickListener {
                if (account.authState == MobileFleetAuthState.AuthenticationRequired ||
                    account.authState == MobileFleetAuthState.LoginRequired) {
                    showLoginMethodDialog(account.displayName, account.profileId)
                } else {
                    logoutAccount(account)
                }
            }
        }, weightedButtonParams())
        secondRow.addView(Button(this).apply {
            text = "계정 제거"
            setOnClickListener { removeAccount(account) }
        }, weightedButtonParams())
        card.addView(secondRow, matchParentWrapContent())
        return card
    }

    private fun formatAuthState(account: MobileFleetAccount): String = when {
        account.isStale -> "${authStateLabel(account.authState)} · 마지막 snapshot"
        else -> authStateLabel(account.authState)
    }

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

    private fun formatQuota(snapshot: FleetQuotaSnapshot?, stale: Boolean): String {
        if (snapshot == null) return "5시간: 정보 없음\n주간: 정보 없음\nreset credit: 정보 없음"
        val suffix = if (stale) " (마지막 확인)" else ""
        val creditCount = snapshot.resetCredits?.availableCount?.toString() ?: "정보 없음"
        val creditExpiry = snapshot.resetCredits?.credits
            ?.firstNotNullOfOrNull { it.expiresAt }
            ?.let { " · 가까운 만료 $it" }
            ?: ""
        return formatWindow("5시간", snapshot.fiveHour, suffix) + "\n" +
            formatWindow("주간", snapshot.weekly, suffix) + "\n" +
            "reset credit: $creditCount$creditExpiry"
    }

    private fun formatWindow(
        label: String,
        window: FleetQuotaWindow?,
        suffix: String,
    ): String {
        if (window == null) return "$label: 정보 없음$suffix"
        val used = window.usedPercent?.let(::formatPercent) ?: "정보 없음"
        val remaining = window.remainingPercent?.let(::formatPercent) ?: "정보 없음"
        val resetAt = window.resetsAtUnixSeconds
        val reset = when {
            window.resetTimingState == QuotaResetTimingState.NotStartedUnknown ->
                "reset 미확정"
            resetAt == null ->
                "reset 시각 없음"
            else -> {
                val countdown = formatCountdown(resetAt)
                "reset $countdown"
            }
        }
        return "$label: 잔여 $remaining · 사용 $used · $reset$suffix"
    }

    private fun formatLastUpdated(account: MobileFleetAccount): String {
        val query = account.lastSuccessfulQueryAtUnixSeconds?.let(::formatTimestamp)
            ?: "없음"
        val refresh = account.lastSuccessfulRefreshAtUnixSeconds?.let(::formatTimestamp)
            ?: "없음"
        return "마지막 조회 $query · 마지막 인증 갱신 $refresh"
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

    private fun formatTimestamp(unixSeconds: Long): String =
        dateFormatter.format(Instant.ofEpochSecond(unixSeconds))

    private fun formatPercent(value: Double): String =
        "${"%.1f".format(java.util.Locale.US, value)}%"

    override fun onResume() {
        super.onResume()
        startTicker()
        if (pendingAuthorization != null && pendingProfileId != null &&
            pendingLaunchMode == LoginLaunchMode.ThisDevice && browserOpened && !loginPolling) {
            completePendingLogin()
        }
    }

    override fun onPause() {
        if (loginPolling) {
            loginJob?.cancel()
            loginJob = null
            loginPolling = false
        }
        stopTicker()
        super.onPause()
    }

    private fun startTicker() {
        if (tickerJob?.isActive == true) return
        tickerJob = screenScope.launch {
            while (true) {
                delay(1_000)
                render(fleet.currentSnapshot())
            }
        }
    }

    private fun stopTicker() {
        tickerJob?.cancel()
        tickerJob = null
    }

    private fun roundedBackground(color: Int): GradientDrawable =
        GradientDrawable().apply {
            setColor(color)
            cornerRadius = 18f
        }

    private fun matchParentWrapContent(): ViewGroup.LayoutParams =
        ViewGroup.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT,
            ViewGroup.LayoutParams.WRAP_CONTENT,
        )

    private fun weightedButtonParams(): LinearLayout.LayoutParams =
        LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f).apply {
            setMargins(0, 0, 8, 0)
        }

    override fun onDestroy() {
        clearPendingLoginUi()
        loginJob?.cancel()
        tickerJob?.cancel()
        screenScope.cancel()
        statusText = null
        accountsContainer = null
        loginPanel = null
        loginUrlText = null
        loginCodeText = null
        loginWarningText = null
        approveButton = null
        cancelLoginButton = null
        refreshAllButton = null
        super.onDestroy()
    }
}