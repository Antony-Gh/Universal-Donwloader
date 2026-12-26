using System;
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
    public const string AppFolderName = "Universal Media Downloader";
    public const string LinuxSlug = "universal-downloader";
    public const string MacBundleName = "Universal Media Downloader.app";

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

    public static ExistingInstallationInfo? DetectExistingInstallation()
    {
        foreach (var scope in new[] { InstallScope.CurrentUser, InstallScope.AllUsers })
        {
            var dir = GetDefaultInstallDirectory(scope);
            var manifestPath = GetManifestPath(dir);
            if (File.Exists(manifestPath))
            {
                try
                {
                    var manifest = JsonSerializer.Deserialize(File.ReadAllText(manifestPath), SetupJsonContext.Default.InstallManifest);
                    if (manifest != null)
                    {
                        return new ExistingInstallationInfo
                        {
                            InstallDirectory = string.IsNullOrWhiteSpace(manifest.InstallDirectory) ? dir : manifest.InstallDirectory,
                            InstalledVersion = manifest.Version,
                            Scope = Enum.TryParse<InstallScope>(manifest.Scope, out var parsed) ? parsed : scope,
                            Manifest = manifest
                        };
                    }
                }
                catch { }
            }

            var binDir = GetBinaryInstallDirectory(dir);
            var exePath = Path.Combine(binDir, GetMainExecutableName());
            if (File.Exists(exePath))
            {
                return new ExistingInstallationInfo
                {
                    InstallDirectory = dir,
                    InstalledVersion = string.Empty,
                    Scope = scope,
                    Manifest = null
                };
            }
        }

        if (PlatformUtils.IsWindows)
        {
            var regDir = WindowsIntegration.TryGetInstalledLocationFromRegistry(out var regScope, out var regVersion);
            if (!string.IsNullOrWhiteSpace(regDir) && Directory.Exists(regDir))
            {
                return new ExistingInstallationInfo
                {
                    InstallDirectory = regDir,
                    InstalledVersion = regVersion ?? string.Empty,
                    Scope = regScope,
                    Manifest = null
                };
            }
        }

        return null;
    }

    public static string GetWindowsStartMenuShortcutPath(InstallScope scope)
    {
        var programsDir = scope == InstallScope.AllUsers
            ? Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms)
            : Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        return Path.Combine(programsDir, AppFolderName, $"{AppFolderName}.lnk");
    }

    public static string GetWindowsDesktopShortcutPath(InstallScope scope)
    {
        var desktopDir = scope == InstallScope.AllUsers
            ? Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory)
            : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        return Path.Combine(desktopDir, $"{AppFolderName}.lnk");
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
        return Path.Combine(home, "Desktop", AppFolderName);
    }
}
