using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Win32;
using UniversalDownloader.Core;

namespace UniversalDownloader.Setup.Services;

/// <summary>
/// Native Windows COM shell-link creation (source-generated for NativeAOT), registry Add/Remove Programs entries,
/// protocol handlers, and UAC elevation.
/// </summary>
internal static partial class WindowsIntegration
{
    private const string UninstallSubKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\UniversalMediaDownloader";

    public static bool IsProcessElevated()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    public static bool RelaunchElevated(string[] args)
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            var exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath)) return false;

            var psi = new ProcessStartInfo(exePath)
            {
                UseShellExecute = true,
                Verb = "runas"
            };
            foreach (var arg in args)
            {
                if (!string.IsNullOrWhiteSpace(arg))
                    psi.ArgumentList.Add(arg);
            }
            Process.Start(psi);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public sealed record RegistryInstallEntry(
        string Location,
        InstallScope Scope,
        string? Version,
        string KeyName,
        bool IsMsi);

    public static IReadOnlyList<RegistryInstallEntry> TryGetAllInstalledLocationsFromRegistry()
    {
        var results = new List<RegistryInstallEntry>();
        if (!OperatingSystem.IsWindows()) return results;

        const string uninstallRoot = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
        foreach (var candidateScope in new[] { InstallScope.CurrentUser, InstallScope.AllUsers })
        {
            try
            {
                var root = candidateScope == InstallScope.AllUsers ? Registry.LocalMachine : Registry.CurrentUser;
                using var parent = root.OpenSubKey(uninstallRoot);
                if (parent == null) continue;

                foreach (var subName in parent.GetSubKeyNames())
                {
                    try
                    {
                        using var key = parent.OpenSubKey(subName);
                        if (key == null) continue;
                        var displayName = key.GetValue("DisplayName") as string;
                        bool isKnownSubKey = string.Equals(subName, "UniversalMediaDownloader", StringComparison.OrdinalIgnoreCase);
                        bool isMatchingDisplay = string.Equals(displayName?.Trim(), SetupPaths.AppDisplayName, StringComparison.OrdinalIgnoreCase);
                        if (!isKnownSubKey && !isMatchingDisplay) continue;

                        var loc = key.GetValue("InstallLocation") as string;
                        if (string.IsNullOrWhiteSpace(loc)) continue;

                        var version = key.GetValue("DisplayVersion") as string;
                        bool isMsi = key.GetValue("WindowsInstaller") is int wi && wi == 1;
                        results.Add(new RegistryInstallEntry(loc.Trim().Trim('"'), candidateScope, version, subName, isMsi));
                    }
                    catch { }
                }
            }
            catch { }
        }
        return results;
    }

    public static string? TryGetInstalledLocationFromRegistry(out InstallScope scope, out string? version)
    {
        var all = TryGetAllInstalledLocationsFromRegistry();
        if (all.Count > 0)
        {
            scope = all[0].Scope;
            version = all[0].Version;
            return all[0].Location;
        }
        scope = InstallScope.CurrentUser;
        version = null;
        return null;
    }

    public static void TryUninstallMsiPackage(string productCodeSubKey)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(productCodeSubKey)) return;
        if (!productCodeSubKey.StartsWith("{", StringComparison.Ordinal)) return;
        try
        {
            using var proc = Process.Start(new ProcessStartInfo("msiexec.exe", $"/x {productCodeSubKey} /qn /norestart")
            {
                UseShellExecute = false,
                CreateNoWindow = true
            });
            proc?.WaitForExit(30000);
        }
        catch { }
    }

    [SupportedOSPlatform("windows")]
    public static void CreateShortcut(string shortcutPath, string targetPath, string workingDirectory, string description, string? iconPath = null)
    {
        Exception? threadError = null;
        void SaveOnSta()
        {
            var dir = Path.GetDirectoryName(shortcutPath);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);

            var clsidShellLink = new Guid("00021401-0000-0000-C000-000000000046");
            var iidShellLinkW = new Guid("000214F9-0000-0000-C000-000000000046");
            int hr = CoCreateInstance(clsidShellLink, IntPtr.Zero, 1 /* CLSCTX_INPROC_SERVER */, iidShellLinkW, out IntPtr linkPtr);
            Marshal.ThrowExceptionForHR(hr);
            try
            {
                var comObj = ShortcutComWrappers.GetOrCreateObjectForComInstance(linkPtr, CreateObjectFlags.None);
                var link = (IShellLinkW)comObj;
                link.SetPath(targetPath);
                link.SetWorkingDirectory(workingDirectory);
                link.SetDescription(description);
                link.SetIconLocation(string.IsNullOrWhiteSpace(iconPath) ? targetPath : iconPath, 0);

                var file = (IPersistFile)comObj;
                file.Save(shortcutPath, false);
            }
            finally
            {
                Marshal.Release(linkPtr);
            }
        }

        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
        {
            SaveOnSta();
            return;
        }

        var staThread = new Thread(() =>
        {
            try { SaveOnSta(); }
            catch (Exception ex) { threadError = ex; }
        });
        staThread.SetApartmentState(ApartmentState.STA);
        staThread.Start();
        staThread.Join();
        if (threadError != null) throw threadError;
    }

    [SupportedOSPlatform("windows")]
    public static void RegisterAddRemovePrograms(
        InstallScope scope,
        string appName,
        string version,
        string publisher,
        string installDir,
        string exePath,
        string setupCopyPath,
        long totalBytes)
    {
        var root = scope == InstallScope.AllUsers ? Registry.LocalMachine : Registry.CurrentUser;
        using var key = root.CreateSubKey(UninstallSubKey);
        if (key == null) return;

        key.SetValue("DisplayName", appName);
        key.SetValue("DisplayVersion", version);
        key.SetValue("Publisher", publisher);
        key.SetValue("InstallLocation", installDir);
        key.SetValue("DisplayIcon", $"{exePath},0");
        key.SetValue("UninstallString", $"\"{setupCopyPath}\" --uninstall");
        key.SetValue("QuietUninstallString", $"\"{setupCopyPath}\" --uninstall --silent");
        key.SetValue("ModifyPath", $"\"{setupCopyPath}\" --modify");
        key.SetValue("URLInfoAbout", $"https://github.com/{UpdateChecker.RepoOwner}/{UpdateChecker.RepoName}");
        key.SetValue("HelpLink", $"https://github.com/{UpdateChecker.RepoOwner}/{UpdateChecker.RepoName}/issues");
        key.SetValue("NoRepair", 0, RegistryValueKind.DWord);
        key.SetValue("NoModify", 0, RegistryValueKind.DWord);
        var kb = (int)Math.Clamp(totalBytes / 1024, 1024, int.MaxValue);
        key.SetValue("EstimatedSize", kb, RegistryValueKind.DWord);
    }

    [SupportedOSPlatform("windows")]
    public static void RegisterProtocolHandlers(InstallScope scope, string exePath)
    {
        var root = scope == InstallScope.AllUsers ? Registry.LocalMachine : Registry.CurrentUser;
        foreach (var scheme in new[] { "udloader", "downloader" })
        {
            using var key = root.CreateSubKey($@"Software\Classes\{scheme}");
            if (key == null) continue;
            key.SetValue(string.Empty, "URL:Universal Media Downloader Protocol");
            key.SetValue("URL Protocol", string.Empty);

            using var iconKey = key.CreateSubKey("DefaultIcon");
            iconKey?.SetValue(string.Empty, $"\"{exePath}\",0");

            using var cmdKey = key.CreateSubKey(@"shell\open\command");
            cmdKey?.SetValue(string.Empty, $"\"{exePath}\" \"%1\"");
        }
    }

    public const string NativeHostName = "com.universaldownloader.coapp";

    public static List<string> RegisterNativeMessaging(
        InstallScope scope,
        string hostBinaryPath,
        string? manifestDirOverride = null,
        bool writeRegistry = true)
    {
        var created = new List<string>();
        var baseDir = !string.IsNullOrWhiteSpace(manifestDirOverride)
            ? manifestDirOverride
            : (scope == InstallScope.AllUsers
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "UniversalDownloader", "NativeMessaging")
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UniversalDownloader", "NativeMessaging"));

        Directory.CreateDirectory(baseDir);
        var launcherPath = Path.Combine(baseDir, "universal_downloader_host.bat");
        File.WriteAllText(launcherPath, $"@echo off\r\n\"{hostBinaryPath}\" --native-host %*\r\n");
        created.Add(launcherPath);

        var chromePath = Path.Combine(baseDir, $"{NativeHostName}.chrome.json");
        var firefoxPath = Path.Combine(baseDir, $"{NativeHostName}.firefox.json");

        var chromeJson = JsonSerializer.Serialize(new NativeMessagingManifest
        {
            Name = NativeHostName,
            Description = "Universal Media Downloader Companion Host",
            Path = launcherPath,
            Type = "stdio",
            AllowedOrigins = new[] { "chrome-extension://universaldownloaderextension/" }
        }, SetupJsonContext.Default.NativeMessagingManifest);

        var firefoxJson = JsonSerializer.Serialize(new NativeMessagingManifest
        {
            Name = NativeHostName,
            Description = "Universal Media Downloader Companion Host",
            Path = launcherPath,
            Type = "stdio",
            AllowedExtensions = new[] { "universal-downloader@antony-gh.github.io" }
        }, SetupJsonContext.Default.NativeMessagingManifest);

        File.WriteAllText(chromePath, chromeJson);
        File.WriteAllText(firefoxPath, firefoxJson);
        created.Add(chromePath);
        created.Add(firefoxPath);

        if (writeRegistry && OperatingSystem.IsWindows())
        {
            var root = scope == InstallScope.AllUsers ? Registry.LocalMachine : Registry.CurrentUser;
            var regTargets = new[]
            {
                ($@"Software\Google\Chrome\NativeMessagingHosts\{NativeHostName}", chromePath),
                ($@"Software\Microsoft\Edge\NativeMessagingHosts\{NativeHostName}", chromePath),
                ($@"Software\Mozilla\NativeMessagingHosts\{NativeHostName}", firefoxPath),
            };
            foreach (var (subkey, manifestFile) in regTargets)
            {
                using var key = root.CreateSubKey(subkey);
                key?.SetValue(string.Empty, manifestFile);
            }
        }

        return created;
    }

    [SupportedOSPlatform("windows")]
    public static void UnregisterAll(InstallScope scope, bool removeProtocols, bool removeNativeMessaging = true)
    {
        var root = scope == InstallScope.AllUsers ? Registry.LocalMachine : Registry.CurrentUser;
        try { root.DeleteSubKeyTree(UninstallSubKey, throwOnMissingSubKey: false); } catch { }

        if (removeProtocols)
        {
            foreach (var scheme in new[] { "udloader", "downloader" })
            {
                try { root.DeleteSubKeyTree($@"Software\Classes\{scheme}", throwOnMissingSubKey: false); } catch { }
            }
        }

        if (removeNativeMessaging)
        {
            foreach (var subkey in new[]
            {
                $@"Software\Google\Chrome\NativeMessagingHosts\{NativeHostName}",
                $@"Software\Microsoft\Edge\NativeMessagingHosts\{NativeHostName}",
                $@"Software\Mozilla\NativeMessagingHosts\{NativeHostName}",
            })
            {
                try { root.DeleteSubKeyTree(subkey, throwOnMissingSubKey: false); } catch { }
            }
        }
    }

    [SupportedOSPlatform("windows")]
    public static void ScheduleSelfAndDirectoryCleanup(string installDir, IEnumerable<string> remainingFiles)
    {
        try
        {
            var pid = Environment.ProcessId;
            var scriptPath = Path.Combine(Path.GetTempPath(), $"ud_uninstall_{pid}.cmd");
            var lines = new List<string>
            {
                "@echo off",
                ":wait",
                $"tasklist /FI \"PID eq {pid}\" 2>NUL | find /I \"{pid}\" >NUL",
                "if \"%ERRORLEVEL%\"==\"0\" (",
                "    timeout /t 1 /nobreak >NUL",
                "    goto wait",
                ")"
            };
            foreach (var file in remainingFiles)
            {
                if (!string.IsNullOrWhiteSpace(file))
                {
                    lines.Add($"del /F /Q \"{file}\" >NUL 2>&1");
                }
            }
            lines.Add($"rmdir /S /Q \"{installDir}\" >NUL 2>&1");
            lines.Add("del \"%~f0\" >NUL 2>&1");

            File.WriteAllText(scriptPath, string.Join(Environment.NewLine, lines));
            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/C \"{scriptPath}\"",
                CreateNoWindow = true,
                UseShellExecute = false
            });
        }
        catch { }
    }

    private static readonly StrategyBasedComWrappers ShortcutComWrappers = new();

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(
        in Guid rclsid,
        IntPtr pUnkOuter,
        uint dwClsContext,
        in Guid riid,
        out IntPtr ppv);

    [GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    internal partial interface IShellLinkW
    {
        void GetPath(IntPtr pszFile, int cchMaxPath, IntPtr pfd, int fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription(IntPtr pszName, int cchMaxName);
        void SetDescription(string pszName);
        void GetWorkingDirectory(IntPtr pszDir, int cchMaxPath);
        void SetWorkingDirectory(string pszDir);
        void GetArguments(IntPtr pszArgs, int cchMaxPath);
        void SetArguments(string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation(IntPtr pszIconPath, int cchIconPath, out int piIcon);
        void SetIconLocation(string pszIconPath, int iIcon);
        void SetRelativePath(string pszPathRel, int dwReserved);
        void Resolve(IntPtr hwnd, int fFlags);
        void SetPath(string pszFile);
    }

    [GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("0000010b-0000-0000-C000-000000000046")]
    internal partial interface IPersistFile
    {
        void GetClassID(out Guid pClassID);
        [PreserveSig]
        int IsDirty();
        void Load(string pszFileName, uint dwMode);
        void Save(string pszFileName, [MarshalAs(UnmanagedType.Bool)] bool fRemember);
        void SaveCompleted(string pszFileName);
        void GetCurFile(out IntPtr ppszFileName);
    }
}
