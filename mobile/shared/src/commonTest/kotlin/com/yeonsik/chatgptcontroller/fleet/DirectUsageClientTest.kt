package com.yeonsik.chatgptcontroller.fleet

import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertIs
import kotlin.test.assertNotNull
import kotlin.test.assertNull
import kotlin.test.assertTrue

class DirectUsageClientTest {
    @Test
    fun planComesFromTheCurrentUsageResponseOnly() = runTest {
        val usage = """{"plan_type":"plus","rate_limit":{"primary_window":{"limit_window_seconds":18000}}}"""
        val engine = FakeHttpEngine(
            DirectHttpResponse(200, usage), DirectHttpResponse(200, "{}"),
            DirectHttpResponse(200, "{}"), DirectHttpResponse(200, "{}"),
        )
        val client = DirectUsageClient(engine)
        val first = assertIs<DirectQueryResult.Success>(client.query(fixtureCredential())).snapshot
        assertEquals("plus", first.planType)
        val second = assertIs<DirectQueryResult.Success>(client.query(fixtureCredential(), first)).snapshot
        assertNull(second.planType)
        val saved = """{"accounts":[{"profileId":"a","displayName":"A","latestSnapshot":{"fiveHour":null,"weekly":null,"resetCredits":null}}]}"""
        assertNull(CredentialStoreCodec.decode(saved).accounts.single().latestSnapshot?.planType)
    }

    @Test
    fun optionalCreditFailureRetainsOnlyTheConfirmedUsage() = runTest {
        val usage = DirectHttpResponse(
            200,
            usageJson(primary = """{"used_percent":12,"limit_window_seconds":18000}"""),
        )
        for (error in listOf(DirectHttpResponse(503, ""), DirectHttpResponse(200, "{"))) {
            val strict = DirectUsageClient(FakeHttpEngine(usage, error)).query(fixtureCredential())
            assertEquals(DirectQueryEndpoint.ResetCredits, assertIs<DirectQueryResult.Failure>(strict).failure.endpoint)
            val engine = FakeHttpEngine(usage, error)
            val result = DirectUsageClient(engine, allowUsageWithoutCreditDetails = true).query(fixtureCredential())
            val snapshot = assertIs<DirectQueryResult.Success>(result).snapshot
            assertEquals(88.0, snapshot.fiveHour?.remainingPercent)
            assertNull(snapshot.weekly)
            assertNull(snapshot.resetCredits)
            assertEquals(2, engine.requests.size)
        }
    }

    @Test
    fun optionalCreditDetailsNeverMaskAnUnauthorizedUsageRequest() = runTest {
        val engine = FakeHttpEngine(DirectHttpResponse(401, ""))
        val result = DirectUsageClient(engine, allowUsageWithoutCreditDetails = true).query(fixtureCredential())
        assertEquals(DirectQueryEndpoint.Usage, assertIs<DirectQueryResult.Failure>(result).failure.endpoint)
        assertEquals(1, engine.requests.size)
    }

    @Test
    fun credentialMissingDoesNotMakeAnHttpRequest() = runTest {
        val engine = FakeHttpEngine()

        val result = DirectUsageClient(engine).query(null)

        val failure = assertIs<DirectQueryResult.Failure>(result).failure
        assertEquals(DirectUsageFailureKind.MissingCredential, failure.kind)
        assertEquals(DirectQueryEndpoint.Usage, failure.endpoint)
        assertTrue(engine.requests.isEmpty())
    }

    @Test
    fun malformedUsageJsonIsReportedWithoutEchoingBodyOrCredential() = runTest {
        val secret = "fixture-token-not-for-output"
        val engine = FakeHttpEngine(
            DirectHttpResponse(200, "{ definitely-not-json: " + secret + " }"),
        )

        val result = DirectUsageClient(engine).query(fixtureCredential())

        val failure = assertIs<DirectQueryResult.Failure>(result).failure
        assertEquals(DirectUsageFailureKind.MalformedJson, failure.kind)
        assertTrue(!failure.safeMessage.contains(secret))
        assertTrue(!result.toString().contains(secret))
        assertEquals(1, engine.requests.size)
    }

    @Test
    fun unauthorizedUsageStopsBeforeResetCreditRequest() = runTest {
        val engine = FakeHttpEngine(
            DirectHttpResponse(401, "body-without-diagnostics fixture-access-token"),
        )

        val result = DirectUsageClient(engine).query(fixtureCredential())

        val failure = assertIs<DirectQueryResult.Failure>(result).failure
        assertEquals(DirectUsageFailureKind.HttpUnauthorized, failure.kind)
        assertEquals(401, failure.statusCode)
        assertEquals(DirectQueryEndpoint.Usage, failure.endpoint)
        assertTrue(!result.toString().contains("fixture-access-token"))
        assertEquals(1, engine.requests.size)
    }

