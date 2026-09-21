package com.yeonsik.chatgptcontroller.fleet

import kotlinx.coroutines.CancellationException
import kotlinx.serialization.SerialName
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json

@Serializable
private data class RefreshTokenRequestDto(
    @SerialName("grant_type") val grantType: String,
    @SerialName("client_id") val clientId: String,
    @SerialName("refresh_token") val refreshToken: String,
)

/** Refreshes one in-memory session and applies Codex-compatible token rotation. */
public class TokenRefreshClient(
    private val httpEngine: DirectHttpEngine = platformDirectHttpEngine(),
    private val endpoints: MobileAuthEndpointConfig = MobileAuthEndpointConfig(),
) {
    private val json = Json {
        ignoreUnknownKeys = true
        explicitNulls = false
        isLenient = false
    }

    public suspend fun refresh(session: MobileAuthSession): MobileAuthSessionResult {
        val request = DirectHttpRequest(
            method = "POST",
            url = endpoints.oauthTokenUrl,
            headers = mapOf(
                "Accept" to "application/json",
                "Content-Type" to "application/json",
            ),
            body = json.encodeToString(
                RefreshTokenRequestDto(
                    grantType = "refresh_token",
                    clientId = endpoints.oauthClientId,
                    refreshToken = session.refreshToken,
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
                    MobileAuthEndpoint.TokenRefresh,
                    safeTransportDiagnostic(exception),
                ),
            )
        }
        if (response.statusCode !in 200..299) {
            return MobileAuthSessionResult(
                null,
                MobileAuthFailure.fromHttp(
                    endpoint = MobileAuthEndpoint.TokenRefresh,
                    statusCode = response.statusCode,
                    errorCode = MobileAuthResponseParser.parseOAuthErrorCode(response.body),
                ),
            )
        }

        val refreshed = try {
            MobileAuthResponseParser.parseOAuthToken(response.body)
        } catch (_: Exception) {
            return MobileAuthSessionResult(
                null,
                MobileAuthFailure.malformed(MobileAuthEndpoint.TokenRefresh),
            )
        }
        if (refreshed.accessToken?.isBlank() == true || refreshed.refreshToken?.isBlank() == true) {
            return MobileAuthSessionResult(
                null,
                MobileAuthFailure.malformed(MobileAuthEndpoint.TokenRefresh),
            )
        }

        if (refreshed.idToken != null) {
            if (refreshed.idToken.isBlank()) {
                return MobileAuthSessionResult(
                    null,
                    MobileAuthFailure.malformed(MobileAuthEndpoint.TokenRefresh),
                )
            }
            val claims = MobileJwtParser.parseIdToken(refreshed.idToken)
                ?: return MobileAuthSessionResult(
                    null,
                    MobileAuthFailure(
                        endpoint = MobileAuthEndpoint.TokenRefresh,
                        kind = MobileAuthFailureKind.InvalidIdentityToken,
                    ),
                )
            val refreshedAccountId = claims.accountId
            if (refreshedAccountId != null && refreshedAccountId != session.accountId) {
                return MobileAuthSessionResult(
                    null,
                    MobileAuthFailure(
                        endpoint = MobileAuthEndpoint.TokenRefresh,
                        kind = MobileAuthFailureKind.AccountMismatch,
                    ),
                )
            }
        }

        val updatedSession = try {
            MobileAuthSession(
                accessToken = refreshed.accessToken ?: session.accessToken,
                // Codex preserves the prior refresh token when the issuer omits it.
                refreshToken = refreshed.refreshToken ?: session.refreshToken,
                accountId = session.accountId,
            )
        } catch (_: IllegalArgumentException) {
            return MobileAuthSessionResult(
                null,
                MobileAuthFailure.malformed(MobileAuthEndpoint.TokenRefresh),
            )
        }
        return MobileAuthSessionResult(updatedSession, null)
    }
}