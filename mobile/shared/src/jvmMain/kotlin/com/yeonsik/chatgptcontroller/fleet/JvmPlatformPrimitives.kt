package com.yeonsik.chatgptcontroller.fleet

import java.util.UUID

public actual fun newStableProfileId(): String = UUID.randomUUID().toString()

public actual fun currentUnixSeconds(): Long =
    System.currentTimeMillis() / 1_000L

public actual fun platformCredentialStore(context: Any?): CredentialStore =
    JvmMemoryCredentialStore()

private class JvmMemoryCredentialStore : CredentialStore {
    private var state: StoredFleetState? = null

    override suspend fun load(): StoredFleetState? = state

    override suspend fun save(state: StoredFleetState) {
        this.state = state
    }

    override suspend fun clear() {
        state = null
    }
}
