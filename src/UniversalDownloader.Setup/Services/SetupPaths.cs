using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using UniversalDownloader.Core;

namespace UniversalDownloader.Setup.Services;

/// <summary>
/// Cross-platform installation, shortcut, bundle, and user-data path resolution.
/// </summary>
public static class SetupPaths
{
    public const string ManifestFileName = "install-manifest.json";
    public const string AppDisplayName = "Universal Media Downloader";
    public const string AppFolderName = "Universal-Media-Downloader";
    public const string LegacyAppFolderName = "Universal Media Downloader";
    public const string LinuxSlug = "universal-downloader";
    public const string MacBundleName = "Universal-Media-Downloader.app";
    public const string LegacyMacBundleName = "Universal Media Downloader.app";

    public static string NormalizeDirectoryPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return string.Empty;
        try
        {
            return Path.GetFullPath(path.Trim().Trim('"'))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch
        {
            return path.Trim().Trim('"').TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
    }

    public static bool PathsEqual(string? left, string? right)
    {
        var nl = NormalizeDirectoryPath(left);
        var nr = NormalizeDirectoryPath(right);
        if (string.IsNullOrEmpty(nl) || string.IsNullOrEmpty(nr)) return false;
        var cmp = PlatformUtils.IsWindows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return string.Equals(nl, nr, cmp);
    }

    internal static bool IsPathUnder(string? candidate, string? parentDir)
    {
        var nc = NormalizeDirectoryPath(candidate);
        var np = NormalizeDirectoryPath(parentDir);
        if (string.IsNullOrEmpty(nc) || string.IsNullOrEmpty(np)) return false;
        var cmp = PlatformUtils.IsWindows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return string.Equals(nc, np, cmp) ||
               nc.StartsWith(np + Path.DirectorySeparatorChar, cmp);
    }

    public static string GetDefaultInstallDirectory(InstallScope scope)
    {
        if (PlatformUtils.IsWindows)
        {
            if (scope == InstallScope.AllUsers)
            {
                var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                if (string.IsNullOrWhiteSpace(pf)) pf = @"C:\Program Files";
                return Path.Combine(pf, AppFolderName);
            }

            var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(localApp)) localApp = Path.GetTempPath();
            return Path.Combine(localApp, "Programs", AppFolderName);
        }

        if (PlatformUtils.IsMacOS)
        {
            if (scope == InstallScope.AllUsers)
            {
                return Path.Combine("/Applications", MacBundleName);
            }
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(home, "Applications", MacBundleName);
        }

        // Linux / BSD
        if (scope == InstallScope.AllUsers)
        {
            return Path.Combine("/opt", LinuxSlug);
        }
        var userHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(userHome, ".local", "share", LinuxSlug);
    }

    public static bool IsKnownDefaultInstallDirectory(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return true;

        foreach (var scope in new[] { InstallScope.CurrentUser, InstallScope.AllUsers })
        {
            if (PathsEqual(path, GetDefaultInstallDirectory(scope))) return true;
            if (PathsEqual(path, GetLegacyDefaultInstallDirectory(scope))) return true;
        }

        if (PlatformUtils.IsWindows)
        {
            var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            if (!string.IsNullOrWhiteSpace(pf86))
            {
                if (PathsEqual(path, Path.Combine(pf86, AppFolderName))) return true;
                if (PathsEqual(path, Path.Combine(pf86, LegacyAppFolderName))) return true;
            }
        }
        return false;
    }

    public static bool IsLegacyInstallDirectory(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;

        foreach (var scope in new[] { InstallScope.CurrentUser, InstallScope.AllUsers })
        {
            var canonical = GetDefaultInstallDirectory(scope);
            var legacy = GetLegacyDefaultInstallDirectory(scope);
            if (!PathsEqual(canonical, legacy) && PathsEqual(path, legacy))
                return true;
        }

        if (PlatformUtils.IsWindows)
        {
            var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            if (!string.IsNullOrWhiteSpace(pf86))
            {
                if (PathsEqual(path, Path.Combine(pf86, LegacyAppFolderName))) return true;
                if (PathsEqual(path, Path.Combine(pf86, AppFolderName))) return true;
            }
        }

        return false;
    }

    public static bool IsDirectoryMismatchedWithScope(InstallScope scope, string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return true;

        if (PlatformUtils.IsWindows)
        {
            var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var roamingApp = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);

            if (scope == InstallScope.AllUsers)
            {
                return IsPathUnder(path, localApp) || IsPathUnder(path, roamingApp);
            }
            return IsPathUnder(path, pf) || IsPathUnder(path, pf86);
        }

