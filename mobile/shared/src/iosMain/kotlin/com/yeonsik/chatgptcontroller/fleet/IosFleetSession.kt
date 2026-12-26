package com.yeonsik.chatgptcontroller.fleet

import kotlinx.coroutines.Job
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.job

/**
 * The Swift host serializes operations, but cancelling a Swift Task does not
 * automatically cancel a suspending Kotlin function imported via Objective-C.
 * Scope cancellation to the active read or approval. Profile mutations such
 * as rename and removal do not register their jobs here.
 */
public class IosFleetSession(privateGroup: String? = null) {
    public val coordinator: MobileFleetCoordinator = MobileFleetCoordinator(
        credentialStore = IosKeychainCredentialStore(privateGroup),
        directUsageClientFactory = { DirectUsageClient(allowUsageWithoutCreditDetails = true) },
    )
    private val active = MutableStateFlow<Job?>(null)

    public fun cancelActive() {
        active.value?.cancel()
    }

    public suspend fun read(restore: Boolean, profileId: String?): MobileFleetSnapshot =
        cancellable {
            when {
                restore -> coordinator.restoreAndQuery()
                profileId != null -> coordinator.queryAccount(profileId)
                else -> coordinator.queryAll()
            }
        }

    public suspend fun approve(
        profileId: String,
        authorization: DeviceCodeAuthorization,
    ): MobileFleetSnapshot = cancellable {
        coordinator.completeAccountLogin(profileId, authorization)
    }

    private suspend fun cancellable(block: suspend () -> MobileFleetSnapshot): MobileFleetSnapshot =
        coroutineScope {
            val operation = coroutineContext.job
            active.value = operation
            try {
                block()
            } finally {
                active.compareAndSet(operation, null)
            }
        }
}
