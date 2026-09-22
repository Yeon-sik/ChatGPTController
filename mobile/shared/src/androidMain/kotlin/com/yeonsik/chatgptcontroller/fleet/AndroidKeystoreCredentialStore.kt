package com.yeonsik.chatgptcontroller.fleet

import android.content.Context
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import android.util.Base64
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec
import java.security.KeyStore
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

public actual fun platformCredentialStore(context: Any?): FleetSecureStateStore {
    val applicationContext = (context as? Context)?.applicationContext
        ?: throw IllegalArgumentException("Android application context is required")
    return AndroidKeystoreCredentialStore(applicationContext)
}

/**
 * Stores only AES-GCM ciphertext in a private SharedPreferences file. The AES
 * key is non-exportable and is held by Android Keystore; no credential value is
 * written as plaintext to preferences, files, logs, or resources.
 */
private class AndroidKeystoreCredentialStore(
    context: Context,
) : FleetSecureStateStore {
    private val preferences = context.getSharedPreferences(
        PREFERENCES_NAME,
        Context.MODE_PRIVATE,
    )

    override suspend fun load(): StoredFleetState? = withContext(Dispatchers.IO) {
        try {
            val encoded = preferences.getString(PAYLOAD_KEY, null) ?: return@withContext null
            val payload = decrypt(encoded)
            CredentialStoreCodec.decode(payload)
        } catch (cancellation: CancellationException) {
            throw cancellation
        } catch (_: Exception) {
            throw CredentialStoreException()
        }
    }

    override suspend fun save(state: StoredFleetState) = withContext(Dispatchers.IO) {
        try {
            val encrypted = encrypt(CredentialStoreCodec.encode(state))
            check(preferences.edit().putString(PAYLOAD_KEY, encrypted).commit())
        } catch (cancellation: CancellationException) {
            throw cancellation
        } catch (_: Exception) {
            throw CredentialStoreException()
        }
    }

    override suspend fun clear() = withContext(Dispatchers.IO) {
        try {
            check(preferences.edit().remove(PAYLOAD_KEY).commit())
        } catch (cancellation: CancellationException) {
            throw cancellation
        } catch (_: Exception) {
            throw CredentialStoreException()
        }
    }

    private fun encrypt(payload: String): String {
        val cipher = Cipher.getInstance(TRANSFORMATION)
        cipher.init(Cipher.ENCRYPT_MODE, getOrCreateKey())
        val ciphertext = cipher.doFinal(payload.encodeToByteArray())
        val combined = ByteArray(cipher.iv.size + ciphertext.size)
        cipher.iv.copyInto(combined, destinationOffset = 0)
        ciphertext.copyInto(combined, destinationOffset = cipher.iv.size)
        return Base64.encodeToString(combined, Base64.NO_WRAP)
    }

    private fun decrypt(encoded: String): String {
        val combined = Base64.decode(encoded, Base64.NO_WRAP)
        require(combined.size > IV_LENGTH_BYTES)
        val iv = combined.copyOfRange(0, IV_LENGTH_BYTES)
        val ciphertext = combined.copyOfRange(IV_LENGTH_BYTES, combined.size)
        val cipher = Cipher.getInstance(TRANSFORMATION)
        cipher.init(Cipher.DECRYPT_MODE, getOrCreateKey(), GCMParameterSpec(TAG_LENGTH_BITS, iv))
        return cipher.doFinal(ciphertext).decodeToString()
    }

    private fun getOrCreateKey(): SecretKey {
        val keyStore = KeyStore.getInstance(ANDROID_KEYSTORE).apply { load(null) }
        val existing = keyStore.getKey(KEY_ALIAS, null) as? SecretKey
        if (existing != null) {
            return existing
        }

        val generator = KeyGenerator.getInstance(
            KeyProperties.KEY_ALGORITHM_AES,
            ANDROID_KEYSTORE,
        )
        generator.init(
            KeyGenParameterSpec.Builder(
                KEY_ALIAS,
                KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT,
            )
                .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
                .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE)
                .setUserAuthenticationRequired(false)
                .build(),
        )
        return generator.generateKey()
    }

    private companion object {
        const val ANDROID_KEYSTORE = "AndroidKeyStore"
        const val KEY_ALIAS = "mobile_fleet_credentials_v1"
        const val PREFERENCES_NAME = "mobile_fleet_secure_state"
        const val PAYLOAD_KEY = "encrypted_payload"
        const val TRANSFORMATION = "AES/GCM/NoPadding"
        const val IV_LENGTH_BYTES = 12
        const val TAG_LENGTH_BITS = 128
    }
}
