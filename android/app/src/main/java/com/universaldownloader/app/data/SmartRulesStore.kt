package com.universaldownloader.app.data

import android.content.Context
import com.universaldownloader.app.model.AudioFormatOption
import com.universaldownloader.app.model.DownloadOptions
import com.universaldownloader.app.model.QualityOption
import org.json.JSONArray
import org.json.JSONObject
import java.util.Locale
import java.util.UUID

data class SmartRoutingRule(
    val id: String = UUID.randomUUID().toString(),
    val name: String,
    val enabled: Boolean = true,
    val platforms: List<String> = emptyList(),
    val keywords: List<String> = emptyList(),
    val minDurationSec: Long? = null,
    val maxDurationSec: Long? = null,
    val audioOnly: Boolean = false,
    val qualityValue: String? = null, // e.g. "1080p", "720p", "480p", "best"
    val audioFormatValue: String? = null, // e.g. "mp3", "m4a", "opus", "flac"
) {
    fun matches(platform: String, title: String, durationSec: Long?): Boolean {
        if (!enabled) return false
        val platNorm = platform.trim().lowercase(Locale.US)
        val titleNorm = title.trim().lowercase(Locale.US)

        if (platforms.isNotEmpty()) {
            val hit = platforms.any { p ->
                val pn = p.trim().lowercase(Locale.US)
                pn.isNotBlank() && (platNorm.contains(pn) || pn.contains(platNorm))
            }
            if (!hit) return false
        }

        if (keywords.isNotEmpty()) {
            val hit = keywords.any { k ->
                val kn = k.trim().lowercase(Locale.US)
                kn.isNotBlank() && titleNorm.contains(kn)
            }
            if (!hit) return false
        }

        if (minDurationSec != null) {
            if (durationSec == null || durationSec < minDurationSec) return false
        }
        if (maxDurationSec != null) {
            if (durationSec == null || durationSec > maxDurationSec) return false
        }
        return true
    }

    val conditionSummary: String
        get() {
            val parts = mutableListOf<String>()
            if (platforms.isNotEmpty()) parts.add("Platforms: ${platforms.joinToString(", ")}")
            if (keywords.isNotEmpty()) parts.add("Keywords: ${keywords.joinToString(", ")}")
            if (minDurationSec != null) parts.add("≥ ${minDurationSec}s")
            if (maxDurationSec != null) parts.add("≤ ${maxDurationSec}s")
            return if (parts.isEmpty()) "All downloads" else parts.joinToString(" • ")
        }

    val actionSummary: String
        get() {
            val parts = mutableListOf<String>()
            if (audioOnly) parts.add("Audio Only")
            if (!qualityValue.isNullOrBlank()) parts.add("Quality: $qualityValue")
            if (!audioFormatValue.isNullOrBlank()) parts.add(audioFormatValue.uppercase(Locale.US))
            return if (parts.isEmpty()) "No override" else parts.joinToString(" → ")
        }
}

class SmartRulesStore(context: Context) {
    private val prefs = context.getSharedPreferences("ud_smart_rules", Context.MODE_PRIVATE)

    fun getDefaultRules(): List<SmartRoutingRule> = listOf(
        SmartRoutingRule(
            name = "Audio Streaming Auto-MP3",
            enabled = true,
            platforms = listOf("soundcloud", "bandcamp", "mixcloud", "spotify"),
            audioOnly = true,
            audioFormatValue = "mp3",
        ),
        SmartRoutingRule(
            name = "Long Podcasts -> 720p",
            enabled = true,
            keywords = listOf("podcast", "lecture", "interview"),
            minDurationSec = 1800L,
            qualityValue = "720p",
        ),
    )

    fun loadRules(): List<SmartRoutingRule> {
        val raw = prefs.getString("rules_json", null) ?: return getDefaultRules()
        return runCatching {
            val arr = JSONArray(raw)
            val list = mutableListOf<SmartRoutingRule>()
            for (i in 0 until arr.length()) {
                val o = arr.optJSONObject(i) ?: continue
                val plats = mutableListOf<String>()
                o.optJSONArray("platforms")?.let { pa ->
                    for (j in 0 until pa.length()) {
                        pa.optString(j)?.takeIf { it.isNotBlank() }?.let { plats.add(it) }
                    }
                }
                val kws = mutableListOf<String>()
                o.optJSONArray("keywords")?.let { ka ->
                    for (j in 0 until ka.length()) {
                        ka.optString(j)?.takeIf { it.isNotBlank() }?.let { kws.add(it) }
                    }
                }
                list.add(
                    SmartRoutingRule(
                        id = o.optString("id").ifBlank { UUID.randomUUID().toString() },
                        name = o.optString("name", "Rule"),
                        enabled = o.optBoolean("enabled", true),
                        platforms = plats,
                        keywords = kws,
                        minDurationSec = if (o.has("min_duration") && !o.isNull("min_duration")) o.optLong("min_duration") else null,
                        maxDurationSec = if (o.has("max_duration") && !o.isNull("max_duration")) o.optLong("max_duration") else null,
                        audioOnly = o.optBoolean("audio_only", false),
                        qualityValue = o.optString("quality", "").ifBlank { null },
                        audioFormatValue = o.optString("audio_format", "").ifBlank { null },
                    )
                )
            }
            list
        }.getOrElse { getDefaultRules() }
    }

    fun saveRules(rules: List<SmartRoutingRule>) {
        val arr = JSONArray()
        rules.forEach { r ->
            val obj = JSONObject().apply {
                put("id", r.id)
                put("name", r.name)
                put("enabled", r.enabled)
                put("platforms", JSONArray(r.platforms))
                put("keywords", JSONArray(r.keywords))
                put("min_duration", r.minDurationSec ?: JSONObject.NULL)
                put("max_duration", r.maxDurationSec ?: JSONObject.NULL)
                put("audio_only", r.audioOnly)
                put("quality", r.qualityValue ?: "")
                put("audio_format", r.audioFormatValue ?: "")
            }
            arr.put(obj)
        }
        prefs.edit().putString("rules_json", arr.toString()).apply()
    }

    fun applyRules(
        rules: List<SmartRoutingRule>,
        platform: String,
        title: String,
        durationSec: Long?,
        baseOptions: DownloadOptions,
    ): Pair<DownloadOptions, List<String>> {
        var opts = baseOptions
        val matchedNames = mutableListOf<String>()
        for (rule in rules) {
            if (rule.matches(platform, title, durationSec)) {
                matchedNames.add(rule.name)
                if (rule.audioOnly) {
                    opts = opts.copy(quality = QualityOption.AUDIO_MP3)
                } else if (!rule.qualityValue.isNullOrBlank()) {
                    val q = QualityOption.entries.firstOrNull { it.value.equals(rule.qualityValue, ignoreCase = true) }
                    if (q != null) opts = opts.copy(quality = q)
                }
                if (!rule.audioFormatValue.isNullOrBlank()) {
                    val af = AudioFormatOption.entries.firstOrNull { it.value.equals(rule.audioFormatValue, ignoreCase = true) }
                    if (af != null) opts = opts.copy(audioFormat = af)
                }
            }
        }
        return opts to matchedNames
    }
}
