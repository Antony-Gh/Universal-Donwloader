using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace UniversalDownloader.Core.Models;

public record ProfileInfoItemModel
{
    [JsonPropertyName("label")]
    public string Label { get; init; } = string.Empty;

    [JsonPropertyName("value")]
    public string Value { get; init; } = string.Empty;

    [JsonPropertyName("copy_value")]
    public string? CopyValue { get; init; }

    public string EffectiveCopyValue => string.IsNullOrWhiteSpace(CopyValue) ? Value : CopyValue;
    public string DisplayText => $"{Label}: {Value}";
}

public record PlaylistEntryModel
{
    [JsonPropertyName("index")]
    public int Index { get; init; }

    [JsonPropertyName("id")]
    public string Id { get; init; } = string.Empty;

    [JsonPropertyName("url")]
    public string Url { get; init; } = string.Empty;

    [JsonPropertyName("title")]
    public string Title { get; init; } = string.Empty;

    [JsonPropertyName("uploader")]
    public string Uploader { get; init; } = string.Empty;

    [JsonPropertyName("duration")]
    public double? Duration { get; init; }

    [JsonPropertyName("duration_string")]
    public string? DurationString { get; init; }

    [JsonPropertyName("thumbnail")]
    public string? Thumbnail { get; init; }

    [JsonPropertyName("channel_avatar")]
    public string? ChannelAvatar { get; init; }

    [JsonPropertyName("view_count")]
    public long? ViewCount { get; init; }

    [JsonPropertyName("filesize")]
    public long? Filesize { get; init; }

    [JsonPropertyName("filesize_approx")]
    public long? FilesizeApprox { get; init; }

    [JsonPropertyName("qualities")]
    public List<string> Qualities { get; init; } = new();

    [JsonPropertyName("codecs")]
    public List<string> Codecs { get; init; } = new();

    [JsonPropertyName("is_profile")]
    public bool IsProfile { get; init; }

    public string DurationFormatted
    {
        get
        {
            if (!string.IsNullOrEmpty(DurationString)) return DurationString;
            if (Duration.HasValue && Duration.Value > 0)
            {
                var ts = TimeSpan.FromSeconds(Duration.Value);
                return ts.TotalHours >= 1 ? ts.ToString(@"h\:mm\:ss") : ts.ToString(@"m\:ss");
            }
            return "";
        }
    }
}

public record MediaMetadataModel
{
    [JsonPropertyName("url")]
    public string Url { get; init; } = string.Empty;

    [JsonPropertyName("platform")]
    public string Platform { get; init; } = string.Empty;

    [JsonPropertyName("title")]
    public string Title { get; init; } = string.Empty;

    [JsonPropertyName("uploader")]
    public string Uploader { get; init; } = string.Empty;

    [JsonPropertyName("duration")]
    public double? Duration { get; init; }

    [JsonPropertyName("duration_string")]
    public string? DurationString { get; init; }

    [JsonPropertyName("thumbnail")]
    public string? Thumbnail { get; init; }

    [JsonPropertyName("channel_avatar")]
    public string? ChannelAvatar { get; init; }

    [JsonPropertyName("view_count")]
    public long? ViewCount { get; init; }

    [JsonPropertyName("filesize")]
    public long? Filesize { get; init; }

    [JsonPropertyName("filesize_approx")]
    public long? FilesizeApprox { get; init; }

    [JsonPropertyName("description")]
    public string? Description { get; init; }

    [JsonPropertyName("upload_date")]
    public string? UploadDate { get; init; }

    [JsonPropertyName("is_playlist")]
    public bool IsPlaylist { get; init; }

    [JsonPropertyName("playlist_count")]
    public int PlaylistCount { get; init; }

    [JsonPropertyName("qualities")]
    public List<string> Qualities
    {
        get => _qualities ??= new();
        init => _qualities = value ?? new();
    }
    private List<string>? _qualities;

    [JsonPropertyName("codecs")]
    public List<string> Codecs
    {
        get => _codecs ??= new();
        init => _codecs = value ?? new();
    }
    private List<string>? _codecs;

    [JsonPropertyName("formats")]
    public List<FormatInfoModel> Formats
    {
        get => _formats ??= new();
        init => _formats = value ?? new();
    }
    private List<FormatInfoModel>? _formats;

    [JsonPropertyName("is_profile")]
    public bool IsProfile { get; init; }

    [JsonPropertyName("entries")]
    public List<PlaylistEntryModel> Entries
    {
        get => _entries ??= new();
        init => _entries = value ?? new();
    }
    private List<PlaylistEntryModel>? _entries;

    [JsonPropertyName("profile_locked")]
    public bool ProfileLocked { get; init; }

    [JsonPropertyName("profile_notice")]
    public string? ProfileNotice { get; init; }

    [JsonPropertyName("profile_id")]
    public string? ProfileId { get; init; }

    [JsonPropertyName("bio")]
    public string? Bio { get; init; }

    [JsonPropertyName("is_verified")]
    public bool IsVerified { get; init; }

