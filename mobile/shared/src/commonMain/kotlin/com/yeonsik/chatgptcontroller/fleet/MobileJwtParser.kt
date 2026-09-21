package com.yeonsik.chatgptcontroller.fleet

import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive

public data class MobileJwtClaims(
    public val accountId: String?,
    public val expiresAtUnixSeconds: Long?,
)

/** Minimal JWT payload reader used only for non-secret account/expiry claims. */
public object MobileJwtParser {
    private const val AuthClaimsKey = "https://api.openai.com/auth"
    private val json = Json { ignoreUnknownKeys = true }

    public fun parseIdToken(token: String): MobileJwtClaims? {
        val payload = decodePayload(token) ?: return null
        val auth = payload[AuthClaimsKey] as? JsonObject
        return MobileJwtClaims(
            accountId = auth?.stringValue("chatgpt_account_id"),
            expiresAtUnixSeconds = payload.longValue("exp"),
        )
    }

    public fun parseAccessTokenExpiry(token: String): Long? =
        decodePayload(token)?.longValue("exp")

    private fun decodePayload(token: String): JsonObject? {
        val parts = token.split('.')
        if (parts.size != 3 || parts.any { it.isEmpty() }) {
            return null
        }
        val payload = decodeBase64Url(parts[1]) ?: return null
        return runCatching { json.parseToJsonElement(payload).jsonObject }.getOrNull()
    }

    private fun JsonObject.stringValue(name: String): String? =
        (this[name] as? JsonPrimitive)?.content?.takeIf { it.isNotBlank() }

    private fun JsonObject.longValue(name: String): Long? =
        stringValue(name)?.toLongOrNull()

    private fun decodeBase64Url(value: String): String? {
        val output = ByteArray((value.length * 6 + 7) / 8)
        var outputIndex = 0
        var buffer = 0
        var bits = 0
        for (character in value) {
            val digit = when (character) {
                in 'A'..'Z' -> character.code - 'A'.code
                in 'a'..'z' -> character.code - 'a'.code + 26
                in '0'..'9' -> character.code - '0'.code + 52
                '-' -> 62
                '_' -> 63
                '=' -> break
                else -> return null
            }
            buffer = (buffer shl 6) or digit
            bits += 6
            if (bits >= 8) {
                bits -= 8
                output[outputIndex++] = ((buffer shr bits) and 0xff).toByte()
                buffer = buffer and ((1 shl bits) - 1)
            }
        }
        return output.copyOf(outputIndex).decodeToString()
    }
}