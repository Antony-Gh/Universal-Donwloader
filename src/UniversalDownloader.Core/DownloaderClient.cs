using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using UniversalDownloader.Core.Models;

namespace UniversalDownloader.Core;

/// <summary>
/// High-speed asynchronous IPC client communicating with the Universal Downloader backend.
/// Supports both compiled standalone binary (downloader.exe) and Python script mode (downloader.py).
/// </summary>
public class DownloaderClient
{
    private volatile string _executableOrPython = string.Empty;
    private volatile string? _scriptPath;
    private readonly Task? _backendResolveTask;
    private Process? _currentProcess;
    private volatile bool _pauseRequested;
    private readonly object _lock = new();

    public event EventHandler<DownloadProgressEvent>? ProgressChanged;
    public event EventHandler<DownloadCompleteEvent>? DownloadCompleted;
    public event EventHandler<DownloadErrorEvent>? DownloadFailed;
    public event EventHandler<string>? StatusChanged;
    public event EventHandler<string>? RawOutputReceived;

    public DownloaderClient(string? customBinaryPath = null, string? customScriptPath = null)
    {
        // 1. If explicit standalone executable provided
        if (!string.IsNullOrWhiteSpace(customBinaryPath) && File.Exists(customBinaryPath))
        {
            _executableOrPython = Path.GetFullPath(customBinaryPath);
            _scriptPath = null;
            return;
        }

        // 2. Check for packaged dist/downloader (.exe on Windows, executable on Linux/macOS)
        var binaryName = PlatformUtils.GetBinaryName("downloader");
        var baseDir = AppDomain.CurrentDomain.BaseDirectory;

        // Search in base directory, current working directory, and upwards up to 8 directory levels for dist/downloader or downloader
        var candidatePaths = new List<string>
        {
            Path.Combine(baseDir, binaryName),
            Path.Combine(baseDir, "dist", binaryName),
            Path.Combine(Directory.GetCurrentDirectory(), binaryName),
            Path.Combine(Directory.GetCurrentDirectory(), "dist", binaryName),
        };

        var curDir = new DirectoryInfo(baseDir);
        for (int i = 0; i < 8 && curDir != null; i++)
        {
            candidatePaths.Add(Path.Combine(curDir.FullName, "dist", binaryName));
            candidatePaths.Add(Path.Combine(curDir.FullName, binaryName));
            curDir = curDir.Parent;
        }

        foreach (var path in candidatePaths)
        {
            if (File.Exists(path))
            {
                _executableOrPython = Path.GetFullPath(path);
                _scriptPath = null;
                return;
            }
        }

        // 2.5. Embedded resource fallback (single-file bundle): run SHA-256 verification and
        // extraction off the UI thread so MainWindow renders instantaneously on startup.
        PlatformUtils.SuppressWindowsErrorDialogs();
        var localBinDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UniversalDownloader", "bin");
        _executableOrPython = PlatformUtils.ResolvePythonExecutable();
        _scriptPath = ResolveFallbackScriptPath(baseDir, customScriptPath);

        _backendResolveTask = Task.Run(() =>
        {
            try
            {
                var extractedPath = TryExtractEmbeddedBackend(binaryName);
                if (extractedPath != null && File.Exists(extractedPath))
                {
                    _executableOrPython = extractedPath;
                    _scriptPath = null;
                }
                HealLocalBinDlls(localBinDir);
                TryExtractEmbeddedBackend(PlatformUtils.IsWindows ? "ffmpeg.exe" : "ffmpeg");
                TryExtractEmbeddedBackend(PlatformUtils.IsWindows ? "ffprobe.exe" : "ffprobe");
                TryExtractAllEmbeddedDlls(localBinDir);
            }
            catch { }
        });
    }

    private static string ResolveFallbackScriptPath(string baseDir, string? customScriptPath)
    {
        if (!string.IsNullOrWhiteSpace(customScriptPath))
            return customScriptPath;

        var pythonCandidates = new List<string>
        {
            Path.Combine(baseDir, "downloader.py"),
            Path.Combine(Directory.GetCurrentDirectory(), "downloader.py")
        };
        var curDir = new DirectoryInfo(baseDir);
        for (int i = 0; i < 8 && curDir != null; i++)
        {
            pythonCandidates.Add(Path.Combine(curDir.FullName, "downloader.py"));
            curDir = curDir.Parent;
        }
        foreach (var p in pythonCandidates)
        {
            if (File.Exists(p))
            {
                return Path.GetFullPath(p);
            }
        }
        return "downloader.py";
    }

    /// <summary>
    /// Download a media URL with real-time JSON streaming events.
    /// </summary>
    public async Task<DownloadCompleteEvent> DownloadAsync(
        string url,
        DownloadOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        options ??= new DownloadOptions();
        var arguments = new List<string>();

        if (_scriptPath != null)
        {
            arguments.Add($"\"{_scriptPath}\"");
        }

        arguments.Add("--json-stream");
        arguments.AddRange(options.BuildCliArguments());
        arguments.Add($"\"{url}\"");

        DownloadCompleteEvent? completedResult = null;
        string? failureMessage = null;
        var tcs = new TaskCompletionSource<DownloadCompleteEvent>(TaskCreationOptions.RunContinuationsAsynchronously);

        void OnLineReceived(string line)
            => ProcessJsonStreamLine(line, ref completedResult, ref failureMessage);

        using var registration = cancellationToken.Register(() =>
        {
            Cancel();
            tcs.TrySetCanceled(cancellationToken);
        });

        int exitCode = await RunProcessAsync(arguments, OnLineReceived, cancellationToken);

        if (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }

        if (completedResult != null)
        {
            return completedResult;
        }

        throw new Exception(failureMessage ?? $"Download process exited with code {exitCode}.");
    }

    internal void ProcessJsonStreamLine(
        string line,
        ref DownloadCompleteEvent? completedResult,
        ref string? failureMessage)
    {
        if (string.IsNullOrWhiteSpace(line)) return;

        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.TryGetProperty("event", out var eventProp))
            {
                var eventName = eventProp.GetString();
                switch (eventName)
                {
                    case "stage":
                        var stageName = root.TryGetProperty("stage", out var stProp) ? stProp.GetString() : "stage";
                        var stageMsg = root.TryGetProperty("message", out var msgProp) ? msgProp.GetString() : "Preparing...";
                        StatusChanged?.Invoke(this, stageMsg ?? "Preparing...");
                        RawOutputReceived?.Invoke(this, $"[{stageName}] {stageMsg}");
                        return;

                    case "progress":
                        DownloadProgressEvent? prog = null;
                        try
                        {
                            prog = JsonSerializer.Deserialize(line, DownloaderJsonContext.Default.DownloadProgressEvent);
                        }
                        catch (JsonException)
                        {
                            prog = ParseProgressEventFallback(root);
                        }
                        if (prog != null)
                        {
                            ProgressChanged?.Invoke(this, prog);
                        }
                        return; // Always suppress raw high-frequency JSON progress events from terminal output

                    case "postprocess":
                        StatusChanged?.Invoke(this, "Processing media container...");
                        RawOutputReceived?.Invoke(this, "[Processing] Merging audio and video tracks with FFmpeg...");
                        return;

                    case "complete":
                        completedResult = JsonSerializer.Deserialize(line, DownloaderJsonContext.Default.DownloadCompleteEvent);
                        if (completedResult != null)
                        {
                            DownloadCompleted?.Invoke(this, completedResult);
                            RawOutputReceived?.Invoke(this, $"[Complete] Download finished: {completedResult.Title ?? completedResult.Url}");
                        }
                        return;

                    case "error":
                        var errEvt = JsonSerializer.Deserialize(line, DownloaderJsonContext.Default.DownloadErrorEvent);
                        failureMessage = errEvt?.Error ?? "Unknown download error.";
                        if (errEvt != null)
                        {
                            DownloadFailed?.Invoke(this, errEvt);
                            RawOutputReceived?.Invoke(this, $"[Error] {failureMessage}");
                        }
                        return;
                }
            }

