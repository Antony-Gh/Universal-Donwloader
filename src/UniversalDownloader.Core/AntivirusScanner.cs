using System.Diagnostics;

namespace UniversalDownloader.Core;

public enum AntivirusScanStatus
{
    Clean = 0,
    Infected = 1,
    Error = 2,
    Skipped = 3
}

public class AntivirusScanResult
{
    public AntivirusScanStatus Status { get; set; }
    public string ScannerName { get; set; } = string.Empty;
    public string Details { get; set; } = string.Empty;
    public bool IsClean => Status == AntivirusScanStatus.Clean;
    public bool IsInfected => Status == AntivirusScanStatus.Infected;
}

/// <summary>
/// Scans downloaded files using Windows Defender (MpCmdRun.exe), ClamAV, or custom external scanner.
/// </summary>
public static class AntivirusScanner
{
    /// <summary>
    /// Locates Windows Defender MpCmdRun.exe command-line scanner binary on Windows.
    /// Checks the Platform folder for the newest active engine, then falls back to Program Files.
    /// </summary>
    public static string? LocateWindowsDefender()
    {
        if (!PlatformUtils.IsWindows) return null;

        try
        {
            var platformDir = @"C:\ProgramData\Microsoft\Windows Defender\Platform";
            if (Directory.Exists(platformDir))
            {
                var candidate = Directory.GetDirectories(platformDir)
                    .Select(d => Path.Combine(d, "MpCmdRun.exe"))
                    .Where(File.Exists)
                    .OrderByDescending(p => p)
                    .FirstOrDefault();

                if (!string.IsNullOrEmpty(candidate)) return candidate;
            }

            var classic = @"C:\Program Files\Windows Defender\MpCmdRun.exe";
            if (File.Exists(classic)) return classic;
        }
        catch { }

        return null;
    }

    /// <summary>
    /// Scans a file with Windows Defender or specified scanner tool.
    /// </summary>
    public static async Task<AntivirusScanResult> ScanFileAsync(string filePath, string? customCommand = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return new AntivirusScanResult
            {
                Status = AntivirusScanStatus.Skipped,
                ScannerName = "None",
                Details = "File does not exist."
            };
        }

        // Custom command path
        if (!string.IsNullOrWhiteSpace(customCommand))
        {
            return await RunCustomScannerAsync(filePath, customCommand, ct).ConfigureAwait(false);
        }

        // Windows Defender
        if (PlatformUtils.IsWindows)
        {
            var defender = LocateWindowsDefender();
            if (string.IsNullOrEmpty(defender))
            {
                return new AntivirusScanResult
                {
                    Status = AntivirusScanStatus.Skipped,
                    ScannerName = "Windows Defender",
                    Details = "Windows Defender CLI (MpCmdRun.exe) was not found."
                };
            }

            return await RunDefenderAsync(defender, filePath, ct).ConfigureAwait(false);
        }

        // Non-Windows: Check for ClamAV
        var clamscan = FindExecutableInPath("clamscan");
        if (!string.IsNullOrEmpty(clamscan))
        {
            return await RunClamAvAsync(clamscan, filePath, ct).ConfigureAwait(false);
        }

