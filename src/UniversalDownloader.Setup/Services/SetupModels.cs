using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace UniversalDownloader.Setup.Services;

public enum InstallScope
{
    CurrentUser = 0,
    AllUsers = 1
}

public enum SetupMode
{
    Install = 0,
    Upgrade = 1,
    Repair = 2,
    Uninstall = 3
}

public enum PayloadKind
{
    Embedded7z = 0,
    EmbeddedZip = 1,
    AdjacentZip = 2,
    Adjacent7z = 3,
    AdjacentExecutable = 4,
    OnlineGitHubRelease = 5,
    Unavailable = 6
}

public sealed class PayloadSourceInfo
{
    public PayloadKind Kind { get; init; } = PayloadKind.Unavailable;
    public string Description { get; init; } = string.Empty;
    public string? LocalPath { get; init; }
    public long EstimatedBytes { get; init; }
}

public sealed class SetupOptions
{
    public InstallScope Scope { get; set; } = InstallScope.CurrentUser;
    public string InstallDirectory { get; set; } = string.Empty;
    public bool CreateStartMenuShortcut { get; set; } = true;
    public bool CreateDesktopShortcut { get; set; } = true;
    public bool RegisterProtocolHandlers { get; set; } = true;
    public bool RegisterNativeMessaging { get; set; } = true;
    public bool LaunchAfterInstall { get; set; } = true;
    public bool RemoveUserDataOnUninstall { get; set; } = false;
    public bool Silent { get; set; } = false;
    public SetupMode RequestedMode { get; set; } = SetupMode.Install;
    public bool SkipOsIntegrationForTest { get; set; } = false;
    public List<string> ReplaceInstallDirectories { get; set; } = new();
}

public sealed class ExistingInstallationInfo
{
    public string InstallDirectory { get; init; } = string.Empty;
    public string InstalledVersion { get; init; } = string.Empty;
    public InstallScope Scope { get; init; } = InstallScope.CurrentUser;
    public InstallManifest? Manifest { get; init; }
    public string? RegistryKeyPath { get; init; }
    public bool IsMsi { get; init; }
}

public sealed class InstallManifest
{
    [JsonPropertyName("app_name")]
    public string AppName { get; set; } = "Universal Media Downloader";

    [JsonPropertyName("version")]
    public string Version { get; set; } = "5.9.1";

    [JsonPropertyName("installed_utc")]
    public string InstalledUtc { get; set; } = string.Empty;

    [JsonPropertyName("platform")]
    public string Platform { get; set; } = string.Empty;

    [JsonPropertyName("scope")]
    public string Scope { get; set; } = "CurrentUser";

    [JsonPropertyName("install_directory")]
    public string InstallDirectory { get; set; } = string.Empty;

    [JsonPropertyName("executable_path")]
    public string ExecutablePath { get; set; } = string.Empty;

    [JsonPropertyName("setup_copy_path")]
    public string SetupCopyPath { get; set; } = string.Empty;

    [JsonPropertyName("user_data_directory")]
    public string UserDataDirectory { get; set; } = string.Empty;

    [JsonPropertyName("installed_files")]
    public List<string> InstalledFiles { get; set; } = new();

    [JsonPropertyName("created_shortcuts")]
    public List<string> CreatedShortcuts { get; set; } = new();

    [JsonPropertyName("registered_protocols")]
    public bool RegisteredProtocols { get; set; }

    [JsonPropertyName("registered_native_messaging")]
    public bool RegisteredNativeMessaging { get; set; }

    [JsonPropertyName("registered_uninstall_entry")]
    public bool RegisteredUninstallEntry { get; set; }
}

public sealed class SetupCliArguments
{
    public bool ShowHelp { get; init; }
    public bool Silent { get; init; }
    public SetupMode? Mode { get; init; }
    public InstallScope? Scope { get; init; }
    public string? InstallDirectory { get; init; }
    public bool? CreateDesktopShortcut { get; init; }
    public bool? CreateStartMenuShortcut { get; init; }
    public bool? RegisterProtocols { get; init; }
    public bool? RegisterNativeMessaging { get; init; }
    public bool? LaunchAfterInstall { get; init; }
    public bool RemoveUserData { get; init; }
    public bool AutoInstall { get; init; }
    public string? Language { get; init; }
    public List<string> ReplaceDirectories { get; init; } = new();

