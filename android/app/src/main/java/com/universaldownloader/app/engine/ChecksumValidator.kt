package com.universaldownloader.app.engine

import java.io.File
import java.io.FileInputStream
import java.security.MessageDigest
import java.util.Locale

data class ChecksumValidationResult(
    val matches: Boolean,
    val computedHash: String,
    val algorithm: String,
    val expectedHash: String,
)

object ChecksumValidator {

    private val HEX_REGEX = Regex("""\b([a-fA-F0-9]{32,128})\b""")

    fun deduceAlgorithm(hash: String): String? {
        val clean = hash.trim().lowercase(Locale.US)
        return when (clean.length) {
            64 -> "SHA-256"
            32 -> "MD5"
            40 -> "SHA-1"
            128 -> "SHA-512"
            else -> null
        }
    }

    fun detectClipboardHash(text: String?): Pair<String, String>? {
        if (text.isNullOrBlank() || text.length > 500) return null
        val match = HEX_REGEX.find(text) ?: return null
        val hash = match.groupValues[1].lowercase(Locale.US)
        val algo = deduceAlgorithm(hash) ?: return null
        return hash to algo
    }

    fun verifyFileHash(file: File, expectedHash: String, algorithm: String? = null): ChecksumValidationResult {
        if (!file.exists() || !file.isFile) {
            return ChecksumValidationResult(false, "", "UNKNOWN", expectedHash)
        }

        val cleanExpected = expectedHash.trim().lowercase(Locale.US)
        val algo = algorithm?.uppercase(Locale.US) ?: deduceAlgorithm(cleanExpected)
            ?: return ChecksumValidationResult(false, "", "UNKNOWN", cleanExpected)

        return try {
            val digest = MessageDigest.getInstance(algo)
            FileInputStream(file).use { fis ->
                val buffer = ByteArray(8192)
                var bytesRead: Int
                while (fis.read(buffer).also { bytesRead = it } != -1) {
                    digest.update(buffer, 0, bytesRead)
                }
            }
            val computedBytes = digest.digest()
            val computedHex = computedBytes.joinToString("") { "%02x".format(it) }
            val matches = computedHex.equals(cleanExpected, ignoreCase = true)
            ChecksumValidationResult(matches, computedHex, algo, cleanExpected)
        } catch (_: Exception) {
            ChecksumValidationResult(false, "", algo, cleanExpected)
        }
    }
}
