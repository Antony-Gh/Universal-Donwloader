using System.Text.Json.Serialization;

namespace UniversalDownloader.Core.Models;

public record FormatInfoModel
{
    [JsonPropertyName("format_id")]
    public string FormatId { get; init; } = string.Empty;

    [JsonPropertyName("ext")]
    public string Extension { get; init; } = string.Empty;

    [JsonPropertyName("resolution")]
    public string Resolution { get; init; } = string.Empty;

    [JsonPropertyName("height")]
    public int? Height { get; init; }

    [JsonPropertyName("width")]
    public int? Width { get; init; }

    [JsonPropertyName("fps")]
    public double? Fps { get; init; }

    [JsonPropertyName("filesize")]
    public long? Filesize { get; init; }

    [JsonPropertyName("filesize_approx")]
    public long? FilesizeApprox { get; init; }

    [JsonPropertyName("tbr")]
    public double? Tbr { get; init; }

    [JsonPropertyName("vcodec")]
    public string VCodec { get; init; } = "none";

    [JsonPropertyName("acodec")]
    public string ACodec { get; init; } = "none";

    [JsonPropertyName("format_note")]
    public string FormatNote { get; init; } = string.Empty;

    [JsonPropertyName("url")]
    public string? DirectUrl { get; init; }

    public bool IsImage => string.Equals(VCodec, "image", StringComparison.OrdinalIgnoreCase);
    public bool HasVideo => !IsImage && !string.IsNullOrWhiteSpace(VCodec) && VCodec != "none";
    public bool HasAudio => !string.IsNullOrWhiteSpace(ACodec) && ACodec != "none";
    public long? EffectiveFilesize => (Filesize is > 0 ? Filesize : null) ?? (FilesizeApprox is > 0 ? FilesizeApprox : null);

    public long? EstimateBytes(double? durationSeconds = null)
    {
        if (EffectiveFilesize is long exact && exact > 0)
            return exact;
        if (durationSeconds is double dur && dur > 0 && Tbr is double tbr && tbr > 0)
            return (long)(dur * tbr * 1000.0 / 8.0);
        return null;
    }

    public string FilesizeFormatted => EffectiveFilesize.HasValue ? PlatformUtils.FormatBytes(EffectiveFilesize.Value) : "Unknown size";

    public string CodecSummary => IsImage
        ? $"Image • {(string.IsNullOrWhiteSpace(FormatNote) ? "Profile Picture" : FormatNote)}"
        : (HasVideo && HasAudio) ? $"Video: {VCodec} • Audio: {ACodec}" :
          HasVideo ? $"Video: {VCodec}" :
          HasAudio ? $"Audio: {ACodec}" : "Direct Stream";

    public string ResolutionFormatted => IsImage
        ? (!string.IsNullOrWhiteSpace(Resolution) ? Resolution : "Image")
        : (!string.IsNullOrWhiteSpace(Resolution) && Resolution != "audio only"
            ? (Fps.HasValue ? $"{Resolution} @ {Fps:0}fps" : Resolution)
            : (HasAudio ? "Audio Only" : "Stream"));

    public string DisplayText => $"{Resolution} ({Extension}) {(Fps.HasValue ? Fps + "fps" : "")} - {FormatNote}".Trim();

    /// <summary>
    /// Extracts clean, descending unique video quality labels (e.g. 2160p, 1080p, 720p) plus Audio when available.
    /// </summary>
    public static List<string> ExtractSupportedQualities(IEnumerable<FormatInfoModel> formats)
    {
        var list = formats?.ToList() ?? new List<FormatInfoModel>();
        if (list.Count == 0) return new List<string>();

        var heights = list
            .Where(f => f.HasVideo && f.Height.HasValue && f.Height.Value >= 144)
            .Select(f => f.Height!.Value)
            .Distinct()
            .OrderByDescending(h => h)
            .Select(h => $"{h}p")
            .ToList();

        if (heights.Count == 0 && list.Any(f => f.HasVideo))
        {
            heights.Add("Best");
        }

        if (list.Any(f => f.HasAudio))
        {
            heights.Add("Audio");
        }

        return heights;
    }
}

public record FormatInspectionResult
{
    public List<FormatInfoModel> Formats
    {
        get => _formats ??= new();
        init => _formats = value ?? new();
    }
    private List<FormatInfoModel>? _formats;

