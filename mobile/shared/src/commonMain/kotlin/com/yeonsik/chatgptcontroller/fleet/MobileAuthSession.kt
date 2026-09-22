package com.yeonsik.chatgptcontroller.fleet

/**
 * One in-memory ChatGPT OAuth session. Production persistence is performed only
 * by the injected platform CredentialStore; this type has no serialization API.
 */
public class MobileAuthSession(
    public val accessToken: String,
    public val refreshToken: String,
    public val accountId: String,
    public val accessTokenExpiresAtUnixSeconds: Long? = MobileJwtParser.parseAccessTokenExpiry(
        accessToken,
    ),
) {
    init {
        require(accessToken.isNotBlank()) { "accessToken is required" }
        require(refreshToken.isNotBlank()) { "refreshToken is required" }
        require(accountId.isNotBlank()) { "accountId is required" }
    }

    public fun toEphemeralCredential(): EphemeralFleetCredential =
        EphemeralFleetCredential(accessToken, accountId)

    override fun toString(): String =
        "MobileAuthSession(accessToken=<redacted>, refreshToken=<redacted>, " +
            "accountId=<redacted>, accessTokenExpiresAtUnixSeconds=$accessTokenExpiresAtUnixSeconds)"
}