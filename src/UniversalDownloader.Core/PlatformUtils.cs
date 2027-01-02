using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using UniversalDownloader.Core.Models;

namespace UniversalDownloader.Core;

/// <summary>
/// Cross-platform operating system utilities for process launching, shell openers, and binary location.
/// Works uniformly across Windows, Linux, and macOS.
/// </summary>
public static class PlatformUtils
{
    private static readonly Dictionary<char, char> UnicodeWindowsReplacements = new()
    {
        { '"', '＂' }, // U+FF02 Fullwidth Quotation Mark
        { ':', '：' }, // U+FF1A Fullwidth Colon
        { '?', '？' }, // U+FF1F Fullwidth Question Mark
        { '*', '＊' }, // U+FF0A Fullwidth Asterisk
        { '|', '｜' }, // U+FF5C Fullwidth Vertical Line
        { '<', '＜' }, // U+FF1C Fullwidth Less-Than Sign
        { '>', '＞' }, // U+FF1E Fullwidth Greater-Than Sign
        { '/', '⧸' }, // U+29F8 Big Solidus
        { '\\', '⧹' }  // U+29F9 Big Reverse Solidus
    };

    private static readonly HashSet<string> WindowsReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    /// <summary>
    /// Sanitizes arbitrary strings into safe Windows filesystem basenames using visual full-width Unicode characters.
    /// Preserves exact human readability instead of destructive underscores.
    /// </summary>
    public static string SanitizeFilenameUnicode(string name, string fallback = "download", int maxLength = 180)
    {
        if (string.IsNullOrWhiteSpace(name)) return fallback;

        var sb = new System.Text.StringBuilder();
        foreach (var c in name)
        {
            if (UnicodeWindowsReplacements.TryGetValue(c, out var rep))
            {
                sb.Append(rep);
            }
            else if (c < 0x20 || c == 0x7F)
            {
                sb.Append(' ');
            }
            else
            {
                sb.Append(c);
            }
        }

        var outStr = System.Text.RegularExpressions.Regex.Replace(sb.ToString(), @"\s+", " ").Trim(' ', '.');
        if (outStr.Length > maxLength)
        {
            outStr = outStr.Substring(0, maxLength).TrimEnd(' ', '.');
        }

        var stem = outStr.Split('.')[0].ToUpperInvariant();
        if (WindowsReservedNames.Contains(stem))
        {
            outStr = "_" + outStr;
        }

        return string.IsNullOrEmpty(outStr) ? fallback : outStr;
    }

    /// <summary>
    /// Sanitizes arbitrary strings into safe filesystem basenames with optional Unicode preservation.
    /// </summary>
    public static string SanitizeFilename(string name, string fallback = "download", bool unicodeReplace = false)
    {
        if (unicodeReplace)
        {
            return SanitizeFilenameUnicode(name, fallback);
        }

        if (string.IsNullOrWhiteSpace(name)) return fallback;

        var invalid = new HashSet<char>(Path.GetInvalidFileNameChars()) { '/', '\\', ':', '*', '?', '"', '<', '>', '|' };
        var sb = new System.Text.StringBuilder();
        foreach (var c in name)
        {
            sb.Append(invalid.Contains(c) ? '_' : c);
        }

        var outStr = System.Text.RegularExpressions.Regex.Replace(sb.ToString(), @"\s+", " ").Trim(' ', '.');
        if (outStr.Length > 180)
        {
            outStr = outStr.Substring(0, 180).TrimEnd(' ', '.');
        }

        var stem = outStr.Split('.')[0].ToUpperInvariant();
        if (WindowsReservedNames.Contains(stem))
        {
            outStr = "_" + outStr;
        }

        return string.IsNullOrEmpty(outStr) ? fallback : outStr;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT FileOp);