    public static SetupCliArguments Parse(string[]? args)
    {
        bool showHelp = false;
        bool silent = false;
        SetupMode? mode = null;
        InstallScope? scope = null;
        string? installDir = null;
        bool? desktop = null;
        bool? startMenu = null;
        bool? protocols = null;
        bool? nativeMessaging = null;
        bool? launch = null;
        bool removeData = false;
        bool autoInstall = false;
        string? language = null;
        var replaceDirs = new List<string>();

        if (args != null)
        {
            for (int i = 0; i < args.Length; i++)
            {
                var arg = (args[i] ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(arg)) continue;

                if (arg.Equals("--help", StringComparison.OrdinalIgnoreCase) || arg.Equals("-h", StringComparison.OrdinalIgnoreCase) || arg.Equals("/?", StringComparison.OrdinalIgnoreCase))
                {
                    showHelp = true;
                }
                else if (arg.Equals("--silent", StringComparison.OrdinalIgnoreCase) || arg.Equals("--unattended", StringComparison.OrdinalIgnoreCase) || arg.Equals("/S", StringComparison.OrdinalIgnoreCase))
                {
                    silent = true;
                }
                else if (arg.Equals("--uninstall", StringComparison.OrdinalIgnoreCase))
                {
                    mode = SetupMode.Uninstall;
                }
                else if (arg.Equals("--modify", StringComparison.OrdinalIgnoreCase) || arg.Equals("--repair", StringComparison.OrdinalIgnoreCase))
                {
                    mode = SetupMode.Repair;
                }
                else if (arg.Equals("--all-users", StringComparison.OrdinalIgnoreCase))
                {
                    scope = InstallScope.AllUsers;
                }
                else if (arg.Equals("--current-user", StringComparison.OrdinalIgnoreCase))
                {
                    scope = InstallScope.CurrentUser;
                }
                else if (arg.Equals("--no-desktop", StringComparison.OrdinalIgnoreCase) || arg.Equals("--no-desktop-shortcut", StringComparison.OrdinalIgnoreCase))
                {
                    desktop = false;
                }
                else if (arg.Equals("--no-start-menu", StringComparison.OrdinalIgnoreCase))
                {
                    startMenu = false;
                }
                else if (arg.Equals("--no-protocols", StringComparison.OrdinalIgnoreCase))
                {
                    protocols = false;
                }
                else if (arg.Equals("--native-messaging", StringComparison.OrdinalIgnoreCase))
                {
                    nativeMessaging = true;
                }
                else if (arg.Equals("--no-native-messaging", StringComparison.OrdinalIgnoreCase))
                {
                    nativeMessaging = false;
                }
                else if (arg.Equals("--launch", StringComparison.OrdinalIgnoreCase))
                {
                    launch = true;
                }
                else if (arg.Equals("--no-launch", StringComparison.OrdinalIgnoreCase))
                {
                    launch = false;
                }
                else if (arg.Equals("--remove-data", StringComparison.OrdinalIgnoreCase))
                {
                    removeData = true;
                }
                else if (arg.Equals("--auto-install", StringComparison.OrdinalIgnoreCase))
                {
                    autoInstall = true;
                }
                else if ((arg.Equals("--install-dir", StringComparison.OrdinalIgnoreCase) || arg.Equals("--dir", StringComparison.OrdinalIgnoreCase)) && i + 1 < args.Length)
                {
                    installDir = args[++i].Trim().Trim('"');
                }
                else if (arg.StartsWith("--install-dir=", StringComparison.OrdinalIgnoreCase))
                {
                    installDir = arg.Substring("--install-dir=".Length).Trim().Trim('"');
                }
                else if (arg.Equals("--lang", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    language = args[++i].Trim().ToLowerInvariant();
                }
                else if (arg.StartsWith("--lang=", StringComparison.OrdinalIgnoreCase))
                {
                    language = arg.Substring("--lang=".Length).Trim().ToLowerInvariant();
                }
                else if (arg.Equals("--replace-dir", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    var rd = args[++i].Trim().Trim('"');
                    if (!string.IsNullOrWhiteSpace(rd)) replaceDirs.Add(rd);
                }
            }
        }

        return new SetupCliArguments
        {
            ShowHelp = showHelp,
            Silent = silent,
            Mode = mode,
            Scope = scope,
            InstallDirectory = installDir,
            CreateDesktopShortcut = desktop,
            CreateStartMenuShortcut = startMenu,
            RegisterProtocols = protocols,
            RegisterNativeMessaging = nativeMessaging,
            LaunchAfterInstall = launch,
            RemoveUserData = removeData,
            AutoInstall = autoInstall,
            Language = language,
            ReplaceDirectories = replaceDirs,
        };
    }
}

public sealed class NativeMessagingManifest
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = "com.universaldownloader.coapp";

    [JsonPropertyName("description")]
    public string Description { get; set; } = "Universal Media Downloader Companion Host";

    [JsonPropertyName("path")]
    public string Path { get; set; } = string.Empty;

    [JsonPropertyName("type")]
    public string Type { get; set; } = "stdio";

    [JsonPropertyName("allowed_origins")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[]? AllowedOrigins { get; set; }

    [JsonPropertyName("allowed_extensions")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[]? AllowedExtensions { get; set; }
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(InstallManifest))]
[JsonSerializable(typeof(NativeMessagingManifest))]
internal partial class SetupJsonContext : JsonSerializerContext
{
}
