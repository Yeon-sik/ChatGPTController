package com.yeonsik.chatgptcontroller.mobile

import android.content.ComponentName
import android.content.Context
import android.content.pm.PackageManager
import android.content.res.Configuration
import android.os.Build

internal object LauncherIconManager {
    fun applySystemTheme(context: Context) {
        val isDark = context.resources.configuration.uiMode and
            Configuration.UI_MODE_NIGHT_MASK == Configuration.UI_MODE_NIGHT_YES
        val darkComponent = ComponentName(context, "${context.packageName}.LauncherDarkActivity")
        val lightComponent = ComponentName(context, "${context.packageName}.LauncherLightActivity")
        val darkState = if (isDark) {
            PackageManager.COMPONENT_ENABLED_STATE_ENABLED
        } else {
            PackageManager.COMPONENT_ENABLED_STATE_DISABLED
        }
        val lightState = if (isDark) {
            PackageManager.COMPONENT_ENABLED_STATE_DISABLED
        } else {
            PackageManager.COMPONENT_ENABLED_STATE_ENABLED
        }
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            context.packageManager.setComponentEnabledSettings(
                listOf(
                    PackageManager.ComponentEnabledSetting(
                        darkComponent,
                        darkState,
                        PackageManager.DONT_KILL_APP,
                    ),
                    PackageManager.ComponentEnabledSetting(
                        lightComponent,
                        lightState,
                        PackageManager.DONT_KILL_APP,
                    ),
                ),
            )
        } else {
            val enabledComponent = if (isDark) darkComponent else lightComponent
            val disabledComponent = if (isDark) lightComponent else darkComponent
            context.packageManager.setComponentEnabledSetting(
                enabledComponent,
                PackageManager.COMPONENT_ENABLED_STATE_ENABLED,
                PackageManager.DONT_KILL_APP,
            )
            context.packageManager.setComponentEnabledSetting(
                disabledComponent,
                PackageManager.COMPONENT_ENABLED_STATE_DISABLED,
                PackageManager.DONT_KILL_APP,
            )
        }
    }
}