    @Test
    fun non2xxUsageResponsePreservesOnlyStatus() = runTest {
        val engine = FakeHttpEngine(DirectHttpResponse(503, "server body"))

        val result = DirectUsageClient(engine).query(fixtureCredential())

        val failure = assertIs<DirectQueryResult.Failure>(result).failure
        assertEquals(DirectUsageFailureKind.HttpNonSuccess, failure.kind)
        assertEquals(503, failure.statusCode)
        assertEquals("HTTP 503", failure.safeMessage)
    }

    @Test
    fun windowSlotOrderDoesNotDefineFiveHourOrWeekly() = runTest {
        val engine = FakeHttpEngine(
            DirectHttpResponse(
                200,
                usageJson(
                    primary = """
                        {"used_percent":8,"limit_window_seconds":604800,"reset_at":2000007200}
                    """,
                    secondary = """
                        {"used_percent":12,"limit_window_seconds":18000,"reset_at":2000003600}
                    """,
                ),
            ),
            DirectHttpResponse(200, """{"available_count":0,"credits":[]}"""),
        )

        val result = DirectUsageClient(engine).query(fixtureCredential())
        val snapshot = assertIs<DirectQueryResult.Success>(result).snapshot

        assertEquals(12.0, snapshot.fiveHour?.usedPercent)
        assertEquals(88.0, snapshot.fiveHour?.remainingPercent)
        assertEquals(8.0, snapshot.weekly?.usedPercent)
        assertEquals(92.0, snapshot.weekly?.remainingPercent)
        assertEquals(2000003600L, snapshot.fiveHour?.resetsAtUnixSeconds)
        assertEquals(2000007200L, snapshot.weekly?.resetsAtUnixSeconds)
    }

    @Test
    fun movingUnusedResetAtBecomesNotStartedUnknown() = runTest {
        val engine = FakeHttpEngine(
            DirectHttpResponse(
                200,
                usageJson(
                    primary = """
                        {"used_percent":0,"limit_window_seconds":18000,"reset_at":2000003600}
                    """,
                ),
            ),
            DirectHttpResponse(200, """{"available_count":0}"""),
            DirectHttpResponse(
                200,
                usageJson(
                    primary = """
                        {"used_percent":0,"limit_window_seconds":18000,"reset_at":2000003661}
                    """,
                ),
            ),
            DirectHttpResponse(200, """{"available_count":0}"""),
        )
        val client = DirectUsageClient(engine)

        val first = assertIs<DirectQueryResult.Success>(
            client.query(fixtureCredential()),
        ).snapshot
        val second = assertIs<DirectQueryResult.Success>(
            client.query(fixtureCredential(), previous = first),
        ).snapshot

        assertEquals(QuotaResetTimingState.Exact, first.fiveHour?.resetTimingState)
        assertEquals(
            QuotaResetTimingState.NotStartedUnknown,
            second.fiveHour?.resetTimingState,
        )
        assertNull(second.fiveHour?.resetsAtUnixSeconds)
        assertEquals(2000003661L, second.fiveHour?.observedResetsAtUnixSeconds)
    }

    @Test
    fun resetCreditDetailsPreserveSafeFieldsAndDropOpaqueId() = runTest {
        val engine = FakeHttpEngine(
            DirectHttpResponse(
                200,
                usageJson(
                    primary = """
                        {"used_percent":3,"limit_window_seconds":18000,"reset_at":2000003600}
                    """,
                    resetCount = 2,
                ),
            ),
            DirectHttpResponse(
                200,
                """
                {
                  "available_count":2,
                  "credits":[
                    {
                      "id":"opaque-fixture-id",
                      "reset_type":"codex_rate_limits",
                      "status":"available",
                      "granted_at":"2026-09-01T00:00:00Z",
                      "expires_at":"2026-10-01T00:00:00Z",
                      "title":"Full reset"
                    }
                  ]
                }
                """,
            ),
        )

        val result = DirectUsageClient(engine).query(fixtureCredential())
        val credits = assertIs<DirectQueryResult.Success>(result).snapshot.resetCredits

        assertNotNull(credits)
        assertEquals(2L, credits.availableCount)
        assertEquals(1, credits.credits?.size)
        assertEquals("available", credits.credits?.single()?.status)
        assertEquals("codex_rate_limits", credits.credits?.single()?.resetType)
        assertEquals("2026-09-01T00:00:00Z", credits.credits?.single()?.grantedAt)
        assertEquals("2026-10-01T00:00:00Z", credits.credits?.single()?.expiresAt)
        assertTrue(!credits.toString().contains("opaque-fixture-id"))
    }

