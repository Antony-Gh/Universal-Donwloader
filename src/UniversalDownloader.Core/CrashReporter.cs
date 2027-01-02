using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace UniversalDownloader.Core;

/// <summary>
/// Anonymous crash reporting dispatcher for unhandled desktop exceptions into Neon database.
/// </summary>
public static class CrashReporter
{
    public static string SanitizeStackTrace(string? traceText)
    {
        if (string.IsNullOrWhiteSpace(traceText)) return string.Empty;
        var sanitized = Regex.Replace(traceText, @"[A-Za-z]:\\[Uu]sers\\[^\\]+\\", @"C:\Users\[USER]\");
        sanitized = Regex.Replace(sanitized, @"/home/[^/]+/", "/home/[USER]/");
        sanitized = Regex.Replace(sanitized, @"/Users/[^/]+/", "/Users/[USER]/");
        return sanitized;
    }

    public static (string ErrorType, string ErrorMessage, string StackTrace) ExtractCrashDetails(Exception ex)
    {
        if (ex is AggregateException agg)
        {
            var flattened = agg.Flatten();
            var inners = flattened.InnerExceptions;
            var primary = inners.Count > 0 ? inners[0] : ex;
            var errType = primary.GetType().Name;
            var errMsg = inners.Count == 1
                ? $"{primary.GetType().Name}: {primary.Message}"
                : $"{agg.Message} ({string.Join("; ", GetInnerMessages(inners))})";

            var sb = new StringBuilder();
            for (int i = 0; i < inners.Count; i++)
            {
                var inner = inners[i];
                sb.AppendLine($"--- Inner Exception [{i + 1}/{inners.Count}]: {inner.GetType().FullName}: {inner.Message} ---");
                sb.AppendLine(string.IsNullOrWhiteSpace(inner.StackTrace) ? inner.ToString() : inner.StackTrace);
            }
            if (!string.IsNullOrWhiteSpace(agg.StackTrace))
            {
                sb.AppendLine("--- Outer AggregateException Stack ---");
                sb.AppendLine(agg.StackTrace);
            }

            var trace = SanitizeStackTrace(sb.ToString().Trim());
            return (errType, SanitizeStackTrace(errMsg), string.IsNullOrWhiteSpace(trace) ? SanitizeStackTrace(ex.ToString()) : trace);
        }

        var fullTrace = new StringBuilder();
        Exception? cur = ex;
        int depth = 0;
        while (cur != null && depth < 6)
        {
            if (depth > 0)
            {
                fullTrace.AppendLine($"--- Inner Exception: {cur.GetType().FullName}: {cur.Message} ---");
            }
            fullTrace.AppendLine(string.IsNullOrWhiteSpace(cur.StackTrace) ? cur.ToString() : cur.StackTrace);
            cur = cur.InnerException;
            depth++;
        }

        return (
            ex.GetType().Name ?? "UnknownException",
            SanitizeStackTrace(ex.Message ?? ""),
            SanitizeStackTrace(fullTrace.ToString().Trim())
        );
    }

    private static IEnumerable<string> GetInnerMessages(IReadOnlyList<Exception> inners)
    {
        foreach (var item in inners)
        {
            yield return item.Message;
        }
    }

    public static void RecordCrash(Exception ex, string clientPlatform = "Desktop")
    {
        _ = RecordCrashAsync(ex, clientPlatform);
    }

    public static void RecordCrashSync(Exception ex, string clientPlatform = "Desktop", int timeoutMs = 2500)
    {
        try
        {
            RecordCrashAsync(ex, clientPlatform).Wait(Math.Max(100, timeoutMs));
        }
        catch
        {
            // Crash reporting must never throw or disrupt crash shutdown
        }
    }

    public static string? WriteLocalCrashLog(Exception ex, string clientPlatform = "Desktop", string? customLogsDir = null)
    {
        try
        {
            var logsDir = !string.IsNullOrWhiteSpace(customLogsDir)
                ? customLogsDir
                : GetDefaultLogsDirectory();

            Directory.CreateDirectory(logsDir);

            var (errType, errMsg, stackTrace) = ExtractCrashDetails(ex);
            var osName = PlatformUtils.DetectOsDescription();
            var appVer = UpdateChecker.GetCurrentVersion();
            var timestampUtc = DateTimeOffset.UtcNow;

            var sb = new StringBuilder();
            sb.AppendLine("=== Universal Media Downloader Crash Report ===");
            sb.AppendLine($"Timestamp (UTC): {timestampUtc:O}");
            sb.AppendLine($"Version: v{appVer}");
            sb.AppendLine($"Platform: {clientPlatform}");
            sb.AppendLine($"OS: {osName}");
            sb.AppendLine($"Error Type: {errType}");
            sb.AppendLine($"Message: {errMsg}");
            sb.AppendLine();
            sb.AppendLine("--- Stack Trace ---");
            sb.AppendLine(string.IsNullOrWhiteSpace(stackTrace) ? SanitizeStackTrace(ex.ToString()) : stackTrace);

            var report = sb.ToString();
            var fileName = $"crash_{timestampUtc:yyyyMMdd_HHmmss_fff}.log";
            var timestampedPath = Path.Combine(logsDir, fileName);
            File.WriteAllText(timestampedPath, report, Encoding.UTF8);

            try
            {
                File.WriteAllText(Path.Combine(logsDir, "crash_latest.log"), report, Encoding.UTF8);
            }
            catch
            {
                // Best effort latest symlink/copy
            }

            return timestampedPath;
        }
        catch
        {
            return null;
        }
    }

    public static string FormatFatalErrorMessage(Exception ex, string? crashLogPath = null)
    {
        var (errType, errMsg, stackTrace) = ExtractCrashDetails(ex);
        var appVer = UpdateChecker.GetCurrentVersion();

        var sb = new StringBuilder();
        sb.AppendLine($"Universal Media Downloader v{appVer} encountered a fatal error and had to close.");
        sb.AppendLine();
        sb.AppendLine($"Error: {errType}: {(string.IsNullOrWhiteSpace(errMsg) ? "(no error message)" : errMsg)}");

        if (!string.IsNullOrWhiteSpace(crashLogPath))
        {
            sb.AppendLine();
            sb.AppendLine("Crash log saved to:");
            sb.AppendLine(crashLogPath);
        }

        if (!string.IsNullOrWhiteSpace(stackTrace))
        {
            var lines = stackTrace.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
            var previewBuilder = new StringBuilder();
            int maxLines = Math.Min(lines.Length, 24);
            for (int i = 0; i < maxLines; i++)
            {
                var line = lines[i].TrimEnd();
                if (previewBuilder.Length + line.Length + 2 > 2000)
                {
                    previewBuilder.AppendLine("...");
                    break;
                }
                previewBuilder.AppendLine(line);
            }
            if (lines.Length > maxLines && previewBuilder.Length < 2000)
            {
                previewBuilder.AppendLine("...");
            }

            var preview = previewBuilder.ToString().Trim();
            if (!string.IsNullOrWhiteSpace(preview))
            {
                sb.AppendLine();
                sb.AppendLine("Details:");
                sb.AppendLine(preview);
            }
        }

        return sb.ToString().Trim();
    }

    public static string BuildFullCrashReport(Exception ex, string clientPlatform = "Desktop", string? crashLogPath = null)
    {
        var (errType, errMsg, stackTrace) = ExtractCrashDetails(ex);
        var appVer = UpdateChecker.GetCurrentVersion();
        var osName = PlatformUtils.DetectOsDescription();
        var arch = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture;

        var sb = new StringBuilder();
        sb.AppendLine($"Universal Media Downloader v{appVer} ({clientPlatform}, {osName}, {arch})");
        sb.AppendLine($"Error: {errType}: {(string.IsNullOrWhiteSpace(errMsg) ? "(no error message)" : errMsg)}");

        if (!string.IsNullOrWhiteSpace(crashLogPath))
        {
            sb.AppendLine($"Crash Log: {SanitizeStackTrace(crashLogPath)}");
        }

        sb.AppendLine();
        sb.AppendLine("--- Stack Trace & Inner Exceptions ---");
        sb.AppendLine(string.IsNullOrWhiteSpace(stackTrace) ? SanitizeStackTrace(ex.ToString()) : stackTrace);
        return sb.ToString().Trim();
    }

    public static string BuildGitHubIssueUrl(Exception ex, string clientPlatform = "Desktop", string? crashLogPath = null)
    {
        var (errType, errMsg, _) = ExtractCrashDetails(ex);
        var shortMsg = string.IsNullOrWhiteSpace(errMsg) ? errType : errMsg.Split(new[] { '\r', '\n' }, 2)[0];
        if (shortMsg.Length > 100) shortMsg = shortMsg[..100] + "...";

        var title = $"[Crash v{UpdateChecker.GetCurrentVersion()} / {clientPlatform}] {errType}: {shortMsg}";
        var fullReport = BuildFullCrashReport(ex, clientPlatform, crashLogPath);
        if (fullReport.Length > 2400)
            fullReport = fullReport[..2400] + "\n... (truncated — attach crash_latest.log if needed)";

        var body = $"### Crash Details\n```\n{fullReport}\n```\n\n### Steps to Reproduce\n1. \n";
        return $"https://github.com/{UpdateChecker.RepoOwner}/{UpdateChecker.RepoName}/issues/new" +
               $"?title={Uri.EscapeDataString(title)}&body={Uri.EscapeDataString(body)}";
    }

    public static (bool Success, string StatusMessage) SendCrashReportWithStatus(
        Exception ex,
        string clientPlatform = "Desktop",
        int timeoutMs = 6000)
    {
        try
        {
            var task = SendCrashReportInternalAsync(ex, clientPlatform);
            return task.Wait(Math.Max(500, timeoutMs))
                ? task.Result
                : (false, "Crash report upload timed out.");
        }
        catch
        {
            return (false, "Could not reach telemetry server.");
        }
    }

    private static string GetDefaultLogsDirectory()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(localAppData))
        {
            return Path.Combine(localAppData, "UniversalDownloader", "logs");
        }
        return Path.Combine(Path.GetTempPath(), "UniversalDownloader", "logs");
    }

    private static Task RecordCrashAsync(Exception ex, string clientPlatform)
        => SendCrashReportInternalAsync(ex, clientPlatform);

    private static Task<(bool Success, string StatusMessage)> SendCrashReportInternalAsync(Exception ex, string clientPlatform)
    {
        if (Environment.GetEnvironmentVariable("UD_NO_TELEMETRY") is "1" or "true")
        {
            return Task.FromResult((false, "Telemetry is disabled (UD_NO_TELEMETRY)."));
        }

        return Task.Run(async () =>
        {
            try
            {
                var telemetryUrl = Environment.GetEnvironmentVariable("NEON_DATABASE_URL")
                                   ?? Environment.GetEnvironmentVariable("UD_TELEMETRY_URL")
                                   ?? UpdateChecker.TelemetryUrl;
                if (string.IsNullOrWhiteSpace(telemetryUrl))
                {
                    return (false, "Telemetry endpoint is not configured.");
                }

                var token = Environment.GetEnvironmentVariable("NEON_TELEMETRY_KEY");
                var installId = PlatformUtils.GetOrCreateInstallId();
                var (rawType, rawMsg, rawStack) = ExtractCrashDetails(ex);

                var errType = rawType.Replace("'", "''");
                var errMsg = rawMsg.Replace("'", "''");
                var stack = rawStack.Replace("'", "''");
                var osName = PlatformUtils.DetectOsDescription().Replace("'", "''");
                var appVer = UpdateChecker.GetCurrentVersion().Replace("'", "''");

                var query = $"SELECT record_crash_report(" +
                            $"'{installId.Replace("'", "''")}'::UUID, " +
                            $"'{appVer}', " +
                            $"'{clientPlatform.Replace("'", "''")}', " +
                            $"'{osName}', " +
                            $"'{errType}', " +
                            $"'{errMsg}', " +
                            $"'{stack}'" +
                            $");";

                using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
                using var req = PlatformUtils.CreateNeonSqlRequest(telemetryUrl, token, query);
                using var resp = await client.SendAsync(req).ConfigureAwait(false);
                return resp.IsSuccessStatusCode
                    ? (true, "Crash report sent directly to the developer.")
                    : (false, $"Developer server returned HTTP {(int)resp.StatusCode}.");
            }
            catch (Exception sendEx)
            {
                return (false, $"Upload failed: {sendEx.Message}");
            }
        });
    }
}
