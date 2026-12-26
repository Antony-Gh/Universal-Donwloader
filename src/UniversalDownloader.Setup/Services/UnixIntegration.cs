using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security;
using Avalonia.Platform;

namespace UniversalDownloader.Setup.Services;

/// <summary>
/// Linux (.desktop entries, CLI symlinks, chmod +x) and macOS (.app bundle Info.plist, resources, aliases) integration.
/// </summary>
internal static class UnixIntegration
{
    public static void EnsureExecutablePermissions(string filePath)
    {
        if (OperatingSystem.IsWindows() || !File.Exists(filePath)) return;
        try
        {
            const UnixFileMode mode =
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherExecute;
            File.SetUnixFileMode(filePath, mode);
        }
        catch { }
    }

    public static List<string> InstallLinuxDesktopIntegration(
        InstallScope scope,
        string executablePath,
        string setupCopyPath,
        bool createMenuShortcut,
        bool registerProtocols)
    {
        var created = new List<string>();

        // 1. Copy PNG icon
        var iconPath = SetupPaths.GetLinuxIconFilePath(scope);
        try
        {
            var iconDir = Path.GetDirectoryName(iconPath);
            if (!string.IsNullOrWhiteSpace(iconDir)) Directory.CreateDirectory(iconDir);
            using var iconStream = AssetLoader.Open(new Uri("avares://UniversalDownloader-Setup/Assets/app-icon.png"));
            using var outFs = File.Create(iconPath);
            iconStream.CopyTo(outFs);
            created.Add(iconPath);
        }
        catch
        {
            iconPath = "utilities-terminal";
        }

        // 2. CLI launcher script in ~/.local/bin or /usr/local/bin
        var binLinkPath = SetupPaths.GetLinuxBinSymlinkPath(scope);
        try
        {
            var binDir = Path.GetDirectoryName(binLinkPath);
            if (!string.IsNullOrWhiteSpace(binDir)) Directory.CreateDirectory(binDir);
            var script = $"#!/usr/bin/env sh\nexec \"{executablePath}\" \"$@\"\n";
            File.WriteAllText(binLinkPath, script);
            EnsureExecutablePermissions(binLinkPath);
            created.Add(binLinkPath);
        }
        catch { }

        // 3. .desktop entry
        if (createMenuShortcut)
        {
            var desktopPath = SetupPaths.GetLinuxDesktopFilePath(scope);
            var desktopDir = Path.GetDirectoryName(desktopPath);
            if (!string.IsNullOrWhiteSpace(desktopDir)) Directory.CreateDirectory(desktopDir);

            var mimeLine = registerProtocols
                ? "MimeType=x-scheme-handler/udloader;x-scheme-handler/downloader;\n"
                : string.Empty;

            var desktopContent =
                "[Desktop Entry]\n" +
                "Type=Application\n" +
                "Name=Universal Media Downloader\n" +
                "Comment=Download video and audio from 1,000+ platforms\n" +
                $"Exec=\"{executablePath}\" %u\n" +
                $"Icon={iconPath}\n" +
                "Terminal=false\n" +
                "Categories=AudioVideo;Network;Utility;\n" +
                mimeLine +
                "Actions=Uninstall;\n\n" +
                "[Desktop Action Uninstall]\n" +
                "Name=Uninstall Universal Media Downloader\n" +
                $"Exec=\"{setupCopyPath}\" --uninstall\n";

            File.WriteAllText(desktopPath, desktopContent);
            EnsureExecutablePermissions(desktopPath);
            created.Add(desktopPath);

            TryRunQuiet("update-desktop-database", Path.GetDirectoryName(desktopPath) ?? string.Empty);
            if (registerProtocols)
            {
                TryRunQuiet("xdg-mime", $"default {SetupPaths.LinuxSlug}.desktop x-scheme-handler/udloader");
                TryRunQuiet("xdg-mime", $"default {SetupPaths.LinuxSlug}.desktop x-scheme-handler/downloader");
            }
        }

        return created;
    }

    public static List<string> ConfigureMacOsAppBundle(
        string appBundleRoot,
        string version,
        bool createDesktopAlias,
        bool registerProtocols)
    {
        var created = new List<string>();
        var contentsDir = Path.Combine(appBundleRoot, "Contents");
        var macOsDir = Path.Combine(contentsDir, "MacOS");
        var resourcesDir = Path.Combine(contentsDir, "Resources");

        Directory.CreateDirectory(macOsDir);
        Directory.CreateDirectory(resourcesDir);

        var icnsInMacOs = Path.Combine(macOsDir, "app-icon.icns");
        var icnsDest = Path.Combine(resourcesDir, "app-icon.icns");
        string bundleIconFile = "app-icon.png";

        if (File.Exists(icnsInMacOs))
        {
            try
            {
                File.Move(icnsInMacOs, icnsDest, overwrite: true);
                created.Add(icnsDest);
                bundleIconFile = "app-icon.icns";
            }
            catch { }
        }

        var iconDest = Path.Combine(resourcesDir, "app-icon.png");
        try
        {
            using var iconStream = AssetLoader.Open(new Uri("avares://UniversalDownloader-Setup/Assets/app-icon.png"));
            using var outFs = File.Create(iconDest);
            iconStream.CopyTo(outFs);
            created.Add(iconDest);
        }
        catch { }

        var urlTypesXml = registerProtocols
            ? """
              	<key>CFBundleURLTypes</key>
              	<array>
              		<dict>
              			<key>CFBundleURLName</key>
              			<string>Universal Media Downloader Link</string>
              			<key>CFBundleURLSchemes</key>
              			<array>
              				<string>udloader</string>
              				<string>downloader</string>
              			</array>
              		</dict>
              	</array>
              """
            : string.Empty;

        var safeVersion = SecurityElement.Escape(version) ?? "1.0.0";
        var plist = $"""
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
	<key>CFBundleName</key>
	<string>Universal Media Downloader</string>
	<key>CFBundleDisplayName</key>
	<string>Universal Media Downloader</string>
	<key>CFBundleIdentifier</key>
	<string>com.antonygh.universaldownloader</string>
	<key>CFBundleVersion</key>
	<string>{safeVersion}</string>
	<key>CFBundleShortVersionString</key>
	<string>{safeVersion}</string>
	<key>CFBundlePackageType</key>
	<string>APPL</string>
	<key>CFBundleExecutable</key>
	<string>UniversalDownloader</string>
	<key>CFBundleIconFile</key>
	<string>{bundleIconFile}</string>
	<key>LSMinimumSystemVersion</key>
	<string>12.0</string>
	<key>NSHighResolutionCapable</key>
	<true/>
{urlTypesXml}
</dict>
</plist>
""";

        var plistPath = Path.Combine(contentsDir, "Info.plist");
        File.WriteAllText(plistPath, plist);
        created.Add(plistPath);

        if (createDesktopAlias)
        {
            var aliasPath = SetupPaths.GetMacDesktopAliasPath();
            try
            {
                if (File.Exists(aliasPath) || Directory.Exists(aliasPath))
                {
                    File.Delete(aliasPath);
                }
                File.CreateSymbolicLink(aliasPath, appBundleRoot);
                created.Add(aliasPath);
            }
            catch { }
        }

        return created;
    }

    private static void TryRunQuiet(string command, string args)
    {
        try
        {
            using var proc = Process.Start(new ProcessStartInfo(command, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            proc?.WaitForExit(3000);
        }
        catch { }
    }
}
