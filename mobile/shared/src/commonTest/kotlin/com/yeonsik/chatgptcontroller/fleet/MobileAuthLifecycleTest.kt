package com.yeonsik.chatgptcontroller.fleet

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertFalse
import kotlin.test.assertNotNull
import kotlin.test.assertNull
import kotlin.test.assertTrue
import kotlinx.coroutines.CancellationException

class MobileAuthLifecycleTest {
    @Test
    fun deviceCodeFlowRequestsPollsAndExchangesUsingCodexContract() = runTest {
        val accountId = "fixture-account-id"
        val engine = FakeHttpEngine(
            DirectHttpResponse(200, """{"device_auth_id":"device-auth","user_code":"ABCD-1234","interval":"0"}"""),
            DirectHttpResponse(200, """{"authorization_code":"authorization-code","code_challenge":"challenge","code_verifier":"verifier"}"""),
            DirectHttpResponse(
                200,
                """{"id_token":"${idToken(accountId)}","access_token":"${accessToken(1900000000)}","refresh_token":"refresh-v1"}""",
            ),
        )
        val client = DeviceCodeAuthClient(engine)

        val start = client.requestDeviceCode()
        assertTrue(start.succeeded)
        val authorization = assertNotNull(start.authorization)
        assertEquals(MobileAuthEndpointCatalog.DeviceVerificationUrl, authorization.verificationUrl)
        assertEquals("ABCD-1234", authorization.userCode)

        val completed = client.completeDeviceCodeLogin(authorization)
        val session = assertNotNull(completed.session)
        assertEquals(accountId, session.accountId)
        assertEquals("refresh-v1", session.refreshToken)
        assertEquals(1900000000L, session.accessTokenExpiresAtUnixSeconds)
        assertEquals(MobileAuthEndpointCatalog.DeviceUserCodeUrl, engine.requests[0].url)
        assertEquals("POST", engine.requests[0].method)
        assertEquals("application/json", engine.requests[0].headers["Content-Type"])
        assertEquals(MobileAuthEndpointCatalog.DeviceTokenPollUrl, engine.requests[1].url)
        assertEquals(MobileAuthEndpointCatalog.OAuthTokenUrl, engine.requests[2].url)
        assertTrue(engine.requests[2].body!!.contains("grant_type=authorization_code"))
        assertTrue(engine.requests[2].body!!.contains("redirect_uri=https%3A%2F%2Fauth.openai.com%2Fdeviceauth%2Fcallback"))
    }

    @Test
    fun deviceCodeLinkShareContainsOnlyPublicVerificationUrl() = runTest {
        val engine = FakeHttpEngine(
            DirectHttpResponse(200, """{"device_auth_id":"device-auth-secret","user_code":"ABCD-1234","interval":"0"}"""),
        )
        val authorization = assertNotNull(DeviceCodeAuthClient(engine).requestDeviceCode().authorization)

        val share = authorization.linkShare()

        assertTrue(share.text.contains(authorization.verificationUrl))
        assertFalse(share.text.contains(authorization.userCode))
        assertFalse(share.text.contains("device-auth-secret"))
        assertFalse(share.toString().contains(authorization.userCode))
        assertFalse(share.toString().contains("device-auth-secret"))
    }
    @Test
    fun pendingPollingAcceptsForbiddenAndNotFoundBeforeSuccess() = runTest {
        val engine = FakeHttpEngine(
            DirectHttpResponse(200, """{"device_auth_id":"device-auth","usercode":"ABCD-1234","interval":"0"}"""),
            DirectHttpResponse(403, "pending"),
            DirectHttpResponse(404, "pending"),
            DirectHttpResponse(200, """{"authorization_code":"code","code_challenge":"challenge","code_verifier":"verifier"}"""),
            DirectHttpResponse(
                200,
                """{"id_token":"${idToken("fixture-account-id")}","access_token":"${accessToken(1900000000)}","refresh_token":"refresh-v1"}""",
            ),
        )
        val client = DeviceCodeAuthClient(engine, pollTimeoutMillis = 1_000L)
        val start = client.requestDeviceCode()
        val result = client.completeDeviceCodeLogin(assertNotNull(start.authorization))

        assertTrue(result.succeeded)
        assertEquals(5, engine.requests.size)
    }

