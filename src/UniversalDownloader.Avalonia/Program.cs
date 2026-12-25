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
            }
        };
    }

    private static void HandleFatalCrash(Exception ex, bool waitForTelemetry)
    {
        if (Interlocked.Exchange(ref _fatalCrashHandled, 1) != 0)
            return;

        var crashLogPath = Core.CrashReporter.WriteLocalCrashLog(ex, "Desktop");
        if (waitForTelemetry)
        {
            Core.CrashReporter.RecordCrashSync(ex, "Desktop", timeoutMs: 2500);
        }
        else
        {
            Core.CrashReporter.RecordCrash(ex, "Desktop");
        }

        var message = Core.CrashReporter.FormatFatalErrorMessage(ex, crashLogPath);
        Core.PlatformUtils.ShowFatalErrorDialog("Universal Media Downloader — Fatal Error", message);
    }

    public static string NormalizeArgumentUrl(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var trimmed = raw.Trim();
        if (trimmed.StartsWith("udloader://", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed.Substring(11).TrimStart('/');
            try { trimmed = Uri.UnescapeDataString(trimmed); } catch { }
        }
        else if (trimmed.StartsWith("udloader:", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed.Substring(9).TrimStart('/');
            try { trimmed = Uri.UnescapeDataString(trimmed); } catch { }
        }
        else if (trimmed.StartsWith("downloader://", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed.Substring(13).TrimStart('/');
            try { trimmed = Uri.UnescapeDataString(trimmed); } catch { }
        }
        else if (trimmed.StartsWith("downloader:", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed.Substring(11).TrimStart('/');
            try { trimmed = Uri.UnescapeDataString(trimmed); } catch { }
        }
        return trimmed;
    }

    private static bool TryForwardToExistingInstance(string[] args)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", "UniversalDownloader_IPC", PipeDirection.Out);
            client.Connect(250);
            using var writer = new StreamWriter(client, System.Text.Encoding.UTF8);

            string payload;
            if (args != null && args.Length > 0)
            {
                var combined = string.Join(" ", args).Trim();
                if (combined.Equals("--hud", StringComparison.OrdinalIgnoreCase) || combined.Equals("/hud", StringComparison.OrdinalIgnoreCase))
                {
                    payload = "HUD";
                }
                else
                {
                    var normalized = NormalizeArgumentUrl(combined);
                    payload = string.IsNullOrWhiteSpace(normalized) || normalized.Equals("OPEN", StringComparison.OrdinalIgnoreCase)
                        ? "OPEN"
                        : $"URL {normalized}";
                }
            }
            else
            {
                payload = "OPEN";
            }

            writer.WriteLine(payload);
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
