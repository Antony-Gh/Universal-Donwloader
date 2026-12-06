using System;
using System.Net.Http;
using System.Threading.Tasks;

namespace UniversalDownloader.Core;

/// <summary>
/// Anonymous crash reporting dispatcher for unhandled desktop exceptions into Neon database.
/// </summary>
public static class CrashReporter
{
    public static void RecordCrash(Exception ex, string clientPlatform = "Desktop")
    {
        Task.Run(() =>
        {
            try
            {
                var telemetryUrl = Environment.GetEnvironmentVariable("NEON_DATABASE_URL")
                                   ?? Environment.GetEnvironmentVariable("UD_TELEMETRY_URL")
                                   ?? UpdateChecker.TelemetryUrl;
                if (string.IsNullOrWhiteSpace(telemetryUrl)) return;

                var token = Environment.GetEnvironmentVariable("NEON_TELEMETRY_KEY");

                var errType = (ex.GetType().Name ?? "UnknownException").Replace("'", "''");
                var errMsg = (ex.Message ?? "").Replace("'", "''");
                var stack = (ex.StackTrace ?? "").Replace("'", "''");
                var osName = Environment.OSVersion.ToString().Replace("'", "''");
                var appVer = UpdateChecker.GetCurrentVersion().Replace("'", "''");

                var query = $"SELECT record_crash_report(" +
                            $"'00000000-0000-0000-0000-000000000000'::UUID, " +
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