    @Test
    fun pendingPollingTimesOut() = runTest {
        val engine = FakeHttpEngine(
            DirectHttpResponse(200, """{"device_auth_id":"device-auth","user_code":"ABCD-1234","interval":"1"}"""),
            fallback = DirectHttpResponse(403, "pending"),
        )
        val client = DeviceCodeAuthClient(engine, pollTimeoutMillis = 2L)
        val start = client.requestDeviceCode()
        val result = client.completeDeviceCodeLogin(assertNotNull(start.authorization))

        val failure = assertNotNull(result.failure)
        assertEquals(MobileAuthFailureKind.PendingTimeout, failure.kind)
    }

    @Test
    fun malformedDeviceResponseIsSafe() = runTest {
        val engine = FakeHttpEngine(DirectHttpResponse(200, "not-json"))
        val result = DeviceCodeAuthClient(engine).requestDeviceCode()

        assertEquals(MobileAuthFailureKind.MalformedResponse, assertNotNull(result.failure).kind)
        assertFalse(result.toString().contains("not-json"))
    }

    @Test
    fun tokenExchangeFailurePreservesStatusAndSafeClassification() = runTest {
        val engine = FakeHttpEngine(
            DirectHttpResponse(200, """{"device_auth_id":"device-auth","user_code":"ABCD-1234","interval":"0"}"""),
            DirectHttpResponse(200, """{"authorization_code":"code","code_challenge":"challenge","code_verifier":"verifier"}"""),
            DirectHttpResponse(400, """{"error":"invalid_grant","error_description":"fixture-secret"}"""),
        )
        val client = DeviceCodeAuthClient(engine)
        val start = client.requestDeviceCode()
        val result = client.completeDeviceCodeLogin(assertNotNull(start.authorization))

        val failure = assertNotNull(result.failure)
        assertEquals(MobileAuthFailureKind.InvalidGrant, failure.kind)
        assertEquals(400, failure.statusCode)
        assertFalse(failure.safeMessage.contains("fixture-secret"))
    }

    @Test
    fun refreshSuccessRotatesAccessAndRefreshTokens() = runTest {
        val engine = FakeHttpEngine(
            DirectHttpResponse(
                200,
                """{"id_token":"${idToken("fixture-account-id")}","access_token":"${accessToken(1900000100)}","refresh_token":"refresh-v2"}""",
            ),
        )
        val result = TokenRefreshClient(engine).refresh(fixtureSession())

        val session = assertNotNull(result.session)
        assertEquals("refresh-v2", session.refreshToken)
        assertEquals(1900000100L, session.accessTokenExpiresAtUnixSeconds)
        assertEquals(MobileAuthEndpointCatalog.OAuthTokenUrl, engine.requests.single().url)
        assertTrue(engine.requests.single().body!!.contains("\"grant_type\":\"refresh_token\""))
    }

    @Test
    fun refreshWithoutNewRefreshTokenPreservesCurrentTokenLikeCodex() = runTest {
        val engine = FakeHttpEngine(
            DirectHttpResponse(200, """{"access_token":"${accessToken(1900000200)}"}"""),
        )
        val result = TokenRefreshClient(engine).refresh(fixtureSession())

        assertEquals("refresh-v1", assertNotNull(result.session).refreshToken)
        assertEquals(1900000200L, result.session?.accessTokenExpiresAtUnixSeconds)
    }

    @Test
    fun expiredReusedAndRevokedRefreshTokensAreClassified() = runTest {
        assertRefreshFailure("refresh_token_expired", MobileAuthFailureKind.Expired)
        assertRefreshFailure("refresh_token_reused", MobileAuthFailureKind.ReusedOrExhausted)
        assertRefreshFailure("refresh_token_invalidated", MobileAuthFailureKind.Revoked)
    }

    @Test
    fun expiredRefreshRemovesSessionAndNextQueryRequiresLogin() = runTest {
        assertTerminalRefreshClearsSession(
            DirectHttpResponse(400, """{"error":{"code":"refresh_token_expired"}}"""),
            MobileAuthFailureKind.Expired,
        )
    }

