using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using UniversalDownloader.Core;
using UniversalDownloader.Setup.Services;

namespace UniversalDownloader.Setup;

public partial class SetupMainWindow : Window
{
    internal enum WizardStep
    {
        Welcome = 0,
        Options = 1,
        UninstallConfirm = 2,
        Progress = 3,
        Finish = 4
    }

    private readonly SetupCliArguments _cli;
    private readonly SetupEngine _engine = new();
    private readonly ObservableCollection<string> _logLines = new();
    private readonly ExistingInstallationInfo? _existingInstall;
    private readonly PayloadSourceInfo _payloadInfo;
    private WizardStep _currentStep = WizardStep.Welcome;
    private bool _isBusy;
    private bool _autoActionStarted;
    private bool _lastOperationSucceeded;
    private string _lastInstalledRoot = string.Empty;
    private CancellationTokenSource? _cts;

    public SetupMainWindow() : this(new SetupCliArguments())
    {
    }

    internal SetupMainWindow(SetupCliArguments cli, ExistingInstallationInfo? existingOverride = null, bool skipDetectForTest = false)
    {
        _cli = cli ?? new SetupCliArguments();
        InitializeComponent();

        SetupLogListBox.ItemsSource = _logLines;

        var version = UpdateChecker.GetCurrentVersion();
        VersionBadgeText.Text = $"v{version}";
        PlatformBadgeText.Text = DetectFriendlyPlatformLabel();

        _payloadInfo = SetupEngine.ResolvePayloadSource();
        PayloadSourceText.Text = _payloadInfo.Description;
        EstimatedSpaceText.Text = _payloadInfo.EstimatedBytes > 0
            ? $"Estimated required space: ~{PlatformUtils.FormatBytes(Math.Max(_payloadInfo.EstimatedBytes, 25 * 1024 * 1024))}"
            : "Estimated required space: ~80 MB";

        _existingInstall = skipDetectForTest ? existingOverride : (existingOverride ?? SetupPaths.DetectExistingInstallation());
        InitializeOptionsFromState();

        ScopeCurrentUserRadio.PropertyChanged += (_, e) =>
        {
            if (e.Property == global::Avalonia.Controls.Primitives.ToggleButton.IsCheckedProperty &&
                ScopeCurrentUserRadio.IsChecked == true)
            {
                OnScopeSelectionChanged();
            }
        };
        ScopeAllUsersRadio.PropertyChanged += (_, e) =>
        {
            if (e.Property == global::Avalonia.Controls.Primitives.ToggleButton.IsCheckedProperty &&
                ScopeAllUsersRadio.IsChecked == true)
            {
                OnScopeSelectionChanged();
            }
        };

        if (_cli.AutoInstall && _cli.Mode == SetupMode.Uninstall)
        {
            NavigateToStep(WizardStep.Progress);
            Opened += async (_, _) =>
            {
                if (_autoActionStarted) return;
                _autoActionStarted = true;
                await StartUninstallAsync();
            };
        }
        else if (_cli.AutoInstall)
        {
            NavigateToStep(WizardStep.Progress);
            Opened += async (_, _) =>
            {
                if (_autoActionStarted) return;
                _autoActionStarted = true;
                await StartInstallAsync();
            };
        }
        else if (_cli.Mode == SetupMode.Uninstall)
        {
            NavigateToStep(WizardStep.UninstallConfirm);
        }
        else if (_cli.Mode == SetupMode.Repair)
        {
            NavigateToStep(WizardStep.Options);
        }
        else
        {
            NavigateToStep(WizardStep.Welcome);
        }
    }

    private bool _isSyncingDir;

