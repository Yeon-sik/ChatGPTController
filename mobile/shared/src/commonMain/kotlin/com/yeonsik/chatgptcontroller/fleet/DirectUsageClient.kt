package com.yeonsik.chatgptcontroller.fleet

import kotlinx.coroutines.CancellationException
import kotlinx.serialization.SerializationException

public enum class DirectQueryEndpoint {
    Usage,
    ResetCredits,
}

public enum class DirectUsageFailureKind {
    MissingCredential,
    HttpUnauthorized,
    HttpNonSuccess,
    MalformedJson,
    Schema,
    Transport,
}

/** Safe failure projection. It never contains response bodies or exceptions. */
public data class DirectUsageFailure(
    public val endpoint: DirectQueryEndpoint,
    public val kind: DirectUsageFailureKind,
    public val statusCode: Int? = null,
) {
    public val safeMessage: String
        get() = when (kind) {
            DirectUsageFailureKind.MissingCredential -> "credential is required"
            DirectUsageFailureKind.HttpUnauthorized -> "HTTP 401"
            DirectUsageFailureKind.HttpNonSuccess -> "HTTP ${statusCode ?: "non-2xx"}"
            DirectUsageFailureKind.MalformedJson -> "malformed JSON"
            DirectUsageFailureKind.Schema -> "unsupported response schema"
            DirectUsageFailureKind.Transport -> "transport failure"
        }
}

public sealed class DirectQueryResult {
    public class Success(
        public val snapshot: FleetQuotaSnapshot,
    ) : DirectQueryResult()

    public class Failure(
        public val failure: DirectUsageFailure,
    ) : DirectQueryResult()
}

/**
 * Direct M0 reader. It calls usage first and reset-credit details second. A
 * usage auth/endpoint/schema failure stops the query; there is no local or
 * server fallback and no credential refresh.
 */
public class DirectUsageClient(
    private val httpEngine: DirectHttpEngine = platformDirectHttpEngine(),
    private val endpoints: DirectUsageEndpointConfig = DirectUsageEndpointConfig(),
) {
    public suspend fun query(
        credential: EphemeralFleetCredential?,
        previous: FleetQuotaSnapshot? = null,
    ): DirectQueryResult {
        if (credential == null) {
            return failure(
                endpoint = DirectQueryEndpoint.Usage,
                kind = DirectUsageFailureKind.MissingCredential,
            )
        }

        val usageBody = when (
            val result = readJson(DirectQueryEndpoint.Usage, endpoints.usageUrl, credential)
        ) {
            is JsonRead.Success -> result.body
            is JsonRead.Failed -> return result.result
        }

        val usage = try {
            DirectResponseParser.parseUsage(usageBody)
        } catch (_: SerializationException) {
            return failure(
                endpoint = DirectQueryEndpoint.Usage,
                kind = DirectUsageFailureKind.MalformedJson,
            )
        } catch (_: Exception) {
            return failure(
                endpoint = DirectQueryEndpoint.Usage,
                kind = DirectUsageFailureKind.Schema,
            )
        }

        val resetCreditsBody = when (
            val result = readJson(
                DirectQueryEndpoint.ResetCredits,
                endpoints.resetCreditsUrl,
                credential,
            )
        ) {
            is JsonRead.Success -> result.body
            is JsonRead.Failed -> return result.result
        }

        val resetCredits = try {
            DirectResponseParser.parseResetCredits(resetCreditsBody)
        } catch (_: SerializationException) {
            return failure(
                endpoint = DirectQueryEndpoint.ResetCredits,
                kind = DirectUsageFailureKind.MalformedJson,
            )
        } catch (_: Exception) {
            return failure(
                endpoint = DirectQueryEndpoint.ResetCredits,
                kind = DirectUsageFailureKind.Schema,
            )
        }

        return DirectQueryResult.Success(
            QuotaWindowMapper.map(usage, resetCredits, previous),
        )
    }

    private suspend fun readJson(
        endpoint: DirectQueryEndpoint,
        url: String,
        credential: EphemeralFleetCredential,
    ): JsonRead {
        val request = DirectHttpRequest(
            method = "GET",
            url = url,
            headers = mapOf(
                "Accept" to "application/json",
                "Authorization" to "Bearer ${credential.accessToken}",
                "ChatGPT-Account-Id" to credential.accountId,
                "User-Agent" to "ChatGPTControllerMobile-M0",
            ),
        )

        val response = try {
            httpEngine.execute(request)
        } catch (exception: CancellationException) {
            throw exception
        } catch (_: Exception) {
            return JsonRead.Failed(
                failure(
                    endpoint = endpoint,
                    kind = DirectUsageFailureKind.Transport,
                ),
            )
        }

        return when {
            response.statusCode == 401 -> JsonRead.Failed(
                failure(
                    endpoint = endpoint,
                    kind = DirectUsageFailureKind.HttpUnauthorized,
                    statusCode = response.statusCode,
                ),
            )

            response.statusCode !in 200..299 -> JsonRead.Failed(
                failure(
                    endpoint = endpoint,
                    kind = DirectUsageFailureKind.HttpNonSuccess,
                    statusCode = response.statusCode,
                ),
            )

            else -> JsonRead.Success(response.body)
        }
    }

    private fun failure(
        endpoint: DirectQueryEndpoint,
        kind: DirectUsageFailureKind,
        statusCode: Int? = null,
    ): DirectQueryResult.Failure = DirectQueryResult.Failure(
        DirectUsageFailure(
            endpoint = endpoint,
            kind = kind,
            statusCode = statusCode,
        ),
    )

    private sealed class JsonRead {
        class Success(val body: String) : JsonRead()
        class Failed(val result: DirectQueryResult.Failure) : JsonRead()
    }
}
