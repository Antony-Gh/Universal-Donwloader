using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace UniversalDownloader.Core;

public record AppUpdateInfo
{
    public string CurrentVersion { get; init; } = "6.10.0";
    public string LatestVersion { get; init; } = "6.10.0";
    public bool IsUpdateAvailable { get; init; }
    public string ReleaseTitle { get; init; } = string.Empty;
    public string ReleaseUrl { get; init; } = "https://github.com/Antony-Gh/Universal-Donwloader/releases/latest";
    public string DownloadUrl { get; init; } = "https://github.com/Antony-Gh/Universal-Donwloader/releases/latest";
    public string? AssetName { get; init; }
    public long AssetSizeBytes { get; init; }
    public string? ChecksumsAssetUrl { get; init; }
    public string ReleaseNotes { get; init; } = string.Empty;
}

public record VersionPolicyResult
{
    public bool IsSupported { get; init; } = true;
    public bool IsBlockedVersion { get; init; }
    public string MinSupportedVersion { get; init; } = "5.2.0";
    public string LatestVersion { get; init; } = "6.10.0";
    public string SunsetMessage { get; init; } = string.Empty;
    public string DownloadUrl { get; init; } = "https://github.com/Antony-Gh/Universal-Donwloader/releases/latest";
    public string EnforcementMode { get; init; } = "block";
}

/// <summary>
/// Cross-platform update checker querying GitHub Releases for Windows, Linux, and macOS builds.
/// Reads app version, version code, display name, and GitHub repo directly from app_config.json (embedded via Directory.Build.props).
/// </summary>
public static class UpdateChecker
{
    public static string RepoOwner => GetAssemblyMetadata("GitHubOwner") ?? "Antony-Gh";
    public static string RepoName => GetAssemblyMetadata("GitHubRepo") ?? "Universal-Donwloader";
    public static string AppDisplayName => GetAssemblyMetadata("AppDisplayName") ?? "Universal Media Downloader";
    public static int AppVersionCode => int.TryParse(GetAssemblyMetadata("AppVersionCode"), out var code) ? code : 700;
    public static bool ShowTelemetryInfo => bool.TryParse(GetAssemblyMetadata("ShowTelemetryInfo"), out var show) && show;
    public static string? TelemetryUrl => string.IsNullOrWhiteSpace(GetAssemblyMetadata("TelemetryUrl")) ? null : GetAssemblyMetadata("TelemetryUrl");
    public static string LatestReleaseApiUrl => $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases/latest";
    public static string LatestReleaseWebUrl => $"https://github.com/{RepoOwner}/{RepoName}/releases/latest";

    private static readonly HttpClient ApiHttp = new(CreateHttpHandler(allowAutoRedirect: true))
    {
        Timeout = TimeSpan.FromSeconds(25)
    };

    private static readonly HttpClient RedirectHttp = new(CreateHttpHandler(allowAutoRedirect: false))
    {
        Timeout = TimeSpan.FromSeconds(15)
    };

    private static readonly HttpClient DownloadHttp = new(CreateHttpHandler(allowAutoRedirect: true))
    {
        Timeout = TimeSpan.FromMinutes(15)
    };

