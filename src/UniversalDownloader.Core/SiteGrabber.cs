using System.Net.Http.Headers;
using System.Text.RegularExpressions;

namespace UniversalDownloader.Core;

public enum GrabberScope
{
    SameHost = 0,
    SameDomain = 1,
    SubPath = 2,
    Any = 3
}

public class GrabberConfig
{
    public string StartUrl { get; set; } = string.Empty;
    public int MaxDepth { get; set; } = 2;
    public GrabberScope Scope { get; set; } = GrabberScope.SameHost;
    public List<string> AllowedExtensions { get; set; } = new List<string>();
    public bool IncludeEmbeddedMedia { get; set; } = true;
    public int MaxPages { get; set; } = 50;
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(10);
}

public class GrabbedFile
{
    public string Url { get; set; } = string.Empty;
    public string FileName => Path.GetFileName(new Uri(Url).AbsolutePath);
    public string Extension => Path.GetExtension(FileName).TrimStart('.').ToLowerInvariant();
    public string SourcePageUrl { get; set; } = string.Empty;
    public int DiscoveredAtDepth { get; set; }
}

/// <summary>
/// Recursive, bounded web crawler that discovers downloadable files and embedded media.
/// </summary>
public static class SiteGrabber
{
    private static readonly Regex HrefRegex = new Regex(@"<a\s+(?:[^>]*?\s+)?href=[""']([^""'#]+)[""']", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex MediaSrcRegex = new Regex(@"<(?:img|video|audio|source)\s+(?:[^>]*?\s+)?src=[""']([^""'#]+)[""']", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly HashSet<string> CommonFileExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "pdf", "zip", "rar", "7z", "tar", "gz", "iso", "exe", "msi", "dmg", "apk",
        "mp4", "mkv", "webm", "avi", "mov", "flv", "mp3", "m4a", "flac", "wav", "ogg",
        "jpg", "jpeg", "png", "webp", "gif", "svg"
    };

    public static async Task<List<GrabbedFile>> CrawlAsync(
        GrabberConfig config,
        IProgress<GrabbedFile>? onFileFound = null,
        CancellationToken ct = default)
    {
        var foundFiles = new List<GrabbedFile>();
        var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var visitedPages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (!Uri.TryCreate(config.StartUrl, UriKind.Absolute, out var startUri))
        {
            return foundFiles;
        }

        using var client = new HttpClient { Timeout = config.Timeout };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "UniversalDownloader/2.0 (SiteGrabber)");

        var queue = new Queue<(Uri Uri, int Depth)>();
        queue.Enqueue((startUri, 0));
        visitedPages.Add(startUri.AbsoluteUri);

        while (queue.Count > 0 && visitedPages.Count <= config.MaxPages)
        {
            ct.ThrowIfCancellationRequested();
            var (currentUri, depth) = queue.Dequeue();

            string html;
            try
            {
                using var resp = await client.GetAsync(currentUri, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) continue;

                var contentType = resp.Content.Headers.ContentType?.MediaType?.ToLowerInvariant() ?? "";
                if (!contentType.Contains("html") && !contentType.Contains("xml") && !contentType.Contains("text"))
                {
                    // Direct file response at start URL
                    TryAddFile(currentUri.AbsoluteUri, currentUri.AbsoluteUri, depth);
                    continue;
                }

                html = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            }
            catch
            {
                continue;
            }

            // Extract links
            var linkMatches = HrefRegex.Matches(html);
            foreach (Match match in linkMatches)
            {
                var rawLink = match.Groups[1].Value.Trim();
                if (Uri.TryCreate(currentUri, rawLink, out var resolvedUri))
                {
                    if (resolvedUri.Scheme != "http" && resolvedUri.Scheme != "https") continue;

                    string ext = Path.GetExtension(resolvedUri.AbsolutePath).TrimStart('.').ToLowerInvariant();
                    bool isFile = !string.IsNullOrEmpty(ext) && (config.AllowedExtensions.Count > 0
                        ? config.AllowedExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase)
                        : CommonFileExtensions.Contains(ext));

                    if (isFile)
                    {
                        TryAddFile(resolvedUri.AbsoluteUri, currentUri.AbsoluteUri, depth + 1);
                    }
                    else if (depth < config.MaxDepth && IsWithinScope(startUri, resolvedUri, config.Scope))
                    {
                        if (visitedPages.Add(resolvedUri.AbsoluteUri))
                        {
                            queue.Enqueue((resolvedUri, depth + 1));
                        }
                    }
                }
            }

            // Extract embedded media
            if (config.IncludeEmbeddedMedia)
            {
                var mediaMatches = MediaSrcRegex.Matches(html);
                foreach (Match match in mediaMatches)
                {
                    var rawMedia = match.Groups[1].Value.Trim();
                    if (Uri.TryCreate(currentUri, rawMedia, out var mediaUri))
                    {
                        if (mediaUri.Scheme == "http" || mediaUri.Scheme == "https")
                        {
                            TryAddFile(mediaUri.AbsoluteUri, currentUri.AbsoluteUri, depth + 1);
                        }
                    }
                }
            }
        }

        void TryAddFile(string fileUrl, string sourcePage, int d)
        {
            if (seenUrls.Add(fileUrl))
            {
                var item = new GrabbedFile
                {
                    Url = fileUrl,
                    SourcePageUrl = sourcePage,
                    DiscoveredAtDepth = d,
                };
                foundFiles.Add(item);
                onFileFound?.Report(item);
            }
        }

        return foundFiles;
    }

    public static bool IsWithinScope(Uri baseUri, Uri targetUri, GrabberScope scope)
    {
        return scope switch
        {
            GrabberScope.SameHost => string.Equals(baseUri.Host, targetUri.Host, StringComparison.OrdinalIgnoreCase),
            GrabberScope.SameDomain => GetRegistrableDomain(baseUri.Host).Equals(GetRegistrableDomain(targetUri.Host), StringComparison.OrdinalIgnoreCase),
            GrabberScope.SubPath => string.Equals(baseUri.Host, targetUri.Host, StringComparison.OrdinalIgnoreCase) &&
                                   targetUri.AbsolutePath.StartsWith(baseUri.AbsolutePath, StringComparison.OrdinalIgnoreCase),
            GrabberScope.Any => true,
            _ => true
        };
    }

    private static string GetRegistrableDomain(string host)
    {
        var parts = host.Split('.');
        if (parts.Length <= 2) return host;
        return $"{parts[^2]}.{parts[^1]}";
    }
}
