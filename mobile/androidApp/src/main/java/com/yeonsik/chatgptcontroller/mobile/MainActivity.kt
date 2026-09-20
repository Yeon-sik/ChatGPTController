package com.yeonsik.chatgptcontroller.mobile

import android.app.Activity
import android.os.Bundle
import android.text.InputType
import android.view.ViewGroup
import android.widget.Button
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import com.yeonsik.chatgptcontroller.fleet.DirectQueryResult
import com.yeonsik.chatgptcontroller.fleet.DirectUsageClient
import com.yeonsik.chatgptcontroller.fleet.EphemeralFleetCredential
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.launch

/** M0-only runtime input. No SharedPreferences, files, logs, or clipboard use. */
class MainActivity : Activity() {
    private val screenScope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private var accessTokenInput: EditText? = null
    private var accountIdInput: EditText? = null
    private var statusText: TextView? = null
    private var inMemoryCredential: EphemeralFleetCredential? = null

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        if (!BuildConfig.DEBUG) {
            setContentView(TextView(this).apply { text = "M0 debug screen disabled" })
            return
        }

        val tokenInput = EditText(this).apply {
            hint = "Paste the access token here"
            inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_PASSWORD
            importantForAutofill = android.view.View.IMPORTANT_FOR_AUTOFILL_NO
        }
        val accountInput = EditText(this).apply {
            hint = "Paste the ChatGPT account ID here"
            inputType = InputType.TYPE_CLASS_TEXT
            importantForAutofill = android.view.View.IMPORTANT_FOR_AUTOFILL_NO
        }
        val status = TextView(this).apply {
            text = "Ready. Credentials are not stored."
            setPadding(0, 24, 0, 0)
        }
        val queryButton = Button(this).apply {
            text = "Query Account Fleet"
        }

        accessTokenInput = tokenInput
        accountIdInput = accountInput
        statusText = status
        queryButton.setOnClickListener {
            query(tokenInput.text.toString(), accountInput.text.toString())
        }

        val content = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(32, 32, 32, 32)
            addView(TextView(this@MainActivity).apply {
                text = "Account Fleet M0 Direct Query"
                textSize = 20f
            })
            addView(TextView(this@MainActivity).apply {
                text = "1. Access token (memory only, not saved)"
                textSize = 16f
                setPadding(0, 24, 0, 8)
            }, matchParentWrapContent())
            addView(tokenInput, matchParentWrapContent())
            addView(TextView(this@MainActivity).apply {
                text = "2. ChatGPT account ID (not email; memory only)"
                textSize = 16f
                setPadding(0, 24, 0, 8)
            }, matchParentWrapContent())
            addView(accountInput, matchParentWrapContent())
            addView(queryButton, matchParentWrapContent())
            addView(status, matchParentWrapContent())
        }
        setContentView(ScrollView(this).apply { addView(content) })
    }

    private fun query(accessToken: String, accountId: String) {
        if (accessToken.isBlank() || accountId.isBlank()) {
            statusText?.text = "Both runtime fields are required."
            return
        }

        val credential = try {
            EphemeralFleetCredential(accessToken, accountId)
        } catch (_: IllegalArgumentException) {
            statusText?.text = "Credential input is invalid."
            return
        }
        inMemoryCredential = credential
        statusText?.text = "Querying..."

        screenScope.launch {
            val result = DirectUsageClient().query(credential)
            statusText?.text = when (result) {
                is DirectQueryResult.Success -> formatSnapshot(result)
                is DirectQueryResult.Failure ->
                    "Query failed: ${result.failure.safeMessage}"
            }
        }
    }

    private fun formatSnapshot(result: DirectQueryResult.Success): String {
        val fiveHour = result.snapshot.fiveHour
        val weekly = result.snapshot.weekly
        val credits = result.snapshot.resetCredits
        return buildString {
            append("Query succeeded\n")
            append("5h used=")
            append(fiveHour?.usedPercent ?: "unknown")
            append(", remaining=")
            append(fiveHour?.remainingPercent ?: "unknown")
            append(", resetState=")
            append(fiveHour?.resetTimingState ?: "unknown")
            append("\nweekly used=")
            append(weekly?.usedPercent ?: "unknown")
            append(", remaining=")
            append(weekly?.remainingPercent ?: "unknown")
            append("\nreset credits=")
            append(credits?.availableCount ?: "unknown")
        }
    }

    private fun matchParentWrapContent(): ViewGroup.LayoutParams =
        ViewGroup.LayoutParams(
            ViewGroup.LayoutParams.MATCH_PARENT,
            ViewGroup.LayoutParams.WRAP_CONTENT,
        )

    override fun onDestroy() {
        accessTokenInput?.text?.clear()
        accountIdInput?.text?.clear()
        accessTokenInput = null
        accountIdInput = null
        statusText = null
        inMemoryCredential = null
        screenScope.cancel()
        super.onDestroy()
    }
}
