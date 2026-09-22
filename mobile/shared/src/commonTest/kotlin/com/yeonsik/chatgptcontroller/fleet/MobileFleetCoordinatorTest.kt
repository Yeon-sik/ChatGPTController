package com.yeonsik.chatgptcontroller.fleet

import kotlinx.coroutines.async
import kotlinx.coroutines.coroutineScope
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNotNull
import kotlin.test.assertTrue

class MobileFleetCoordinatorTest {
    @Test
    fun restoreQueriesAccountsIndependentlyAndPersistsOnlyThroughStore() = runTest {
        val store = FakeCredentialStore(
            StoredFleetState(
                accounts = listOf(
                    storedAccount("one", "Work", "account-one"),
                    storedAccount("two", "Personal", "account-two"),
                ),
            ),
        )
        val directEngines = ArrayDeque<DirectHttpEngine>(
            listOf(
                successEngine(5.0, 10.0),
                successEngine(15.0, 20.0),
            ),
        )
        val coordinator = coordinatorFor(store, directEngines)

        val result = coordinator.restoreAndQuery()

        assertEquals(2, result.accounts.size)
        assertTrue(result.accounts.all { it.authState == MobileFleetAuthState.Connected })
        assertEquals(listOf("one", "two"), result.accounts.map { it.profileId })
        assertEquals("Work", result.accounts[0].displayName)
        assertEquals(5.0, result.accounts[0].snapshot?.fiveHour?.usedPercent)
        assertEquals(20.0, result.accounts[1].snapshot?.weekly?.usedPercent)
        assertFalse(result.toString().contains("account-one"))
        assertFalse(result.toString().contains("fixture-access"))
        assertTrue(store.state?.accounts?.all { it.hasCredential } == true)
    }

    @Test
    fun terminalRefreshFailureOnlyInvalidatesTheAffectedAccount() = runTest {
        val store = FakeCredentialStore(
            StoredFleetState(
                accounts = listOf(
                    storedAccount("one", "One", "account-one"),
                    storedAccount("two", "Two", "account-two"),
                ),
            ),
        )
        val directEngines = ArrayDeque<DirectHttpEngine>(
            listOf(
                QueueEngine(DirectHttpResponse(401, "unauthorized")),
                successEngine(8.0, 12.0),
            ),
        )
        val refreshEngines = ArrayDeque<DirectHttpEngine>(
            listOf(
                QueueEngine(
                    DirectHttpResponse(
                        400,
                        """{"error":{"code":"refresh_token_expired"}}""",
                    ),
                ),
                QueueEngine(),
            ),
        )
        val coordinator = coordinatorFor(store, directEngines, refreshEngines)

        val result = coordinator.restoreAndQuery()

        assertEquals(MobileFleetAuthState.AuthenticationRequired, result.accounts[0].authState)
        assertEquals(MobileFleetAuthState.Connected, result.accounts[1].authState)
        assertNotNull(result.accounts[1].snapshot)
        assertTrue(store.state?.accounts?.first { it.profileId == "one" }?.hasCredential == false)
        assertTrue(store.state?.accounts?.first { it.profileId == "two" }?.hasCredential == true)
    }

    @Test
    fun transientFailureKeepsCredentialAndMarksLastSnapshotStale() = runTest {
        val previous = FleetQuotaSnapshot(null, null, null)
        val store = FakeCredentialStore(
            StoredFleetState(
                accounts = listOf(storedAccount("one", "One", "account-one", previous)),
            ),
        )
        val coordinator = coordinatorFor(
            store,
            ArrayDeque(listOf(ThrowingEngine("offline-fixture"))),
        )

        val result = coordinator.restoreAndQuery()
        val account = result.accounts.single()

        assertEquals(MobileFleetAuthState.Offline, account.authState)
        assertTrue(account.isStale)
        assertNotNull(account.snapshot)
        assertTrue(store.state?.accounts?.single()?.hasCredential == true)
    }

    @Test
    fun refreshRotationIsPersistedAndSameAccountRefreshesAreSerialized() = runTest {
        val store = FakeCredentialStore(
            StoredFleetState(accounts = listOf(storedAccount("one", "One", "account-one"))),
        )
        val direct = QueueEngine(
            *successResponses(1.0, 2.0),
            *successResponses(3.0, 4.0),
            *successResponses(5.0, 6.0),
        )
        val refresh = TrackingEngine(
            DirectHttpResponse(
                200,
                """{"access_token":"rotated-access","refresh_token":"rotated-refresh"}""",
            ),
            DirectHttpResponse(
                200,
                """{"access_token":"rotated-access-2","refresh_token":"rotated-refresh-2"}""",
            ),
        )
        val coordinator = coordinatorFor(
            store,
            engineQueue(direct),
            engineQueue(refresh),
        )
        coordinator.restoreAndQuery()

        coroutineScope {
            listOf(
                async { coordinator.refreshAccount("one") },
                async { coordinator.refreshAccount("one") },
            ).forEach { it.await() }
        }

        assertEquals(1, refresh.maxActive)
        assertEquals("rotated-refresh-2", store.state?.accounts?.single()?.refreshToken)
    }

