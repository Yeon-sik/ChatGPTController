package com.yeonsik.chatgptcontroller.fleet

import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock

/** Single-account auth coordinator; secure persistence is owned by MobileFleetCoordinator. */
public class MobileAuthCoordinator(
    private val deviceCodeAuthClient: DeviceCodeAuthClient = DeviceCodeAuthClient(),
    private val tokenRefreshClient: TokenRefreshClient = TokenRefreshClient(),
    private val directUsageClient: DirectUsageClient = DirectUsageClient(),
) {
    private val refreshMutex = Mutex()
    private var sessionState: MobileAuthSession? = null
    private var previousSnapshot: FleetQuotaSnapshot? = null

    internal fun currentSession(): MobileAuthSession? = sessionState

    public fun hasSession(): Boolean = sessionState != null

    internal fun installSessionForTest(session: MobileAuthSession) {
        sessionState = session
    }

    internal fun installRestoredSession(
        session: MobileAuthSession,
        previous: FleetQuotaSnapshot?,
    ) {
        sessionState = session
        previousSnapshot = previous
    }

    public fun clearSession() {
        sessionState = null
        previousSnapshot = null
    }

    public suspend fun beginDeviceCodeLogin(): DeviceCodeLoginResult =
        deviceCodeAuthClient.requestDeviceCode()

    public suspend fun completeDeviceCodeLogin(
        authorization: DeviceCodeAuthorization,
    ): MobileAuthSessionResult {
        val result = deviceCodeAuthClient.completeDeviceCodeLogin(authorization)
        if (result.succeeded) {
            sessionState = result.session
            previousSnapshot = null
        }
        return result
    }

    public suspend fun refreshSession(): MobileAuthSessionResult {
        return refreshMutex.withLock {
            val current = sessionState
                ?: return@withLock MobileAuthSessionResult(
                    null,
                    MobileAuthFailure(
                        endpoint = MobileAuthEndpoint.TokenRefresh,
                        kind = MobileAuthFailureKind.MissingSession,
                    ),
                )
            val result = tokenRefreshClient.refresh(current)
            if (result.succeeded) {
                sessionState = result.session
            } else if (result.failure?.requiresReauthentication == true) {
                clearSession()
            }
            result
        }
    }

    /**
     * Queries M0 Account Fleet. Only a usage 401 triggers one refresh and one
     * usage retry. A retry can never recursively refresh again.
     */
    public suspend fun queryAccountFleet(): MobileFleetQueryResult {
        val current = sessionState
            ?: return MobileFleetQueryResult(
                snapshot = null,
                usageFailure = null,
                authFailure = MobileAuthFailure(
                    endpoint = MobileAuthEndpoint.TokenRefresh,
                    kind = MobileAuthFailureKind.MissingSession,
                ),
            )
        val first = directUsageClient.query(
            credential = current.toEphemeralCredential(),
            previous = previousSnapshot,
        )
        if (first is DirectQueryResult.Success) {
            previousSnapshot = first.snapshot
            return MobileFleetQueryResult(first.snapshot, null, null)
        }
        val firstFailure = (first as DirectQueryResult.Failure).failure
        val shouldRefresh = firstFailure.endpoint == DirectQueryEndpoint.Usage &&
            firstFailure.kind == DirectUsageFailureKind.HttpUnauthorized
        if (!shouldRefresh) {
            return MobileFleetQueryResult(null, firstFailure, null)
        }

        val refresh = refreshSession()
        if (!refresh.succeeded) {
            return MobileFleetQueryResult(null, null, refresh.failure)
        }
        val refreshedSession = sessionState
            ?: return MobileFleetQueryResult(
                null,
                null,
                MobileAuthFailure(
                    endpoint = MobileAuthEndpoint.TokenRefresh,
                    kind = MobileAuthFailureKind.MissingSession,
                ),
            )
        val retry = directUsageClient.query(
            credential = refreshedSession.toEphemeralCredential(),
            previous = previousSnapshot,
        )
        return when (retry) {
            is DirectQueryResult.Success -> {
                previousSnapshot = retry.snapshot
                MobileFleetQueryResult(retry.snapshot, null, null)
            }
            is DirectQueryResult.Failure ->
                MobileFleetQueryResult(null, retry.failure, null)
        }
    }
}