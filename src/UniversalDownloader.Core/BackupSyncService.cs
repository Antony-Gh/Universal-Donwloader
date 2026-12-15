using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace UniversalDownloader.Core;

public record CloudFolderCandidate(string Provider, string FolderPath);

public record BackupSyncSummary(int CopiedCount, int SkippedCount, int FailedCount, long BytesTransferred);

/// <summary>
/// Cloud Backup & Cross-Machine Sync service supporting local cloud-sync drives
/// (OneDrive, Google Drive, Dropbox, iCloud), SMB/NAS folders, WebDAV endpoints,
/// and portable Settings + Smart Rules + History ZIP bundles.
/// </summary>
public static class BackupSyncService
{
    public static List<CloudFolderCandidate> DetectCloudSyncFolders()
    {
        var results = new List<CloudFolderCandidate>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void TryAdd(string provider, string? dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return;
            try
            {
                if (Directory.Exists(dir) && seen.Add(dir))
                    results.Add(new CloudFolderCandidate(provider, Path.Combine(dir, "UniversalDownloader")));
            }
            catch { }
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        TryAdd("OneDrive", Environment.GetEnvironmentVariable("OneDrive"));
        TryAdd("OneDrive", Environment.GetEnvironmentVariable("OneDriveConsumer"));
        TryAdd("OneDrive", Path.Combine(home, "OneDrive"));
        TryAdd("Google Drive", @"G:\My Drive");
        TryAdd("Google Drive", Path.Combine(home, "Google Drive"));
        TryAdd("Google Drive", Path.Combine(home, "My Drive"));
        TryAdd("Dropbox", Path.Combine(home, "Dropbox"));
        TryAdd("iCloud Drive", Path.Combine(home, "iCloudDrive"));
        TryAdd("iCloud Drive", Path.Combine(home, "Library", "Mobile Documents", "com~apple~CloudDocs"));

        return results;
    }

    public static string ResolveHistoryDbPath(string? outputDirectory)
    {
        if (!string.IsNullOrWhiteSpace(outputDirectory))
        {
            var customDb = Path.Combine(outputDirectory, "downloads.db");
            if (File.Exists(customDb)) return customDb;
        }
        var defaultDl = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Downloads",
            "UniversalDownloader",
            "downloads.db");
        if (File.Exists(defaultDl)) return defaultDl;

        var appDataDb = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "UniversalDownloader",
            "downloads.db");
        return appDataDb;
    }

    /// <summary>
    /// Export desktop settings.json, smart routing rules.json, and SQLite downloads.db into a portable ZIP bundle.
    /// </summary>
    public static int ExportPortableBundle(
        string outputZipPath,
        string? outputDirectory = null,
        string? settingsPath = null,
        string? rulesPath = null)
    {
        var dir = Path.GetDirectoryName(outputZipPath);
        if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
        if (File.Exists(outputZipPath)) File.Delete(outputZipPath);

        int filesAdded = 0;
        using var zip = ZipFile.Open(outputZipPath, ZipArchiveMode.Create);

        void TryPack(string sourcePath, string entryName)
        {
            if (File.Exists(sourcePath))
            {
                zip.CreateEntryFromFile(sourcePath, entryName, CompressionLevel.Optimal);
                filesAdded++;
            }
        }

        var resolvedSettings = string.IsNullOrWhiteSpace(settingsPath) ? UserSettings.SettingsFilePath : settingsPath;
        var resolvedRules = string.IsNullOrWhiteSpace(rulesPath) ? RulesStore.DefaultRulesPath : rulesPath;

        TryPack(resolvedSettings, "settings.json");
        TryPack(resolvedRules, "rules.json");
        TryPack(ResolveHistoryDbPath(outputDirectory), "downloads.db");

        return filesAdded;
    }

    /// <summary>
    /// Restore settings.json, rules.json, and downloads.db from a previously exported portable sync bundle.
    /// </summary>
    public static int ImportPortableBundle(
        string inputZipPath,
        string? outputDirectory = null,
        string? settingsPath = null,
        string? rulesPath = null)
    {
        if (!File.Exists(inputZipPath))
            throw new FileNotFoundException("Sync bundle file not found.", inputZipPath);

        int restored = 0;
        using var zip = ZipFile.OpenRead(inputZipPath);

        void TryExtract(string entryName, string destPath)
        {
            var entry = zip.GetEntry(entryName);
            if (entry == null) return;
            var parent = Path.GetDirectoryName(destPath);
            if (!string.IsNullOrWhiteSpace(parent)) Directory.CreateDirectory(parent);
            entry.ExtractToFile(destPath, overwrite: true);
            restored++;
        }

        var resolvedSettings = string.IsNullOrWhiteSpace(settingsPath) ? UserSettings.SettingsFilePath : settingsPath;
        var resolvedRules = string.IsNullOrWhiteSpace(rulesPath) ? RulesStore.DefaultRulesPath : rulesPath;

        TryExtract("settings.json", resolvedSettings);
        TryExtract("rules.json", resolvedRules);

        var targetDb = !string.IsNullOrWhiteSpace(outputDirectory)
            ? Path.Combine(outputDirectory, "downloads.db")
            : ResolveHistoryDbPath(outputDirectory);
        TryExtract("downloads.db", targetDb);

        return restored;
    }

    /// <summary>
    /// Incrementally mirror downloaded media from [sourceDir] into a cloud-synced folder, SMB/NAS path, or WebDAV URL.
    /// </summary>
    public static async Task<BackupSyncSummary> SyncDirectoryNowAsync(
        string sourceDir,
        string target,
        string? username = null,
        string? password = null,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(sourceDir) || !Directory.Exists(sourceDir))
            throw new DirectoryNotFoundException($"Source download directory not found: {sourceDir}");

        var normTarget = target.Trim();
        if (string.IsNullOrWhiteSpace(normTarget))
            throw new ArgumentException("Backup target path or WebDAV URL is required.");

        var isWebDav = normTarget.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || normTarget.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || normTarget.StartsWith("webdav://", StringComparison.OrdinalIgnoreCase);

        var files = Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories);
        int copied = 0, skipped = 0, failed = 0;
        long bytes = 0;

        if (isWebDav)
        {
            var baseUrl = normTarget.Replace("webdav://", "http://", StringComparison.OrdinalIgnoreCase).TrimEnd('/');
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            if (!string.IsNullOrWhiteSpace(username) && !string.IsNullOrWhiteSpace(password))
            {
                var token = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{username}:{password}"));
                http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", token);
            }

            foreach (var file in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var name = Path.GetFileName(file);
                if (name.EndsWith(".part", StringComparison.OrdinalIgnoreCase) || name.Equals("downloads.db", StringComparison.OrdinalIgnoreCase))
                    continue;

                try
                {
                    progress?.Report($"Uploading {name}...");
                    await using var fs = File.OpenRead(file);
                    using var content = new StreamContent(fs);
                    var destUrl = $"{baseUrl}/{Uri.EscapeDataString(name)}";
                    using var resp = await http.PutAsync(destUrl, content, cancellationToken);
                    if (resp.IsSuccessStatusCode)
                    {
                        copied++;
                        bytes += new FileInfo(file).Length;
                    }
                    else
                    {
                        failed++;
                    }
                }
                catch
                {
                    failed++;
                }
            }
        }
        else
        {
            Directory.CreateDirectory(normTarget);
            foreach (var file in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var name = Path.GetFileName(file);
                if (name.EndsWith(".part", StringComparison.OrdinalIgnoreCase))
                    continue;

                try
                {
                    var relPath = Path.GetRelativePath(sourceDir, file);
                    var destPath = Path.Combine(normTarget, relPath);
                    var destParent = Path.GetDirectoryName(destPath);
                    if (!string.IsNullOrWhiteSpace(destParent))
                        Directory.CreateDirectory(destParent);

                    var srcInfo = new FileInfo(file);
                    if (File.Exists(destPath))
                    {
                        var dstInfo = new FileInfo(destPath);
                        if (dstInfo.Length == srcInfo.Length && dstInfo.LastWriteTimeUtc >= srcInfo.LastWriteTimeUtc.AddSeconds(-2))
                        {
                            skipped++;
                            continue;
                        }
                    }

                    progress?.Report($"Mirroring {relPath}...");
                    await Task.Run(() => File.Copy(file, destPath, overwrite: true), cancellationToken);
                    copied++;
                    bytes += srcInfo.Length;
                }
                catch
                {
                    failed++;
                }
            }
        }

        return new BackupSyncSummary(copied, skipped, failed, bytes);
    }
}
