using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace UniversalDownloader.Core;

public class SponsorBlockSegment
{
    [JsonPropertyName("category")]
    public string Category { get; set; } = "sponsor";

    [JsonPropertyName("actionType")]
    public string ActionType { get; set; } = "skip";

    [JsonPropertyName("segment")]
    public double[] Segment { get; set; } = Array.Empty<double>();

    [JsonIgnore]
    public double Start => Segment.Length > 0 ? Segment[0] : 0;

    [JsonIgnore]
    public double End => Segment.Length > 1 ? Segment[1] : 0;

    [JsonIgnore]
    public double Duration => Math.Max(0, End - Start);
}

public class SponsorBlockPrefixItem
{
    [JsonPropertyName("videoID")]
    public string? VideoId { get; set; }

    [JsonPropertyName("segments")]
    public List<SponsorBlockSegment>? Segments { get; set; }
}

/// <summary>
/// Privacy-preserving client for the SponsorBlock API (https://sponsor.ajay.app).
/// Uses SHA-256 4-hex character prefix queries to ensure user privacy.
/// </summary>
public static class SponsorBlockClient
{
    private static readonly HttpClient _httpClient = new HttpClient
    {
        Timeout = TimeSpan.FromSeconds(5)
    };

    private static readonly string[] SkipMuteActions = { "skip", "mute" };

    public static string GetHashPrefix(string videoId)
    {
        if (string.IsNullOrWhiteSpace(videoId)) return string.Empty;
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(videoId.Trim()));
        return Convert.ToHexString(bytes).ToLowerInvariant()[..4];
    }

    /// <summary>
    /// Fetches skip segments for a video using privacy-preserving k-anonymity hash-prefix lookup.
    /// </summary>
    public static async Task<List<SponsorBlockSegment>> FetchSegmentsAsync(
        string videoId,
        string[]? categories = null,
        string apiUrl = "https://sponsor.ajay.app",
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(videoId)) return new List<SponsorBlockSegment>();

        try
        {
            var prefix = GetHashPrefix(videoId);
            var cats = categories ?? new[] { "sponsor", "intro", "outro", "selfpromo", "interaction" };
            var catsJson = Uri.EscapeDataString(JsonSerializer.Serialize(cats, DownloaderJsonContext.Default.StringArray));
            var actionsJson = Uri.EscapeDataString(JsonSerializer.Serialize(SkipMuteActions, DownloaderJsonContext.Default.StringArray));
            var url = $"{apiUrl.TrimEnd('/')}/api/skipSegments/{prefix}?categories={catsJson}&actionTypes={actionsJson}";

            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("User-Agent", "UniversalDownloader/2.0");

            using var resp = await _httpClient.SendAsync(req, cancellationToken).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return new List<SponsorBlockSegment>();

            var json = await resp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return new List<SponsorBlockSegment>();

            var results = new List<SponsorBlockSegment>();
            foreach (var element in doc.RootElement.EnumerateArray())
            {
                if (element.TryGetProperty("videoID", out var vIdProp) && vIdProp.GetString() == videoId)
                {
                    if (element.TryGetProperty("segments", out var segsProp) && segsProp.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var segEl in segsProp.EnumerateArray())
                        {
                            var seg = JsonSerializer.Deserialize(segEl.GetRawText(), DownloaderJsonContext.Default.SponsorBlockSegment);
                            if (seg != null && seg.End > seg.Start)
                            {
                                results.Add(seg);
                            }
                        }
                    }
                }
            }

            return results.OrderBy(s => s.Start).ToList();
        }
        catch
        {
            return new List<SponsorBlockSegment>();
        }
    }
}
