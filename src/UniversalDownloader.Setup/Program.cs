using Avalonia;
using Avalonia.Threading;
using System;
using System.Threading;
using System.Threading.Tasks;
using UniversalDownloader.Core;
using UniversalDownloader.Setup.Services;

namespace UniversalDownloader.Setup;

sealed class Program
{
    private static int _dispatcherHooked = 0;
    private static int _fatalCrashHandled = 0;

    [STAThread]
    public static int Main(string[] args)
    {
        PlatformUtils.SuppressWindowsErrorDialogs();

        var cli = SetupCliArguments.Parse(args);
        if (cli.ShowHelp)
        {
            var helpText =
                $"Universal Media Downloader Setup v{UpdateChecker.GetCurrentVersion()}\n\n" +
                "Usage:\n" +
                "  UniversalDownloader-Setup [options]\n\n" +
                "Options:\n" +
                "  --silent, --unattended     Run without UI\n" +
                "  --uninstall                Uninstall Universal Media Downloader\n" +
                "  --modify, --repair         Repair or modify existing installation\n" +
                "  --current-user             Install for current user only\n" +
                "  --all-users                Install system-wide (requires elevation)\n" +
                "  --install-dir <path>       Custom installation directory\n" +
                "  --no-desktop               Skip desktop shortcut\n" +
                "  --no-start-menu            Skip Start Menu / Applications shortcut\n" +
                "  --no-protocols             Skip udloader:// & downloader:// handlers\n" +
                "  --no-native-messaging      Skip browser Native Messaging host setup\n" +
                "  --lang <en|ar>             Force wizard UI language\n" +
                "  --launch / --no-launch     Launch app after install\n" +
                "  --remove-data              With --uninstall, also remove settings & cache\n";
            Console.WriteLine(helpText);
            return 0;
        }

        if (cli.Silent)
        {
            return RunSilentSetup(cli, args);
        }

        App.LaunchOptions = cli;

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex)
            {
                if (e.IsTerminating)
                {
                    HandleFatalCrash(ex, waitForTelemetry: true);
                }
                else
                {
                    CrashReporter.RecordCrash(ex, "DesktopSetup");
                }
            }
        };

        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            CrashReporter.RecordCrash(e.Exception, "DesktopSetup");
            e.SetObserved();
        };

        try
        {
            return BuildAvaloniaApp()
                .StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            HandleFatalCrash(ex, waitForTelemetry: true);
            return 1;
        }
    }

    private static int RunSilentSetup(SetupCliArguments cli, string[] rawArgs)
    {
        try
        {
            var existing = SetupPaths.DetectExistingInstallation();
            var scope = cli.Scope ?? existing?.Scope ?? InstallScope.CurrentUser;

            if (PlatformUtils.IsWindows && scope == InstallScope.AllUsers && !WindowsIntegration.IsProcessElevated())
            {
                if (WindowsIntegration.RelaunchElevated(rawArgs))
                    return 0;
                Console.Error.WriteLine("Administrator privileges are required for --all-users installation.");
                return 1;
            }
            if (PlatformUtils.IsLinux && scope == InstallScope.AllUsers && !UnixIntegration.IsLinuxRoot())
            {
                if (UnixIntegration.RelaunchLinuxElevated(rawArgs))
                    return 0;
                Console.Error.WriteLine("Root privileges (pkexec / sudo) are required for --all-users installation.");
                return 1;
            }

            var options = new SetupOptions
            {
                Scope = scope,
                InstallDirectory = SetupPaths.ResolveInitialInstallDirectory(scope, existing, cli.InstallDirectory),
                CreateDesktopShortcut = cli.CreateDesktopShortcut ?? true,
                CreateStartMenuShortcut = cli.CreateStartMenuShortcut ?? true,
                RegisterProtocolHandlers = cli.RegisterProtocols ?? true,
                RegisterNativeMessaging = cli.RegisterNativeMessaging ?? true,
                LaunchAfterInstall = cli.LaunchAfterInstall ?? false,
                RemoveUserDataOnUninstall = cli.RemoveUserData,
                Silent = true,
                RequestedMode = cli.Mode ?? (existing != null ? SetupMode.Upgrade : SetupMode.Install),
                ReplaceInstallDirectories = new System.Collections.Generic.List<string>(cli.ReplaceDirectories)
            };

            var progress = new Progress<(double Percent, string Status, string? LogLine)>(update =>
            {
                if (!string.IsNullOrWhiteSpace(update.LogLine))
                    Console.WriteLine($"[{update.Percent:0}%] {update.Status} — {update.LogLine}");
            });

            var engine = new SetupEngine();
            if (options.RequestedMode == SetupMode.Uninstall)
            {
                engine.UninstallAsync(existing, options, progress).GetAwaiter().GetResult();
            }
            else
            {
                engine.InstallAsync(options, progress).GetAwaiter().GetResult();
            }
            return 0;
        }
        catch (Exception ex)
        {
            HandleFatalCrash(ex, waitForTelemetry: false);
            return 1;
        }
    }

    internal static void AttachDispatcherUnhandledExceptionHandler()
    {
        if (Interlocked.Exchange(ref _dispatcherHooked, 1) != 0)
            return;

        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            if (e.Exception is InvalidOperationException ioe &&
                ioe.Message.Contains("Invalid Arrange rectangle", StringComparison.OrdinalIgnoreCase))
            {
                CrashReporter.RecordCrash(e.Exception, "DesktopSetup");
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
            var crashLogPath = CrashReporter.WriteLocalCrashLog(ex, "DesktopSetup");
            if (waitForTelemetry)
            {
                CrashReporter.RecordCrash(ex, "DesktopSetup");
            }
            else
            {
                CrashReporter.RecordCrash(ex, "DesktopSetup");
            }

            var message = CrashReporter.FormatFatalErrorMessage(ex, crashLogPath);
            var fullReport = CrashReporter.BuildFullCrashReport(ex, "DesktopSetup", crashLogPath);
            var issueUrl = CrashReporter.BuildGitHubIssueUrl(ex, "DesktopSetup", crashLogPath);
            PlatformUtils.ShowFatalErrorDialog(
                "Universal Media Downloader Setup — Error",
                message,
                new FatalErrorDialogOptions
                {
                    FullReportText = fullReport,
                    CrashLogPath = crashLogPath,
                    IssueUrl = issueUrl,
                    OnSendReport = () => CrashReporter.SendCrashReportWithStatus(ex, "DesktopSetup"),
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

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace()
            .AfterSetup(_ => AttachDispatcherUnhandledExceptionHandler());
}
