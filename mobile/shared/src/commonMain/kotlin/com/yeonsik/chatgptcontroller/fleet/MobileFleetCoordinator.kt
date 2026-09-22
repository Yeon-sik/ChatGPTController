package com.yeonsik.chatgptcontroller.fleet

import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitAll
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock

public enum class MobileFleetAuthState {
    LoginRequired,
    Connecting,
    Connected,
    Refreshing,
    AuthenticationRequired,
    Offline,
    ApiFailure,
    StorageFailure,
}

public enum class MobileFleetFailureKind {
    AuthenticationRequired,
    Offline,
    ApiSchema,
    NoQuotaData,
    Storage,
}

public data class MobileFleetError(
    public val kind: MobileFleetFailureKind,
    public val safeMessage: String,
) {
    override fun toString(): String =
        "MobileFleetError(kind=$kind, safeMessage=<redacted>)"
}

/** UI-safe account projection. It contains no credential or ChatGPT account ID. */
public data class MobileFleetAccount(
    public val profileId: String,
    public val displayName: String,
    public val authState: MobileFleetAuthState,
    public val snapshot: FleetQuotaSnapshot?,
    public val isStale: Boolean,
    public val lastSuccessfulQueryAtUnixSeconds: Long?,
    public val lastSuccessfulRefreshAtUnixSeconds: Long?,
    public val error: MobileFleetError?,
) {
    override fun toString(): String =
        "MobileFleetAccount(profileId=<redacted>, displayName=<redacted>, " +
            "authState=$authState, hasSnapshot=${snapshot != null}, isStale=$isStale)"
}

public data class MobileFleetSnapshot(
    public val accounts: List<MobileFleetAccount>,
    public val storageError: String? = null,
) {
    override fun toString(): String =
        "MobileFleetSnapshot(accountCount=${accounts.size}, " +
            "storageError=${storageError != null})"
}

public data class MobileFleetLoginStart(
    public val profileId: String?,
    public val authorization: DeviceCodeAuthorization?,
    public val failure: MobileAuthFailure?,
) {
    public val succeeded: Boolean
        get() = profileId != null && authorization != null && failure == null

    override fun toString(): String =
        "MobileFleetLoginStart(succeeded=$succeeded, profileId=<redacted>, " +
            "authorization=<redacted>, failure=$failure)"
}

/**
 * Production Fleet coordinator. Each account owns a separate auth coordinator,
 * session, previous quota snapshot, and operation mutex. Secure persistence is
 * explicit and injected so tests cannot accidentally write to a real store.
 */
