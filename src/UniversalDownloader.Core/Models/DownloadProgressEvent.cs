using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace UniversalDownloader.Core.Models;

/// <summary>
/// Reads JSON integer or floating-point numbers (e.g. HLS byte estimates like 165117056.0) as Int64 cleanly under NativeAOT.
/// </summary>
public sealed class FlexibleInt64Converter : JsonConverter<long>
{
    public override long Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number)
        {
            if (reader.TryGetInt64(out var i)) return i;
            if (reader.TryGetDouble(out var d) && double.IsFinite(d)) return (long)Math.Round(d);
        }
        else if (reader.TokenType == JsonTokenType.String)
        {
            var s = reader.GetString();
            if (long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i)) return i;
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d))
                return (long)Math.Round(d);
        }
        return 0L;
    }

    public override void Write(Utf8JsonWriter writer, long value, JsonSerializerOptions options)
        => writer.WriteNumberValue(value);
}

/// <summary>
/// Reads nullable JSON integer or floating-point numbers as Int64? cleanly under NativeAOT.
/// </summary>
public sealed class FlexibleNullableInt64Converter : JsonConverter<long?>
{
    public override long? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        if (reader.TokenType == JsonTokenType.Number)
        {
            if (reader.TryGetInt64(out var i)) return i;
            if (reader.TryGetDouble(out var d) && double.IsFinite(d)) return (long)Math.Round(d);
        }
        else if (reader.TokenType == JsonTokenType.String)
        {
            var s = reader.GetString();
            if (string.IsNullOrWhiteSpace(s)) return null;
            if (long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i)) return i;
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d))
                return (long)Math.Round(d);
        }
        return null;
    }

    public override void Write(Utf8JsonWriter writer, long? value, JsonSerializerOptions options)
    {
        if (value.HasValue) writer.WriteNumberValue(value.Value);
        else writer.WriteNullValue();
    }
}

/// <summary>
/// Reads nullable JSON integer or floating-point numbers as Int32? cleanly under NativeAOT.
/// </summary>
public sealed class FlexibleNullableInt32Converter : JsonConverter<int?>
{
    public override int? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        if (reader.TokenType == JsonTokenType.Number)
        {
            if (reader.TryGetInt32(out var i)) return i;
            if (reader.TryGetDouble(out var d) && double.IsFinite(d))
                return (int)Math.Clamp(Math.Round(d), int.MinValue, int.MaxValue);
        }
        else if (reader.TokenType == JsonTokenType.String)
        {
            var s = reader.GetString();
            if (string.IsNullOrWhiteSpace(s)) return null;
            if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i)) return i;
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d))
                return (int)Math.Clamp(Math.Round(d), int.MinValue, int.MaxValue);
        }
        return null;
    }

    public override void Write(Utf8JsonWriter writer, int? value, JsonSerializerOptions options)
    {
        if (value.HasValue) writer.WriteNumberValue(value.Value);
        else writer.WriteNullValue();
    }
}

/// <summary>
/// Real-time download progress event emitted from python backend via --json-stream.
/// </summary>
public record DownloadProgressEvent
{
    [JsonPropertyName("event")]
    public string Event { get; init; } = "progress";

    [JsonPropertyName("status")]
    public string Status { get; init; } = "downloading";

    [JsonPropertyName("downloaded_bytes")]
    [JsonConverter(typeof(FlexibleInt64Converter))]
    public long DownloadedBytes { get; init; }

    [JsonPropertyName("total_bytes")]
    [JsonConverter(typeof(FlexibleNullableInt64Converter))]
    public long? TotalBytes { get; init; }

    [JsonPropertyName("percent")]
    public double Percent { get; init; }

    [JsonPropertyName("speed")]
    public double? Speed { get; init; }

    [JsonPropertyName("eta")]
    [JsonConverter(typeof(FlexibleNullableInt32Converter))]
    public int? Eta { get; init; }

    [JsonPropertyName("filename")]
    public string? Filename { get; init; }

    // Human-friendly helpers
    public string SpeedFormatted
    {
        get
        {
            if (Speed.HasValue && Speed.Value > 0) return $"{FormatBytes(Speed.Value)}/s";
            if (Percent >= 100.0 || string.Equals(Status, "finished", StringComparison.OrdinalIgnoreCase)) return "Done";
            return "Starting...";
        }
    }

    public string DownloadedFormatted => FormatBytes(DownloadedBytes);

    public string TotalFormatted => TotalBytes.HasValue ? FormatBytes(TotalBytes.Value) : "Unknown";

    public string ProgressSummary => $"{DownloadedFormatted} / {TotalFormatted} ({Percent:F1}%)";

    public string EtaFormatted
    {
        get
        {
            if (Percent >= 100.0 || string.Equals(Status, "finished", StringComparison.OrdinalIgnoreCase)) return "00:00";
            if (!Eta.HasValue || Eta.Value < 0) return "--:--";
            var time = TimeSpan.FromSeconds(Eta.Value);
            return time.Hours > 0
                ? $"{time.Hours:D2}:{time.Minutes:D2}:{time.Seconds:D2}"
                : $"{time.Minutes:D2}:{time.Seconds:D2}";
        }
    }

    private static string FormatBytes(double bytes)
    {
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        int unitIndex = 0;
        while (bytes >= 1024 && unitIndex < units.Length - 1)
        {
            bytes /= 1024;
            unitIndex++;
        }
        return $"{bytes:F2} {units[unitIndex]}";
    }
}
