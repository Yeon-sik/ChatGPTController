package com.yeonsik.chatgptcontroller.fleet

/**
 * M0 credential boundary.
 *
 * This type has no serialization, persistence, logging, or copy/export helper.
 * Callers must keep it in a local variable and clear their input controls when
 * the debug screen is dismissed.
 */
public class EphemeralFleetCredential(
    accessToken: String,
    accountId: String,
) {
    public val accessToken: String = accessToken.takeIf { it.isNotBlank() }
        ?: throw IllegalArgumentException("accessToken is required")
    public val accountId: String = accountId.takeIf { it.isNotBlank() }
        ?: throw IllegalArgumentException("accountId is required")

    override fun toString(): String =
        "EphemeralFleetCredential(accessToken=<redacted>, accountId=<redacted>)"
}
