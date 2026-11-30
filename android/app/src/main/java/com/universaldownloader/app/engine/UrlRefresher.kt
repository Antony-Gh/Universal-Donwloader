package com.universaldownloader.app.engine

import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.net.HttpURLConnection
import java.net.URI
import java.net.URL
import java.util.Locale

data class UrlProbeResult(
    val isValid: Boolean,
    val statusCode: Int = 0,
    val contentLength: Long? = null,
    val acceptsRanges: Boolean = false,
    val errorMessage: String? = null,
)

object UrlRefresher {

    suspend fun probeNewUrl(
        newUrl: String,
        expectedSize: Long? = null,
    ): UrlProbeResult = withContext(Dispatchers.IO) {
        val trimmed = newUrl.trim()
        if (trimmed.isBlank() || (!trimmed.startsWith("http://") && !trimmed.startsWith("https://"))) {
            return@withContext UrlProbeResult(false, errorMessage = "Invalid or malformed URL.")
        }

        try {
            val url = URL(trimmed)
            val conn = (url.openConnection() as HttpURLConnection).apply {
                requestMethod = "HEAD"
                instanceFollowRedirects = true
                connectTimeout = 10_000
                readTimeout = 10_000
                setRequestProperty(
                    "User-Agent",
                    "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36",
                )
            }

            var code = conn.responseCode
            // Fallback to GET with Range 0-0 if HEAD is disallowed (HTTP 405)
            if (code == 405) {
                conn.disconnect()
                val getConn = (url.openConnection() as HttpURLConnection).apply {
                    requestMethod = "GET"
                    instanceFollowRedirects = true
                    connectTimeout = 10_000
                    readTimeout = 10_000
                    setRequestProperty("Range", "bytes=0-0")
                    setRequestProperty(
                        "User-Agent",
                        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36",
                    )
                }
                code = getConn.responseCode
                val cl = getConn.contentLengthLong.takeIf { it > 0 }
                val acceptRanges = getConn.getHeaderField("Accept-Ranges")?.contains("bytes", ignoreCase = true) == true
                getConn.disconnect()
                return@withContext evaluateProbe(code, cl, acceptRanges, expectedSize)
            }

            val cl = conn.contentLengthLong.takeIf { it > 0 }
            val acceptRanges = conn.getHeaderField("Accept-Ranges")?.contains("bytes", ignoreCase = true) == true
            conn.disconnect()
            return@withContext evaluateProbe(code, cl, acceptRanges, expectedSize)
        } catch (ex: Exception) {
            return@withContext UrlProbeResult(false, errorMessage = ex.message ?: "Failed to connect to server.")
        }
    }

    private fun evaluateProbe(
        code: Int,
        contentLength: Long?,
        acceptRanges: Boolean,
        expectedSize: Long?,
    ): UrlProbeResult {
        if (code in 200..299) {
            if (expectedSize != null && expectedSize > 0 && contentLength != null && contentLength > 0 && contentLength != expectedSize) {
                return UrlProbeResult(
                    isValid = false,
                    statusCode = code,
                    contentLength = contentLength,
                    errorMessage = "File size mismatch (expected $expectedSize bytes, server reported $contentLength bytes).",
                )
            }
            return UrlProbeResult(
                isValid = true,
                statusCode = code,
                contentLength = contentLength,
                acceptsRanges = acceptRanges,
            )
        }
        return UrlProbeResult(
            isValid = false,
            statusCode = code,
            errorMessage = "Server returned HTTP error $code.",
        )
    }
}
