using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace UniversalDownloader.Core;

public class HuggingFaceModelFile
{
    [JsonPropertyName("path")]
    public string Path { get; set; } = string.Empty;

    [JsonPropertyName("size")]
    public long Size { get; set; }

    [JsonPropertyName("oid")]
    public string? Sha256 { get; set; }

    [JsonPropertyName("type")]
    public string Type { get; set; } = "file";

    public string Name => System.IO.Path.GetFileName(Path);
    public bool IsGguf => Path.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase);
    public bool IsSafetensors => Path.EndsWith(".safetensors", StringComparison.OrdinalIgnoreCase);
    public bool IsConfig => Path.EndsWith(".json", StringComparison.OrdinalIgnoreCase);

    public string? Quantization
    {
        get
        {
            if (!IsGguf) return null;
            var match = Regex.Match(Name, @"\b(Q\d+_[A-Z0-9_]+|F16|BF16|FP16|IQ\d+_[A-Z0-9_]+)\b", RegexOptions.IgnoreCase);
            return match.Success ? match.Value.ToUpperInvariant() : null;
        }
    }

    public string SizeFormatted => PlatformUtils.FormatBytes(Size);
}

public class HuggingFaceModelInfo
{
    public string Id { get; set; } = string.Empty;
    public string Author { get; set; } = string.Empty;
    public string ModelName { get; set; } = string.Empty;
    public string? PipelineTag { get; set; }
    public long Downloads { get; set; }
    public long Likes { get; set; }
    public List<HuggingFaceModelFile> Files { get; set; } = new List<HuggingFaceModelFile>();

    public List<string> GgufQuantizations => Files
        .Where(f => f.IsGguf && !string.IsNullOrEmpty(f.Quantization))
        .Select(f => f.Quantization!)
        .Distinct()
        .ToList();

    public string BuildDownloadUrl(string filePath, string revision = "main", string endpoint = "https://huggingface.co")
    {
        return $"{endpoint.TrimEnd('/')}/{Id}/resolve/{revision}/{filePath.TrimStart('/')}";
    }
}

/// <summary>
/// Client for searching, exploring, and downloading AI models and GGUF quantizations from Hugging Face.
/// </summary>
public static class HuggingFaceClient
{
    private static readonly HttpClient _http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
    private static readonly Regex RepoIdRegex = new Regex(@"^(?:https?://[^/]+/)?([a-zA-Z0-9\-_.]+/[a-zA-Z0-9\-_.]+)", RegexOptions.Compiled);

    /// <summary>
    /// Parses a model repo ID (e.g. "Qwen/Qwen2.5-Coder-7B-GGUF") from a raw string or URL.
    /// </summary>
    public static string? ParseRepoId(string input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var clean = input.Trim().TrimEnd('/');
        var match = RepoIdRegex.Match(clean);
        if (match.Success)
        {
            return match.Groups[1].Value;
        }
        return null;
    }

    /// <summary>
    /// Fetches model metadata and file tree from Hugging Face API.
    /// </summary>
    public static async Task<HuggingFaceModelInfo?> FetchModelInfoAsync(
        string repoIdOrUrl,
        string? apiToken = null,
        string endpoint = "https://huggingface.co",
        CancellationToken ct = default)
    {
        var repoId = ParseRepoId(repoIdOrUrl);
        if (string.IsNullOrEmpty(repoId)) return null;

        var parts = repoId.Split('/', 2);
        var author = parts[0];
        var modelName = parts.Length > 1 ? parts[1] : repoId;

        var apiUrl = $"{endpoint.TrimEnd('/')}/api/models/{repoId}";
        using var req = new HttpRequestMessage(HttpMethod.Get, apiUrl);
        req.Headers.TryAddWithoutValidation("User-Agent", "UniversalDownloader/2.0");
        if (!string.IsNullOrWhiteSpace(apiToken))
        {
            req.Headers.TryAddWithoutValidation("Authorization", $"Bearer {apiToken.Trim()}");
        }

        using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode) return null;

        var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var info = new HuggingFaceModelInfo
        {
            Id = repoId,
            Author = author,
            ModelName = modelName,
            PipelineTag = root.TryGetProperty("pipeline_tag", out var pt) ? pt.GetString() : null,
            Downloads = root.TryGetProperty("downloads", out var dl) ? dl.GetInt64() : 0,
            Likes = root.TryGetProperty("likes", out var lk) ? lk.GetInt64() : 0,
        };

        // Fetch file tree
        var treeUrl = $"{endpoint.TrimEnd('/')}/api/models/{repoId}/tree/main";
        using var treeReq = new HttpRequestMessage(HttpMethod.Get, treeUrl);
        treeReq.Headers.TryAddWithoutValidation("User-Agent", "UniversalDownloader/2.0");
        if (!string.IsNullOrWhiteSpace(apiToken))
        {
            treeReq.Headers.TryAddWithoutValidation("Authorization", $"Bearer {apiToken.Trim()}");
        }

        using var treeResp = await _http.SendAsync(treeReq, ct).ConfigureAwait(false);
        if (treeResp.IsSuccessStatusCode)
        {
            var treeJson = await treeResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var treeDoc = JsonDocument.Parse(treeJson);
            if (treeDoc.RootElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in treeDoc.RootElement.EnumerateArray())
                {
                    var file = JsonSerializer.Deserialize(item.GetRawText(), DownloaderJsonContext.Default.HuggingFaceModelFile);
                    if (file != null && file.Type == "file")
                    {
                        info.Files.Add(file);
                    }
                }
            }
        }

        return info;
    }
}