    @Test
    fun additionalRateLimitDoesNotReplaceCanonicalBucket() = runTest {
        val engine = FakeHttpEngine(
            DirectHttpResponse(
                200,
                """
                {
                  "rate_limit": {
                    "primary_window": {
                      "used_percent":4,
                      "limit_window_seconds":18000,
                      "reset_at":2000003600
                    },
                    "secondary_window": {
                      "used_percent":11,
                      "limit_window_seconds":604800,
                      "reset_at":2000007200
                    }
                  },
                  "additional_rate_limits": [
                    {
                      "metered_feature":"model-specific",
                      "rate_limit":{
                        "primary_window":{
                          "used_percent":99,
                          "limit_window_seconds":18000,
                          "reset_at":2000009999
                        }
                      }
                    }
                  ]
                }
                """,
            ),
            DirectHttpResponse(200, """{"available_count":0}"""),
        )

        val snapshot = assertIs<DirectQueryResult.Success>(
            DirectUsageClient(engine).query(fixtureCredential()),
        ).snapshot

        assertEquals(4.0, snapshot.fiveHour?.usedPercent)
        assertEquals(11.0, snapshot.weekly?.usedPercent)
        assertTrue(snapshot.fiveHour?.resetsAtUnixSeconds != 2000009999L)
    }

    @Test
    fun transportExceptionDoesNotEchoSecretMessage() = runTest {
        val secret = "fixture-transport-secret"
        val engine = object : DirectHttpEngine {
            override suspend fun execute(request: DirectHttpRequest): DirectHttpResponse {
                error(secret)
            }
        }

        val result = DirectUsageClient(engine).query(fixtureCredential())

        val failure = assertIs<DirectQueryResult.Failure>(result).failure
        assertEquals(DirectUsageFailureKind.Transport, failure.kind)
        assertTrue(!failure.safeMessage.contains(secret))
        assertTrue(!result.toString().contains(secret))
    }

    @Test
    fun directRequestsUseCurrentPathsAndRequiredHeaders() = runTest {
        val engine = FakeHttpEngine(
            DirectHttpResponse(200, "{}"),
            DirectHttpResponse(200, "{}"),
        )

        val result = DirectUsageClient(engine).query(fixtureCredential())

        assertIs<DirectQueryResult.Success>(result)
        assertEquals(2, engine.requests.size)
        assertEquals(DirectUsageEndpointCatalog.UsageUrl, engine.requests[0].url)
        assertEquals(DirectUsageEndpointCatalog.ResetCreditsUrl, engine.requests[1].url)
        engine.requests.forEach { request ->
            assertEquals("Bearer fixture-access-token", request.headers["Authorization"])
            assertEquals("fixture-account-id", request.headers["ChatGPT-Account-Id"])
            assertTrue(request.headers.keys.none { it.equals("Cookie", ignoreCase = true) })
        }
    }

    @Test
    fun credentialAndRequestsHaveRedactedStringForms() {
        val credential = fixtureCredential()
        val request = DirectHttpRequest(
            "GET",
            DirectUsageEndpointCatalog.UsageUrl,
            mapOf("Authorization" to "Bearer " + credential.accessToken),
        )

        assertTrue(!credential.toString().contains(credential.accessToken))
        assertTrue(!credential.toString().contains(credential.accountId))
        assertTrue(!request.toString().contains(credential.accessToken))
    }

    private fun fixtureCredential() = EphemeralFleetCredential(
        accessToken = "fixture-access-token",
        accountId = "fixture-account-id",
    )

    private fun usageJson(
        primary: String,
        secondary: String? = null,
        resetCount: Long? = null,
    ): String = buildString {
        append("""{"rate_limit":{"primary_window":""")
        append(primary.trimIndent())
        if (secondary != null) {
            append(""","secondary_window":""")
            append(secondary.trimIndent())
        }
        append("}")
        if (resetCount != null) {
            append(""","rate_limit_reset_credits":{"available_count":""")
            append(resetCount)
            append("}")
        }
        append("}")
    }

    private class FakeHttpEngine(vararg responseValues: DirectHttpResponse) : DirectHttpEngine {
        private val responses = responseValues.toMutableList()
        val requests = mutableListOf<DirectHttpRequest>()

        override suspend fun execute(request: DirectHttpRequest): DirectHttpResponse {
            requests += request
            if (responses.isEmpty()) {
                error("test response queue exhausted")
            }
            return responses.removeAt(0)
        }
    }

    private fun runTest(block: suspend () -> Unit) {
        kotlinx.coroutines.runBlocking { block() }
    }
}
