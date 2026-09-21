package com.yeonsik.chatgptcontroller.mobile

import android.app.Activity
import android.os.Bundle
import android.view.ViewGroup
import android.widget.Button
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import com.yeonsik.chatgptcontroller.fleet.AndroidBrowserLauncher
import com.yeonsik.chatgptcontroller.fleet.DeviceCodeAuthorization
import com.yeonsik.chatgptcontroller.fleet.MobileAuthCoordinator
import com.yeonsik.chatgptcontroller.fleet.MobileAuthFailure
import com.yeonsik.chatgptcontroller.fleet.MobileFleetQueryResult
import com.yeonsik.chatgptcontroller.fleet.FleetQuotaWindow
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.launch

/** M1 debug UI. OAuth tokens stay in the coordinator's memory only. */
class MainActivity : Activity() {
    private val screenScope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private var coordinator: MobileAuthCoordinator? = null
    private var pendingAuthorization: DeviceCodeAuthorization? = null
    private var statusText: TextView? = null
    private var verificationUrlText: TextView? = null
    private var userCodeText: TextView? = null
    private var loginButton: Button? = null
    private var completeLoginButton: Button? = null
    private var queryButton: Button? = null
    private var refreshButton: Button? = null
    private var pollingActive = false

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        if (!BuildConfig.DEBUG) {
            setContentView(TextView(this).apply { text = "M1 debug screen disabled" })
            return
        }

        val coordinator = MobileAuthCoordinator()
        this.coordinator = coordinator
        val status = TextView(this).apply {
            text = "Ready. Sign in with ChatGPT device code."
            setPadding(0, 24, 0, 0)
        }
        val verificationUrl = TextView(this).apply {
            text = "Verification URL: —"
            setPadding(0, 20, 0, 0)
        }
        val userCode = TextView(this).apply {
            text = "One-time code: —"
            textSize = 18f
            setPadding(0, 8, 0, 16)
        }
        val login = Button(this).apply { text = "ChatGPT 계정 로그인" }
        val complete = Button(this).apply {
            text = "승인 완료 - 로그인 마무리"
            isEnabled = false
        }
        val query = Button(this).apply {
            text = "Account Fleet 조회"
            isEnabled = false
        }
        val refresh = Button(this).apply {
            text = "Refresh 후 Account Fleet 조회"
            isEnabled = false
        }

        statusText = status
        verificationUrlText = verificationUrl
        userCodeText = userCode
        loginButton = login
        completeLoginButton = complete
        queryButton = query
        refreshButton = refresh

        login.setOnClickListener { beginLogin() }
        complete.setOnClickListener { completeLogin() }
        query.setOnClickListener { queryFleet() }
        refresh.setOnClickListener { refreshAndQuery() }

