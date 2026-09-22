package com.yeonsik.chatgptcontroller.fleet

import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json

/**
 * Durable mobile Fleet state. This is the intentional current boundary between
 * credential material and non-secret Fleet metadata (display names, snapshots,
 * and timestamps): one encrypted/keychain-protected payload makes credential
 * rotation and its matching snapshot atomic. A later physical split can occur
 * behind this contract without changing coordinator use cases.
 *
 * Tokens are intentionally present only in this in-memory model and are never
 * included in toString output.
 */
@Serializable
public data class StoredFleetState(
    public val accounts: List<StoredFleetAccount> = emptyList(),
) {
    override fun toString(): String =
        "StoredFleetState(accountCount=${accounts.size})"
}

@Serializable
public data class StoredFleetAccount(
    public val profileId: String,
    public val displayName: String,
    public val accessToken: String? = null,
    public val refreshToken: String? = null,
    public val accountId: String? = null,
    public val accessTokenExpiresAtUnixSeconds: Long? = null,
    public val latestSnapshot: FleetQuotaSnapshot? = null,
    public val lastSuccessfulQueryAtUnixSeconds: Long? = null,
    public val lastSuccessfulRefreshAtUnixSeconds: Long? = null,
) {
    init {
        require(profileId.isNotBlank()) { "profileId is required" }
        require(displayName.isNotBlank()) { "displayName is required" }
        require((accessToken == null) == (refreshToken == null)) {
            "stored access and refresh credentials must be paired"
        }
        if (accessToken != null) {
            require(accountId?.isNotBlank() == true) { "accountId is required" }
        }
    }

    public val hasCredential: Boolean
        get() = accessToken != null && refreshToken != null && accountId != null

    override fun toString(): String =
        "StoredFleetAccount(profileId=<redacted>, displayName=<redacted>, " +
            "hasCredential=$hasCredential, hasSnapshot=${latestSnapshot != null})"
}

/** Safe, static-message storage failure; platform exceptions never escape. */
public class CredentialStoreException : Exception("secure credential store unavailable") {
    override fun toString(): String = "CredentialStoreException(<redacted>)"
}

public interface FleetSecureStateStore {
    public suspend fun load(): StoredFleetState?
    public suspend fun save(state: StoredFleetState)
    public suspend fun clear()
}

/** Compatibility name for existing host integrations. */
public typealias CredentialStore = FleetSecureStateStore

internal object CredentialStoreCodec {
    private val json = Json {
        ignoreUnknownKeys = true
        explicitNulls = false
        encodeDefaults = false
        isLenient = false
    }

    fun encode(state: StoredFleetState): String = json.encodeToString(state)

    fun decode(payload: String): StoredFleetState = json.decodeFromString(payload)
}

/** Existing platform hook; implementations return the broader secure-state boundary. */
public expect fun platformCredentialStore(context: Any? = null): FleetSecureStateStore

/** Semantic factory for new callers. Android requires an application Context. */
public fun platformFleetSecureStateStore(context: Any? = null): FleetSecureStateStore =
    platformCredentialStore(context)
