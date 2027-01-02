using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using UniversalDownloader.Core;

namespace UniversalDownloader.Setup.Services;

/// <summary>
/// Cross-platform installation, upgrade, repair, and uninstallation engine.
/// Supports embedded offline payload archives, adjacent local packages, and GitHub Releases online fallback.
/// </summary>
public sealed class SetupEngine
{
    public const string Embedded7zPayloadResourceName = "setup_payload.7z";
    public const string EmbeddedPayloadResourceName = "setup_payload.zip";

    public static PayloadSourceInfo ResolvePayloadSource(string? searchDirectory = null)
    {
        var asm = typeof(SetupEngine).Assembly;
        if (asm.GetManifestResourceInfo(Embedded7zPayloadResourceName) != null)
        {
            using var s = asm.GetManifestResourceStream(Embedded7zPayloadResourceName);
            long len = s?.Length ?? 0;
            return new PayloadSourceInfo
            {
                Kind = PayloadKind.Embedded7z,
                Description = $"Offline Installer Bundle (LZMA2, {PlatformUtils.FormatBytes(len)})",
                EstimatedBytes = len
            };
        }

        var resInfo = asm.GetManifestResourceInfo(EmbeddedPayloadResourceName);
        if (resInfo != null)
        {
            using var s = asm.GetManifestResourceStream(EmbeddedPayloadResourceName);
            long len = s?.Length ?? 0;
            return new PayloadSourceInfo
            {
                Kind = PayloadKind.EmbeddedZip,
                Description = $"Offline Installer Bundle ({PlatformUtils.FormatBytes(len)})",
                EstimatedBytes = len
            };
        }

        var dir = string.IsNullOrWhiteSpace(searchDirectory) ? AppContext.BaseDirectory : searchDirectory;
        if (Directory.Exists(dir))
        {
            var zipCandidate = Directory.GetFiles(dir, "*.zip")
                .FirstOrDefault(f => Path.GetFileName(f).Contains("UniversalDownloader", StringComparison.OrdinalIgnoreCase));
            if (zipCandidate != null)
            {
                var size = new FileInfo(zipCandidate).Length;
                return new PayloadSourceInfo
                {
                    Kind = PayloadKind.AdjacentZip,
                    Description = $"Local Package ({Path.GetFileName(zipCandidate)}, {PlatformUtils.FormatBytes(size)})",
                    LocalPath = zipCandidate,
                    EstimatedBytes = size
                };
            }

            var sevenZCandidate = Directory.GetFiles(dir, "*.7z")
                .FirstOrDefault(f => Path.GetFileName(f).Contains("UniversalDownloader", StringComparison.OrdinalIgnoreCase) &&
                                     !Path.GetFileName(f).Contains("setup", StringComparison.OrdinalIgnoreCase));
            if (sevenZCandidate != null)
            {
                var size = new FileInfo(sevenZCandidate).Length;
                return new PayloadSourceInfo
                {
                    Kind = PayloadKind.Adjacent7z,
                    Description = $"Local 7z Archive ({Path.GetFileName(sevenZCandidate)}, {PlatformUtils.FormatBytes(size)})",
                    LocalPath = sevenZCandidate,
                    EstimatedBytes = size
                };
            }

            var mainExeName = SetupPaths.GetMainExecutableName();
            var adjacentExe = Path.Combine(dir, mainExeName);
            if (File.Exists(adjacentExe))
            {
                var size = new FileInfo(adjacentExe).Length;
                return new PayloadSourceInfo
                {
                    Kind = PayloadKind.AdjacentExecutable,
                    Description = $"Local Binary ({mainExeName}, {PlatformUtils.FormatBytes(size)})",
                    LocalPath = adjacentExe,
                    EstimatedBytes = size
                };
            }
        }

        return new PayloadSourceInfo
        {
            Kind = PayloadKind.OnlineGitHubRelease,
            Description = $"Online Installer (downloads v{UpdateChecker.GetCurrentVersion()} from GitHub Releases)",
            EstimatedBytes = 60 * 1024 * 1024
        };
    }

