package com.yeonsik.chatgptcontroller.fleet

import kotlinx.cinterop.BetaInteropApi
import kotlinx.cinterop.ExperimentalForeignApi
import kotlinx.cinterop.addressOf
import kotlinx.cinterop.alloc
import kotlinx.cinterop.memScoped
import kotlinx.cinterop.ptr
import kotlinx.cinterop.readBytes
import kotlinx.cinterop.reinterpret
import kotlinx.cinterop.usePinned
import kotlinx.cinterop.value
import platform.CoreFoundation.CFDataCreate
import platform.CoreFoundation.CFDataGetBytePtr
import platform.CoreFoundation.CFDataGetLength
import platform.CoreFoundation.CFDictionaryAddValue
import platform.CoreFoundation.CFDictionaryCreateMutable
import platform.CoreFoundation.CFDictionaryRef
import platform.CoreFoundation.CFMutableDictionaryRef
import platform.CoreFoundation.CFRelease
import platform.CoreFoundation.CFStringCreateWithCString
import platform.CoreFoundation.CFTypeRef
import platform.CoreFoundation.CFTypeRefVar
import platform.CoreFoundation.kCFStringEncodingUTF8
import platform.CoreFoundation.kCFTypeDictionaryKeyCallBacks
import platform.CoreFoundation.kCFTypeDictionaryValueCallBacks
import platform.CoreFoundation.kCFBooleanTrue
import platform.Security.SecItemAdd
import platform.Security.SecItemCopyMatching
import platform.Security.SecItemDelete
import platform.Security.SecItemUpdate
import platform.Security.errSecDuplicateItem
import platform.Security.errSecItemNotFound
import platform.Security.errSecSuccess
import platform.Security.kSecAttrAccessible
import platform.Security.kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly
import platform.Security.kSecAttrAccessGroup
import platform.Security.kSecAttrAccount
import platform.Security.kSecAttrService
import platform.Security.kSecClass
import platform.Security.kSecClassGenericPassword
import platform.Security.kSecMatchLimit
import platform.Security.kSecMatchLimitOne
import platform.Security.kSecReturnData
import platform.Security.kSecValueData

public actual fun platformCredentialStore(context: Any?): CredentialStore =
    IosKeychainCredentialStore()

/** Keychain generic-password item; the token payload never enters UserDefaults/files. */
@OptIn(ExperimentalForeignApi::class, BetaInteropApi::class)
internal class IosKeychainCredentialStore(private val privateGroup: String? = null) : CredentialStore {
    override suspend fun load(): StoredFleetState? {
        return try {
            val query = baseQuery(includeData = true)
            try {
                memScoped {
                    val result = alloc<CFTypeRefVar>()
                    val status = SecItemCopyMatching(query, result.ptr)
                    when (status) {
                        errSecItemNotFound -> null
                        errSecSuccess -> {
                            val data = result.value as? platform.CoreFoundation.CFDataRef
                                ?: throw CredentialStoreException()
                            try {
                                CredentialStoreCodec.decode(data.asUtf8String())
                            } finally {
                                CFRelease(data)
                            }
                        }
                        else -> throw CredentialStoreException()
                    }
                }
            } finally {
                CFRelease(query)
            }
        } catch (_: CredentialStoreException) {
            throw CredentialStoreException()
        } catch (_: Exception) {
            throw CredentialStoreException()
        }
    }

    override suspend fun save(state: StoredFleetState) {
        try {
            val payload = CredentialStoreCodec.encode(state).asCFData()
            try {
                val query = baseQuery(includeData = false)
                try {
                    val attributes = dataAttribute(payload)
                    try {
                        val updateStatus = SecItemUpdate(query, attributes)
                        if (updateStatus == errSecItemNotFound) {
                            val addQuery = baseQuery(includeData = false, data = payload)
                            try {
                                // A competing insert does not mean our rotated credentials were saved.
                                val status = when (val added = SecItemAdd(addQuery, null)) {
                                    errSecDuplicateItem -> SecItemUpdate(query, attributes)
                                    else -> added
                                }
                                if (status != errSecSuccess) {
                                    throw CredentialStoreException()
                                }
                            } finally {
                                CFRelease(addQuery)
                            }
                        } else if (updateStatus != errSecSuccess) {
                            throw CredentialStoreException()
                        }
                    } finally {
                        CFRelease(attributes)
                    }
                } finally {
                    CFRelease(query)
                }
            } finally {
                CFRelease(payload)
            }
        } catch (_: CredentialStoreException) {
            throw CredentialStoreException()
        } catch (_: Exception) {
            throw CredentialStoreException()
        }
    }

