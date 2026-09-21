package com.yeonsik.chatgptcontroller.fleet

import java.net.HttpURLConnection
import java.net.URL
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

public actual fun platformDirectHttpEngine(): DirectHttpEngine = AndroidDirectHttpEngine()

private class AndroidDirectHttpEngine : DirectHttpEngine {
    override suspend fun execute(request: DirectHttpRequest): DirectHttpResponse =
        withContext(Dispatchers.IO) {
            val connection = (URL(request.url).openConnection() as HttpURLConnection).apply {
                requestMethod = request.method
                connectTimeout = 15_000
                readTimeout = 15_000
                useCaches = false
                instanceFollowRedirects = false
                doOutput = request.body != null
                request.headers.forEach { (name, value) ->
                    setRequestProperty(name, value)
                }
            }

            try {
                request.body?.encodeToByteArray()?.let { body ->
                    connection.outputStream.use { output -> output.write(body) }
                }
                val statusCode = connection.responseCode
                val stream = if (statusCode in 200..299) {
                    connection.inputStream
                } else {
                    connection.errorStream
                }
                val body = stream?.bufferedReader(Charsets.UTF_8)?.use { it.readText() }
                    ?: ""
                DirectHttpResponse(statusCode = statusCode, body = body)
            } finally {
                connection.disconnect()
            }
        }
}