    public bool ProfileLocked { get; init; }
    public string? ProfileNotice { get; init; }
    public string? ProfileId { get; init; }
    public string? Bio { get; init; }
    public bool IsVerified { get; init; }

    public List<ProfileInfoItemModel> ProfileInfo
    {
        get => _profileInfo ??= new();
        init => _profileInfo = value ?? new();
    }
    private List<ProfileInfoItemModel>? _profileInfo;

    public string? Title { get; init; }
    public string? Uploader { get; init; }
    public string? Thumbnail { get; init; }
    public string? DurationFormatted { get; init; }
    public string? ViewCountFormatted { get; init; }
}

public record HistoryRecordModel
{
    [JsonPropertyName("id")]
    public int Id { get; init; }

    [JsonPropertyName("url")]
    public string Url { get; init; } = string.Empty;

    [JsonPropertyName("title")]
    public string Title { get; init; } = string.Empty;

    [JsonPropertyName("uploader")]
    public string Uploader { get; init; } = string.Empty;

    [JsonPropertyName("platform")]
    public string Platform { get; init; } = string.Empty;

    [JsonPropertyName("content_type")]
    public string ContentType { get; init; } = string.Empty;

    [JsonPropertyName("duration")]
    public int Duration { get; init; }

    [JsonPropertyName("filesize")]
    public long Filesize { get; init; }

    [JsonPropertyName("primary_filepath")]
    public string PrimaryFilepath { get; init; } = string.Empty;

    [JsonPropertyName("thumbnail_url")]
    public string ThumbnailUrl { get; init; } = string.Empty;

    [JsonPropertyName("status")]
    public string Status { get; init; } = string.Empty;

    [JsonPropertyName("downloaded_at")]
    public string DownloadedAt { get; init; } = string.Empty;

    [JsonIgnore]
    public string DateFormatted => DownloadedAt.Length >= 19 ? DownloadedAt.Substring(0, 19).Replace("T", " ") : DownloadedAt;

    [JsonIgnore]
    public bool IsImageFile
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(PrimaryFilepath))
            {
                var ext = Path.GetExtension(PrimaryFilepath).ToLowerInvariant();
                if (ext is ".jpg" or ".jpeg" or ".png" or ".webp" or ".gif" or ".bmp")
                    return true;
            }
            return ContentType.Equals("profile", StringComparison.OrdinalIgnoreCase)
                || ContentType.Equals("cover", StringComparison.OrdinalIgnoreCase)
                || ContentType.Equals("image", StringComparison.OrdinalIgnoreCase);
        }
    }

    [JsonIgnore]
    public string OpenActionLabel => IsImageFile ? "View" : "Play";

    [JsonIgnore]
    public string ThumbnailCandidatePath =>
        IsImageFile && !string.IsNullOrWhiteSpace(PrimaryFilepath)
            ? PrimaryFilepath
            : ThumbnailUrl;

    [JsonIgnore]
    public string MetadataSubtitle
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(DateFormatted)) parts.Add(DateFormatted);
            if (!string.IsNullOrWhiteSpace(Platform)) parts.Add(Platform.ToUpperInvariant());
            if (Filesize > 0) parts.Add(PlatformUtils.FormatBytes(Filesize));
            return string.Join(" • ", parts);
        }
    }
}

public record RuntimeRepairResult
{
    [JsonPropertyName("success")]
    public bool Success { get; init; }

    [JsonPropertyName("yt_dlp_version")]
    public string YtDlpVersion { get; init; } = string.Empty;

    [JsonPropertyName("ejs_available")]
    public bool EjsAvailable { get; init; }

    [JsonPropertyName("ejs_version")]
    public string EjsVersion { get; init; } = string.Empty;

    [JsonPropertyName("ffmpeg_path")]
    public string FfmpegPath { get; init; } = string.Empty;

    [JsonPropertyName("ffprobe_path")]
    public string FfprobePath { get; init; } = string.Empty;

    [JsonPropertyName("js_runtime_path")]
    public string JsRuntimePath { get; init; } = string.Empty;

    [JsonPropertyName("js_runtimes")]
    public List<string> JsRuntimes { get; init; } = new();

    [JsonPropertyName("message")]
    public string Message { get; init; } = string.Empty;
}
