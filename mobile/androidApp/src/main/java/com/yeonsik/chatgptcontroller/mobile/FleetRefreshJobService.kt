package com.yeonsik.chatgptcontroller.mobile

import android.content.ComponentName
import android.app.job.JobInfo
import android.app.job.JobParameters
import android.app.job.JobScheduler
import android.app.job.JobService
import android.content.Context
import com.yeonsik.chatgptcontroller.fleet.MobileFleetCoordinator
import com.yeonsik.chatgptcontroller.fleet.platformCredentialStore
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.launch

/** OS-managed best-effort refresh; no tight polling or token logging. */
class FleetRefreshJobService : JobService() {
    private var jobScope: CoroutineScope? = null

    override fun onStartJob(params: JobParameters): Boolean {
        val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
        jobScope = scope
        scope.launch {
            var retry = false
            try {
                val snapshot = MobileFleetCoordinator(
                    credentialStore = platformCredentialStore(applicationContext),
                ).restoreAndQuery()
                FleetQuotaResetAlertDispatcher(applicationContext).observe(snapshot)
            } catch (_: Exception) {
                retry = true
            } finally {
                jobFinished(params, retry)
            }
        }
        return true
    }

    override fun onStopJob(params: JobParameters): Boolean {
        jobScope?.cancel()
        jobScope = null
        return true
    }

    override fun onDestroy() {
        jobScope?.cancel()
        jobScope = null
        super.onDestroy()
    }

    companion object {
        private const val JOB_ID = 0x594653
        private const val REFRESH_INTERVAL_MILLIS = 6L * 60L * 60L * 1_000L

        fun schedule(context: Context) {
            val scheduler = context.getSystemService(JobScheduler::class.java) ?: return
            if (scheduler.allPendingJobs.any { it.id == JOB_ID }) return
            val service = ComponentName(context, FleetRefreshJobService::class.java)
            scheduler.schedule(
                JobInfo.Builder(JOB_ID, service)
                    .setRequiredNetworkType(JobInfo.NETWORK_TYPE_ANY)
                    .setPeriodic(REFRESH_INTERVAL_MILLIS)
                    .setPersisted(false)
                    .build(),
            )
        }
    }
}