    @Test
    fun reusedRefreshRemovesSessionAndNextQueryRequiresLogin() = runTest {
        assertTerminalRefreshClearsSession(
            DirectHttpResponse(400, """{"error":{"code":"refresh_token_reused"}}"""),
            MobileAuthFailureKind.ReusedOrExhausted,
        )
    }

    @Test
    fun revokedRefreshRemovesSessionAndNextQueryRequiresLogin() = runTest {
        assertTerminalRefreshClearsSession(
            DirectHttpResponse(400, """{"error":{"code":"refresh_token_invalidated"}}"""),
            MobileAuthFailureKind.Revoked,
        )
    }

    @Test
    fun invalidGrantRemovesSessionAndNextQueryRequiresLogin() = runTest {
        assertTerminalRefreshClearsSession(
            DirectHttpResponse(400, """{"error":"invalid_grant"}"""),
            MobileAuthFailureKind.InvalidGrant,
        )
    }

    @Test
    fun accountMismatchRemovesSessionAndNextQueryRequiresLogin() = runTest {
        val mismatchedIdToken = idToken("other-fixture-account")
        val engine = FakeHttpEngine(
            DirectHttpResponse(
                200,
                """{"id_token":"$mismatchedIdToken","access_token":"${accessToken(1900000600)}","refresh_token":"refresh-v2"}""",
            ),
        )
        val coordinator = coordinatorFor(engine)

        val result = coordinator.refreshSession()

        val failure = assertNotNull(result.failure)
        assertEquals(MobileAuthFailureKind.AccountMismatch, failure.kind)
        assertTrue(failure.requiresReauthentication)
        assertFalse(coordinator.hasSession())
        assertNull(coordinator.currentSession())

        val query = coordinator.queryAccountFleet()
        assertEquals(MobileAuthFailureKind.MissingSession, assertNotNull(query.authFailure).kind)
        assertEquals("login is required", query.authFailure?.safeMessage)
        assertNull(query.snapshot)
        assertEquals(1, engine.requests.size)
    }

    @Test
    fun transportRefreshFailureKeepsCurrentSession() = runTest {
        val engine = object : DirectHttpEngine {
            override suspend fun execute(request: DirectHttpRequest): DirectHttpResponse {
                throw IllegalStateException("fixture-transport")
            }
        }
        val coordinator = coordinatorFor(engine)

        val result = coordinator.refreshSession()

        val failure = assertNotNull(result.failure)
        assertEquals(MobileAuthFailureKind.Transport, failure.kind)
        assertFalse(failure.requiresReauthentication)
        assertTrue(coordinator.hasSession())
        assertEquals("refresh-v1", coordinator.currentSession()?.refreshToken)
    }

    @Test
    fun coordinatorRefreshKeepsRotatedSession() = runTest {
        val rotated = accessToken(1900000700)
        val engine = FakeHttpEngine(
            DirectHttpResponse(
                200,
                """{"access_token":"$rotated","refresh_token":"refresh-v2"}""",
            ),
        )
        val coordinator = coordinatorFor(engine)

        val result = coordinator.refreshSession()

        assertTrue(result.succeeded)
        assertTrue(coordinator.hasSession())
        assertEquals(rotated, coordinator.currentSession()?.accessToken)
        assertEquals("refresh-v2", coordinator.currentSession()?.refreshToken)
    }

    @Test
    fun non400InvalidGrantRemainsTransientLikeCodex() {
        val failure = MobileAuthFailure.fromHttp(
            endpoint = MobileAuthEndpoint.TokenRefresh,
            statusCode = 503,
            errorCode = "invalid_grant",
        )

        assertEquals(MobileAuthFailureKind.HttpNonSuccess, failure.kind)
        assertFalse(failure.requiresReauthentication)
    }

    @Test
    fun usage401RefreshesOnceAndRetriesWithRotatedAccessToken() = runTest {
        val rotated = accessToken(1900000300)
        val engine = FakeHttpEngine(
            DirectHttpResponse(401, "unauthorized"),
            DirectHttpResponse(200, """{"access_token":"$rotated","refresh_token":"refresh-v2"}"""),
            DirectHttpResponse(200, usageJson()),
            DirectHttpResponse(200, """{"available_count":0}"""),
        )
        val coordinator = coordinatorFor(engine)

        val result = coordinator.queryAccountFleet()

        assertTrue(result.succeeded)
        assertEquals(4, engine.requests.size)
        assertEquals(MobileAuthEndpointCatalog.OAuthTokenUrl, engine.requests[1].url)
        assertTrue(engine.requests[2].headers["Authorization"]!!.contains(rotated))
    }