    private void InitializeOptionsFromState()
    {
        var initialScope = _cli.Scope ?? _existingInstall?.Scope ?? InstallScope.CurrentUser;
        _isSyncingDir = true;
        try
        {
            ScopeCurrentUserRadio.IsChecked = initialScope == InstallScope.CurrentUser;
            ScopeAllUsersRadio.IsChecked = initialScope == InstallScope.AllUsers;

            if (!string.IsNullOrWhiteSpace(_cli.InstallDirectory))
            {
                InstallDirTextBox.Text = _cli.InstallDirectory;
            }
            else if (_existingInstall != null)
            {
                InstallDirTextBox.Text = _existingInstall.InstallDirectory;
            }
            else
            {
                InstallDirTextBox.Text = SetupPaths.GetDefaultInstallDirectory(initialScope);
            }
        }
        finally
        {
            _isSyncingDir = false;
        }

        if (_cli.CreateStartMenuShortcut.HasValue) StartMenuCheck.IsChecked = _cli.CreateStartMenuShortcut.Value;
        if (_cli.CreateDesktopShortcut.HasValue) DesktopShortcutCheck.IsChecked = _cli.CreateDesktopShortcut.Value;
        if (_cli.RegisterProtocols.HasValue) ProtocolHandlersCheck.IsChecked = _cli.RegisterProtocols.Value;
        if (_cli.LaunchAfterInstall.HasValue) LaunchAfterInstallCheck.IsChecked = _cli.LaunchAfterInstall.Value;
        RemoveUserDataCheck.IsChecked = _cli.RemoveUserData;

        if (_existingInstall != null)
        {
            ExistingInstallBanner.IsVisible = true;
            var verText = string.IsNullOrWhiteSpace(_existingInstall.InstalledVersion)
                ? "Detected existing installation"
                : $"Installed version: v{_existingInstall.InstalledVersion}";
            ExistingInstallDetails.Text = $"{verText} at {_existingInstall.InstallDirectory}. Continue to upgrade/repair, or choose Uninstall.";
            UninstallTargetText.Text = $"Remove Universal Media Downloader from:\n{_existingInstall.InstallDirectory}";
        }
        else
        {
            ExistingInstallBanner.IsVisible = false;
            UninstallTargetText.Text = $"Remove Universal Media Downloader from:\n{SetupPaths.GetDefaultInstallDirectory(initialScope)}";
        }
    }

    internal void OnScopeSelectionChanged()
    {
        if (_isSyncingDir) return;
        var scope = ScopeAllUsersRadio.IsChecked == true ? InstallScope.AllUsers : InstallScope.CurrentUser;

        if (SetupPaths.IsKnownDefaultInstallDirectory(InstallDirTextBox.Text))
        {
            _isSyncingDir = true;
            try
            {
                InstallDirTextBox.Text = SetupPaths.GetDefaultInstallDirectory(scope);
            }
            finally
            {
                _isSyncingDir = false;
            }
        }

        if (_currentStep == WizardStep.Options)
        {
            UpdateInstallPrimaryButtonLabel();
        }
    }

    private void UpdateInstallPrimaryButtonLabel()
    {
        var scope = ScopeAllUsersRadio.IsChecked == true ? InstallScope.AllUsers : InstallScope.CurrentUser;
        bool needsAdmin = PlatformUtils.IsWindows && scope == InstallScope.AllUsers && !WindowsIntegration.IsProcessElevated();
        if (needsAdmin)
        {
            PrimaryActionButton.Content = _existingInstall != null ? "Upgrade (Admin)" : "Install Now (Admin)";
        }
        else
        {
            PrimaryActionButton.Content = _existingInstall != null ? "Install / Upgrade" : "Install Now";
        }
    }

    internal SetupOptions BuildOptionsFromUi(SetupMode mode)
    {
        var scope = ScopeAllUsersRadio.IsChecked == true ? InstallScope.AllUsers : InstallScope.CurrentUser;
        var dir = (InstallDirTextBox.Text ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(dir))
            dir = SetupPaths.GetDefaultInstallDirectory(scope);

        return new SetupOptions
        {
            Scope = scope,
            InstallDirectory = dir,
            CreateStartMenuShortcut = StartMenuCheck.IsChecked == true,
            CreateDesktopShortcut = DesktopShortcutCheck.IsChecked == true,
            RegisterProtocolHandlers = ProtocolHandlersCheck.IsChecked == true,
            LaunchAfterInstall = LaunchAfterInstallCheck.IsChecked == true,
            RemoveUserDataOnUninstall = RemoveUserDataCheck.IsChecked == true,
            RequestedMode = mode
        };
    }