    private static SocketsHttpHandler CreateHttpHandler(bool allowAutoRedirect)
    {
        return new SocketsHttpHandler
        {
            AllowAutoRedirect = allowAutoRedirect,
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            ConnectTimeout = TimeSpan.FromSeconds(10),
            ConnectCallback = async (context, ct) =>
            {
                // Prefer IPv4 addresses first to avoid Windows IPv6 blackhole stalls against GitHub endpoints
                var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, ct);
                var ordered = addresses
                    .OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1)
                    .ToArray();

                Exception? lastError = null;
                foreach (var addr in ordered)
                {
                    var socket = new Socket(addr.AddressFamily, SocketType.Stream, ProtocolType.Tcp)
                    {
                        NoDelay = true
                    };
                    try
                    {
                        using var perAttemptCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                        perAttemptCts.CancelAfter(TimeSpan.FromSeconds(8));
                        await socket.ConnectAsync(addr, context.DnsEndPoint.Port, perAttemptCts.Token);
                        return new NetworkStream(socket, ownsSocket: true);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                    {
                        socket.Dispose();
                        lastError = ex;
                    }
                }

                throw lastError ?? new SocketException((int)SocketError.HostNotFound);
            }
        };
    }

    private static string? GetAssemblyMetadata(string key)
    {
        var asm = Assembly.GetEntryAssembly() ?? typeof(UpdateChecker).Assembly;
        return asm.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => string.Equals(a.Key, key, StringComparison.OrdinalIgnoreCase))
            ?.Value
            ?? typeof(UpdateChecker).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                .FirstOrDefault(a => string.Equals(a.Key, key, StringComparison.OrdinalIgnoreCase))
                ?.Value;
    }

    public static string GetCurrentVersion()
    {
        var ver = Assembly.GetEntryAssembly()?.GetName().Version
            ?? typeof(UpdateChecker).Assembly.GetName().Version;
        if (ver == null) return "6.10.0";
        return $"{ver.Major}.{ver.Minor}.{Math.Max(0, ver.Build)}";
    }

    public static string? DeriveProxyPolicyUrl(string? telemetryUrl, string? currentVersion = null, string? surface = null)
    {
        var clean = telemetryUrl?.Trim();
        if (string.IsNullOrWhiteSpace(clean)) return null;
        if (!clean.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            && !clean.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return null;
        var trimmed = clean.TrimEnd('/');
        if (!trimmed.EndsWith("/sql", StringComparison.OrdinalIgnoreCase)) return null;
        var baseUrl = trimmed[..^4];
        var ver = Uri.EscapeDataString(NormalizeVersion(currentVersion ?? GetCurrentVersion()));
        var surf = Uri.EscapeDataString(string.IsNullOrWhiteSpace(surface) ? PlatformUtils.DetectClientSurface() : surface);
        return $"{baseUrl}/version-policy?ver={ver}&surface={surf}";
    }

    /// <summary>
    /// Fetches the active version policy from the VPS proxy /version-policy endpoint first (when
    /// TelemetryUrl is configured), falling back seamlessly to GitHub's public version_policy.json.
    /// </summary>
    public static async Task<VersionPolicyResult> CheckVersionPolicyAsync(UserSettings? settings = null)
    {
        string? json = null;
        var currentVer = GetCurrentVersion();
        try
        {
            var envOverride = Environment.GetEnvironmentVariable("UD_VERSION_POLICY_URL");
            if (string.IsNullOrWhiteSpace(envOverride))
            {
                var proxyPolicyUrl = DeriveProxyPolicyUrl(settings?.TelemetryUrl ?? TelemetryUrl, currentVer);
                if (!string.IsNullOrWhiteSpace(proxyPolicyUrl))
                {
                    try
                    {
                        using var proxyCts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                        var proxyResp = await ApiHttp.GetAsync(proxyPolicyUrl, proxyCts.Token).ConfigureAwait(false);
                        if (proxyResp.IsSuccessStatusCode)
                            json = await proxyResp.Content.ReadAsStringAsync(proxyCts.Token).ConfigureAwait(false);
                    }
                    catch { }
                }
            }

            if (string.IsNullOrWhiteSpace(json))
            {
                var rawUrl = !string.IsNullOrWhiteSpace(envOverride)
                    ? envOverride
                    : $"https://raw.githubusercontent.com/{RepoOwner}/{RepoName}/master/version_policy.json";
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                var resp = await ApiHttp.GetAsync(rawUrl, cts.Token).ConfigureAwait(false);
                if (resp.IsSuccessStatusCode)
                    json = await resp.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
            }
        }
        catch { }

        return EvaluateVersionPolicy(currentVer, json);
    }

    /// <summary>
    /// Pure evaluation of a version_policy.json document. Same rules as the CLI and Android:
    /// a version is unsupported if it is listed in blocked_versions or is below min_supported_version.
    /// A null/invalid document uses the embedded defaults.
    /// </summary>
    public static VersionPolicyResult EvaluateVersionPolicy(string currentVersion, string? policyJson)
    {
        var minSupported = "5.2.0";
        var latestVersion = "5.2.0";
        var sunsetMsg = "This version of Universal Media Downloader has reached End of Life and is no longer supported. Please update to continue.";
        var downloadUrl = LatestReleaseWebUrl;
        var mode = "block";
        var blocked = new List<string>();

        if (!string.IsNullOrWhiteSpace(policyJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(policyJson);
                var root = doc.RootElement;
                if (root.ValueKind == JsonValueKind.Object)
                {
                    minSupported = ReadString(root, "min_supported_version") ?? minSupported;
                    latestVersion = ReadString(root, "latest_version") ?? latestVersion;
                    sunsetMsg = ReadString(root, "sunset_message") ?? sunsetMsg;
                    downloadUrl = ReadString(root, "download_url") ?? downloadUrl;
                    mode = ReadString(root, "enforcement_mode") ?? mode;
                    if (root.TryGetProperty("blocked_versions", out var blockedProp) && blockedProp.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var item in blockedProp.EnumerateArray())
                        {
                            if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
                                blocked.Add(NormalizeVersion(item.GetString()!));
                        }
                    }
                }
            }
            catch (JsonException) { }
        }

        mode = mode.Trim().ToLowerInvariant();
        var normalizedCurrent = NormalizeVersion(currentVersion);
        var isBlocked = blocked.Any(b => CompareVersions(b, normalizedCurrent) == 0);
        var belowMinimum = CompareVersions(normalizedCurrent, minSupported) < 0;

        return new VersionPolicyResult
        {
            // 'allow' switches the gate off remotely
            IsSupported = mode == "allow" || (!isBlocked && !belowMinimum),
            IsBlockedVersion = isBlocked,
            MinSupportedVersion = minSupported,
            LatestVersion = latestVersion,
            SunsetMessage = sunsetMsg,
            DownloadUrl = downloadUrl,
            EnforcementMode = mode
        };
    }

    private static string? ReadString(JsonElement root, string name)
    {
        return root.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;
    }

    public static async Task<AppUpdateInfo> CheckForUpdatesAsync(
        CancellationToken cancellationToken = default,
        bool? forceSetupInstall = null)
    {
        var currentVersionStr = GetCurrentVersion();
        Exception? apiError = null;

        // Primary: GitHub Releases REST API (with 1 automatic retry on transient timeout/network error)
        for (int attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                return await CheckViaGitHubApiAsync(currentVersionStr, cancellationToken, forceSetupInstall);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                apiError = ex;
                if (attempt == 0)
                {
                    await Task.Delay(500, cancellationToken);
                }
            }
        }

        // Fallback: follow github.com/<owner>/<repo>/releases/latest redirect (fast, never API-rate-limited)
        try
        {
            var fallbackInfo = await TryCheckViaLatestRedirectAsync(currentVersionStr, cancellationToken);
            if (fallbackInfo != null)
            {
                return fallbackInfo;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Surface clean primary error below
        }

        if (apiError is TaskCanceledException || apiError is TimeoutException)
        {
            throw new TimeoutException(
                "Timed out connecting to GitHub Releases. Please check your internet connection and try again.",
                apiError);
        }

        throw apiError ?? new HttpRequestException("Unable to reach GitHub Releases.");
    }

    private static async Task<AppUpdateInfo> CheckViaGitHubApiAsync(
        string currentVersionStr,
        CancellationToken cancellationToken,
        bool? forceSetupInstall = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApiUrl);
        req.Headers.Add("User-Agent", $"UniversalDownloader/{currentVersionStr}");
        req.Headers.Add("Accept", "application/vnd.github+json");

        using var resp = await ApiHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        resp.EnsureSuccessStatusCode();

        var json = await resp.Content.ReadAsStringAsync(cancellationToken);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var tagName = root.TryGetProperty("tag_name", out var tagEl) ? tagEl.GetString() ?? "" : "";
        var latestVersionStr = NormalizeVersion(tagName);
        var releaseUrl = root.TryGetProperty("html_url", out var urlEl) ? urlEl.GetString() ?? LatestReleaseWebUrl : LatestReleaseWebUrl;
        var releaseTitle = root.TryGetProperty("name", out var nameEl) ? nameEl.GetString() ?? tagName : tagName;
        var releaseNotes = root.TryGetProperty("body", out var bodyEl) ? bodyEl.GetString() ?? "" : "";

        string downloadUrl = releaseUrl;
        string? matchedAssetName = null;
        long matchedAssetSize = 0;
        string? checksumsUrl = null;

        if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
        {
            var assets = new List<(string Name, string Url, long Size)>();
            foreach (var item in assetsEl.EnumerateArray())
            {
                var aName = item.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                var aUrl = item.TryGetProperty("browser_download_url", out var u) ? u.GetString() ?? "" : "";
                var aSize = item.TryGetProperty("size", out var s) && s.TryGetInt64(out var sz) ? sz : 0L;
                if (!string.IsNullOrWhiteSpace(aName) && !string.IsNullOrWhiteSpace(aUrl))
                {
                    assets.Add((aName, aUrl, aSize));
                    if (aName.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
                    {
                        checksumsUrl = aUrl;
                    }
                }
            }

            var best = PickPlatformAsset(assets, forceSetupInstall);
            if (best.HasValue)
            {
                matchedAssetName = best.Value.Name;
                downloadUrl = best.Value.Url;
                matchedAssetSize = best.Value.Size;
            }
        }

        var isNewer = CompareVersions(latestVersionStr, currentVersionStr) > 0;

        return new AppUpdateInfo
        {
            CurrentVersion = currentVersionStr,
            LatestVersion = string.IsNullOrEmpty(latestVersionStr) ? currentVersionStr : latestVersionStr,
            IsUpdateAvailable = isNewer,
            ReleaseTitle = releaseTitle,
            ReleaseUrl = releaseUrl,
            DownloadUrl = downloadUrl,
            AssetName = matchedAssetName,
            AssetSizeBytes = matchedAssetSize,
            ChecksumsAssetUrl = checksumsUrl,
            ReleaseNotes = releaseNotes,
        };
    }

    private static async Task<AppUpdateInfo?> TryCheckViaLatestRedirectAsync(
        string currentVersionStr,
        CancellationToken cancellationToken)
    {
        using var req = new HttpRequestMessage(HttpMethod.Head, LatestReleaseWebUrl);
        req.Headers.Add("User-Agent", $"UniversalDownloader/{currentVersionStr}");
        using var resp = await RedirectHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

        var location = resp.Headers.Location?.ToString();
        if (string.IsNullOrWhiteSpace(location)) return null;

        var resolvedUrl = location.StartsWith("http", StringComparison.OrdinalIgnoreCase)
            ? location
            : $"https://github.com{location}";

        var latestVersionStr = ExtractVersionFromReleaseUrl(resolvedUrl);
        if (string.IsNullOrWhiteSpace(latestVersionStr)) return null;

        var tag = $"v{latestVersionStr}";
        string? assetName = null;
        string downloadUrl = resolvedUrl;
        if (PlatformUtils.IsWindows)
        {
            assetName = IsInstalledInProgramFiles()
                ? "UniversalDownloader-Setup-x64.msi"
                : "UniversalDownloader.exe";
            downloadUrl = $"https://github.com/{RepoOwner}/{RepoName}/releases/download/{tag}/{assetName}";
        }

        return new AppUpdateInfo
        {
            CurrentVersion = currentVersionStr,
            LatestVersion = latestVersionStr,
            IsUpdateAvailable = CompareVersions(latestVersionStr, currentVersionStr) > 0,
            ReleaseTitle = $"{AppDisplayName} {tag}",
            ReleaseUrl = resolvedUrl,
            DownloadUrl = downloadUrl,
            AssetName = assetName,
            ChecksumsAssetUrl = $"https://github.com/{RepoOwner}/{RepoName}/releases/download/{tag}/SHA256SUMS.txt",
        };
    }

    public static string ExtractVersionFromReleaseUrl(string releaseUrl)
    {
        if (string.IsNullOrWhiteSpace(releaseUrl)) return string.Empty;
        var marker = "/releases/tag/";
        var idx = releaseUrl.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return string.Empty;
        var tag = releaseUrl[(idx + marker.Length)..].Split(['?', '#', '/'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        return NormalizeVersion(tag);
    }

    /// <summary>
    /// Download the update asset to a temporary staging folder and verify its SHA-256 against SHA256SUMS.txt if published.
    /// </summary>
    public static async Task<string> DownloadAndVerifyUpdateAsync(
        AppUpdateInfo info,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var stagingDir = Path.Combine(Path.GetTempPath(), "UniversalDownloader_Update");
        Directory.CreateDirectory(stagingDir);
        var fileName = !string.IsNullOrWhiteSpace(info.AssetName) ? info.AssetName : "UniversalDownloader-update";
        var destPath = Path.Combine(stagingDir, fileName);

        using var req = new HttpRequestMessage(HttpMethod.Get, info.DownloadUrl);
        req.Headers.Add("User-Agent", $"UniversalDownloader/{GetCurrentVersion()}");
        using var resp = await DownloadHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        resp.EnsureSuccessStatusCode();

        var totalBytes = resp.Content.Headers.ContentLength ?? info.AssetSizeBytes;
        try
        {
            await using (var remoteStream = await resp.Content.ReadAsStreamAsync(cancellationToken))
            await using (var localStream = File.Create(destPath))
            {
                var buffer = new byte[81920];
                long totalRead = 0;
                int read;
                while ((read = await remoteStream.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    await localStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    totalRead += read;
                    if (totalBytes > 0)
                    {
                        progress?.Report(Math.Clamp(totalRead * 100.0 / totalBytes, 0, 100));
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            try { if (File.Exists(destPath)) File.Delete(destPath); } catch { }
            throw;
        }

        // Verify SHA-256 checksum if SHA256SUMS.txt was published alongside the release
        if (!string.IsNullOrWhiteSpace(info.ChecksumsAssetUrl) && !string.IsNullOrWhiteSpace(info.AssetName))
        {
            using var sumReq = new HttpRequestMessage(HttpMethod.Get, info.ChecksumsAssetUrl);
            sumReq.Headers.Add("User-Agent", $"UniversalDownloader/{GetCurrentVersion()}");
            using var sumResp = await ApiHttp.SendAsync(sumReq, cancellationToken);
            if (sumResp.IsSuccessStatusCode)
            {
                var sumsText = await sumResp.Content.ReadAsStringAsync(cancellationToken);
                var expectedHash = sumsText
                    .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                    .Select(line => line.Trim().Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries))
                    .Where(parts => parts.Length >= 2 && parts[^1].TrimStart('*').Equals(info.AssetName, StringComparison.OrdinalIgnoreCase))
                    .Select(parts => parts[0])
                    .FirstOrDefault();

                if (!string.IsNullOrWhiteSpace(expectedHash))
                {
                    await using var verifyStream = File.OpenRead(destPath);
                    var actualHash = Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(verifyStream, cancellationToken));
                    if (!actualHash.Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
                    {
                        File.Delete(destPath);
                        throw new InvalidOperationException($"SHA-256 verification failed for {info.AssetName}.");
                    }
                }
            }
        }

        progress?.Report(100);
        return destPath;
    }

    /// <summary>
    /// Detects whether the current Windows executable is running from a protected Program Files installation (e.g. MSI setup).
    /// </summary>
    public static bool IsInstalledInProgramFiles(string? processPath = null)
    {
        if (!PlatformUtils.IsWindows) return false;
        var path = processPath ?? Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(path)) return false;

        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);

        return (!string.IsNullOrWhiteSpace(programFiles) && path.StartsWith(programFiles, StringComparison.OrdinalIgnoreCase)) ||
               (!string.IsNullOrWhiteSpace(programFilesX86) && path.StartsWith(programFilesX86, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Detects whether the current installation was deployed via UniversalDownloader.Setup
    /// (checking install-manifest.json in the binary folder or macOS .app bundle root).
    /// </summary>
    public static bool IsSetupInstalled(string? baseDir = null)
    {
        var dir = string.IsNullOrWhiteSpace(baseDir) ? AppContext.BaseDirectory : baseDir;
        if (string.IsNullOrWhiteSpace(dir)) return false;

        if (File.Exists(Path.Combine(dir, "install-manifest.json")))
            return true;

        try
        {
            var parentTwoUp = Path.GetFullPath(Path.Combine(dir, "..", ".."));
            if (File.Exists(Path.Combine(parentTwoUp, "install-manifest.json")))
                return true;
        }
        catch { }

        return false;
    }

    /// <summary>
    /// Cross-platform self-update launcher. On Windows delegates to TryLaunchWindowsSelfReplace;
    /// on Linux/macOS extracts Setup archives and launches UniversalDownloader-Setup --silent --launch.
    /// </summary>
    public static bool TryLaunchSelfUpdate(string downloadedPath)
    {
        if (string.IsNullOrWhiteSpace(downloadedPath))
            return false;

        if (PlatformUtils.IsWindows)
            return TryLaunchWindowsSelfReplace(downloadedPath);

        return TryLaunchUnixSetupUpdate(downloadedPath);
    }

    private static bool TryLaunchUnixSetupUpdate(string downloadedPath)
    {
        try
        {
            string targetPath = downloadedPath;
            if (downloadedPath.EndsWith(".7z", StringComparison.OrdinalIgnoreCase))
            {
                var extractDir = Path.Combine(Path.GetTempPath(), $"ud_update_extract_{Environment.ProcessId}");
                if (!TryExtract7zArchive(downloadedPath, extractDir))
                    return false;

                var setupBin = Directory.GetFiles(extractDir, "*Setup*", SearchOption.AllDirectories)
                    .FirstOrDefault(f => !f.EndsWith(".7z", StringComparison.OrdinalIgnoreCase));
                if (string.IsNullOrWhiteSpace(setupBin))
                    return false;

                targetPath = setupBin;
            }

            if (!File.Exists(targetPath))
                return false;

            if (!OperatingSystem.IsWindows())
            {
                try
                {
                    File.SetUnixFileMode(
                        targetPath,
                        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                        UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                        UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
                }
                catch { }
            }

            var fileName = Path.GetFileName(targetPath);
            if (!fileName.Contains("Setup", StringComparison.OrdinalIgnoreCase))
                return false;

            var baseDir = AppContext.BaseDirectory ?? string.Empty;
            bool isSystemInstall = baseDir.StartsWith("/opt/", StringComparison.Ordinal) ||
                                   baseDir.StartsWith("/Applications/", StringComparison.Ordinal);

            var psi = new System.Diagnostics.ProcessStartInfo(targetPath)
            {
                UseShellExecute = false
            };
            psi.ArgumentList.Add("--silent");
            if (isSystemInstall)
                psi.ArgumentList.Add("--all-users");
            psi.ArgumentList.Add("--launch");

            System.Diagnostics.Process.Start(psi);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// On Windows, launches the MSI/Setup installer or swaps the running portable .exe and relaunches.
    /// </summary>
    public static bool TryLaunchWindowsSelfReplace(string downloadedPath)
    {
        if (!PlatformUtils.IsWindows || string.IsNullOrWhiteSpace(downloadedPath))
            return false;

        // If a .7z release archive was downloaded, extract it automatically when 7-Zip is installed
        if (downloadedPath.EndsWith(".7z", StringComparison.OrdinalIgnoreCase))
        {
            var extractedTarget = TryExtractWindows7zUpdate(downloadedPath);
            if (!string.IsNullOrWhiteSpace(extractedTarget))
            {
                return TryLaunchWindowsSelfReplace(extractedTarget);
            }
            return false;
        }

        // Custom Avalonia Setup installer upgrade path (handles Program Files UAC & desktop integration cleanly)
        var fileName = Path.GetFileName(downloadedPath);
        if (downloadedPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
            fileName.Contains("Setup", StringComparison.OrdinalIgnoreCase))
        {
            var setupArgs = IsInstalledInProgramFiles()
                ? "--silent --all-users --launch"
                : "--silent --launch";
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = downloadedPath,
                Arguments = setupArgs,
                UseShellExecute = true,
            });
            return true;
        }

        // MSI installation upgrade path (handles UAC elevation and Program Files upgrade cleanly)
        if (downloadedPath.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "msiexec.exe",
                Arguments = $"/i \"{downloadedPath}\"",
                UseShellExecute = true,
            });
            return true;
        }

        if (!downloadedPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            return false;

        var currentExe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(currentExe) || !currentExe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            return false;
        if (Path.GetFileName(currentExe).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase))
            return false;

        var pid = Environment.ProcessId;
        var scriptPath = Path.Combine(Path.GetTempPath(), $"ud_updater_{pid}.cmd");
        var script = $"""
@echo off
:wait
tasklist /FI "PID eq {pid}" 2>NUL | find /I "{pid}" >NUL
if "%ERRORLEVEL%"=="0" (
    timeout /t 1 /nobreak >NUL
    goto wait
)
move /Y "{downloadedPath}" "{currentExe}" >NUL
start "" "{currentExe}"
del "%~f0"
""";
        File.WriteAllText(scriptPath, script);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/C \"{scriptPath}\"",
            CreateNoWindow = true,
            UseShellExecute = false,
        });
        return true;
    }

    /// <summary>
    /// Extracts a .7z archive natively in-process using SharpCompress (LZMA2 supported without 7-Zip installed),
    /// falling back to an external 7z executable if present.
    /// </summary>
    public static bool TryExtract7zArchive(string archivePath, string extractDir)
    {
        try
        {
            if (Directory.Exists(extractDir)) Directory.Delete(extractDir, recursive: true);
            Directory.CreateDirectory(extractDir);

            using (var archive = SharpCompress.Archives.SevenZip.SevenZipArchive.OpenArchive(archivePath))
            {
                var fullExtractDir = Path.GetFullPath(extractDir);
                foreach (var entry in archive.Entries)
                {
                    if (entry.IsDirectory || string.IsNullOrWhiteSpace(entry.Key))
                        continue;

                    var cleanKey = entry.Key.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
                    var destPath = Path.GetFullPath(Path.Combine(fullExtractDir, cleanKey));
                    if (!destPath.StartsWith(fullExtractDir, StringComparison.OrdinalIgnoreCase))
                        continue; // Guard against path traversal

                    var parentDir = Path.GetDirectoryName(destPath);
                    if (!string.IsNullOrWhiteSpace(parentDir))
                        Directory.CreateDirectory(parentDir);

                    using var entryStream = entry.OpenEntryStream();
                    using var outStream = File.Create(destPath);
                    entryStream.CopyTo(outStream);
                }
            }
            return true;
        }
        catch
        {
            // Fallback to external 7-Zip CLI if installed
            try
            {
                string? sevenZip = null;
                var candidates = new[]
                {
                    @"C:\Program Files\7-Zip\7z.exe",
                    @"C:\Program Files (x86)\7-Zip\7z.exe",
                };
                foreach (var c in candidates)
                {
                    if (File.Exists(c)) { sevenZip = c; break; }
                }
                if (sevenZip == null)
                {
                    var exeName = PlatformUtils.IsWindows ? "7z.exe" : "7z";
                    var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
                    foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
                    {
                        var p = Path.Combine(dir.Trim(), exeName);
                        if (File.Exists(p)) { sevenZip = p; break; }
                    }
                }
                if (sevenZip == null) return false;

                if (Directory.Exists(extractDir)) Directory.Delete(extractDir, recursive: true);
                Directory.CreateDirectory(extractDir);

                using var proc = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = sevenZip,
                    Arguments = $"x -y -o\"{extractDir}\" \"{archivePath}\"",
                    CreateNoWindow = true,
                    UseShellExecute = false,
                });
                proc?.WaitForExit(120_000);
                return proc?.ExitCode == 0;
            }
            catch
            {
                return false;
            }
        }
    }

    private static string? TryExtractWindows7zUpdate(string archivePath)
    {
        try
        {
            var extractDir = Path.Combine(Path.GetTempPath(), $"ud_update_extract_{Environment.ProcessId}");
            if (!TryExtract7zArchive(archivePath, extractDir))
                return null;

            var setupExe = Directory.GetFiles(extractDir, "*Setup*.exe", SearchOption.AllDirectories).FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(setupExe)) return setupExe;

            var msi = Directory.GetFiles(extractDir, "*.msi", SearchOption.AllDirectories).FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(msi)) return msi;

            var exe = Directory.GetFiles(extractDir, "UniversalDownloader.exe", SearchOption.AllDirectories).FirstOrDefault()
                ?? Directory.GetFiles(extractDir, "*.exe", SearchOption.AllDirectories).FirstOrDefault();
            return exe;
        }
        catch
        {
            return null;
        }
    }

    internal static (string Name, string Url, long Size)? PickPlatformAsset(
        List<(string Name, string Url, long Size)> assets,
        bool? forceSetupInstall = null)
    {
        if (assets.Count == 0) return null;
        bool isSetup = forceSetupInstall ?? (IsInstalledInProgramFiles() || IsSetupInstalled());

        if (PlatformUtils.IsWindows)
        {
            if (isSetup)
            {
                var setup7z = assets.FirstOrDefault(a =>
                    a.Name.Contains("windows-setup", StringComparison.OrdinalIgnoreCase) &&
                    !a.Name.Contains("online-setup", StringComparison.OrdinalIgnoreCase) &&
                    a.Name.EndsWith(".7z", StringComparison.OrdinalIgnoreCase));
                if (!string.IsNullOrEmpty(setup7z.Name)) return setup7z;

                var setupExe = assets.FirstOrDefault(a =>
                    a.Name.Contains("Setup", StringComparison.OrdinalIgnoreCase) &&
                    !a.Name.Contains("online-setup", StringComparison.OrdinalIgnoreCase) &&
                    a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
                if (!string.IsNullOrEmpty(setupExe.Name)) return setupExe;

                var msi = assets.FirstOrDefault(a => a.Name.EndsWith(".msi", StringComparison.OrdinalIgnoreCase));
                if (!string.IsNullOrEmpty(msi.Name)) return msi;
            }

            var exe = assets.FirstOrDefault(a => a.Name.Equals("UniversalDownloader.exe", StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrEmpty(exe.Name)) return exe;

            var anyMsi = assets.FirstOrDefault(a => a.Name.EndsWith(".msi", StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrEmpty(anyMsi.Name)) return anyMsi;

            var winPortable7z = assets.FirstOrDefault(a =>
                a.Name.Contains("windows-x64", StringComparison.OrdinalIgnoreCase) &&
                !a.Name.Contains("setup", StringComparison.OrdinalIgnoreCase) &&
                a.Name.EndsWith(".7z", StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrEmpty(winPortable7z.Name)) return winPortable7z;

            var anyWin7z = assets.FirstOrDefault(a =>
                a.Name.Contains("windows", StringComparison.OrdinalIgnoreCase) &&
                !a.Name.Contains("setup", StringComparison.OrdinalIgnoreCase) &&
                a.Name.EndsWith(".7z", StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrEmpty(anyWin7z.Name)) return anyWin7z;

            var winZip = assets.FirstOrDefault(a => a.Name.Contains("windows", StringComparison.OrdinalIgnoreCase) && a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrEmpty(winZip.Name)) return winZip;
        }
        else if (PlatformUtils.IsMacOS)
        {
            bool isArm = RuntimeInformation.OSArchitecture == Architecture.Arm64;
            var archToken = isArm ? "arm64" : "x64";

            if (isSetup)
            {
                var macSetup = assets.FirstOrDefault(a =>
                    a.Name.Contains("macos-setup", StringComparison.OrdinalIgnoreCase) &&
                    !a.Name.Contains("online-setup", StringComparison.OrdinalIgnoreCase) &&
                    a.Name.Contains(archToken, StringComparison.OrdinalIgnoreCase));
                if (!string.IsNullOrEmpty(macSetup.Name)) return macSetup;
            }

            var exactMac = assets.FirstOrDefault(a =>
                a.Name.Contains("macos", StringComparison.OrdinalIgnoreCase) &&
                !a.Name.Contains("setup", StringComparison.OrdinalIgnoreCase) &&
                a.Name.Contains(archToken, StringComparison.OrdinalIgnoreCase) &&
                a.Name.EndsWith(".7z", StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrEmpty(exactMac.Name)) return exactMac;

            var anyMac = assets.FirstOrDefault(a =>
                a.Name.Contains("macos", StringComparison.OrdinalIgnoreCase) &&
                !a.Name.Contains("setup", StringComparison.OrdinalIgnoreCase) &&
                a.Name.EndsWith(".7z", StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrEmpty(anyMac.Name)) return anyMac;
        }
        else if (PlatformUtils.IsLinux)
        {
            if (isSetup)
            {
                var linuxSetup = assets.FirstOrDefault(a =>
                    a.Name.Contains("linux-setup", StringComparison.OrdinalIgnoreCase) &&
                    !a.Name.Contains("online-setup", StringComparison.OrdinalIgnoreCase) &&
                    a.Name.EndsWith(".7z", StringComparison.OrdinalIgnoreCase));
                if (!string.IsNullOrEmpty(linuxSetup.Name)) return linuxSetup;
            }

            var linux7z = assets.FirstOrDefault(a =>
                a.Name.Contains("linux", StringComparison.OrdinalIgnoreCase) &&
                !a.Name.Contains("setup", StringComparison.OrdinalIgnoreCase) &&
                a.Name.EndsWith(".7z", StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrEmpty(linux7z.Name)) return linux7z;

            var linuxTar = assets.FirstOrDefault(a =>
                a.Name.Contains("linux", StringComparison.OrdinalIgnoreCase) &&
                a.Name.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrEmpty(linuxTar.Name)) return linuxTar;

            var anyLinux = assets.FirstOrDefault(a => a.Name.Contains("linux", StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrEmpty(anyLinux.Name)) return anyLinux;
        }

        return null;
    }

    /// <summary>
    /// Checks for and downloads the latest standalone yt-dlp binary into %LOCALAPPDATA%\UniversalDownloader\bin.
    /// Works across Windows, macOS, and Linux without requiring Python or pip.
    /// </summary>
    public static async Task<(bool Success, string Message, string Version)> CheckAndDownloadEngineUpdateAsync(
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var localAppDataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "UniversalDownloader",
            "bin"
        );
        Directory.CreateDirectory(localAppDataDir);

        string assetName;
        string targetExeName;
        if (PlatformUtils.IsWindows)
        {
            assetName = "yt-dlp.exe";
            targetExeName = "yt-dlp.exe";
        }
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            assetName = "yt-dlp_macos";
            targetExeName = "yt-dlp";
        }
        else
        {
            assetName = "yt-dlp_linux";
            targetExeName = "yt-dlp";
        }

        var downloadUrl = $"https://github.com/yt-dlp/yt-dlp/releases/latest/download/{assetName}";
        var finalPath = Path.Combine(localAppDataDir, targetExeName);
        var tempPath = Path.Combine(localAppDataDir, $"{targetExeName}.tmp_{Guid.NewGuid():N}");

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, downloadUrl);
            req.Headers.Add("User-Agent", $"UniversalDownloader/{GetCurrentVersion()}");
            using var resp = await DownloadHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            resp.EnsureSuccessStatusCode();

            var totalBytes = resp.Content.Headers.ContentLength ?? 0;
            await using (var remoteStream = await resp.Content.ReadAsStreamAsync(cancellationToken))
            await using (var localStream = File.Create(tempPath))
            {
                var buffer = new byte[81920];
                long totalRead = 0;
                int read;
                while ((read = await remoteStream.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    await localStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    totalRead += read;
                    if (totalBytes > 0)
                    {
                        progress?.Report(Math.Clamp(totalRead * 100.0 / totalBytes, 0, 100));
                    }
                }
            }

            if (File.Exists(finalPath))
            {
                try
                {
                    File.Delete(finalPath);
                }
                catch (IOException)
                {
                    var backup = finalPath + ".old";
                    if (File.Exists(backup)) File.Delete(backup);
                    File.Move(finalPath, backup);
                }
            }
            File.Move(tempPath, finalPath);

            if (!OperatingSystem.IsWindows())
            {
                try
                {
                    File.SetUnixFileMode(finalPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                                                    UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                                                    UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
                }
                catch { }
            }

            progress?.Report(100);
            return (true, $"Extraction engine updated successfully to {finalPath}", "latest");
        }
        catch (OperationCanceledException)
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
            return (false, "Engine update cancelled by user.", string.Empty);
        }
        catch (Exception ex)
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
            return (false, $"Failed to update engine: {ex.Message}", string.Empty);
        }
    }

    public static string NormalizeVersion(string raw)
    {
        var cleaned = raw.Trim().TrimStart('v', 'V');
        var dashIdx = cleaned.IndexOf('-');
        if (dashIdx > 0) cleaned = cleaned[..dashIdx];
        return cleaned;
    }

    public static int CompareVersions(string a, string b)
    {
        var partsA = ParseVersionParts(a);
        var partsB = ParseVersionParts(b);
        var maxLen = Math.Max(partsA.Length, partsB.Length);
        for (int i = 0; i < maxLen; i++)
        {
            int va = i < partsA.Length ? partsA[i] : 0;
            int vb = i < partsB.Length ? partsB[i] : 0;
            if (va != vb) return va.CompareTo(vb);
        }
        return 0;
    }

    private static int[] ParseVersionParts(string version)
    {
        return NormalizeVersion(version)
            .Split('.', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => int.TryParse(p, out var n) ? n : 0)
            .ToArray();
    }
}
