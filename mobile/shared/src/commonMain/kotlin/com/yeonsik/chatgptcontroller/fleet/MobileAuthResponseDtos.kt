package com.yeonsik.chatgptcontroller.fleet

import kotlinx.serialization.KSerializer
import kotlinx.serialization.SerialName
import kotlinx.serialization.Serializable
import kotlinx.serialization.SerializationException
import kotlinx.serialization.descriptors.PrimitiveKind
import kotlinx.serialization.descriptors.PrimitiveSerialDescriptor
import kotlinx.serialization.descriptors.SerialDescriptor
import kotlinx.serialization.encoding.Decoder
import kotlinx.serialization.encoding.Encoder
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive

private object StringLongSerializer : KSerializer<Long> {
    override val descriptor: SerialDescriptor =
        PrimitiveSerialDescriptor("StringLong", PrimitiveKind.STRING)

    override fun deserialize(decoder: Decoder): Long =
        decoder.decodeString().trim().toLongOrNull()
            ?: throw SerializationException("invalid interval")

    override fun serialize(encoder: Encoder, value: Long): Unit =
        encoder.encodeString(value.toString())
}

@Serializable
internal data class DeviceUserCodeResponseDto(
    @SerialName("device_auth_id") val deviceAuthId: String,
    @SerialName("user_code") val userCode: String? = null,
    @SerialName("usercode") val legacyUserCode: String? = null,
    @SerialName("interval")
    @Serializable(with = StringLongSerializer::class)
    val intervalSeconds: Long = 0L,
) {
    val normalizedUserCode: String?
        get() = userCode ?: legacyUserCode
}

@Serializable
internal data class DeviceTokenPollResponseDto(
    @SerialName("authorization_code") val authorizationCode: String,
    @SerialName("code_challenge") val codeChallenge: String,
    @SerialName("code_verifier") val codeVerifier: String,
)

@Serializable
internal data class OAuthTokenResponseDto(
    @SerialName("id_token") val idToken: String? = null,
    @SerialName("access_token") val accessToken: String? = null,
    @SerialName("refresh_token") val refreshToken: String? = null,
)

internal object MobileAuthResponseParser {
    private val json = Json {
        ignoreUnknownKeys = true
        explicitNulls = false
        isLenient = false
    }

    fun parseDeviceUserCode(body: String): DeviceUserCodeResponseDto =
        json.decodeFromString(body)

    fun parseDeviceTokenPoll(body: String): DeviceTokenPollResponseDto =
        json.decodeFromString(body)

    fun parseOAuthToken(body: String): OAuthTokenResponseDto =
        json.decodeFromString(body)

    fun parseOAuthErrorCode(body: String): String? = runCatching {
        val root = json.parseToJsonElement(body).jsonObject
        val error = root["error"]
        when (error) {
            is JsonPrimitive -> error.content
            is JsonObject -> error["code"]?.jsonPrimitive?.content
            else -> null
        } ?: root["code"]?.jsonPrimitive?.content
    }.getOrNull()
}