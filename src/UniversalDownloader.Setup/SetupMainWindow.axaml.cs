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
    private bool _isArabic;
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

        _isArabic = string.Equals(_cli.Language, "ar", StringComparison.OrdinalIgnoreCase)
            || (string.IsNullOrWhiteSpace(_cli.Language) && SetupLocalization.DetectDefaultArabic());

        _existingInstall = skipDetectForTest ? existingOverride : (existingOverride ?? SetupPaths.DetectExistingInstallation());
        InitializeOptionsFromState();
        ApplyLanguage(_isArabic);

        ScopeCurrentUserRadio.IsCheckedChanged += (_, _) =>
        {
            if (ScopeCurrentUserRadio.IsChecked == true)
            {
                OnScopeSelectionChanged(InstallScope.CurrentUser);
            }
        };
        ScopeAllUsersRadio.IsCheckedChanged += (_, _) =>
        {
            if (ScopeAllUsersRadio.IsChecked == true)
            {
                OnScopeSelectionChanged(InstallScope.AllUsers);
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

        if (string.Equals(Environment.GetEnvironmentVariable("UD_SETUP_SMOKE_EXIT"), "1", StringComparison.OrdinalIgnoreCase))
        {
            Opened += (_, _) => Dispatcher.UIThread.Post(Close, DispatcherPriority.Background);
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
            InstallDirTextBox.Text = SetupPaths.ResolveInitialInstallDirectory(initialScope, _existingInstall, _cli.InstallDirectory);
        }
        finally
        {
            _isSyncingDir = false;
        }

        if (_cli.CreateStartMenuShortcut.HasValue) StartMenuCheck.IsChecked = _cli.CreateStartMenuShortcut.Value;
        if (_cli.CreateDesktopShortcut.HasValue) DesktopShortcutCheck.IsChecked = _cli.CreateDesktopShortcut.Value;
        if (_cli.RegisterProtocols.HasValue) ProtocolHandlersCheck.IsChecked = _cli.RegisterProtocols.Value;
        if (_cli.RegisterNativeMessaging.HasValue) NativeMessagingCheck.IsChecked = _cli.RegisterNativeMessaging.Value;
        if (_cli.LaunchAfterInstall.HasValue) LaunchAfterInstallCheck.IsChecked = _cli.LaunchAfterInstall.Value;
        RemoveUserDataCheck.IsChecked = _cli.RemoveUserData;

        RefreshLocalizedDynamicCopy();
    }

    private string Tr(string key) => SetupLocalization.T(_isArabic, key);

    internal void ApplyLanguage(bool isArabic)
    {
        _isArabic = isArabic;
        FlowDirection = SetupLocalization.GetFlowDirection(isArabic);

        Title = Tr("window.title");
        AppTitleText.Text = Tr("app.title");
        HeaderSubtitleText.Text = Tr("header.subtitle");
        LangToggleButton.Content = Tr("lang.toggle");

        Step1Label.Text = Tr("step.1");
        Step2Label.Text = Tr("step.2");
        Step3Label.Text = Tr("step.3");
        Step4Label.Text = Tr("step.4");

        WelcomeTitleText.Text = Tr("welcome.title");
        WelcomeBodyText.Text = Tr("welcome.body");
        ExistingInstallTitle.Text = Tr("welcome.existing.title");
        WelcomeFeaturesTitleText.Text = Tr("welcome.features.title");
        WelcomeFeature1Text.Text = Tr("welcome.feature.1");
        WelcomeFeature2Text.Text = Tr("welcome.feature.2");
        WelcomeFeature3Text.Text = Tr("welcome.feature.3");
        PayloadSourceLabelText.Text = Tr("welcome.payload.title");
        LicenseNoticeText.Text = Tr("welcome.license");

        OptionsTitleText.Text = Tr("options.title");
        ScopeSectionTitleText.Text = Tr("options.scope.title");
        ScopeCurrentUserRadio.Content = Tr("options.scope.current");
        ScopeAllUsersRadio.Content = Tr("options.scope.all");
        DestFolderTitleText.Text = Tr("options.dir.title");
        BrowseDirButton.Content = Tr("options.dir.browse");
        IntegrationSectionTitleText.Text = Tr("options.integration.title");
        StartMenuCheck.Content = Tr("options.startmenu");
        DesktopShortcutCheck.Content = Tr("options.desktop");
        ProtocolHandlersCheck.Content = Tr("options.protocols");
        NativeMessagingCheck.Content = Tr("options.native");
        LaunchAfterInstallCheck.Content = Tr("options.launch");

        UninstallTitleText.Text = Tr("uninstall.title");
        UninstallCleanupTitleText.Text = Tr("uninstall.cleanup.title");
        RemoveUserDataCheck.Content = Tr("uninstall.removedata");
        UninstallNoteText.Text = Tr("uninstall.note");

        FinishLocationLabelText.Text = Tr("finish.location");

        RefreshLocalizedDynamicCopy();
        NavigateToStep(_currentStep);
    }

    private void RefreshLocalizedDynamicCopy()
    {
        var initialScope = ScopeAllUsersRadio.IsChecked == true ? InstallScope.AllUsers : InstallScope.CurrentUser;
        EstimatedSpaceText.Text = _payloadInfo.EstimatedBytes > 0
            ? $"{Tr("options.space.prefix")}{PlatformUtils.FormatBytes(Math.Max(_payloadInfo.EstimatedBytes, 25 * 1024 * 1024))}"
            : Tr("options.space.fallback");

        if (_existingInstall != null)
        {
            ExistingInstallBanner.IsVisible = true;
            var verText = string.IsNullOrWhiteSpace(_existingInstall.InstalledVersion)
                ? Tr("welcome.existing.detected")
                : (_isArabic ? $"الإصدار المثبّت: v{_existingInstall.InstalledVersion}" : $"Installed version: v{_existingInstall.InstalledVersion}");
            ExistingInstallDetails.Text = _isArabic
                ? $"{verText} في {_existingInstall.InstallDirectory}. تابع للترقية أو الإصلاح، أو اختر إزالة التثبيت."
                : $"{verText} at {_existingInstall.InstallDirectory}. Continue to upgrade/repair, or choose Uninstall.";
            UninstallTargetText.Text = _isArabic
                ? $"سيتم إزالة Universal Media Downloader من:\n{_existingInstall.InstallDirectory}"
                : $"Remove Universal Media Downloader from:\n{_existingInstall.InstallDirectory}";
        }
        else
        {
            ExistingInstallBanner.IsVisible = false;
            var targetDir = SetupPaths.GetDefaultInstallDirectory(initialScope);
            UninstallTargetText.Text = _isArabic
                ? $"سيتم إزالة Universal Media Downloader من:\n{targetDir}"
                : $"Remove Universal Media Downloader from:\n{targetDir}";
        }
    }

    private void LangToggleButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        ApplyLanguage(!_isArabic);
    }

    internal void OnScopeSelectionChanged(InstallScope? explicitScope = null)
    {
        if (_isSyncingDir) return;
        var scope = explicitScope ?? (ScopeAllUsersRadio.IsChecked == true ? InstallScope.AllUsers : InstallScope.CurrentUser);
        var currentDir = InstallDirTextBox.Text;

        bool shouldSwitchToScopeDefault =
            SetupPaths.IsKnownDefaultInstallDirectory(currentDir) ||
            SetupPaths.IsDirectoryMismatchedWithScope(scope, currentDir) ||
            (_existingInstall != null &&
             SetupPaths.PathsEqual(currentDir, _existingInstall.InstallDirectory) &&
             (SetupPaths.IsLegacyInstallDirectory(_existingInstall.InstallDirectory) ||
              SetupPaths.IsDirectoryMismatchedWithScope(scope, _existingInstall.InstallDirectory)));

        if (shouldSwitchToScopeDefault)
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
            UpdateInstallPrimaryButtonLabel(scope);
        }
    }

    private void UpdateInstallPrimaryButtonLabel(InstallScope? explicitScope = null)
    {
        var scope = explicitScope ?? (ScopeAllUsersRadio.IsChecked == true ? InstallScope.AllUsers : InstallScope.CurrentUser);
        bool needsAdmin = (PlatformUtils.IsWindows && scope == InstallScope.AllUsers && !WindowsIntegration.IsProcessElevated())
            || (PlatformUtils.IsLinux && scope == InstallScope.AllUsers && !UnixIntegration.IsLinuxRoot());
        if (needsAdmin)
        {
            PrimaryActionButton.Content = _existingInstall != null ? Tr("btn.upgrade_admin") : Tr("btn.install_now_admin");
        }
        else
        {
            PrimaryActionButton.Content = _existingInstall != null ? Tr("btn.install_upgrade") : Tr("btn.install_now");
        }
    }

    internal SetupOptions BuildOptionsFromUi(SetupMode mode)
    {
        var scope = ScopeAllUsersRadio.IsChecked == true ? InstallScope.AllUsers : InstallScope.CurrentUser;
        var dir = (InstallDirTextBox.Text ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(dir) ||
            (mode != SetupMode.Uninstall && SetupPaths.IsDirectoryMismatchedWithScope(scope, dir)))
        {
            dir = SetupPaths.GetDefaultInstallDirectory(scope);
        }

        return new SetupOptions
        {
            Scope = scope,
            InstallDirectory = dir,
            CreateStartMenuShortcut = StartMenuCheck.IsChecked == true,
            CreateDesktopShortcut = DesktopShortcutCheck.IsChecked == true,
            RegisterProtocolHandlers = ProtocolHandlersCheck.IsChecked == true,
            RegisterNativeMessaging = NativeMessagingCheck.IsChecked == true,
            LaunchAfterInstall = LaunchAfterInstallCheck.IsChecked == true,
            RemoveUserDataOnUninstall = RemoveUserDataCheck.IsChecked == true,
            RequestedMode = mode,
            ReplaceInstallDirectories = new System.Collections.Generic.List<string>(_cli.ReplaceDirectories)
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
        BackButton.Content = Tr("btn.back");
        SecondaryActionButton.IsVisible = step == WizardStep.Welcome && _existingInstall != null;
        SecondaryActionButton.Content = Tr("btn.uninstall");

        CancelButton.IsVisible = step != WizardStep.Finish;
        CancelButton.IsEnabled = !_isBusy || step == WizardStep.Progress;
        CancelButton.Content = step == WizardStep.Progress ? Tr("btn.cancel") : Tr("btn.close");

        switch (step)
        {
            case WizardStep.Welcome:
                PrimaryActionButton.IsVisible = true;
                PrimaryActionButton.IsEnabled = true;
                PrimaryActionButton.Content = _existingInstall != null ? Tr("btn.upgrade_repair") : Tr("btn.configure");
                break;
            case WizardStep.Options:
                PrimaryActionButton.IsVisible = true;
                PrimaryActionButton.IsEnabled = true;
                UpdateInstallPrimaryButtonLabel();
                break;
            case WizardStep.UninstallConfirm:
                PrimaryActionButton.IsVisible = true;
                PrimaryActionButton.IsEnabled = true;
                PrimaryActionButton.Content = Tr("btn.uninstall_now");
                break;
            case WizardStep.Progress:
                PrimaryActionButton.IsVisible = false;
                break;
            case WizardStep.Finish:
                PrimaryActionButton.IsVisible = true;
                PrimaryActionButton.IsEnabled = true;
                PrimaryActionButton.Content = Tr("btn.finish");
                if (_lastOperationSucceeded && !string.IsNullOrWhiteSpace(_lastInstalledRoot) && Directory.Exists(_lastInstalledRoot))
                {
                    SecondaryActionButton.IsVisible = true;
                    SecondaryActionButton.Background = Brush.Parse("#1E293B");
                    SecondaryActionButton.Foreground = Brush.Parse("#E2E8F0");
                    SecondaryActionButton.Content = Tr("btn.launch");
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
                Title = Tr("options.dir.picker"),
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
            ProgressStatusText.Text = Tr("progress.cancelling");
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
        if (!string.Equals(InstallDirTextBox.Text?.Trim(), options.InstallDirectory, StringComparison.Ordinal))
        {
            _isSyncingDir = true;
            try { InstallDirTextBox.Text = options.InstallDirectory; }
            finally { _isSyncingDir = false; }
        }

        bool needsWindowsAdmin = PlatformUtils.IsWindows && options.Scope == InstallScope.AllUsers && !WindowsIntegration.IsProcessElevated();
        bool needsLinuxRoot = PlatformUtils.IsLinux && options.Scope == InstallScope.AllUsers && !UnixIntegration.IsLinuxRoot();
        if (needsWindowsAdmin || needsLinuxRoot)
        {
            var args = new System.Collections.Generic.List<string>
            {
                "--auto-install",
                "--all-users",
                "--install-dir", options.InstallDirectory,
                "--lang", _isArabic ? "ar" : "en",
                options.LaunchAfterInstall ? "--launch" : "--no-launch"
            };
            if (!options.CreateDesktopShortcut) args.Add("--no-desktop");
            if (!options.CreateStartMenuShortcut) args.Add("--no-start-menu");
            if (!options.RegisterProtocolHandlers) args.Add("--no-protocols");
            if (!options.RegisterNativeMessaging) args.Add("--no-native-messaging");
            if (mode == SetupMode.Upgrade) args.Add("--repair");
            foreach (var oldInstall in SetupPaths.DetectAllExistingInstallations())
            {
                if (!SetupPaths.PathsEqual(oldInstall.InstallDirectory, options.InstallDirectory))
                {
                    args.Add("--replace-dir");
                    args.Add(oldInstall.InstallDirectory);
                }
            }

            bool relaunched = needsWindowsAdmin
                ? WindowsIntegration.RelaunchElevated(args.ToArray())
                : UnixIntegration.RelaunchLinuxElevated(args.ToArray());

            if (relaunched)
            {
                Close();
                return;
            }
            ShowFinishResult(false, Tr("finish.admin.title"), Tr("finish.admin.install"), options.InstallDirectory);
            return;
        }

        _isBusy = true;
        _cts = new CancellationTokenSource();
        _logLines.Clear();
        ProgressHeaderText.Text = mode == SetupMode.Upgrade
            ? Tr("progress.upgrading")
            : Tr("progress.installing");
        SetupProgressBar.Value = 0;
        ProgressPercentText.Text = "0%";
        ProgressStatusText.Text = Tr("progress.starting");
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
                _isArabic
                    ? $"تم تثبيت Universal Media Downloader v{manifest.Version}"
                    : $"Universal Media Downloader v{manifest.Version} Installed",
                options.LaunchAfterInstall
                    ? Tr("finish.ok.launched")
                    : Tr("finish.ok.ready"),
                manifest.InstallDirectory);
        }
        catch (OperationCanceledException)
        {
            ShowFinishResult(false, Tr("finish.cancelled.title"), Tr("finish.cancelled.summary"), options.InstallDirectory);
        }
        catch (Exception ex)
        {
            CrashReporter.RecordCrash(ex, "DesktopSetup");
            ShowFinishResult(false, Tr("finish.failed.title"), $"{ex.GetType().Name}: {ex.Message}", options.InstallDirectory);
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

        bool needsWindowsAdmin = PlatformUtils.IsWindows && options.Scope == InstallScope.AllUsers && !WindowsIntegration.IsProcessElevated();
        bool needsLinuxRoot = PlatformUtils.IsLinux && options.Scope == InstallScope.AllUsers && !UnixIntegration.IsLinuxRoot();
        if (needsWindowsAdmin || needsLinuxRoot)
        {
            var args = new System.Collections.Generic.List<string> { "--uninstall", "--auto-install", "--all-users", "--lang", _isArabic ? "ar" : "en" };
            if (options.RemoveUserDataOnUninstall) args.Add("--remove-data");
            bool relaunched = needsWindowsAdmin
                ? WindowsIntegration.RelaunchElevated(args.ToArray())
                : UnixIntegration.RelaunchLinuxElevated(args.ToArray());
            if (relaunched)
            {
                Close();
                return;
            }
            ShowFinishResult(false, Tr("finish.admin.title"), Tr("finish.admin.uninstall"), options.InstallDirectory);
            return;
        }

        _isBusy = true;
        _cts = new CancellationTokenSource();
        _logLines.Clear();
        ProgressHeaderText.Text = Tr("progress.uninstalling");
        SetupProgressBar.Value = 0;
        ProgressPercentText.Text = "0%";
        ProgressStatusText.Text = Tr("progress.removing");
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
            ShowFinishResult(true, Tr("finish.uninstall.ok.title"), Tr("finish.uninstall.ok.summary"), options.InstallDirectory);
        }
        catch (Exception ex)
        {
            CrashReporter.RecordCrash(ex, "DesktopSetup");
            ShowFinishResult(false, Tr("finish.uninstall.failed.title"), $"{ex.GetType().Name}: {ex.Message}", options.InstallDirectory);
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
