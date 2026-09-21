package com.yeonsik.chatgptcontroller.fleet

import java.net.HttpURLConnection
import java.net.URL

/** JVM actual exists so commonTest can be compiled/executed without Android. */
public actual fun platformDirectHttpEngine(): DirectHttpEngine = JvmDirectHttpEngine()

private class JvmDirectHttpEngine : DirectHttpEngine {
    override suspend fun execute(request: DirectHttpRequest): DirectHttpResponse {
        val connection = (URL(request.url).openConnection() as HttpURLConnection).apply {
            requestMethod = request.method
            connectTimeout = 15_000
            readTimeout = 15_000
            useCaches = false
            instanceFollowRedirects = false
            doOutput = request.body != null
            request.headers.forEach { (name, value) -> setRequestProperty(name, value) }
        }

        return try {
            request.body?.encodeToByteArray()?.let { body ->
                connection.outputStream.use { output -> output.write(body) }
            }
            val statusCode = connection.responseCode
            val stream = if (statusCode in 200..299) {
                connection.inputStream
            } else {
                connection.errorStream
            }
            val body = stream?.bufferedReader(Charsets.UTF_8)?.use { it.readText() } ?: ""
            DirectHttpResponse(statusCode, body)
        } finally {
            connection.disconnect()
        }
    }
}