        val content = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(32, 32, 32, 32)
            addView(TextView(this@MainActivity).apply {
                text = "Account Fleet M1 Auth Lifecycle"
                textSize = 20f
            }, matchParentWrapContent())
            addView(TextView(this@MainActivity).apply {
                text = "기기 코드 로그인 후 OAuth session은 앱 메모리에서만 유지됩니다."
                setPadding(0, 12, 0, 8)
            }, matchParentWrapContent())
            addView(login, matchParentWrapContent())
            addView(verificationUrl, matchParentWrapContent())
            addView(userCode, matchParentWrapContent())
            addView(complete, matchParentWrapContent())
            addView(query, matchParentWrapContent())
            addView(refresh, matchParentWrapContent())
            addView(status, matchParentWrapContent())
        }
        setContentView(ScrollView(this).apply { addView(content) })
    }

    private fun beginLogin() {
        val coordinator = coordinator ?: return
        loginButton?.isEnabled = false
        completeLoginButton?.isEnabled = false
        queryButton?.isEnabled = false
        refreshButton?.isEnabled = false
        pollingActive = false
        statusText?.text = "Requesting device code..."
        screenScope.launch {
            val started = coordinator.beginDeviceCodeLogin()
            val authorization = started.authorization
            if (!started.succeeded || authorization == null) {
                statusText?.text = formatAuthFailure("Login failed", started.failure)
                loginButton?.isEnabled = true
                return@launch
            }
            pendingAuthorization = authorization
            verificationUrlText?.text = "Verification URL: ${authorization.verificationUrl}"
            userCodeText?.text = "One-time code: ${authorization.userCode}"
            val browserOpened = AndroidBrowserLauncher(this@MainActivity)
                .open(authorization.verificationUrl)
            statusText?.text = if (browserOpened) {
                "Browser opened. Approve the code, then return here; login will continue..."
            } else {
                "Open the verification URL above, then tap 승인 완료."
            }
            completeLoginButton?.isEnabled = true
            if (!browserOpened) {
                return@launch
            }
        }
    }

    private fun completeLogin() {
        val coordinator = coordinator ?: return
        val authorization = pendingAuthorization ?: return
        if (pollingActive) return

        pollingActive = true
        completeLoginButton?.isEnabled = false
        statusText?.text = "Checking authorization..."
        screenScope.launch {
            val completed = coordinator.completeDeviceCodeLogin(authorization)
            pollingActive = false
            if (!completed.succeeded) {
                statusText?.text = formatAuthFailure("Login failed", completed.failure)
                completeLoginButton?.isEnabled = true
                loginButton?.isEnabled = true
                return@launch
            }
            pendingAuthorization = null
            statusText?.text = "Login succeeded. Querying Account Fleet..."
            completeLoginButton?.isEnabled = false
            queryButton?.isEnabled = true
            refreshButton?.isEnabled = true
            queryFleet()
        }
    }

    override fun onResume() {
        super.onResume()
        if (pendingAuthorization != null && !pollingActive) {
            completeLogin()
        }
    }

    private fun queryFleet() {
        val coordinator = coordinator ?: return
        statusText?.text = "Querying Account Fleet..."
        screenScope.launch {
            showQueryResult(coordinator.queryAccountFleet())
        }
    }

    private fun refreshAndQuery() {
        val coordinator = coordinator ?: return
        refreshButton?.isEnabled = false
        statusText?.text = "Refreshing OAuth session..."
        screenScope.launch {
            val refreshed = coordinator.refreshSession()
            if (!refreshed.succeeded) {
                statusText?.text = formatAuthFailure("Refresh failed", refreshed.failure)
                refreshButton?.isEnabled = true
                return@launch
            }
            statusText?.text = "Refresh succeeded. Querying Account Fleet..."
            showQueryResult(coordinator.queryAccountFleet())
            refreshButton?.isEnabled = true
        }
    }

    private fun showQueryResult(result: MobileFleetQueryResult) {
        if (result.succeeded) {
            statusText?.text = formatSnapshot(result)
        } else {
            val authFailure = result.authFailure
            if (authFailure != null) {
                statusText?.text = formatAuthFailure("Auth failed", authFailure)
            } else {
                statusText?.text = "Query failed: ${result.usageFailure?.safeMessage ?: "unknown query error"}"
            }
        }
    }

    private fun formatAuthFailure(prefix: String, failure: MobileAuthFailure?): String {
        if (failure == null) return "$prefix: unknown authentication error"
        return buildString {
            append(prefix)
            append(": ")
            append(failure.safeMessage)
            append(" [endpoint=")
            append(failure.endpoint)
            append(", kind=")
            append(failure.kind)
            failure.statusCode?.let {
                append(", status=")
                append(it)
            }
            append("]")
        }
    }

    private fun formatSnapshot(result: MobileFleetQueryResult): String {
        val snapshot = result.snapshot ?: return "Query returned no snapshot"
        return buildString {
            append("Query succeeded\n")
            append(formatWindow("5h", snapshot.fiveHour))
            append("\n")
            append(formatWindow("weekly", snapshot.weekly))
            append("\nreset credits=")
            append(snapshot.resetCredits?.availableCount ?: "unknown")
        }
    }

    private fun formatWindow(label: String, window: FleetQuotaWindow?): String {
        if (window == null) return "$label used=unknown, remaining=unknown, reset=unknown"
        return "$label used=${window.usedPercent ?: "unknown"}, " +
            "remaining=${window.remainingPercent ?: "unknown"}, " +
            "resetState=${window.resetTimingState}, resetAt=${window.resetsAtUnixSeconds ?: "unknown"}"
    }

    private fun matchParentWrapContent(): ViewGroup.LayoutParams =
        ViewGroup.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT,
            ViewGroup.LayoutParams.WRAP_CONTENT,
        )

    override fun onDestroy() {
        pendingAuthorization = null
        coordinator?.clearSession()
        coordinator = null
        statusText = null
        verificationUrlText = null
        userCodeText = null
        loginButton = null
        queryButton = null
        refreshButton = null
        completeLoginButton = null
        pollingActive = false
        screenScope.cancel()
        super.onDestroy()
    }
}