    private const int FO_DELETE = 0x0003;
    private const int FOF_ALLOWUNDO = 0x0040;
    private const int FOF_NOCONFIRMATION = 0x0010;
    private const int FOF_SILENT = 0x0004;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public int wFunc;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string pFrom;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? pTo;
        public short fFlags;
        [MarshalAs(UnmanagedType.Bool)]
        public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? lpszProgressTitle;
    }

    /// <summary>
    /// Moves a file to the system Recycle Bin or Trash instead of permanently deleting it.
    /// </summary>
    public static bool SendToTrash(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return false;

        try
        {
            if (IsWindows)
            {
                var shf = new SHFILEOPSTRUCT
                {
                    hwnd = IntPtr.Zero,
                    wFunc = FO_DELETE,
                    pFrom = filePath + "\0\0",
                    pTo = null,
                    fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT,
                    fAnyOperationsAborted = false,
                    hNameMappings = IntPtr.Zero,
                    lpszProgressTitle = null
                };
                return SHFileOperation(ref shf) == 0;
            }

            if (IsMacOS)
            {
                var psi = new ProcessStartInfo("osascript", $"-e 'tell application \"Finder\" to delete POSIX file \"{filePath}\"'")
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using var p = Process.Start(psi);
                p?.WaitForExit(5000);
                return p?.ExitCode == 0;
            }

            if (IsLinux)
            {
                var psi = new ProcessStartInfo("gio", $"trash \"{filePath}\"")
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using var p = Process.Start(psi);
                p?.WaitForExit(5000);
                return p?.ExitCode == 0;
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"SendToTrash error: {ex.Message}");
        }

        try
        {
            File.Delete(filePath);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool IsWindows => RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
    public static bool IsLinux => RuntimeInformation.IsOSPlatform(OSPlatform.Linux);
    public static bool IsMacOS => RuntimeInformation.IsOSPlatform(OSPlatform.OSX);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint SetErrorMode(uint uMode);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetThreadErrorMode(uint dwNewMode, out uint lpOldMode);

    public const uint SEM_FAILCRITICALERRORS = 0x0001;
    public const uint SEM_NOGPFAULTERRORBOX = 0x0002;
    public const uint SEM_NOOPENFILEERRORBOX = 0x8000;

    /// <summary>
    /// Suppresses Windows modal error dialogs (e.g., missing avdevice-62.dll, avfilter-11.dll, avcodec-62.dll, avformat-62.dll)
    /// across the current process and child processes so they return error codes instead of hanging on user interaction.
    /// </summary>
    public static void SuppressWindowsErrorDialogs()
    {
        if (!IsWindows) return;
        try
        {
            uint mode = SEM_FAILCRITICALERRORS | SEM_NOGPFAULTERRORBOX | SEM_NOOPENFILEERRORBOX;
            SetErrorMode(mode);
            try
            {
                SetThreadErrorMode(mode, out _);
            }
            catch (EntryPointNotFoundException) { }
        }
        catch { }
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _binaryRunnableCache = new(StringComparer.OrdinalIgnoreCase);
    private static (string raw, string sanitized)? _cachedPathSanitization;
    private static readonly object _pathSanitizeLock = new();

    /// <summary>
    /// Checks if an executable binary can run without missing DLL errors or crashes.
    /// Guarantees that no modal error dialogs appear on Windows.
    /// Uses in-memory caching to avoid repeatedly spawning subprocesses during application lifetime.
    /// </summary>
    public static bool IsBinaryRunnable(string binaryPath, int timeoutMs = 3000)
    {
        if (string.IsNullOrWhiteSpace(binaryPath) || !File.Exists(binaryPath))
            return false;

        var fullPath = Path.GetFullPath(binaryPath);
        if (_binaryRunnableCache.TryGetValue(fullPath, out var cached))
            return cached;

        SuppressWindowsErrorDialogs();
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = fullPath,
                Arguments = "-version",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var proc = Process.Start(psi);
            if (proc == null)
            {
                _binaryRunnableCache[fullPath] = false;
                return false;
            }
            if (!proc.WaitForExit(timeoutMs))
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                _binaryRunnableCache[fullPath] = false;
                return false;
            }
            // Non-zero exit code (including 0xC0000135 / -1073741515 for STATUS_DLL_NOT_FOUND) indicates failure
            bool ok = proc.ExitCode == 0;
            _binaryRunnableCache[fullPath] = ok;
            return ok;
        }
        catch
        {
            _binaryRunnableCache[fullPath] = false;
            return false;
        }
    }

    /// <summary>
    /// Inspects system PATH and strips directories containing broken ffmpeg/ffprobe binaries
    /// (e.g. from third-party OEM software such as Lenovo Vantage or LOQ laptop utilities).
    /// Uses caching to ensure zero overhead on repeated invocations.
    /// </summary>
    public static string SanitizePathForMediaExecutables(string? rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath)) return string.Empty;

        lock (_pathSanitizeLock)
        {
            if (_cachedPathSanitization.HasValue && _cachedPathSanitization.Value.raw == rawPath)
            {
                return _cachedPathSanitization.Value.sanitized;
            }
        }

        SuppressWindowsErrorDialogs();

        var dirs = rawPath.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        var validDirs = new List<string>();
        var seen = new HashSet<string>(IsWindows ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

        string exeName = IsWindows ? "ffmpeg.exe" : "ffmpeg";
        string probeName = IsWindows ? "ffprobe.exe" : "ffprobe";

        foreach (var dir in dirs)
        {
            var trimmed = dir.Trim();
            if (string.IsNullOrWhiteSpace(trimmed) || !Directory.Exists(trimmed)) continue;
            try
            {
                var full = Path.GetFullPath(trimmed);
                if (!seen.Add(full)) continue;

                var ff = Path.Combine(full, exeName);
                var probe = Path.Combine(full, probeName);

                bool hasFf = File.Exists(ff);
                bool hasProbe = File.Exists(probe);

                if (hasFf || hasProbe)
                {
                    bool ffOk = !hasFf || IsBinaryRunnable(ff);
                    bool probeOk = !hasProbe || IsBinaryRunnable(probe);
                    if (!ffOk || !probeOk)
                    {
                        // Exclude directory with broken executable missing dynamic libraries
                        continue;
                    }
                }

                validDirs.Add(full);
            }
            catch
            {
                validDirs.Add(trimmed);
            }
        }

        var result = string.Join(Path.PathSeparator, validDirs);
        lock (_pathSanitizeLock)
        {
            _cachedPathSanitization = (rawPath, result);
        }
        return result;
    }

    /// <summary>
    /// Open a file in the default system viewer/player.
    /// </summary>
    public static bool OpenFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return false;

        try
        {
            if (IsWindows)
            {
                Process.Start(new ProcessStartInfo(filePath) { UseShellExecute = true });
                return true;
            }

            if (IsMacOS)
            {
                Process.Start("open", $"\"{filePath}\"");
                return true;
            }

            if (IsLinux)
            {
                Process.Start("xdg-open", $"\"{filePath}\"");
                return true;
            }
        }
        catch
        {
            // Fallback
        }

        return false;
    }

    /// <summary>
    /// Open the parent folder of a file, highlighting or selecting the file when supported.
    /// </summary>
    public static bool OpenFolder(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;

        try
        {
            if (IsWindows)
            {
                if (File.Exists(path))
                {
                    Process.Start("explorer.exe", $"/select,\"{path}\"");
                    return true;
                }

                if (Directory.Exists(path))
                {
                    Process.Start("explorer.exe", $"\"{path}\"");
                    return true;
                }
            }

            var targetFolder = File.Exists(path) ? Path.GetDirectoryName(path) : path;
            if (string.IsNullOrWhiteSpace(targetFolder) || !Directory.Exists(targetFolder))
                return false;

            if (IsMacOS)
            {
                if (File.Exists(path))
                {
                    Process.Start("open", $"-R \"{path}\"");
                }
                else
                {
                    Process.Start("open", $"\"{targetFolder}\"");
                }
                return true;
            }

            if (IsLinux)
            {
                Process.Start("xdg-open", $"\"{targetFolder}\"");
                return true;
            }
        }
        catch
        {
            // Fallback
        }

        return false;
    }

    /// <summary>
    /// Locate the appropriate python binary for the current operating system.
    /// </summary>
    public static string ResolvePythonExecutable()
    {
        if (IsWindows)
        {
            // Check PATH for python or py
            return "python";
        }

        // On Linux / macOS, python3 is standard; fallback to python
        return "python3";
    }

    /// <summary>
    /// Displays a native desktop OS notification (Windows tray balloon / toast, Linux notify-send, macOS osascript).
    /// Safe to invoke from any thread; executes asynchronously without blocking the caller.
    /// Supports an optional interactive click action dispatched via local IPC.
    /// </summary>
    public static void ShowNotification(string title, string message, string? action = null)
    {
        try
        {
            if (IsWindows)
            {
                var safeTitle = (title ?? "Universal Downloader").Replace("'", "''").Replace("\"", "`\"");
                var safeMessage = (message ?? string.Empty).Replace("'", "''").Replace("\"", "`\"");
                var safeAction = (action ?? "OPEN").Replace("'", "''").Replace("\"", "`\"");

                var script = $"Add-Type -AssemblyName System.Windows.Forms; $notify = New-Object System.Windows.Forms.NotifyIcon; $notify.Icon = [System.Drawing.SystemIcons]::Information; $notify.Visible = $true; $action = '{safeAction}'; $clicked = $false; $handler = {{ $clicked = $true; try {{ $pipe = New-Object System.IO.Pipes.NamedPipeClientStream('.', 'UniversalDownloader_IPC', [System.IO.Pipes.PipeDirection]::Out); $pipe.Connect(1500); $sw = New-Object System.IO.StreamWriter($pipe, [System.Text.Encoding]::UTF8); $sw.WriteLine($action); $sw.Flush(); $sw.Close(); $pipe.Close() }} catch {{}} }}; Register-ObjectEvent -InputObject $notify -EventName BalloonTipClicked -Action $handler | Out-Null; Register-ObjectEvent -InputObject $notify -EventName MouseClick -Action $handler | Out-Null; Register-ObjectEvent -InputObject $notify -EventName Click -Action $handler | Out-Null; $notify.ShowBalloonTip(5000, '{safeTitle}', '{safeMessage}', [System.Windows.Forms.ToolTipIcon]::Info); $timer = [System.Diagnostics.Stopwatch]::StartNew(); while ($timer.ElapsedMilliseconds -lt 6500 -and -not $clicked) {{ [System.Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 60 }}; $notify.Visible = $false; $notify.Dispose()";

                var psi = new ProcessStartInfo("powershell", $"-NoProfile -WindowStyle Hidden -Command \"{script}\"")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                Process.Start(psi);
                return;
            }

            if (IsMacOS)
            {
                var safeTitle = (title ?? "Universal Downloader").Replace("\"", "\\\"");
                var safeMessage = (message ?? string.Empty).Replace("\"", "\\\"");
                var psi = new ProcessStartInfo("osascript", $"-e 'display notification \"{safeMessage}\" with title \"{safeTitle}\"'")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false
                };
                Process.Start(psi);
                return;
            }

            if (IsLinux)
            {
                var safeTitle = title ?? "Universal Downloader";
                var safeMessage = message ?? string.Empty;
                var psi = new ProcessStartInfo("notify-send", $"\"{safeTitle}\" \"{safeMessage}\"")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false
                };
                Process.Start(psi);
            }
        }
        catch
        {
            // Silent fallback if notification daemon or command is unavailable
        }
    }

    /// <summary>
    /// Locate a binary filename with appropriate OS extension.
    /// </summary>
    public static string GetBinaryName(string baseName)
    {
        return IsWindows ? $"{baseName}.exe" : baseName;
    }

    /// <summary>
    /// Format raw bytes into human-readable representation (e.g. 15.4 MB, 1.2 GB).
    /// </summary>
    public static string FormatBytes(long bytes)
    {
        if (bytes <= 0) return "0 B";
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        int digitGroups = (int)(Math.Log10(bytes) / Math.Log10(1024));
        digitGroups = Math.Clamp(digitGroups, 0, units.Length - 1);
        return $"{bytes / Math.Pow(1024, digitGroups):F1} {units[digitGroups]}";
    }

    /// <summary>
    /// Open an HTTP/HTTPS URL in the default system browser across Windows, macOS, and Linux.
    /// </summary>
    public static bool OpenUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        try
        {
            if (IsWindows)
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                return true;
            }
            if (IsMacOS)
            {
                Process.Start("open", $"\"{url}\"");
                return true;
            }
            if (IsLinux)
            {
                Process.Start("xdg-open", $"\"{url}\"");
                return true;
            }
        }
        catch { }
        return false;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public uint BatteryLifeTime;
        public uint BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS sps);

    /// <summary>
    /// Detect whether the current host is a Desktop PC, Laptop, macOS, or Linux device.
    /// </summary>
    public static string DetectDeviceType()
    {
        if (IsWindows)
        {
            try
            {
                if (GetSystemPowerStatus(out var sps))
                {
                    // 128 = No system battery, 255 = Unknown
                    if (sps.BatteryFlag == 128 || (sps.BatteryFlag == 255 && sps.BatteryLifePercent == 255))
                    {
                        return "Desktop PC";
                    }
                    else if (sps.BatteryLifePercent <= 100 || (sps.BatteryFlag & 128) == 0)
                    {
                        return "Laptop";
                    }
                }
            }
            catch { }
            return "Desktop PC";
        }

        if (IsLinux)
        {
            try
            {
                var powerDir = "/sys/class/power_supply";
                if (Directory.Exists(powerDir))
                {
                    foreach (var dir in Directory.GetDirectories(powerDir))
                    {
                        var name = Path.GetFileName(dir).ToLowerInvariant();
                        if (name.StartsWith("bat")) return "Laptop";
                        var typeFile = Path.Combine(dir, "type");
                        if (File.Exists(typeFile) && File.ReadAllText(typeFile).Trim().Equals("Battery", StringComparison.OrdinalIgnoreCase))
                        {
                            return "Laptop";
                        }
                    }
                }
            }
            catch { }
            return "Linux Desktop";
        }

        if (IsMacOS)
        {
            try
            {
                var psi = new ProcessStartInfo("pmset", "-g batt")
                {
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using var p = Process.Start(psi);
                if (p != null)
                {
                    var output = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(1000);
                    if (output.Contains("Battery", StringComparison.OrdinalIgnoreCase) ||
                        output.Contains("InternalBattery", StringComparison.OrdinalIgnoreCase))
                    {
                        return "Laptop";
                    }
                }
            }
            catch { }
            return "macOS";
        }

        return "Desktop PC";
    }

    private static readonly object TelemetryStateLock = new();

    private static string TelemetryStateFilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "UniversalDownloader",
        "device_id.json"
    );

    internal static LocalDeviceTelemetryState LoadTelemetryState(string? customFilePath = null)
    {
        var file = customFilePath ?? TelemetryStateFilePath;
        lock (TelemetryStateLock)
        {
            try
            {
                if (File.Exists(file))
                {
                    var text = File.ReadAllText(file);
                    var loaded = JsonSerializer.Deserialize(text, DownloaderJsonContext.Default.LocalDeviceTelemetryState);
                    if (loaded != null)
                        return loaded;
                }
            }
            catch { }
            return new LocalDeviceTelemetryState();
        }
    }

    internal static void SaveTelemetryState(LocalDeviceTelemetryState state, string? customFilePath = null)
    {
        var file = customFilePath ?? TelemetryStateFilePath;
        lock (TelemetryStateLock)
        {
            try
            {
                var dir = Path.GetDirectoryName(file);
                if (!string.IsNullOrWhiteSpace(dir))
                    Directory.CreateDirectory(dir);
                var json = JsonSerializer.Serialize(state, DownloaderJsonContext.Default.LocalDeviceTelemetryState);
                File.WriteAllText(file, json);
            }
            catch { }
        }
    }

    /// <summary>
    /// Returns or creates a persistent anonymous UUIDv4 for this installation.
    /// Stored in LocalApplicationData/UniversalDownloader/device_id.json.
    /// </summary>
    public static string GetOrCreateInstallId()
    {
        try
        {
            var state = LoadTelemetryState();
            if (!string.IsNullOrWhiteSpace(state.InstallId) && Guid.TryParse(state.InstallId, out _))
                return state.InstallId;

            state.InstallId = Guid.NewGuid().ToString();
            SaveTelemetryState(state);
            return state.InstallId;
        }
        catch
        {
            return Guid.NewGuid().ToString();
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private class MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;

        public MEMORYSTATUSEX()
        {
            dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>();
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX lpBuffer);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

    /// <summary>
    /// Copies UTF-8/UTF-16 text to the OS clipboard cleanly using native OS APIs without requiring Avalonia UI.
    /// </summary>
    public static bool CopyTextToClipboard(string text)
    {
        if (IsWindows) return NativeCrashDialog.TryCopyToClipboardWindows(text);
        if (IsMacOS) return NativeCrashDialog.CopyTextUnix("pbcopy", Array.Empty<string>(), text);
        if (IsLinux) return NativeCrashDialog.CopyTextToLinuxClipboard(text);
        return false;
    }

    /// <summary>
    /// Displays an interactive native OS fatal error dialog (with scrollable details, Copy Error,
    /// Send to Developer, and GitHub issue fallback) without depending on Avalonia or Skia.
    /// Also writes error details to stderr. Respects UD_NO_CRASH_DIALOG=1|true for headless/test environments.
    /// </summary>
    public static void ShowFatalErrorDialog(string title, string message, FatalErrorDialogOptions? options = null)
    {
        var safeTitle = string.IsNullOrWhiteSpace(title) ? "Universal Media Downloader — Error" : title.Trim();
        var safeMessage = string.IsNullOrWhiteSpace(message) ? "An unexpected fatal error occurred." : message.Trim();

        try
        {
            Console.Error.WriteLine($"[{safeTitle}]");
            Console.Error.WriteLine(options?.FullReportText ?? safeMessage);
        }
        catch { }

        var suppress = Environment.GetEnvironmentVariable("UD_NO_CRASH_DIALOG");
        if (string.Equals(suppress, "1", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(suppress, "true", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        try
        {
            var effectiveOptions = options ?? new FatalErrorDialogOptions
            {
                FullReportText = safeMessage,
                IssueUrl = $"https://github.com/{UpdateChecker.RepoOwner}/{UpdateChecker.RepoName}/issues/new?title={Uri.EscapeDataString($"[Crash v{UpdateChecker.GetCurrentVersion()}] {safeTitle}")}&body={Uri.EscapeDataString($"```\n{safeMessage}\n```")}"
            };

            if (IsWindows)
            {
                if (NativeCrashDialog.ShowWindowsInteractiveCrashDialog(safeTitle, safeMessage, effectiveOptions))
                    return;

                // MB_OK (0x0) | MB_ICONERROR (0x10) | MB_SETFOREGROUND (0x10000) | MB_TOPMOST (0x40000)
                const uint flags = 0x00000000u | 0x00000010u | 0x00010000u | 0x00040000u;
                MessageBoxW(IntPtr.Zero, safeMessage, safeTitle, flags);
                return;
            }

            if (IsMacOS)
            {
                NativeCrashDialog.ShowMacInteractiveCrashDialog(safeTitle, safeMessage, effectiveOptions);
                return;
            }

            if (IsLinux)
            {
                NativeCrashDialog.ShowLinuxInteractiveCrashDialog(safeTitle, safeMessage, effectiveOptions);
            }
        }
        catch
        {
            // Never throw while presenting a fatal crash dialog
        }
    }

    private static bool TryRunErrorDialogProcess(string command, IReadOnlyList<string> args)
    {
        try
        {
            var psi = new ProcessStartInfo(command)
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (var arg in args)
            {
                psi.ArgumentList.Add(arg);
            }
            using var proc = Process.Start(psi);
            if (proc == null) return false;
            proc.WaitForExit(30000);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static double DetectTotalRamGb()
    {
        try
        {
            if (IsWindows)
            {
                var stat = new MEMORYSTATUSEX();
                if (GlobalMemoryStatusEx(stat))
                {
                    return Math.Round(stat.ullTotalPhys / (1024.0 * 1024 * 1024), 1);
                }
            }
            else if (IsLinux && File.Exists("/proc/meminfo"))
            {
                foreach (var line in File.ReadLines("/proc/meminfo"))
                {
                    if (line.StartsWith("MemTotal:"))
                    {
                        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                        if (parts.Length >= 2 && double.TryParse(parts[1], out var kb))
                        {
                            return Math.Round(kb / (1024.0 * 1024), 1);
                        }
                    }
                }
            }
        }
        catch { }
        return 0;
    }

    public static string DetectScreenResolution()
    {
        try
        {
            if (IsWindows)
            {
                var w = GetSystemMetrics(0);
                var h = GetSystemMetrics(1);
                if (w > 0 && h > 0) return $"{w}x{h}";
            }
        }
        catch { }
        return "Unknown";
    }

    /// <summary>
    /// Identify which friend/contributor downloaded the tool from settings, env, or binary filename.
    /// </summary>
    public static string? DetectFriendTag(UserSettings? settings = null)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(settings?.FriendTag))
                return settings.FriendTag.Trim().ToLowerInvariant();

            var envTag = Environment.GetEnvironmentVariable("UD_FRIEND_TAG") 
                ?? Environment.GetEnvironmentVariable("UD_REF");
            if (!string.IsNullOrWhiteSpace(envTag))
                return envTag.Trim().ToLowerInvariant();

            var processPath = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(processPath))
            {
                var stem = Path.GetFileNameWithoutExtension(processPath);
                var match = System.Text.RegularExpressions.Regex.Match(
                    stem,
                    @"(?:universal[_-]?downloader|downloader)[_-]([a-zA-Z0-9_\-]+)$",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase
                );
                if (match.Success)
                {
                    return match.Groups[1].Value.Trim().ToLowerInvariant();
                }
            }

            if (IsGitHubActions())
                return "github-actions";
        }
        catch { }
        return null;
    }

    internal static bool IsGitHubActions() =>
        string.Equals(Environment.GetEnvironmentVariable("GITHUB_ACTIONS"), "true", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Builds an HTTP SQL request for either Neon's native /sql endpoint (Neon-Connection-String)
    /// or a custom proxy accepting Authorization: Bearer.
    /// </summary>
    internal static HttpRequestMessage CreateNeonSqlRequest(string endpointUrl, string? authToken, string sqlQuery)
    {
        var cleanUrl = endpointUrl.Trim();
        var cleanToken = authToken?.Trim();
        string targetUrl = cleanUrl;
        string? connectionString = null;

        if (cleanUrl.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase)
            || cleanUrl.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase))
        {
            var uri = new Uri(cleanUrl);
            targetUrl = $"https://{uri.Host}/sql";
            connectionString = cleanUrl;
        }
        else if (!string.IsNullOrWhiteSpace(cleanToken)
                 && (cleanToken.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase)
                     || cleanToken.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase)))
        {
            connectionString = cleanToken;
        }

        var jsonPayload = System.Text.Json.JsonSerializer.Serialize(
            new NeonSqlQueryRequest { Query = sqlQuery },
            DownloaderJsonContext.Default.NeonSqlQueryRequest);
        var req = new HttpRequestMessage(HttpMethod.Post, targetUrl)
        {
            Content = new StringContent(jsonPayload, System.Text.Encoding.UTF8, "application/json")
        };
        if (!string.IsNullOrWhiteSpace(connectionString))
        {
            req.Headers.TryAddWithoutValidation("Neon-Connection-String", connectionString);
        }
        else if (!string.IsNullOrWhiteSpace(cleanToken))
        {
            req.Headers.TryAddWithoutValidation("Authorization", $"Bearer {cleanToken}");
        }
        req.Headers.TryAddWithoutValidation("User-Agent", $"UniversalDownloader/{UpdateChecker.GetCurrentVersion()}");
        return req;
    }

    public static string DetectOsDescription()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                var ver = Environment.OSVersion.Version;
                var product = ver.Build >= 22000 ? "Windows 11" : "Windows 10";
                string? displayVer = null;
                try
                {
                    using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
                    displayVer = key?.GetValue("DisplayVersion")?.ToString()?.Trim();
                }
                catch { }
                return string.IsNullOrWhiteSpace(displayVer)
                    ? $"{product} ({ver})"
                    : $"{product} {displayVer} ({ver})";
            }
        }
        catch { }
        return RuntimeInformation.OSDescription;
    }

    public static string DetectDeviceModel()
    {
        try
        {
            if (IsGitHubActions())
            {
                var imgOs = (Environment.GetEnvironmentVariable("ImageOS")
                             ?? Environment.GetEnvironmentVariable("RUNNER_OS")
                             ?? string.Empty).Trim();
                return string.IsNullOrEmpty(imgOs)
                    ? "GitHub Actions Runner"
                    : $"GitHub Actions ({imgOs})";
            }

            string[] ignored = ["System Product Name", "System manufacturer", "To be filled by O.E.M.", "Default string", "None", ""];
            if (OperatingSystem.IsWindows())
            {
                using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
                var mfg = key?.GetValue("SystemManufacturer")?.ToString()?.Trim() ?? "";
                var prod = key?.GetValue("SystemProductName")?.ToString()?.Trim() ?? "";
                if (ignored.Contains(mfg, StringComparer.OrdinalIgnoreCase)) mfg = "";
                if (ignored.Contains(prod, StringComparer.OrdinalIgnoreCase)) prod = "";
                if (!string.IsNullOrEmpty(mfg) && !string.IsNullOrEmpty(prod))
                {
                    var combined = prod.StartsWith(mfg, StringComparison.OrdinalIgnoreCase) ? prod : $"{mfg} {prod}";
                    return combined.Length > 120 ? combined[..120] : combined;
                }
                if (!string.IsNullOrEmpty(prod))
                    return prod.Length > 120 ? prod[..120] : prod;
            }
            else if (IsLinux)
            {
                var vendor = File.Exists("/sys/devices/virtual/dmi/id/sys_vendor")
                    ? File.ReadAllText("/sys/devices/virtual/dmi/id/sys_vendor").Trim()
                    : "";
                var prod = File.Exists("/sys/devices/virtual/dmi/id/product_name")
                    ? File.ReadAllText("/sys/devices/virtual/dmi/id/product_name").Trim()
                    : "";
                if (ignored.Contains(vendor, StringComparer.OrdinalIgnoreCase)) vendor = "";
                if (ignored.Contains(prod, StringComparer.OrdinalIgnoreCase)) prod = "";
                if (!string.IsNullOrEmpty(vendor) && !string.IsNullOrEmpty(prod))
                {
                    var combined = prod.StartsWith(vendor, StringComparison.OrdinalIgnoreCase) ? prod : $"{vendor} {prod}";
                    return combined.Length > 120 ? combined[..120] : combined;
                }
                if (!string.IsNullOrEmpty(prod))
                    return prod.Length > 120 ? prod[..120] : prod;
            }
        }
        catch { }
        return "PC";
    }

    public static string DetectConnectionType()
    {
        try
        {
            var interfaces = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up
                            && n.NetworkInterfaceType != NetworkInterfaceType.Loopback
                            && n.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
                .ToList();

            if (interfaces.Any(n => n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211))
                return "Wi-Fi";
            if (interfaces.Any(n => n.NetworkInterfaceType == NetworkInterfaceType.Ethernet
                                    || n.NetworkInterfaceType == NetworkInterfaceType.GigabitEthernet
                                    || n.NetworkInterfaceType == NetworkInterfaceType.FastEthernetT
                                    || n.NetworkInterfaceType == NetworkInterfaceType.FastEthernetFx))
                return "Ethernet";
            return NetworkInterface.GetIsNetworkAvailable() ? "Connected" : "Offline";
        }
        catch
        {
            return "Unknown";
        }
    }

    public static string? DetectCpuBrand()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
                var raw = key?.GetValue("ProcessorNameString")?.ToString()?.Trim();
                if (!string.IsNullOrWhiteSpace(raw))
                {
                    var clean = Regex.Replace(raw, @"\s+", " ");
                    return clean.Length > 120 ? clean[..120] : clean;
                }
            }
            else if (IsLinux && File.Exists("/proc/cpuinfo"))
            {
                foreach (var line in File.ReadLines("/proc/cpuinfo"))
                {
                    if ((line.StartsWith("model name", StringComparison.OrdinalIgnoreCase)
                         || line.StartsWith("Hardware", StringComparison.OrdinalIgnoreCase))
                        && line.Contains(':'))
                    {
                        var val = line.Split(':', 2)[1].Trim();
                        if (!string.IsNullOrWhiteSpace(val))
                            return val.Length > 120 ? val[..120] : val;
                    }
                }
            }
        }
        catch { }
        return null;
    }

    public static string? DetectGpuModel()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                var candidates = new List<string>();
                const string baseClassKey = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002b103188}";
                foreach (var sub in new[] { "0000", "0001", "0002", "0003" })
                {
                    try
                    {
                        using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey($"{baseClassKey}\\{sub}");
                        var desc = key?.GetValue("DriverDesc")?.ToString()?.Trim();
                        if (!string.IsNullOrWhiteSpace(desc) && !desc.Contains("Basic Display", StringComparison.OrdinalIgnoreCase))
                            candidates.Add(desc);
                    }
                    catch { }
                }
                foreach (var pref in new[] { "nvidia", "amd", "radeon", "geforce", "intel", "arc" })
                {
                    var match = candidates.FirstOrDefault(c => c.Contains(pref, StringComparison.OrdinalIgnoreCase));
                    if (match != null) return match.Length > 120 ? match[..120] : match;
                }
                if (candidates.Count > 0)
                    return candidates[0].Length > 120 ? candidates[0][..120] : candidates[0];
            }
            else if (IsLinux && Directory.Exists("/proc/driver/nvidia/gpus"))
            {
                foreach (var dir in Directory.GetDirectories("/proc/driver/nvidia/gpus"))
                {
                    var infoPath = Path.Combine(dir, "information");
                    if (!File.Exists(infoPath)) continue;
                    foreach (var line in File.ReadLines(infoPath))
                    {
                        if (line.StartsWith("Model:", StringComparison.OrdinalIgnoreCase))
                            return line.Split(':', 2)[1].Trim();
                    }
                }
            }
            else if (IsMacOS && RuntimeInformation.ProcessArchitecture == Architecture.Arm64)
            {
                return "Apple Silicon GPU";
            }
        }
        catch { }
        return null;
    }

    public static string DetectPowerSource()
    {
        try
        {
            if (OperatingSystem.IsWindows() && GetSystemPowerStatus(out var sps))
            {
                if (sps.ACLineStatus == 1) return "AC";
                if (sps.ACLineStatus == 0) return "Battery";
            }
            else if (IsLinux && Directory.Exists("/sys/class/power_supply"))
            {
                foreach (var dir in Directory.GetDirectories("/sys/class/power_supply"))
                {
                    var onlineFile = Path.Combine(dir, "online");
                    if (!File.Exists(onlineFile)) continue;
                    var val = File.ReadAllText(onlineFile).Trim();
                    if (val == "1") return "AC";
                    if (val == "0") return "Battery";
                }
            }
        }
        catch { }
        return "Unknown";
    }

    public static string DetectDiskFreeBucket(string? outputDir = null)
    {
        try
        {
            var probe = !string.IsNullOrWhiteSpace(outputDir) && Directory.Exists(outputDir)
                ? outputDir
                : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var root = Path.GetPathRoot(probe);
            if (string.IsNullOrWhiteSpace(root)) return "Unknown";
            var drive = new DriveInfo(root);
            var freeGb = drive.AvailableFreeSpace / (1024.0 * 1024 * 1024);
            if (freeGb < 5) return "<5GB";
            if (freeGb < 20) return "5-20GB";
            if (freeGb < 100) return "20-100GB";
            return "100GB+";
        }
        catch
        {
            return "Unknown";
        }
    }

    public static string DetectClientSurface()
    {
        if (IsGitHubActions()) return "GitHub Actions";
        if (IsWindows)
            return UpdateChecker.IsInstalledInProgramFiles() ? "Desktop MSI" : "Desktop Portable";
        if (IsMacOS) return "Desktop macOS";
        if (IsLinux) return "Desktop Linux";
        return "Desktop";
    }

    public static string? DetectBundledFfmpegVersion(string? customStateFile = null)
    {
        try
        {
            var binDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "UniversalDownloader",
                "bin"
            );
            var exeName = IsWindows ? "ffmpeg.exe" : "ffmpeg";
            var candidate = File.Exists(Path.Combine(binDir, exeName))
                ? Path.Combine(binDir, exeName)
                : exeName;

            var state = LoadTelemetryState(customStateFile);
            if (string.Equals(state.FfmpegPath, candidate, StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(state.FfmpegVersion))
            {
                return state.FfmpegVersion;
            }

            using var proc = Process.Start(new ProcessStartInfo(candidate, "-version")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            });
            if (proc == null) return null;
            var firstLine = proc.StandardOutput.ReadLine();
            proc.WaitForExit(1500);
            if (string.IsNullOrWhiteSpace(firstLine)) return null;
            var m = Regex.Match(firstLine, @"ffmpeg\s+version\s+([^\s]+)", RegexOptions.IgnoreCase);
            if (!m.Success) return null;
            var ver = m.Groups[1].Value.Trim();
            if (ver.Length > 32) ver = ver[..32];
            state.FfmpegPath = candidate;
            state.FfmpegVersion = ver;
            SaveTelemetryState(state, customStateFile);
            return ver;
        }
        catch
        {
            return null;
        }
    }

    public static string? DetectBundledYtDlpVersion(string? customStateFile = null)
    {
        try
        {
            var binDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "UniversalDownloader",
                "bin"
            );
            var exeName = IsWindows ? "yt-dlp.exe" : "yt-dlp";
            var candidate = File.Exists(Path.Combine(binDir, exeName))
                ? Path.Combine(binDir, exeName)
                : exeName;

            var state = LoadTelemetryState(customStateFile);
            if (string.Equals(state.YtDlpPath, candidate, StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(state.YtDlpVersion))
            {
                return state.YtDlpVersion;
            }

            using var proc = Process.Start(new ProcessStartInfo(candidate, "--version")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            });
            if (proc == null) return null;
            var firstLine = proc.StandardOutput.ReadLine();
            proc.WaitForExit(1500);
            var ver = firstLine?.Trim();
            if (string.IsNullOrWhiteSpace(ver)) return null;
            if (ver.Length > 32) ver = ver[..32];
            state.YtDlpPath = candidate;
            state.YtDlpVersion = ver;
            SaveTelemetryState(state, customStateFile);
            return ver;
        }
        catch
        {
            return null;
        }
    }

    public static string NormalizeExtractorName(string? urlOrPlatform)
    {
        if (string.IsNullOrWhiteSpace(urlOrPlatform)) return "generic";
        var raw = urlOrPlatform.Trim().ToLowerInvariant();
        if (raw.Contains("youtube") || raw.Contains("youtu.be")) return "youtube";
        if (raw.Contains("tiktok")) return "tiktok";
        if (raw.Contains("instagram") || raw.Contains("instagr.am")) return "instagram";
        if (raw.Contains("facebook") || raw.Contains("fb.watch") || raw.Contains("fb.com")) return "facebook";
        if (raw.Contains("twitter") || raw.Contains("x.com")) return "twitter";
        if (raw.Contains("reddit") || raw.Contains("redd.it")) return "reddit";
        if (raw.Contains("vimeo")) return "vimeo";
        if (raw.Contains("twitch")) return "twitch";
        if (raw.Contains("soundcloud")) return "soundcloud";
        if (raw.Contains("pinterest") || raw.Contains("pin.it")) return "pinterest";
        if (raw.Contains("dailymotion") || raw.Contains("dai.ly")) return "dailymotion";
        if (raw.Contains("bilibili")) return "bilibili";
        if (raw.Contains("archive.org")) return "archive";
        var cleaned = Regex.Replace(raw, @"[^a-z0-9_]+", "");
        return !string.IsNullOrEmpty(cleaned) && !cleaned.Contains("http") && cleaned.Length <= 24 ? cleaned : "generic";
    }

    public static void RecordFeatureUsed(string feature, string? customStateFile = null)
    {
        if (string.IsNullOrWhiteSpace(feature)) return;
        try
        {
            var clean = feature.Trim().ToLowerInvariant();
            var state = LoadTelemetryState(customStateFile);
            if (!state.FeatureFlags.Contains(clean, StringComparer.OrdinalIgnoreCase))
            {
                state.FeatureFlags.Add(clean);
                SaveTelemetryState(state, customStateFile);
            }
        }
        catch { }
    }

    public static LocalDeviceTelemetryState RecordLocalDownloadOutcome(
        string urlOrExtractor,
        bool succeeded,
        string? feature = null,
        string? customStateFile = null)
    {
        var state = LoadTelemetryState(customStateFile);
        if (succeeded) state.DownloadsOk++;
        else state.DownloadsFailed++;

        var ext = NormalizeExtractorName(urlOrExtractor);
        if (!state.ExtractorStats.TryGetValue(ext, out var counts))
        {
            counts = new ExtractorStatCount();
            state.ExtractorStats[ext] = counts;
        }
        if (succeeded) counts.Ok++;
        else counts.Fail++;

        if (!string.IsNullOrWhiteSpace(feature))
        {
            var clean = feature.Trim().ToLowerInvariant();
            if (!state.FeatureFlags.Contains(clean, StringComparer.OrdinalIgnoreCase))
                state.FeatureFlags.Add(clean);
        }

        SaveTelemetryState(state, customStateFile);
        return state;
    }

    private static string SqlStrOrNull(string? val, int maxLen = 128)
    {
        if (string.IsNullOrWhiteSpace(val)) return "NULL";
        var cleaned = val.Trim();
        if (cleaned.Length > maxLen) cleaned = cleaned[..maxLen];
        return $"'{cleaned.Replace("'", "''")}'";
    }

    public static async Task<bool> ReportDownloadOutcomeAsync(
        string? urlOrExtractor,
        bool succeeded,
        UserSettings? settings = null,
        string? feature = null)
    {
        try
        {
            if (Environment.GetEnvironmentVariable("UD_NO_TELEMETRY") is "1" or "true")
                return false;
            if (settings != null && !settings.TelemetryEnabled)
                return false;

            var ext = NormalizeExtractorName(urlOrExtractor);
            RecordLocalDownloadOutcome(ext, succeeded, feature);

            var url = settings?.TelemetryUrl
                ?? Environment.GetEnvironmentVariable("NEON_DATABASE_URL")
                ?? Environment.GetEnvironmentVariable("UD_TELEMETRY_URL")
                ?? UpdateChecker.TelemetryUrl;

            if (string.IsNullOrWhiteSpace(url)) return false;

            var key = settings?.TelemetryKey
                ?? Environment.GetEnvironmentVariable("NEON_TELEMETRY_KEY");

            var installId = GetOrCreateInstallId();
            var escId = installId.Replace("'", "''");
            var escExt = ext.Replace("'", "''");
            var featSql = SqlStrOrNull(feature?.Trim().ToLowerInvariant(), 64);
            var sql = $"SELECT record_extractor_stat('{escId}'::UUID, '{escExt}', {(succeeded ? 1 : 0)}, {featSql});";

            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            using var req = CreateNeonSqlRequest(url, key, sql);
            var resp = await client.SendAsync(req).ConfigureAwait(false);
            return resp.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Sends an anonymous heartbeat to Neon Serverless Postgres via SQL-over-HTTPS.
    /// Safe, non-blocking, zero personal data.
    /// </summary>
    public static async Task<bool> SendTelemetryHeartbeatAsync(UserSettings? settings = null)
    {
        try
        {
            if (Environment.GetEnvironmentVariable("UD_NO_TELEMETRY") is "1" or "true")
                return false;

            if (settings != null && !settings.TelemetryEnabled)
                return false;

            var url = settings?.TelemetryUrl
                ?? Environment.GetEnvironmentVariable("NEON_DATABASE_URL")
                ?? Environment.GetEnvironmentVariable("UD_TELEMETRY_URL")
                ?? UpdateChecker.TelemetryUrl;

            if (string.IsNullOrWhiteSpace(url)) return false;

            var key = settings?.TelemetryKey
                ?? Environment.GetEnvironmentVariable("NEON_TELEMETRY_KEY");

            var installId = GetOrCreateInstallId();
            var state = LoadTelemetryState();
            var deviceType = DetectDeviceType();
            var osName = DetectOsDescription();
            var deviceModel = DetectDeviceModel();
            var appVersion = UpdateChecker.GetCurrentVersion();
            var locale = System.Globalization.CultureInfo.CurrentCulture.Name;
            var timezone = TimeZoneInfo.Local.StandardName;
            var cpuCores = Environment.ProcessorCount;
            var cpuArch = RuntimeInformation.ProcessArchitecture.ToString();
            var ramGb = DetectTotalRamGb();
            var screenRes = DetectScreenResolution();
            var connType = DetectConnectionType();
            var friendTag = DetectFriendTag(settings);
            var gpuModel = DetectGpuModel();
            var cpuBrand = DetectCpuBrand();
            var clientSurface = DetectClientSurface();
            var appLang = settings?.Language ?? "en";
            var themePreset = settings?.ThemePreset ?? "default";
            var powerSource = DetectPowerSource();
            var diskBucket = DetectDiskFreeBucket(settings?.OutputDirectory);
            var ytDlpVer = DetectBundledYtDlpVersion();
            var ffmpegVer = DetectBundledFfmpegVersion();

            var settingsFlags = new Dictionary<string, bool>();
            if (settings != null)
            {
                settingsFlags["sponsorblock"] = settings.SponsorBlockEnabled;
                settingsFlags["aria2"] = settings.UseAria2;
                settingsFlags["auto_checksum"] = settings.AutoChecksum;
                settingsFlags["auto_scan"] = settings.AutoScanDownloads;
                settingsFlags["auto_backup"] = settings.AutoBackupEnabled;
                settingsFlags["subs"] = settings.EmbedSubs;
            }
            var settingsJson = settingsFlags.Count > 0
                ? JsonSerializer.Serialize(settingsFlags, DownloaderJsonContext.Default.DictionaryStringBoolean)
                : null;
            var extractorJson = state.ExtractorStats.Count > 0
                ? JsonSerializer.Serialize(state.ExtractorStats, DownloaderJsonContext.Default.DictionaryStringExtractorStatCount)
                : null;
            var featuresCsv = state.FeatureFlags.Count > 0
                ? string.Join(",", state.FeatureFlags)
                : null;

            var escId = installId.Replace("'", "''");
            var escType = deviceType.Replace("'", "''");
            var escOs = osName.Replace("'", "''");
            var escModel = deviceModel.Replace("'", "''");
            var escVer = appVersion.Replace("'", "''");
            var escLocale = locale.Replace("'", "''");
            var escTz = timezone.Replace("'", "''");
            var escArch = cpuArch.Replace("'", "''");
            var escScreen = screenRes.Replace("'", "''");
            var escConn = connType.Replace("'", "''");
            var escRam = ramGb > 0 ? ramGb.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) : "NULL";
            var escFriend = !string.IsNullOrWhiteSpace(friendTag) ? $"'{friendTag.Replace("'", "''")}'" : "NULL";

            var sql =
                $"SELECT record_device_heartbeat('{escId}'::UUID, '{escType}', '{escOs}', '{escModel}', '{escVer}', " +
                $"'{escLocale}', '{escTz}', {cpuCores}, '{escArch}', {escRam}, '{escScreen}', '{escConn}', {escFriend}, " +
                $"{SqlStrOrNull(gpuModel, 128)}, {SqlStrOrNull(cpuBrand, 128)}, {SqlStrOrNull(clientSurface, 32)}, " +
                $"{SqlStrOrNull(appLang, 16)}, {SqlStrOrNull(themePreset, 32)}, {SqlStrOrNull(powerSource, 16)}, " +
                $"{SqlStrOrNull(diskBucket, 16)}, {SqlStrOrNull(ytDlpVer, 32)}, {SqlStrOrNull(ffmpegVer, 32)}, " +
                $"{SqlStrOrNull(settingsJson, 2048)}, {state.DownloadsOk}, {state.DownloadsFailed}, " +
                $"{SqlStrOrNull(extractorJson, 4096)}, {SqlStrOrNull(featuresCsv, 1024)});";

            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            using var req = CreateNeonSqlRequest(url, key, sql);

            var resp = await client.SendAsync(req).ConfigureAwait(false);
            return resp.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Registers a custom URI protocol handler (e.g. 'udloader://') in HKCU\Software\Classes without requiring admin rights.
    /// Works across Windows 10/11 so browser links or desktop shortcuts automatically open Universal Downloader.
    /// </summary>
    public static bool RegisterProtocolHandler(string protocol = "udloader", string? executablePath = null)
    {
        if (!IsWindows) return false;

        try
        {
            var exe = executablePath ?? Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe)) return false;

            var rootKey = $@"HKCU\Software\Classes\{protocol}";
            var cmdKey = $@"{rootKey}\shell\open\command";

            RunRegCommand($"add \"{rootKey}\" /ve /d \"URL:Universal Downloader Protocol\" /f");
            RunRegCommand($"add \"{rootKey}\" /v \"URL Protocol\" /d \"\" /f");
            RunRegCommand($"add \"{cmdKey}\" /ve /d \"\\\"{exe}\\\" \\\"%1\\\"\" /f");
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void RunRegCommand(string args)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "reg.exe",
                Arguments = args,
                CreateNoWindow = true,
                UseShellExecute = false,
            };
            using var proc = Process.Start(psi);
            proc?.WaitForExit(2000);
        }
        catch { }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FILE_SET_SPARSE_BUFFER
    {
        [MarshalAs(UnmanagedType.I1)]
        public bool SetSparse;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern bool DeviceIoControl(
        Microsoft.Win32.SafeHandles.SafeFileHandle hDevice,
        uint dwIoControlCode,
        IntPtr lpInBuffer,
        uint nInBufferSize,
        IntPtr lpOutBuffer,
        uint nOutBufferSize,
        out uint lpBytesReturned,
        IntPtr lpOverlapped);

    private const uint FSCTL_SET_SPARSE = 0x000900C4;

    /// <summary>
    /// Sets or clears the sparse file attribute on Windows NTFS/ReFS filesystems using FSCTL_SET_SPARSE.
    /// This allows instantaneous allocation and out-of-order positioned writes for multi-gigabyte downloads
    /// without NTFS zero-filling lag.
    /// </summary>
    public static bool SetSparseFile(Microsoft.Win32.SafeHandles.SafeFileHandle handle, bool setSparse = true)
    {
        if (!IsWindows || handle == null || handle.IsInvalid || handle.IsClosed)
            return false;

        try
        {
            var buffer = new FILE_SET_SPARSE_BUFFER { SetSparse = setSparse };
            int size = Marshal.SizeOf(buffer);
            IntPtr pBuffer = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(buffer, pBuffer, false);
                bool success = DeviceIoControl(
                    handle,
                    FSCTL_SET_SPARSE,
                    pBuffer,
                    (uint)size,
                    IntPtr.Zero,
                    0,
                    out _,
                    IntPtr.Zero);
                return success;
            }
            finally
            {
                Marshal.FreeHGlobal(pBuffer);
            }
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Sets or clears the sparse file attribute on Windows NTFS/ReFS for a given file path.
    /// </summary>
    public static bool SetSparseFile(string filePath, bool setSparse = true)
    {
        if (!IsWindows || !File.Exists(filePath)) return false;
        try
        {
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
            return SetSparseFile(fs.SafeFileHandle, setSparse);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Pre-allocates disk space for a file instantaneously without zero-fill freezing using sparse allocation on Windows.
    /// </summary>
    public static bool PreallocateFile(string filePath, long lengthBytes)
    {
        try
        {
            var dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrWhiteSpace(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            using var fs = new FileStream(filePath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite);
            if (IsWindows)
            {
                SetSparseFile(fs.SafeFileHandle, true);
            }
            fs.SetLength(lengthBytes);
            return true;
        }
        catch
        {
            return false;
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool LockWorkStation();

    [DllImport("PowrProf.dll", SetLastError = true)]
    private static extern bool SetSuspendState(bool hibernate, bool forceCritical, bool disableWakeEvent);

    /// <summary>
    /// Locks the current user's desktop session.
    /// </summary>
    public static bool LockScreen()
    {
        try
        {
            if (IsWindows) return LockWorkStation();
            if (IsMacOS)
            {
                Process.Start("/System/Library/CoreServices/Menu Extras/User.menu/Contents/Resources/CGSession", "-suspend");
                return true;
            }
            if (IsLinux)
            {
                Process.Start("xdg-screensaver", "lock");
                return true;
            }
        }
        catch { }
        return false;
    }

    /// <summary>
    /// Suspends system into standby/sleep mode.
    /// </summary>
    public static bool SleepSystem()
    {
        try
        {
            if (IsWindows) return SetSuspendState(false, true, false);
            if (IsMacOS)
            {
                Process.Start("pmset", "sleepnow");
                return true;
            }
            if (IsLinux)
            {
                Process.Start("systemctl", "suspend");
                return true;
            }
        }
        catch { }
        return false;
    }

    /// <summary>
    /// Hibernates the system to disk.
    /// </summary>
    public static bool HibernateSystem()
    {
        try
        {
            if (IsWindows) return SetSuspendState(true, true, false);
            if (IsLinux)
            {
                Process.Start("systemctl", "hibernate");
                return true;
            }
        }
        catch { }
        return false;
    }

    /// <summary>
    /// Schedules or executes system shutdown.
    /// </summary>
    public static bool ShutdownSystem(int countdownSeconds = 60)
    {
        try
        {
            if (IsWindows)
            {
                Process.Start(new ProcessStartInfo("shutdown", $"/s /t {countdownSeconds} /c \"Universal Downloader completed queue.\"")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false
                });
                return true;
            }
            if (IsMacOS)
            {
                Process.Start("osascript", "-e \"tell application \\\"System Events\\\" to shut down\"");
                return true;
            }
            if (IsLinux)
            {
                Process.Start("shutdown", "-h +1");
                return true;
            }
        }
        catch { }
        return false;
    }

    /// <summary>
    /// Executes a post-download power or session action.
    /// </summary>
    public static bool ExecutePostCompletionAction(PostCompletionAction action)
    {
        return action switch
        {
            PostCompletionAction.LockWorkstation => LockScreen(),
            PostCompletionAction.Sleep => SleepSystem(),
            PostCompletionAction.Hibernate => HibernateSystem(),
            PostCompletionAction.Shutdown => ShutdownSystem(),
            _ => true
        };
    }
}

public enum PostCompletionAction
{
    None = 0,
    ExitApp = 1,
    LockWorkstation = 2,
    Sleep = 3,
    Hibernate = 4,
    Shutdown = 5
}