    internal void NavigateToStep(WizardStep step)
    {
        _currentStep = step;

        WelcomePage.IsVisible = step == WizardStep.Welcome;
        OptionsPage.IsVisible = step == WizardStep.Options;
        UninstallConfirmPage.IsVisible = step == WizardStep.UninstallConfirm;
        ProgressPage.IsVisible = step == WizardStep.Progress;
        FinishPage.IsVisible = step == WizardStep.Finish;

        UpdateStepPills(step);

        BackButton.IsVisible = step == WizardStep.Options || (step == WizardStep.UninstallConfirm && _cli.Mode != SetupMode.Uninstall);
        SecondaryActionButton.IsVisible = step == WizardStep.Welcome && _existingInstall != null;
        SecondaryActionButton.Content = "Uninstall";

        CancelButton.IsVisible = step != WizardStep.Finish;
        CancelButton.IsEnabled = !_isBusy || step == WizardStep.Progress;
        CancelButton.Content = step == WizardStep.Progress ? "Cancel" : "Close";

        switch (step)
        {
            case WizardStep.Welcome:
                PrimaryActionButton.IsVisible = true;
                PrimaryActionButton.IsEnabled = true;
                PrimaryActionButton.Content = _existingInstall != null ? "Upgrade / Repair" : "Configure Install";
                break;
            case WizardStep.Options:
                PrimaryActionButton.IsVisible = true;
                PrimaryActionButton.IsEnabled = true;
                UpdateInstallPrimaryButtonLabel();
                break;
            case WizardStep.UninstallConfirm:
                PrimaryActionButton.IsVisible = true;
                PrimaryActionButton.IsEnabled = true;
                PrimaryActionButton.Content = "Uninstall Now";
                break;
            case WizardStep.Progress:
                PrimaryActionButton.IsVisible = false;
                break;
            case WizardStep.Finish:
                PrimaryActionButton.IsVisible = true;
                PrimaryActionButton.IsEnabled = true;
                PrimaryActionButton.Content = "Finish";
                if (_lastOperationSucceeded && !string.IsNullOrWhiteSpace(_lastInstalledRoot) && Directory.Exists(_lastInstalledRoot))
                {
                    SecondaryActionButton.IsVisible = true;
                    SecondaryActionButton.Background = Brush.Parse("#1E293B");
                    SecondaryActionButton.Foreground = Brush.Parse("#E2E8F0");
                    SecondaryActionButton.Content = "Launch App";
                }
                else
                {
                    SecondaryActionButton.IsVisible = false;
                }
                break;
        }
    }

    private void UpdateStepPills(WizardStep step)
    {
        var activeBg = Brush.Parse("#312E81");
        var activeBorder = Brush.Parse("#6366F1");
        var activeFg = Brushes.White;

        var doneBg = Brush.Parse("#064E3B");
        var doneBorder = Brush.Parse("#10B981");
        var doneFg = Brush.Parse("#A7F3D0");

        var idleBg = Brush.Parse("#14141C");
        var idleBorder = Brush.Parse("#262636");
        var idleFg = Brush.Parse("#94A3B8");

        int idx = step switch
        {
            WizardStep.Welcome => 0,
            WizardStep.Options or WizardStep.UninstallConfirm => 1,
            WizardStep.Progress => 2,
            WizardStep.Finish => 3,
            _ => 0
        };

        var pills = new[] { (Step1Pill, Step1Label), (Step2Pill, Step2Label), (Step3Pill, Step3Label), (Step4Pill, Step4Label) };
        for (int i = 0; i < pills.Length; i++)
        {
            var (pill, label) = pills[i];
            if (i < idx)
            {
                pill.Background = doneBg;
                pill.BorderBrush = doneBorder;
                label.Foreground = doneFg;
            }
            else if (i == idx)
            {
                pill.Background = activeBg;
                pill.BorderBrush = activeBorder;
                label.Foreground = activeFg;
            }
            else
            {
                pill.Background = idleBg;
                pill.BorderBrush = idleBorder;
                label.Foreground = idleFg;
            }
        }
    }