public class MobileFleetCoordinator(
    private val credentialStore: FleetSecureStateStore,
    private val deviceCodeAuthClientFactory: () -> DeviceCodeAuthClient = {
        DeviceCodeAuthClient()
    },
    private val tokenRefreshClientFactory: () -> TokenRefreshClient = {
        TokenRefreshClient()
    },
    private val directUsageClientFactory: () -> DirectUsageClient = {
        DirectUsageClient()
    },
) {
    private val accountsMutex = Mutex()
    private val accounts = LinkedHashMap<String, AccountRecord>()
    private var storageError: String? = null
    private val snapshotPublisher = MutableStateFlow(MobileFleetSnapshot(emptyList()))

    /** Immutable, concurrency-safe projection for foreground and job consumers. */
    public val snapshots: StateFlow<MobileFleetSnapshot> = snapshotPublisher.asStateFlow()

    /** Returns the last immutable publication; it never reads mutable records. */
    public fun currentSnapshot(): MobileFleetSnapshot =
        snapshotPublisher.value

    public suspend fun restoreAndQuery(): MobileFleetSnapshot {
        val stored = try {
            loadStoredState()
        } catch (_: CredentialStoreException) {
            accountsMutex.withLock {
                accounts.clear()
                storageError = "secure credential store unavailable"
            }
            return publishSnapshot()
        }

        accountsMutex.withLock {
            accounts.clear()
            storageError = null
            stored?.accounts.orEmpty().forEach { persisted ->
                val coordinator = newAccountCoordinator()
                val session = persisted.toSessionOrNull()
                if (session != null) {
                    coordinator.installRestoredSession(session, persisted.latestSnapshot)
                }
                accounts[persisted.profileId] = AccountRecord(
                    profileId = persisted.profileId,
                    displayName = persisted.displayName,
                    coordinator = coordinator,
                    isPersisted = true,
                    snapshot = persisted.latestSnapshot,
                    stale = persisted.latestSnapshot != null,
                    lastSuccessfulQueryAtUnixSeconds =
                        persisted.lastSuccessfulQueryAtUnixSeconds,
                    lastSuccessfulRefreshAtUnixSeconds =
                        persisted.lastSuccessfulRefreshAtUnixSeconds,
                    authState = if (session == null) {
                        MobileFleetAuthState.LoginRequired
                    } else {
                        MobileFleetAuthState.Connected
                    },
                    error = if (session == null && persisted.hasCredential) {
                        MobileFleetError(
                            MobileFleetFailureKind.AuthenticationRequired,
                            "stored session could not be restored; sign in again",
                        )
                    } else {
                        null
                    },
                )
            }
        }
        return queryAll()
    }

    public suspend fun beginAccountLogin(
        displayName: String,
        existingProfileId: String? = null,
    ): MobileFleetLoginStart {
        val normalizedName = displayName.trim().ifBlank {
            "Account " + accountsMutex.withLock { accounts.size + 1 }
        }.take(80)
        val record = if (existingProfileId == null) {
            val profileId = newStableProfileId()
            AccountRecord(
                profileId = profileId,
                displayName = normalizedName,
                coordinator = newAccountCoordinator(),
                authState = MobileFleetAuthState.Connecting,
            ).also { created ->
                accountsMutex.withLock { accounts[profileId] = created }
            }
        } else {
            findAccount(existingProfileId)
                ?: return MobileFleetLoginStart(
                    null,
                    null,
                    MobileAuthFailure(
                        endpoint = MobileAuthEndpoint.TokenExchange,
                        kind = MobileAuthFailureKind.MissingSession,
                    ),
                )
        }

        // Keep an existing account session usable while a re-login attempt is in flight.
        record.displayName = normalizedName
        record.authState = MobileFleetAuthState.Connecting
        record.error = null

        val started = try {
            record.coordinator.beginDeviceCodeLogin()
        } catch (cancellation: CancellationException) {
            throw cancellation
        } catch (exception: Exception) {
            DeviceCodeLoginResult(
                null,
                MobileAuthFailure.transport(
                    MobileAuthEndpoint.DeviceCodeRequest,
                    safeTransportDiagnostic(exception),
                ),
            )
        }
        if (!started.succeeded || started.authorization == null) {
            val retainedSession = record.coordinator.hasSession()
            record.authState = if (retainedSession) {
                MobileFleetAuthState.Connected
            } else {
                MobileFleetAuthState.LoginRequired
            }
            record.stale = record.snapshot != null
            record.error = MobileFleetError(
                if (retainedSession) {
                    MobileFleetFailureKind.Offline
                } else {
                    MobileFleetFailureKind.AuthenticationRequired
                },
                started.failure?.safeMessage ?: "login could not be started",
            )
            publishSnapshot()
            return MobileFleetLoginStart(record.profileId, null, started.failure)
        }
        publishSnapshot()
        return MobileFleetLoginStart(record.profileId, started.authorization, null)
    }
    public suspend fun completeAccountLogin(
        profileId: String,
        authorization: DeviceCodeAuthorization,
    ): MobileFleetSnapshot {
        val record = findAccount(profileId) ?: return currentSnapshot()
        withAccountGate(profileId) {
            record.operationMutex.withLock {
                reloadRecordFromStore(record)
                record.authState = MobileFleetAuthState.Connecting
                val result = record.coordinator.completeDeviceCodeLogin(authorization)
                if (result.succeeded) {
                    record.authState = MobileFleetAuthState.Connected
                    record.error = null
                    record.stale = false
                    queryRecordLocked(record)
                    persistAccountState(profileId, record)
                } else {
                    val retainedSession = record.coordinator.hasSession()
                    record.authState = if (retainedSession) {
                        MobileFleetAuthState.Connected
                    } else {
                        MobileFleetAuthState.LoginRequired
                    }
                    record.error = MobileFleetError(
                        if (retainedSession) {
                            MobileFleetFailureKind.Offline
                        } else {
                            MobileFleetFailureKind.AuthenticationRequired
                        },
                        result.failure?.safeMessage ?: "login failed",
                    )
                    record.stale = record.snapshot != null
                }
            }
        }
        return publishSnapshot()
    }
    public suspend fun queryAccount(profileId: String): MobileFleetSnapshot {
        val record = findAccount(profileId) ?: return currentSnapshot()
        withAccountGate(profileId) {
            record.operationMutex.withLock {
                reloadRecordFromStore(record)
                queryRecordLocked(record)
                persistAccountState(profileId, record)
            }
        }
        return publishSnapshot()
    }
    public suspend fun refreshAccount(profileId: String): MobileFleetSnapshot {
        val record = findAccount(profileId) ?: return currentSnapshot()
        withAccountGate(profileId) {
            record.operationMutex.withLock {
                reloadRecordFromStore(record)
                record.authState = MobileFleetAuthState.Refreshing
                val refreshed = record.coordinator.refreshSession()
                if (!refreshed.succeeded) {
                    applyAuthFailure(record, refreshed.failure)
                } else {
                    record.lastSuccessfulRefreshAtUnixSeconds = currentUnixSeconds()
                    queryRecordLocked(record)
                }
                persistAccountState(profileId, record)
            }
        }
        return publishSnapshot()
    }
    public suspend fun queryAll(): MobileFleetSnapshot {
        val ids = accountsMutex.withLock { accounts.keys.toList() }
        coroutineScope {
            ids.map { profileId ->
                async { queryAccount(profileId) }
            }.awaitAll()
        }
        return publishSnapshot()
    }

    public suspend fun refreshAll(): MobileFleetSnapshot {
        val ids = accountsMutex.withLock { accounts.keys.toList() }
        coroutineScope {
            ids.map { profileId ->
                async { refreshAccount(profileId) }
            }.awaitAll()
        }
        return publishSnapshot()
    }

    /**
     * Drops a never-completed new login, or restores the previous state of an
     * existing profile. Device-code data is UI memory only and is never stored.
     */
    public suspend fun cancelAccountLogin(profileId: String): MobileFleetSnapshot {
        val record = findAccount(profileId) ?: return currentSnapshot()
        withAccountGate(profileId) {
            record.operationMutex.withLock {
                reloadRecordFromStore(record)
                if (!record.isPersisted && !record.coordinator.hasSession()) {
                    accountsMutex.withLock { accounts.remove(profileId) }
                    persistAccountState(profileId, null)
                    return@withLock
                }

                record.authState = if (record.coordinator.hasSession()) {
                    MobileFleetAuthState.Connected
                } else {
                    MobileFleetAuthState.LoginRequired
                }
                record.error = null
                record.stale = record.snapshot != null
                if (record.isPersisted) {
                    persistAccountState(profileId, record)
                }
            }
        }
        return publishSnapshot()
    }
    public suspend fun renameAccount(
        profileId: String,
        displayName: String,
    ): Boolean {
        val normalizedName = displayName.trim()
        if (normalizedName.isBlank() || normalizedName.length > 80) {
            return false
        }
        val record = findAccount(profileId) ?: return false
        withAccountGate(profileId) {
            record.operationMutex.withLock {
                reloadRecordFromStore(record)
                record.displayName = normalizedName
                persistAccountState(profileId, record)
            }
        }
        publishSnapshot()
        return true
    }
    public suspend fun logoutAccount(profileId: String): MobileFleetSnapshot {
        val record = findAccount(profileId) ?: return currentSnapshot()
        withAccountGate(profileId) {
            record.operationMutex.withLock {
                reloadRecordFromStore(record)
                record.coordinator.clearSession()
                record.authState = MobileFleetAuthState.LoginRequired
                record.stale = record.snapshot != null
                record.error = MobileFleetError(
                    MobileFleetFailureKind.AuthenticationRequired,
                    "login is required",
                )
                persistAccountState(profileId, record)
            }
        }
        return publishSnapshot()
    }
    public suspend fun removeAccount(profileId: String): MobileFleetSnapshot {
        val record = findAccount(profileId) ?: return currentSnapshot()
        withAccountGate(profileId) {
            record.operationMutex.withLock {
                record.coordinator.clearSession()
                accountsMutex.withLock { accounts.remove(profileId) }
                persistAccountState(profileId, null)
            }
        }
        return publishSnapshot()
    }
    private suspend fun <T> withAccountGate(
        profileId: String,
        action: suspend () -> T,
    ): T {
        val gate = processAccountGatesMutex.withLock {
            processAccountGates.getOrPut(profileId) { Mutex() }
        }
        return gate.withLock { action() }
    }

    private suspend fun queryRecordLocked(record: AccountRecord) {
        if (!record.coordinator.hasSession()) {
            record.authState = MobileFleetAuthState.LoginRequired
            record.error = MobileFleetError(
                MobileFleetFailureKind.AuthenticationRequired,
                "login is required",
            )
            record.stale = record.snapshot != null
            return
        }

        val result = record.coordinator.queryAccountFleet()
        if (result.succeeded && result.snapshot != null) {
            record.snapshot = result.snapshot
            record.stale = false
            record.authState = MobileFleetAuthState.Connected
            record.error = null
            record.lastSuccessfulQueryAtUnixSeconds = currentUnixSeconds()
            return
        }

        result.authFailure?.let { failure ->
            applyAuthFailure(record, failure)
            return
        }

        val usageFailure = result.usageFailure
        record.stale = record.snapshot != null
        record.authState = when (usageFailure?.kind) {
            DirectUsageFailureKind.Transport -> MobileFleetAuthState.Offline
            DirectUsageFailureKind.MalformedJson,
            DirectUsageFailureKind.Schema -> MobileFleetAuthState.ApiFailure
            DirectUsageFailureKind.MissingCredential,
            DirectUsageFailureKind.HttpUnauthorized,
            DirectUsageFailureKind.HttpNonSuccess,
            null -> MobileFleetAuthState.ApiFailure
        }
        record.error = MobileFleetError(
            kind = when (usageFailure?.kind) {
                DirectUsageFailureKind.Transport -> MobileFleetFailureKind.Offline
                DirectUsageFailureKind.MalformedJson,
                DirectUsageFailureKind.Schema -> MobileFleetFailureKind.ApiSchema
                else -> MobileFleetFailureKind.NoQuotaData
            },
            safeMessage = usageFailure?.safeMessage ?: "quota data unavailable",
        )
    }

    private fun applyAuthFailure(
        record: AccountRecord,
        failure: MobileAuthFailure?,
    ) {
        if (failure?.kind == MobileAuthFailureKind.MissingSession ||
            failure?.requiresReauthentication == true) {
            record.authState = MobileFleetAuthState.AuthenticationRequired
            record.error = MobileFleetError(
                MobileFleetFailureKind.AuthenticationRequired,
                failure.safeMessage,
            )
        } else {
            record.authState = MobileFleetAuthState.Offline
            record.error = MobileFleetError(
                MobileFleetFailureKind.Offline,
                failure?.safeMessage ?: "authentication transport failure",
            )
        }
        record.stale = record.snapshot != null
    }

    private suspend fun loadStoredState(): StoredFleetState? =
        processCredentialStoreGate.withLock { credentialStore.load() }

    /**
     * A foreground coordinator and an OS job can coexist in one process.
     * Reload the selected profile under the per-account gate so a rotated
     * refresh token from another coordinator is never reused.
     */
    private suspend fun reloadRecordFromStore(record: AccountRecord): Boolean {
        val stored = try {
            loadStoredState()
        } catch (_: CredentialStoreException) {
            accountsMutex.withLock {
                storageError = "secure credential store unavailable"
            }
            return false
        }
        val persisted = stored?.accounts?.firstOrNull {
            it.profileId == record.profileId
        }
        if (persisted == null) {
            if (record.isPersisted) {
                record.coordinator.clearSession()
                record.snapshot = null
                record.stale = false
                record.authState = MobileFleetAuthState.LoginRequired
                record.error = MobileFleetError(
                    MobileFleetFailureKind.AuthenticationRequired,
                    "login is required",
                )
            }
            return true
        }

        record.isPersisted = true
        record.displayName = persisted.displayName
        record.snapshot = persisted.latestSnapshot
        record.stale = persisted.latestSnapshot != null
        record.lastSuccessfulQueryAtUnixSeconds =
            persisted.lastSuccessfulQueryAtUnixSeconds
        record.lastSuccessfulRefreshAtUnixSeconds =
            persisted.lastSuccessfulRefreshAtUnixSeconds
        val session = persisted.toSessionOrNull()
        if (session == null) {
            record.coordinator.clearSession()
            record.authState = MobileFleetAuthState.LoginRequired
            record.error = if (persisted.hasCredential) {
                MobileFleetError(
                    MobileFleetFailureKind.AuthenticationRequired,
                    "stored session could not be restored; sign in again",
                )
            } else {
                null
            }
        } else {
            record.coordinator.installRestoredSession(session, persisted.latestSnapshot)
            record.authState = MobileFleetAuthState.Connected
            record.error = null
        }
        return true
    }

    /**
     * Merge one profile into the latest secure-store snapshot. Saving the
     * entire in-memory map would let a background coordinator overwrite
     * another account's freshly rotated credential.
     */
    private suspend fun persistAccountState(
        profileId: String,
        record: AccountRecord?,
    ) {
        val replacement = record?.toStoredAccount()
        try {
            processCredentialStoreGate.withLock {
                val current = credentialStore.load()
                val nextAccounts = current?.accounts.orEmpty()
                    .filterNot { it.profileId == profileId }
                    .let { existing ->
                        if (replacement == null) existing else existing + replacement
                    }
                val state = StoredFleetState(nextAccounts)
                if (state.accounts.isEmpty()) {
                    credentialStore.clear()
                } else {
                    credentialStore.save(state)
                }
            }
            accountsMutex.withLock {
                storageError = null
                record?.isPersisted = replacement != null
            }
        } catch (_: CredentialStoreException) {
            accountsMutex.withLock {
                storageError = "secure credential store unavailable"
            }
        }
    }
    private suspend fun findAccount(profileId: String): AccountRecord? =
        accountsMutex.withLock { accounts[profileId] }

    private fun newAccountCoordinator(): MobileAuthCoordinator =
        MobileAuthCoordinator(
            deviceCodeAuthClient = deviceCodeAuthClientFactory(),
            tokenRefreshClient = tokenRefreshClientFactory(),
            directUsageClient = directUsageClientFactory(),
        )

    private suspend fun publishSnapshot(): MobileFleetSnapshot {
        val snapshot = accountsMutex.withLock {
            MobileFleetSnapshot(
                accounts = accounts.values.map { it.toProjection() },
                storageError = storageError,
            )
        }
        snapshotPublisher.value = snapshot
        return snapshot
    }

    private companion object {
        val processAccountGatesMutex = Mutex()
        val processAccountGates = mutableMapOf<String, Mutex>()
        val processCredentialStoreGate = Mutex()
    }

    private class AccountRecord(
        val profileId: String,
        var displayName: String,
        val coordinator: MobileAuthCoordinator,
        var isPersisted: Boolean = false,
        var snapshot: FleetQuotaSnapshot? = null,
        var stale: Boolean = false,
        var lastSuccessfulQueryAtUnixSeconds: Long? = null,
        var lastSuccessfulRefreshAtUnixSeconds: Long? = null,
        var authState: MobileFleetAuthState = MobileFleetAuthState.LoginRequired,
        var error: MobileFleetError? = null,
    ) {
        val operationMutex = Mutex()

        fun toProjection(): MobileFleetAccount = MobileFleetAccount(
            profileId = profileId,
            displayName = displayName,
            authState = authState,
            snapshot = snapshot,
            isStale = stale,
            lastSuccessfulQueryAtUnixSeconds = lastSuccessfulQueryAtUnixSeconds,
            lastSuccessfulRefreshAtUnixSeconds = lastSuccessfulRefreshAtUnixSeconds,
            error = error,
        )

        fun toStoredAccount(): StoredFleetAccount {
            val session = coordinator.currentSession()
            return StoredFleetAccount(
                profileId = profileId,
                displayName = displayName,
                accessToken = session?.accessToken,
                refreshToken = session?.refreshToken,
                accountId = session?.accountId,
                accessTokenExpiresAtUnixSeconds =
                    session?.accessTokenExpiresAtUnixSeconds,
                latestSnapshot = snapshot,
                lastSuccessfulQueryAtUnixSeconds =
                    lastSuccessfulQueryAtUnixSeconds,
                lastSuccessfulRefreshAtUnixSeconds =
                    lastSuccessfulRefreshAtUnixSeconds,
            )
        }
    }
}

private fun StoredFleetAccount.toSessionOrNull(): MobileAuthSession? {
    if (!hasCredential) {
        return null
    }
    return runCatching {
        MobileAuthSession(
            accessToken = accessToken!!,
            refreshToken = refreshToken!!,
            accountId = accountId!!,
            accessTokenExpiresAtUnixSeconds = accessTokenExpiresAtUnixSeconds,
        )
    }.getOrNull()
}
