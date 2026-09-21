package com.yeonsik.chatgptcontroller.fleet

import android.content.Context
import android.content.Intent
import android.net.Uri

/** Platform-only browser adapter; no URL or auth value is persisted or logged. */
public class AndroidBrowserLauncher(
    private val context: Context,
) {
    public fun open(url: String): Boolean = try {
        context.startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(url)))
        true
    } catch (_: Exception) {
        false
    }
}