    override suspend fun clear() {
        try {
            val query = baseQuery(includeData = false)
            try {
                val status = SecItemDelete(query)
                if (status != errSecSuccess && status != errSecItemNotFound) {
                    throw CredentialStoreException()
                }
            } finally {
                CFRelease(query)
            }
        } catch (_: CredentialStoreException) {
            throw CredentialStoreException()
        } catch (_: Exception) {
            throw CredentialStoreException()
        }
    }

    private fun baseQuery(
        includeData: Boolean,
        data: CFTypeRef? = null,
    ): CFDictionaryRef {
        val query = CFDictionaryCreateMutable(
            null,
            0,
            kCFTypeDictionaryKeyCallBacks.ptr,
            kCFTypeDictionaryValueCallBacks.ptr,
        )!!
        val service = KEYCHAIN_SERVICE.asCFString()
            ?: throw CredentialStoreException()
        val account = KEYCHAIN_ACCOUNT.asCFString()
            ?: throw CredentialStoreException()
        try {
            CFDictionaryAddValue(query, kSecClass, kSecClassGenericPassword)
            CFDictionaryAddValue(query, kSecAttrService, service)
            CFDictionaryAddValue(query, kSecAttrAccount, account)
            if (includeData) {
                CFDictionaryAddValue(query, kSecReturnData, kCFBooleanTrue)
                CFDictionaryAddValue(query, kSecMatchLimit, kSecMatchLimitOne)
            }
            data?.let {
                CFDictionaryAddValue(query, kSecValueData, it)
                CFDictionaryAddValue(query, kSecAttrAccessible, kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly)
                scopeWrite(query)
            }
            return query
        } catch (error: Exception) {
            CFRelease(query)
            throw error
        } finally {
            CFRelease(service)
            CFRelease(account)
        }
    }

    private fun dataAttribute(data: CFTypeRef): CFDictionaryRef {
        val attributes = CFDictionaryCreateMutable(
            null,
            0,
            kCFTypeDictionaryKeyCallBacks.ptr,
            kCFTypeDictionaryValueCallBacks.ptr,
        )!!
        try {
            CFDictionaryAddValue(attributes, kSecValueData, data)
            CFDictionaryAddValue(attributes, kSecAttrAccessible, kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly)
            scopeWrite(attributes)
            return attributes
        } catch (error: Exception) {
            CFRelease(attributes)
            throw error
        }
    }

    // Keep the original selector for upgrades. Assign the host-only group on
    // insert or update, so an older saved profile moves on its next write.
    private fun scopeWrite(attributes: CFMutableDictionaryRef) {
        val name = privateGroup ?: return
        val group = name.asCFString() ?: throw CredentialStoreException()
        try {
            CFDictionaryAddValue(attributes, kSecAttrAccessGroup, group)
        } finally {
            CFRelease(group)
        }
    }

    private companion object {
        const val KEYCHAIN_SERVICE = "com.yeonsik.chatgptcontroller.mobile"
        const val KEYCHAIN_ACCOUNT = "fleet-credentials-v1"
    }
}

@OptIn(ExperimentalForeignApi::class, BetaInteropApi::class)
private fun String.asCFString(): CFTypeRef? =
    CFStringCreateWithCString(null, this, kCFStringEncodingUTF8)

@OptIn(ExperimentalForeignApi::class, BetaInteropApi::class)
private fun String.asCFData(): CFTypeRef {
    val bytes = encodeToByteArray()
    return bytes.usePinned { pinned ->
        if (bytes.isEmpty()) {
            CFDataCreate(null, null, 0)
        } else {
            CFDataCreate(null, pinned.addressOf(0).reinterpret(), bytes.size.toLong())
        }
    } ?: error("unable to create secure payload")
}

@OptIn(ExperimentalForeignApi::class, BetaInteropApi::class)
private fun platform.CoreFoundation.CFDataRef.asUtf8String(): String {
    val length = CFDataGetLength(this).toInt()
    val bytes = CFDataGetBytePtr(this) ?: throw CredentialStoreException()
    return bytes.readBytes(length).decodeToString()
}
