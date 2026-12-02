using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace UniversalDownloader.Core;

public sealed class RoutingRuleActions
{
    [JsonPropertyName("format")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Format { get; set; }

    [JsonPropertyName("quality")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Quality { get; set; }

    [JsonPropertyName("audio_format")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AudioFormat { get; set; }

    [JsonPropertyName("preset")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Preset { get; set; }

    [JsonPropertyName("output_subfolder")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OutputSubfolder { get; set; }

    [JsonPropertyName("transcribe")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Transcribe { get; set; }

    [JsonPropertyName("split_chapters")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? SplitChapters { get; set; }

    [JsonPropertyName("dual_subs")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? DualSubs { get; set; }
}

public sealed class RoutingRuleModel
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = "New Rule";

    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = true;

    [JsonPropertyName("platforms")]
    public List<string> Platforms { get; set; } = new();

    [JsonPropertyName("keywords")]
    public List<string> Keywords { get; set; } = new();

    [JsonPropertyName("uploaders")]
    public List<string> Uploaders { get; set; } = new();

    [JsonPropertyName("min_duration")]
    public double? MinDuration { get; set; }

    [JsonPropertyName("max_duration")]
    public double? MaxDuration { get; set; }

    [JsonPropertyName("actions")]
    public RoutingRuleActions Actions { get; set; } = new();

    [JsonIgnore]
    public string ConditionSummary
    {
        get
        {
            var parts = new List<string>();
            if (Platforms.Count > 0) parts.Add($"Platforms: {string.Join(", ", Platforms)}");
            if (Keywords.Count > 0) parts.Add($"Keywords: {string.Join(", ", Keywords)}");
            if (Uploaders.Count > 0) parts.Add($"Uploaders: {string.Join(", ", Uploaders)}");
            if (MinDuration.HasValue) parts.Add($"≥ {MinDuration.Value:0}s");
            if (MaxDuration.HasValue) parts.Add($"≤ {MaxDuration.Value:0}s");
            return parts.Count > 0 ? string.Join(" • ", parts) : "Matches all downloads";
        }
    }

    [JsonIgnore]
    public string ActionSummary
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(Actions.Format)) parts.Add($"Format: {Actions.Format}");
            if (!string.IsNullOrWhiteSpace(Actions.Quality)) parts.Add($"Quality: {Actions.Quality}");
            if (!string.IsNullOrWhiteSpace(Actions.AudioFormat)) parts.Add($"Audio: {Actions.AudioFormat.ToUpperInvariant()}");
            if (!string.IsNullOrWhiteSpace(Actions.Preset)) parts.Add($"Preset: {Actions.Preset}");
            if (!string.IsNullOrWhiteSpace(Actions.OutputSubfolder)) parts.Add($"Folder: /{Actions.OutputSubfolder}");
            if (Actions.Transcribe == true) parts.Add("Whisper Subtitles");
            if (Actions.SplitChapters == true) parts.Add("Split Chapters");
            return parts.Count > 0 ? string.Join(" → ", parts) : "No action configured";
        }
    }
}

/// <summary>
/// Loads and persists ~/.universal_downloader/rules.json shared directly with universal_downloader/rules.py.
/// </summary>
public static class RulesStore
{
    public static string DefaultRulesPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".universal_downloader", "rules.json");

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    public static List<RoutingRuleModel> GetDefaultRules() => new()
    {
        new RoutingRuleModel
        {
            Name = "Audio Streaming Platforms Auto-MP3",
            Enabled = true,
            Platforms = new List<string> { "soundcloud", "bandcamp", "mixcloud", "spotify", "audiomack" },
            Actions = new RoutingRuleActions
            {
                Format = "audio",
                AudioFormat = "mp3",
                OutputSubfolder = "Music",
            },
        },
        new RoutingRuleModel
        {
            Name = "Long Podcasts & Lectures (Whisper + Chapters)",
            Enabled = true,
            Keywords = new List<string> { "podcast", "interview", "lecture", "tutorial", "keynote" },
            MinDuration = 1800,
            Actions = new RoutingRuleActions
            {
                Transcribe = true,
                SplitChapters = true,
                OutputSubfolder = "Podcasts",
            },
        },
        new RoutingRuleModel
        {
            Name = "Mobile & Social Shorts Quick Sharing",
            Enabled = true,
            Platforms = new List<string> { "tiktok", "instagram", "reels", "shorts" },
            MaxDuration = 180,
            Actions = new RoutingRuleActions
            {
                Preset = "whatsapp",
                OutputSubfolder = "Shorts",
            },
        },
    };

    public static List<RoutingRuleModel> LoadRules(string? path = null)
    {
        var target = string.IsNullOrWhiteSpace(path) ? DefaultRulesPath : path;
        try
        {
            if (File.Exists(target))
            {
                var json = File.ReadAllText(target);
                var parsed = JsonSerializer.Deserialize<List<RoutingRuleModel>>(json, JsonOpts);
                if (parsed != null) return parsed;
            }
        }
        catch { }

        return GetDefaultRules();
    }

    public static void SaveRules(IEnumerable<RoutingRuleModel> rules, string? path = null)
    {
        var target = string.IsNullOrWhiteSpace(path) ? DefaultRulesPath : path;
        var dir = Path.GetDirectoryName(target);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        var json = JsonSerializer.Serialize(rules.ToList(), JsonOpts);
        File.WriteAllText(target, json);
    }
}
