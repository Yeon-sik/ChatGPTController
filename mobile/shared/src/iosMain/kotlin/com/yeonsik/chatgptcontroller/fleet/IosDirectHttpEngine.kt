package com.yeonsik.chatgptcontroller.fleet

import kotlinx.cinterop.BetaInteropApi
import kotlinx.cinterop.ByteVar
import kotlinx.cinterop.ExperimentalForeignApi
import kotlinx.cinterop.addressOf
import kotlinx.cinterop.readBytes
import kotlinx.cinterop.reinterpret
import kotlinx.cinterop.usePinned
import kotlinx.coroutines.suspendCancellableCoroutine
import platform.Foundation.*
import platform.darwin.NSObject
import kotlin.coroutines.resume
import kotlin.coroutines.resumeWithException

@OptIn(ExperimentalForeignApi::class, BetaInteropApi::class)
public actual fun platformDirectHttpEngine(): DirectHttpEngine = IosDirectHttpEngine()

// The API requests carry credentials. Only the explicitly opened browser handles navigation.
@OptIn(ExperimentalForeignApi::class, BetaInteropApi::class)
private class RefuseRedirects : NSObject(), NSURLSessionTaskDelegateProtocol {
    override fun URLSession(
        session: NSURLSession,
        task: NSURLSessionTask,
        willPerformHTTPRedirection: NSHTTPURLResponse,
        newRequest: NSURLRequest,
        completionHandler: (NSURLRequest?) -> Unit,
    ) {
        completionHandler(null)
    }
}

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
                HTTPCookieStorage = null
                URLCredentialStorage = null
                URLCache = null
                timeoutIntervalForRequest = 30.0
                timeoutIntervalForResource = 45.0
            }
            val session = NSURLSession.sessionWithConfiguration(configuration, RefuseRedirects(), null)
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

            continuation.invokeOnCancellation {
                task.cancel()
                session.invalidateAndCancel()
            }
            task.resume()
        }
}

@OptIn(ExperimentalForeignApi::class, BetaInteropApi::class)
private fun NSData?.asUtf8String(): String {
    if (this == null || length == 0uL || length > Int.MAX_VALUE.toULong()) return ""
    return bytes?.reinterpret<ByteVar>()?.readBytes(length.toInt())?.decodeToString().orEmpty()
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
