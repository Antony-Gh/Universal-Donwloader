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
[JsonSerializable(typeof(PostCompletionAction))]
[JsonSerializable(typeof(LocalDeviceTelemetryState))]
[JsonSerializable(typeof(ExtractorStatCount))]
[JsonSerializable(typeof(Dictionary<string, ExtractorStatCount>))]
[JsonSerializable(typeof(Dictionary<string, bool>))]
public partial class DownloaderJsonContext : JsonSerializerContext
{
}
