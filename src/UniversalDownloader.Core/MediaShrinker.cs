using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace UniversalDownloader.Core;

public enum ShrinkVerdict
{
    Ok,
    AlreadySmall,
    TooLong,
    Unknown
}

public enum ShrinkGrade
{
    Good,
    Ok,
    Low
}

public record ShrinkPlan(
    ShrinkVerdict Verdict,
    ShrinkGrade? Grade,
    long TargetBytes,
    long CurrentBytes,
    double DurationSecs,
    int? VideoKbps = null,
    int? AudioKbps = null,
    int? MaxHeight = null,
    int? MaxFps = null,
    long? EstimatedSizeBytes = null);

/// <summary>
/// Bitrate budgeting and target-size shrinking calculator (e.g. Discord 25MB, WhatsApp 16MB).
/// </summary>
public static class MediaShrinker
{
    public const double Safety = 0.95;
    public const double MinVideoKbps = 150.0;
    public const double MinAudioKbps = 32.0;
    public const double MaxAudioKbps = 192.0;

    public static readonly Dictionary<string, long> Presets = new(StringComparer.OrdinalIgnoreCase)
    {
        { "discord_10mb", 10L * 1024 * 1024 },
        { "discord_25mb", 25L * 1024 * 1024 },
        { "whatsapp_16mb", 16L * 1024 * 1024 },
        { "email_20mb", 20L * 1024 * 1024 },
        { "discord", 25L * 1024 * 1024 },
        { "whatsapp", 16L * 1024 * 1024 },
        { "email", 20L * 1024 * 1024 }
    };

    /// <summary>
    /// Parses a string size specification like '25M', '10MB', '16M', or preset names like 'discord'.
    /// </summary>
    public static long ParseTargetSize(string targetSpec)
    {
        if (string.IsNullOrWhiteSpace(targetSpec))
            throw new ArgumentException("Target size cannot be empty", nameof(targetSpec));

        var clean = targetSpec.Trim().ToLowerInvariant();
        if (Presets.TryGetValue(clean, out var presetVal))
            return presetVal;

        var match = Regex.Match(clean, @"^(\d+(?:\.\d+)?)\s*([kmgt]?b?)$");
        if (!match.Success)
            throw new FormatException($"Unrecognized target size format: '{targetSpec}'");

        var val = double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        var unit = match.Groups[2].Value;

        long multiplier = 1024 * 1024;
        if (unit.StartsWith("k")) multiplier = 1024;
        else if (unit.StartsWith("g")) multiplier = 1024L * 1024 * 1024;
        else if (unit.StartsWith("t")) multiplier = 1024L * 1024 * 1024 * 1024;
        else if (unit == "b") multiplier = 1;

        return (long)(val * multiplier);
    }

    /// <summary>
    /// Computes compression bitrates, downscaling limits, and feasibility verdict.
    /// </summary>
    public static ShrinkPlan CalculatePlan(long currentSizeBytes, double durationSecs, long targetSizeBytes)
    {
        if (currentSizeBytes <= targetSizeBytes)
        {
            return new ShrinkPlan(
                Verdict: ShrinkVerdict.AlreadySmall,
                Grade: ShrinkGrade.Good,
                TargetBytes: targetSizeBytes,
                CurrentBytes: currentSizeBytes,
                DurationSecs: durationSecs,
                EstimatedSizeBytes: currentSizeBytes);
        }

        if (durationSecs <= 0.0)
        {
            return new ShrinkPlan(
                Verdict: ShrinkVerdict.Unknown,
                Grade: null,
                TargetBytes: targetSizeBytes,
                CurrentBytes: currentSizeBytes,
                DurationSecs: 0.0);
        }

        var availableBits = targetSizeBytes * 8.0 * Safety;
        var totalKbps = (availableBits / durationSecs) / 1000.0;

        var audioKbps = Math.Min(MaxAudioKbps, Math.Max(MinAudioKbps, totalKbps * 0.15));
        var videoKbps = totalKbps - audioKbps;

        if (videoKbps < MinVideoKbps)
        {
            return new ShrinkPlan(
                Verdict: ShrinkVerdict.TooLong,
                Grade: null,
                TargetBytes: targetSizeBytes,
                CurrentBytes: currentSizeBytes,
                DurationSecs: durationSecs,
                VideoKbps: (int)videoKbps,
                AudioKbps: (int)audioKbps);
        }

        int maxHeight;
        ShrinkGrade grade;
        if (videoKbps >= 2500.0)
        {
            maxHeight = 1080;
            grade = ShrinkGrade.Good;
        }
        else if (videoKbps >= 1200.0)
        {
            maxHeight = 720;
            grade = ShrinkGrade.Good;
        }
        else if (videoKbps >= 600.0)
        {
            maxHeight = 480;
            grade = ShrinkGrade.Ok;
        }
        else
        {
            maxHeight = 360;
            grade = ShrinkGrade.Low;
        }

        int maxFps = videoKbps < 1500.0 ? 30 : 60;
        int vKbpsInt = (int)videoKbps;
        int aKbpsInt = (int)audioKbps;
        long estBytes = (long)(((vKbpsInt + aKbpsInt) * 1000.0 / 8.0) * durationSecs / Safety);

        return new ShrinkPlan(
            Verdict: ShrinkVerdict.Ok,
            Grade: grade,
            TargetBytes: targetSizeBytes,
            CurrentBytes: currentSizeBytes,
            DurationSecs: durationSecs,
            VideoKbps: vKbpsInt,
            AudioKbps: aKbpsInt,
            MaxHeight: maxHeight,
            MaxFps: maxFps,
            EstimatedSizeBytes: Math.Min(estBytes, targetSizeBytes));
    }

    /// <summary>
    /// Builds standard FFmpeg arguments for encoding according to the calculated plan.
    /// </summary>
    public static List<string> BuildFfmpegArguments(string inputPath, string outputPath, ShrinkPlan plan)
    {
        if (plan.Verdict != ShrinkVerdict.Ok || !plan.VideoKbps.HasValue || !plan.AudioKbps.HasValue)
            throw new InvalidOperationException($"Cannot generate FFmpeg arguments for plan with verdict {plan.Verdict}");

        var args = new List<string>
        {
            "-y",
            "-hide_banner",
            "-loglevel", "error",
            "-i", inputPath,
            "-c:v", "libx264",
            "-b:v", $"{plan.VideoKbps.Value}k",
            "-maxrate", $"{((int)(plan.VideoKbps.Value * 1.2))}k",
            "-bufsize", $"{plan.VideoKbps.Value * 2}k",
            "-preset", "medium",
            "-c:a", "aac",
            "-b:a", $"{plan.AudioKbps.Value}k"
        };

        var filters = new List<string>();
        if (plan.MaxHeight.HasValue)
        {
            filters.Add($"scale=-2:'min({plan.MaxHeight.Value},ih)'");
        }
        if (plan.MaxFps.HasValue && plan.MaxFps.Value < 60)
        {
            filters.Add($"fps={plan.MaxFps.Value}");
        }

        if (filters.Count > 0)
        {
            args.Add("-vf");
            args.Add(string.Join(",", filters));
        }

        args.Add(outputPath);
        return args;
    }
}
