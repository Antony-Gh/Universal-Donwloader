using System;
using System.Globalization;

namespace UniversalDownloader.Core;

/// <summary>
/// Time-range section specification for clipping and downloading portions of videos.
/// </summary>
public record VideoSection(double Start, double? End = null)
{
    /// <summary>
    /// Non-throwing timestamp parser accepting '83', '1:23', or '01:02:03'.
    /// </summary>
    public static bool TryParseTime(string? timeStr, out double seconds)
    {
        seconds = 0.0;
        if (string.IsNullOrWhiteSpace(timeStr)) return false;
        try
        {
            seconds = ParseTime(timeStr);
            return !double.IsNaN(seconds) && !double.IsInfinity(seconds) && seconds >= 0.0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Formats seconds as 'MM:SS' or 'HH:MM:SS' clock notation for clip sliders and players.
    /// </summary>
    public static string FormatClock(double secs)
    {
        var t = (long)Math.Round(Math.Max(0.0, secs));
        var h = t / 3600;
        var m = (t % 3600) / 60;
        var s = t % 60;
        return h > 0 ? $"{h:D2}:{m:D2}:{s:D2}" : $"{m:D2}:{s:D2}";
    }

    /// <summary>
    /// Parses timestamp strings such as '83', '1:23', or '01:02:03' into seconds.
    /// </summary>
    public static double ParseTime(string timeStr)
    {
        if (string.IsNullOrWhiteSpace(timeStr))
            throw new ArgumentException("Time string cannot be empty", nameof(timeStr));

        var s = timeStr.Trim().TrimStart('*');
        var parts = s.Split(':');
        if (parts.Length > 3)
            throw new FormatException($"Invalid time format: '{timeStr}'");

        try
        {
            if (parts.Length == 3)
            {
                return double.Parse(parts[0], CultureInfo.InvariantCulture) * 3600.0 +
                       double.Parse(parts[1], CultureInfo.InvariantCulture) * 60.0 +
                       double.Parse(parts[2], CultureInfo.InvariantCulture);
            }
            if (parts.Length == 2)
            {
                return double.Parse(parts[0], CultureInfo.InvariantCulture) * 60.0 +
                       double.Parse(parts[1], CultureInfo.InvariantCulture);
            }
            return double.Parse(parts[0], CultureInfo.InvariantCulture);
        }
        catch (FormatException ex)
        {
            throw new FormatException($"Could not parse time value '{timeStr}'", ex);
        }
    }

    /// <summary>
    /// Formats seconds into a compact string like '5s', '1m23s', or '1h02m03s'.
    /// </summary>
    public static string CompactTime(double secs)
    {
        var t = (long)Math.Round(Math.Max(0.0, secs));
        var h = t / 3600;
        var m = (t % 3600) / 60;
        var s = t % 60;

        if (h == 0 && m == 0) return $"{s}s";
        if (h == 0) return $"{m}m{s:D2}s";
        return $"{h}h{m:D2}m{s:D2}s";
    }

    /// <summary>
    /// Parses a section string like '1:23-2:45', '83-165', '00:10:00-', or '*1:00-2:00'.
    /// </summary>
    public static VideoSection Parse(string spec)
    {
        if (string.IsNullOrWhiteSpace(spec))
            throw new ArgumentException("Section spec cannot be empty", nameof(spec));

        var cleaned = spec.Trim().TrimStart('*');
        if (cleaned.Contains('-'))
        {
            var idx = cleaned.IndexOf('-');
            var startStr = cleaned.Substring(0, idx).Trim();
            var endStr = cleaned.Substring(idx + 1).Trim();

            var startSec = !string.IsNullOrEmpty(startStr) ? ParseTime(startStr) : 0.0;
            double? endSec = !string.IsNullOrEmpty(endStr) ? ParseTime(endStr) : null;
            return new VideoSection(startSec, endSec);
        }

        return new VideoSection(ParseTime(cleaned), null);
    }

    /// <summary>
    /// Generates a Windows-safe file suffix such as ' (1m23s–2m45s)'.
    /// </summary>
    public string FileSuffix()
    {
        var startTxt = CompactTime(Start);
        if (End.HasValue)
        {
            var endTxt = CompactTime(End.Value);
            return $" ({startTxt}–{endTxt})";
        }
        return $" (from {startTxt})";
    }

    /// <summary>
    /// Formats as a yt-dlp --download-sections argument, e.g., '*83-165'.
    /// </summary>
    public string ToYtDlpArg()
    {
        var startNum = Start.ToString("0.###", CultureInfo.InvariantCulture);
        if (End.HasValue)
        {
            var endNum = End.Value.ToString("0.###", CultureInfo.InvariantCulture);
            return $"*{startNum}-{endNum}";
        }
        return $"*{startNum}-";
    }
}