    public Task<InstallManifest> InstallAsync(
        SetupOptions options,
        IProgress<(double Percent, string Status, string? LogLine)>? progress = null,
        CancellationToken ct = default,
        PayloadSourceInfo? overridePayload = null,
        IReadOnlyList<ExistingInstallationInfo>? existingInstallationsOverride = null)
    {
        return Task.Run(async () =>
        {
            if (string.IsNullOrWhiteSpace(options.InstallDirectory) ||
                SetupPaths.IsDirectoryMismatchedWithScope(options.Scope, options.InstallDirectory))
            {
                options.InstallDirectory = SetupPaths.GetDefaultInstallDirectory(options.Scope);
            }

            var installRoot = Path.GetFullPath(options.InstallDirectory);
            var binaryDir = SetupPaths.GetBinaryInstallDirectory(installRoot);
            var version = UpdateChecker.GetCurrentVersion();

            progress?.Report((5, "Stopping any running Universal Media Downloader instances...", $"Target directory: {installRoot}"));
            if (!options.SkipOsIntegrationForTest)
            {
                StopRunningAppProcesses();
            }

            var deferredSelfCleanups = new List<(string OldRoot, List<string> RemainingFiles)>();
            var discoveredOld = existingInstallationsOverride != null
                ? new List<ExistingInstallationInfo>(existingInstallationsOverride)
                : new List<ExistingInstallationInfo>(SetupPaths.DetectAllExistingInstallations());

            foreach (var extraDir in options.ReplaceInstallDirectories)
            {
                if (string.IsNullOrWhiteSpace(extraDir) || !Directory.Exists(extraDir)) continue;
                if (discoveredOld.Any(e => SetupPaths.PathsEqual(e.InstallDirectory, extraDir))) continue;
                var inferred = SetupPaths.IsDirectoryMismatchedWithScope(InstallScope.CurrentUser, extraDir)
                    ? InstallScope.AllUsers
                    : InstallScope.CurrentUser;
                InstallManifest? extraManifest = null;
                var extraManifestPath = SetupPaths.GetManifestPath(extraDir);
                if (File.Exists(extraManifestPath))
                {
                    try { extraManifest = JsonSerializer.Deserialize(File.ReadAllText(extraManifestPath), SetupJsonContext.Default.InstallManifest); } catch { }
                }
                if (extraManifest != null || File.Exists(Path.Combine(SetupPaths.GetBinaryInstallDirectory(extraDir), SetupPaths.GetMainExecutableName())))
                {
                    discoveredOld.Add(new ExistingInstallationInfo
                    {
                        InstallDirectory = extraDir,
                        InstalledVersion = extraManifest?.Version ?? string.Empty,
                        Scope = inferred,
                        Manifest = extraManifest
                    });
                }
            }

            var otherOldInstalls = discoveredOld
                .Where(e => !SetupPaths.PathsEqual(e.InstallDirectory, installRoot))
                .ToList();
            if (otherOldInstalls.Count > 0)
            {
                progress?.Report((8, "Removing previous installations...", $"Found {otherOldInstalls.Count} prior installation(s) to replace"));
                foreach (var oldInstall in otherOldInstalls)
                {
                    ct.ThrowIfCancellationRequested();
                    var remaining = RemoveSingleInstallation(
                        oldInstall,
                        options.SkipOsIntegrationForTest,
                        removeUserData: false,
                        deferSelfCleanupOnWindows: true,
                        progress);
                    if (remaining.Count > 0)
                    {
                        deferredSelfCleanups.Add((Path.GetFullPath(oldInstall.InstallDirectory), remaining));
                    }
                }
            }

            Directory.CreateDirectory(installRoot);
            Directory.CreateDirectory(binaryDir);

            var payload = overridePayload ?? ResolvePayloadSource();
            progress?.Report((12, "Preparing installation payload...", $"Payload source: {payload.Description}"));

            var installedFiles = new List<string>();
            string? tempDownloadDir = null;

            try
            {
                if (payload.Kind == PayloadKind.OnlineGitHubRelease)
                {
                    tempDownloadDir = Path.Combine(Path.GetTempPath(), $"ud_setup_dl_{Environment.ProcessId}_{Guid.NewGuid():N}");
                    Directory.CreateDirectory(tempDownloadDir);
                    payload = await DownloadOnlinePayloadAsync(tempDownloadDir, progress, ct).ConfigureAwait(false);
                }

                ct.ThrowIfCancellationRequested();

                switch (payload.Kind)
                {
                    case PayloadKind.Embedded7z:
                        {
                            progress?.Report((20, "Extracting LZMA2 installer bundle...", "Decompressing embedded setup_payload.7z"));
                            using var resStream = typeof(SetupEngine).Assembly.GetManifestResourceStream(Embedded7zPayloadResourceName)
                                ?? throw new InvalidOperationException("Embedded setup_payload.7z resource could not be opened.");
                            Extract7zStreamToDirectory(resStream, binaryDir, installedFiles, progress, ct);
                            break;
                        }
                    case PayloadKind.EmbeddedZip:
                        {
                            using var stream = typeof(SetupEngine).Assembly.GetManifestResourceStream(EmbeddedPayloadResourceName)
                                ?? throw new InvalidOperationException("Embedded setup payload resource could not be opened.");
                            ExtractZipPayload(stream, binaryDir, installedFiles, progress, ct);
                            break;
                        }
                    case PayloadKind.AdjacentZip:
                        {
                            using var fs = File.OpenRead(payload.LocalPath!);
                            ExtractZipPayload(fs, binaryDir, installedFiles, progress, ct);
                            break;
                        }
                    case PayloadKind.Adjacent7z:
                        {
                            progress?.Report((20, "Extracting 7z release archive...", $"Extracting {Path.GetFileName(payload.LocalPath)}"));
                            Extract7zFileToDirectory(payload.LocalPath!, binaryDir, installedFiles, progress, ct);
                            break;
                        }
                    case PayloadKind.AdjacentExecutable:
                        {
                            progress?.Report((45, "Copying application executable...", $"Copying {Path.GetFileName(payload.LocalPath)}"));
                            var destExe = Path.Combine(binaryDir, Path.GetFileName(payload.LocalPath!));
                            File.Copy(payload.LocalPath!, destExe, overwrite: true);
                            installedFiles.Add(destExe);
                            break;
                        }
                    default:
                        throw new InvalidOperationException("No installation payload is available.");
                }
            }
            finally
            {
                if (tempDownloadDir != null)
                {
                    try { if (Directory.Exists(tempDownloadDir)) Directory.Delete(tempDownloadDir, recursive: true); } catch { }
                }
            }

            ct.ThrowIfCancellationRequested();

            // Ensure Unix executable permissions on binaries
            if (!PlatformUtils.IsWindows)
            {
                progress?.Report((68, "Setting executable permissions...", "Applying +x permissions to extracted binaries"));
                foreach (var f in installedFiles)
                {
                    var name = Path.GetFileName(f);
                    if (name is "UniversalDownloader" or "downloader" or "ffmpeg" or "ffprobe" or "run.sh")
                    {
                        UnixIntegration.EnsureExecutablePermissions(f);
                    }
                }
            }

            // Copy Setup binary into install directory for Add/Remove Programs & --uninstall
            var setupCopyPath = Path.Combine(binaryDir, SetupPaths.GetSetupCopyFileName());
            var currentProcessExe = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(currentProcessExe) &&
                File.Exists(currentProcessExe) &&
                !Path.GetFileName(currentProcessExe).StartsWith("dotnet", StringComparison.OrdinalIgnoreCase) &&
                !Path.GetFileName(currentProcessExe).StartsWith("testhost", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    if (!string.Equals(Path.GetFullPath(currentProcessExe), Path.GetFullPath(setupCopyPath), StringComparison.OrdinalIgnoreCase))
                    {
                        progress?.Report((72, "Staging uninstaller helper...", $"Copying uninstaller to {setupCopyPath}"));
                        File.Copy(currentProcessExe, setupCopyPath, overwrite: true);
                    }
                    if (!PlatformUtils.IsWindows)
                    {
                        UnixIntegration.EnsureExecutablePermissions(setupCopyPath);
                    }
                    if (!installedFiles.Contains(setupCopyPath, StringComparer.OrdinalIgnoreCase))
                    {
                        installedFiles.Add(setupCopyPath);
                    }
                    progress?.Report((76, "Staging uninstaller helper...", $"Saved uninstaller to {setupCopyPath}"));
                }
                catch (Exception ex)
                {
                    progress?.Report((76, "Staging uninstaller helper...", $"Skipped copying setup helper: {ex.Message}"));
                }
            }

            var mainExePath = ResolveInstalledMainExecutable(binaryDir, installedFiles);
            var downloaderCliPath = Path.Combine(binaryDir, PlatformUtils.IsWindows ? "downloader.exe" : "downloader");
            var nativeHostBinary = File.Exists(downloaderCliPath) ? downloaderCliPath : mainExePath;
            var createdShortcuts = new List<string>();
            bool registeredProtocols = false;
            bool registeredNativeMessaging = false;
            bool registeredUninstall = false;

            if (!options.SkipOsIntegrationForTest)
            {
                if (PlatformUtils.IsWindows)
                {
                    if (OperatingSystem.IsWindows())
                    {
                        progress?.Report((82, "Creating shortcuts & Windows registration...", "Writing Start Menu / Desktop shortcuts"));
                        if (options.CreateStartMenuShortcut)
                        {
                            var startPath = SetupPaths.GetWindowsStartMenuShortcutPath(options.Scope);
                            WindowsIntegration.CreateShortcut(startPath, mainExePath, binaryDir, "Download video and audio from 1,000+ platforms");
                            createdShortcuts.Add(startPath);
                        }
                        if (options.CreateDesktopShortcut)
                        {
                            var desktopPath = SetupPaths.GetWindowsDesktopShortcutPath(options.Scope);
                            WindowsIntegration.CreateShortcut(desktopPath, mainExePath, binaryDir, "Download video and audio from 1,000+ platforms");
                            createdShortcuts.Add(desktopPath);
                        }
                        if (options.RegisterProtocolHandlers)
                        {
                            WindowsIntegration.RegisterProtocolHandlers(options.Scope, mainExePath);
                            registeredProtocols = true;
                            progress?.Report((88, "Registering custom link handlers...", "Registered udloader:// and downloader:// URL schemes"));
                        }
                        if (options.RegisterNativeMessaging)
                        {
                            var nativeFiles = WindowsIntegration.RegisterNativeMessaging(options.Scope, nativeHostBinary);
                            createdShortcuts.AddRange(nativeFiles);
                            registeredNativeMessaging = true;
                            progress?.Report((90, "Registering browser Native Messaging host...", $"Registered {WindowsIntegration.NativeHostName} for Chrome, Edge, and Firefox"));
                        }

                        long totalBytes = ComputeTotalFileBytes(installedFiles);
                        WindowsIntegration.RegisterAddRemovePrograms(
                            options.Scope,
                            SetupPaths.AppDisplayName,
                            version,
                            UpdateChecker.RepoOwner,
                            installRoot,
                            mainExePath,
                            setupCopyPath,
                            totalBytes
                        );
                        registeredUninstall = true;
                        progress?.Report((92, "Registering Windows Add/Remove Programs...", "Registered uninstaller entry"));
                    }
                }
                else if (PlatformUtils.IsMacOS)
                {
                    progress?.Report((85, "Configuring macOS .app bundle...", $"Writing Info.plist and bundle resources in {installRoot}"));
                    var bundleFiles = UnixIntegration.ConfigureMacOsAppBundle(
                        installRoot,
                        version,
                        options.CreateDesktopShortcut,
                        options.RegisterProtocolHandlers);
                    foreach (var bf in bundleFiles)
                    {
                        if (bf.StartsWith(installRoot, StringComparison.OrdinalIgnoreCase))
                            installedFiles.Add(bf);
                        else
                            createdShortcuts.Add(bf);
                    }
                    registeredProtocols = options.RegisterProtocolHandlers;
                    if (options.RegisterNativeMessaging)
                    {
                        var nativeFiles = UnixIntegration.RegisterNativeMessaging(nativeHostBinary);
                        createdShortcuts.AddRange(nativeFiles);
                        registeredNativeMessaging = true;
                    }
                }
                else
                {
                    progress?.Report((85, "Creating Linux desktop integration...", "Writing .desktop entry, icon, and CLI launcher"));
                    var linuxEntries = UnixIntegration.InstallLinuxDesktopIntegration(
                        options.Scope,
                        mainExePath,
                        setupCopyPath,
                        options.CreateStartMenuShortcut,
                        options.RegisterProtocolHandlers);
                    createdShortcuts.AddRange(linuxEntries);
                    registeredProtocols = options.RegisterProtocolHandlers;
                    if (options.RegisterNativeMessaging)
                    {
                        var nativeFiles = UnixIntegration.RegisterNativeMessaging(nativeHostBinary);
                        createdShortcuts.AddRange(nativeFiles);
                        registeredNativeMessaging = true;
                    }
                }
            }

            // Write install manifest
            var manifest = new InstallManifest
            {
                AppName = SetupPaths.AppDisplayName,
                Version = version,
                InstalledUtc = DateTimeOffset.UtcNow.ToString("O"),
                Platform = PlatformUtils.DetectOsDescription(),
                Scope = options.Scope.ToString(),
                InstallDirectory = installRoot,
                ExecutablePath = mainExePath,
                SetupCopyPath = setupCopyPath,
                UserDataDirectory = SetupPaths.GetUserDataDirectory(),
                InstalledFiles = installedFiles.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                CreatedShortcuts = createdShortcuts.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                RegisteredProtocols = registeredProtocols,
                RegisteredNativeMessaging = registeredNativeMessaging,
                RegisteredUninstallEntry = registeredUninstall
            };

            var manifestPath = SetupPaths.GetManifestPath(installRoot);
            var manifestJson = JsonSerializer.Serialize(manifest, SetupJsonContext.Default.InstallManifest);
            File.WriteAllText(manifestPath, manifestJson);
            progress?.Report((97, "Finalizing installation manifest...", $"Wrote {manifestPath}"));

            if (!options.SkipOsIntegrationForTest && PlatformUtils.IsWindows && OperatingSystem.IsWindows())
            {
                foreach (var (oldRoot, remaining) in deferredSelfCleanups)
                {
                    WindowsIntegration.ScheduleSelfAndDirectoryCleanup(oldRoot, remaining);
                }
            }

            if (options.LaunchAfterInstall && !options.SkipOsIntegrationForTest && File.Exists(mainExePath))
            {
                progress?.Report((99, "Launching Universal Media Downloader...", $"Starting {mainExePath}"));
                LaunchInstalledApp(installRoot, mainExePath);
            }

            progress?.Report((100, $"Universal Media Downloader v{version} installed successfully!", "Installation complete."));
            return manifest;
        }, ct);
    }

    public Task UninstallAsync(
        ExistingInstallationInfo? existing,
        SetupOptions options,
        IProgress<(double Percent, string Status, string? LogLine)>? progress = null,
        CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var installRoot = !string.IsNullOrWhiteSpace(options.InstallDirectory)
                ? options.InstallDirectory
                : existing?.InstallDirectory;

            if (string.IsNullOrWhiteSpace(installRoot))
                installRoot = SetupPaths.GetDefaultInstallDirectory(options.Scope);

            installRoot = Path.GetFullPath(installRoot);
            var scope = existing != null && SetupPaths.PathsEqual(existing.InstallDirectory, installRoot)
                ? existing.Scope
                : options.Scope;

            progress?.Report((10, "Stopping running application instances...", $"Uninstalling from {installRoot}"));
            if (!options.SkipOsIntegrationForTest)
            {
                StopRunningAppProcesses();
            }

            ct.ThrowIfCancellationRequested();

            var targetInfo = existing != null && SetupPaths.PathsEqual(existing.InstallDirectory, installRoot)
                ? existing
                : new ExistingInstallationInfo
                {
                    InstallDirectory = installRoot,
                    Scope = scope,
                    InstalledVersion = existing?.InstalledVersion ?? string.Empty
                };

            progress?.Report((35, "Removing shortcuts, registrations, and program files...", "Cleaning up desktop integration"));
            RemoveSingleInstallation(
                targetInfo,
                options.SkipOsIntegrationForTest,
                removeUserData: options.RemoveUserDataOnUninstall,
                deferSelfCleanupOnWindows: false,
                progress);

            progress?.Report((100, "Universal Media Downloader has been uninstalled.", "Uninstall complete."));
        }, ct);
    }

    private static List<string> RemoveSingleInstallation(
        ExistingInstallationInfo target,
        bool skipOsIntegration,
        bool removeUserData,
        bool deferSelfCleanupOnWindows,
        IProgress<(double Percent, string Status, string? LogLine)>? progress)
    {
        var installRoot = Path.GetFullPath(target.InstallDirectory);
        var manifestPath = SetupPaths.GetManifestPath(installRoot);
        var manifest = target.Manifest;
        if (manifest == null && File.Exists(manifestPath))
        {
            try
            {
                manifest = JsonSerializer.Deserialize(File.ReadAllText(manifestPath), SetupJsonContext.Default.InstallManifest);
            }
            catch { }
        }

        if (!skipOsIntegration)
        {
            if (target.IsMsi && !string.IsNullOrWhiteSpace(target.RegistryKeyPath) &&
                PlatformUtils.IsWindows && OperatingSystem.IsWindows())
            {
                progress?.Report((9, "Removing legacy Windows Installer (MSI) package...", $"Uninstalling MSI product {target.RegistryKeyPath}"));
                WindowsIntegration.TryUninstallMsiPackage(target.RegistryKeyPath);
            }

            if (manifest != null)
            {
                foreach (var shortcut in manifest.CreatedShortcuts)
                {
                    TryDeleteFile(shortcut);
                }
            }

            if (PlatformUtils.IsWindows && OperatingSystem.IsWindows())
            {
                TryDeleteFile(SetupPaths.GetWindowsStartMenuShortcutPath(target.Scope));
                TryDeleteFile(SetupPaths.GetWindowsDesktopShortcutPath(target.Scope));
                WindowsIntegration.UnregisterAll(target.Scope, removeProtocols: manifest?.RegisteredProtocols ?? true, removeNativeMessaging: manifest?.RegisteredNativeMessaging ?? true);
            }
            else if (PlatformUtils.IsLinux)
            {
                TryDeleteFile(SetupPaths.GetLinuxDesktopFilePath(target.Scope));
                TryDeleteFile(SetupPaths.GetLinuxBinSymlinkPath(target.Scope));
                TryDeleteFile(SetupPaths.GetLinuxIconFilePath(target.Scope));
                if (manifest?.RegisteredNativeMessaging ?? true)
                    UnixIntegration.UnregisterNativeMessaging();
            }
            else if (PlatformUtils.IsMacOS)
            {
                TryDeleteFile(SetupPaths.GetMacDesktopAliasPath());
                if (manifest?.RegisteredNativeMessaging ?? true)
                    UnixIntegration.UnregisterNativeMessaging();
            }
        }

        var remainingSelfFiles = new List<string>();
        var currentExe = Environment.ProcessPath;

        if (manifest != null)
        {
            foreach (var file in manifest.InstalledFiles)
            {
                if (!string.IsNullOrWhiteSpace(currentExe) &&
                    SetupPaths.PathsEqual(file, currentExe))
                {
                    remainingSelfFiles.Add(file);
                    continue;
                }
                TryDeleteFile(file);
            }
        }
        else
        {
            var binDir = SetupPaths.GetBinaryInstallDirectory(installRoot);
            foreach (var known in new[]
            {
                Path.Combine(binDir, SetupPaths.GetMainExecutableName()),
                Path.Combine(binDir, SetupPaths.GetSetupCopyFileName()),
                Path.Combine(binDir, PlatformUtils.IsWindows ? "downloader.exe" : "downloader"),
                Path.Combine(binDir, PlatformUtils.IsWindows ? "ffmpeg.exe" : "ffmpeg"),
                Path.Combine(binDir, PlatformUtils.IsWindows ? "ffprobe.exe" : "ffprobe"),
                Path.Combine(binDir, PlatformUtils.IsWindows ? "ud_native.dll" : PlatformUtils.IsMacOS ? "libud_native.dylib" : "libud_native.so"),
                Path.Combine(binDir, "README.md"),
            })
            {
                if (!string.IsNullOrWhiteSpace(currentExe) && SetupPaths.PathsEqual(known, currentExe))
                {
                    remainingSelfFiles.Add(known);
                    continue;
                }
                TryDeleteFile(known);
            }
        }

        TryDeleteFile(manifestPath);

        if (removeUserData)
        {
            var userDataDir = manifest?.UserDataDirectory;
            if (string.IsNullOrWhiteSpace(userDataDir))
                userDataDir = SetupPaths.GetUserDataDirectory();
            progress?.Report((85, "Removing user settings & local cache...", $"Deleting {userDataDir}"));
            try
            {
                if (Directory.Exists(userDataDir))
                    Directory.Delete(userDataDir, recursive: true);
            }
            catch { }
        }

        if (Directory.Exists(installRoot) && !SetupPaths.PathsEqual(installRoot, SetupPaths.GetUserDataDirectory()))
        {
            if (PlatformUtils.IsWindows && OperatingSystem.IsWindows() && remainingSelfFiles.Count > 0 && !skipOsIntegration)
            {
                if (!deferSelfCleanupOnWindows)
                {
                    WindowsIntegration.ScheduleSelfAndDirectoryCleanup(installRoot, remainingSelfFiles);
                }
                return remainingSelfFiles;
            }

            if (remainingSelfFiles.Count == 0)
            {
                TryDeleteDirectoryIfEmptyOrSafe(installRoot, IsSafeDedicatedInstallDirectory(installRoot, manifest != null));
            }
        }

        progress?.Report((10, "Removing previous installations...", $"Removed {installRoot}"));
        return remainingSelfFiles;
    }

    private static bool IsSafeDedicatedInstallDirectory(string dir, bool hadManifest)
    {
        if (hadManifest) return true;
        var leaf = Path.GetFileName(SetupPaths.NormalizeDirectoryPath(dir));
        if (string.IsNullOrWhiteSpace(leaf)) return false;
        return leaf.Contains("Universal", StringComparison.OrdinalIgnoreCase) &&
               (leaf.Contains("Downloader", StringComparison.OrdinalIgnoreCase) ||
                leaf.Contains("universal-downloader", StringComparison.OrdinalIgnoreCase));
    }

    public static void LaunchInstalledApp(string installRoot, string? explicitExePath = null)
    {
        try
        {
            if (PlatformUtils.IsMacOS && installRoot.EndsWith(".app", StringComparison.OrdinalIgnoreCase))
            {
                Process.Start(new ProcessStartInfo("open", $"\"{installRoot}\"")
                {
                    UseShellExecute = false
                });
                return;
            }

            var exePath = explicitExePath ?? Path.Combine(SetupPaths.GetBinaryInstallDirectory(installRoot), SetupPaths.GetMainExecutableName());
            if (File.Exists(exePath))
            {
                // De-elevate when Setup ran under UAC admin so the launched app shares the user's normal desktop integrity for browser downloader:// IPC
                if (PlatformUtils.IsWindows && WindowsIntegration.IsProcessElevated())
                {
                    var explorerPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                    if (File.Exists(explorerPath))
                    {
                        Process.Start(new ProcessStartInfo(explorerPath, $"\"{exePath}\"")
                        {
                            UseShellExecute = false
                        });
                        return;
                    }
                }

                Process.Start(new ProcessStartInfo(exePath)
                {
                    WorkingDirectory = Path.GetDirectoryName(exePath) ?? installRoot,
                    UseShellExecute = PlatformUtils.IsWindows
                });
            }
        }
        catch { }
    }

    private static async Task<PayloadSourceInfo> DownloadOnlinePayloadAsync(
        string downloadDir,
        IProgress<(double Percent, string Status, string? LogLine)>? progress,
        CancellationToken ct)
    {
        progress?.Report((15, "Checking latest release on GitHub...", "Fetching release metadata"));
        var info = await UpdateChecker.CheckForUpdatesAsync(ct, forceSetupInstall: false).ConfigureAwait(false);
        var url = info.DownloadUrl;
        if (string.IsNullOrWhiteSpace(url))
        {
            throw new InvalidOperationException("Could not resolve a downloadable release package for this platform.");
        }

        var fileName = Path.GetFileName(new Uri(url).AbsolutePath);
        if (string.IsNullOrWhiteSpace(fileName))
        {
            fileName = SetupPaths.GetMainExecutableName();
        }
        var destPath = Path.Combine(downloadDir, fileName);

        progress?.Report((20, $"Downloading {fileName}...", $"GET {url}"));
        using var http = DownloaderClient.CreateIpv4PreferredHttpClient(TimeSpan.FromMinutes(5));
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"UniversalDownloader-Setup/{UpdateChecker.GetCurrentVersion()}");

        using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();

        var totalBytes = resp.Content.Headers.ContentLength ?? info.AssetSizeBytes;
        await using (var remoteStream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
        await using (var localFile = File.Create(destPath))
        {
            var buffer = new byte[65536];
            long downloaded = 0;
            int read;
            while ((read = await remoteStream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                await localFile.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                downloaded += read;
                if (totalBytes > 0)
                {
                    double pct = 20.0 + (downloaded / (double)totalBytes) * 35.0;
                    progress?.Report((pct, $"Downloading {fileName} ({PlatformUtils.FormatBytes(downloaded)} / {PlatformUtils.FormatBytes(totalBytes)})...", null));
                }
            }
        }

        var kind = fileName.EndsWith(".7z", StringComparison.OrdinalIgnoreCase)
            ? PayloadKind.Adjacent7z
            : fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                ? PayloadKind.AdjacentZip
                : PayloadKind.AdjacentExecutable;

        return new PayloadSourceInfo
        {
            Kind = kind,
            LocalPath = destPath,
            Description = $"Downloaded {fileName}",
            EstimatedBytes = new FileInfo(destPath).Length
        };
    }

    private static void ExtractZipPayload(
        Stream zipStream,
        string destDir,
        List<string> installedFiles,
        IProgress<(double Percent, string Status, string? LogLine)>? progress,
        CancellationToken ct)
    {
        using var archive = new ZipArchive(zipStream, ZipArchiveMode.Read, leaveOpen: false);
        var entries = archive.Entries.Where(e => !string.IsNullOrEmpty(e.Name)).ToList();
        var fullDestDir = Path.GetFullPath(destDir);
        int count = Math.Max(1, entries.Count);

        for (int i = 0; i < entries.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var entry = entries[i];
            var relative = entry.FullName.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
            var targetPath = Path.GetFullPath(Path.Combine(fullDestDir, relative));
            if (!targetPath.StartsWith(fullDestDir, StringComparison.OrdinalIgnoreCase))
                continue; // Path traversal guard

            var parent = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrWhiteSpace(parent))
                Directory.CreateDirectory(parent);

            using var entryStream = entry.Open();
            using var outStream = File.Create(targetPath);
            entryStream.CopyTo(outStream);
            installedFiles.Add(targetPath);

            double pct = 25.0 + ((i + 1) / (double)count) * 40.0;
            progress?.Report((pct, $"Extracting {entry.Name}...", $"Extracted {relative}"));
        }
    }

    private static void Extract7zStreamToDirectory(
        Stream archiveStream,
        string destDir,
        List<string> installedFiles,
        IProgress<(double Percent, string Status, string? LogLine)>? progress,
        CancellationToken ct)
    {
        var fullDestDir = Path.GetFullPath(destDir);
        using var archive = SharpCompress.Archives.SevenZip.SevenZipArchive.OpenArchive(archiveStream);
        var entries = archive.Entries.Where(e => !e.IsDirectory && !string.IsNullOrWhiteSpace(e.Key)).ToList();
        long totalUncompressed = Math.Max(1L, entries.Sum(e => Math.Max(0L, e.Size)));
        long extractedBytes = 0;

        foreach (var entry in entries)
        {
            ct.ThrowIfCancellationRequested();
            var cleanKey = entry.Key!.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
            var targetPath = Path.GetFullPath(Path.Combine(fullDestDir, cleanKey));
            if (!targetPath.StartsWith(fullDestDir, StringComparison.OrdinalIgnoreCase))
                continue;

            var parent = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrWhiteSpace(parent))
                Directory.CreateDirectory(parent);

            var entryName = Path.GetFileName(targetPath);
            progress?.Report((20.0 + (extractedBytes / (double)totalUncompressed) * 45.0, $"Extracting {entryName}...", $"Extracting {cleanKey}"));

            using (var entryStream = entry.OpenEntryStream())
            using (var outStream = File.Create(targetPath))
            {
                var buffer = new byte[131072];
                int read;
                long lastReportBytes = extractedBytes;
                while ((read = entryStream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    outStream.Write(buffer, 0, read);
                    extractedBytes += read;
                    if (extractedBytes - lastReportBytes >= 4 * 1024 * 1024)
                    {
                        lastReportBytes = extractedBytes;
                        double pct = 20.0 + Math.Min(1.0, extractedBytes / (double)totalUncompressed) * 45.0;
                        progress?.Report((pct, $"Extracting {entryName} ({PlatformUtils.FormatBytes(extractedBytes)} / {PlatformUtils.FormatBytes(totalUncompressed)})...", null));
                    }
                }
            }

            installedFiles.Add(targetPath);
        }
    }

    private static void Extract7zFileToDirectory(
        string archivePath,
        string destDir,
        List<string> installedFiles,
        IProgress<(double Percent, string Status, string? LogLine)>? progress,
        CancellationToken ct)
    {
        try
        {
            using var fs = File.OpenRead(archivePath);
            Extract7zStreamToDirectory(fs, destDir, installedFiles, progress, ct);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            var extractTemp = Path.Combine(Path.GetTempPath(), $"ud_setup_7z_{Environment.ProcessId}_{Guid.NewGuid():N}");
            try
            {
                if (!UpdateChecker.TryExtract7zArchive(archivePath, extractTemp))
                {
                    throw new InvalidOperationException($"Failed to extract archive '{archivePath}'.");
                }
                CopyDirectoryContents(extractTemp, destDir, installedFiles, ct);
            }
            finally
            {
                try { if (Directory.Exists(extractTemp)) Directory.Delete(extractTemp, recursive: true); } catch { }
            }
        }
    }

    private static void CopyDirectoryContents(string sourceDir, string destDir, List<string> installedFiles, CancellationToken ct)
    {
        var fullSource = Path.GetFullPath(sourceDir);
        foreach (var file in Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            ct.ThrowIfCancellationRequested();
            var rel = Path.GetRelativePath(fullSource, file);
            var dest = Path.Combine(destDir, rel);
            var parent = Path.GetDirectoryName(dest);
            if (!string.IsNullOrWhiteSpace(parent))
                Directory.CreateDirectory(parent);
            File.Copy(file, dest, overwrite: true);
            installedFiles.Add(dest);
        }
    }

    private static string ResolveInstalledMainExecutable(string binaryDir, List<string> installedFiles)
    {
        var expected = Path.Combine(binaryDir, SetupPaths.GetMainExecutableName());
        if (File.Exists(expected)) return expected;

        var matched = installedFiles.FirstOrDefault(f =>
            Path.GetFileName(f).Equals(SetupPaths.GetMainExecutableName(), StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(matched)) return matched;

        return expected;
    }

    private static long ComputeTotalFileBytes(IEnumerable<string> paths)
    {
        long total = 0;
        foreach (var p in paths)
        {
            try
            {
                if (File.Exists(p)) total += new FileInfo(p).Length;
            }
            catch { }
        }
        return total;
    }

    private static void StopRunningAppProcesses()
    {
        var selfPid = Environment.ProcessId;
        foreach (var procName in new[] { "UniversalDownloader", "UniversalDownloader.Avalonia", "downloader" })
        {
            try
            {
                foreach (var proc in Process.GetProcessesByName(procName))
                {
                    if (proc.Id == selfPid) continue;
                    try
                    {
                        proc.Kill(entireProcessTree: true);
                        proc.WaitForExit(3000);
                    }
                    catch { }
                    finally { proc.Dispose(); }
                }
            }
            catch { }
        }
    }

    private static void TryDeleteFile(string path)
    {
        for (int attempt = 0; attempt < 4; attempt++)
        {
            try
            {
                if (!File.Exists(path)) return;
                File.Delete(path);
                return;
            }
            catch
            {
                if (attempt < 3) Thread.Sleep(250);
            }
        }
    }

    private static void TryDeleteDirectoryIfEmptyOrSafe(string dir, bool hadManifest)
    {
        for (int attempt = 0; attempt < 4; attempt++)
        {
            try
            {
                if (!Directory.Exists(dir)) return;
                if (hadManifest || !Directory.EnumerateFileSystemEntries(dir).Any())
                {
                    Directory.Delete(dir, recursive: true);
                }
                return;
            }
            catch
            {
                if (attempt < 3) Thread.Sleep(250);
            }
        }
    }
}