            if (root.TryGetProperty("success", out var successProp))
            {
                if (!successProp.GetBoolean() && root.TryGetProperty("error", out var errProp))
                {
                    var errMsg = errProp.GetString() ?? "Operation failed.";
                    failureMessage ??= errMsg;
                    RawOutputReceived?.Invoke(this, $"[Error] {errMsg}");
                }
                return; // Suppress raw JSON CLI summary from terminal
            }
        }
        catch (JsonException)
        {
            // Non-JSON standard line (e.g. logger outputs, engine notices, ffmpeg output)
        }

        RawOutputReceived?.Invoke(this, line);
    }

    private static DownloadProgressEvent ParseProgressEventFallback(JsonElement root)
    {
        static double? ReadDouble(JsonElement obj, string name)
        {
            if (obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Number && prop.TryGetDouble(out var d) && double.IsFinite(d))
                return d;
            return null;
        }

        var dl = (long)Math.Round(ReadDouble(root, "downloaded_bytes") ?? 0);
        var totalRaw = ReadDouble(root, "total_bytes");
        long? total = totalRaw.HasValue ? (long)Math.Round(totalRaw.Value) : null;
        var pct = ReadDouble(root, "percent") ?? (total is > 0 ? dl * 100.0 / total.Value : 0.0);
        var speed = ReadDouble(root, "speed");
        var etaRaw = ReadDouble(root, "eta");
        int? eta = etaRaw.HasValue ? (int)Math.Clamp(Math.Round(etaRaw.Value), int.MinValue, int.MaxValue) : null;
        var status = root.TryGetProperty("status", out var st) && st.ValueKind == JsonValueKind.String ? (st.GetString() ?? "downloading") : "downloading";
        var filename = root.TryGetProperty("filename", out var fn) && fn.ValueKind == JsonValueKind.String ? fn.GetString() : null;

        return new DownloadProgressEvent
        {
            Status = status,
            DownloadedBytes = dl,
            TotalBytes = total,
            Percent = pct,
            Speed = speed,
            Eta = eta,
            Filename = filename,
        };
    }

    /// <summary>
    /// Fetch media metadata, title, uploader, duration, and thumbnail URL for a URL without downloading.
    /// </summary>
    public async Task<MediaMetadataModel?> GetMetadataAsync(
        string url,
        CancellationToken cancellationToken = default,
        string? cookiesFromBrowser = null,
        string? cookiesFile = null)
    {
        var cleanUrl = CleanMediaUrl(url);

        // Fast-path for TikTok: avoid 15-30s yt-dlp extraction and bot blocks
        if (IsTikTokUrl(cleanUrl))
        {
            var direct = await FetchTikTokMetadataDirectAsync(cleanUrl, cancellationToken);
            if (direct != null && !string.IsNullOrWhiteSpace(direct.Title))
            {
                return direct;
            }
        }
        // Fast-path for Facebook video/reel links (skip for profile URLs so profile.py extracts full profile info & real avatar)
        if (IsFacebookUrl(cleanUrl) && !IsFacebookProfileUrl(cleanUrl) && string.IsNullOrWhiteSpace(cookiesFromBrowser) && string.IsNullOrWhiteSpace(cookiesFile))
        {
            var direct = await FetchFacebookMetadataDirectAsync(cleanUrl, cancellationToken);
            if (direct != null && !string.IsNullOrWhiteSpace(direct.Title))
            {
                return direct;
            }
        }

        var arguments = new List<string>();
        if (_scriptPath != null) arguments.Add($"\"{_scriptPath}\"");
        if (!string.IsNullOrWhiteSpace(cookiesFromBrowser))
        {
            arguments.Add("--cookies-from-browser");
            arguments.Add(cookiesFromBrowser);
        }
        if (!string.IsNullOrWhiteSpace(cookiesFile))
        {
            arguments.Add("--cookies");
            arguments.Add($"\"{cookiesFile}\"");
        }
        arguments.Add("--metadata");
        arguments.Add($"\"{cleanUrl}\"");
        arguments.Add("--json");

        var output = await RunProcessAndCaptureOutputAsync(arguments, cancellationToken);
        MediaMetadataModel? result = null;
        if (!string.IsNullOrWhiteSpace(output))
        {
            var jsonStart = output.IndexOf('{');
            var jsonEnd = output.LastIndexOf('}');
            if (jsonStart >= 0 && jsonEnd > jsonStart)
            {
                var candidateJson = output.Substring(jsonStart, jsonEnd - jsonStart + 1);
                try
                {
                    result = JsonSerializer.Deserialize(candidateJson, DownloaderJsonContext.Default.MediaMetadataModel);
                }
                catch (JsonException ex)
                {
                    RawOutputReceived?.Invoke(this, $"[Warning] Backend metadata response could not be parsed: {ex.Message}");
                }
            }
        }

        if (result != null && !string.IsNullOrWhiteSpace(result.Title))
        {
            return result;
        }

        // Direct fallbacks if backend returned null or extraction was blocked
        if (IsYouTubeUrl(cleanUrl))
        {
            var direct = await FetchYouTubeMetadataDirectAsync(cleanUrl, cancellationToken);
            if (direct != null && !string.IsNullOrWhiteSpace(direct.Title)) return direct;
        }
        if (IsTikTokUrl(cleanUrl))
        {
            var direct = await FetchTikTokMetadataDirectAsync(cleanUrl, cancellationToken);
            if (direct != null && !string.IsNullOrWhiteSpace(direct.Title)) return direct;
        }
        if (IsFacebookUrl(cleanUrl))
        {
            var direct = await FetchFacebookMetadataDirectAsync(cleanUrl, cancellationToken);
            if (direct != null && !string.IsNullOrWhiteSpace(direct.Title)) return direct;
        }

        // Universal OpenGraph fallback for any media URL
        var ogDirect = await FetchOpenGraphMetadataDirectAsync(cleanUrl, cancellationToken);
        if (ogDirect != null && !string.IsNullOrWhiteSpace(ogDirect.Title))
        {
            return ogDirect;
        }

        return (result != null && !string.IsNullOrWhiteSpace(result.Title)) ? result : null;
    }

    public static HttpClient CreateIpv4PreferredHttpClient(TimeSpan timeout)
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            ConnectCallback = async (context, ct) =>
            {
                var addrs = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, ct);
                var ordered = addrs.OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1).ToArray();
                Exception? lastError = null;
                foreach (var addr in ordered)
                {
                    var socket = new Socket(addr.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                    try
                    {
                        using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                        attemptCts.CancelAfter(TimeSpan.FromSeconds(5));
                        await socket.ConnectAsync(new IPEndPoint(addr, context.DnsEndPoint.Port), attemptCts.Token);
                        return new NetworkStream(socket, ownsSocket: true);
                    }
                    catch (Exception ex)
                    {
                        lastError = ex;
                        socket.Dispose();
                    }
                }
                throw lastError ?? new SocketException((int)SocketError.HostNotFound);
            }
        };
        return new HttpClient(handler) { Timeout = timeout };
    }

    public static bool IsUnrenderableThumbnailUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return true;
        var lowered = url.Trim().ToLowerInvariant();
        return lowered.Contains("lookaside.fbsbx.com/lookaside/crawler") ||
               lowered.Contains("/rsrc.php/") ||
               lowered.Contains("static.xx.fbcdn.net/rsrc");
    }

    public static bool IsYouTubeUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        var lowered = url.ToLowerInvariant();
        return lowered.Contains("youtube.com") || lowered.Contains("youtu.be");
    }

    public static bool IsFacebookProfileUrl(string? url)
    {
        if (!IsFacebookUrl(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        var lower = uri.AbsoluteUri.ToLowerInvariant();
        if (lower.Contains("fb.watch") || lower.Contains("/videos") || lower.Contains("/reel") ||
            lower.Contains("/watch") || lower.Contains("/posts") || lower.Contains("/share") ||
            lower.Contains("/photo") || lower.Contains("/events") || lower.Contains("/groups/"))
        {
            return false;
        }
        var path = uri.AbsolutePath.Trim('/');
        if (string.IsNullOrWhiteSpace(path)) return false;
        return path.StartsWith("profile.php", StringComparison.OrdinalIgnoreCase) ||
               path.StartsWith("people/", StringComparison.OrdinalIgnoreCase) ||
               !path.Contains('/');
    }

    public static bool IsTikTokUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        var lowered = url.ToLowerInvariant();
        return lowered.Contains("tiktok.com") || lowered.Contains("vt.tiktok.com");
    }

    public static bool IsFacebookUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        var lowered = url.ToLowerInvariant();
        return lowered.Contains("facebook.com") || lowered.Contains("fb.watch") || lowered.Contains("fb.com");
    }

    public static string CleanMediaUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return string.Empty;
        var trimmed = url.Trim();
        if ((IsTikTokUrl(trimmed) || IsFacebookUrl(trimmed)) && trimmed.Contains('?'))
        {
            return trimmed.Split('?')[0].Trim();
        }
        return trimmed;
    }

    public static string? ExtractHtmlTagContent(string html, string propertyOrName)
    {
        if (string.IsNullOrWhiteSpace(html) || string.IsNullOrWhiteSpace(propertyOrName)) return null;
        var p = Regex.Escape(propertyOrName);
        var match = Regex.Match(
            html,
            $@"(?i)<meta\s+[^>]*(?:property|name)\s*=\s*[""']{p}[""'][^>]*content\s*=\s*[""']([^""']+)[""']|" +
            $@"(?i)<meta\s+[^>]*content\s*=\s*[""']([^""']+)[""'][^>]*(?:property|name)\s*=\s*[""']{p}[""']",
            RegexOptions.Singleline
        );
        if (match.Success)
        {
            var raw = !string.IsNullOrEmpty(match.Groups[1].Value) ? match.Groups[1].Value : match.Groups[2].Value;
            var decoded = System.Net.WebUtility.HtmlDecode(raw).Trim();
            return decoded.Replace("&amp;", "&");
        }
        return null;
    }

    private static void HealLocalBinDlls(string binDir)
    {
        if (!OperatingSystem.IsWindows() || !Directory.Exists(binDir)) return;
        PlatformUtils.SuppressWindowsErrorDialogs();
        var ff = Path.Combine(binDir, "ffmpeg.exe");
        var probe = Path.Combine(binDir, "ffprobe.exe");

        bool ffNeedsRepair = File.Exists(ff) && !PlatformUtils.IsBinaryRunnable(ff);
        bool probeNeedsRepair = File.Exists(probe) && !PlatformUtils.IsBinaryRunnable(probe);
        if (!ffNeedsRepair && !probeNeedsRepair) return;

        string[] donors = [
            AppDomain.CurrentDomain.BaseDirectory,
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dist"),
            Path.Combine(Directory.GetCurrentDirectory(), "dist"),
            Directory.GetCurrentDirectory(),
            @"C:\ffmpeg\bin",
            @"C:\Program Files\ffmpeg\bin",
            @"C:\Program Files (x86)\ffmpeg\bin",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "scoop", "apps", "ffmpeg", "current", "bin"),
            @"C:\Program Files\Lenovo",
            @"C:\ProgramData\Lenovo",
            @"C:\Program Files\obs-studio\bin\64bit"
        ];

        foreach (var donor in donors)
        {
            if (Directory.Exists(donor))
            {
                var dlls = Directory.GetFiles(donor, "*.dll");
                if (dlls.Length > 0)
                {
                    foreach (var dll in dlls)
                    {
                        var dest = Path.Combine(binDir, Path.GetFileName(dll));
                        if (!File.Exists(dest))
                        {
                            try { File.Copy(dll, dest, true); } catch { }
                        }
                    }
                    if ((!File.Exists(ff) || PlatformUtils.IsBinaryRunnable(ff)) &&
                        (!File.Exists(probe) || PlatformUtils.IsBinaryRunnable(probe)))
                    {
                        break;
                    }
                }
            }
        }

        // If binaries in binDir still cannot run, clean them so they don't corrupt yt-dlp or ffmpeg invocations
        try
        {
            if (File.Exists(ff) && !PlatformUtils.IsBinaryRunnable(ff)) File.Delete(ff);
            if (File.Exists(probe) && !PlatformUtils.IsBinaryRunnable(probe)) File.Delete(probe);
        }
        catch { }
    }

    public static async Task<MediaMetadataModel?> FetchTikTokMetadataDirectAsync(string rawUrl, CancellationToken cancellationToken = default)
    {
        var cleanUrl = CleanMediaUrl(rawUrl);

        // 1. Try TikWM API (provides full video caption, duration, view count, and clean thumbnail)
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            http.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0.0.0 Safari/537.36");
            var encoded = Uri.EscapeDataString(cleanUrl);
            var resp = await http.GetAsync($"https://www.tikwm.com/api/?url={encoded}", cancellationToken);
            if (resp.IsSuccessStatusCode)
            {
                var json = await resp.Content.ReadAsStringAsync(cancellationToken);
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (root.TryGetProperty("code", out var code) &&
                    code.ValueKind == JsonValueKind.Number &&
                    code.TryGetInt32(out var codeValue) &&
                    codeValue == 0 &&
                    root.TryGetProperty("data", out var data))
                {
                    var authorRaw = data.TryGetProperty("author", out var authObj) && authObj.TryGetProperty("nickname", out var nn)
                        ? nn.GetString()
                        : null;
                    var author = !string.IsNullOrWhiteSpace(authorRaw) ? System.Net.WebUtility.HtmlDecode(authorRaw).Trim() : "TikTok Creator";
                    var rawTitle = data.TryGetProperty("title", out var tp) ? tp.GetString() : null;
                    var title = !string.IsNullOrWhiteSpace(rawTitle)
                        ? System.Net.WebUtility.HtmlDecode(rawTitle).Trim()
                        : $"TikTok Video by {author}";
                    var cover = data.TryGetProperty("cover", out var cp) ? cp.GetString() : null;
                    if (!string.IsNullOrWhiteSpace(cover)) cover = System.Net.WebUtility.HtmlDecode(cover).Trim().Replace("&amp;", "&");

                    long? views = null;
                    if (data.TryGetProperty("play_count", out var pc) && pc.TryGetInt64(out var pcv) && pcv > 0)
                    {
                        views = pcv;
                    }
                    int? duration = null;
                    if (data.TryGetProperty("duration", out var dur) && dur.TryGetInt32(out var dv) && dv > 0)
                    {
                        duration = dv;
                    }

                    if (!string.IsNullOrWhiteSpace(title) && !string.IsNullOrWhiteSpace(cover))
                    {
                        return new MediaMetadataModel
                        {
                            Url = cleanUrl,
                            Platform = "tiktok",
                            Title = title,
                            Uploader = author,
                            Thumbnail = cover,
                            Description = title,
                            Duration = duration,
                            ViewCount = views,
                            Qualities = new List<string> { "Best (HD No Watermark)", "Audio Only (MP3)" },
                            Codecs = new List<string> { "h264" },
                            IsPlaylist = false,
                            PlaylistCount = 0
                        };
                    }
                }
            }
        }
        catch { }

        // 2. OpenGraph / social bot scraping fallback (fast, never blocked)
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            http.DefaultRequestHeaders.Add("User-Agent", "facebookexternalhit/1.1 (+http://www.facebook.com/externalhit_uatext.php)");
            http.DefaultRequestHeaders.Add("Accept", "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8");
            http.DefaultRequestHeaders.Add("Accept-Language", "en-US,en;q=0.9");

            var resp = await http.GetAsync(cleanUrl, cancellationToken);
            if (resp.IsSuccessStatusCode)
            {
                var htmlContent = await resp.Content.ReadAsStringAsync(cancellationToken);
                var rawTitle = ExtractHtmlTagContent(htmlContent, "og:title")
                    ?? ExtractHtmlTagContent(htmlContent, "twitter:title")
                    ?? ExtractHtmlTagContent(htmlContent, "lark:url:video_title")
                    ?? Regex.Match(htmlContent, @"<title>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline).Groups[1].Value;
                var rawImage = ExtractHtmlTagContent(htmlContent, "og:image")
                    ?? ExtractHtmlTagContent(htmlContent, "twitter:image")
                    ?? ExtractHtmlTagContent(htmlContent, "lark:url:video_cover_image_url");
                var rawDesc = ExtractHtmlTagContent(htmlContent, "og:description")
                    ?? ExtractHtmlTagContent(htmlContent, "twitter:description");

                if (!string.IsNullOrWhiteSpace(rawTitle) || !string.IsNullOrWhiteSpace(rawImage))
                {
                    var cleanTitle = System.Net.WebUtility.HtmlDecode(rawTitle).Trim();
                    var cleanImage = !string.IsNullOrWhiteSpace(rawImage) ? System.Net.WebUtility.HtmlDecode(rawImage).Trim().Replace("&amp;", "&") : null;
                    var cleanDesc = !string.IsNullOrWhiteSpace(rawDesc) ? System.Net.WebUtility.HtmlDecode(rawDesc).Trim() : null;

                    string author = "TikTok Creator";
                    string effectiveTitle = cleanTitle;

                    if (cleanTitle.StartsWith("TikTok · ", StringComparison.OrdinalIgnoreCase))
                    {
                        author = cleanTitle.Substring("TikTok · ".Length).Trim();
                        effectiveTitle = !string.IsNullOrWhiteSpace(cleanDesc) ? cleanDesc : cleanTitle;
                    }
                    else if (cleanTitle.Contains(" on TikTok", StringComparison.OrdinalIgnoreCase))
                    {
                        var idx = cleanTitle.IndexOf(" on TikTok", StringComparison.OrdinalIgnoreCase);
                        author = cleanTitle[..idx].Trim();
                        effectiveTitle = !string.IsNullOrWhiteSpace(cleanDesc) ? cleanDesc : cleanTitle;
                    }

                    if (author == "TikTok Creator" && Uri.TryCreate(cleanUrl, UriKind.Absolute, out var parsedUri))
                    {
                        var seg = parsedUri.Segments.FirstOrDefault(s => s.StartsWith("@"))?.Trim('/', '@');
                        if (!string.IsNullOrWhiteSpace(seg)) author = $"@{seg}";
                    }

                    return new MediaMetadataModel
                    {
                        Url = cleanUrl,
                        Platform = "tiktok",
                        Title = effectiveTitle,
                        Uploader = author,
                        Thumbnail = cleanImage,
                        Description = cleanDesc ?? effectiveTitle,
                        Qualities = new List<string> { "Best (HD No Watermark)", "Audio Only (MP3)" },
                        Codecs = new List<string> { "h264" },
                        IsPlaylist = false,
                        PlaylistCount = 0
                    };
                }
            }
        }
        catch { }

        // 3. Fallback: try universal OpenGraph scraping
        return await FetchOpenGraphMetadataDirectAsync(cleanUrl, cancellationToken);
    }

    public static async Task<MediaMetadataModel?> FetchYouTubeMetadataDirectAsync(string rawUrl, CancellationToken cancellationToken = default)
    {
        var cleanUrl = CleanMediaUrl(rawUrl);
        try
        {
            using var http = CreateIpv4PreferredHttpClient(TimeSpan.FromSeconds(6));
            http.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0.0.0 Safari/537.36");
            var oembedUrl = $"https://www.youtube.com/oembed?url={Uri.EscapeDataString(cleanUrl)}&format=json";
            var resp = await http.GetAsync(oembedUrl, cancellationToken);
            if (resp.IsSuccessStatusCode)
            {
                var json = await resp.Content.ReadAsStringAsync(cancellationToken);
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                var title = root.TryGetProperty("title", out var tEl) ? tEl.GetString() : null;
                var author = root.TryGetProperty("author_name", out var aEl) ? aEl.GetString() : null;
                var thumb = root.TryGetProperty("thumbnail_url", out var thEl) ? thEl.GetString() : null;
                if (!string.IsNullOrWhiteSpace(title))
                {
                    return new MediaMetadataModel
                    {
                        Url = cleanUrl,
                        Platform = "youtube",
                        Title = title,
                        Uploader = !string.IsNullOrWhiteSpace(author) ? author : "YouTube",
                        Thumbnail = thumb,
                        Qualities = new List<string> { "Best Available (Max)", "1080p", "720p", "480p", "Audio Only (MP3)" },
                        Codecs = new List<string> { "h264", "vp9", "av01" },
                        IsPlaylist = false,
                        PlaylistCount = 0
                    };
                }
            }
        }
        catch { }
        return null;
    }

    public static async Task<MediaMetadataModel?> FetchFacebookMetadataDirectAsync(string rawUrl, CancellationToken cancellationToken = default)
    {
        var cleanUrl = CleanMediaUrl(rawUrl);
        try
        {
            using var http = CreateIpv4PreferredHttpClient(TimeSpan.FromSeconds(6));
            http.DefaultRequestHeaders.Add("User-Agent", "facebookexternalhit/1.1 (+http://www.facebook.com/externalhit_uatext.php)");
            http.DefaultRequestHeaders.Add("Accept", "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8");
            http.DefaultRequestHeaders.Add("Accept-Language", "en-US,en;q=0.9");

            var resp = await http.GetAsync(cleanUrl, cancellationToken);
            if (resp.IsSuccessStatusCode)
            {
                var htmlContent = await resp.Content.ReadAsStringAsync(cancellationToken);
                var rawTitle = ExtractHtmlTagContent(htmlContent, "og:title")
                    ?? ExtractHtmlTagContent(htmlContent, "twitter:title")
                    ?? Regex.Match(htmlContent, @"<title>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline).Groups[1].Value;
                var rawDesc = ExtractHtmlTagContent(htmlContent, "og:description")
                    ?? ExtractHtmlTagContent(htmlContent, "twitter:description");
                var rawImage = ExtractHtmlTagContent(htmlContent, "og:image")
                    ?? ExtractHtmlTagContent(htmlContent, "twitter:image")
                    ?? ExtractHtmlTagContent(htmlContent, "og:image:secure_url");

                if (!string.IsNullOrWhiteSpace(rawTitle) || !string.IsNullOrWhiteSpace(rawImage))
                {
                    var cleanTitle = System.Net.WebUtility.HtmlDecode(rawTitle).Trim();
                    var cleanDesc = !string.IsNullOrWhiteSpace(rawDesc) ? System.Net.WebUtility.HtmlDecode(rawDesc).Trim() : null;
                    var cleanImage = !string.IsNullOrWhiteSpace(rawImage) ? System.Net.WebUtility.HtmlDecode(rawImage).Trim().Replace("&amp;", "&") : null;
                    if (IsUnrenderableThumbnailUrl(cleanImage))
                    {
                        cleanImage = null;
                    }

                    if (cleanTitle.StartsWith("Log in", StringComparison.OrdinalIgnoreCase) ||
                        cleanTitle.StartsWith("Sign up", StringComparison.OrdinalIgnoreCase) ||
                        cleanTitle.StartsWith("Login", StringComparison.OrdinalIgnoreCase))
                    {
                        cleanTitle = string.Empty;
                    }

                    if (string.IsNullOrWhiteSpace(cleanTitle) && string.IsNullOrWhiteSpace(cleanImage))
                    {
                        return null;
                    }

                    string author = "Facebook Creator";
                    string effectiveTitle = cleanTitle;

                    if (cleanTitle.Contains('|'))
                    {
                        var parts = cleanTitle.Split('|').Select(p => p.Trim()).Where(p => !string.IsNullOrEmpty(p)).ToArray();
                        if (parts.Length >= 2)
                        {
                            var lastPart = parts.Last();
                            if (lastPart.Length < 60)
                            {
                                author = lastPart;
                            }
                            // If first part has views/reactions, take middle or second part as the title
                            if (parts[0].Contains("views", StringComparison.OrdinalIgnoreCase) ||
                                parts[0].Contains("مشاهدة") ||
                                parts[0].Contains("reactions", StringComparison.OrdinalIgnoreCase) ||
                                parts[0].Contains("تفاعلاً"))
                            {
                                effectiveTitle = parts.Length > 2 ? parts[1] : (parts.Length > 1 ? parts[1] : cleanTitle);
                            }
                            else
                            {
                                effectiveTitle = parts[0];
                            }
                        }
                    }

                    return new MediaMetadataModel
                    {
                        Url = cleanUrl,
                        Platform = "facebook",
                        Title = !string.IsNullOrWhiteSpace(effectiveTitle) ? effectiveTitle : $"Facebook Video by {author}",
                        Uploader = author,
                        Thumbnail = cleanImage,
                        Description = cleanDesc ?? effectiveTitle,
                        Qualities = new List<string> { "Best (HD)", "Audio Only (MP3)" },
                        Codecs = new List<string> { "h264" },
                        IsPlaylist = false,
                        PlaylistCount = 0
                    };
                }
            }
        }
        catch { }

        return null;
    }

    public static async Task<MediaMetadataModel?> FetchOpenGraphMetadataDirectAsync(string rawUrl, CancellationToken cancellationToken = default)
    {
        try
        {
            using var http = CreateIpv4PreferredHttpClient(TimeSpan.FromSeconds(6));
            http.DefaultRequestHeaders.Add("User-Agent", "facebookexternalhit/1.1 (+http://www.facebook.com/externalhit_uatext.php)");
            var resp = await http.GetAsync(rawUrl, cancellationToken);
            if (resp.IsSuccessStatusCode)
            {
                var htmlContent = await resp.Content.ReadAsStringAsync(cancellationToken);
                var rawTitle = ExtractHtmlTagContent(htmlContent, "og:title")
                    ?? ExtractHtmlTagContent(htmlContent, "twitter:title")
                    ?? Regex.Match(htmlContent, @"<title>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline).Groups[1].Value;
                var rawDesc = ExtractHtmlTagContent(htmlContent, "og:description")
                    ?? ExtractHtmlTagContent(htmlContent, "twitter:description");
                var rawImage = ExtractHtmlTagContent(htmlContent, "og:image")
                    ?? ExtractHtmlTagContent(htmlContent, "twitter:image")
                    ?? ExtractHtmlTagContent(htmlContent, "og:image:secure_url");
                var siteName = ExtractHtmlTagContent(htmlContent, "og:site_name")
                    ?? ExtractHtmlTagContent(htmlContent, "twitter:site");

                if (!string.IsNullOrWhiteSpace(rawTitle) || !string.IsNullOrWhiteSpace(rawImage))
                {
                    var cleanTitle = System.Net.WebUtility.HtmlDecode(rawTitle).Trim();
                    var cleanDesc = !string.IsNullOrWhiteSpace(rawDesc) ? System.Net.WebUtility.HtmlDecode(rawDesc).Trim() : null;
                    var cleanImage = !string.IsNullOrWhiteSpace(rawImage) ? System.Net.WebUtility.HtmlDecode(rawImage).Trim().Replace("&amp;", "&") : null;
                    if (IsUnrenderableThumbnailUrl(cleanImage))
                    {
                        cleanImage = null;
                    }
                    var cleanSite = !string.IsNullOrWhiteSpace(siteName) ? System.Net.WebUtility.HtmlDecode(siteName).Trim() : null;

                    return new MediaMetadataModel
                    {
                        Url = rawUrl,
                        Platform = !string.IsNullOrWhiteSpace(cleanSite) ? cleanSite.ToLowerInvariant() : "media",
                        Title = cleanTitle,
                        Uploader = !string.IsNullOrWhiteSpace(cleanSite) ? cleanSite : "Creator",
                        Thumbnail = cleanImage,
                        Description = cleanDesc,
                        Qualities = new List<string> { "Best Quality", "Audio Only (MP3)" },
                        Codecs = new List<string> { "h264" },
                        IsPlaylist = false,
                        PlaylistCount = 0
                    };
                }
            }
        }
        catch { }

        return null;
    }

    /// <summary>
    /// Inspect available formats for a given URL without downloading.
    /// </summary>
    public async Task<List<FormatInfoModel>> GetFormatsAsync(
        string url,
        CancellationToken cancellationToken = default,
        string? cookiesFromBrowser = null,
        string? cookiesFile = null)
    {
        var result = await InspectFormatsDetailedAsync(url, cancellationToken, cookiesFromBrowser, cookiesFile);
        return result.Formats;
    }

    /// <summary>
    /// Inspect available formats and profile lock notices for a given URL without downloading.
    /// </summary>
    public async Task<FormatInspectionResult> InspectFormatsDetailedAsync(
        string url,
        CancellationToken cancellationToken = default,
        string? cookiesFromBrowser = null,
        string? cookiesFile = null)
    {
        var arguments = new List<string>();
        if (_scriptPath != null) arguments.Add($"\"{_scriptPath}\"");
        if (!string.IsNullOrWhiteSpace(cookiesFromBrowser))
        {
            arguments.Add("--cookies-from-browser");
            arguments.Add(cookiesFromBrowser);
        }
        if (!string.IsNullOrWhiteSpace(cookiesFile))
        {
            arguments.Add("--cookies");
            arguments.Add($"\"{cookiesFile}\"");
        }
        arguments.Add("--formats");
        arguments.Add($"\"{url}\"");
        arguments.Add("--json");

        var output = await RunProcessAndCaptureOutputAsync(arguments, cancellationToken);

        try
        {
            using var doc = JsonDocument.Parse(output);
            var root = doc.RootElement;
            var formats = root.TryGetProperty("formats", out var formatsArray)
                ? JsonSerializer.Deserialize(formatsArray.GetRawText(), DownloaderJsonContext.Default.ListFormatInfoModel) ?? new()
                : new List<FormatInfoModel>();

            var profileLocked = root.TryGetProperty("profile_locked", out var lockedProp) && lockedProp.ValueKind == JsonValueKind.True;
            var profileNotice = root.TryGetProperty("profile_notice", out var noticeProp) && noticeProp.ValueKind == JsonValueKind.String
                ? noticeProp.GetString()
                : null;
            var profileId = root.TryGetProperty("profile_id", out var idProp) && idProp.ValueKind == JsonValueKind.String
                ? idProp.GetString()
                : null;
            var bio = root.TryGetProperty("bio", out var bioProp) && bioProp.ValueKind == JsonValueKind.String
                ? bioProp.GetString()
                : null;
            var isVerified = root.TryGetProperty("is_verified", out var verProp) && verProp.ValueKind == JsonValueKind.True;
            var profileInfo = root.TryGetProperty("profile_info", out var infoArr) && infoArr.ValueKind == JsonValueKind.Array
                ? JsonSerializer.Deserialize(infoArr.GetRawText(), DownloaderJsonContext.Default.ListProfileInfoItemModel) ?? new()
                : new List<ProfileInfoItemModel>();

            var title = root.TryGetProperty("title", out var titleProp) && titleProp.ValueKind == JsonValueKind.String
                ? titleProp.GetString()
                : null;
            var uploader = root.TryGetProperty("uploader", out var upProp) && upProp.ValueKind == JsonValueKind.String
                ? upProp.GetString()
                : null;
            var thumbnail = root.TryGetProperty("thumbnail", out var thumbProp) && thumbProp.ValueKind == JsonValueKind.String
                ? thumbProp.GetString()
                : null;
            if (IsUnrenderableThumbnailUrl(thumbnail))
            {
                thumbnail = null;
            }
            if (string.IsNullOrWhiteSpace(thumbnail))
            {
                thumbnail = formats.FirstOrDefault(f => f.IsImage && !IsUnrenderableThumbnailUrl(f.DirectUrl))?.DirectUrl;
            }
            var durString = root.TryGetProperty("duration_string", out var dsProp) && dsProp.ValueKind == JsonValueKind.String
                ? dsProp.GetString()
                : null;
            long? views = GetPositiveInt64Property(root, "view_count");
            string? viewsFormatted = views.HasValue
                ? (views.Value >= 1_000_000 ? $"{views.Value / 1_000_000.0:F1}M views" : (views.Value >= 1_000 ? $"{views.Value / 1_000.0:F1}K views" : $"{views.Value:N0} views"))
                : null;

            if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(thumbnail))
            {
                MediaMetadataModel? fallbackMeta = null;
                if (IsYouTubeUrl(url))
                {
                    fallbackMeta = await FetchYouTubeMetadataDirectAsync(url, cancellationToken);
                }
                else if (IsTikTokUrl(url))
                {
                    fallbackMeta = await FetchTikTokMetadataDirectAsync(url, cancellationToken);
                }
                else if (IsFacebookUrl(url))
                {
                    fallbackMeta = await FetchFacebookMetadataDirectAsync(url, cancellationToken);
                }
                else
                {
                    fallbackMeta = await FetchOpenGraphMetadataDirectAsync(url, cancellationToken);
                }

                if (fallbackMeta != null)
                {
                    if (string.IsNullOrWhiteSpace(title) && !string.IsNullOrWhiteSpace(fallbackMeta.Title))
                        title = fallbackMeta.Title;
                    if (string.IsNullOrWhiteSpace(uploader) && !string.IsNullOrWhiteSpace(fallbackMeta.Uploader))
                        uploader = fallbackMeta.Uploader;
                    if (string.IsNullOrWhiteSpace(thumbnail) && !string.IsNullOrWhiteSpace(fallbackMeta.Thumbnail))
                        thumbnail = fallbackMeta.Thumbnail;
                    if (string.IsNullOrWhiteSpace(durString) && !string.IsNullOrWhiteSpace(fallbackMeta.DurationFormatted))
                        durString = fallbackMeta.DurationFormatted;
                    if (string.IsNullOrWhiteSpace(viewsFormatted) && !string.IsNullOrWhiteSpace(fallbackMeta.ViewCountFormatted))
                        viewsFormatted = fallbackMeta.ViewCountFormatted;
                }
            }

            if (formats.Count == 0 && IsTikTokUrl(url))
            {
                formats.Add(new FormatInfoModel
                {
                    FormatId = "best",
                    Extension = "mp4",
                    Resolution = "1080p",
                    FormatNote = "Best (HD No Watermark)",
                    VCodec = "h264",
                    ACodec = "aac"
                });
                formats.Add(new FormatInfoModel
                {
                    FormatId = "audio",
                    Extension = "mp3",
                    Resolution = "audio only",
                    FormatNote = "Audio Only (MP3)",
                    ACodec = "mp3"
                });
            }

            return new FormatInspectionResult
            {
                Formats = formats,
                ProfileLocked = profileLocked,
                ProfileNotice = profileNotice,
                ProfileId = profileId,
                Bio = bio,
                IsVerified = isVerified,
                ProfileInfo = profileInfo,
                Title = title,
                Uploader = uploader,
                Thumbnail = thumbnail,
                DurationFormatted = durString,
                ViewCountFormatted = viewsFormatted,
            };
        }
        catch (JsonException ex)
        {
            RawOutputReceived?.Invoke(this, $"[Warning] Stream inspection response could not be parsed; trying metadata fallback: {ex.Message}");
            MediaMetadataModel? fallbackMeta = null;
            if (IsTikTokUrl(url)) fallbackMeta = await FetchTikTokMetadataDirectAsync(url, cancellationToken);
            else if (IsFacebookUrl(url)) fallbackMeta = await FetchFacebookMetadataDirectAsync(url, cancellationToken);
            else fallbackMeta = await FetchOpenGraphMetadataDirectAsync(url, cancellationToken);

            if (fallbackMeta != null || IsTikTokUrl(url))
            {
                return new FormatInspectionResult
                {
                    Formats = new List<FormatInfoModel>
                    {
                        new() { FormatId = "best", Extension = "mp4", Resolution = "1080p", FormatNote = "Best (HD No Watermark)", VCodec = "h264", ACodec = "aac" },
                        new() { FormatId = "audio", Extension = "mp3", Resolution = "audio only", FormatNote = "Audio Only (MP3)", ACodec = "mp3" }
                    },
                    Title = fallbackMeta?.Title,
                    Uploader = fallbackMeta?.Uploader,
                    Thumbnail = fallbackMeta?.Thumbnail,
                    DurationFormatted = fallbackMeta?.DurationFormatted,
                    ViewCountFormatted = fallbackMeta?.ViewCountFormatted,
                };
            }
            throw new Exception($"Failed to parse formats JSON: {ex.Message}\nOutput: {output}");
        }
    }

    /// <summary>
    /// Fetch download history records from the backend SQLite database.
    /// </summary>
    public async Task<List<HistoryRecordModel>> GetHistoryAsync(
        int limit = 50,
        string? search = null,
        string? outputDirectory = null,
        CancellationToken cancellationToken = default)
    {
        var arguments = new List<string>();
        if (_scriptPath != null) arguments.Add($"\"{_scriptPath}\"");
        if (!string.IsNullOrWhiteSpace(outputDirectory))
        {
            arguments.Add("--output");
            arguments.Add($"\"{outputDirectory}\"");
        }
        arguments.Add("--history");
        arguments.Add(limit.ToString());

        if (!string.IsNullOrWhiteSpace(search))
        {
            arguments.Add("--history-search");
            arguments.Add($"\"{search}\"");
        }

        arguments.Add("--json");

        var output = await RunProcessAndCaptureOutputAsync(arguments, cancellationToken);
        if (string.IsNullOrWhiteSpace(output)) return new();

        try
        {
            var jsonArrayStart = output.IndexOf('[');
            var jsonArrayEnd = output.LastIndexOf(']');
            var candidate = (jsonArrayStart >= 0 && jsonArrayEnd > jsonArrayStart)
                ? output.Substring(jsonArrayStart, jsonArrayEnd - jsonArrayStart + 1)
                : output;
            return JsonSerializer.Deserialize(candidate, DownloaderJsonContext.Default.ListHistoryRecordModel) ?? new();
        }
        catch (JsonException ex)
        {
            RawOutputReceived?.Invoke(this, $"[Warning] History response could not be parsed: {ex.Message}");
            return new();
        }
    }

    /// <summary>
    /// Clear all records from the SQLite history database.
    /// </summary>
    public async Task<bool> ClearHistoryAsync(string? outputDirectory = null, CancellationToken cancellationToken = default)
    {
        var arguments = new List<string>();
        if (_scriptPath != null) arguments.Add($"\"{_scriptPath}\"");
        if (!string.IsNullOrWhiteSpace(outputDirectory))
        {
            arguments.Add("--output");
            arguments.Add($"\"{outputDirectory}\"");
        }
        arguments.Add("--history-clear");
        arguments.Add("--json");

        var output = await RunProcessAndCaptureOutputAsync(arguments, cancellationToken);
        return ParseClearHistorySuccess(output);
    }

    public static bool ParseClearHistorySuccess(string? output)
    {
        if (string.IsNullOrWhiteSpace(output)) return false;

        var start = output.LastIndexOf('{');
        var end = output.LastIndexOf('}');
        if (start >= 0 && end > start)
        {
            var candidate = output.Substring(start, end - start + 1);
            try
            {
                using var doc = JsonDocument.Parse(candidate);
                if (doc.RootElement.TryGetProperty("success", out var okProp) && okProp.ValueKind == JsonValueKind.True)
                {
                    return true;
                }
            }
            catch (JsonException) { }
        }

        return output.Contains("\"success\": true", StringComparison.OrdinalIgnoreCase)
            || output.Contains("\"success\":true", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Verify and repair backend runtime tools (FFmpeg, Deno JS runtime, yt-dlp, and EJS scripts).
    /// </summary>
    public async Task<RuntimeRepairResult?> RepairRuntimeAsync(CancellationToken cancellationToken = default)
    {
        var arguments = new List<string>();
        if (_scriptPath != null) arguments.Add($"\"{_scriptPath}\"");
        arguments.Add("--repair-runtime");
        arguments.Add("--json");

        var output = await RunProcessAndCaptureOutputAsync(arguments, cancellationToken).ConfigureAwait(false);
        return ParseRuntimeRepairResult(output);
    }

    public static RuntimeRepairResult? ParseRuntimeRepairResult(string? output)
    {
        if (string.IsNullOrWhiteSpace(output)) return null;
        var start = output.IndexOf('{');
        var end = output.LastIndexOf('}');
        if (start >= 0 && end > start)
        {
            var candidate = output.Substring(start, end - start + 1);
            try
            {
                return JsonSerializer.Deserialize(candidate, DownloaderJsonContext.Default.RuntimeRepairResult);
            }
            catch (JsonException) { }
        }
        return null;
    }

    /// <summary>
    /// Retrieve all configured channel/playlist subscriptions.
    /// </summary>
    public async Task<List<SubscriptionModel>> GetSubscriptionsAsync(CancellationToken cancellationToken = default)
    {
        var arguments = new List<string>();
        if (_scriptPath != null) arguments.Add($"\"{_scriptPath}\"");
        arguments.Add("--list-subscriptions");
        arguments.Add("--json");

        var output = await RunProcessAndCaptureOutputAsync(arguments, cancellationToken);
        if (string.IsNullOrWhiteSpace(output)) return new();

        try
        {
            using var doc = JsonDocument.Parse(output);
            if (doc.RootElement.TryGetProperty("subscriptions", out var subsElement))
            {
                return JsonSerializer.Deserialize(subsElement.GetRawText(), DownloaderJsonContext.Default.ListSubscriptionModel) ?? new();
            }
            return new();
        }
        catch (JsonException ex)
        {
            RawOutputReceived?.Invoke(this, $"[Warning] Subscription list response could not be parsed: {ex.Message}");
            return new();
        }
    }

    /// <summary>
    /// Add or update a channel/playlist subscription.
    /// </summary>
    public async Task<SubscriptionModel?> AddSubscriptionAsync(
        string url,
        bool audioOnly = false,
        string quality = "best",
        int maxDownloads = 5,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;

        var arguments = new List<string>();
        if (_scriptPath != null) arguments.Add($"\"{_scriptPath}\"");
        arguments.Add("--subscribe");
        arguments.Add($"\"{url.Trim()}\"");
        if (audioOnly) arguments.Add("--audio-only");
        if (!string.IsNullOrWhiteSpace(quality) && quality != "best")
        {
            arguments.Add("--quality");
            arguments.Add($"\"{quality}\"");
        }
        arguments.Add("--max-downloads");
        arguments.Add(Math.Clamp(maxDownloads, 1, 500).ToString());
        arguments.Add("--json");

        var output = await RunProcessAndCaptureOutputAsync(arguments, cancellationToken);
        if (string.IsNullOrWhiteSpace(output)) return null;

        try
        {
            using var doc = JsonDocument.Parse(output);
            if (doc.RootElement.TryGetProperty("subscription", out var subElement))
            {
                return JsonSerializer.Deserialize(subElement.GetRawText(), DownloaderJsonContext.Default.SubscriptionModel);
            }
            return null;
        }
        catch (JsonException ex)
        {
            RawOutputReceived?.Invoke(this, $"[Warning] Subscription response could not be parsed: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Remove a subscription by URL or numeric ID.
    /// </summary>
    public async Task<bool> RemoveSubscriptionAsync(string urlOrId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(urlOrId)) return false;

        var arguments = new List<string>();
        if (_scriptPath != null) arguments.Add($"\"{_scriptPath}\"");
        arguments.Add("--unsubscribe");
        arguments.Add($"\"{urlOrId.Trim()}\"");
        arguments.Add("--json");

        var output = await RunProcessAndCaptureOutputAsync(arguments, cancellationToken);
        return output.Contains("\"success\": true");
    }

    /// <summary>
    /// Sync all subscribed channels and playlists, downloading newly uploaded media.
    /// </summary>
    public async Task<SubscriptionSyncResult> SyncSubscriptionsAsync(
        DownloadOptions? baseOptions = null,
        CancellationToken cancellationToken = default)
    {
        var arguments = new List<string>();
        if (_scriptPath != null) arguments.Add($"\"{_scriptPath}\"");
        arguments.Add("--sync-subscriptions");
        if (baseOptions != null)
        {
            arguments.AddRange(baseOptions.BuildCliArguments());
        }
        arguments.Add("--json");

        var output = await RunProcessAndCaptureOutputAsync(arguments, cancellationToken);
        if (string.IsNullOrWhiteSpace(output))
        {
            return new SubscriptionSyncResult { Success = false, Total = 0, Synced = 0, Failed = 0 };
        }

        try
        {
            return JsonSerializer.Deserialize(output, DownloaderJsonContext.Default.SubscriptionSyncResult)
                   ?? new SubscriptionSyncResult { Success = false };
        }
        catch (JsonException ex)
        {
            RawOutputReceived?.Invoke(this, $"[Warning] Subscription sync response could not be parsed: {ex.Message}");
            return new SubscriptionSyncResult { Success = false };
        }
    }

    /// <summary>
    /// Search YouTube for videos matching a text query.
    /// </summary>
    public async Task<List<SearchResultModel>> SearchAsync(
        string query,
        int limit = 10,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return new();
        }

        var arguments = new List<string>();
        if (_scriptPath != null) arguments.Add($"\"{_scriptPath}\"");
        arguments.Add("--search");
        arguments.Add($"\"{query.Trim()}\"");
        arguments.Add("--search-limit");
        arguments.Add(Math.Clamp(limit, 1, 25).ToString());
        arguments.Add("--json");

        var output = await RunProcessAndCaptureOutputAsync(arguments, cancellationToken);
        if (string.IsNullOrWhiteSpace(output))
        {
            return new();
        }

        return ParseSearchResultsJson(output);
    }

    /// <summary>
    /// Parses JSON payload returned by `--search` via the source-generated AOT context.
    /// </summary>
    public static List<SearchResultModel> ParseSearchResultsJson(string output)
    {
        if (string.IsNullOrWhiteSpace(output)) return new();
        try
        {
            using var doc = JsonDocument.Parse(output);
            if (doc.RootElement.TryGetProperty("results", out var resultsEl) && resultsEl.ValueKind == JsonValueKind.Array)
            {
                return JsonSerializer.Deserialize(
                    resultsEl.GetRawText(),
                    DownloaderJsonContext.Default.ListSearchResultModel) ?? new();
            }
        }
        catch
        {
            // Parse error fallback
        }

        return new();
    }

    /// <summary>
    /// Fetch query autosuggestions from YouTube suggest service.
    /// </summary>
    public async Task<List<string>> GetSuggestionsAsync(
        string query,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return new();
        }

        var arguments = new List<string>();
        if (_scriptPath != null) arguments.Add($"\"{_scriptPath}\"");
        arguments.Add("--suggest");
        arguments.Add($"\"{query.Trim()}\"");
        arguments.Add("--json");

        var output = await RunProcessAndCaptureOutputAsync(arguments, cancellationToken);
        if (string.IsNullOrWhiteSpace(output))
        {
            return new();
        }

        try
        {
            using var doc = JsonDocument.Parse(output);
            if (doc.RootElement.TryGetProperty("suggestions", out var suggEl) && suggEl.ValueKind == JsonValueKind.Array)
            {
                var list = new List<string>();
                foreach (var el in suggEl.EnumerateArray())
                {
                    var str = el.GetString();
                    if (!string.IsNullOrWhiteSpace(str))
                    {
                        list.Add(str);
                    }
                }
                return list;
            }
        }
        catch
        {
            // Parse error fallback
        }

        return new();
    }

    /// <summary>
    /// Scan an arbitrary webpage for embedded video, audio, HLS (.m3u8), and DASH (.mpd) streams.
    /// </summary>
    public async Task<List<SniffedMediaModel>> SniffPageMediaAsync(
        string pageUrl,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(pageUrl)) return new();

        var arguments = new List<string>();
        if (_scriptPath != null) arguments.Add($"\"{_scriptPath}\"");
        arguments.Add("--sniff");
        arguments.Add($"\"{pageUrl.Trim()}\"");
        arguments.Add("--json");

        var output = await RunProcessAndCaptureOutputAsync(arguments, cancellationToken);
        if (string.IsNullOrWhiteSpace(output)) return new();
        return ParseSniffedMediaJson(output);
    }

    /// <summary>
    /// Parses JSON payload returned by `--sniff` via the source-generated AOT context.
    /// </summary>
    public static List<SniffedMediaModel> ParseSniffedMediaJson(string output)
    {
        if (string.IsNullOrWhiteSpace(output)) return new();
        try
        {
            using var doc = JsonDocument.Parse(output);
            if (doc.RootElement.TryGetProperty("media", out var mediaEl) && mediaEl.ValueKind == JsonValueKind.Array)
            {
                return JsonSerializer.Deserialize(
                    mediaEl.GetRawText(),
                    DownloaderJsonContext.Default.ListSniffedMediaModel) ?? new();
            }
        }
        catch
        {
            // Parse error fallback
        }

        return new();
    }

    /// <summary>
    /// Convert or remux a local media file using the bundled FFmpeg engine.
    /// </summary>
    public async Task<string> ConvertLocalMediaAsync(
        string inputFilePath,
        string targetFormat,
        bool remuxOnly = false,
        string? outputDirectory = null,
        CancellationToken cancellationToken = default)
    {
        var arguments = new List<string>();
        if (_scriptPath != null) arguments.Add($"\"{_scriptPath}\"");

        if (remuxOnly)
        {
            arguments.Add("--remux-video");
            arguments.Add(targetFormat.Trim().ToLowerInvariant());
        }
        else
        {
            arguments.Add("--convert");
            arguments.Add(targetFormat.Trim().ToLowerInvariant());
        }

        if (!string.IsNullOrWhiteSpace(outputDirectory))
        {
            arguments.Add("--output");
            arguments.Add($"\"{outputDirectory}\"");
        }

        arguments.Add("--json");
        arguments.Add($"\"{inputFilePath}\"");

        var output = await RunProcessAndCaptureOutputAsync(arguments, cancellationToken);
        if (string.IsNullOrWhiteSpace(output))
        {
            throw new Exception("Local conversion returned no output.");
        }

        using var doc = JsonDocument.Parse(output);
        if (doc.RootElement.TryGetProperty("success", out var okProp) && okProp.GetBoolean())
        {
            return doc.RootElement.TryGetProperty("output", out var outProp) ? outProp.GetString() ?? "" : "";
        }

        var errMsg = doc.RootElement.TryGetProperty("error", out var errProp)
            ? errProp.GetString()
            : "Local media conversion failed.";
        throw new Exception(errMsg);
    }

    /// <summary>
    /// Register the Browser Native Messaging Host (CoApp) for Chrome, Edge, and Firefox.
    /// </summary>
    public async Task<(bool Success, string Message)> RegisterNativeHostAsync(CancellationToken cancellationToken = default)
    {
        var arguments = new List<string>();
        if (_scriptPath != null) arguments.Add($"\"{_scriptPath}\"");
        arguments.Add("--register-native-host");
        arguments.Add("--json");

        var output = await RunProcessAndCaptureOutputAsync(arguments, cancellationToken);
        if (string.IsNullOrWhiteSpace(output))
        {
            return (false, "No response from backend.");
        }

        try
        {
            using var doc = JsonDocument.Parse(output);
            var ok = doc.RootElement.TryGetProperty("success", out var okProp) && okProp.GetBoolean();
            var msg = doc.RootElement.TryGetProperty("message", out var msgProp) ? msgProp.GetString() ?? "" : "";
            return (ok, msg);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    /// <summary>
    /// Download a public or cookie-authorized profile picture (accepts profile URL or platform:username).
    /// </summary>
    public async Task<string> DownloadProfilePictureAsync(
        string profileInput,
        string? outputDirectory = null,
        string? cookiesFromBrowser = null,
        string? cookiesFile = null,
        CancellationToken cancellationToken = default)
    {
        var arguments = new List<string>();
        if (_scriptPath != null) arguments.Add($"\"{_scriptPath}\"");
        if (!string.IsNullOrWhiteSpace(outputDirectory))
        {
            arguments.Add("--output");
            arguments.Add($"\"{outputDirectory}\"");
        }
        if (!string.IsNullOrWhiteSpace(cookiesFile))
        {
            arguments.Add("--cookies");
            arguments.Add($"\"{cookiesFile}\"");
        }
        else if (!string.IsNullOrWhiteSpace(cookiesFromBrowser))
        {
            arguments.Add("--cookies-from-browser");
            arguments.Add(cookiesFromBrowser);
        }
        arguments.Add("--profile");
        arguments.Add($"\"{profileInput}\"");
        arguments.Add("--json");

        var output = await RunProcessAndCaptureOutputAsync(arguments, cancellationToken);
        if (string.IsNullOrWhiteSpace(output))
        {
            throw new Exception("Backend returned no output while resolving profile picture.");
        }

        // Parse last JSON object in output (in case any diagnostic text preceded it)
        var jsonStart = output.LastIndexOf('{');
        var candidateJson = jsonStart >= 0 ? output[jsonStart..] : output;
        try
        {
            using var doc = JsonDocument.Parse(candidateJson);
            if (doc.RootElement.TryGetProperty("saved_profile", out var saved))
            {
                var path = saved.GetString();
                if (!string.IsNullOrWhiteSpace(path)) return path;
            }
            if (doc.RootElement.TryGetProperty("error", out var err))
            {
                throw new Exception(err.GetString() ?? "Profile picture download failed.");
            }
        }
        catch (JsonException) { }

        throw new Exception(output.Trim());
    }

    /// <summary>
    /// Download a public cover or banner photo from platforms like Facebook, Snapchat, X, etc.
    /// </summary>
    public async Task<string> DownloadCoverImageAsync(
        string profileInput,
        string? outputDirectory = null,
        string? cookiesFromBrowser = null,
        string? cookiesFile = null,
        CancellationToken cancellationToken = default)
    {
        var arguments = new List<string>();
        if (_scriptPath != null) arguments.Add($"\"{_scriptPath}\"");
        if (!string.IsNullOrWhiteSpace(outputDirectory))
        {
            arguments.Add("--output");
            arguments.Add($"\"{outputDirectory}\"");
        }
        if (!string.IsNullOrWhiteSpace(cookiesFile))
        {
            arguments.Add("--cookies");
            arguments.Add($"\"{cookiesFile}\"");
        }
        else if (!string.IsNullOrWhiteSpace(cookiesFromBrowser))
        {
            arguments.Add("--cookies-from-browser");
            arguments.Add(cookiesFromBrowser);
        }
        arguments.Add("--cover");
        arguments.Add($"\"{profileInput}\"");
        arguments.Add("--json");

        var output = await RunProcessAndCaptureOutputAsync(arguments, cancellationToken);
        if (string.IsNullOrWhiteSpace(output))
        {
            throw new Exception("Backend returned no output while resolving cover photo.");
        }

        // Parse last JSON object in output (in case any diagnostic text preceded it)
        var jsonStart = output.LastIndexOf('{');
        var candidateJson = jsonStart >= 0 ? output[jsonStart..] : output;
        try
        {
            using var doc = JsonDocument.Parse(candidateJson);
            if (doc.RootElement.TryGetProperty("saved_cover", out var savedCover))
            {
                var path = savedCover.GetString();
                if (!string.IsNullOrWhiteSpace(path)) return path;
            }
            if (doc.RootElement.TryGetProperty("saved_profile", out var savedProfile))
            {
                var path = savedProfile.GetString();
                if (!string.IsNullOrWhiteSpace(path)) return path;
            }
            if (doc.RootElement.TryGetProperty("error", out var err))
            {
                throw new Exception(err.GetString() ?? "Cover photo download failed.");
            }
        }
        catch (JsonException) { }

        throw new Exception(output.Trim());
    }

    /// <summary>
    /// Download a specific discovered profile or cover image URL directly (from Inspect Streams).
    /// </summary>
    public async Task<string> DownloadDirectImageAsync(
        string imageUrl,
        string? sourceProfileUrl = null,
        string? outputDirectory = null,
        string? cookiesFromBrowser = null,
        string? cookiesFile = null,
        bool enhanceHd = false,
        CancellationToken cancellationToken = default)
    {
        var arguments = new List<string>();
        if (_scriptPath != null) arguments.Add($"\"{_scriptPath}\"");
        if (!string.IsNullOrWhiteSpace(outputDirectory))
        {
            arguments.Add("--output");
            arguments.Add($"\"{outputDirectory}\"");
        }
        if (!string.IsNullOrWhiteSpace(cookiesFile))
        {
            arguments.Add("--cookies");
            arguments.Add($"\"{cookiesFile}\"");
        }
        else if (!string.IsNullOrWhiteSpace(cookiesFromBrowser))
        {
            arguments.Add("--cookies-from-browser");
            arguments.Add(cookiesFromBrowser);
        }
        if (!string.IsNullOrWhiteSpace(sourceProfileUrl))
        {
            arguments.Add("--profile-source-url");
            arguments.Add($"\"{sourceProfileUrl}\"");
        }
        if (enhanceHd)
        {
            arguments.Add("--enhance-hd");
        }
        arguments.Add("--profile-image-url");
        arguments.Add($"\"{imageUrl}\"");
        arguments.Add("--json");

        var output = await RunProcessAndCaptureOutputAsync(arguments, cancellationToken);
        if (string.IsNullOrWhiteSpace(output))
        {
            throw new Exception("Backend returned no output while downloading image.");
        }

        var jsonStart = output.LastIndexOf('{');
        var candidateJson = jsonStart >= 0 ? output[jsonStart..] : output;
        try
        {
            using var doc = JsonDocument.Parse(candidateJson);
            if (doc.RootElement.TryGetProperty("saved_profile", out var saved))
            {
                var path = saved.GetString();
                if (!string.IsNullOrWhiteSpace(path)) return path;
            }
            if (doc.RootElement.TryGetProperty("error", out var err))
            {
                throw new Exception(err.GetString() ?? "Image download failed.");
            }
        }
        catch (JsonException) { }

        throw new Exception(output.Trim());
    }

    /// <summary>
    /// Run local Whisper AI transcription/subtitling directly on an existing media file.
    /// Returns a map of format key (srt, vtt, txt, summary) to generated file path.
    /// </summary>
    public async Task<Dictionary<string, string>> TranscribeLocalFileAsync(
        string filePath,
        string model = "base",
        string? language = null,
        string formats = "srt,vtt,txt",
        bool summarize = false,
        string? outputDirectory = null,
        CancellationToken cancellationToken = default)
    {
        var arguments = new List<string>();
        if (_scriptPath != null) arguments.Add($"\"{_scriptPath}\"");
        arguments.Add("--transcribe-file");
        arguments.Add($"\"{filePath}\"");
        arguments.Add("--whisper-model");
        arguments.Add(string.IsNullOrWhiteSpace(model) ? "base" : model);
        if (!string.IsNullOrWhiteSpace(language) && !language.Equals("auto", StringComparison.OrdinalIgnoreCase))
        {
            arguments.Add("--whisper-lang");
            arguments.Add(language.Trim());
        }
        arguments.Add("--transcribe-format");
        arguments.Add(string.IsNullOrWhiteSpace(formats) ? "srt,vtt,txt" : formats);
        if (summarize)
            arguments.Add("--summarize");
        if (!string.IsNullOrWhiteSpace(outputDirectory))
        {
            arguments.Add("--output");
            arguments.Add($"\"{outputDirectory}\"");
        }
        arguments.Add("--json");

        var output = await RunProcessAndCaptureOutputAsync(arguments, cancellationToken);
        return ParseAiOutputsJson(output, "AI transcription failed.");
    }

    /// <summary>
    /// Run local AI vocal & instrumental stem separation (Demucs or FFmpeg fallback) directly on an existing media file.
    /// Returns a map of stem name (vocals, instrumental) to generated file path.
    /// </summary>
    public async Task<Dictionary<string, string>> SeparateStemsLocalFileAsync(
        string filePath,
        string mode = "both",
        string? outputDirectory = null,
        CancellationToken cancellationToken = default)
    {
        var arguments = new List<string>();
        if (_scriptPath != null) arguments.Add($"\"{_scriptPath}\"");
        arguments.Add("--stems-file");
        arguments.Add($"\"{filePath}\"");
        arguments.Add("--stems-mode");
        arguments.Add(string.IsNullOrWhiteSpace(mode) ? "both" : mode);
        if (!string.IsNullOrWhiteSpace(outputDirectory))
        {
            arguments.Add("--output");
            arguments.Add($"\"{outputDirectory}\"");
        }
        arguments.Add("--json");

        var output = await RunProcessAndCaptureOutputAsync(arguments, cancellationToken);
        return ParseAiOutputsJson(output, "Stem separation failed.");
    }

    /// <summary>
    /// Compress a local video file to fit under a Discord / WhatsApp / Email / custom MB target size.
    /// </summary>
    public async Task<string> ShrinkLocalFileAsync(
        string filePath,
        string targetSpec = "discord_10mb",
        string? outputDirectory = null,
        CancellationToken cancellationToken = default)
    {
        var arguments = new List<string>();
        if (_scriptPath != null) arguments.Add($"\"{_scriptPath}\"");
        arguments.Add("--shrink-file");
        arguments.Add($"\"{filePath}\"");
        arguments.Add("--shrink-target");
        arguments.Add(string.IsNullOrWhiteSpace(targetSpec) ? "discord_10mb" : targetSpec.Trim());
        if (!string.IsNullOrWhiteSpace(outputDirectory))
        {
            arguments.Add("--output");
            arguments.Add($"\"{outputDirectory}\"");
        }
        arguments.Add("--json");

        var output = await RunProcessAndCaptureOutputAsync(arguments, cancellationToken);
        var map = ParseAiOutputsJson(output, "Media shrink failed.");
        return map.Values.FirstOrDefault() ?? throw new Exception("Shrink completed without an output path.");
    }

    /// <summary>
    /// Trim a local video/audio file between startTime and optional endTime (lossless stream copy by default).
    /// </summary>
    public async Task<string> TrimLocalFileAsync(
        string filePath,
        string startTime,
        string? endTime = null,
        bool lossless = true,
        string? outputDirectory = null,
        CancellationToken cancellationToken = default)
    {
        var arguments = new List<string>();
        if (_scriptPath != null) arguments.Add($"\"{_scriptPath}\"");
        arguments.Add("--trim-file");
        arguments.Add($"\"{filePath}\"");
        arguments.Add("--trim-start");
        arguments.Add(string.IsNullOrWhiteSpace(startTime) ? "0" : startTime.Trim());
        if (!string.IsNullOrWhiteSpace(endTime))
        {
            arguments.Add("--trim-end");
            arguments.Add(endTime.Trim());
        }
        if (!lossless)
            arguments.Add("--trim-reencode");
        if (!string.IsNullOrWhiteSpace(outputDirectory))
        {
            arguments.Add("--output");
            arguments.Add($"\"{outputDirectory}\"");
        }
        arguments.Add("--json");

        var output = await RunProcessAndCaptureOutputAsync(arguments, cancellationToken);
        var map = ParseAiOutputsJson(output, "Clip trim failed.");
        return map.Values.FirstOrDefault() ?? throw new Exception("Clip trim completed without an output path.");
    }

    public List<string> BuildSubtitleTranslationArguments(
        string filePath,
        string sourceLang = "en",
        string targetLang = "ar",
        string modelBackend = "auto",
        string colorTheme = "vibrant",
        int offsetMs = 0,
        bool burnIn = false,
        bool coverHardcoded = false,
        bool muxIntoVideo = true,
        string whisperModel = "base",
        string? outputDirectory = null)
    {
        var arguments = new List<string>();
        if (_scriptPath != null) arguments.Add($"\"{_scriptPath}\"");
        arguments.Add("--translate-subs-file");
        arguments.Add($"\"{filePath}\"");
        arguments.Add("--sub-source-lang");
        arguments.Add(string.IsNullOrWhiteSpace(sourceLang) ? "en" : sourceLang.Trim());
        arguments.Add("--sub-target-lang");
        arguments.Add(string.IsNullOrWhiteSpace(targetLang) ? "ar" : targetLang.Trim());
        arguments.Add("--sub-model-backend");
        arguments.Add(string.IsNullOrWhiteSpace(modelBackend) ? "auto" : modelBackend.Trim());
        arguments.Add("--sub-color-theme");
        arguments.Add(string.IsNullOrWhiteSpace(colorTheme) ? "vibrant" : colorTheme.Trim());
        if (offsetMs != 0)
        {
            arguments.Add("--sub-offset-ms");
            arguments.Add(offsetMs.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        if (burnIn) arguments.Add("--sub-burn-in");
        if (burnIn && coverHardcoded) arguments.Add("--sub-cover-hardcoded");
        if (!muxIntoVideo) arguments.Add("--sub-no-mux");
        arguments.Add("--whisper-model");
        arguments.Add(string.IsNullOrWhiteSpace(whisperModel) ? "base" : whisperModel.Trim());
        if (!string.IsNullOrWhiteSpace(outputDirectory))
        {
            arguments.Add("--output");
            arguments.Add($"\"{outputDirectory}\"");
        }
        arguments.Add("--json");
        return arguments;
    }

    public static SubtitleTranslationResult ParseSubtitleTranslationResult(string output, string defaultError = "Subtitle translation failed.")
    {
        if (string.IsNullOrWhiteSpace(output))
            throw new Exception(defaultError);

        var jsonStart = output.IndexOf('{');
        var candidate = jsonStart >= 0 ? output[jsonStart..] : output;
        try
        {
            var parsed = JsonSerializer.Deserialize(candidate, DownloaderJsonContext.Default.SubtitleTranslationResult);
            if (parsed != null)
            {
                if (parsed.Success) return parsed;
                throw new Exception(string.IsNullOrWhiteSpace(parsed.Error) ? defaultError : parsed.Error);
            }
        }
        catch (JsonException) { }

        throw new Exception(output.Trim());
    }

    /// <summary>
    /// Download an offline NLLB-200 or MarianMT subtitle translation model on-demand.
    /// </summary>
    public async Task<SubtitleTranslationResult> DownloadSubtitleTranslationModelAsync(
        string sourceLang = "en",
        string targetLang = "ar",
        string modelBackend = "auto",
        CancellationToken cancellationToken = default)
    {
        var arguments = new List<string>();
        if (_scriptPath != null) arguments.Add($"\"{_scriptPath}\"");
        arguments.Add("--download-sub-model");
        arguments.Add(string.IsNullOrWhiteSpace(modelBackend) ? "auto" : modelBackend.Trim());
        arguments.Add("--sub-source-lang");
        arguments.Add(string.IsNullOrWhiteSpace(sourceLang) ? "en" : sourceLang.Trim());
        arguments.Add("--sub-target-lang");
        arguments.Add(string.IsNullOrWhiteSpace(targetLang) ? "ar" : targetLang.Trim());
        arguments.Add("--json");

        var output = await RunProcessAndCaptureOutputAsync(arguments, cancellationToken);
        return ParseSubtitleTranslationResult(output, "Offline translation model download failed.");
    }

    /// <summary>
    /// Extract subtitles (embedded or Whisper), translate offline via NLLB/MarianMT, apply colorful styles,
    /// strip old subtitles (-map -0:s), and align/remux back to video.
    /// </summary>
    public async Task<SubtitleTranslationResult> TranslateVideoSubtitlesAsync(
        string filePath,
        string sourceLang = "en",
        string targetLang = "ar",
        string modelBackend = "auto",
        string colorTheme = "vibrant",
        int offsetMs = 0,
        bool burnIn = false,
        bool coverHardcoded = false,
        bool muxIntoVideo = true,
        string whisperModel = "base",
        string? outputDirectory = null,
        CancellationToken cancellationToken = default)
    {
        var arguments = BuildSubtitleTranslationArguments(
            filePath: filePath,
            sourceLang: sourceLang,
            targetLang: targetLang,
            modelBackend: modelBackend,
            colorTheme: colorTheme,
            offsetMs: offsetMs,
            burnIn: burnIn,
            coverHardcoded: coverHardcoded,
            muxIntoVideo: muxIntoVideo,
            whisperModel: whisperModel,
            outputDirectory: outputDirectory);

        var output = await RunProcessAndCaptureOutputAsync(arguments, cancellationToken);
        return ParseSubtitleTranslationResult(output, "Subtitle translation failed.");
    }

    private static Dictionary<string, string> ParseAiOutputsJson(string output, string defaultError)
    {
        if (string.IsNullOrWhiteSpace(output))
            throw new Exception(defaultError);

        var jsonStart = output.IndexOf('{');
        var candidate = jsonStart >= 0 ? output[jsonStart..] : output;
        try
        {
            using var doc = JsonDocument.Parse(candidate);
            if (doc.RootElement.TryGetProperty("success", out var okProp) && okProp.GetBoolean())
            {
                var results = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                if (doc.RootElement.TryGetProperty("outputs", out var outputsProp) && outputsProp.ValueKind == JsonValueKind.Object)
                {
                    foreach (var prop in outputsProp.EnumerateObject())
                    {
                        var val = prop.Value.GetString();
                        if (!string.IsNullOrWhiteSpace(val))
                            results[prop.Name] = val;
                    }
                }
                return results;
            }
            if (doc.RootElement.TryGetProperty("error", out var errProp))
            {
                throw new Exception(errProp.GetString() ?? defaultError);
            }
        }
        catch (JsonException) { }

        throw new Exception(output.Trim());
    }

    /// <summary>
    /// Pause the active download process without discarding partial downloads/fragments.
    /// </summary>
    public void Pause()
    {
        lock (_lock)
        {
            _pauseRequested = true;
            TerminateActiveProcessLocked();
        }
    }

    /// <summary>
    /// Cancel the active download process.
    /// </summary>
    public void Cancel()
    {
        lock (_lock)
        {
            _pauseRequested = false;
            TerminateActiveProcessLocked();
        }
    }

    private void TerminateActiveProcessLocked()
    {
        if (_currentProcess != null)
        {
            try
            {
                if (!_currentProcess.HasExited)
                {
                    _currentProcess.Kill(entireProcessTree: true);
                }
            }
            catch { }
        }
    }

    private async Task<int> RunProcessAsync(
        IEnumerable<string> arguments,
        Action<string> onOutputLine,
        CancellationToken cancellationToken)
    {
        if (_backendResolveTask != null)
        {
            await _backendResolveTask.ConfigureAwait(false);
        }

        var rawArguments = arguments.ToList();
        var isEmbeddedMode = _scriptPath == null;
        if (isEmbeddedMode && rawArguments.Count > 0 &&
            rawArguments[0].EndsWith("downloader.py", StringComparison.OrdinalIgnoreCase))
        {
            rawArguments.RemoveAt(0);
        }

        var processArguments = rawArguments.Where(arg => !string.IsNullOrEmpty(arg)).ToList();
        var operationName = GetBackendOperationName(processArguments);
        lock (_lock)
        {
            _pauseRequested = false;
        }

        var (process, startedOk, startFailureCode) = await Task.Run(() =>
        {
            var localAppDataDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "UniversalDownloader"
            );
            try { Directory.CreateDirectory(localAppDataDir); } catch { }

            var script = _scriptPath;
            var exe = _executableOrPython;
            string workingDir = localAppDataDir;
            if (!string.IsNullOrWhiteSpace(script) && File.Exists(script))
            {
                workingDir = Path.GetDirectoryName(script) ?? localAppDataDir;
            }
            else if (File.Exists(exe))
            {
                workingDir = Path.GetDirectoryName(exe) ?? localAppDataDir;
            }

            var psi = new ProcessStartInfo
            {
                FileName = exe,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Directory.Exists(workingDir) ? workingDir : (Directory.Exists(localAppDataDir) ? localAppDataDir : Path.GetTempPath()),
            };

            psi.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
            psi.EnvironmentVariables["PYTHONUTF8"] = "1";

            foreach (var rawArg in processArguments)
            {
                psi.ArgumentList.Add(UnwrapOuterQuotes(rawArg));
            }

            var logsDir = Path.Combine(localAppDataDir, "logs");
            try { Directory.CreateDirectory(logsDir); } catch { }
            psi.EnvironmentVariables["LOG_DIR"] = logsDir;

            var localBin = Path.Combine(localAppDataDir, "bin");
            HealLocalBinDlls(localBin);
            var curPath = psi.EnvironmentVariables.ContainsKey("PATH") ? psi.EnvironmentVariables["PATH"] : Environment.GetEnvironmentVariable("PATH") ?? "";
            var sanitizedPath = PlatformUtils.SanitizePathForMediaExecutables(curPath);
            if (OperatingSystem.IsWindows())
            {
                var nodeDir = @"C:\Program Files\nodejs";
                if (Directory.Exists(nodeDir) && !sanitizedPath.Contains(nodeDir, StringComparison.OrdinalIgnoreCase))
                {
                    sanitizedPath = $"{sanitizedPath}{Path.PathSeparator}{nodeDir}";
                }
            }
            psi.EnvironmentVariables["PATH"] = Directory.Exists(localBin)
                ? $"{localBin}{Path.PathSeparator}{sanitizedPath}"
                : sanitizedPath;

            var certFile = Environment.GetEnvironmentVariable("SSL_CERT_FILE") ?? Environment.GetEnvironmentVariable("REQUESTS_CA_BUNDLE");
            if (!string.IsNullOrWhiteSpace(certFile) && File.Exists(certFile))
            {
                psi.EnvironmentVariables["SSL_CERT_FILE"] = certFile;
                psi.EnvironmentVariables["REQUESTS_CA_BUNDLE"] = certFile;
                psi.EnvironmentVariables["CURL_CA_BUNDLE"] = certFile;
            }

            var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
            proc.OutputDataReceived += (s, e) =>
            {
                if (e.Data != null) onOutputLine(e.Data);
            };
            proc.ErrorDataReceived += (s, e) =>
            {
                if (e.Data != null) RawOutputReceived?.Invoke(this, e.Data);
            };

            RawOutputReceived?.Invoke(this, $"[Info] Backend operation started: {operationName}.");
            proc.Start();
            lock (_lock)
            {
                _currentProcess = proc;
            }
            try { proc.StandardInput.Close(); } catch { }
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();
            return (proc, true, 0);
        }, cancellationToken).ConfigureAwait(false);

        if (!startedOk) return startFailureCode;
        using var processOwner = process;
        try
        {
            await processOwner.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            if (_pauseRequested || cancellationToken.IsCancellationRequested)
            {
                throw new OperationCanceledException(cancellationToken);
            }
            processOwner.WaitForExit(); // Flush remaining output buffers

            if (processOwner.ExitCode == 0)
            {
                RawOutputReceived?.Invoke(this, $"[Success] Backend operation completed: {operationName}.");
            }
            else
            {
                RawOutputReceived?.Invoke(this, $"[Error] Backend operation '{operationName}' exited with code {processOwner.ExitCode}.");
            }
            return processOwner.ExitCode;
        }
        catch (OperationCanceledException)
        {
            try
            {
                if (!processOwner.HasExited)
                {
                    processOwner.Kill(entireProcessTree: true);
                }
            }
            catch { }

            if (_pauseRequested)
            {
                RawOutputReceived?.Invoke(this, $"[Info] Backend operation paused: {operationName}.");
            }
            else
            {
                RawOutputReceived?.Invoke(this, $"[Warning] Backend operation canceled: {operationName}.");
            }
            throw;
        }
        catch (Exception ex)
        {
            RawOutputReceived?.Invoke(this, $"[Error] Backend operation '{operationName}' failed: {ex}");
            throw;
        }
        finally
        {
            lock (_lock)
            {
                if (ReferenceEquals(_currentProcess, processOwner))
                {
                    _currentProcess = null;
                }
            }
        }
    }

    private static string GetBackendOperationName(IReadOnlyCollection<string> arguments)
    {
        var operationOptions = new[]
        {
            "--json-stream", "--metadata", "--formats", "--search", "--suggest", "--sniff",
            "--profile", "--cover", "--profile-image-url", "--history", "--history-clear",
            "--list-subscriptions", "--subscribe", "--unsubscribe", "--sync-subscriptions",
            "--convert", "--register-native-host", "--repair-runtime", "--transcribe-file", "--stems-file",
            "--shrink-file", "--trim-file",
        };
        var operation = operationOptions.FirstOrDefault(arguments.Contains);
        return operation switch
        {
            "--json-stream" => "media download",
            "--metadata" => "metadata lookup",
            "--formats" => "stream inspection",
            "--search" => "video search",
            "--suggest" => "search suggestions",
            "--sniff" => "page media scan",
            "--profile" => "profile picture lookup",
            "--cover" => "cover image lookup",
            "--profile-image-url" => "direct image download",
            "--history" => "history lookup",
            "--history-clear" => "history clear",
            "--list-subscriptions" => "subscription lookup",
            "--subscribe" => "subscription add",
            "--unsubscribe" => "subscription removal",
            "--sync-subscriptions" => "subscription sync",
            "--convert" => "media conversion",
            "--register-native-host" => "browser integration setup",
            "--repair-runtime" => "runtime repair",
            "--transcribe-file" => "audio transcription",
            "--stems-file" => "audio stem separation",
            "--shrink-file" => "media compression",
            "--trim-file" => "media trim",
            _ => "media operation",
        };
    }

    internal static long? GetPositiveInt64Property(JsonElement root, string propertyName)
    {
        return root.TryGetProperty(propertyName, out var valueElement) &&
               valueElement.ValueKind == JsonValueKind.Number &&
               valueElement.TryGetInt64(out var value) &&
               value > 0
            ? value
            : null;
    }

    private static string? TryExtractEmbeddedBackend(string binaryName)
    {
        try
        {
            var asm = typeof(DownloaderClient).Assembly;
            var entryAsm = System.Reflection.Assembly.GetEntryAssembly();

            // Locate embedded binary resource matching binaryName
            var names = asm.GetManifestResourceNames();
            var resourceName = names.FirstOrDefault(n => n.EndsWith(binaryName, StringComparison.OrdinalIgnoreCase))
                ?? entryAsm?.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith(binaryName, StringComparison.OrdinalIgnoreCase));

            if (resourceName == null) return null;

            using var resourceStream = asm.GetManifestResourceStream(resourceName)
                ?? entryAsm?.GetManifestResourceStream(resourceName);

            if (resourceStream == null) return null;

            var cacheDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "UniversalDownloader",
                "bin"
            );
            Directory.CreateDirectory(cacheDir);
            var targetFile = Path.Combine(cacheDir, binaryName);
            var hashFile = targetFile + ".sha256";

            // Fast path: if binary is already extracted and file length matches embedded resource, return immediately
            if (File.Exists(targetFile) && new FileInfo(targetFile).Length == resourceStream.Length)
            {
                return targetFile;
            }

            // Compute embedded resource SHA-256 so stale cached binaries are always refreshed
            string embeddedHash;
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                embeddedHash = Convert.ToHexString(sha.ComputeHash(resourceStream));
            }
            resourceStream.Position = 0;

            if (File.Exists(targetFile) &&
                new FileInfo(targetFile).Length == resourceStream.Length &&
                File.Exists(hashFile) &&
                string.Equals(File.ReadAllText(hashFile).Trim(), embeddedHash, StringComparison.OrdinalIgnoreCase))
            {
                return targetFile;
            }

            try
            {
                using (var fileStream = File.Create(targetFile))
                {
                    resourceStream.CopyTo(fileStream);
                }
                File.WriteAllText(hashFile, embeddedHash);
            }
            catch (IOException)
            {
                // Fallback to hash-tagged binary if previous instance holds a lock
                var ext = Path.GetExtension(binaryName);
                var stem = Path.GetFileNameWithoutExtension(binaryName);
                targetFile = Path.Combine(cacheDir, $"{stem}_{embeddedHash[..8]}{ext}");
                if (!File.Exists(targetFile))
                {
                    resourceStream.Position = 0;
                    using var fileStream = File.Create(targetFile);
                    resourceStream.CopyTo(fileStream);
                }
            }

            if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
            {
                try
                {
                    File.SetUnixFileMode(
                        targetFile,
                        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                        UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                        UnixFileMode.OtherRead | UnixFileMode.OtherExecute
                    );
                }
                catch
                {
                    try
                    {
                        using var chmod = Process.Start("chmod", $"+x \"{targetFile}\"");
                        chmod?.WaitForExit(2000);
                    }
                    catch { }
                }
            }

            return targetFile;
        }
        catch
        {
            return null;
        }
    }

    private static void TryExtractAllEmbeddedDlls(string cacheDir)
    {
        try
        {
            var assemblies = new List<System.Reflection.Assembly>();
            var asm = typeof(DownloaderClient).Assembly;
            assemblies.Add(asm);
            var entryAsm = System.Reflection.Assembly.GetEntryAssembly();
            if (entryAsm != null && entryAsm != asm)
            {
                assemblies.Add(entryAsm);
            }

            foreach (var a in assemblies)
            {
                foreach (var name in a.GetManifestResourceNames())
                {
                    if (name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) &&
                        (name.Contains("avcodec", StringComparison.OrdinalIgnoreCase) ||
                         name.Contains("avdevice", StringComparison.OrdinalIgnoreCase) ||
                         name.Contains("avfilter", StringComparison.OrdinalIgnoreCase) ||
                         name.Contains("avformat", StringComparison.OrdinalIgnoreCase) ||
                         name.Contains("avutil", StringComparison.OrdinalIgnoreCase) ||
                         name.Contains("swresample", StringComparison.OrdinalIgnoreCase) ||
                         name.Contains("swscale", StringComparison.OrdinalIgnoreCase) ||
                         name.Contains("postproc", StringComparison.OrdinalIgnoreCase)))
                    {
                        var fileName = name;
                        int lastDot = name.LastIndexOf('.', name.Length - 5);
                        if (lastDot >= 0)
                        {
                            fileName = name.Substring(lastDot + 1);
                        }
                        var targetFile = Path.Combine(cacheDir, fileName);
                        if (!File.Exists(targetFile))
                        {
                            using var s = a.GetManifestResourceStream(name);
                            if (s != null)
                            {
                                using var fs = File.Create(targetFile);
                                s.CopyTo(fs);
                            }
                        }
                    }
                }
            }
        }
        catch { }
    }

    private static string UnwrapOuterQuotes(string arg)
    {
        if (arg.Length >= 2 && arg[0] == '"' && arg[^1] == '"')
        {
            return arg[1..^1];
        }
        return arg;
    }

    private async Task<string> RunProcessAndCaptureOutputAsync(
        IEnumerable<string> arguments,
        CancellationToken cancellationToken)
    {
        var lines = new System.Collections.Concurrent.ConcurrentQueue<string>();
        await RunProcessAsync(arguments, line => lines.Enqueue(line), cancellationToken);
        return string.Join(Environment.NewLine, lines).Trim();
    }
}