        if (PlatformUtils.IsMacOS)
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var userApps = Path.Combine(home, "Applications");
            if (scope == InstallScope.AllUsers)
                return IsPathUnder(path, userApps);
            return IsPathUnder(path, "/Applications");
        }

        var userHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (scope == InstallScope.AllUsers)
            return IsPathUnder(path, Path.Combine(userHome, ".local"));
        return IsPathUnder(path, "/opt");
    }

    public static string ResolveInitialInstallDirectory(
        InstallScope scope,
        ExistingInstallationInfo? existing = null,
        string? cliInstallDir = null)
    {
        if (!string.IsNullOrWhiteSpace(cliInstallDir))
        {
            if (IsDirectoryMismatchedWithScope(scope, cliInstallDir) && IsKnownDefaultInstallDirectory(cliInstallDir))
                return GetDefaultInstallDirectory(scope);
            if (IsLegacyInstallDirectory(cliInstallDir))
                return GetDefaultInstallDirectory(scope);
            return cliInstallDir.Trim().Trim('"');
        }

        if (existing != null &&
            !string.IsNullOrWhiteSpace(existing.InstallDirectory) &&
            !IsLegacyInstallDirectory(existing.InstallDirectory) &&
            !IsDirectoryMismatchedWithScope(scope, existing.InstallDirectory))
        {
            return existing.InstallDirectory;
        }

        return GetDefaultInstallDirectory(scope);
    }

    internal static string GetLegacyDefaultInstallDirectory(InstallScope scope)
    {
        if (PlatformUtils.IsWindows)
        {
            if (scope == InstallScope.AllUsers)
            {
                var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                if (string.IsNullOrWhiteSpace(pf)) pf = @"C:\Program Files";
                return Path.Combine(pf, LegacyAppFolderName);
            }
            var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(localApp)) localApp = Path.GetTempPath();
            return Path.Combine(localApp, "Programs", LegacyAppFolderName);
        }
        if (PlatformUtils.IsMacOS)
        {
            if (scope == InstallScope.AllUsers)
                return Path.Combine("/Applications", LegacyMacBundleName);
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(home, "Applications", LegacyMacBundleName);
        }
        return GetDefaultInstallDirectory(scope);
    }

    public static string GetBinaryInstallDirectory(string installRoot)
    {
        if (PlatformUtils.IsMacOS && installRoot.EndsWith(".app", StringComparison.OrdinalIgnoreCase))
        {
            return Path.Combine(installRoot, "Contents", "MacOS");
        }
        return installRoot;
    }

    public static string GetMainExecutableName()
        => PlatformUtils.IsWindows ? "UniversalDownloader.exe" : "UniversalDownloader";

    public static string GetSetupCopyFileName()
        => PlatformUtils.IsWindows ? "UniversalDownloader-Setup.exe" : "UniversalDownloader-Setup";

    public static string GetManifestPath(string installRoot)
        => Path.Combine(installRoot, ManifestFileName);

    public static string GetUserDataDirectory()
    {
        var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(localApp))
        {
            return Path.Combine(localApp, "UniversalDownloader");
        }
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(home, ".universal_downloader");
    }

    public static IReadOnlyList<ExistingInstallationInfo> DetectAllExistingInstallations()
    {
        var found = new List<ExistingInstallationInfo>();
        var cmp = PlatformUtils.IsWindows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        void TryAddCandidate(string dir, InstallScope inferredScope, string? regVersion = null, string? regKeyPath = null, bool isMsi = false)
        {
            var normalized = NormalizeDirectoryPath(dir);
            if (string.IsNullOrWhiteSpace(normalized) || !Directory.Exists(normalized))
                return;

            // Never misclassify the shared user-data directory as an install root unless an executable or manifest exists
            var manifestPath = GetManifestPath(normalized);
            InstallManifest? manifest = null;
            if (File.Exists(manifestPath))
            {
                try
                {
                    manifest = JsonSerializer.Deserialize(File.ReadAllText(manifestPath), SetupJsonContext.Default.InstallManifest);
                }
                catch { }
            }

            var binDir = GetBinaryInstallDirectory(normalized);
            var exePath = Path.Combine(binDir, GetMainExecutableName());
            bool hasAppBinary = File.Exists(exePath);

            if (manifest == null && !hasAppBinary && !isMsi)
                return;

            var effectiveDir = (manifest != null && !string.IsNullOrWhiteSpace(manifest.InstallDirectory) && Directory.Exists(manifest.InstallDirectory))
                ? NormalizeDirectoryPath(manifest.InstallDirectory)
                : normalized;

            if (PathsEqual(effectiveDir, GetUserDataDirectory()) && !hasAppBinary && !isMsi)
                return;

            var effectiveScope = inferredScope;
            if (manifest != null && Enum.TryParse<InstallScope>(manifest.Scope, out var parsedScope))
            {
                // If an older buggy build wrote Scope=AllUsers inside a per-user directory, keep the physical scope
                effectiveScope = IsDirectoryMismatchedWithScope(parsedScope, effectiveDir) ? inferredScope : parsedScope;
            }

            var existingIdx = found.FindIndex(item => string.Equals(NormalizeDirectoryPath(item.InstallDirectory), effectiveDir, cmp));
            if (existingIdx >= 0)
            {
                var prev = found[existingIdx];
                if (prev.Manifest == null && manifest != null || (!prev.IsMsi && isMsi))
                {
                    found[existingIdx] = new ExistingInstallationInfo
                    {
                        InstallDirectory = effectiveDir,
                        InstalledVersion = !string.IsNullOrWhiteSpace(manifest?.Version) ? manifest!.Version : (regVersion ?? prev.InstalledVersion),
                        Scope = prev.Manifest == null && manifest != null ? effectiveScope : prev.Scope,
                        Manifest = manifest ?? prev.Manifest,
                        RegistryKeyPath = regKeyPath ?? prev.RegistryKeyPath,
                        IsMsi = prev.IsMsi || isMsi
                    };
                }
                return;
            }

            found.Add(new ExistingInstallationInfo
            {
                InstallDirectory = effectiveDir,
                InstalledVersion = manifest?.Version ?? regVersion ?? string.Empty,
                Scope = effectiveScope,
                Manifest = manifest,
                RegistryKeyPath = regKeyPath,
                IsMsi = isMsi
            });
        }

        foreach (var scope in new[] { InstallScope.CurrentUser, InstallScope.AllUsers })
        {
            foreach (var dir in new[] { GetDefaultInstallDirectory(scope), GetLegacyDefaultInstallDirectory(scope) })
            {
                TryAddCandidate(dir, scope);
            }
        }

        if (PlatformUtils.IsWindows)
        {
            var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            if (!string.IsNullOrWhiteSpace(pf86))
            {
                TryAddCandidate(Path.Combine(pf86, AppFolderName), InstallScope.AllUsers);
                TryAddCandidate(Path.Combine(pf86, LegacyAppFolderName), InstallScope.AllUsers);
            }

            foreach (var regEntry in WindowsIntegration.TryGetAllInstalledLocationsFromRegistry())
            {
                TryAddCandidate(regEntry.Location, regEntry.Scope, regEntry.Version, regEntry.KeyName, regEntry.IsMsi);
            }
        }

        return found;
    }

    public static ExistingInstallationInfo? DetectExistingInstallation()
    {
        var all = DetectAllExistingInstallations();
        if (all.Count == 0) return null;

        // Prefer manifest-backed non-legacy installation first, otherwise first discovered
        foreach (var item in all)
        {
            if (item.Manifest != null && !IsLegacyInstallDirectory(item.InstallDirectory))
                return item;
        }
        return all[0];
    }

    public static string GetWindowsStartMenuShortcutPath(InstallScope scope)
    {
        var programsDir = scope == InstallScope.AllUsers
            ? Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms)
            : Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        return Path.Combine(programsDir, AppDisplayName, $"{AppDisplayName}.lnk");
    }

    public static string GetWindowsDesktopShortcutPath(InstallScope scope)
    {
        var desktopDir = scope == InstallScope.AllUsers
            ? Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory)
            : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        return Path.Combine(desktopDir, $"{AppDisplayName}.lnk");
    }

    public static string GetLinuxDesktopFilePath(InstallScope scope)
    {
        if (scope == InstallScope.AllUsers)
            return $"/usr/share/applications/{LinuxSlug}.desktop";
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(home, ".local", "share", "applications", $"{LinuxSlug}.desktop");
    }

    public static string GetLinuxBinSymlinkPath(InstallScope scope)
    {
        if (scope == InstallScope.AllUsers)
            return $"/usr/local/bin/{LinuxSlug}";
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(home, ".local", "bin", LinuxSlug);
    }

    public static string GetLinuxIconFilePath(InstallScope scope)
    {
        if (scope == InstallScope.AllUsers)
            return $"/usr/share/icons/hicolor/256x256/apps/{LinuxSlug}.png";
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(home, ".local", "share", "icons", "hicolor", "256x256", "apps", $"{LinuxSlug}.png");
    }

    public static string GetMacDesktopAliasPath()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(home, "Desktop", AppDisplayName);
    }
}