    private async void BrowseDirButton_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Select Installation Directory",
                AllowMultiple = false
            });
            if (folders != null && folders.Count > 0)
            {
                var path = folders[0].Path.LocalPath;
                if (!string.IsNullOrWhiteSpace(path))
                {
                    InstallDirTextBox.Text = path;
                }
            }
        }
        catch { }
    }

    private void BackButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        NavigateToStep(WizardStep.Welcome);
    }

    private void CancelButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_isBusy && _cts != null)
        {
            _cts.Cancel();
            CancelButton.IsEnabled = false;
            ProgressStatusText.Text = "Cancelling...";
            return;
        }
        Close();
    }

    private void SecondaryActionButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        if (_currentStep == WizardStep.Welcome)
        {
            NavigateToStep(WizardStep.UninstallConfirm);
        }
        else if (_currentStep == WizardStep.Finish && _lastOperationSucceeded && !string.IsNullOrWhiteSpace(_lastInstalledRoot))
        {
            SetupEngine.LaunchInstalledApp(_lastInstalledRoot);
            Close();
        }
    }

    private async void PrimaryActionButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_isBusy) return;

        switch (_currentStep)
        {
            case WizardStep.Welcome:
                NavigateToStep(WizardStep.Options);
                break;

            case WizardStep.Options:
                await StartInstallAsync();
                break;

            case WizardStep.UninstallConfirm:
                await StartUninstallAsync();
                break;

            case WizardStep.Finish:
                Close();
                break;
        }
    }

    private async Task StartInstallAsync()
    {
        var mode = _existingInstall != null ? SetupMode.Upgrade : SetupMode.Install;
        var options = BuildOptionsFromUi(mode);

        if (PlatformUtils.IsWindows && options.Scope == InstallScope.AllUsers && !WindowsIntegration.IsProcessElevated())
        {
            var args = new System.Collections.Generic.List<string>
            {
                "--auto-install",
                "--all-users",
                "--install-dir", options.InstallDirectory,
                options.LaunchAfterInstall ? "--launch" : "--no-launch"
            };
            if (!options.CreateDesktopShortcut) args.Add("--no-desktop");
            if (!options.CreateStartMenuShortcut) args.Add("--no-start-menu");
            if (!options.RegisterProtocolHandlers) args.Add("--no-protocols");
            if (mode == SetupMode.Upgrade) args.Add("--repair");

            if (WindowsIntegration.RelaunchElevated(args.ToArray()))
            {
                Close();
                return;
            }
            ShowFinishResult(false, "Administrator Permission Required", "Elevation was cancelled. Choose 'Current User Only' to install without administrator privileges.", options.InstallDirectory);
            return;
        }

        _isBusy = true;
        _cts = new CancellationTokenSource();
        _logLines.Clear();
        ProgressHeaderText.Text = mode == SetupMode.Upgrade
            ? "Upgrading Universal Media Downloader..."
            : "Installing Universal Media Downloader...";
        SetupProgressBar.Value = 0;
        ProgressPercentText.Text = "0%";
        ProgressStatusText.Text = "Starting setup...";
        NavigateToStep(WizardStep.Progress);

        var progress = new Progress<(double Percent, string Status, string? LogLine)>(update =>
        {
            SetupProgressBar.Value = Math.Clamp(update.Percent, 0, 100);
            ProgressPercentText.Text = $"{update.Percent:0}%";
            ProgressStatusText.Text = update.Status;
            if (!string.IsNullOrWhiteSpace(update.LogLine))
            {
                _logLines.Add(update.LogLine);
                SetupLogListBox.ScrollIntoView(_logLines[^1]);
            }
        });

        try
        {
            var manifest = await _engine.InstallAsync(options, progress, _cts.Token);
            _lastInstalledRoot = manifest.InstallDirectory;
            ShowFinishResult(
                true,
                $"Universal Media Downloader v{manifest.Version} Installed",
                options.LaunchAfterInstall
                    ? "Installation succeeded and the application has been launched."
                    : "Installation succeeded. You can launch Universal Media Downloader now.",
                manifest.InstallDirectory);
        }
        catch (OperationCanceledException)
        {
            ShowFinishResult(false, "Installation Cancelled", "Setup was cancelled before completion.", options.InstallDirectory);
        }
        catch (Exception ex)
        {
            CrashReporter.RecordCrash(ex, "DesktopSetup");
            ShowFinishResult(false, "Installation Failed", $"{ex.GetType().Name}: {ex.Message}", options.InstallDirectory);
        }
        finally
        {
            _isBusy = false;
            _cts?.Dispose();
            _cts = null;
        }
    }

    private async Task StartUninstallAsync()
    {
        var options = BuildOptionsFromUi(SetupMode.Uninstall);
        if (_existingInstall != null)
        {
            options.Scope = _existingInstall.Scope;
            options.InstallDirectory = _existingInstall.InstallDirectory;
        }

        if (PlatformUtils.IsWindows && options.Scope == InstallScope.AllUsers && !WindowsIntegration.IsProcessElevated())
        {
            var args = new System.Collections.Generic.List<string> { "--uninstall", "--auto-install", "--all-users" };
            if (options.RemoveUserDataOnUninstall) args.Add("--remove-data");
            if (WindowsIntegration.RelaunchElevated(args.ToArray()))
            {
                Close();
                return;
            }
            ShowFinishResult(false, "Administrator Permission Required", "Administrator permission is required to uninstall a system-wide installation.", options.InstallDirectory);
            return;
        }

        _isBusy = true;
        _cts = new CancellationTokenSource();
        _logLines.Clear();
        ProgressHeaderText.Text = "Uninstalling Universal Media Downloader...";
        SetupProgressBar.Value = 0;
        ProgressPercentText.Text = "0%";
        ProgressStatusText.Text = "Removing files...";
        NavigateToStep(WizardStep.Progress);

        var progress = new Progress<(double Percent, string Status, string? LogLine)>(update =>
        {
            SetupProgressBar.Value = Math.Clamp(update.Percent, 0, 100);
            ProgressPercentText.Text = $"{update.Percent:0}%";
            ProgressStatusText.Text = update.Status;
            if (!string.IsNullOrWhiteSpace(update.LogLine))
            {
                _logLines.Add(update.LogLine);
                SetupLogListBox.ScrollIntoView(_logLines[^1]);
            }
        });

        try
        {
            await _engine.UninstallAsync(_existingInstall, options, progress, _cts.Token);
            _lastInstalledRoot = string.Empty;
            ShowFinishResult(true, "Uninstall Complete", "Universal Media Downloader was removed from your computer.", options.InstallDirectory);
        }
        catch (Exception ex)
        {
            CrashReporter.RecordCrash(ex, "DesktopSetup");
            ShowFinishResult(false, "Uninstall Failed", $"{ex.GetType().Name}: {ex.Message}", options.InstallDirectory);
        }
        finally
        {
            _isBusy = false;
            _cts?.Dispose();
            _cts = null;
        }
    }

    private void ShowFinishResult(bool success, string title, string summary, string path)
    {
        _lastOperationSucceeded = success;

        FinishBanner.Background = Brush.Parse(success ? "#064E3B" : "#450A0A");
        FinishBanner.BorderBrush = Brush.Parse(success ? "#10B981" : "#EF4444");
        FinishIcon.Foreground = Brush.Parse(success ? "#6EE7B7" : "#FCA5A5");
        FinishIcon.Data = Geometry.Parse(success
            ? "M12,2A10,10 0 0,1 22,12A10,10 0 0,1 12,22A10,10 0 0,1 2,12A10,10 0 0,1 12,2M11,16.5L18,9.5L16.59,8.09L11,13.67L7.91,10.59L6.5,12L11,16.5Z"
            : "M13,13H11V7H13M13,17H11V15H13M12,2A10,10 0 0,0 2,12A10,10 0 0,0 12,22A10,10 0 0,0 22,12A10,10 0 0,0 12,2Z");

        FinishTitleText.Foreground = Brush.Parse(success ? "#ECFDF5" : "#FEF2F2");
        FinishSummaryText.Foreground = Brush.Parse(success ? "#A7F3D0" : "#FECACA");
        FinishTitleText.Text = title;
        FinishSummaryText.Text = summary;
        FinishPathText.Text = path;

        NavigateToStep(WizardStep.Finish);
    }

    private static string DetectFriendlyPlatformLabel()
    {
        var arch = RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
        if (PlatformUtils.IsWindows) return $"Windows {arch}";
        if (PlatformUtils.IsMacOS) return $"macOS {arch}";
        if (PlatformUtils.IsLinux) return $"Linux {arch}";
        return $"{RuntimeInformation.OSDescription} {arch}";
    }
}
