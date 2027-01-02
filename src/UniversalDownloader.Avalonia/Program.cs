using Avalonia;
using System;
using System.IO;
using System.IO.Pipes;
using System.Threading;
using System.Threading.Tasks;

namespace UniversalDownloader.Avalonia;

sealed class Program
{
    private static int _dispatcherHooked = 0;
    private static int _fatalCrashHandled = 0;

    [STAThread]
    public static int Main(string[] args)
    {
        // Suppress Windows modal error dialogs for missing DLLs or critical errors (e.g. Lenovo OEM broken FFmpeg on PATH)
        Core.PlatformUtils.SuppressWindowsErrorDialogs();

        // If an instance is already running (e.g. in tray), forward command and exit immediately
        if (TryForwardToExistingInstance(args))
        {
            return 0;
        }

        AppDomain.CurrentDomain.UnhandledException += (s, e) =>
        {
            if (e.ExceptionObject is Exception ex)
            {
                if (e.IsTerminating)
                {
                    HandleFatalCrash(ex, waitForTelemetry: true);
                }
                else
                {
                    Core.CrashReporter.RecordCrash(ex, "Desktop");
                }
            }
        };

        TaskScheduler.UnobservedTaskException += (s, e) =>
        {
            Core.CrashReporter.RecordCrash(e.Exception, "Desktop");
            e.SetObserved();
        };

        try
        {
            // IMPORTANT: Do not touch Dispatcher.UIThread before BuildAvaloniaApp() configures the platform,
            // otherwise Avalonia caches NullDispatcherImpl and MainLoop throws PlatformNotSupportedException.
            return BuildAvaloniaApp()
                .StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            HandleFatalCrash(ex, waitForTelemetry: true);
            return 1;
        }
    }

    internal static void AttachDispatcherUnhandledExceptionHandler()
    {
        if (Interlocked.Exchange(ref _dispatcherHooked, 1) != 0)
            return;

        global::Avalonia.Threading.Dispatcher.UIThread.UnhandledException += (s, e) =>
        {
            // Prevent benign layout measurement/arrange transients from crashing the UI loop
            if (e.Exception is InvalidOperationException ioe &&
                ioe.Message.Contains("Invalid Arrange rectangle", StringComparison.OrdinalIgnoreCase))
            {
                Core.CrashReporter.RecordCrash(e.Exception, "Desktop");
                e.Handled = true;
                return;
            }

            e.Handled = true;
            HandleFatalCrash(e.Exception, waitForTelemetry: false);
        };
    }

    private static void HandleFatalCrash(Exception ex, bool waitForTelemetry)
    {
        if (Interlocked.Exchange(ref _fatalCrashHandled, 1) != 0)
            return;

        try
        {
            var crashLogPath = Core.CrashReporter.WriteLocalCrashLog(ex, "Desktop");
            Core.CrashReporter.RecordCrash(ex, "Desktop");

            var message = Core.CrashReporter.FormatFatalErrorMessage(ex, crashLogPath);
            var fullReport = Core.CrashReporter.BuildFullCrashReport(ex, "Desktop", crashLogPath);
            var issueUrl = Core.CrashReporter.BuildGitHubIssueUrl(ex, "Desktop", crashLogPath);
            Core.PlatformUtils.ShowFatalErrorDialog(
                "Universal Media Downloader — Error Report",
                message,
                new Core.FatalErrorDialogOptions
                {
                    FullReportText = fullReport,
                    CrashLogPath = crashLogPath,
                    IssueUrl = issueUrl,
                    OnSendReport = () => Core.CrashReporter.SendCrashReportWithStatus(ex, "Desktop"),
                });
        }
        finally
        {
            if (!waitForTelemetry)
            {
                Interlocked.Exchange(ref _fatalCrashHandled, 0);
            }
        }
    }

    public static string NormalizeArgumentUrl(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var trimmed = raw.Trim();
        string? stripped = null;
        foreach (var prefix in new[] { "udloader://", "udloader:", "downloader://", "downloader:" })
        {
            if (trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                stripped = trimmed.Substring(prefix.Length).TrimStart('/');
                break;
            }
        }

        if (stripped != null)
        {
            // Support action-style deep links such as udloader://download?url=https%3A%2F%2F...
            var qIdx = stripped.IndexOf('?');
            if (qIdx >= 0 && qIdx + 1 < stripped.Length)
            {
                var route = stripped.Substring(0, qIdx).Trim('/').ToLowerInvariant();
                if (route is "" or "download" or "open" or "inspect")
                {
                    foreach (var pair in stripped.Substring(qIdx + 1).Split('&', StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (pair.StartsWith("url=", StringComparison.OrdinalIgnoreCase))
                        {
                            var encoded = pair.Substring(4);
                            try { return Uri.UnescapeDataString(encoded); } catch { return encoded; }
                        }
                    }
                }
            }

            try { return Uri.UnescapeDataString(stripped); } catch { return stripped; }
        }
        return trimmed;
    }

    internal static string BuildIpcPayloadFromArgs(string[]? args)
    {
        if (args == null || args.Length == 0)
            return "OPEN";

        foreach (var rawArg in args)
        {
            var arg = (rawArg ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(arg)) continue;

            if (arg.Equals("--hud", StringComparison.OrdinalIgnoreCase) || arg.Equals("/hud", StringComparison.OrdinalIgnoreCase))
                return "HUD";

            if (arg.StartsWith("--", StringComparison.Ordinal) || (arg.StartsWith("/", StringComparison.Ordinal) && !arg.StartsWith("//", StringComparison.Ordinal)))
                continue;

            var normalized = NormalizeArgumentUrl(arg);
            if (!string.IsNullOrWhiteSpace(normalized) && !normalized.Equals("OPEN", StringComparison.OrdinalIgnoreCase))
                return $"URL {normalized}";
        }

        return "OPEN";
    }

    internal static bool TryForwardToExistingInstance(string[]? args, string pipeName = "UniversalDownloader_IPC", int timeoutMs = 250)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.Out);
            client.Connect(timeoutMs);
            using var writer = new StreamWriter(client, System.Text.Encoding.UTF8);

            writer.WriteLine(BuildIpcPayloadFromArgs(args));
            writer.Flush();
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace()
            .AfterSetup(_ => AttachDispatcherUnhandledExceptionHandler());
}