    [JsonPropertyName("profile_info")]
    public List<ProfileInfoItemModel> ProfileInfo
    {
        get => _profileInfo ??= new();
        init => _profileInfo = value ?? new();
    }
    private List<ProfileInfoItemModel>? _profileInfo;

    public bool HasAudioAvailable =>
        (Formats?.Count > 0 && Formats.Exists(f => f.HasAudio))
        || (Qualities?.Exists(q => !string.IsNullOrWhiteSpace(q) && q.Contains("Audio", StringComparison.OrdinalIgnoreCase)) == true);

    public string DurationFormatted
    {
        get
        {
            if (!string.IsNullOrEmpty(DurationString)) return DurationString;
            if (Duration.HasValue && Duration.Value > 0)
            {
                var ts = TimeSpan.FromSeconds(Duration.Value);
                return ts.TotalHours >= 1 ? ts.ToString(@"h\:mm\:ss") : ts.ToString(@"m\:ss");
            }
            return "";
        }
    }

    public string UploadDateFormatted
    {
        get
        {
            if (string.IsNullOrWhiteSpace(UploadDate)) return "";
            var raw = UploadDate.Trim();
            if (raw.Length == 8 &&
                DateTime.TryParseExact(raw, "yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var dt))
            {
                return dt.ToString("MMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture);
            }
            return raw;
        }
    }

    public string ViewCountFormatted
    {
        get
        {
            if (!ViewCount.HasValue) return "";
            var v = ViewCount.Value;
            if (v >= 1_000_000_000) return $"{v / 1_000_000_000.0:0.#}B views";
            if (v >= 1_000_000) return $"{v / 1_000_000.0:0.#}M views";
            if (v >= 1_000) return $"{v / 1_000.0:0.#}K views";
            return $"{v} views";
        }
    }

    public static long GetEstimatedBitrateBytesPerSecond(string quality)
    {
        var q = (quality ?? string.Empty).ToLowerInvariant();
        if (q.Contains("audio") || q.Contains("mp3")) return 24_000L;
        if (q.Contains("4320") || q.Contains("8k")) return 5_000_000L;
        if (q.Contains("2160") || q.Contains("4k")) return 2_500_000L;
        if (q.Contains("1440") || q.Contains("2k")) return 1_250_000L;
        if (q.Contains("1080")) return 562_500L;
        if (q.Contains("720")) return 275_000L;
        if (q.Contains("480")) return 137_500L;
        if (q.Contains("360")) return 75_000L;
        return 562_500L;
    }

    public static (long? Bytes, bool IsApprox) EstimateSingleItemBytes(
        MediaMetadataModel metadata,
        IReadOnlyList<FormatInfoModel>? formats,
        string? qualityStr,
        string? codecStr)
    {
        var q = qualityStr ?? "Best";
        bool isAudio = q.Contains("Audio", StringComparison.OrdinalIgnoreCase) ||
                       q.Contains("MP3", StringComparison.OrdinalIgnoreCase);
        bool isBest = q.StartsWith("Best", StringComparison.OrdinalIgnoreCase);

        long bytesPerSec = GetEstimatedBitrateBytesPerSecond(q);

        var codec = codecStr ?? "";
        double codecFactor = 1.0;
        if (codec.Contains("AV1", StringComparison.OrdinalIgnoreCase)) codecFactor = 0.70;
        else if (codec.Contains("VP9", StringComparison.OrdinalIgnoreCase)) codecFactor = 0.85;

        var activeFormats = formats != null && formats.Count > 0 ? formats : metadata.Formats;
        double? duration = metadata.Duration;

        static bool MatchesCodec(FormatInfoModel f, string codecPreference)
        {
            if (string.IsNullOrWhiteSpace(codecPreference) || codecPreference.StartsWith("Default", StringComparison.OrdinalIgnoreCase))
                return false;
            var token = codecPreference.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
            if (token.Contains("H.264", StringComparison.OrdinalIgnoreCase) || token.Contains("AVC", StringComparison.OrdinalIgnoreCase))
                return f.VCodec.Contains("avc", StringComparison.OrdinalIgnoreCase) || f.VCodec.Contains("h264", StringComparison.OrdinalIgnoreCase);
            if (token.Contains("AV1", StringComparison.OrdinalIgnoreCase))
                return f.VCodec.Contains("av01", StringComparison.OrdinalIgnoreCase) || f.VCodec.Contains("av1", StringComparison.OrdinalIgnoreCase);
            return f.VCodec.Contains(token, StringComparison.OrdinalIgnoreCase);
        }

        long? BestAudioOnlyBytes()
        {
            if (activeFormats == null || activeFormats.Count == 0) return null;
            return activeFormats
                .Where(f => f.HasAudio && !f.HasVideo)
                .Select(f => f.EstimateBytes(duration))
                .Where(b => b is > 0)
                .OrderByDescending(b => b!.Value)
                .FirstOrDefault();
        }

        int maxVideoHeight = 0;

        // 1. Prefer exact or tbr-derived stream sizes from format list
        if (activeFormats != null && activeFormats.Count > 0)
        {
            if (isAudio)
            {
                var audioBytes = BestAudioOnlyBytes();
                if (audioBytes is > 0)
                    return (audioBytes, false);
            }
            else if (isBest)
            {
                var videoStreams = activeFormats.Where(f => f.HasVideo && !f.IsImage).ToList();
                if (videoStreams.Count > 0)
                {
                    var codecFiltered = !string.IsNullOrWhiteSpace(codec) && !codec.StartsWith("Default", StringComparison.OrdinalIgnoreCase)
                        ? videoStreams.Where(f => MatchesCodec(f, codec)).ToList()
                        : videoStreams;
                    if (codecFiltered.Count == 0) codecFiltered = videoStreams;

                    maxVideoHeight = codecFiltered.Max(f => f.Height ?? 0);
                    var topTier = maxVideoHeight > 0
                        ? codecFiltered.Where(f => (f.Height ?? 0) == maxVideoHeight).ToList()
                        : codecFiltered;

                    var chosen = topTier
                        .Where(f => (f.EstimateBytes(duration) ?? 0) > 0)
                        .OrderByDescending(f => f.Fps ?? 0)
                        .ThenByDescending(f => f.EstimateBytes(duration) ?? 0)
                        .FirstOrDefault();

                    if (chosen != null)
                    {
                        long streamSize = chosen.EstimateBytes(duration)!.Value;
                        if (!chosen.HasAudio)
                        {
                            var audioBytes = BestAudioOnlyBytes();
                            if (audioBytes is > 0)
                                streamSize += audioBytes.Value;
                        }
                        return (streamSize, true);
                    }
                }
            }
            else
            {
                var numStr = new string(q.Where(char.IsDigit).ToArray());
                if (int.TryParse(numStr, out var targetHeight) && targetHeight > 0)
                {
                    var matchingStreams = activeFormats
                        .Where(f => f.HasVideo && f.Height.HasValue && Math.Abs(f.Height.Value - targetHeight) <= 40 && (f.EstimateBytes(duration) ?? 0) > 0)
                        .OrderByDescending(f => f.Fps ?? 0)
                        .ThenByDescending(f => f.EstimateBytes(duration) ?? 0)
                        .ToList();
                    if (matchingStreams.Count > 0)
                    {
                        var stream = matchingStreams.FirstOrDefault(f => MatchesCodec(f, codec))
                                     ?? matchingStreams[0];
                        long streamSize = stream.EstimateBytes(duration)!.Value;
                        if (!stream.HasAudio)
                        {
                            var audioBytes = BestAudioOnlyBytes();
                            if (audioBytes is > 0)
                                streamSize += audioBytes.Value;
                        }
                        return (streamSize, true);
                    }
                }
            }
        }

        // 2. Fallback to calculation based on metadata, duration, or max detected video resolution
        if (isAudio)
        {
            if (duration is > 0)
                return ((long)(duration.Value * bytesPerSec), true);
            if (metadata.Filesize is > 0)
                return ((long)(metadata.Filesize.Value * 0.10), true);
            if (metadata.FilesizeApprox is > 0)
                return ((long)(metadata.FilesizeApprox.Value * 0.10), true);
            return (180L * bytesPerSec, true);
        }

        if (isBest)
        {
            if (maxVideoHeight <= 0 && metadata.Qualities.Count > 0)
            {
                foreach (var qual in metadata.Qualities)
                {
                    var numStr = new string((qual ?? string.Empty).Where(char.IsDigit).ToArray());
                    if (int.TryParse(numStr, out var h) && h > maxVideoHeight)
                        maxVideoHeight = h;
                }
            }

            if (maxVideoHeight > 0)
                bytesPerSec = GetEstimatedBitrateBytesPerSecond($"{maxVideoHeight}p");

            var bestAudioBytes = BestAudioOnlyBytes();
            bool topMetaSizeLooksAudioOnly = bestAudioBytes is > 0 && maxVideoHeight > 0 &&
                                             metadata.Filesize is > 0 && metadata.Filesize.Value <= bestAudioBytes.Value;

            if (!topMetaSizeLooksAudioOnly && metadata.Filesize is > 0)
                return (metadata.Filesize.Value, false);
            if (!topMetaSizeLooksAudioOnly && metadata.FilesizeApprox is > 0)
                return (metadata.FilesizeApprox.Value, true);
            if (duration is > 0)
                return ((long)(duration.Value * bytesPerSec * codecFactor), true);
            return (null, false);
        }

        if (duration is > 0)
            return ((long)(duration.Value * bytesPerSec * codecFactor), true);
        if (metadata.Filesize is > 0)
        {
            double ratio = ((double)bytesPerSec / 562_500.0) * codecFactor;
            return ((long)(metadata.Filesize.Value * ratio), true);
        }
        if (metadata.FilesizeApprox is > 0)
        {
            double ratio = ((double)bytesPerSec / 562_500.0) * codecFactor;
            return ((long)(metadata.FilesizeApprox.Value * ratio), true);
        }
        return (null, false);
    }
}
