using System.Text.Json.Serialization;
using UniversalDownloader.Core.Models;

namespace UniversalDownloader.Core;

/// <summary>
/// Compile-time source-generated System.Text.Json context for zero-reflection, AOT/trim-safe IPC & settings serialization.
/// </summary>
[JsonSourceGenerationOptions(WriteIndented = true, PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(DownloadProgressEvent))]
[JsonSerializable(typeof(DownloadCompleteEvent))]
[JsonSerializable(typeof(DownloadErrorEvent))]
[JsonSerializable(typeof(MediaMetadataModel))]
[JsonSerializable(typeof(ProfileInfoItemModel))]
[JsonSerializable(typeof(List<ProfileInfoItemModel>))]
[JsonSerializable(typeof(PlaylistEntryModel))]
[JsonSerializable(typeof(List<PlaylistEntryModel>))]
[JsonSerializable(typeof(FormatInfoModel))]
[JsonSerializable(typeof(List<FormatInfoModel>))]
[JsonSerializable(typeof(HistoryRecordModel))]
[JsonSerializable(typeof(List<HistoryRecordModel>))]
[JsonSerializable(typeof(RuntimeRepairResult))]
[JsonSerializable(typeof(SubscriptionModel))]
[JsonSerializable(typeof(List<SubscriptionModel>))]
[JsonSerializable(typeof(SubscriptionSyncResult))]
[JsonSerializable(typeof(SearchResultModel))]
[JsonSerializable(typeof(List<SearchResultModel>))]
[JsonSerializable(typeof(SniffedMediaModel))]
[JsonSerializable(typeof(List<SniffedMediaModel>))]
[JsonSerializable(typeof(UserSettings))]
[JsonSerializable(typeof(DownloadProfileModel))]
[JsonSerializable(typeof(List<DownloadProfileModel>))]
[JsonSerializable(typeof(PostCompletionAction))]
[JsonSerializable(typeof(LocalDeviceTelemetryState))]
[JsonSerializable(typeof(ExtractorStatCount))]
[JsonSerializable(typeof(Dictionary<string, ExtractorStatCount>))]
[JsonSerializable(typeof(Dictionary<string, bool>))]
[JsonSerializable(typeof(LanFileShareInfo))]
[JsonSerializable(typeof(HuggingFaceModelFile))]
[JsonSerializable(typeof(NeonSqlQueryRequest))]
[JsonSerializable(typeof(RoutingRuleActions))]
[JsonSerializable(typeof(RoutingRuleModel))]
[JsonSerializable(typeof(List<RoutingRuleModel>))]
[JsonSerializable(typeof(SponsorBlockSegment))]
[JsonSerializable(typeof(List<SponsorBlockSegment>))]
[JsonSerializable(typeof(SponsorBlockPrefixItem))]
[JsonSerializable(typeof(TelemetrySamplePayload))]
[JsonSerializable(typeof(SubtitleTranslationResult))]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(string[]))]
public partial class DownloaderJsonContext : JsonSerializerContext
{
}

public sealed class LanFileShareInfo
{
    [JsonPropertyName("filename")]
    public string Filename { get; set; } = string.Empty;

    [JsonPropertyName("size")]
    public long Size { get; set; }

    [JsonPropertyName("mime")]
    public string Mime { get; set; } = string.Empty;
}

public sealed class NeonSqlQueryRequest
{
    [JsonPropertyName("query")]
    public string Query { get; set; } = string.Empty;
}

public sealed class TelemetrySamplePayload
{
    [JsonPropertyName("install_id")]
    public string InstallId { get; set; } = string.Empty;

    [JsonPropertyName("app_version")]
    public string AppVersion { get; set; } = string.Empty;

    [JsonPropertyName("device_type")]
    public string DeviceType { get; set; } = string.Empty;

    [JsonPropertyName("os_name")]
    public string OsName { get; set; } = string.Empty;

    [JsonPropertyName("cpu_cores")]
    public int CpuCores { get; set; }

    [JsonPropertyName("cpu_arch")]
    public string CpuArch { get; set; } = string.Empty;

    [JsonPropertyName("friend_tag")]
    public string FriendTag { get; set; } = string.Empty;
}

public sealed class SubtitleTranslationResult
{
    [JsonPropertyName("success")]
    public bool Success { get; set; }

    [JsonPropertyName("error")]
    public string? Error { get; set; }

    [JsonPropertyName("model_id")]
    public string? ModelId { get; set; }

    [JsonPropertyName("backend")]
    public string? Backend { get; set; }

    [JsonPropertyName("source_mode")]
    public string? SourceMode { get; set; }

    [JsonPropertyName("mux_mode")]
    public string? MuxMode { get; set; }

    [JsonPropertyName("target_lang")]
    public string? TargetLang { get; set; }

    [JsonPropertyName("cue_count")]
    public int CueCount { get; set; }

    [JsonPropertyName("outputs")]
    public Dictionary<string, string> Outputs { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
