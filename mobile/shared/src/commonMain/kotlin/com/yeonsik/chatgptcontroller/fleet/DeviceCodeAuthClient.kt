package com.yeonsik.chatgptcontroller.fleet

import kotlin.time.Duration.Companion.milliseconds
import kotlin.time.TimeSource
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.delay
import kotlinx.serialization.SerialName
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json

@Serializable
private data class DeviceUserCodeRequestDto(
    @SerialName("client_id") val clientId: String,
)

@Serializable
private data class DeviceTokenPollRequestDto(
    @SerialName("device_auth_id") val deviceAuthId: String,
    @SerialName("user_code") val userCode: String,
)

private fun encodeFormComponent(value: String): String {
    val hex = "0123456789ABCDEF"
    return buildString {
        value.encodeToByteArray().forEach { byte ->
            val unsigned = byte.toInt() and 0xff
            if (unsigned in 0x41..0x5a ||
                unsigned in 0x61..0x7a ||
                unsigned in 0x30..0x39 ||
                unsigned == '-'.code ||
                unsigned == '.'.code ||
                unsigned == '_'.code ||
                unsigned == '~'.code
            ) {
                append(unsigned.toChar())
            } else {
                append('%')
                append(hex[unsigned ushr 4])
                append(hex[unsigned and 0x0f])
            }
        }
    }
}

private fun formBody(vararg values: Pair<String, String>): String =
    values.joinToString("&") { (key, value) ->
        "${encodeFormComponent(key)}=${encodeFormComponent(value)}"
    }

/** A share payload that intentionally contains only the public verification URL. */
public class DeviceCodeLinkShare internal constructor(
    public val text: String,
) {
    override fun toString(): String = "DeviceCodeLinkShare(text=<redacted>)"
}

public class DeviceCodeAuthorization internal constructor(
    public val verificationUrl: String,
    public val userCode: String,
    internal val deviceAuthId: String,
    internal val intervalSeconds: Long,
) {
    /**
     * Produces a URL-only handoff payload. The one-time code and device auth ID
     * stay in the originating app and must be entered manually in the browser.
     */
    public fun linkShare(): DeviceCodeLinkShare = DeviceCodeLinkShare(
        text = "Open this ChatGPT device verification page in the browser for the intended account:\n" +
            "$verificationUrl\n\n" +
            "Enter the one-time code shown only in the originating app.",
    )

    override fun toString(): String =
        "DeviceCodeAuthorization(verificationUrl=<redacted>, userCode=<redacted>)"
}

