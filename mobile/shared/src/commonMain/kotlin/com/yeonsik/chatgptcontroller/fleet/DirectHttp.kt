package com.yeonsik.chatgptcontroller.fleet

/**
 * Small platform-neutral request value. Its string form is deliberately
 * redacted because headers contain the ephemeral bearer credential.
 */
public class DirectHttpRequest(
    public val method: String,
    public val url: String,
    headers: Map<String, String>,
    public val body: String? = null,
) {
    public val headers: Map<String, String> = headers.toMap()

    override fun toString(): String =
        "DirectHttpRequest(method=$method, url=$url, headers=<redacted>)"
}

/**
 * The response body is retained only for the duration of parsing. Do not add
 * a body-bearing toString or diagnostic formatter here.
 */
public class DirectHttpResponse(
    public val statusCode: Int,
    public val body: String,
) {
    override fun toString(): String =
        "DirectHttpResponse(statusCode=$statusCode, body=<redacted>)"
}

public interface DirectHttpEngine {
    public suspend fun execute(request: DirectHttpRequest): DirectHttpResponse
}

/** Platform-native HTTP is selected only by source-set actuals. */
public expect fun platformDirectHttpEngine(): DirectHttpEngine
