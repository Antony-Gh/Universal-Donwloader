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
        if (Environment.GetEnvironmentVariable("UD_NO_TELEMETRY") is "1" or "true")
            return;

        Task.Run(() =>
        {
            try
            {
                var telemetryUrl = Environment.GetEnvironmentVariable("NEON_DATABASE_URL")
                                   ?? Environment.GetEnvironmentVariable("UD_TELEMETRY_URL")
                                   ?? UpdateChecker.TelemetryUrl;
                if (string.IsNullOrWhiteSpace(telemetryUrl)) return;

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

                using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
                using var req = PlatformUtils.CreateNeonSqlRequest(telemetryUrl, token, query);
                client.SendAsync(req).GetAwaiter().GetResult();
            }
            catch
            {
                // Crash reporting must never throw or disrupt crash shutdown
            }
        });
    }
}