        return new AntivirusScanResult
        {
            Status = AntivirusScanStatus.Skipped,
            ScannerName = "None",
            Details = "No supported antivirus scanner detected on system."
        };
    }

    private static async Task<AntivirusScanResult> RunDefenderAsync(string exePath, string filePath, CancellationToken ct)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = $"-Scan -ScanType 3 -File \"{filePath}\" -DisableRemediation",
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };

            using var proc = new Process { StartInfo = psi };
            proc.Start();

            var stdoutTask = proc.StandardOutput.ReadToEndAsync(ct);
            var stderrTask = proc.StandardError.ReadToEndAsync(ct);

            await proc.WaitForExitAsync(ct).ConfigureAwait(false);
            var output = (await stdoutTask.ConfigureAwait(false)) + (await stderrTask.ConfigureAwait(false));

            if (proc.ExitCode == 0)
            {
                return new AntivirusScanResult
                {
                    Status = AntivirusScanStatus.Clean,
                    ScannerName = "Windows Defender",
                    Details = "File verified clean with zero threats detected."
                };
            }
            else if (proc.ExitCode == 2)
            {
                return new AntivirusScanResult
                {
                    Status = AntivirusScanStatus.Infected,
                    ScannerName = "Windows Defender",
                    Details = $"Threat detected by Windows Defender:\n{output.Trim()}"
                };
            }
            else
            {
                return new AntivirusScanResult
                {
                    Status = AntivirusScanStatus.Error,
                    ScannerName = "Windows Defender",
                    Details = $"Scanner exited with code {proc.ExitCode}: {output.Trim()}"
                };
            }
        }
        catch (Exception ex)
        {
            return new AntivirusScanResult
            {
                Status = AntivirusScanStatus.Error,
                ScannerName = "Windows Defender",
                Details = $"Execution error: {ex.Message}"
            };
        }
    }

    private static async Task<AntivirusScanResult> RunClamAvAsync(string exePath, string filePath, CancellationToken ct)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = $"--no-summary \"{filePath}\"",
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
            };
            using var proc = Process.Start(psi);
            if (proc == null) throw new InvalidOperationException("Failed to launch clamscan.");
            var outText = await proc.StandardOutput.ReadToEndAsync(ct).ConfigureAwait(false);
            await proc.WaitForExitAsync(ct).ConfigureAwait(false);

            if (proc.ExitCode == 0)
            {
                return new AntivirusScanResult { Status = AntivirusScanStatus.Clean, ScannerName = "ClamAV", Details = "File is clean." };
            }
            if (proc.ExitCode == 1)
            {
                return new AntivirusScanResult { Status = AntivirusScanStatus.Infected, ScannerName = "ClamAV", Details = outText.Trim() };
            }
            return new AntivirusScanResult { Status = AntivirusScanStatus.Error, ScannerName = "ClamAV", Details = outText.Trim() };
        }
        catch (Exception ex)
        {
            return new AntivirusScanResult { Status = AntivirusScanStatus.Error, ScannerName = "ClamAV", Details = ex.Message };
        }
    }

    private static async Task<AntivirusScanResult> RunCustomScannerAsync(string filePath, string command, CancellationToken ct)
    {
        try
        {
            string cmdLine = command.Contains("{file}")
                ? command.Replace("{file}", $"\"{filePath}\"")
                : $"{command} \"{filePath}\"";

            var parts = cmdLine.Split(' ', 2);
            var exe = parts[0];
            var args = parts.Length > 1 ? parts[1] : string.Empty;

            var psi = new ProcessStartInfo(exe, args)
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
            };
            using var proc = Process.Start(psi);
            if (proc == null) throw new InvalidOperationException($"Failed to launch scanner: {exe}");
            var text = await proc.StandardOutput.ReadToEndAsync(ct).ConfigureAwait(false);
            await proc.WaitForExitAsync(ct).ConfigureAwait(false);

            return new AntivirusScanResult
            {
                Status = proc.ExitCode == 0 ? AntivirusScanStatus.Clean : AntivirusScanStatus.Infected,
                ScannerName = exe,
                Details = text.Trim()
            };
        }
        catch (Exception ex)
        {
            return new AntivirusScanResult { Status = AntivirusScanStatus.Error, ScannerName = "Custom Scanner", Details = ex.Message };
        }
    }

    private static string? FindExecutableInPath(string name)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(pathEnv)) return null;

        var paths = pathEnv.Split(Path.PathSeparator);
        foreach (var p in paths)
        {
            try
            {
                var candidate = Path.Combine(p, name);
                if (File.Exists(candidate)) return candidate;
                if (PlatformUtils.IsWindows && File.Exists(candidate + ".exe")) return candidate + ".exe";
            }
            catch { }
        }
        return null;
    }
}