    @Test
    fun cancelNewLoginRemovesTransientProfileWithoutPersistingCredentials() = runTest {
        val store = FakeCredentialStore(null)
        val coordinator = coordinatorFor(
            store = store,
            directEngines = engineQueue(QueueEngine()),
            deviceCodeEngines = engineQueue(
                QueueEngine(
                    DirectHttpResponse(
                        200,
                        """{"device_auth_id":"device-auth-secret","user_code":"ABCD-1234","interval":"0"}""",
                    ),
                ),
            ),
        )

        val started = coordinator.beginAccountLogin("Temporary")
        val profileId = assertNotNull(started.profileId)
        assertTrue(started.succeeded)

        val cancelled = coordinator.cancelAccountLogin(profileId)

        assertTrue(cancelled.accounts.isEmpty())
        assertEquals(null, store.state)
        assertFalse(started.toString().contains("device-auth-secret"))
        assertFalse(started.toString().contains("ABCD-1234"))
    }
    @Test
    fun cancelExistingLoginKeepsThePriorSession() = runTest {
        val store = FakeCredentialStore(
            StoredFleetState(accounts = listOf(storedAccount("one", "Existing", "account-one"))),
        )
        val coordinator = coordinatorFor(
            store = store,
            directEngines = engineQueue(successEngine(1.0, 2.0)),
            deviceCodeEngines = engineQueue(
                QueueEngine(
                    DirectHttpResponse(
                        200,
                        """{"device_auth_id":"device-auth-secret","user_code":"ABCD-1234","interval":"0"}""",
                    ),
                ),
            ),
        )
        coordinator.restoreAndQuery()

        val started = coordinator.beginAccountLogin("Existing", "one")
        val cancelled = coordinator.cancelAccountLogin("one")
        val account = cancelled.accounts.single()

        assertTrue(started.succeeded)
        assertEquals(MobileFleetAuthState.Connected, account.authState)
        assertTrue(store.state?.accounts?.single()?.hasCredential == true)
    }
    @Test
    fun logoutAndRemoveDeleteStoredCredential() = runTest {
        val store = FakeCredentialStore(
            StoredFleetState(accounts = listOf(storedAccount("one", "One", "account-one"))),
        )
        val coordinator = coordinatorFor(
            store,
            engineQueue(successEngine(1.0, 2.0)),
        )
        coordinator.restoreAndQuery()

        coordinator.logoutAccount("one")
        assertFalse(store.state?.accounts?.single()?.hasCredential == true)

        coordinator.removeAccount("one")
        assertEquals(null, store.state)
    }

    private fun coordinatorFor(
        store: FakeCredentialStore,
        directEngines: ArrayDeque<DirectHttpEngine>,
        refreshEngines: ArrayDeque<DirectHttpEngine> = ArrayDeque(),
        deviceCodeEngines: ArrayDeque<DirectHttpEngine> = ArrayDeque(),
    ): MobileFleetCoordinator = MobileFleetCoordinator(
        credentialStore = store,
        deviceCodeAuthClientFactory = {
            DeviceCodeAuthClient(
                if (deviceCodeEngines.isEmpty()) QueueEngine() else deviceCodeEngines.removeFirst(),
            )
        },
        tokenRefreshClientFactory = {
            TokenRefreshClient(
                if (refreshEngines.isEmpty()) QueueEngine() else refreshEngines.removeFirst(),
            )
        },
        directUsageClientFactory = {
            DirectUsageClient(directEngines.removeFirst())
        },
    )

    private fun engineQueue(vararg engines: DirectHttpEngine): ArrayDeque<DirectHttpEngine> =
        ArrayDeque(engines.toList())

    private fun storedAccount(
        profileId: String,
        displayName: String,
        accountId: String,
        snapshot: FleetQuotaSnapshot? = null,
    ) = StoredFleetAccount(
        profileId = profileId,
        displayName = displayName,
        accessToken = "fixture-access-$profileId",
        refreshToken = "fixture-refresh-$profileId",
        accountId = accountId,
        latestSnapshot = snapshot,
    )

    private fun successEngine(used: Double, weekly: Double): QueueEngine =
        QueueEngine(*successResponses(used, weekly))

    private fun successResponses(used: Double, weekly: Double): Array<DirectHttpResponse> =
        arrayOf(
            DirectHttpResponse(
                200,
                """{"rate_limit":{"primary_window":{"used_percent":$used,"window_duration_mins":300,"reset_at":1900000000},"secondary_window":{"used_percent":$weekly,"window_duration_mins":10080,"reset_at":1900007200}}}""",
            ),
            DirectHttpResponse(200, """{"available_count":2,"credits":[]}"""),
        )

    private fun runTest(block: suspend () -> Unit) =
        kotlinx.coroutines.runBlocking { block() }

    private class FakeCredentialStore(
        var state: StoredFleetState?,
    ) : FleetSecureStateStore {
        override suspend fun load(): StoredFleetState? = state
        override suspend fun save(state: StoredFleetState) {
            this.state = state
        }
        override suspend fun clear() {
            state = null
        }
    }

    private open class QueueEngine(
        vararg responseValues: DirectHttpResponse,
    ) : DirectHttpEngine {
        private val responses = ArrayDeque(responseValues.toList())

        override suspend fun execute(request: DirectHttpRequest): DirectHttpResponse =
            if (responses.isEmpty()) {
                error("fixture response queue exhausted")
            } else {
                responses.removeFirst()
            }
    }

    private class ThrowingEngine(
        private val reason: String,
    ) : DirectHttpEngine {
        override suspend fun execute(request: DirectHttpRequest): DirectHttpResponse =
            error(reason)
    }

    private class TrackingEngine(
        vararg responseValues: DirectHttpResponse,
    ) : DirectHttpEngine {
        private val responses = ArrayDeque(responseValues.toList())
        var active: Int = 0
        var maxActive: Int = 0

        override suspend fun execute(request: DirectHttpRequest): DirectHttpResponse {
            active += 1
            maxActive = maxOf(maxActive, active)
            try {
                return responses.removeFirst()
            } finally {
                active -= 1
            }
        }
    }
}
