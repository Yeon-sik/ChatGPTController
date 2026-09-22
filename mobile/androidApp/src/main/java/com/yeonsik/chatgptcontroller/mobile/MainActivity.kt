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
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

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
        viewModel = FleetViewModel.create(applicationContext)
        FleetRefreshJobService.schedule(applicationContext)
        setContentView(buildContent())
        screenScope.launch { render(viewModel.restoreAndQuery()) }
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
                render(viewModel.completePendingLogin())
            } finally {
                loginJob = null
            }
        }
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
            state.accounts.forEach { account ->
                container.addView(buildAccountCard(account), matchParentWrapContent())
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

    private fun buildAccountCard(account: AccountUiState): View {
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
            text = account.authText
            setPadding(0, 4, 0, 10)
        }, matchParentWrapContent())
        card.addView(TextView(this).apply {
            text = account.quotaText
            setTextIsSelectable(false)
        }, matchParentWrapContent())
        card.addView(TextView(this).apply {
            text = account.lastUpdatedText
            setPadding(0, 8, 0, 8)
            setTextColor(Color.DKGRAY)
        }, matchParentWrapContent())
        account.errorText?.let { error ->
            card.addView(TextView(this).apply {
                text = "상태: $error"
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
            text = if (account.requiresReauthentication) "다시 로그인" else "로그아웃"
            setOnClickListener {
                if (account.requiresReauthentication) {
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
}
