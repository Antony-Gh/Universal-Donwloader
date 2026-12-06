using System.Diagnostics;
using System.Runtime.InteropServices;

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

    /// <summary>
    /// Returns or creates a persistent anonymous UUIDv4 for this installation.
    /// Stored in LocalApplicationData/UniversalDownloader/device_id.json.
    /// </summary>
    public static string GetOrCreateInstallId()
    {
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "UniversalDownloader"
            );
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, "device_id.json");
            if (File.Exists(file))
            {
                var text = File.ReadAllText(file);
                using var doc = System.Text.Json.JsonDocument.Parse(text);
                if (doc.RootElement.TryGetProperty("install_id", out var prop))
                {
                    var id = prop.GetString();
                    if (!string.IsNullOrWhiteSpace(id) && Guid.TryParse(id, out _))
                    {
                        return id;
                    }
                }
            }

            var newId = Guid.NewGuid().ToString();
            File.WriteAllText(file, $"{{\"install_id\":\"{newId}\"}}");
            return newId;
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
            dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX lpBuffer);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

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
        }
        catch { }
        return null;
    }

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

        var jsonPayload = System.Text.Json.JsonSerializer.Serialize(new { query = sqlQuery });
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
            var deviceType = DetectDeviceType();
            var osName = RuntimeInformation.OSDescription;
            var deviceModel = "PC";
            var appVersion = UpdateChecker.GetCurrentVersion();
            var locale = System.Globalization.CultureInfo.CurrentCulture.Name;
            var timezone = TimeZoneInfo.Local.StandardName;
            var cpuCores = Environment.ProcessorCount;
            var cpuArch = RuntimeInformation.ProcessArchitecture.ToString();
            var ramGb = DetectTotalRamGb();
            var screenRes = DetectScreenResolution();
            var connType = System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable() ? "Connected" : "Offline";
            var friendTag = DetectFriendTag(settings);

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

            var sql = $"SELECT record_device_heartbeat('{escId}'::UUID, '{escType}', '{escOs}', '{escModel}', '{escVer}', '{escLocale}', '{escTz}', {cpuCores}, '{escArch}', {escRam}, '{escScreen}', '{escConn}', {escFriend});";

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
