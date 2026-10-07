package com.yeonsik.chatgptcontroller.mobile

import android.Manifest
import android.app.Activity
import android.app.AlertDialog
import android.content.Intent
import android.content.Context
import android.content.pm.PackageManager
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.RectF
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.os.Build
import android.os.Bundle
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.view.View.MeasureSpec
import android.view.WindowInsets
import android.view.WindowManager
import android.widget.Button
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import com.yeonsik.chatgptcontroller.fleet.AndroidBrowserLauncher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlin.math.max
import kotlin.math.roundToInt

/** Android lifecycle, platform actions, and view binding for the Fleet screen. */
class MainActivity : Activity() {
    private val screenScope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private lateinit var viewModel: FleetViewModel
    private var statusText: TextView? = null
    private var accountsContainer: LinearLayout? = null
    private var loginPanel: LinearLayout? = null
    private var loginUrlText: TextView? = null
    private var loginCodeText: TextView? = null
    private var loginWarningText: TextView? = null
    private var approveButton: Button? = null
    private var cancelLoginButton: Button? = null
    private var refreshAllButton: Button? = null
    private var browserOpened = false
    private var loginJob: Job? = null
    private var tickerJob: Job? = null

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        LauncherIconManager.applySystemTheme(this)
        viewModel = FleetViewModel.create(applicationContext)
        FleetRefreshJobService.schedule(applicationContext)
        setContentView(buildContent())
        screenScope.launch {
            val state = viewModel.restoreAndQuery()
            render(state)
            requestNotificationPermissionIfNeeded(state)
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

        return ScrollView(this).apply {
            addView(root)
            applySystemBarInsets(this)
        }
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
            } else null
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
        screenScope.launch {
            render(viewModel.beginAccountLogin(displayName, existingProfileId, launchMode))
            val pending = viewModel.uiState.value.pendingLogin ?: return@launch
            when (launchMode) {
                LoginLaunchMode.ThisDevice -> {
                    browserOpened = AndroidBrowserLauncher(this@MainActivity)
                        .open(pending.verificationUrl)
                    render(viewModel.onBrowserLaunchResult(browserOpened))
                }
                LoginLaunchMode.LinkShare -> {
                    browserOpened = false
                    render(viewModel.onVerificationLinkShareResult(
                        shareVerificationLink(pending.shareText),
                    ))
                }
            }
        }
    }

    private fun shareVerificationLink(text: String): Boolean = try {
        startActivity(
            Intent.createChooser(
                Intent(Intent.ACTION_SEND).apply {
                    type = "text/plain"
                    putExtra(Intent.EXTRA_TEXT, text)
                },
                "검증 링크 공유",
            ),
        )
        true
    } catch (_: Exception) {
        false
    }

    private fun cancelPendingLogin() {
        screenScope.launch { render(viewModel.cancelPendingLogin()) }
    }

    private fun completePendingLogin() {
        if (loginJob?.isActive == true) return
        loginJob = screenScope.launch {
            try {
                val state = viewModel.completePendingLogin()
                render(state)
                requestNotificationPermissionIfNeeded(state)
            } finally {
                loginJob = null
            }
        }
    }

    private fun requestNotificationPermissionIfNeeded(state: FleetUiState) {
        if (state.accounts.isEmpty() || Build.VERSION.SDK_INT < Build.VERSION_CODES.TIRAMISU) return
        if (checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) ==
            PackageManager.PERMISSION_GRANTED) {
            return
        }
        requestPermissions(
            arrayOf(Manifest.permission.POST_NOTIFICATIONS),
            NOTIFICATION_PERMISSION_REQUEST_CODE,
        )
    }

    private fun refreshAll() {
        render(viewModel.startRefreshAll())
        screenScope.launch { render(viewModel.refreshAll()) }
    }

    private fun refreshAccount(profileId: String) {
        screenScope.launch { render(viewModel.refreshAccount(profileId)) }
    }

    private fun renameAccount(account: AccountUiState) {
        val input = EditText(this).apply {
            setSingleLine(true)
            setText(account.displayName)
        }
        AlertDialog.Builder(this)
            .setTitle("표시 이름 변경")
            .setView(input)
            .setNegativeButton("취소", null)
            .setPositiveButton("저장") { _, _ ->
                screenScope.launch {
                    render(viewModel.renameAccount(account.profileId, input.text.toString()))
                }
            }
            .show()
    }

    private fun logoutAccount(account: AccountUiState) {
        AlertDialog.Builder(this)
            .setTitle("로그아웃")
            .setMessage("이 계정의 모바일 credential을 보안 저장소에서 제거합니다.")
            .setNegativeButton("취소", null)
            .setPositiveButton("로그아웃") { _, _ ->
                screenScope.launch { render(viewModel.logoutAccount(account.profileId)) }
            }
            .show()
    }

    private fun removeAccount(account: AccountUiState) {
        AlertDialog.Builder(this)
            .setTitle("계정 제거")
            .setMessage("이 계정과 모바일 credential을 완전히 제거합니다.")
            .setNegativeButton("취소", null)
            .setPositiveButton("제거") { _, _ ->
                screenScope.launch { render(viewModel.removeAccount(account.profileId)) }
            }
            .show()
    }

    private fun render(state: FleetUiState) {
        renderLogin(state.pendingLogin)
        refreshAllButton?.isEnabled = state.isRefreshAllEnabled
        statusText?.text = state.statusText
        val container = accountsContainer ?: return
        container.removeAllViews()
        if (state.accounts.isEmpty()) {
            container.addView(TextView(this).apply {
                text = "등록된 계정이 없습니다. + 계정 추가를 눌러 시작하세요."
                setPadding(0, 12, 0, 12)
            }, matchParentWrapContent())
        } else {
            state.accounts.chunked(2).forEachIndexed { rowIndex, rowAccounts ->
                val row = LinearLayout(this).apply {
                    orientation = LinearLayout.HORIZONTAL
                }
                rowAccounts.forEachIndexed { columnIndex, account ->
                    val accountIndex = rowIndex * 2 + columnIndex
                    row.addView(buildAccountCard(account, accountIndex), twoColumnCardParams())
                }
                if (rowAccounts.size == 1) {
                    val spacer = View(this).apply {
                        visibility = View.INVISIBLE
                        importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_NO
                    }
                    row.addView(spacer, twoColumnCardParams())
                }
                container.addView(row, matchParentWrapContent())
            }
        }
    }

    private fun renderLogin(pending: PendingLoginUiState?) {
        if (pending == null) {
            loginPanel?.visibility = View.GONE
            window.clearFlags(WindowManager.LayoutParams.FLAG_SECURE)
            return
        }
        loginUrlText?.text = "Verification URL: ${pending.verificationUrl}"
        loginCodeText?.text = "One-time code: ${pending.userCode}"
        loginWarningText?.text = pending.warningText
        approveButton?.isEnabled = pending.canComplete
        cancelLoginButton?.isEnabled = !pending.isPolling
        loginPanel?.visibility = View.VISIBLE
        window.setFlags(
            WindowManager.LayoutParams.FLAG_SECURE,
            WindowManager.LayoutParams.FLAG_SECURE,
        )
    }

    private fun buildAccountCard(account: AccountUiState, index: Int): View {
        val card = SquareCardLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(10), dp(8), dp(10), dp(8))
            background = roundedBackground(FleetVisualTokens.cardColor(index), drawBorder = true)
            isClickable = true
            isFocusable = true
            contentDescription = "${account.displayName} 계정 카드. 탭하여 상세 정보와 작업을 엽니다."
            setOnClickListener { showAccountDetails(account) }
        }
        card.addView(TextView(this).apply {
            text = account.displayName
            textSize = 16f
            setTypeface(Typeface.DEFAULT, Typeface.BOLD)
            setTextColor(FleetVisualTokens.textColor)
            maxLines = 1
            ellipsize = android.text.TextUtils.TruncateAt.END
            gravity = Gravity.CENTER_VERTICAL
        }, fixedHeightParams(dp(26)))
        card.addView(TextView(this).apply {
            text = "상태 · ${account.authText}"
            textSize = 12f
            setTextColor(FleetVisualTokens.textColor)
            gravity = Gravity.CENTER_VERTICAL
            maxLines = 1
            ellipsize = android.text.TextUtils.TruncateAt.END
        }, fixedHeightParams(dp(18)))
        card.addView(buildQuotaBlock(account.fiveHour), LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT,
            0,
            1f,
        ))
        card.addView(buildQuotaBlock(account.weekly), LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT,
            0,
            1f,
        ))

        val creditPanel = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(0, dp(4), 0, 0)
        }
        creditPanel.addView(TextView(this).apply {
            text = "Reset Credit · ${account.resetCreditCountText}"
            textSize = 10f
            setTypeface(Typeface.DEFAULT, Typeface.BOLD)
            setTextColor(FleetVisualTokens.textColor)
            gravity = Gravity.CENTER_VERTICAL
            maxLines = 1
            ellipsize = android.text.TextUtils.TruncateAt.END
        }, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f))
        creditPanel.addView(TextView(this).apply {
            text = account.resetCreditExpiryText
            textSize = 9f
            setTextColor(FleetVisualTokens.textColor)
            gravity = Gravity.CENTER_VERTICAL
            maxLines = 1
            ellipsize = android.text.TextUtils.TruncateAt.END
        }, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f))
        card.addView(creditPanel, LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT,
            dp(28),
        ))
        return card
    }

    private fun buildQuotaBlock(quota: QuotaUiState): View {
        val block = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
        }
        val header = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
        }
        header.addView(TextView(this).apply {
            text = quota.title
            textSize = 10f
            setTypeface(Typeface.DEFAULT, Typeface.BOLD)
            setTextColor(FleetVisualTokens.textColor)
            gravity = Gravity.CENTER_VERTICAL
        }, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MATCH_PARENT, 1f))
        header.addView(TextView(this).apply {
            text = quota.remainingText
            textSize = 10f
            setTypeface(Typeface.DEFAULT, Typeface.BOLD)
            setTextColor(FleetVisualTokens.textColor)
            gravity = Gravity.END or Gravity.CENTER_VERTICAL
            maxLines = 1
            ellipsize = android.text.TextUtils.TruncateAt.END
        }, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MATCH_PARENT, 1f))
        block.addView(header, fixedHeightParams(dp(16)))

        block.addView(QuotaProgressView(this).apply {
            value = quota.remainingPercent
            contentDescription = "${quota.title} ${quota.remainingText}"
        }, LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT,
            dp(6),
        ).apply {
            topMargin = dp(1)
            bottomMargin = dp(1)
        })
        block.addView(TextView(this).apply {
            text = quota.resetText
            textSize = 9f
            setTextColor(FleetVisualTokens.textColor)
            gravity = Gravity.CENTER_VERTICAL
            maxLines = 2
            ellipsize = android.text.TextUtils.TruncateAt.END
        }, LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT,
            0,
            1f,
        ))
        return block
    }

    private fun showAccountDetails(account: AccountUiState) {
        val content = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(4), 0, dp(4), 0)
        }
        content.addView(detailText(account.authText))
        content.addView(detailText(account.lastUpdatedText, FleetVisualTokens.secondaryTextColor))
        content.addView(detailText(account.fiveHour.detailText))
        content.addView(detailText(account.weekly.detailText))
        content.addView(detailText(
            "Reset Credit · ${account.resetCreditCountText}\n${account.resetCreditExpiryText}",
        ))
        account.errorText?.let { error ->
            content.addView(detailText("상태: $error", FleetVisualTokens.errorTextColor))
        }

        val firstRow = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL }
        val secondRow = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL }
        val refreshButton = Button(this).apply { text = "새로고침" }
        val renameButton = Button(this).apply { text = "이름 변경" }
        val authButton = Button(this).apply {
            text = if (account.requiresReauthentication) "다시 로그인" else "로그아웃"
        }
        val removeButton = Button(this).apply { text = "계정 제거" }
        firstRow.addView(refreshButton, weightedButtonParams())
        firstRow.addView(renameButton, weightedButtonParams())
        secondRow.addView(authButton, weightedButtonParams())
        secondRow.addView(removeButton, weightedButtonParams())
        content.addView(firstRow, matchParentWrapContent())
        content.addView(secondRow, matchParentWrapContent())

        val scroll = ScrollView(this).apply { addView(content) }
        val dialog = AlertDialog.Builder(this)
            .setTitle(account.displayName)
            .setView(scroll)
            .setNegativeButton("닫기", null)
            .create()
        refreshButton.setOnClickListener {
            dialog.dismiss()
            refreshAccount(account.profileId)
        }
        renameButton.setOnClickListener {
            dialog.dismiss()
            renameAccount(account)
        }
        authButton.setOnClickListener {
            dialog.dismiss()
            if (account.requiresReauthentication) {
                showLoginMethodDialog(account.displayName, account.profileId)
            } else {
                logoutAccount(account)
            }
        }
        removeButton.setOnClickListener {
            dialog.dismiss()
            removeAccount(account)
        }
        dialog.show()
    }

    private fun detailText(text: String, color: Int = FleetVisualTokens.textColor): TextView =
        TextView(this).apply {
            this.text = text
            textSize = 14f
            setTextColor(color)
            setPadding(0, dp(6), 0, dp(6))
        }

    override fun onResume() {
        super.onResume()
        startTicker()
        if (viewModel.shouldCompleteAfterBrowserReturn(browserOpened)) completePendingLogin()
    }

    override fun onPause() {
        loginJob?.cancel()
        loginJob = null
        stopTicker()
        super.onPause()
    }

    private fun startTicker() {
        if (tickerJob?.isActive == true) return
        tickerJob = screenScope.launch {
            while (true) {
                delay(1_000)
                render(viewModel.refreshCountdown())
            }
        }
    }

    private fun stopTicker() {
        tickerJob?.cancel()
        tickerJob = null
    }

    private fun dp(value: Int): Int =
        if (value == 0) 0 else max(1, (value * resources.displayMetrics.density).roundToInt())

    private fun fixedHeightParams(height: Int): LinearLayout.LayoutParams =
        LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, height)

    private fun twoColumnCardParams(): LinearLayout.LayoutParams =
        LinearLayout.LayoutParams(
            0,
            ViewGroup.LayoutParams.WRAP_CONTENT,
            1f,
        ).apply {
            setMargins(dp(4), dp(6), dp(4), dp(6))
        }

    private fun roundedBackground(
        color: Int,
        cornerRadiusDp: Int = 18,
        drawBorder: Boolean = false,
    ): GradientDrawable =
        GradientDrawable().apply {
            setColor(color)
            cornerRadius = dp(cornerRadiusDp).toFloat()
            if (drawBorder) {
                setStroke(dp(1), FleetVisualTokens.borderColor)
            }
        }

    private fun matchParentWrapContent(): ViewGroup.LayoutParams =
        ViewGroup.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT,
            ViewGroup.LayoutParams.WRAP_CONTENT,
        )

    private fun weightedButtonParams(): LinearLayout.LayoutParams =
        LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f).apply {
            setMargins(0, 0, dp(8), 0)
        }

    override fun onDestroy() {
        window.clearFlags(WindowManager.LayoutParams.FLAG_SECURE)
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

    private companion object {
        const val NOTIFICATION_PERMISSION_REQUEST_CODE = 0x464C
    }
}

