using System.Text.Json;

namespace UniversalDownloader.Core;

public class DownloadProfileModel
{
    public string Name { get; set; } = string.Empty;
    public int QualityIndex { get; set; } = 0;
    public int CodecIndex { get; set; } = 0;
    public bool AudioOnly { get; set; } = false;
    public int AudioFormatIndex { get; set; } = 0;
    public int ConcurrentFragments { get; set; } = 4;
    public int OrganizeIndex { get; set; } = 0;
    public bool EmbedMetadata { get; set; } = true;
    public bool EmbedThumbnail { get; set; } = true;
    public bool EmbedSubs { get; set; } = false;
    public bool WriteThumbnail { get; set; } = false;
    public bool AutoChecksum { get; set; } = false;
    public bool CleanFilenames { get; set; } = false;
    public bool SponsorBlockEnabled { get; set; } = false;
}

/// <summary>
/// Persistent desktop user preferences stored in LocalApplicationData/UniversalDownloader/settings.json.
/// </summary>
public class UserSettings
{
    public int QualityIndex { get; set; } = 0;
    public int CodecIndex { get; set; } = 0;
    public bool AudioOnly { get; set; } = false;
    public int AudioFormatIndex { get; set; } = 0;
    public int ConcurrentFragments { get; set; } = 4;
    public int OrganizeIndex { get; set; } = 0;
    public bool CleanFilenames { get; set; } = false;
    public string OutputDirectory { get; set; } = string.Empty;
    public bool EmbedMetadata { get; set; } = true;
    public bool KeepMetadata { get; set; } = false;
    public bool EmbedThumbnail { get; set; } = true;
    public bool EmbedSubs { get; set; } = false;
    public bool WriteThumbnail { get; set; } = false;
    public bool AutoChecksum { get; set; } = false;
    public int CookiesBrowserIndex { get; set; } = 0;
    public string CookiesFilePath { get; set; } = string.Empty;
    public bool SponsorBlockEnabled { get; set; } = false;
    public bool TelemetryEnabled { get; set; } = true;
    public bool ShowTelemetryInfo { get; set; } = false;
    public string? TelemetryUrl { get; set; } = null;
    public string? TelemetryKey { get; set; } = null;
    public string? FriendTag { get; set; } = null;
    public string Language { get; set; } = "en";
    public bool MinimizeToTray { get; set; } = true;
    public bool WatchClipboard { get; set; } = true;
    public string ThemePreset { get; set; } = "default";
    public int SpeedLimitIndex { get; set; } = 0;
    public bool SpeedScheduleEnabled { get; set; } = false;
    public string PeakWindow { get; set; } = "09:00-18:00";
    public string PeakRate { get; set; } = "2M";
    public string? OffPeakRate { get; set; } = null;
    public bool UseAria2 { get; set; } = false;
    public PostCompletionAction PostCompletionAction { get; set; } = PostCompletionAction.None;
    public bool AutoScanDownloads { get; set; } = false;
    public string LastSeenVersion { get; set; } = string.Empty;
    public bool AutoBackupEnabled { get; set; } = false;
    public string BackupTarget { get; set; } = string.Empty;
    public string BackupUsername { get; set; } = string.Empty;
    public string BackupPassword { get; set; } = string.Empty;
    public bool SidebarCollapsed { get; set; } = false;
    public bool DownloadOptionsExpanded { get; set; } = true;
    public string SelectedProfileName { get; set; } = string.Empty;
    public string DefaultProfileName { get; set; } = string.Empty;
    public List<DownloadProfileModel> DownloadProfiles { get; set; } = new();
    public List<string> RecentUrls { get; set; } = new();

    public void RecordRecentUrl(string? url, int maxCount = 8)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        var trimmed = url.Trim();
        if (!trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
            !trimmed.StartsWith("magnet:?", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }
        RecentUrls.RemoveAll(u => string.Equals(u, trimmed, StringComparison.OrdinalIgnoreCase));
        RecentUrls.Insert(0, trimmed);
        if (RecentUrls.Count > maxCount)
        {
            RecentUrls.RemoveRange(maxCount, RecentUrls.Count - maxCount);
        }
    }

    public static string? SettingsPathOverride { get; set; }

    public static string SettingsFilePath => !string.IsNullOrWhiteSpace(SettingsPathOverride)
        ? SettingsPathOverride
        : Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "UniversalDownloader",
            "settings.json"
        );

    public static UserSettings Load(string? customPath = null)
    {
        var path = customPath ?? SettingsFilePath;
        try
        {
            if (File.Exists(path))
            {
                var json = File.ReadAllText(path);
                var loaded = JsonSerializer.Deserialize(json, DownloaderJsonContext.Default.UserSettings);
                if (loaded != null)
                {
                    loaded.ConcurrentFragments = Math.Clamp(loaded.ConcurrentFragments, 1, 16);
                    return loaded;
                }
            }
        }
        catch
        {
            // Fall back to defaults on corrupt or inaccessible config
        }
        return new UserSettings();
    }

    public void Save(string? customPath = null)
    {
        var path = customPath ?? SettingsFilePath;
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }
            var json = JsonSerializer.Serialize(this, DownloaderJsonContext.Default.UserSettings);
            File.WriteAllText(path, json);
        }
        catch
        {
            // Best-effort persistence
        }
    }
}