    @Test
    fun usage401RefreshFailureStopsWithoutRetry() = runTest {
        val engine = FakeHttpEngine(
            DirectHttpResponse(401, "unauthorized"),
            DirectHttpResponse(401, """{"error":{"code":"refresh_token_expired"}}"""),
        )
        val coordinator = coordinatorFor(engine)

        val result = coordinator.queryAccountFleet()

        assertEquals(MobileAuthFailureKind.Expired, assertNotNull(result.authFailure).kind)
        assertEquals(2, engine.requests.size)
        assertFalse(coordinator.hasSession())
        assertEquals(
            MobileAuthFailureKind.MissingSession,
            assertNotNull(coordinator.queryAccountFleet().authFailure).kind,
        )
    }

    @Test
    fun usageRetryIsBoundToOneRefresh() = runTest {
        val engine = FakeHttpEngine(
            DirectHttpResponse(401, "unauthorized"),
            DirectHttpResponse(200, """{"access_token":"${accessToken(1900000400)}"}"""),
            DirectHttpResponse(401, "unauthorized"),
        )
        val coordinator = coordinatorFor(engine)

        val result = coordinator.queryAccountFleet()

        assertEquals(DirectUsageFailureKind.HttpUnauthorized, assertNotNull(result.usageFailure).kind)
        assertEquals(3, engine.requests.size)
    }

    @Test
    fun cancellationPropagatesWithoutBecomingASecretBearingFailure() = runTest {
        val engine = object : DirectHttpEngine {
            override suspend fun execute(request: DirectHttpRequest): DirectHttpResponse {
                throw CancellationException("fixture-cancellation")
            }
        }

        assertFailsWith<CancellationException> {
            DeviceCodeAuthClient(engine).requestDeviceCode()
        }
    }

    @Test
    fun secretsAreRedactedFromSessionRequestAndResultStrings() = runTest {
        val access = "fixture-access-secret"
        val refresh = "fixture-refresh-secret"
        val account = "fixture-account-secret"
        val session = MobileAuthSession(access, refresh, account)
        val request = DirectHttpRequest(
            method = "POST",
            url = MobileAuthEndpointCatalog.OAuthTokenUrl,
            headers = mapOf("Authorization" to "Bearer $access"),
            body = refresh,
        )
        val result = MobileAuthSessionResult(session, null)

        assertFalse(session.toString().contains(access))
        assertFalse(session.toString().contains(refresh))
        assertFalse(session.toString().contains(account))
        assertFalse(request.toString().contains(access))
        assertFalse(request.toString().contains(refresh))
        assertFalse(result.toString().contains(access))
    }

    @Test
    fun transportDiagnosticContainsOnlyExceptionType() {
        val failure = MobileAuthFailure.transport(
            MobileAuthEndpoint.DeviceCodePoll,
            "UnknownHostException",
        )

        assertTrue(failure.safeMessage.contains("UnknownHostException"))
        assertFalse(failure.safeMessage.contains("fixture-secret"))
        assertFalse(failure.toString().contains("fixture-secret"))
    }

    @Test
    fun accountIdMissingAfterExchangeIsNotGuessed() = runTest {
        val noAccountId = jwt("""{"sub":"fixture-user"}""")
        val engine = FakeHttpEngine(
            DirectHttpResponse(200, """{"device_auth_id":"device-auth","user_code":"ABCD-1234","interval":"0"}"""),
            DirectHttpResponse(200, """{"authorization_code":"code","code_challenge":"challenge","code_verifier":"verifier"}"""),
            DirectHttpResponse(
                200,
                """{"id_token":"$noAccountId","access_token":"${accessToken(1900000500)}","refresh_token":"refresh-v1"}""",
            ),
        )
        val client = DeviceCodeAuthClient(engine)
        val start = client.requestDeviceCode()
        val result = client.completeDeviceCodeLogin(assertNotNull(start.authorization))

        assertEquals(MobileAuthFailureKind.AccountIdMissing, assertNotNull(result.failure).kind)
        assertNull(result.session)
    }

