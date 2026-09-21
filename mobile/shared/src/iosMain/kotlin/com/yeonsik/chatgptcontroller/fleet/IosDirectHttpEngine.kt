package com.yeonsik.chatgptcontroller.fleet

import kotlinx.cinterop.BetaInteropApi
import kotlinx.cinterop.ExperimentalForeignApi
import kotlinx.cinterop.addressOf
import kotlinx.cinterop.usePinned
import kotlinx.coroutines.suspendCancellableCoroutine
import platform.Foundation.NSData
import platform.Foundation.NSError
import platform.Foundation.NSHTTPURLResponse
import platform.Foundation.NSMutableURLRequest
import platform.Foundation.NSString
import platform.Foundation.NSURL
import platform.Foundation.NSURLResponse
import platform.Foundation.NSURLRequestReloadIgnoringLocalCacheData
import platform.Foundation.NSURLSession
import platform.Foundation.NSURLSessionConfiguration
import platform.Foundation.NSUTF8StringEncoding
import platform.Foundation.create
import platform.Foundation.dataTaskWithRequest
import platform.Foundation.setHTTPBody
import platform.Foundation.setHTTPMethod
import platform.Foundation.setHTTPShouldHandleCookies
import platform.Foundation.setValue
import kotlin.coroutines.resume
import kotlin.coroutines.resumeWithException

@OptIn(ExperimentalForeignApi::class, BetaInteropApi::class)
public actual fun platformDirectHttpEngine(): DirectHttpEngine = IosDirectHttpEngine()

@OptIn(ExperimentalForeignApi::class, BetaInteropApi::class)
private class IosDirectHttpEngine : DirectHttpEngine {
    override suspend fun execute(request: DirectHttpRequest): DirectHttpResponse =
        suspendCancellableCoroutine { continuation ->
            val url = NSURL(string = request.url)

            val nativeRequest: NSMutableURLRequest = NSMutableURLRequest()
            nativeRequest.setURL(url)
            nativeRequest.setHTTPMethod(request.method)
            nativeRequest.setCachePolicy(NSURLRequestReloadIgnoringLocalCacheData)
            nativeRequest.setHTTPShouldHandleCookies(false)
            request.body?.let { nativeRequest.setHTTPBody(it.asUtf8Data()) }
            request.headers.forEach { (name, value) ->
                nativeRequest.setValue(value, forHTTPHeaderField = name)
            }
            val configuration = NSURLSessionConfiguration.ephemeralSessionConfiguration().apply {
                HTTPShouldSetCookies = false
                HTTPAdditionalHeaders = mapOf("Accept" to "application/json")
            }
            val session = NSURLSession.sessionWithConfiguration(configuration)
            val completionHandler: (NSData?, NSURLResponse?, NSError?) -> Unit = { data, response, error ->
                if (continuation.isActive) {
                    if (error != null) {
                        continuation.resumeWithException(Exception("iOS HTTP request failed"))
                    } else {
                        val httpResponse = response as? NSHTTPURLResponse
                        val statusCode = httpResponse?.statusCode?.toInt() ?: 0
                        continuation.resume(
                            DirectHttpResponse(
                                statusCode = statusCode,
                                body = data.asUtf8String(),
                            ),
                        )
                    }
                }
                session.invalidateAndCancel()
            }
            val task = session.dataTaskWithRequest(nativeRequest, completionHandler)

            continuation.invokeOnCancellation { task.cancel() }
            task.resume()
        }
}

@OptIn(ExperimentalForeignApi::class, BetaInteropApi::class)
private fun NSData?.asUtf8String(): String {
    if (this == null) {
        return ""
    }
    return NSString.create(this, NSUTF8StringEncoding) as String
}

@OptIn(ExperimentalForeignApi::class, BetaInteropApi::class)
private fun String.asUtf8Data(): NSData {
    val bytes = encodeToByteArray()
    if (bytes.isEmpty()) {
        return NSData()
    }
    return bytes.usePinned { pinned ->
        NSData.create(bytes = pinned.addressOf(0), length = bytes.size.toULong())
    }
}