/** Implements the current Codex device-code flow without persistence. */
public class DeviceCodeAuthClient(
    private val httpEngine: DirectHttpEngine = platformDirectHttpEngine(),
    private val endpoints: MobileAuthEndpointConfig = MobileAuthEndpointConfig(),
    private val pollTimeoutMillis: Long = MobileAuthEndpointCatalog.DeviceCodeTimeoutMillis,
) {
    private val json = Json {
        ignoreUnknownKeys = true
        explicitNulls = false
        isLenient = false
    }

    public suspend fun requestDeviceCode(): DeviceCodeLoginResult {
        val request = DirectHttpRequest(
            method = "POST",
            url = endpoints.deviceUserCodeUrl,
            headers = jsonHeaders(),
            body = json.encodeToString(DeviceUserCodeRequestDto(endpoints.oauthClientId)),
        )
        val response = try {
            httpEngine.execute(request)
        } catch (exception: CancellationException) {
            throw exception
        } catch (exception: Exception) {
            return DeviceCodeLoginResult(
                authorization = null,
                failure = MobileAuthFailure.transport(
                    MobileAuthEndpoint.DeviceCodeRequest,
                    safeTransportDiagnostic(exception),
                ),
            )
        }

        if (response.statusCode !in 200..299) {
            val failure = if (response.statusCode == 404) {
                MobileAuthFailure(
                    endpoint = MobileAuthEndpoint.DeviceCodeRequest,
                    kind = MobileAuthFailureKind.DeviceCodeDisabled,
                    statusCode = response.statusCode,
                )
            } else {
                MobileAuthFailure.fromHttp(
                    endpoint = MobileAuthEndpoint.DeviceCodeRequest,
                    statusCode = response.statusCode,
                    errorCode = MobileAuthResponseParser.parseOAuthErrorCode(response.body),
                )
            }
            return DeviceCodeLoginResult(null, failure)
        }

        val parsed = try {
            MobileAuthResponseParser.parseDeviceUserCode(response.body)
        } catch (_: Exception) {
            return DeviceCodeLoginResult(
                null,
                MobileAuthFailure.malformed(MobileAuthEndpoint.DeviceCodeRequest),
            )
        }
        val userCode = parsed.normalizedUserCode
        if (parsed.deviceAuthId.isBlank() || userCode.isNullOrBlank() || parsed.intervalSeconds < 0) {
            return DeviceCodeLoginResult(
                null,
                MobileAuthFailure.malformed(MobileAuthEndpoint.DeviceCodeRequest),
            )
        }
        return DeviceCodeLoginResult(
            authorization = DeviceCodeAuthorization(
                verificationUrl = endpoints.deviceVerificationUrl,
                userCode = userCode,
                deviceAuthId = parsed.deviceAuthId,
                intervalSeconds = parsed.intervalSeconds,
            ),
            failure = null,
        )
    }

    public suspend fun completeDeviceCodeLogin(
        authorization: DeviceCodeAuthorization,
    ): MobileAuthSessionResult {
        val started = TimeSource.Monotonic.markNow()
        var codeResponse: DeviceTokenPollResponseDto? = null
        while (codeResponse == null) {
            val request = DirectHttpRequest(
                method = "POST",
                url = endpoints.deviceTokenPollUrl,
                headers = jsonHeaders(),
                body = json.encodeToString(
                    DeviceTokenPollRequestDto(
                        deviceAuthId = authorization.deviceAuthId,
                        userCode = authorization.userCode,
                    ),
                ),
            )
            val response = try {
                httpEngine.execute(request)
            } catch (exception: CancellationException) {
                throw exception
            } catch (exception: Exception) {
                return MobileAuthSessionResult(
                    null,
                    MobileAuthFailure.transport(
                        MobileAuthEndpoint.DeviceCodePoll,
                        safeTransportDiagnostic(exception),
                    ),
                )
            }

            if (response.statusCode in 200..299) {
                codeResponse = try {
                    MobileAuthResponseParser.parseDeviceTokenPoll(response.body)
                } catch (_: Exception) {
                    return MobileAuthSessionResult(
                        null,
                        MobileAuthFailure.malformed(MobileAuthEndpoint.DeviceCodePoll),
                    )
                }
                continue
            }

            if (response.statusCode != 403 && response.statusCode != 404) {
                return MobileAuthSessionResult(
                    null,
                    MobileAuthFailure.fromHttp(
                        endpoint = MobileAuthEndpoint.DeviceCodePoll,
                        statusCode = response.statusCode,
                        errorCode = MobileAuthResponseParser.parseOAuthErrorCode(response.body),
                    ),
                )
            }

            val elapsed = started.elapsedNow().inWholeMilliseconds
            if (elapsed >= pollTimeoutMillis.coerceAtLeast(0L)) {
                return MobileAuthSessionResult(
                    null,
                    MobileAuthFailure(
                        endpoint = MobileAuthEndpoint.DeviceCodePoll,
                        kind = MobileAuthFailureKind.PendingTimeout,
                    ),
                )
            }
            val remaining = pollTimeoutMillis - elapsed
            val requestedDelay = authorization.intervalSeconds
                .coerceAtMost(Long.MAX_VALUE / 1_000L) * 1_000L
            delay(minOf(requestedDelay, remaining).coerceAtLeast(0L).milliseconds)
        }
        val completedCodeResponse = codeResponse ?: return MobileAuthSessionResult(
            null,
            MobileAuthFailure.malformed(MobileAuthEndpoint.DeviceCodePoll),
        )
        val exchangeRequest = DirectHttpRequest(
            method = "POST",
            url = endpoints.oauthTokenUrl,
            headers = mapOf(
                "Accept" to "application/json",
                "Content-Type" to "application/x-www-form-urlencoded",
            ),
            body = formBody(
                "grant_type" to "authorization_code",
                "client_id" to endpoints.oauthClientId,
                "code" to completedCodeResponse.authorizationCode,
                "redirect_uri" to endpoints.deviceCallbackUrl,
                "code_verifier" to completedCodeResponse.codeVerifier,
            ),
        )
        val response = try {
            httpEngine.execute(exchangeRequest)
        } catch (exception: CancellationException) {
            throw exception
        } catch (exception: Exception) {
            return MobileAuthSessionResult(
                null,
                MobileAuthFailure.transport(
                    MobileAuthEndpoint.TokenExchange,
                    safeTransportDiagnostic(exception),
                ),
            )
        }
        if (response.statusCode !in 200..299) {
            return MobileAuthSessionResult(
                null,
                MobileAuthFailure.fromHttp(
                    endpoint = MobileAuthEndpoint.TokenExchange,
                    statusCode = response.statusCode,
                    errorCode = MobileAuthResponseParser.parseOAuthErrorCode(response.body),
                ),
            )
        }

        val tokens = try {
            MobileAuthResponseParser.parseOAuthToken(response.body)
        } catch (_: Exception) {
            return MobileAuthSessionResult(
                null,
                MobileAuthFailure.malformed(MobileAuthEndpoint.TokenExchange),
            )
        }
        val idToken = tokens.idToken?.takeIf { it.isNotBlank() }
        val accessToken = tokens.accessToken?.takeIf { it.isNotBlank() }
        val refreshToken = tokens.refreshToken?.takeIf { it.isNotBlank() }
        if (idToken == null || accessToken == null || refreshToken == null) {
            return MobileAuthSessionResult(
                null,
                MobileAuthFailure.malformed(MobileAuthEndpoint.TokenExchange),
            )
        }
        val claims = MobileJwtParser.parseIdToken(idToken)
            ?: return MobileAuthSessionResult(
                null,
                MobileAuthFailure(
                    endpoint = MobileAuthEndpoint.TokenExchange,
                    kind = MobileAuthFailureKind.InvalidIdentityToken,
                ),
            )
        val accountId = claims.accountId?.takeIf { it.isNotBlank() }
            ?: return MobileAuthSessionResult(
                null,
                MobileAuthFailure(
                    endpoint = MobileAuthEndpoint.TokenExchange,
                    kind = MobileAuthFailureKind.AccountIdMissing,
                ),
            )
        val session = try {
            MobileAuthSession(
                accessToken = accessToken,
                refreshToken = refreshToken,
                accountId = accountId,
            )
        } catch (_: IllegalArgumentException) {
            return MobileAuthSessionResult(
                null,
                MobileAuthFailure.malformed(MobileAuthEndpoint.TokenExchange),
            )
        }
        return MobileAuthSessionResult(session, null)
    }

    private fun jsonHeaders(): Map<String, String> = mapOf(
        "Accept" to "application/json",
        "Content-Type" to "application/json",
    )
}