private object FleetVisualTokens {
    val textColor: Int = Color.rgb(28, 28, 30)
    val secondaryTextColor: Int = Color.rgb(80, 80, 84)
    val errorTextColor: Int = Color.rgb(156, 54, 54)
    val borderColor: Int = Color.argb(65, 28, 28, 30)
    private val cardColors = intArrayOf(
        Color.rgb(255, 205, 210),
        Color.rgb(255, 224, 178),
        Color.rgb(255, 245, 157),
        Color.rgb(200, 230, 201),
        Color.rgb(187, 222, 251),
        Color.rgb(197, 202, 233),
        Color.rgb(225, 190, 231),
    )

    fun cardColor(index: Int): Int = cardColors[Math.floorMod(index, cardColors.size)]
}

private class SquareCardLayout(context: Context) : LinearLayout(context) {
    override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
        val widthMode = MeasureSpec.getMode(widthMeasureSpec)
        val widthSize = MeasureSpec.getSize(widthMeasureSpec)
        val targetSize = when (widthMode) {
            MeasureSpec.EXACTLY -> widthSize
            MeasureSpec.AT_MOST -> widthSize
            else -> suggestedMinimumWidth + paddingLeft + paddingRight
        }.coerceAtLeast(1)
        super.onMeasure(
            MeasureSpec.makeMeasureSpec(targetSize, MeasureSpec.EXACTLY),
            MeasureSpec.makeMeasureSpec(targetSize, MeasureSpec.EXACTLY),
        )
        setMeasuredDimension(targetSize, targetSize)
    }
}

private class QuotaProgressView(context: Context) : View(context) {
    private val trackPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = Color.argb(45, 0, 0, 0)
    }
    private val fillPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = Color.argb(190, 0, 0, 0)
    }
    private val trackBounds = RectF()
    private val fillBounds = RectF()

    var value: Int? = null
        set(nextValue) {
            field = nextValue?.coerceIn(0, 100)
            invalidate()
        }

    override fun onDraw(canvas: Canvas) {
        super.onDraw(canvas)
        if (width <= 0 || height <= 0) return
        val right = width.toFloat()
        val bottom = height.toFloat()
        val radius = bottom / 2f
        trackBounds.set(0f, 0f, right, bottom)
        canvas.drawRoundRect(trackBounds, radius, radius, trackPaint)

        val percent = value ?: return
        if (percent <= 0) return
        val fillWidth = max(1f, right * (percent / 100f))
        fillBounds.set(0f, 0f, fillWidth, bottom)
        canvas.drawRoundRect(fillBounds, radius, radius, fillPaint)
    }
}