    private suspend fun assertTerminalRefreshClearsSession(
        response: DirectHttpResponse,
        expected: MobileAuthFailureKind,
    ) {
        val engine = FakeHttpEngine(response)
        val coordinator = coordinatorFor(engine)

        val result = coordinator.refreshSession()

        val failure = assertNotNull(result.failure)
        assertEquals(expected, failure.kind)
        assertTrue(failure.requiresReauthentication)
        assertFalse(coordinator.hasSession())
        assertNull(coordinator.currentSession())

        val query = coordinator.queryAccountFleet()
        assertEquals(MobileAuthFailureKind.MissingSession, assertNotNull(query.authFailure).kind)
        assertEquals("login is required", query.authFailure?.safeMessage)
        assertNull(query.snapshot)
        assertEquals(1, engine.requests.size)
    }

    private suspend fun assertRefreshFailure(code: String, expected: MobileAuthFailureKind) {
        val engine = FakeHttpEngine(
            DirectHttpResponse(400, """{"error":{"code":"$code"},"detail":"fixture-secret"}"""),
        )
        val result = TokenRefreshClient(engine).refresh(fixtureSession())
        assertEquals(expected, assertNotNull(result.failure).kind)
        assertFalse(result.failure.toString().contains("fixture-secret"))
    }

    private fun coordinatorFor(engine: DirectHttpEngine): MobileAuthCoordinator =
        MobileAuthCoordinator(
            deviceCodeAuthClient = DeviceCodeAuthClient(engine),
            tokenRefreshClient = TokenRefreshClient(engine),
            directUsageClient = DirectUsageClient(engine),
        ).also { it.installSessionForTest(fixtureSession()) }

    private fun fixtureSession() = MobileAuthSession(
        accessToken = accessToken(1900000000),
        refreshToken = "refresh-v1",
        accountId = "fixture-account-id",
    )

    private fun usageJson(): String =
        """{"rate_limit":{"primary_window":{"used_percent":4,"limit_window_seconds":18000,"reset_at":1900000000},"secondary_window":{"used_percent":11,"limit_window_seconds":604800,"reset_at":1900007200}}}"""

    private fun accessToken(exp: Long): String = jwt("""{"exp":$exp}""")

    private fun idToken(accountId: String): String = jwt(
        """{"https://api.openai.com/auth":{"chatgpt_account_id":"$accountId"}}""",
    )

    private fun jwt(payload: String): String =
        "eyJhbGciOiJub25lIn0.${base64Url(payload)}.fixture-signature"

    private fun base64Url(value: String): String {
        val table = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/"
        val bytes = value.encodeToByteArray()
        val output = StringBuilder()
        var index = 0
        while (index < bytes.size) {
            val first = bytes[index++].toInt() and 0xff
            val second = if (index < bytes.size) bytes[index++].toInt() and 0xff else null
            val third = if (index < bytes.size) bytes[index++].toInt() and 0xff else null
            output.append(table[first ushr 2])
            output.append(table[((first and 0x03) shl 4) or ((second ?: 0) ushr 4)])
            if (second == null) break
            output.append(table[((second and 0x0f) shl 2) or ((third ?: 0) ushr 6)])
            if (third == null) break
            output.append(table[third and 0x3f])
        }
        return output.toString().replace('+', '-').replace('/', '_')
    }

    private fun runTest(block: suspend () -> Unit) {
        kotlinx.coroutines.runBlocking { block() }
    }

    private class FakeHttpEngine(
        vararg responseValues: DirectHttpResponse,
        private val fallback: DirectHttpResponse? = null,
    ) : DirectHttpEngine {
        private val responses = responseValues.toMutableList()
        val requests = mutableListOf<DirectHttpRequest>()

        override suspend fun execute(request: DirectHttpRequest): DirectHttpResponse {
            requests += request
            return if (responses.isNotEmpty()) responses.removeAt(0) else fallback ?: error("response queue exhausted")
        }
    }
}