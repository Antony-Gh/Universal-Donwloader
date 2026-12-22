using System.Text.Json.Serialization;

namespace UniversalDownloader.Core.Models;

/// <summary>
/// Anonymous per-extractor success/failure counters persisted locally in device_id.json.
/// </summary>
public sealed class ExtractorStatCount
{
    [JsonPropertyName("ok")]
    public int Ok { get; set; }

    [JsonPropertyName("fail")]
    public int Fail { get; set; }
}

/// <summary>
/// Persistent anonymous device UUID and cumulative usage counters stored locally in device_id.json.
/// </summary>
public sealed class LocalDeviceTelemetryState
{
    [JsonPropertyName("install_id")]
    public string InstallId { get; set; } = string.Empty;

    [JsonPropertyName("ffmpeg_path")]
    public string? FfmpegPath { get; set; }

    [JsonPropertyName("ffmpeg_version")]
    public string? FfmpegVersion { get; set; }

    [JsonPropertyName("yt_dlp_path")]
    public string? YtDlpPath { get; set; }

    [JsonPropertyName("yt_dlp_version")]
    public string? YtDlpVersion { get; set; }

    [JsonPropertyName("downloads_ok")]
    public int DownloadsOk { get; set; }

    [JsonPropertyName("downloads_failed")]
    public int DownloadsFailed { get; set; }

    [JsonPropertyName("extractor_stats")]
    public Dictionary<string, ExtractorStatCount> ExtractorStats { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [JsonPropertyName("feature_flags")]
    public List<string> FeatureFlags { get; set; } = new();
}
