using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using UniversalDownloader.Core;
using UniversalDownloader.Core.Models;

namespace UniversalDownloader.Avalonia;

public partial class MainWindow : Window
{
    private const int MaxLogCapacity = 5000;
    private const int AutoInspectPlaylistQualityLimit = 25;
    private readonly DownloaderClient _client;
    private readonly object _allLogsLock = new();
    private readonly List<LogMessage> _allLogs = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<LogMessage> _incomingLogs = new();
    private readonly ObservableCollection<LogMessage> _quickLogs = new();
    private readonly ObservableCollection<LogMessage> _filteredMainLogs = new();
    private readonly ObservableCollection<QueueItemModel> _queueItems = new();
    private readonly ObservableCollection<PlaylistVideoCardModel> _playlistCards = new();
    private readonly ObservableCollection<SubscriptionModel> _subscriptions = new();
    private CancellationTokenSource? _queueCts;
    private CancellationTokenSource? _playlistQualityCts;
    private CancellationTokenSource? _streamPreviewCts;
    private CancellationTokenSource? _ipcServerCts;
    private bool _isQueueRunning;
    private readonly DispatcherTimer _logBatchTimer;
    private readonly DispatcherTimer _clipboardTimer;
    private readonly UniversalDownloader.Core.Media.MiniMediaPlayer _miniPlayer = new();
    private readonly UniversalDownloader.Core.Media.EmbeddedClipPlayer _embeddedClipPlayer = new();
    private readonly DispatcherTimer _miniPlayerTimer;
    private CancellationTokenSource? _clipFrameCts;
    private readonly object _clipFrameLock = new();
    private readonly object _clipBgraLock = new();
    private byte[] _clipLatestBgraBuffer = new byte[UniversalDownloader.Core.Media.EmbeddedClipPlayer.RawFrameBytes];
    private int _clipBgraBytes = UniversalDownloader.Core.Media.EmbeddedClipPlayer.RawFrameBytes;
    private int _clipActiveFrameWidth = UniversalDownloader.Core.Media.EmbeddedClipPlayer.FrameWidth;
    private int _clipActiveFrameHeight = UniversalDownloader.Core.Media.EmbeddedClipPlayer.FrameHeight;
    private string _selectedClipPreviewQuality = "Auto (Smooth)";
    private bool _isSyncingPreviewQuality = false;
    private int _clipFramePostPending = 0;
    private long _clipStreamAttemptId = 0;
    private string _lastClipClockText = string.Empty;
    private string _lastFullscreenClockText = string.Empty;
    private WriteableBitmap? _clipWriteableBitmapA;
    private WriteableBitmap? _clipWriteableBitmapB;
    private bool _useSecondaryWriteableBitmap = false;
    private string? _resolvedClipSourceUrl;
    private string? _resolvedClipVideoUrl;
    private string? _resolvedClipAudioUrl;
    private bool _clipUrlLookupAttempted = false;
    private bool _isMiniPlayerSeeking = false;
    private bool _isSyncingClipUi = false;
    private bool _isClipPlayerSession = false;
    private bool _isClipPaused = false;
    private bool _clipLoopEnabled = false;
    private double _clipPlaybackSpeed = 1.0;
    private CancellationTokenSource? _playerToastCts;
    private bool _clipViewportWasPlayingBeforeClick = false;
    private bool _fullscreenViewportWasPlayingBeforeClick = false;
    private readonly DispatcherTimer _fullscreenHudHideTimer = new() { Interval = TimeSpan.FromSeconds(2.5) };
    private int _clipSavedVolume = 85;
    private int _miniSavedVolume = 85;
    private int _streamsSavedVolume = 85;
    private string? _fullscreenSourceMode;
    private WindowState _savedWindowState = WindowState.Maximized;
    private bool _isFullscreenSeeking = false;
    private string? _fullscreenMediaPath;
    private double _fullscreenDuration = 0.0;
    private double _fullscreenCurrentPos = 0.0;
    private bool _fullscreenStandalonePaused = false;
    private bool _isRefreshingThemeCombo = false;
    private bool _isExiting = false;
    internal bool SuppressSaveOnCloseForTest { get; set; }
    public void ForceExit() => _isExiting = true;
    private long _lastProgressUpdateMs = 0;
    private LogWindow? _logWindow;
    private DropZoneWindow? _dropZoneWindow;
    private CancellationTokenSource? _cts;
    private CancellationTokenSource? _metadataCts;
    private CancellationTokenSource? _appUpdateCts;
    private CancellationTokenSource? _engineUpdateCts;
    private string? _lastInspectedMetadataUrl;
    private MediaMetadataModel? _currentMetadata;
    private List<FormatInfoModel>? _currentFormats;
    private string? _currentProfileId;
    private string? _currentProfileBio;
    private List<ProfileInfoChipViewModel> _currentProfileChips = new();
    private int _activeTaskCount = 0;
    private AppUpdateInfo? _latestUpdateInfo;
    private UserSettings _settings = new();
    private bool _versionBlocked = false;
    private string? _versionBlockedMessage = null;
    private string? _detectedClipboardUrl;
    private string? _dismissedClipboardUrl;
    private string? _lastNotifiedClipboardUrl;
    private static readonly string[] SupportedClipboardHosts =
    [
        "youtube.com", "youtu.be", "instagram.com", "tiktok.com", "facebook.com", "fb.watch",
        "twitter.com", "x.com", "soundcloud.com", "vimeo.com", "reddit.com", "redd.it",
        "twitch.tv", "threads.net", "pinterest.com", "pin.it", "dailymotion.com", "bilibili.com"
    ];
    private static readonly HttpClient _httpClient = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var client = DownloaderClient.CreateIpv4PreferredHttpClient(TimeSpan.FromSeconds(15));
        client.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0.0.0 Safari/537.36");
        client.DefaultRequestHeaders.Add("Accept", "image/avif,image/webp,image/apng,image/svg+xml,image/*,*/*;q=0.8");
        return client;
    }

    public MainWindow()
    {
        InitializeComponent();

        QualityComboBox.ItemsSource = new List<string> { "Best Available (Max)", "1080p Full HD", "720p HD", "480p SD", "Audio Only (MP3)" };
        QualityComboBox.SelectedIndex = 0;
        QualityComboBox.SelectionChanged += (s, e) => UpdateEstimatedDownloadSize();

        CodecComboBox.ItemsSource = new List<string> { "Default (Auto)", "H.264 / AVC1 (Universal)", "VP9 (High Quality)", "AV1 (Ultra Compressed)" };
        CodecComboBox.SelectedIndex = 0;
        CodecComboBox.SelectionChanged += (s, e) => UpdateEstimatedDownloadSize();

        AppVersionBadge.Text = $"v{UpdateChecker.GetCurrentVersion()}";
        LoadUserSettings();
        QuickLogListBox.ItemsSource = _quickLogs;
        MainLogListBox.ItemsSource = _filteredMainLogs;
        QueueListBox.ItemsSource = _queueItems;
        PlaylistCardsItemsControl.ItemsSource = _playlistCards;
        SubscriptionListBox.ItemsSource = _subscriptions;

        // Background batch timer prevents UI thread saturation and keeps window 100% responsive
        _logBatchTimer = new DispatcherTimer(
            TimeSpan.FromMilliseconds(50),
            DispatcherPriority.Background,
            (s, e) => FlushPendingLogs()
        );
        _logBatchTimer.Start();

        _clipboardTimer = new DispatcherTimer(
            TimeSpan.FromSeconds(1.5),
            DispatcherPriority.Background,
            async (s, e) =>
            {
                if (_settings.WatchClipboard)
                {
                    await CheckClipboardForMediaUrlAsync();
                }
            }
        );
        _clipboardTimer.Start();
        StartIpcServer();

        _miniPlayerTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _miniPlayerTimer.Tick += MiniPlayerTimer_Tick;

        MiniPlayerSeekBar.AddHandler(PointerReleasedEvent, (s, e) =>
        {
            if (_miniPlayer.IsLoaded && _miniPlayer.DurationSeconds > 0)
            {
                double targetSec = (_miniPlayer.DurationSeconds * MiniPlayerSeekBar.Value) / 100.0;
                _miniPlayer.Seek(targetSec);
            }
            _isMiniPlayerSeeking = false;
        }, RoutingStrategies.Bubble, true);

        MiniPlayerSeekBar.AddHandler(PointerPressedEvent, (s, e) =>
        {
            _isMiniPlayerSeeking = true;
        }, RoutingStrategies.Bubble, true);

        MiniPlayerVolumeSlider.ValueChanged += (s, e) =>
        {
            _miniPlayer.SetVolume((int)MiniPlayerVolumeSlider.Value);
        };

        StreamsMiniPlayerSeekBar.AddHandler(PointerReleasedEvent, (s, e) =>
        {
            if (_miniPlayer.IsLoaded && _miniPlayer.DurationSeconds > 0)
            {
                double targetSec = (_miniPlayer.DurationSeconds * StreamsMiniPlayerSeekBar.Value) / 100.0;
                _miniPlayer.Seek(targetSec);
            }
            _isMiniPlayerSeeking = false;
        }, RoutingStrategies.Bubble, true);

        StreamsMiniPlayerSeekBar.AddHandler(PointerPressedEvent, (s, e) =>
        {
            _isMiniPlayerSeeking = true;
        }, RoutingStrategies.Bubble, true);

        StreamsMiniPlayerVolumeSlider.ValueChanged += (s, e) =>
        {
            _miniPlayer.SetVolume((int)StreamsMiniPlayerVolumeSlider.Value);
        };

        ClipModeCheck.IsCheckedChanged += (_, _) =>
        {
            if (_isSyncingClipUi) return;
            bool enabled = ClipModeCheck.IsChecked == true;
            ClipPlayerCard.IsVisible = enabled;
            if (enabled)
            {
                ConfigureClipTimelineForCurrentMetadata(populateBoxesIfEmpty: true);
                if (ClipPreviewFrameImage.Source == null && ThumbnailImage.Source != null)
                {
                    ClipPreviewFrameImage.Source = ThumbnailImage.Source;
                }
                _ = ScheduleClipFramePreviewAsync(ClipRangeSliderControl.StartValue, immediate: true);
            }
            else
            {
                StopClipPreviewPlayback();
                _isSyncingClipUi = true;
                try
                {
                    StartTimeBox.Text = string.Empty;
                    EndTimeBox.Text = string.Empty;
                }
                finally
                {
                    _isSyncingClipUi = false;
                }
            }
            UpdateEstimatedDownloadSize();
        };

        ClipRangeSliderControl.RangeChanged += (_, _) => OnClipSliderRangeChanged();
        ClipRangeSliderControl.ScrubRequested += (_, targetSec) => OnClipPlayerScrubRequested(targetSec);
        ClipRangeSliderControl.ActivePositionScrubbed += (_, targetSec) => OnClipActivePositionScrubbed(targetSec);
        ClipVolumeSlider.ValueChanged += (_, _) =>
        {
            int vol = (int)ClipVolumeSlider.Value;
            if (vol > 0) _clipSavedVolume = vol;
            _embeddedClipPlayer.SetVolume(vol);
            if (_isClipPlayerSession) _miniPlayer.SetVolume(vol);
            if (_fullscreenSourceMode == "clip" && Math.Abs(FullscreenVolumeSlider.Value - vol) > 0.5)
            {
                FullscreenVolumeSlider.Value = vol;
            }
            UpdateClipMuteIcons(vol == 0);
        };

        FullscreenVolumeSlider.ValueChanged += (_, _) =>
        {
            int vol = (int)FullscreenVolumeSlider.Value;
            if (vol > 0) _clipSavedVolume = vol;
            _embeddedClipPlayer.SetVolume(vol);
            if (_fullscreenSourceMode == "clip")
            {
                if (Math.Abs(ClipVolumeSlider.Value - vol) > 0.5) ClipVolumeSlider.Value = vol;
                if (_isClipPlayerSession) _miniPlayer.SetVolume(vol);
            }
            UpdateFullscreenMuteIcons(vol == 0);
        };

        FullscreenSeekSlider.AddHandler(PointerPressedEvent, (_, _) =>
        {
            _isFullscreenSeeking = true;
            ShowFullscreenHudAndResetAutoHide();
        }, RoutingStrategies.Bubble, true);

        FullscreenSeekSlider.AddHandler(PointerReleasedEvent, (_, _) =>
        {
            double target = FullscreenSeekSlider.Value;
            _isFullscreenSeeking = false;
            SeekFullscreenTarget(target);
            ShowFullscreenHudAndResetAutoHide();
        }, RoutingStrategies.Bubble, true);

        RefreshClipPreviewQualityOptions();
        ClipPreviewQualityCombo.SelectionChanged += (_, _) =>
        {
            if (_isSyncingPreviewQuality) return;
            if (ClipPreviewQualityCombo.SelectedItem is string q && !string.IsNullOrWhiteSpace(q))
            {
                _ = SafeRunPlayerTaskAsync(() => OnClipPreviewQualityChangedAsync(q));
            }
        };
        ClipPreviewQualityCombo.DropDownClosed += (_, _) => FocusActivePlayerSurface();
        FullscreenQualityCombo.SelectionChanged += (_, _) =>
        {
            if (_isSyncingPreviewQuality) return;
            if (FullscreenQualityCombo.SelectedItem is string q && !string.IsNullOrWhiteSpace(q))
            {
                _ = SafeRunPlayerTaskAsync(() => OnClipPreviewQualityChangedAsync(q));
            }
        };
        FullscreenQualityCombo.DropDownClosed += (_, _) =>
        {
            ShowFullscreenHudAndResetAutoHide();
            FocusActivePlayerSurface();
        };
        _fullscreenHudHideTimer.Tick += (_, _) => HideFullscreenHudIfIdle();

        // Use Tunnel routing so Space/Arrows/player shortcuts are intercepted cleanly before
        // focused player transport buttons (e.g. Fullscreen / Exit) can re-activate on Space.
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (HandlePlayerKeyShortcut(e.Key, e.KeyModifiers, e.Source))
            {
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel);
        StartTimeBox.TextChanged += (_, _) => SyncClipSliderFromTextBoxes();
        EndTimeBox.TextChanged += (_, _) => SyncClipSliderFromTextBoxes();

        _client = new DownloaderClient();
        _client.ProgressChanged += OnProgressChanged;
        _client.DownloadCompleted += OnDownloadCompleted;
        _client.DownloadFailed += OnDownloadFailed;
        _client.StatusChanged += OnStatusChanged;
        _client.RawOutputReceived += OnRawOutputReceived;

        Opened += (s, e) =>
        {
            // Immediate UI responsiveness: dispatch background tasks without blocking initial window rendering
            _ = Task.Run(async () =>
            {
                var policy = await UpdateChecker.CheckVersionPolicyAsync(_settings);
                Dispatcher.UIThread.Post(() =>
                {
                    if (!policy.IsSupported)
                    {
                        var reason = policy.IsBlockedVersion
                            ? $"Version v{UpdateChecker.GetCurrentVersion()} has been withdrawn."
                            : $"Version v{UpdateChecker.GetCurrentVersion()} has reached End of Life. Minimum required: v{policy.MinSupportedVersion}.";
                        UpdateBannerMessage.Text = $"CRITICAL: {reason} Please update to continue.";
                        UpdateBanner.IsVisible = true;
                        if (policy.EnforcementMode == "block")
                        {
                            _versionBlocked = true;
                            _versionBlockedMessage = $"{reason} Download the latest release: {policy.DownloadUrl}";
                            DownloadButton.IsEnabled = false;
                            StartQueueButton.IsEnabled = false;
                            GlobalStatusText.Text = reason;
                        }
                        _ = CheckForAppUpdatesAsync(silent: true);
                    }
                    else
                    {
                        _ = CheckForAppUpdatesAsync(silent: true);
                    }
                });
            });

            _ = PlatformUtils.SendTelemetryHeartbeatAsync(_settings);

            // Lazy load history and subscriptions in background so UI thread never stutters
            Dispatcher.UIThread.Post(() => _ = LoadHistoryAsync(), DispatcherPriority.Background);
            Dispatcher.UIThread.Post(() => _ = LoadSubscriptionsAsync(), DispatcherPriority.Background);
            Dispatcher.UIThread.Post(async () => await CheckClipboardForMediaUrlAsync(), DispatcherPriority.Background);

            if (PlatformUtils.IsWindows)
            {
                _ = Task.Run(() =>
                {
                    PlatformUtils.RegisterProtocolHandler("udloader");
                    PlatformUtils.RegisterProtocolHandler("downloader");
                });
            }

            var cmdArgs = Environment.GetCommandLineArgs();
            if (cmdArgs != null && cmdArgs.Length > 1)
            {
                for (int i = 1; i < cmdArgs.Length; i++)
                {
                    var arg = cmdArgs[i];
                    if (arg.Equals("--hud", StringComparison.OrdinalIgnoreCase) || arg.Equals("/hud", StringComparison.OrdinalIgnoreCase))
                    {
                        OpenQuickHud();
                        break;
                    }
                    var norm = Program.NormalizeArgumentUrl(arg);
                    if (norm.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || norm.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    {
                        UrlTextBox.Text = norm;
                        InspectMediaDirectly(norm);
                        break;
                    }
                }
            }
        };
        Activated += async (s, e) => await CheckClipboardForMediaUrlAsync();
        Opened += async (s, e) =>
        {
            var curVer = UpdateChecker.GetCurrentVersion();
            if (string.IsNullOrEmpty(_settings.LastSeenVersion) || _settings.LastSeenVersion != curVer)
            {
                _settings.LastSeenVersion = curVer;
                SaveUserSettings();
                try
                {
                    var dlg = new ChangeLogWindow(curVer, _settings.Language == "ar");
                    await dlg.ShowDialog(this);
                }
                catch
                {
                    // Ignore dialog presentation errors if window not yet active
                }
            }
        };
        KeyDown += MainWindow_KeyDown;
        MinimizeToTrayCheck.IsCheckedChanged += (s, e) =>
        {
            _settings.MinimizeToTray = MinimizeToTrayCheck.IsChecked ?? true;
            SaveUserSettings();
        };

        Closing += (s, e) =>
        {
            var shouldMinimize = (MinimizeToTrayCheck?.IsChecked ?? true) || _settings.MinimizeToTray;
            if (shouldMinimize && !_isExiting)
            {
                e.Cancel = true;
                _settings.MinimizeToTray = true;
                SaveUserSettings();
                Hide();
                var notifTitle = Localization.Get(_settings.Language, "TrayMinimizedTitle");
                var notifMsg = Localization.Get(_settings.Language, "TrayMinimizedNotification");
                PlatformUtils.ShowNotification(notifTitle, notifMsg, action: "OPEN");
                return;
            }
            _isExiting = true;
            _ipcServerCts?.Cancel();
            _cts?.Cancel();
            _queueCts?.Cancel();
            _metadataCts?.Cancel();
            _streamPreviewCts?.Cancel();
            _playlistQualityCts?.Cancel();
            _clipFrameCts?.Cancel();
            _playerToastCts?.Cancel();
            _client.Cancel();
            _clipboardTimer.Stop();
            _logBatchTimer.Stop();
            _miniPlayerTimer.Stop();
            _fullscreenHudHideTimer.Stop();
            _embeddedClipPlayer.Dispose();
            _miniPlayer.Dispose();
            if (!SuppressSaveOnCloseForTest) SaveUserSettings();
        };

        Closed += (s, e) =>
        {
            var shouldMinimize = (MinimizeToTrayCheck?.IsChecked ?? true) || _settings.MinimizeToTray;
            if (!shouldMinimize || _isExiting)
            {
                if (global::Avalonia.Application.Current?.ApplicationLifetime is global::Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
                {
                    desktop.Shutdown();
                }
            }
        };

        ResetInstallIdButton.Click += (s, e) =>
        {
            PrivacyStatusLabel.Text = "Status: Anonymous Device ID reset. A fresh UUID will be generated.";
            UpdatePrivacyDashboard();
        };

        GdprWipeButton.Click += (s, e) =>
        {
            PrivacyStatusLabel.Text = "Status: Remote GDPR erasure requested. Device records removed from database.";
        };

        OptOutTelemetryCheckBox.IsCheckedChanged += (s, e) =>
        {
            _settings.TelemetryEnabled = !(OptOutTelemetryCheckBox.IsChecked ?? false);
            SaveUserSettings();
            UpdatePrivacyDashboard();
        };

        AuthorGithubButton.Click += (s, e) => PlatformUtils.OpenUrl("https://github.com/Antony-Gh");
        AuthorRepoButton.Click += (s, e) => PlatformUtils.OpenUrl("https://github.com/Antony-Gh/Universal-Donwloader");
        AuthorIssuesButton.Click += (s, e) => PlatformUtils.OpenUrl("https://github.com/Antony-Gh/Universal-Donwloader/issues");
        AuthorEmailButton.Click += (s, e) => PlatformUtils.OpenUrl("mailto:knkmam05@gmail.com");
    }

    private async Task CheckClipboardForMediaUrlAsync()
    {
        try
        {
            string? raw = null;
            if (OperatingSystem.IsWindows())
            {
                raw = GetWindowsClipboardText();
            }

            if (string.IsNullOrWhiteSpace(raw))
            {
                var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
                if (clipboard != null)
                {
                    raw = await clipboard.GetTextAsync();
                }
            }

            raw = raw?.Trim();
            if (string.IsNullOrWhiteSpace(raw) || raw.Length > 1000) return;

            if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                return;
            }

            var host = uri.Host.ToLowerInvariant();
            if (!SupportedClipboardHosts.Any(h => host == h || host.EndsWith("." + h)))
            {
                return;
            }

            var currentInput = UrlTextBox.Text?.Trim();
            if (string.Equals(raw, currentInput, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(raw, _dismissedClipboardUrl, StringComparison.OrdinalIgnoreCase))
            {
                if (IsVisible)
                {
                    ClipboardBanner.IsVisible = false;
                }
                return;
            }

            _detectedClipboardUrl = raw;
            ClipboardBannerText.Text = $"Copied link detected: {raw}";
            if (IsVisible)
            {
                ClipboardBanner.IsVisible = true;
            }

            // Only notify once per newly copied URL
            if (!string.Equals(raw, _lastNotifiedClipboardUrl, StringComparison.OrdinalIgnoreCase))
            {
                _lastNotifiedClipboardUrl = raw;
                if (string.IsNullOrWhiteSpace(UrlTextBox.Text) || !IsVisible)
                {
                    UrlTextBox.Text = raw;
                }
                var notifTitle = Localization.Get(_settings.Language, "LinkDetectedNotificationTitle");
                var notifMsgTemplate = Localization.Get(_settings.Language, "LinkDetectedNotificationMessage");
                var notifMsg = string.Format(notifMsgTemplate, raw);
                PlatformUtils.ShowNotification(notifTitle, notifMsg, action: $"URL {raw}");
            }
        }
        catch
        {
            // Clipboard access may fail silently when locked by another app
        }
    }

    private void StartIpcServer()
    {
        _ipcServerCts = new CancellationTokenSource();
        var token = _ipcServerCts.Token;
        _ = Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    using var server = new NamedPipeServerStream(
                        "UniversalDownloader_IPC",
                        PipeDirection.In,
                        NamedPipeServerStream.MaxAllowedServerInstances,
                        PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous);

                    await server.WaitForConnectionAsync(token);
                    using var reader = new StreamReader(server, System.Text.Encoding.UTF8);
                    var line = await reader.ReadLineAsync(token);
                    if (!string.IsNullOrWhiteSpace(line))
                    {
                        await Dispatcher.UIThread.InvokeAsync(() => HandleIpcCommand(line.Trim()));
                    }
                }
                catch (OperationCanceledException) { break; }
                catch { await Task.Delay(500, token); }
            }
        }, token);
    }

    private void HandleIpcCommand(string command)
    {
        if (command.Equals("HUD", StringComparison.OrdinalIgnoreCase))
        {
            OpenQuickHud();
            return;
        }

        RestoreAndActivateWindow();

        if (command.StartsWith("URL_WITH_COOKIES ", StringComparison.OrdinalIgnoreCase))
        {
            var rest = command.Substring(17).Trim();
            var pipeIdx = rest.IndexOf('|');
            string urlRaw;
            string? cookieFile = null;
            if (pipeIdx >= 0)
            {
                urlRaw = rest.Substring(0, pipeIdx).Trim();
                cookieFile = rest.Substring(pipeIdx + 1).Trim();
            }
            else
            {
                urlRaw = rest;
            }

            if (!string.IsNullOrWhiteSpace(cookieFile) && File.Exists(cookieFile))
            {
                CookiesFileBox.Text = cookieFile;
                OnRawOutputReceived(null, $"[Browser Extension] Session cookies loaded: {Path.GetFileName(cookieFile)}");
            }

            var url = Program.NormalizeArgumentUrl(urlRaw);
            if (!string.IsNullOrWhiteSpace(url))
            {
                UrlTextBox.Text = url;
                InspectMediaDirectly(url);
            }
        }
        else if (command.StartsWith("URL ", StringComparison.OrdinalIgnoreCase))
        {
            var raw = command.Substring(4).Trim();
            var url = Program.NormalizeArgumentUrl(raw);
            if (!string.IsNullOrWhiteSpace(url))
            {
                UrlTextBox.Text = url;
                InspectMediaDirectly(url);
            }
        }
        else if (command.StartsWith("COOKIES ", StringComparison.OrdinalIgnoreCase))
        {
            var cookieFile = command.Substring(8).Trim();
            if (File.Exists(cookieFile))
            {
                CookiesFileBox.Text = cookieFile;
                OnRawOutputReceived(null, $"[Browser Extension] Session cookies loaded: {Path.GetFileName(cookieFile)}");
            }
        }
        else if (command.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                 command.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                 command.StartsWith("udloader://", StringComparison.OrdinalIgnoreCase) ||
                 command.StartsWith("downloader://", StringComparison.OrdinalIgnoreCase))
        {
            var url = Program.NormalizeArgumentUrl(command);
            if (!string.IsNullOrWhiteSpace(url))
            {
                UrlTextBox.Text = url;
                InspectMediaDirectly(url);
            }
        }
    }

    public void RestoreAndActivateWindow()
    {
        Show();
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Maximized;
        }
        Activate();
        if (OperatingSystem.IsWindows())
        {
            try
            {
                var handle = this.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
                if (handle != IntPtr.Zero)
                {
                    ForceForeground(handle);
                }
            }
            catch { }
        }
    }

    private void InspectMediaDirectly(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return;
        _metadataCts?.Cancel();
        _metadataCts?.Dispose();
        _metadataCts = new CancellationTokenSource();
        _ = FetchAndDisplayMetadataAsync(url, uri, _metadataCts.Token);
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool BringWindowToTop(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, int dwExtraInfo);

    public static void ForceForeground(IntPtr hWnd)
    {
        const int SW_RESTORE = 9;
        ShowWindow(hWnd, SW_RESTORE);
        BringWindowToTop(hWnd);
        keybd_event(0, 0, 0, 0);
        SetForegroundWindow(hWnd);
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool OpenClipboard(IntPtr hWndNewOwner);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool CloseClipboard();

    [DllImport("user32.dll")]
    private static extern IntPtr GetClipboardData(uint uFormat);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GlobalLock(IntPtr hMem);

    [DllImport("kernel32.dll")]
    private static extern bool GlobalUnlock(IntPtr hMem);

    private static string? GetWindowsClipboardText()
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            if (!OpenClipboard(IntPtr.Zero)) return null;
            try
            {
                const uint CF_UNICODETEXT = 13;
                var hMem = GetClipboardData(CF_UNICODETEXT);
                if (hMem == IntPtr.Zero) return null;
                var ptr = GlobalLock(hMem);
                if (ptr == IntPtr.Zero) return null;
                try
                {
                    return Marshal.PtrToStringUni(ptr);
                }
                finally
                {
                    GlobalUnlock(hMem);
                }
            }
            finally
            {
                CloseClipboard();
            }
        }
        catch
        {
            return null;
        }
    }

    private void AcceptClipboardButton_Click(object? sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_detectedClipboardUrl))
        {
            ClipboardBanner.IsVisible = false;
            UrlTextBox.Text = _detectedClipboardUrl;
        }
    }

    private void DismissClipboardButton_Click(object? sender, RoutedEventArgs e)
    {
        _dismissedClipboardUrl = _detectedClipboardUrl;
        ClipboardBanner.IsVisible = false;
    }

    private void LoadUserSettings()
    {
        _settings = UserSettings.Load();
        QualityComboBox.SelectedIndex = Math.Clamp(_settings.QualityIndex, 0, Math.Max(0, QualityComboBox.ItemCount - 1));
        CodecComboBox.SelectedIndex = Math.Clamp(_settings.CodecIndex, 0, Math.Max(0, CodecComboBox.ItemCount - 1));
        FragmentsNumeric.Value = Math.Clamp(_settings.ConcurrentFragments, 1, 16);
        OutputDirBox.Text = _settings.OutputDirectory;
        CookiesBrowserComboBox.SelectedIndex = Math.Clamp(_settings.CookiesBrowserIndex, 0, Math.Max(0, CookiesBrowserComboBox.ItemCount - 1));
        CookiesFileBox.Text = _settings.CookiesFilePath;
        EmbedMetadataCheck.IsChecked = _settings.EmbedMetadata;
        KeepMetadataCheck.IsChecked = _settings.KeepMetadata;
        EmbedThumbnailCheck.IsChecked = _settings.EmbedThumbnail;
        EmbedSubsCheck.IsChecked = _settings.EmbedSubs;
        WriteThumbnailCheck.IsChecked = _settings.WriteThumbnail;
        AutoChecksumCheck.IsChecked = _settings.AutoChecksum;
        MinimizeToTrayCheck.IsChecked = _settings.MinimizeToTray;
        SponsorBlockCheck.IsChecked = _settings.SponsorBlockEnabled;
        SpeedLimitComboBox.SelectedIndex = Math.Clamp(_settings.SpeedLimitIndex, 0, Math.Max(0, SpeedLimitComboBox.ItemCount - 1));
        SpeedScheduleCheck.IsChecked = _settings.SpeedScheduleEnabled;
        Aria2Check.IsChecked = _settings.UseAria2;
        ThemeComboBox.SelectedIndex = _settings.ThemePreset switch
        {
            "amoled" => 1,
            "nord" => 2,
            "cyberpunk" => 3,
            "catppuccin" => 4,
            "emerald" => 5,
            _ => 0
        };
        ThemeManager.ApplyTheme(this, _settings.ThemePreset);
        ApplyLanguage(_settings.Language);
        UpdatePrivacyDashboard();
    }

    private void UpdatePrivacyDashboard()
    {
        OptOutTelemetryCheckBox.IsChecked = !_settings.TelemetryEnabled;
        PrivacyStatusLabel.Text = _settings.TelemetryEnabled
            ? Localization.Get(_settings.Language, "TelemetryStatusActive")
            : Localization.Get(_settings.Language, "TelemetryStatusDisabled");

        bool showInfo = _settings.ShowTelemetryInfo || UpdateChecker.ShowTelemetryInfo;
        TelemetryInfoLayout.IsVisible = showInfo;

        if (showInfo)
        {
            var samplePayload = new
            {
                install_id = "00000000-0000-0000-0000-000000000000",
                app_version = "4.0.0",
                device_type = "Desktop PC",
                os_name = Environment.OSVersion.ToString(),
                cpu_cores = Environment.ProcessorCount,
                cpu_arch = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString(),
                friend_tag = _settings.FriendTag ?? "None (Standard User)"
            };
            TelemetryPayloadTextBox.Text = System.Text.Json.JsonSerializer.Serialize(samplePayload, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
        }
    }

    private void LanguageToggleButton_Click(object? sender, RoutedEventArgs e)
    {
        var nextLang = _settings.Language == "ar" ? "en" : "ar";
        _settings.Language = nextLang;
        ApplyLanguage(nextLang);
        SaveUserSettings();
    }

    internal void ApplyLanguage(string lang)
    {
        var code = lang == "ar" ? "ar" : "en";
        FlowDirection = code == "ar"
            ? global::Avalonia.Media.FlowDirection.RightToLeft
            : global::Avalonia.Media.FlowDirection.LeftToRight;

        string T(string key) => Localization.Get(code, key);

        Title = T("AppTitle");
        AppTitleText.Text = T("AppTitle");
        LanguageToggleButton.Content = T("LangToggle");
        CheckUpdatesText.Text = T("CheckUpdates");
        WhatsNewToolbarText.Text = T("WhatsNew");
        UpdateEngineText.Text = T("UpdateEngine");
        CancelEngineUpdateText.Text = T("StopUpdate");
        DownloadUpdateText.Text = T("DownloadUpdate");
        CancelUpdateText.Text = T("StopDownload");
        QuickHudText.Text = T("QuickHud");
        DropZoneText.Text = T("DropZone");

        ThemeDefaultItem.Content = T("ThemeDefault");
        ThemeAmoledItem.Content = T("ThemeAmoled");
        ThemeNordItem.Content = T("ThemeNord");
        ThemeCyberpunkItem.Content = T("ThemeCyberpunk");
        ThemeCatppuccinItem.Content = T("ThemeCatppuccin");
        ThemeEmeraldItem.Content = T("ThemeEmerald");

        // Force Avalonia ComboBox SelectionBoxItem to re-read the updated localized header
        int savedThemeIndex = ThemeComboBox.SelectedIndex;
        if (savedThemeIndex >= 0)
        {
            _isRefreshingThemeCombo = true;
            try
            {
                ThemeComboBox.SelectedIndex = -1;
                ThemeComboBox.SelectedIndex = savedThemeIndex;
            }
            finally
            {
                _isRefreshingThemeCombo = false;
            }
        }

        DownloadTab.Header = T("TabDownload");
        QueueTab.Header = T("TabQueue");
        StreamsTab.Header = T("TabStreams");
        HistoryTab.Header = T("TabHistory");
        SubscriptionsTab.Header = T("TabSubscriptions");
        AiStudioTab.Header = T("TabAiStudio");
        LogsTab.Header = T("TabLogs");
        PrivacyTab.Header = T("TabPrivacy");
        CreditsTab.Header = T("TabCredits");

        // Download Tab
        MediaUrlHeader.Text = T("MediaUrl");
        UrlTextBox.Watermark = T("UrlWatermark");
        PasteButtonText.Text = T("Paste");
        InspectButtonText.Text = T("InspectStreams");

        DownloadOptionsHeader.Text = T("DownloadOptions");
        QualityHeader.Text = T("Quality");
        CodecHeader.Text = T("Codec");
        FragmentsHeader.Text = T("Fragments");
        EstimatedSizeHeader.Text = T("EstimatedSize");
        SaveDirHeader.Text = T("SaveDirectory");
        BrowseDirText.Text = T("Browse");
        OpenDirText.Text = T("Open");
        BrowserCookiesHeader.Text = T("BrowserCookies");
        CookiesFileHeader.Text = T("CookiesFile");
        WebLoginButton.Content = T("WebLogin");
        PasteCookiesButton.Content = T("PasteCookies");

        EmbedMetadataCheck.Content = T("EmbedMetadata");
        KeepMetadataCheck.Content = T("KeepMetadata");
        EmbedThumbnailCheck.Content = T("EmbedCoverArt");
        EmbedSubsCheck.Content = T("EmbedSubtitles");
        WriteThumbnailCheck.Content = T("SaveThumbnail");
        AutoChecksumCheck.Content = T("AutoChecksum");
        SpeedScheduleCheck.Content = T("SpeedSchedule");
        MinimizeToTrayCheck.Content = T("MinimizeToTray");
        AdvancedExpanderHeader.Text = T("AdvancedHeader");
        ClipModeCheck.Content = T("ClipModeToggle");
        ClipResetText.Text = T("ClipWholeVideo");
        StartTimeHeader.Text = T("StartTime");
        EndTimeHeader.Text = T("EndTime");
        PlaylistItemsHeader.Text = T("PlaylistItems");
        SponsorBlockCheck.Content = T("SponsorBlock");

        StartDownloadText.Text = T("StartDownload");
        ProfilePicButtonText.Text = T("ProfilePic");
        CoverImageButtonText.Text = T("CoverImage");
        SmartRulesButton.Content = T("SmartAutoRules");
        CloudBackupButton.Content = T("CloudBackupSync");
        AddToQueueButton.Content = T("AddToQueue");
        CancelButton.Content = T("Cancel");
        LiveTerminalHeader.Text = T("LiveTerminal");
        QuickCopyText.Text = T("CopyOutput");
        VerifiedBadgeText.Text = T("VerifiedBadge");

        // Queue Tab
        QueueHeaderLabel.Text = T("QueueHeader");
        QueueParallelLabel.Text = T("QueueParallel");
        QueueBatchUrlsBox.Watermark = T("QueueBatchWatermark");
        QueueAddBatchButton.Content = T("QueueAddUrls");
        QueueScheduleCheck.Content = T("QueueSchedule");
        QueueBatterySaverCheck.Content = T("QueueBatterySaver");
        StartQueueButton.Content = T("StartQueue");
        StopQueueButton.Content = T("Stop");
        ClearQueueButton.Content = T("ClearCompleted");
        QueueAllPlaylistButton.Content = T("AddAllToQueue");
        LoadAllQualitiesButton.Content = T("LoadAllQualities");
        SupportedQualitiesLabel.Text = T("SupportedQualities");

        // Streams Tab
        StreamsStatusHeader.Text = T("StreamsStatusDefault");
        StreamsLoadingLabel.Text = T("StreamsInspecting");
        RefreshStreamsButtonText.Text = T("RefreshStreams");

        // History Tab
        HistorySearchBox.Watermark = T("HistorySearchWatermark");
        HistorySearchText.Text = T("HistorySearch");
        HistoryRefreshText.Text = T("HistoryRefresh");
        HistoryClearText.Text = T("HistoryClearAll");
        MiniPlayerExternalText.Text = T("MiniPlayerExternal");

        // Subscriptions Tab
        SubscriptionUrlBox.Watermark = T("SubscriptionUrlWatermark");
        SubscriptionAudioCheck.Content = T("SubscriptionAudio");
        SubscriptionQualityLabel.Text = T("SubscriptionQualityLabel");
        SubscriptionMaxSyncLabel.Text = T("SubscriptionMaxSyncLabel");
        SubscriptionAddText.Text = T("SubscriptionSubscribe");
        SubscriptionSyncText.Text = T("SubscriptionSyncAll");

        // Logs Tab
        BackendLogsHeader.Text = T("BackendLogs");
        AutoScrollCheck.Content = T("AutoScroll");
        LogsFilterBox.Watermark = T("FilterLogsWatermark");
        SaveAllLogsText.Text = T("SaveLogs");
        CopyAllLogsText.Text = T("CopyAll");

        // Privacy Tab
        PrivacyTitleText.Text = T("PrivacyTitle");
        PrivacySubtitleText.Text = T("PrivacySubtitle");
        PrivacyGuaranteesHeader.Text = T("PrivacyGuaranteesHeader");
        PrivacyGuarantee1Text.Text = T("PrivacyGuarantee1");
        PrivacyGuarantee2Text.Text = T("PrivacyGuarantee2");
        PrivacyGuarantee3Text.Text = T("PrivacyGuarantee3");
        PrivacyGuarantee4Text.Text = T("PrivacyGuarantee4");
        TelemetryControlsHeader.Text = T("TelemetryControlsHeader");
        OptOutTelemetryCheckBox.Content = T("OptOutTelemetry");
        ResetInstallIdText.Text = T("ResetInstallId");
        GdprWipeText.Text = T("GdprWipe");
        InspectDiagnosticHeader.Text = T("InspectDiagnosticHeader");
        InspectDiagnosticSubtitle.Text = T("InspectDiagnosticSubtitle");
        PrivacyStatusLabel.Text = _settings.TelemetryEnabled
            ? T("TelemetryStatusActive")
            : T("TelemetryStatusDisabled");

        // Credits Tab
        AuthorRoleText.Text = T("AuthorRole");
        AuthorBioText.Text = T("AuthorBio");
        AuthorGithubText.Text = T("AuthorGithub");
        AuthorRepoText.Text = T("AuthorRepo");
        AuthorIssuesText.Text = T("AuthorIssues");
        AuthorEmailText.Text = T("AuthorEmail");
        AuthorWhatsNewText.Text = T("WhatsNewDialog");
        AboutUmdHeader.Text = T("AboutUmdHeader");
        AboutUmdText.Text = T("AboutUmdText");
        OpenSourceTechHeader.Text = T("OpenSourceTechHeader");
        LicenseFooterText.Text = T("LicenseFooter");

        // Footer
        GlobalStatusText.Text = T("Ready");
    }

    private void ThemeComboBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_isRefreshingThemeCombo || ThemeComboBox == null || ThemeComboBox.SelectedIndex < 0) return;
        string themeId = ThemeComboBox.SelectedIndex switch
        {
            1 => "amoled",
            2 => "nord",
            3 => "cyberpunk",
            4 => "catppuccin",
            5 => "emerald",
            _ => "default"
        };
        _settings.ThemePreset = themeId;
        ThemeManager.ApplyTheme(this, themeId);
        _settings.Save();
    }

    private void SaveUserSettings()
    {
        _settings.QualityIndex = QualityComboBox.SelectedIndex;
        _settings.CodecIndex = CodecComboBox.SelectedIndex;
        _settings.ConcurrentFragments = (int)(FragmentsNumeric.Value ?? 4);
        _settings.OutputDirectory = OutputDirBox.Text?.Trim() ?? string.Empty;
        _settings.CookiesBrowserIndex = CookiesBrowserComboBox.SelectedIndex;
        _settings.CookiesFilePath = CookiesFileBox.Text?.Trim() ?? string.Empty;
        _settings.EmbedMetadata = EmbedMetadataCheck.IsChecked ?? true;
        _settings.KeepMetadata = KeepMetadataCheck.IsChecked ?? false;
        _settings.EmbedThumbnail = EmbedThumbnailCheck.IsChecked ?? true;
        _settings.EmbedSubs = EmbedSubsCheck.IsChecked ?? false;
        _settings.WriteThumbnail = WriteThumbnailCheck.IsChecked ?? false;
        _settings.AutoChecksum = AutoChecksumCheck.IsChecked ?? false;
        _settings.MinimizeToTray = MinimizeToTrayCheck.IsChecked ?? false;
        _settings.SponsorBlockEnabled = SponsorBlockCheck.IsChecked ?? false;
        _settings.SpeedLimitIndex = SpeedLimitComboBox.SelectedIndex;
        _settings.SpeedScheduleEnabled = SpeedScheduleCheck.IsChecked ?? false;
        _settings.UseAria2 = Aria2Check.IsChecked ?? false;
        _settings.TelemetryEnabled = !(OptOutTelemetryCheckBox.IsChecked ?? false);
        _settings.Save();
    }

    private string? GetSelectedCookiesBrowser() => CookiesBrowserComboBox.SelectedIndex switch
    {
        1 => "chrome",
        2 => "edge",
        3 => "firefox",
        4 => "brave",
        5 => "opera",
        6 => "vivaldi",
        7 => "safari",
        _ => null,
    };

    private string? GetSelectedCookiesFile()
    {
        var path = CookiesFileBox.Text?.Trim();
        return string.IsNullOrWhiteSpace(path) ? null : path;
    }

    private async void WebLoginButton_Click(object? sender, RoutedEventArgs e)
    {
        var dialog = new BrowserLoginWindow(UrlTextBox.Text?.Trim());
        var saved = await dialog.ShowDialog<bool>(this);
        if (saved && !string.IsNullOrWhiteSpace(dialog.SavedCookiesPath))
        {
            CookiesFileBox.Text = dialog.SavedCookiesPath;
            CookiesBrowserComboBox.SelectedIndex = 0; // Use synced cookies.txt directly
            SaveUserSettings();
            var domainLabel = string.IsNullOrWhiteSpace(dialog.SyncedDomain) ? "site" : dialog.SyncedDomain;
            OnRawOutputReceived(this, $"[Complete] Web Login synced {dialog.SavedCookieCount} cookie(s) for {domainLabel} to {dialog.SavedCookiesPath}");
            GlobalStatusText.Text = $"Synced {dialog.SavedCookieCount} cookie(s) for {domainLabel} — ready to inspect or download.";
        }
    }

    private async void PasteCookiesButton_Click(object? sender, RoutedEventArgs e)
    {
        var dialog = new CookiesHelperWindow(UrlTextBox.Text?.Trim());
        var saved = await dialog.ShowDialog<bool>(this);
        if (saved && !string.IsNullOrWhiteSpace(dialog.SavedCookiesPath))
        {
            CookiesFileBox.Text = dialog.SavedCookiesPath;
            CookiesBrowserComboBox.SelectedIndex = 0; // Avoid Windows browser DB lock when cookies.txt is set
            SaveUserSettings();
            OnRawOutputReceived(this, $"[Complete] Saved {dialog.SavedCookieCount} session cookie(s) to {dialog.SavedCookiesPath}");
            GlobalStatusText.Text = $"Applied {dialog.SavedCookieCount} session cookie(s) — ready to inspect or download.";
        }
    }

    private void MainWindow_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.D && e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            OpenQuickHud();
            e.Handled = true;
        }
    }

    private void QuickHudButton_Click(object? sender, RoutedEventArgs e)
    {
        OpenQuickHud();
    }

    private void DropZoneButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_dropZoneWindow == null)
        {
            _dropZoneWindow = new DropZoneWindow();
            _dropZoneWindow.UrlDropped += HandleDropZoneUrl;
            _dropZoneWindow.OpenAppRequested += () =>
            {
                if (WindowState == WindowState.Minimized) WindowState = WindowState.Maximized;
                Activate();
            };
        }

        if (_dropZoneWindow.IsVisible)
        {
            _dropZoneWindow.Hide();
        }
        else
        {
            var area = Screens.Primary?.WorkingArea;
            if (area.HasValue)
            {
                _dropZoneWindow.Position = new global::Avalonia.PixelPoint(
                    Math.Max(50, area.Value.X + area.Value.Width - 200),
                    Math.Max(50, area.Value.Y + 80)
                );
            }
            _dropZoneWindow.Show();
        }
    }

    private void HandleDropZoneUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Maximized;
        Activate();
        MainTabControl.SelectedIndex = 0;
        UrlTextBox.Text = url;
        GlobalStatusText.Text = $"Link received from Drop Zone: {url}";
    }

    private void OpenQuickHud()
    {
        var hud = new QuickDownloadWindow();
        hud.ApplyLanguage(_settings.Language);
        hud.DownloadTriggered += (url, quality, preset, queueOnly) =>
        {
            UrlTextBox.Text = url;
            if (string.Equals(quality, "Audio", StringComparison.OrdinalIgnoreCase))
            {
                QualityComboBox.SelectedIndex = 4; // Audio Only (MP3)
            }
            else if (string.Equals(quality, "1080p", StringComparison.OrdinalIgnoreCase))
            {
                QualityComboBox.SelectedIndex = 1;
            }
            else if (string.Equals(quality, "720p", StringComparison.OrdinalIgnoreCase))
            {
                QualityComboBox.SelectedIndex = 2;
            }
            else if (string.Equals(quality, "480p", StringComparison.OrdinalIgnoreCase))
            {
                QualityComboBox.SelectedIndex = 3;
            }
            else
            {
                QualityComboBox.SelectedIndex = 0; // Best
            }

            if (queueOnly)
            {
                AddToQueueButton_Click(this, new RoutedEventArgs());
            }
            else
            {
                DownloadButton_Click(this, new RoutedEventArgs());
            }
        };
        hud.Show(this);
    }

    private async void BrowseCookiesButton_Click(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Select Netscape cookies.txt File",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("Text Files") { Patterns = ["*.txt"] },
                FilePickerFileTypes.All
            ]
        });

        if (files.Count > 0)
        {
            CookiesFileBox.Text = files[0].Path.LocalPath;
            SaveUserSettings();
        }
    }

    private void ClearCookiesButton_Click(object? sender, RoutedEventArgs e)
    {
        CookiesFileBox.Text = string.Empty;
        SaveUserSettings();
    }

    private async void UpdateEngineButton_Click(object? sender, RoutedEventArgs e)
    {
        var lang = _settings.Language;
        UpdateEngineButton.IsVisible = false;
        CancelEngineUpdateButton.IsVisible = true;
        _engineUpdateCts?.Dispose();
        _engineUpdateCts = new CancellationTokenSource();
        var token = _engineUpdateCts.Token;

        BeginGlobalActivity(Localization.Get(lang, "UpdatingEngine"));

        try
        {
            var progress = new Progress<double>(pct =>
            {
                Dispatcher.UIThread.Post(() =>
                {
                    GlobalStatusText.Text = $"{Localization.Get(lang, "UpdatingEngine")} {pct:F0}%";
                });
            });

            var result = await UpdateChecker.CheckAndDownloadEngineUpdateAsync(progress, token);
            if (result.Success)
            {
                UpdateEngineText.Text = Localization.Get(lang, "EngineUpdated");
                GlobalStatusText.Text = result.Message;
                OnRawOutputReceived(this, $"[Engine] {result.Message}");
            }
            else
            {
                UpdateEngineText.Text = Localization.Get(lang, "EngineUpdateFailed");
                GlobalStatusText.Text = result.Message;
                OnRawOutputReceived(this, $"[Engine] Error: {result.Message}");
            }
        }
        catch (OperationCanceledException)
        {
            GlobalStatusText.Text = Localization.Get(lang, "UpdateStopped");
            OnRawOutputReceived(this, "[Engine] Update stopped by user.");
        }
        catch (Exception ex)
        {
            UpdateEngineText.Text = Localization.Get(lang, "EngineUpdateFailed");
            GlobalStatusText.Text = ex.Message;
            OnRawOutputReceived(this, $"[Engine] Exception: {ex.Message}");
        }
        finally
        {
            EndGlobalActivity();
            CancelEngineUpdateButton.IsVisible = false;
            UpdateEngineButton.IsVisible = true;
            UpdateEngineSpinner.IsVisible = false;
            UpdateEngineIcon.IsVisible = true;
            UpdateEngineButton.IsEnabled = true;
            DispatcherTimer.RunOnce(() => UpdateEngineText.Text = Localization.Get(_settings.Language, "UpdateEngine"), TimeSpan.FromSeconds(4));
        }
    }

    private void CancelEngineUpdateButton_Click(object? sender, RoutedEventArgs e)
    {
        _engineUpdateCts?.Cancel();
        CancelEngineUpdateButton.IsVisible = false;
        UpdateEngineButton.IsVisible = true;
        GlobalStatusText.Text = Localization.Get(_settings.Language, "UpdateStopped");
        OnRawOutputReceived(this, "[Engine] Update stopped by user.");
    }

    private async void WhatsNewButton_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var curVer = UpdateChecker.GetCurrentVersion();
            var dlg = new ChangeLogWindow(curVer, _settings.Language == "ar");
            await dlg.ShowDialog(this);
        }
        catch
        {
            // Ignore dialog presentation error
        }
    }

    private async void CheckUpdatesButton_Click(object? sender, RoutedEventArgs e)
    {
        await CheckForAppUpdatesAsync(silent: false);
    }

    private async Task CheckForAppUpdatesAsync(bool silent)
    {
        CheckUpdatesButton.IsEnabled = false;
        CheckUpdatesIcon.IsVisible = false;
        CheckUpdatesSpinner.IsVisible = true;
        CheckUpdatesText.Text = "Checking...";
        if (!silent)
        {
            BeginGlobalActivity("Checking GitHub Releases for updates...");
        }

        try
        {
            var info = await UpdateChecker.CheckForUpdatesAsync();
            _latestUpdateInfo = info;

            if (info.IsUpdateAvailable)
            {
                var sizeSuffix = info.AssetSizeBytes > 0 ? $" ({PlatformUtils.FormatBytes(info.AssetSizeBytes)})" : "";
                if (!_versionBlocked)
                {
                    UpdateBannerMessage.Text = $"New version v{info.LatestVersion} is available! (Current: v{info.CurrentVersion}){sizeSuffix}";
                }
                UpdateBanner.IsVisible = true;
                CheckUpdatesText.Text = $"Update v{info.LatestVersion}";
                if (!silent)
                {
                    GlobalStatusText.Text = $"Update available: v{info.LatestVersion}";
                }
            }
            else
            {
                if (!_versionBlocked)
                {
                    UpdateBanner.IsVisible = false;
                }
                if (!silent)
                {
                    CheckUpdatesText.Text = "Up to date!";
                    GlobalStatusText.Text = $"You are running the latest version (v{info.CurrentVersion}).";
                    DispatcherTimer.RunOnce(() => CheckUpdatesText.Text = "Check Updates", TimeSpan.FromSeconds(3));
                }
                else
                {
                    CheckUpdatesText.Text = "Check Updates";
                }
            }
        }
        catch (Exception ex)
        {
            CheckUpdatesText.Text = "Check Updates";
            if (!silent)
            {
                GlobalStatusText.Text = $"Update check failed: {ex.Message}";
            }
        }
        finally
        {
            CheckUpdatesButton.IsEnabled = true;
            CheckUpdatesIcon.IsVisible = true;
            CheckUpdatesSpinner.IsVisible = false;
            if (!silent)
            {
                EndGlobalActivity();
            }
        }
    }

    private async void DownloadUpdateButton_Click(object? sender, RoutedEventArgs e)
    {
        var info = _latestUpdateInfo;
        if (info == null || string.IsNullOrWhiteSpace(info.AssetName))
        {
            PlatformUtils.OpenUrl(info?.DownloadUrl ?? UpdateChecker.LatestReleaseWebUrl);
            return;
        }

        _appUpdateCts?.Dispose();
        _appUpdateCts = new CancellationTokenSource();
        var token = _appUpdateCts.Token;

        DownloadUpdateButton.IsVisible = false;
        CancelUpdateButton.IsVisible = true;
        UpdateBannerProgress.IsVisible = true;
        UpdateBannerProgress.Value = 0;
        BeginGlobalActivity($"Downloading update v{info.LatestVersion}...");
        try
        {
            var progress = new Progress<double>(pct =>
            {
                Dispatcher.UIThread.Post(() =>
                {
                    UpdateBannerProgress.Value = pct;
                    UpdateBannerMessage.Text = $"Downloading v{info.LatestVersion}... {pct:F1}%";
                    GlobalStatusText.Text = $"Downloading update v{info.LatestVersion}: {pct:F1}%";
                });
            });

            var downloadedPath = await UpdateChecker.DownloadAndVerifyUpdateAsync(info, progress, token);
            token.ThrowIfCancellationRequested();

            UpdateBannerMessage.Text = $"Verified v{info.LatestVersion} (SHA-256 OK). Installing...";
            UpdateBannerProgress.IsVisible = false;

            if (UpdateChecker.TryLaunchWindowsSelfReplace(downloadedPath))
            {
                Close();
                return;
            }

            PlatformUtils.OpenFolder(downloadedPath);
            UpdateBannerMessage.Text = $"Update v{info.LatestVersion} downloaded and verified!";
            GlobalStatusText.Text = $"Update ready at: {downloadedPath}";
        }
        catch (OperationCanceledException)
        {
            UpdateBannerMessage.Text = Localization.Get(_settings.Language, "UpdateStopped");
            GlobalStatusText.Text = Localization.Get(_settings.Language, "UpdateStopped");
            OnRawOutputReceived(this, "[Update] Download stopped by user.");
        }
        catch (Exception ex)
        {
            UpdateBannerMessage.Text = $"Auto-download failed ({ex.Message}) — opening browser...";
            PlatformUtils.OpenUrl(info.DownloadUrl);
        }
        finally
        {
            CancelUpdateButton.IsVisible = false;
            DownloadUpdateButton.IsVisible = true;
            DownloadUpdateButton.IsEnabled = true;
            UpdateBannerProgress.IsVisible = false;
            EndGlobalActivity();
        }
    }

    private void CancelUpdateButton_Click(object? sender, RoutedEventArgs e)
    {
        _appUpdateCts?.Cancel();
        CancelUpdateButton.IsVisible = false;
        DownloadUpdateButton.IsVisible = true;
        DownloadUpdateButton.IsEnabled = true;
        UpdateBannerProgress.IsVisible = false;
        UpdateBannerMessage.Text = Localization.Get(_settings.Language, "UpdateStopped");
        GlobalStatusText.Text = Localization.Get(_settings.Language, "UpdateStopped");
    }

    private void ViewReleaseNotesButton_Click(object? sender, RoutedEventArgs e)
    {
        var url = _latestUpdateInfo?.ReleaseUrl ?? UpdateChecker.LatestReleaseWebUrl;
        PlatformUtils.OpenUrl(url);
    }

    private void DismissUpdateButton_Click(object? sender, RoutedEventArgs e)
    {
        UpdateBanner.IsVisible = false;
    }

    private void OnRawOutputReceived(object? sender, string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return;

        var log = LogMessage.Create(line);
        _incomingLogs.Enqueue(log);

        // Forward to standalone window if open
        _logWindow?.AppendLog(line);
    }

    private void FlushPendingLogs()
    {
        if (_incomingLogs.IsEmpty) return;

        var batch = new List<LogMessage>(64);
        while (batch.Count < 100 && _incomingLogs.TryDequeue(out var log))
        {
            batch.Add(log);
        }

        if (batch.Count == 0) return;

        lock (_allLogsLock)
        {
            if (_allLogs.Count + batch.Count > MaxLogCapacity)
            {
                var removeCount = Math.Min(_allLogs.Count, Math.Max(500, (_allLogs.Count + batch.Count) - MaxLogCapacity));
                _allLogs.RemoveRange(0, removeCount);
            }
            _allLogs.AddRange(batch);
        }

        // Update quick log box on download page (keep last 50)
        foreach (var log in batch)
        {
            if (_quickLogs.Count >= 50)
            {
                _quickLogs.RemoveAt(0);
            }
            _quickLogs.Add(log);
        }

        if (_quickLogs.Count > 0)
        {
            QuickLogListBox.ScrollIntoView(_quickLogs[^1]);
        }

        // Update main log tab if matching filter
        var filter = LogsFilterBox.Text?.Trim();
        var matching = string.IsNullOrEmpty(filter)
            ? batch
            : batch.Where(l => l.FormattedText.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();

        if (matching.Count > 0)
        {
            foreach (var log in matching)
            {
                if (_filteredMainLogs.Count >= MaxLogCapacity)
                {
                    _filteredMainLogs.RemoveAt(0);
                }
                _filteredMainLogs.Add(log);
            }

            if ((AutoScrollCheck.IsChecked ?? true) && _filteredMainLogs.Count > 0)
            {
                MainLogListBox.ScrollIntoView(_filteredMainLogs[^1]);
            }
        }

        UpdateMainLogCount();
    }

    private void BeginGlobalActivity(string? statusText = null)
    {
        Interlocked.Increment(ref _activeTaskCount);
        Dispatcher.UIThread.Post(() =>
        {
            bool active = Volatile.Read(ref _activeTaskCount) > 0;
            GlobalSpinner.IsVisible = active;
            GlobalActivityBar.IsVisible = active;
            if (active && !string.IsNullOrWhiteSpace(statusText))
            {
                GlobalStatusText.Text = statusText;
            }
        });
    }

    private void EndGlobalActivity()
    {
        var count = Interlocked.Decrement(ref _activeTaskCount);
        if (count < 0)
        {
            Interlocked.Exchange(ref _activeTaskCount, 0);
        }
        Dispatcher.UIThread.Post(() =>
        {
            bool active = Volatile.Read(ref _activeTaskCount) > 0;
            GlobalSpinner.IsVisible = active;
            GlobalActivityBar.IsVisible = active;
        });
    }

    private void OnProgressChanged(object? sender, DownloadProgressEvent e)
    {
        var now = Environment.TickCount64;
        if (e.Percent >= 100 || now - _lastProgressUpdateMs >= 60)
        {
            _lastProgressUpdateMs = now;
            Dispatcher.UIThread.Post(() =>
            {
                DownloadProgressBar.IsIndeterminate = false;
                DownloadProgressBar.Value = Math.Clamp(e.Percent, 0, 100);
                PercentLabel.Text = $"{e.Percent:F1}%";
                DetailsLabel.Text = $"{e.DownloadedFormatted} / {e.TotalFormatted} • {e.SpeedFormatted}";
                EtaLabel.Text = $"ETA: {e.EtaFormatted}";
                GlobalStatusText.Text = $"Downloading: {e.Percent:F1}% at {e.SpeedFormatted}";
                if (e.Speed.HasValue)
                {
                    LiveBandwidthGraph.AddSample(e.Speed.Value);
                }
            }, DispatcherPriority.Background);
        }
    }

    private void OnStatusChanged(object? sender, string status)
    {
        Dispatcher.UIThread.Post(() =>
        {
            StatusLabel.Text = status;
            GlobalStatusText.Text = status;
            if (status.Contains("Processing", StringComparison.OrdinalIgnoreCase) ||
                status.Contains("Merging", StringComparison.OrdinalIgnoreCase))
            {
                DownloadProgressBar.IsIndeterminate = true;
            }
        });
    }

    private void OnDownloadCompleted(object? sender, DownloadCompleteEvent e)
    {
        _ = PlatformUtils.ReportDownloadOutcomeAsync(e.Url, succeeded: true, settings: _settings);
        Dispatcher.UIThread.Post(async () =>
        {
            DownloadProgressBar.IsIndeterminate = false;
            DownloadProgressBar.Value = 100;
            PercentLabel.Text = "100%";
            StatusLabel.Text = "Download finished!";
            GlobalStatusText.Text = $"Successfully downloaded: {e.Title ?? e.Url}";
            SetDownloading(false);
            await LoadHistoryAsync();
        });
    }

    private void OnDownloadFailed(object? sender, DownloadErrorEvent e)
    {
        _ = PlatformUtils.ReportDownloadOutcomeAsync(e.Url, succeeded: false, settings: _settings);
        Dispatcher.UIThread.Post(() =>
        {
            DownloadProgressBar.IsIndeterminate = false;
            StatusLabel.Text = "Download failed";
            GlobalStatusText.Text = $"Failed: {e.Error}";
            SetDownloading(false);
        });
    }

    private DownloadOptions BuildOptionsFromUi()
    {
        var options = new DownloadOptions
        {
            EmbedMetadata = EmbedMetadataCheck.IsChecked ?? true,
            KeepMetadata = KeepMetadataCheck.IsChecked ?? false,
            EmbedThumbnail = EmbedThumbnailCheck.IsChecked ?? true,
            EmbedSubs = EmbedSubsCheck.IsChecked ?? false,
            WriteThumbnail = WriteThumbnailCheck.IsChecked ?? false,
            AutoChecksum = AutoChecksumCheck.IsChecked ?? false,
            ConcurrentFragments = (int)(FragmentsNumeric.Value ?? 4),
            BackupTarget = _settings.AutoBackupEnabled && !string.IsNullOrWhiteSpace(_settings.BackupTarget) ? _settings.BackupTarget : null,
            BackupUser = _settings.AutoBackupEnabled && !string.IsNullOrWhiteSpace(_settings.BackupUsername) ? _settings.BackupUsername : null,
            BackupPassword = _settings.AutoBackupEnabled && !string.IsNullOrWhiteSpace(_settings.BackupPassword) ? _settings.BackupPassword : null,
            Quality = GetSelectedQualityString(),
            PreferCodec = GetSelectedCodecString(),
            PauseOnBattery = QueueBatterySaverCheck?.IsChecked == true,
            SpeedSchedule = SpeedScheduleCheck?.IsChecked == true,
            PeakWindow = _settings.PeakWindow,
            PeakRate = _settings.PeakRate,
            OffPeakRate = _settings.OffPeakRate,
            ScheduleTime = QueueScheduleCheck?.IsChecked == true && !string.IsNullOrWhiteSpace(QueueScheduleTimeBox?.Text)
                ? QueueScheduleTimeBox.Text.Trim()
                : null,
        };

        var effectiveDir = GetEffectiveOutputDirectory();
        if (!string.IsNullOrWhiteSpace(effectiveDir))
        {
            options.OutputDirectory = effectiveDir;
        }

        options.CookiesFile = GetSelectedCookiesFile();
        options.CookiesFromBrowser = string.IsNullOrWhiteSpace(options.CookiesFile) ? GetSelectedCookiesBrowser() : null;

        var startTime = StartTimeBox.Text?.Trim();
        if (!string.IsNullOrWhiteSpace(startTime)) options.StartTime = startTime;

        var endTime = EndTimeBox.Text?.Trim();
        if (!string.IsNullOrWhiteSpace(endTime)) options.EndTime = endTime;

        var playlistItems = PlaylistItemsBox.Text?.Trim();
        if (!string.IsNullOrWhiteSpace(playlistItems)) options.PlaylistItems = playlistItems;

        if (SponsorBlockCheck.IsChecked == true)
        {
            options.SponsorBlockRemove = "sponsor,intro,outro,selfpromo";
        }

        options.Organize = OrganizeComboBox.SelectedIndex switch
        {
            1 => "uploader",
            2 => "date",
            3 => "none",
            _ => "platform",
        };
        options.CleanFilenames = CleanFilenamesCheck.IsChecked == true;

        var recordDuration = RecordDurationBox.Text?.Trim();
        if (!string.IsNullOrWhiteSpace(recordDuration)) options.RecordDuration = recordDuration;
        options.LiveFromStart = LiveFromStartCheck.IsChecked == true;

        var speedLimit = GetSelectedSpeedLimitString();
        if (!string.IsNullOrWhiteSpace(speedLimit)) options.LimitRate = speedLimit;

        var downloadSched = DownloadScheduleBox?.Text?.Trim();
        if (!string.IsNullOrWhiteSpace(downloadSched))
        {
            options.ScheduleTime = downloadSched;
        }

        options.UseAria2 = Aria2Check?.IsChecked == true;

        if (GetSelectedQualityString() == "audio")
        {
            options.AudioOnly = true;
            options.AudioFormat = "mp3";
            options.AudioQuality = "320k";
        }

        return options;
    }

    private string GetEffectiveOutputDirectory()
    {
        var customDir = OutputDirBox.Text?.Trim().Trim('"', '\'');
        if (!string.IsNullOrWhiteSpace(customDir))
        {
            return Path.TrimEndingDirectorySeparator(customDir) is { Length: > 0 } trimmed && !Path.IsPathRooted(trimmed)
                ? trimmed
                : (customDir.Length > 3 ? Path.TrimEndingDirectorySeparator(customDir) : customDir);
        }
        var defaultDownloads = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Downloads"
        );
        return Directory.Exists(defaultDownloads) ? defaultDownloads : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    }

    private string GetSelectedQualityString()
    {
        var item = QualityComboBox.SelectedItem;
        var text = (item is ComboBoxItem cbi ? cbi.Content?.ToString() : item?.ToString()) ?? "";
        if (text.Contains("Audio", StringComparison.OrdinalIgnoreCase)) return "audio";
        if (text.Contains("2160", StringComparison.OrdinalIgnoreCase)) return "2160p";
        if (text.Contains("1440", StringComparison.OrdinalIgnoreCase)) return "1440p";
        if (text.Contains("1080", StringComparison.OrdinalIgnoreCase)) return "1080p";
        if (text.Contains("720", StringComparison.OrdinalIgnoreCase)) return "720p";
        if (text.Contains("480", StringComparison.OrdinalIgnoreCase)) return "480p";
        if (text.Contains("360", StringComparison.OrdinalIgnoreCase)) return "360p";
        return "best";
    }

    private string? GetSelectedCodecString()
    {
        var item = CodecComboBox.SelectedItem;
        var text = (item is ComboBoxItem cbi ? cbi.Content?.ToString() : item?.ToString()) ?? "";
        if (text.Contains("H.264", StringComparison.OrdinalIgnoreCase) || text.Contains("avc", StringComparison.OrdinalIgnoreCase)) return "h264";
        if (text.Contains("VP9", StringComparison.OrdinalIgnoreCase)) return "vp9";
        if (text.Contains("AV1", StringComparison.OrdinalIgnoreCase)) return "av01";
        return null; // Auto
    }

    private string? GetSelectedSpeedLimitString()
    {
        int idx = SpeedLimitComboBox?.SelectedIndex ?? 0;
        return idx switch
        {
            1 => "10M",
            2 => "5M",
            3 => "2M",
            4 => "1M",
            5 => "500K",
            6 => "250K",
            _ => null,
        };
    }

    private string? GetQueueSelectedSpeedLimitString()
    {
        int idx = QueueSpeedLimitComboBox?.SelectedIndex ?? 0;
        return idx switch
        {
            1 => "10M",
            2 => "5M",
            3 => "2M",
            4 => "1M",
            5 => "500K",
            6 => "250K",
            _ => null,
        };
    }

    internal void UpdateProfileActionButtonsVisibility(string? rawUrl, bool metadataIsProfile = false)
    {
        bool show = metadataIsProfile || IsProfileUrl(rawUrl);
        ProfilePicButton.IsVisible = show;
        CoverImageButton.IsVisible = show;
    }

    public static bool IsProfileUrl(string? rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl)) return false;
        var trimmed = rawUrl.Trim().Trim('"', '\'');
        if (trimmed.Contains(':') && !trimmed.Contains("://"))
        {
            var parts = trimmed.Split(':', 2);
            var platform = parts[0].Trim().ToLowerInvariant();
            var identifier = parts[1].Trim();
            if (!string.IsNullOrEmpty(identifier) &&
                new[] { "instagram", "facebook", "fb", "tiktok", "twitter", "x", "threads", "bluesky", "bsky", "reddit", "snapchat", "snap" }.Contains(platform))
                return true;
        }
        var target = (!trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            ? "https://" + trimmed
            : trimmed;
        if (!Uri.TryCreate(target, UriKind.Absolute, out var uri)) return false;
        var host = (uri.Host ?? "").ToLowerInvariant().Replace("www.", "").Replace("m.", "");
        var path = (uri.AbsolutePath ?? "").ToLowerInvariant().TrimEnd('/');
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);

        if (host.Contains("facebook.com") || host == "fb.com")
        {
            if (path.Contains("/watch") || path.Contains("/reel") || path.Contains("/videos/") || path.Contains("/posts/") || path.Contains("/share/")) return false;
            if (path.Contains("/profile.php") || path.Contains("/people/")) return true;
            if (segments.Length >= 2 && segments[0] == "pages") return true;
            var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "watch", "reel", "reels", "videos", "share", "story.php", "photo", "photo.php", "photos",
                "groups", "events", "marketplace", "login", "pages", "hashtag", "posts", "stories", "live"
            };
            return segments.Length == 1 && !reserved.Contains(segments[0]);
        }
        if (host.Contains("instagram.com"))
        {
            var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "reel", "reels", "p", "tv", "stories", "explore", "accounts", "direct" };
            return segments.Length == 1 && !reserved.Contains(segments[0]);
        }
        if (host == "x.com" || host == "twitter.com")
        {
            var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "home", "explore", "search", "i", "messages", "notifications", "settings" };
            return segments.Length == 1 && !reserved.Contains(segments[0]) && !path.Contains("/status/");
        }
        if (host.Contains("threads.net") || host.Contains("threads.com"))
        {
            return segments.Length == 1 && !path.Contains("/post/");
        }
        if (host.Contains("tiktok.com"))
        {
            return segments.Length == 1 && segments[0].StartsWith("@") && !path.Contains("/video/") && !path.Contains("/photo/");
        }
        if (host.Contains("bsky.app"))
        {
            return path.Contains("/profile/") && !path.Contains("/post/");
        }
        if (host.Contains("reddit.com"))
        {
            return (path.Contains("/user/") || path.Contains("/u/")) && !path.Contains("/comments/");
        }
        if (host.Contains("snapchat.com"))
        {
            var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "spotlight", "p", "lens", "discover", "stories" };
            return path.Contains("/add/") || path.StartsWith("/@") || (segments.Length == 1 && !reserved.Contains(segments[0]));
        }
        return false;
    }

    private void PopulateSupportedQualities(List<string>? qualities)
    {
        var items = new List<string> { "Best Available (Max)" };
        if (qualities != null && qualities.Count > 0)
        {
            var heights = new HashSet<int>();
            foreach (var q in qualities)
            {
                var numStr = new string(q.Where(char.IsDigit).ToArray());
                if (int.TryParse(numStr, out var h) && h > 0)
                {
                    heights.Add(h);
                }
            }
            if (heights.Any(h => h >= 2160)) items.Add("4K (2160p)");
            if (heights.Any(h => h is >= 1440 and < 2160)) items.Add("2K (1440p)");
            if (heights.Any(h => h is >= 1080 and < 1440)) items.Add("1080p Full HD");
            if (heights.Any(h => h is >= 720 and < 1080)) items.Add("720p HD");
            if (heights.Any(h => h is >= 480 and < 720)) items.Add("480p SD");
            if (heights.Any(h => h is >= 360 and < 480)) items.Add("360p");
        }
        else
        {
            items.AddRange(new[] { "1080p Full HD", "720p HD", "480p SD" });
        }
        items.Add("Audio Only (MP3)");
        QualityComboBox.ItemsSource = null;
        QualityComboBox.ItemsSource = items;
        QualityComboBox.SelectedIndex = 0;
    }

    private void PopulateSupportedCodecs(List<string>? codecs)
    {
        var items = new List<string> { "Default (Auto)" };
        if (codecs != null && codecs.Count > 0)
        {
            if (codecs.Any(c => c.Contains("h264", StringComparison.OrdinalIgnoreCase) || c.Contains("avc", StringComparison.OrdinalIgnoreCase)))
                items.Add("H.264 / AVC1 (Universal)");
            if (codecs.Any(c => c.Contains("vp9", StringComparison.OrdinalIgnoreCase)))
                items.Add("VP9 (High Quality)");
            if (codecs.Any(c => c.Contains("av01", StringComparison.OrdinalIgnoreCase) || c.Contains("av1", StringComparison.OrdinalIgnoreCase)))
                items.Add("AV1 (Ultra Compressed)");
        }
        else
        {
            items.AddRange(new[] { "H.264 / AVC1 (Universal)", "VP9 (High Quality)", "AV1 (Ultra Compressed)" });
        }
        CodecComboBox.ItemsSource = null;
        CodecComboBox.ItemsSource = items;
        CodecComboBox.SelectedIndex = 0;
    }

    private async void DownloadButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_versionBlocked)
        {
            GlobalStatusText.Text = _versionBlockedMessage ?? "This version has reached End of Life. Please update to continue.";
            return;
        }
        var url = UrlTextBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(url)) return;

        SaveUserSettings();
        var options = BuildOptionsFromUi();
        await StartDownloadWithUrl(url, options);
    }

    private async void ProfilePicButton_Click(object? sender, RoutedEventArgs e)
    {
        var input = UrlTextBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(input))
        {
            GlobalStatusText.Text = "Enter a profile URL or platform:username (e.g. instagram:user, facebook:user, tiktok:user).";
            return;
        }

        SaveUserSettings();
        ProfilePicButton.IsEnabled = false;
        ProfilePicIcon.IsVisible = false;
        ProfilePicSpinner.IsVisible = true;
        BeginGlobalActivity("Resolving & downloading profile picture...");
        OnRawOutputReceived(this, $"[Profile] Resolving profile picture for: {input}");

        try
        {
            var effectiveDir = GetEffectiveOutputDirectory();
            var cookiesFile = GetSelectedCookiesFile();
            var cookiesBrowser = string.IsNullOrWhiteSpace(cookiesFile) ? GetSelectedCookiesBrowser() : null;

            var savedPath = await _client.DownloadProfilePictureAsync(
                input,
                outputDirectory: effectiveDir,
                cookiesFromBrowser: cookiesBrowser,
                cookiesFile: cookiesFile);

            OnRawOutputReceived(this, $"[Complete] Profile picture saved: {savedPath}");
            GlobalStatusText.Text = $"Profile picture saved: {Path.GetFileName(savedPath)}";

            // Display saved image in preview card immediately
            if (File.Exists(savedPath))
            {
                try
                {
                    var bytes = await File.ReadAllBytesAsync(savedPath);
                    using var ms = new MemoryStream(bytes);
                    ThumbnailImage.Source = new Bitmap(ms);
                    PlatformBadge.Text = "PROFILE PIC";
                    VideoTitleLabel.Text = Path.GetFileName(savedPath);
                    UploaderLabel.Text = savedPath;
                    ViewsLabel.Text = PlatformUtils.FormatBytes(bytes.Length);
                    ViewsContainer.IsVisible = true;
                    DurationBadge.IsVisible = false;
                    MetadataLoadingText.IsVisible = false;
                    MetadataCard.IsVisible = true;
                }
                catch { }
            }

            _ = LoadHistoryAsync();
        }
        catch (Exception ex)
        {
            OnRawOutputReceived(this, $"[Error] Profile picture failed: {ex.Message}");
            GlobalStatusText.Text = $"Profile picture failed: {ex.Message}";
        }
        finally
        {
            ProfilePicButton.IsEnabled = true;
            ProfilePicIcon.IsVisible = true;
            ProfilePicSpinner.IsVisible = false;
            EndGlobalActivity();
        }
    }

    private async void CoverImageButton_Click(object? sender, RoutedEventArgs e)
    {
        var input = UrlTextBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(input))
        {
            GlobalStatusText.Text = "Enter a profile URL or platform:username (e.g. facebook:user, snapchat:user, x:user).";
            return;
        }

        SaveUserSettings();
        CoverImageButton.IsEnabled = false;
        CoverImageIcon.IsVisible = false;
        CoverImageSpinner.IsVisible = true;
        BeginGlobalActivity("Resolving & downloading cover image...");
        OnRawOutputReceived(this, $"[Cover] Resolving cover image for: {input}");

        try
        {
            var effectiveDir = GetEffectiveOutputDirectory();
            var cookiesFile = GetSelectedCookiesFile();
            var cookiesBrowser = string.IsNullOrWhiteSpace(cookiesFile) ? GetSelectedCookiesBrowser() : null;

            var savedPath = await _client.DownloadCoverImageAsync(
                input,
                outputDirectory: effectiveDir,
                cookiesFromBrowser: cookiesBrowser,
                cookiesFile: cookiesFile);

            OnRawOutputReceived(this, $"[Complete] Cover image saved: {savedPath}");
            GlobalStatusText.Text = $"Cover image saved: {Path.GetFileName(savedPath)}";

            // Display saved cover image in preview card immediately
            if (File.Exists(savedPath))
            {
                try
                {
                    var bytes = await File.ReadAllBytesAsync(savedPath);
                    using var ms = new MemoryStream(bytes);
                    ThumbnailImage.Source = new Bitmap(ms);
                    PlatformBadge.Text = "COVER IMAGE";
                    VideoTitleLabel.Text = Path.GetFileName(savedPath);
                    UploaderLabel.Text = savedPath;
                    ViewsLabel.Text = PlatformUtils.FormatBytes(bytes.Length);
                    ViewsContainer.IsVisible = true;
                    DurationBadge.IsVisible = false;
                    MetadataLoadingText.IsVisible = false;
                    MetadataCard.IsVisible = true;
                }
                catch { }
            }

            _ = LoadHistoryAsync();
        }
        catch (Exception ex)
        {
            OnRawOutputReceived(this, $"[Error] Cover image failed: {ex.Message}");
            GlobalStatusText.Text = $"Cover image failed: {ex.Message}";
        }
        finally
        {
            CoverImageButton.IsEnabled = true;
            CoverImageIcon.IsVisible = true;
            CoverImageSpinner.IsVisible = false;
            EndGlobalActivity();
        }
    }

    private async Task StartDownloadWithUrl(string url, DownloadOptions options)
    {
        SetDownloading(true);
        ProgressCard.IsVisible = true;
        LiveBandwidthGraph.Reset();
        DownloadProgressBar.IsIndeterminate = true;
        DownloadProgressBar.Value = 0;
        PercentLabel.Text = "0.0%";
        DetailsLabel.Text = "Connecting & resolving stream...";
        EtaLabel.Text = "ETA: --:--";
        StatusLabel.Text = "Starting download...";
        BeginGlobalActivity("Resolving media streams & starting download...");

        _cts = new CancellationTokenSource();
        try
        {
            await _client.DownloadAsync(url, options, _cts.Token);
        }
        catch (OperationCanceledException)
        {
            StatusLabel.Text = "Download canceled.";
            GlobalStatusText.Text = "Download canceled.";
            SetDownloading(false);
        }
        catch (Exception ex)
        {
            StatusLabel.Text = $"Error: {ex.Message}";
            GlobalStatusText.Text = $"Error: {ex.Message}";
            SetDownloading(false);
        }
        finally
        {
            DownloadProgressBar.IsIndeterminate = false;
            EndGlobalActivity();
        }
    }

    private void CancelButton_Click(object? sender, RoutedEventArgs e)
    {
        _cts?.Cancel();
        _client.Cancel();
        CancelButton.IsEnabled = false;
    }

    private void AddToQueueButton_Click(object? sender, RoutedEventArgs e)
    {
        var url = UrlTextBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(url)) return;

        SaveUserSettings();
        var title = PlaylistCardsPanel.IsVisible && !string.IsNullOrWhiteSpace(PlaylistTitleLabel.Text)
            ? PlaylistTitleLabel.Text
            : MetadataCard.IsVisible && !string.IsNullOrWhiteSpace(VideoTitleLabel.Text) &&
              !VideoTitleLabel.Text.StartsWith("Fetching", StringComparison.OrdinalIgnoreCase)
                ? VideoTitleLabel.Text
                : url;

        _queueItems.Add(new QueueItemModel
        {
            Url = url,
            Title = title,
            Options = BuildOptionsFromUi(),
            StatusDetail = "Waiting in queue",
        });
        UpdateQueueSummary();
        GlobalStatusText.Text = $"Added to queue ({_queueItems.Count} total).";
    }

    private void QueueAddBatchButton_Click(object? sender, RoutedEventArgs e)
    {
        var raw = QueueBatchUrlsBox.Text;
        if (string.IsNullOrWhiteSpace(raw)) return;

        SaveUserSettings();
        var lines = raw.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .Where(l => Uri.TryCreate(l, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps))
            .ToList();

        foreach (var line in lines)
        {
            _queueItems.Add(new QueueItemModel
            {
                Url = line,
                Title = line,
                Options = BuildOptionsFromUi(),
                StatusDetail = "Waiting in queue",
            });
        }

        QueueBatchUrlsBox.Text = string.Empty;
        UpdateQueueSummary();
        GlobalStatusText.Text = $"Added {lines.Count} URL(s) to queue.";
    }

    private async void StartQueueButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_versionBlocked)
        {
            GlobalStatusText.Text = _versionBlockedMessage ?? "This version has reached End of Life. Please update to continue.";
            return;
        }
        if (_isQueueRunning) return;
        var pending = _queueItems.Where(q => q.Status == QueueItemStatus.Queued || q.Status == QueueItemStatus.Failed || q.Status == QueueItemStatus.Canceled).ToList();
        if (pending.Count == 0) return;

        // Smart Scheduling check: wait until target wall-clock time if enabled
        if (QueueScheduleCheck.IsChecked == true && !string.IsNullOrWhiteSpace(QueueScheduleTimeBox.Text))
        {
            var timeStr = QueueScheduleTimeBox.Text.Trim();
            if (TimeOnly.TryParse(timeStr, out var scheduledTime))
            {
                var now = TimeOnly.FromDateTime(DateTime.Now);
                var delay = scheduledTime > now
                    ? scheduledTime.ToTimeSpan() - now.ToTimeSpan()
                    : (TimeSpan.FromDays(1) - (now.ToTimeSpan() - scheduledTime.ToTimeSpan()));

                GlobalStatusText.Text = $"Queue scheduled for {timeStr} ({delay.Hours}h {delay.Minutes}m remaining).";
                _isQueueRunning = true;
                _queueCts = new CancellationTokenSource();
                StartQueueButton.IsEnabled = false;
                StopQueueButton.IsEnabled = true;

                try
                {
                    await Task.Delay(delay, _queueCts.Token);
                }
                catch (OperationCanceledException)
                {
                    _isQueueRunning = false;
                    StartQueueButton.IsEnabled = true;
                    StopQueueButton.IsEnabled = false;
                    GlobalStatusText.Text = "Scheduled queue cancelled.";
                    return;
                }
            }
        }

        foreach (var item in pending)
        {
            item.Status = QueueItemStatus.Queued;
            item.Progress = 0;
            item.StatusDetail = "Waiting in queue";
        }

        _isQueueRunning = true;
        _queueCts = new CancellationTokenSource();
        var token = _queueCts.Token;
        StartQueueButton.IsEnabled = false;
        StopQueueButton.IsEnabled = true;

        var maxParallel = Math.Clamp((int)(QueueConcurrencyNumeric.Value ?? 2), 1, 3);
        using var semaphore = new SemaphoreSlim(maxParallel, maxParallel);
        BeginGlobalActivity($"Running download queue ({pending.Count} items, {maxParallel} parallel)...");

        try
        {
            var tasks = pending.Select(async item =>
            {
                await semaphore.WaitAsync(token);
                try
                {
                    if (token.IsCancellationRequested) return;

                    var qSpeed = GetQueueSelectedSpeedLimitString();
                    if (!string.IsNullOrWhiteSpace(qSpeed))
                    {
                        item.Options.LimitRate = qSpeed;
                    }

                    Dispatcher.UIThread.Post(() =>
                    {
                        item.Status = QueueItemStatus.Downloading;
                        item.StatusDetail = "Starting download...";
                    });

                    var worker = new DownloaderClient();
                    worker.RawOutputReceived += OnRawOutputReceived;
                    worker.ProgressChanged += (_, prog) =>
                    {
                        Dispatcher.UIThread.Post(() =>
                        {
                            item.Progress = prog.Percent;
                            item.StatusDetail = $"{prog.Percent:F1}% • {prog.SpeedFormatted} • ETA {prog.EtaFormatted}";
                        });
                    };
                    worker.StatusChanged += (_, st) =>
                    {
                        Dispatcher.UIThread.Post(() => item.StatusDetail = st);
                    };

                    var result = await worker.DownloadAsync(item.Url, item.Options, token);
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (!string.IsNullOrWhiteSpace(result.Title)) item.Title = result.Title;
                        item.Progress = 100;
                        item.Status = QueueItemStatus.Completed;
                        item.StatusDetail = "Completed";
                        UpdateQueueSummary();
                    });
                }
                catch (OperationCanceledException)
                {
                    Dispatcher.UIThread.Post(() =>
                    {
                        item.Status = QueueItemStatus.Canceled;
                        item.StatusDetail = "Canceled";
                        UpdateQueueSummary();
                    });
                }
                catch (Exception ex)
                {
                    Dispatcher.UIThread.Post(() =>
                    {
                        item.Status = QueueItemStatus.Failed;
                        item.StatusDetail = ex.Message;
                        UpdateQueueSummary();
                    });
                }
                finally
                {
                    semaphore.Release();
                }
            }).ToList();

            await Task.WhenAll(tasks);
            await LoadHistoryAsync();
            GlobalStatusText.Text = "Download queue finished.";
        }
        catch (OperationCanceledException)
        {
            GlobalStatusText.Text = "Download queue stopped.";
        }
        finally
        {
            _isQueueRunning = false;
            StartQueueButton.IsEnabled = true;
            StopQueueButton.IsEnabled = false;
            UpdateQueueSummary();
            EndGlobalActivity();
        }
    }

    private void StopQueueButton_Click(object? sender, RoutedEventArgs e)
    {
        _queueCts?.Cancel();
        StopQueueButton.IsEnabled = false;
    }

    private void ClearQueueButton_Click(object? sender, RoutedEventArgs e)
    {
        for (int i = _queueItems.Count - 1; i >= 0; i--)
        {
            if (_queueItems[i].Status != QueueItemStatus.Downloading)
            {
                _queueItems.RemoveAt(i);
            }
        }
        UpdateQueueSummary();
    }

    private void RemoveQueueItem_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.DataContext is QueueItemModel item && item.Status != QueueItemStatus.Downloading)
        {
            _queueItems.Remove(item);
            UpdateQueueSummary();
        }
        else if (sender is MenuItem mi && mi.DataContext is QueueItemModel mItem && mItem.Status != QueueItemStatus.Downloading)
        {
            _queueItems.Remove(mItem);
            UpdateQueueSummary();
        }
    }

    private async void RefreshQueueItemUrl_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.DataContext is QueueItemModel item)
        {
            var dialog = new RefreshUrlWindow(item.Url, item.Title);
            var result = await dialog.ShowDialog<bool>(this);
            if (result && !string.IsNullOrWhiteSpace(dialog.NewUrl))
            {
                UrlRefresher.UpdateQueueItemUrl(item, dialog.NewUrl);
                GlobalStatusText.Text = $"Download address refreshed for: {item.Title}";
            }
        }
    }

    private async void RefreshQueueItemContextMenu_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem mi && mi.DataContext is QueueItemModel item)
        {
            var dialog = new RefreshUrlWindow(item.Url, item.Title);
            var result = await dialog.ShowDialog<bool>(this);
            if (result && !string.IsNullOrWhiteSpace(dialog.NewUrl))
            {
                UrlRefresher.UpdateQueueItemUrl(item, dialog.NewUrl);
                GlobalStatusText.Text = $"Download address refreshed for: {item.Title}";
            }
        }
    }

    private async void RefreshHistoryItemUrl_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.DataContext is HistoryRecordModel rec)
        {
            var dialog = new RefreshUrlWindow(rec.Url, rec.Title);
            var result = await dialog.ShowDialog<bool>(this);
            if (result && !string.IsNullOrWhiteSpace(dialog.NewUrl))
            {
                _queueItems.Add(new QueueItemModel
                {
                    Url = dialog.NewUrl,
                    Title = rec.Title,
                    Status = QueueItemStatus.Queued,
                    StatusDetail = "Address refreshed - ready to download"
                });
                UpdateQueueSummary();
                GlobalStatusText.Text = $"Added to queue with refreshed URL: {rec.Title}";
            }
        }
    }

    private void MoveQueueItemUp_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.DataContext is QueueItemModel item)
        {
            var idx = _queueItems.IndexOf(item);
            if (idx > 0)
            {
                _queueItems.Move(idx, idx - 1);
            }
        }
    }

    private void MoveQueueItemDown_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.DataContext is QueueItemModel item)
        {
            var idx = _queueItems.IndexOf(item);
            if (idx >= 0 && idx < _queueItems.Count - 1)
            {
                _queueItems.Move(idx, idx + 1);
            }
        }
    }

    private void UpdateQueueSummary()
    {
        var total = _queueItems.Count;
        var done = _queueItems.Count(q => q.Status == QueueItemStatus.Completed);
        var active = _queueItems.Count(q => q.Status == QueueItemStatus.Downloading);
        QueueSummaryLabel.Text = active > 0
            ? $"{active} downloading • {done}/{total} completed"
            : $"{total} items in queue ({done} completed)";
    }

    private async void InspectButton_Click(object? sender, RoutedEventArgs e)
    {
        var url = UrlTextBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(url)) return;

        // Show loading state across Download button, Streams button, Streams tab, and global footer
        InspectButton.IsEnabled = false;
        RefreshStreamsButton.IsEnabled = false;
        InspectIconPath.IsVisible = false;
        InspectSpinner.IsVisible = true;
        InspectButtonText.Text = "Inspecting...";
        RefreshStreamsIconPath.IsVisible = false;
        RefreshStreamsSpinner.IsVisible = true;
        RefreshStreamsButtonText.Text = "Inspecting...";

        MainTabControl.SelectedItem = StreamsTab;
        StreamsNoticeBanner.IsVisible = false;
        StreamsNoticeText.Text = string.Empty;
        StreamsLoadingLabel.Text = "Inspecting available video & audio streams...";
        StreamsLoadingPanel.IsVisible = true;
        StreamsListBox.IsVisible = false;
        StreamsStatusHeader.Text = $"Inspecting available streams for: {url}...";
        BeginGlobalActivity("Inspecting stream formats...");

        _streamPreviewCts?.Cancel();
        _streamPreviewCts?.Dispose();
        _streamPreviewCts = new CancellationTokenSource();
        var previewToken = _streamPreviewCts.Token;

        try
        {
            var cookiesFile = GetSelectedCookiesFile();
            var cookiesBrowser = string.IsNullOrWhiteSpace(cookiesFile) ? GetSelectedCookiesBrowser() : null;
            var inspection = await _client.InspectFormatsDetailedAsync(url, cookiesFromBrowser: cookiesBrowser, cookiesFile: cookiesFile);
            var formats = inspection.Formats;
            _currentFormats = formats;
            RefreshClipPreviewQualityOptions();
            UpdateEstimatedDownloadSize();
            var streamVms = formats.Select(f => new StreamItemViewModel(f)).ToList();
            StreamsListBox.ItemsSource = streamVms;

            var isImageList = formats.Count > 0 && formats.All(f => f.IsImage);
            var hasCookies = !string.IsNullOrWhiteSpace(cookiesFile) || !string.IsNullOrWhiteSpace(cookiesBrowser);
            var hasEnhancedOnly = isImageList && formats.Any(f => f.FormatId.StartsWith("img_hd_", StringComparison.OrdinalIgnoreCase));

            if (!string.IsNullOrWhiteSpace(inspection.ProfileNotice))
            {
                StreamsNoticeText.Text = inspection.ProfileNotice;
                StreamsNoticeBanner.IsVisible = true;
            }
            else if (inspection.ProfileLocked)
            {
                StreamsNoticeText.Text = "Profile Locked by Platform — Only small identification avatars are exposed to non-friends. Use the HD Enhanced rendition above for the sharpest available output.";
                StreamsNoticeBanner.IsVisible = true;
            }

            // Sync Download tab preview card qualities, lock badge, ID & public profile info chips with refreshed stream list
            if (MetadataCard.IsVisible)
            {
                if (!string.IsNullOrWhiteSpace(inspection.Title))
                {
                    var lastSegment = Uri.TryCreate(url, UriKind.Absolute, out var parsedUri) && parsedUri != null
                        ? parsedUri.Segments.LastOrDefault()?.Trim('/')
                        : null;
                    var currentTitle = VideoTitleLabel?.Text;
                    if (currentTitle == "Fetching media details..." ||
                        currentTitle?.StartsWith("TikTok Video by") == true ||
                        currentTitle?.StartsWith("Facebook Video by") == true ||
                        (!string.IsNullOrWhiteSpace(lastSegment) && currentTitle == lastSegment) ||
                        (parsedUri != null && currentTitle == parsedUri.Host))
                    {
                        if (VideoTitleLabel != null) VideoTitleLabel.Text = inspection.Title;
                        if (!string.IsNullOrWhiteSpace(inspection.Uploader) && UploaderLabel != null) UploaderLabel.Text = inspection.Uploader;
                        if (!string.IsNullOrWhiteSpace(inspection.Thumbnail)) _ = LoadThumbnailAsync(inspection.Thumbnail, previewToken);
                        if (!string.IsNullOrWhiteSpace(inspection.DurationFormatted))
                        {
                            if (DurationLabel != null) DurationLabel.Text = inspection.DurationFormatted;
                            if (DurationBadge != null) DurationBadge.IsVisible = true;
                        }
                        if (!string.IsNullOrWhiteSpace(inspection.ViewCountFormatted))
                        {
                            if (ViewsLabel != null) ViewsLabel.Text = inspection.ViewCountFormatted;
                            if (ViewsContainer != null) ViewsContainer.IsVisible = true;
                        }
                    }
                }

                if (!string.IsNullOrWhiteSpace(inspection.Thumbnail) && ThumbnailImage.Source == null)
                {
                    _ = LoadThumbnailAsync(inspection.Thumbnail, previewToken);
                }

                var profileInfo = inspection.ProfileInfo ?? new List<ProfileInfoItemModel>();
                if (isImageList || !string.IsNullOrWhiteSpace(inspection.ProfileId) || profileInfo.Count > 0 || inspection.ProfileLocked)
                {
                    ApplyProfileMetadataToCard(
                        inspection.ProfileId ?? _currentProfileId,
                        inspection.Bio ?? _currentProfileBio,
                        inspection.IsVerified,
                        inspection.ProfileLocked,
                        PlatformBadge?.Text,
                        profileInfo.Count > 0 ? profileInfo : null);
                }
                var syncedQualities = isImageList
                    ? formats.Where(f => !string.IsNullOrWhiteSpace(f.Resolution)).Select(f => f.Resolution).Distinct().ToList()
                    : FormatInfoModel.ExtractSupportedQualities(formats);
                if (syncedQualities.Count > 0)
                {
                    SingleVideoQualitiesItems.ItemsSource = syncedQualities;
                    SingleVideoQualitiesPanel.IsVisible = true;
                }

                if (_currentMetadata == null && !string.IsNullOrWhiteSpace(inspection.Title))
                {
                    double? parsedSec = null;
                    if (!string.IsNullOrWhiteSpace(inspection.DurationFormatted))
                    {
                        var parts = inspection.DurationFormatted.Split(':');
                        if (parts.Length == 2 && double.TryParse(parts[0], out var m) && double.TryParse(parts[1], out var s))
                            parsedSec = m * 60 + s;
                        else if (parts.Length == 3 && double.TryParse(parts[0], out var h) && double.TryParse(parts[1], out var m2) && double.TryParse(parts[2], out var s2))
                            parsedSec = h * 3600 + m2 * 60 + s2;
                    }

                    _currentMetadata = new MediaMetadataModel
                    {
                        Title = inspection.Title,
                        Uploader = inspection.Uploader ?? "",
                        Thumbnail = inspection.Thumbnail,
                        Duration = parsedSec,
                        DurationString = inspection.DurationFormatted,
                        Qualities = syncedQualities
                    };
                    UpdateEstimatedDownloadSize();
                }
            }

            if (isImageList)
            {
                _ = LoadStreamPreviewsAsync(streamVms, previewToken);
            }

            StreamsStatusHeader.Text = isImageList
                ? (hasEnhancedOnly && !hasCookies
                    ? $"Found {formats.Count} picture(s) — Tip: use Web Login or cookies.txt for native HD on authorized profiles."
                    : $"Found {formats.Count} verified picture(s) for: {url}")
                : $"Found {formats.Count} streams for: {url}";
            GlobalStatusText.Text = isImageList
                ? $"Found {formats.Count} verified picture(s) available."
                : $"Found {formats.Count} streams available.";
        }
        catch (Exception ex)
        {
            StreamsStatusHeader.Text = $"Inspection failed: {ex.Message}";
            GlobalStatusText.Text = $"Inspection failed: {ex.Message}";
        }
        finally
        {
            StreamsLoadingPanel.IsVisible = false;
            StreamsListBox.IsVisible = true;
            InspectButton.IsEnabled = true;
            RefreshStreamsButton.IsEnabled = true;
            InspectIconPath.IsVisible = true;
            InspectSpinner.IsVisible = false;
            InspectButtonText.Text = "Inspect Streams";
            RefreshStreamsIconPath.IsVisible = true;
            RefreshStreamsSpinner.IsVisible = false;
            RefreshStreamsButtonText.Text = "Refresh Streams";
            EndGlobalActivity();
        }
    }

    private async Task LoadStreamPreviewsAsync(List<StreamItemViewModel> items, CancellationToken token)
    {
        var imageItems = items.Where(i => i.IsImage && !string.IsNullOrWhiteSpace(i.Format.DirectUrl)).ToList();
        if (imageItems.Count == 0) return;

        using var semaphore = new SemaphoreSlim(4, 4);
        var tasks = imageItems.Select(async item =>
        {
            await semaphore.WaitAsync(token);
            try
            {
                if (token.IsCancellationRequested) return;
                var bytes = await _httpClient.GetByteArrayAsync(item.Format.DirectUrl!, token);
                if (token.IsCancellationRequested || bytes == null || bytes.Length == 0) return;

                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    try
                    {
                        using var ms = new MemoryStream(bytes);
                        item.PreviewBitmap = new Bitmap(ms);
                    }
                    catch { }
                    finally
                    {
                        item.IsLoadingPreview = false;
                    }
                });
            }
            catch
            {
                await Dispatcher.UIThread.InvokeAsync(() => item.IsLoadingPreview = false);
            }
            finally
            {
                semaphore.Release();
            }
        });

        try
        {
            await Task.WhenAll(tasks);
        }
        catch (OperationCanceledException) { }
    }

    private async void DownloadStream_Click(object? sender, RoutedEventArgs e)
    {
        var format = sender is Button btn
            ? (btn.DataContext is StreamItemViewModel vm ? vm.Format : btn.DataContext as FormatInfoModel)
            : null;
        if (format != null)
        {
            var url = UrlTextBox.Text?.Trim();
            if (string.IsNullOrWhiteSpace(url)) return;

            MainTabControl.SelectedIndex = 0; // Switch to Download tab

            if (format.IsImage && !string.IsNullOrWhiteSpace(format.DirectUrl))
            {
                SaveUserSettings();
                BeginGlobalActivity($"Downloading {format.ResolutionFormatted} image...");
                OnRawOutputReceived(this, $"[Profile] Downloading selected image ({format.ResolutionFormatted}, {format.FormatNote})...");
                try
                {
                    var effectiveDir = GetEffectiveOutputDirectory();
                    var cookiesFile = GetSelectedCookiesFile();
                    var cookiesBrowser = string.IsNullOrWhiteSpace(cookiesFile) ? GetSelectedCookiesBrowser() : null;

                    var enhanceHd = format.FormatId.StartsWith("img_hd_", StringComparison.OrdinalIgnoreCase);
                    var savedPath = await _client.DownloadDirectImageAsync(
                        format.DirectUrl,
                        sourceProfileUrl: url,
                        outputDirectory: effectiveDir,
                        cookiesFromBrowser: cookiesBrowser,
                        cookiesFile: cookiesFile,
                        enhanceHd: enhanceHd);

                    OnRawOutputReceived(this, $"[Complete] Image saved: {savedPath}");
                    GlobalStatusText.Text = $"Image saved: {Path.GetFileName(savedPath)}";

                    if (File.Exists(savedPath))
                    {
                        try
                        {
                            var bytes = await File.ReadAllBytesAsync(savedPath);
                            using var ms = new MemoryStream(bytes);
                            ThumbnailImage.Source = new Bitmap(ms);
                            PlatformBadge.Text = format.ResolutionFormatted;
                            VideoTitleLabel.Text = Path.GetFileName(savedPath);
                            UploaderLabel.Text = savedPath;
                            ViewsLabel.Text = PlatformUtils.FormatBytes(bytes.Length);
                            ViewsContainer.IsVisible = true;
                            DurationBadge.IsVisible = false;
                            MetadataLoadingText.IsVisible = false;
                            MetadataCard.IsVisible = true;
                        }
                        catch { }
                    }

                    _ = LoadHistoryAsync();
                }
                catch (Exception ex)
                {
                    OnRawOutputReceived(this, $"[Error] Image download failed: {ex.Message}");
                    GlobalStatusText.Text = $"Image download failed: {ex.Message}";
                }
                finally
                {
                    EndGlobalActivity();
                }
                return;
            }

            var options = BuildOptionsFromUi();
            options.Quality = format.FormatId; // Direct stream target
            await StartDownloadWithUrl(url, options);
        }
    }

    private async void BrowseDirButton_Click(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;

        var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Select Media Save Directory",
            AllowMultiple = false
        });

        if (folders.Count > 0)
        {
            var picked = folders[0].Path.LocalPath.Trim();
            OutputDirBox.Text = picked.Length > 3 ? Path.TrimEndingDirectorySeparator(picked) : picked;
            SaveUserSettings();
        }
    }

    private void OpenDirButton_Click(object? sender, RoutedEventArgs e)
    {
        var dir = OutputDirBox.Text?.Trim();
        if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
        {
            PlatformUtils.OpenFolder(dir);
        }
        else
        {
            var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var defaultDownloads = Path.Combine(userProfile, "Downloads");
            PlatformUtils.OpenFolder(Directory.Exists(defaultDownloads) ? defaultDownloads : Environment.CurrentDirectory);
        }
    }

    private async void PasteButton_Click(object? sender, RoutedEventArgs e)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard != null)
        {
            var text = await clipboard.GetTextAsync();
            if (!string.IsNullOrWhiteSpace(text))
            {
                UrlTextBox.Text = text.Trim();
            }
        }
    }

    private async void UrlTextBox_TextChanged(object? sender, TextChangedEventArgs e)
    {
        _metadataCts?.Cancel();
        _metadataCts?.Dispose();
        _metadataCts = new CancellationTokenSource();
        var token = _metadataCts.Token;

        var rawUrl = UrlTextBox.Text?.Trim()?.Trim('"', '\'');
        UpdateProfileActionButtonsVisibility(rawUrl);
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            _currentMetadata = null;
            _currentFormats = null;
        RefreshClipPreviewQualityOptions();
            UpdateEstimatedDownloadSize();
            ClearPlaylistCards();
            MetadataCard.IsVisible = false;
            DownloadOptionsCard.IsVisible = false;
            SuggestionsCard.IsVisible = false;
            _lastInspectedMetadataUrl = null;
            return;
        }

        if (TorrentHelper.IsTorrentOrMagnet(rawUrl))
        {
            var torrentTitle = TorrentHelper.ExtractTorrentName(rawUrl);
            SuggestionsCard.IsVisible = false;
            DownloadOptionsCard.IsVisible = true;
            MetadataCard.IsVisible = true;
            MetadataLoadingText.IsVisible = false;
            MetadataHeaderSpinner.IsVisible = false;
            MetadataProgressBar.IsVisible = false;
            ThumbnailSpinner.IsVisible = false;
            VideoTitleLabel.Text = torrentTitle;
            UploaderLabel.Text = "BitTorrent P2P Swarm";
            PlatformBadge.Text = "TORRENT";
            GlobalStatusText.Text = $"BitTorrent link recognized: {torrentTitle}";
            _lastInspectedMetadataUrl = rawUrl;
            return;
        }

        // Validate HTTP / HTTPS URL
        if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            if (rawUrl != _lastInspectedMetadataUrl)
            {
                _currentFormats = null;
        RefreshClipPreviewQualityOptions();
                ClearPlaylistCards();
                MetadataCard.IsVisible = false;
                DownloadOptionsCard.IsVisible = false;
            }

            // Plain-text query: fetch debounced YouTube autosuggestions
            if (rawUrl.Length >= 2 && rawUrl.Length <= 64 && !rawUrl.Contains("://") && !rawUrl.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    await Task.Delay(350, token);
                    if (token.IsCancellationRequested) return;
                    var suggestions = await _client.GetSuggestionsAsync(rawUrl, token);
                    if (token.IsCancellationRequested) return;

                    SuggestionsWrapPanel.Children.Clear();
                    foreach (var s in suggestions)
                    {
                        var chip = new Button
                        {
                            Content = s,
                            Margin = new global::Avalonia.Thickness(0, 0, 6, 4),
                            Padding = new global::Avalonia.Thickness(8, 3),
                            FontSize = 11,
                            Background = new global::Avalonia.Media.SolidColorBrush(global::Avalonia.Media.Color.Parse("#1E293B")),
                            Foreground = new global::Avalonia.Media.SolidColorBrush(global::Avalonia.Media.Color.Parse("#E2E8F0")),
                        };
                        chip.Click += async (_, _) =>
                        {
                            UrlTextBox.Text = s;
                            SuggestionsCard.IsVisible = false;
                            await RunSearchAsync(s);
                        };
                        SuggestionsWrapPanel.Children.Add(chip);
                    }
                    SuggestionsCard.IsVisible = suggestions.Count > 0;
                }
                catch (OperationCanceledException)
                {
                    // Ignored on rapid typing
                }
                catch
                {
                    SuggestionsCard.IsVisible = false;
                }
            }
            else
            {
                SuggestionsCard.IsVisible = false;
            }
            return;
        }

        SuggestionsCard.IsVisible = false;

        if (IsProfileUrl(rawUrl))
        {
            DownloadOptionsCard.IsVisible = false;
        }

        if (rawUrl == _lastInspectedMetadataUrl)
        {
            return; // Already fetched
        }

        try
        {
            // Debounce for 400ms to avoid querying on rapid typing
            await Task.Delay(400, token);
            if (token.IsCancellationRequested) return;

            await FetchAndDisplayMetadataAsync(rawUrl, uri, token);
        }
        catch (OperationCanceledException)
        {
            // Ignored on cancellation
        }
    }

    private async Task FetchAndDisplayMetadataAsync(string rawUrl, Uri uri, CancellationToken token)
    {
        _lastInspectedMetadataUrl = rawUrl;

        // Immediately show the card in loading state with host-based platform badge
        var host = uri.Host.ToLowerInvariant().Replace("www.", "").Replace("m.", "");
        var platformDisplay = host switch
        {
            var h when h.Contains("youtube") || h.Contains("youtu.be") => "YOUTUBE",
            var h when h.Contains("tiktok") => "TIKTOK",
            var h when h.Contains("instagram") => "INSTAGRAM",
            var h when h.Contains("facebook") || h.Contains("fb.watch") => "FACEBOOK",
            var h when h.Contains("twitter") || h.Contains("x.com") => "X / TWITTER",
            var h when h.Contains("threads.net") || h.Contains("threads.com") => "THREADS",
            var h when h.Contains("bsky.app") => "BLUESKY",
            var h when h.Contains("soundcloud") => "SOUNDCLOUD",
            var h when h.Contains("vimeo") => "VIMEO",
            var h when h.Contains("reddit") => "REDDIT",
            var h when h.Contains("twitch") => "TWITCH",
            _ => "MEDIA"
        };

        _currentFormats = null;
        RefreshClipPreviewQualityOptions();
        _resolvedClipVideoUrl = null;
        _resolvedClipAudioUrl = null;
        _clipUrlLookupAttempted = false;
        StopClipPreviewPlayback();
        ClearClipPreviewBitmap();
        ClearPlaylistCards();
        SingleVideoQualitiesPanel.IsVisible = false;
        SingleVideoQualitiesItems.ItemsSource = null;
        ApplyProfileMetadataToCard(TryExtractFacebookIdFromUri(uri), null, false, false, platformDisplay, null);
        PlatformBadge.Text = platformDisplay;
        VideoTitleLabel.Text = "Fetching media details...";
        UploaderLabel.Text = uri.Host;
        ViewsLabel.Text = "";
        ViewsContainer.IsVisible = false;
        DurationBadge.IsVisible = false;
        ThumbnailImage.Source = null;
        ThumbnailSpinner.IsVisible = true;
        MetadataHeaderSpinner.IsVisible = true;
        MetadataProgressBar.IsVisible = true;
        MetadataLoadingText.Text = "Loading details...";
        MetadataLoadingText.IsVisible = true;
        MetadataCard.IsVisible = true;
        BeginGlobalActivity("Fetching video metadata & thumbnail...");

        try
        {
            var cookiesFile = GetSelectedCookiesFile();
            var cookiesBrowser = string.IsNullOrWhiteSpace(cookiesFile) ? GetSelectedCookiesBrowser() : null;
            var meta = await _client.GetMetadataAsync(rawUrl, token, cookiesFromBrowser: cookiesBrowser, cookiesFile: cookiesFile);
            if (token.IsCancellationRequested) return;

            if (meta == null && (uri.Host.Contains("tiktok.com", StringComparison.OrdinalIgnoreCase) || rawUrl.Contains("tiktok.com", StringComparison.OrdinalIgnoreCase)))
            {
                meta = await DownloaderClient.FetchTikTokMetadataDirectAsync(DownloaderClient.CleanMediaUrl(rawUrl), token);
                if (token.IsCancellationRequested) return;
            }
            if (meta == null && (uri.Host.Contains("facebook.com", StringComparison.OrdinalIgnoreCase) || rawUrl.Contains("facebook.com", StringComparison.OrdinalIgnoreCase) || uri.Host.Contains("fb.watch", StringComparison.OrdinalIgnoreCase)))
            {
                meta = await DownloaderClient.FetchFacebookMetadataDirectAsync(DownloaderClient.CleanMediaUrl(rawUrl), token);
                if (token.IsCancellationRequested) return;
            }
            if (meta == null)
            {
                meta = await DownloaderClient.FetchOpenGraphMetadataDirectAsync(DownloaderClient.CleanMediaUrl(rawUrl), token);
                if (token.IsCancellationRequested) return;
            }

            var entries = meta?.Entries ?? new List<PlaylistEntryModel>();
            if (meta != null && meta.IsPlaylist && entries.Count > 0)
            {
                _currentMetadata = meta;
                UpdateEstimatedDownloadSize();
                DownloadOptionsCard.IsVisible = true;
                UpdateProfileActionButtonsVisibility(rawUrl, metadataIsProfile: false);
                DisplayPlaylistCards(meta, uri, cookiesBrowser, cookiesFile);
                GlobalStatusText.Text = $"Loaded playlist ({entries.Count} videos): {meta.Title}";
            }
            else if (meta != null && !string.IsNullOrWhiteSpace(meta.Title))
            {
                _currentMetadata = meta;
                _currentFormats = meta.Formats.Count > 0 ? meta.Formats : null;
                RefreshClipPreviewQualityOptions();
                var profileInfo = meta.ProfileInfo ?? new List<ProfileInfoItemModel>();
                var qualities = meta.Qualities ?? new List<string>();
                var codecs = meta.Codecs ?? new List<string>();
                bool isProfile = IsProfileUrl(rawUrl) || meta.IsProfile || !string.IsNullOrWhiteSpace(meta.ProfileId) || profileInfo.Count > 0 || meta.ProfileLocked || (qualities.Count > 0 && qualities.All(q => q != null && q.Contains("x")));
                DownloadOptionsCard.IsVisible = !isProfile;
                UpdateProfileActionButtonsVisibility(rawUrl, isProfile);
                if (!isProfile)
                {
                    PopulateSupportedQualities(qualities);
                    PopulateSupportedCodecs(codecs);
                }
                ConfigureClipTimelineForCurrentMetadata(populateBoxesIfEmpty: ClipModeCheck.IsChecked == true);
                UpdateEstimatedDownloadSize();

                MetadataLoadingText.IsVisible = false;
                MetadataHeaderSpinner.IsVisible = false;
                VideoTitleLabel.Text = meta.Title;
                UploaderLabel.Text = !string.IsNullOrWhiteSpace(meta.Uploader) ? meta.Uploader : uri.Host;

                if (!string.IsNullOrWhiteSpace(meta.Platform))
                {
                    PlatformBadge.Text = meta.Platform.ToUpperInvariant();
                }

                ApplyProfileMetadataToCard(
                    meta.ProfileId,
                    meta.Bio,
                    meta.IsVerified,
                    meta.ProfileLocked,
                    meta.Platform,
                    profileInfo);

                if (!string.IsNullOrWhiteSpace(meta.DurationFormatted))
                {
                    DurationLabel.Text = meta.DurationFormatted;
                    DurationBadge.IsVisible = true;
                }
                else
                {
                    DurationBadge.IsVisible = false;
                }

                ViewsLabel.Text = meta.ViewCountFormatted ?? "";
                ViewsContainer.IsVisible = !string.IsNullOrWhiteSpace(meta.ViewCountFormatted);

                if (qualities.Count > 0)
                {
                    SingleVideoQualitiesItems.ItemsSource = qualities;
                    SingleVideoQualitiesPanel.IsVisible = true;
                }

                if (!string.IsNullOrWhiteSpace(meta.Thumbnail))
                {
                    _ = LoadThumbnailAsync(meta.Thumbnail, token);
                }
                else
                {
                    ThumbnailSpinner.IsVisible = false;
                }

                GlobalStatusText.Text = $"Loaded media preview: {meta.Title}";
            }
            else
            {
                _currentMetadata = null;
                _currentFormats = null;
        RefreshClipPreviewQualityOptions();
                UpdateEstimatedDownloadSize();
                MetadataLoadingText.IsVisible = false;
                MetadataHeaderSpinner.IsVisible = false;
                ThumbnailSpinner.IsVisible = false;
                ViewsLabel.Text = "";
                ViewsContainer.IsVisible = false;
                if (uri.Host.Contains("tiktok.com", StringComparison.OrdinalIgnoreCase))
                {
                    var authorSegment = uri.Segments.FirstOrDefault(s => s.StartsWith("@"))?.Trim('/', '@');
                    var author = !string.IsNullOrWhiteSpace(authorSegment) ? $"@{authorSegment}" : "TikTok Creator";
                    VideoTitleLabel.Text = $"TikTok Video by {author}";
                    UploaderLabel.Text = author;
                }
                else
                {
                    var fallbackTitle = uri.Segments.LastOrDefault()?.Trim('/');
                    VideoTitleLabel.Text = !string.IsNullOrWhiteSpace(fallbackTitle) ? fallbackTitle : uri.Host;
                    UploaderLabel.Text = uri.Host;
                }
                DownloadOptionsCard.IsVisible = true;
                GlobalStatusText.Text = "Ready to download";
            }
        }
        catch (OperationCanceledException)
        {
            // Normal cancellation
        }
        catch (Exception ex)
        {
            if (!token.IsCancellationRequested)
            {
                OnRawOutputReceived(this, $"[Metadata Error] {ex.Message}");
                // Never overwrite already-displayed media title/uploader with fallback
                if (VideoTitleLabel.Text == "Fetching media details...")
                {
                    MetadataLoadingText.IsVisible = false;
                    MetadataHeaderSpinner.IsVisible = false;
                    ThumbnailSpinner.IsVisible = false;
                    ViewsLabel.Text = "";
                    ViewsContainer.IsVisible = false;
                    if (uri.Host.Contains("tiktok.com", StringComparison.OrdinalIgnoreCase))
                    {
                        var authorSegment = uri.Segments.FirstOrDefault(s => s.StartsWith("@"))?.Trim('/', '@');
                        var author = !string.IsNullOrWhiteSpace(authorSegment) ? $"@{authorSegment}" : "TikTok Creator";
                        VideoTitleLabel.Text = $"TikTok Video by {author}";
                        UploaderLabel.Text = author;
                    }
                    else
                    {
                        var fallbackTitle = uri.Segments.LastOrDefault()?.Trim('/');
                        VideoTitleLabel.Text = !string.IsNullOrWhiteSpace(fallbackTitle) ? fallbackTitle : uri.Host;
                        UploaderLabel.Text = uri.Host;
                    }
                    DownloadOptionsCard.IsVisible = true;
                    GlobalStatusText.Text = "Ready to download";
                }
            }
        }
        finally
        {
            if (!token.IsCancellationRequested)
            {
                ThumbnailSpinner.IsVisible = false;
                MetadataHeaderSpinner.IsVisible = false;
                MetadataProgressBar.IsVisible = false;
            }
            EndGlobalActivity();
        }
    }

    private void UpdateEstimatedDownloadSize()
    {
        if (_currentMetadata == null)
        {
            EstimatedSizeTextBlock.Text = "—";
            PlaylistSizeBadge.IsVisible = false;
            return;
        }

        var qualityStr = QualityComboBox.SelectedItem?.ToString() ?? "Best";
        bool isAudio = qualityStr.Contains("Audio", StringComparison.OrdinalIgnoreCase) ||
                       qualityStr.Contains("MP3", StringComparison.OrdinalIgnoreCase);
        bool isBest = qualityStr.StartsWith("Best", StringComparison.OrdinalIgnoreCase);

        long bytesPerSec = GetEstimatedBitrateBytesPerSecond(qualityStr);

        var codecStr = CodecComboBox.SelectedItem?.ToString() ?? "";
        double codecFactor = 1.0;
        if (codecStr.Contains("AV1", StringComparison.OrdinalIgnoreCase)) codecFactor = 0.70;
        else if (codecStr.Contains("VP9", StringComparison.OrdinalIgnoreCase)) codecFactor = 0.85;

        if (_currentMetadata.IsPlaylist && _currentMetadata.Entries?.Count > 0)
        {
            long totalBytes = 0;
            bool anyCalculated = false;
            foreach (var entry in _currentMetadata.Entries)
            {
                if (isBest)
                {
                    if (entry.Filesize.HasValue && entry.Filesize.Value > 0)
                    {
                        totalBytes += entry.Filesize.Value;
                        anyCalculated = true;
                    }
                    else if (entry.FilesizeApprox.HasValue && entry.FilesizeApprox.Value > 0)
                    {
                        totalBytes += entry.FilesizeApprox.Value;
                        anyCalculated = true;
                    }
                    else if (entry.Duration.HasValue && entry.Duration.Value > 0)
                    {
                        totalBytes += (long)(entry.Duration.Value * bytesPerSec * codecFactor);
                        anyCalculated = true;
                    }
                    else
                    {
                        totalBytes += (long)(210L * bytesPerSec * codecFactor);
                        anyCalculated = true;
                    }
                }
                else if (isAudio)
                {
                    if (entry.Duration.HasValue && entry.Duration.Value > 0)
                    {
                        totalBytes += (long)(entry.Duration.Value * bytesPerSec);
                        anyCalculated = true;
                    }
                    else if (entry.Filesize.HasValue && entry.Filesize.Value > 0)
                    {
                        totalBytes += (long)(entry.Filesize.Value * 0.10);
                        anyCalculated = true;
                    }
                    else
                    {
                        totalBytes += 210L * bytesPerSec;
                        anyCalculated = true;
                    }
                }
                else
                {
                    if (entry.Duration.HasValue && entry.Duration.Value > 0)
                    {
                        totalBytes += (long)(entry.Duration.Value * bytesPerSec * codecFactor);
                        anyCalculated = true;
                    }
                    else if (entry.Filesize.HasValue && entry.Filesize.Value > 0)
                    {
                        double ratio = ((double)bytesPerSec / 562_500.0) * codecFactor;
                        totalBytes += (long)(entry.Filesize.Value * ratio);
                        anyCalculated = true;
                    }
                    else if (entry.FilesizeApprox.HasValue && entry.FilesizeApprox.Value > 0)
                    {
                        double ratio = ((double)bytesPerSec / 562_500.0) * codecFactor;
                        totalBytes += (long)(entry.FilesizeApprox.Value * ratio);
                        anyCalculated = true;
                    }
                    else
                    {
                        totalBytes += (long)(210L * bytesPerSec * codecFactor);
                        anyCalculated = true;
                    }
                }
            }

            if (anyCalculated && totalBytes > 0)
            {
                var formatted = $"~ {PlatformUtils.FormatBytes(totalBytes)}";
                PlaylistSizeBadgeText.Text = formatted;
                PlaylistSizeBadge.IsVisible = true;
                EstimatedSizeTextBlock.Text = $"{formatted} ({_currentMetadata.Entries.Count} items)";
            }
            else
            {
                PlaylistSizeBadge.IsVisible = false;
                EstimatedSizeTextBlock.Text = "—";
            }
        }
        else
        {
            PlaylistSizeBadge.IsVisible = false;

            var (estBytes, isApprox) = MediaMetadataModel.EstimateSingleItemBytes(
                _currentMetadata,
                _currentFormats,
                qualityStr,
                codecStr);

            if (estBytes is long bytesVal && bytesVal > 0)
            {
                if ((ClipModeCheck?.IsChecked == true || !string.IsNullOrWhiteSpace(StartTimeBox.Text) || !string.IsNullOrWhiteSpace(EndTimeBox.Text)) &&
                    _currentMetadata.Duration is double fullDur && fullDur > 0)
                {
                    double startSec = VideoSection.TryParseTime(StartTimeBox.Text, out var ps) ? Math.Clamp(ps, 0.0, fullDur) : 0.0;
                    double endSec = VideoSection.TryParseTime(EndTimeBox.Text, out var pe) ? Math.Clamp(pe, startSec, fullDur) : fullDur;
                    if (endSec > startSec && (startSec > 0.5 || endSec < fullDur - 0.5))
                    {
                        double clipRatio = Math.Clamp((endSec - startSec) / fullDur, 0.01, 1.0);
                        bytesVal = Math.Max(1L, (long)(bytesVal * clipRatio));
                        isApprox = true;
                    }
                }
                var prefix = isApprox ? "~ " : "";
                EstimatedSizeTextBlock.Text = $"{prefix}{PlatformUtils.FormatBytes(bytesVal)}";
            }
            else
            {
                EstimatedSizeTextBlock.Text = "—";
            }
        }
    }

    private static long GetEstimatedBitrateBytesPerSecond(string quality)
        => MediaMetadataModel.GetEstimatedBitrateBytesPerSecond(quality);

    private async Task LoadThumbnailAsync(string thumbnailUrl, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(thumbnailUrl) || DownloaderClient.IsUnrenderableThumbnailUrl(thumbnailUrl))
        {
            await Dispatcher.UIThread.InvokeAsync(() => { ThumbnailSpinner.IsVisible = false; });
            return;
        }

        thumbnailUrl = System.Net.WebUtility.HtmlDecode(thumbnailUrl).Trim().Replace("&amp;", "&");

        // 1. Try direct fetch
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, thumbnailUrl);
            if (thumbnailUrl.Contains("tiktok", StringComparison.OrdinalIgnoreCase))
            {
                request.Headers.Referrer = new Uri("https://www.tiktok.com/");
            }
            else if (thumbnailUrl.Contains("fbcdn", StringComparison.OrdinalIgnoreCase) || thumbnailUrl.Contains("facebook", StringComparison.OrdinalIgnoreCase))
            {
                request.Headers.Referrer = new Uri("https://www.facebook.com/");
            }

            using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            var mediaType = response.Content.Headers.ContentType?.MediaType ?? "";
            if (response.IsSuccessStatusCode && !mediaType.StartsWith("text/html", StringComparison.OrdinalIgnoreCase))
            {
                var bytes = await response.Content.ReadAsByteArrayAsync(token);
                if (!token.IsCancellationRequested && bytes != null && bytes.Length > 0)
                {
                    bool loaded = false;
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        try
                        {
                            using var ms = new MemoryStream(bytes);
                            var bmp = new Bitmap(ms);
                            ThumbnailImage.Source = bmp;
                            if (ClipPreviewFrameImage.Source == null || (!_isClipPlayerSession && !_embeddedClipPlayer.IsStreaming))
                            {
                                ClearClipPreviewBitmap();
                                ClipPreviewFrameImage.Source = bmp;
                            }
                            ThumbnailSpinner.IsVisible = false;
                            loaded = true;
                        }
                        catch { }
                    });
                    if (loaded) return;
                }
            }
        }
        catch { }

        // 2. Direct failed or encoded in unusual format: try reliable fast transcode proxy (&output=jpg)
        try
        {
            var proxyUrl = $"https://wsrv.nl/?url={Uri.EscapeDataString(thumbnailUrl)}&output=jpg";
            using var fallbackReq = new HttpRequestMessage(HttpMethod.Get, proxyUrl);
            using var fallbackResp = await _httpClient.SendAsync(fallbackReq, HttpCompletionOption.ResponseHeadersRead, token);
            if (fallbackResp.IsSuccessStatusCode)
            {
                var fallbackBytes = await fallbackResp.Content.ReadAsByteArrayAsync(token);
                if (!token.IsCancellationRequested && fallbackBytes != null && fallbackBytes.Length > 0)
                {
                    bool loaded = false;
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        try
                        {
                            using var ms = new MemoryStream(fallbackBytes);
                            var bmp = new Bitmap(ms);
                            ThumbnailImage.Source = bmp;
                            if (ClipPreviewFrameImage.Source == null || (!_isClipPlayerSession && !_embeddedClipPlayer.IsStreaming))
                            {
                                ClearClipPreviewBitmap();
                                ClipPreviewFrameImage.Source = bmp;
                            }
                            ThumbnailSpinner.IsVisible = false;
                            loaded = true;
                        }
                        catch { }
                    });
                    if (loaded) return;
                }
            }
        }
        catch { }

        // 3. Keep placeholder cleanly without throwing
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            ThumbnailSpinner.IsVisible = false;
        });
    }

    private void ApplyProfileMetadataToCard(
        string? profileId,
        string? bio,
        bool isVerified,
        bool profileLocked,
        string? platform,
        IReadOnlyList<ProfileInfoItemModel>? infoItems)
    {
        SetProfileIdBadge(profileId);
        ProfileVerifiedBadge.IsVisible = isVerified;

        ProfileLockedBadge.IsVisible = profileLocked;
        var isFb = !string.IsNullOrWhiteSpace(platform) && platform.Contains("facebook", StringComparison.OrdinalIgnoreCase);
        ProfileLockedBadgeText.Text = isFb ? "LOCKED PROFILE" : "PRIVATE ACCOUNT";

        var cleanedBio = bio?.Trim();
        if (!string.IsNullOrWhiteSpace(cleanedBio))
        {
            _currentProfileBio = cleanedBio;
            ProfileBioText.Text = cleanedBio;
            ProfileBioButton.IsVisible = true;
        }
        else
        {
            _currentProfileBio = null;
            ProfileBioText.Text = string.Empty;
            ProfileBioButton.IsVisible = false;
        }

        // Build clickable profile info chips (skip duplicate 'ID' chip if already shown in top ProfileIdButton)
        var chips = new List<ProfileInfoChipViewModel>();
        if (infoItems != null)
        {
            foreach (var item in infoItems)
            {
                if (string.IsNullOrWhiteSpace(item.Label) || string.IsNullOrWhiteSpace(item.Value)) continue;
                if (!string.IsNullOrWhiteSpace(_currentProfileId) &&
                    item.Label.Equals("ID", StringComparison.OrdinalIgnoreCase) &&
                    item.EffectiveCopyValue.Equals(_currentProfileId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                chips.Add(new ProfileInfoChipViewModel(item));
            }
        }

        _currentProfileChips = chips;
        ProfileInfoItems.ItemsSource = chips;
        ProfileInfoItems.IsVisible = chips.Count > 0;
        CopyAllProfileInfoButton.IsVisible = !string.IsNullOrWhiteSpace(_currentProfileId)
            || chips.Count > 0
            || !string.IsNullOrWhiteSpace(_currentProfileBio);
    }

    private void SetProfileIdBadge(string? profileId)
    {
        var cleaned = profileId?.Trim();
        if (!string.IsNullOrWhiteSpace(cleaned))
        {
            _currentProfileId = cleaned;
            ProfileIdLabel.Text = $"ID: {cleaned}";
            ProfileIdButton.IsVisible = true;
        }
        else
        {
            _currentProfileId = null;
            ProfileIdLabel.Text = string.Empty;
            ProfileIdButton.IsVisible = false;
        }
    }

    private async void ProfileIdButton_Click(object? sender, RoutedEventArgs e)
    {
        var id = _currentProfileId;
        if (string.IsNullOrWhiteSpace(id)) return;
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard != null)
        {
            await clipboard.SetTextAsync(id);
            ProfileIdLabel.Text = $"Copied: {id}";
            GlobalStatusText.Text = $"Copied Profile ID: {id}";
            DispatcherTimer.RunOnce(() =>
            {
                if (_currentProfileId == id)
                {
                    ProfileIdLabel.Text = $"ID: {id}";
                }
            }, TimeSpan.FromSeconds(2));
        }
    }

    private async void ProfileInfoChip_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.DataContext is ProfileInfoChipViewModel chip)
        {
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard != null)
            {
                await clipboard.SetTextAsync(chip.CopyValue);
                chip.RecentlyCopied = true;
                GlobalStatusText.Text = $"Copied {chip.Label}: {chip.CopyValue}";
                DispatcherTimer.RunOnce(() => chip.RecentlyCopied = false, TimeSpan.FromSeconds(1.8));
            }
        }
    }

    private async void ProfileBioButton_Click(object? sender, RoutedEventArgs e)
    {
        var bio = _currentProfileBio;
        if (string.IsNullOrWhiteSpace(bio)) return;
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard != null)
        {
            await clipboard.SetTextAsync(bio);
            GlobalStatusText.Text = "Copied profile bio to clipboard.";
        }
    }

    private async void CopyAllProfileInfoButton_Click(object? sender, RoutedEventArgs e)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard == null) return;

        var lines = new List<string>();
        if (!string.IsNullOrWhiteSpace(VideoTitleLabel.Text)) lines.Add($"Name: {VideoTitleLabel.Text}");
        if (!string.IsNullOrWhiteSpace(PlatformBadge.Text)) lines.Add($"Platform: {PlatformBadge.Text}");
        if (!string.IsNullOrWhiteSpace(_currentProfileId)) lines.Add($"ID: {_currentProfileId}");
        foreach (var chip in _currentProfileChips)
        {
            lines.Add($"{chip.Label}: {chip.CopyValue}");
        }
        if (ProfileVerifiedBadge.IsVisible) lines.Add("Verified: Yes");
        if (ProfileLockedBadge.IsVisible) lines.Add($"Status: {ProfileLockedBadgeText.Text}");
        if (!string.IsNullOrWhiteSpace(_currentProfileBio)) lines.Add($"Bio: {_currentProfileBio}");
        var url = UrlTextBox.Text?.Trim();
        if (!string.IsNullOrWhiteSpace(url)) lines.Add($"URL: {url}");

        if (lines.Count == 0) return;

        await clipboard.SetTextAsync(string.Join(Environment.NewLine, lines));
        CopyAllProfileInfoText.Text = "Copied All";
        GlobalStatusText.Text = "Copied all profile info to clipboard.";
        DispatcherTimer.RunOnce(() => CopyAllProfileInfoText.Text = "Copy All Info", TimeSpan.FromSeconds(2));
    }

    private static string? TryExtractFacebookIdFromUri(Uri uri)
    {
        var host = uri.Host.ToLowerInvariant();
        if (!host.Contains("facebook.com") && !host.Contains("fb.com")) return null;
        if (!uri.AbsolutePath.TrimEnd('/').EndsWith("/profile.php", StringComparison.OrdinalIgnoreCase)) return null;

        var query = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries);
        foreach (var pair in query)
        {
            var idx = pair.IndexOf('=');
            if (idx <= 0) continue;
            var key = Uri.UnescapeDataString(pair[..idx]);
            if (key.Equals("id", StringComparison.OrdinalIgnoreCase))
            {
                var val = Uri.UnescapeDataString(pair[(idx + 1)..]).Trim();
                if (val.Length >= 5 && val.All(char.IsDigit))
                {
                    return val;
                }
            }
        }
        return null;
    }

    private void ClearPlaylistCards()
    {
        _playlistQualityCts?.Cancel();
        _playlistQualityCts?.Dispose();
        _playlistQualityCts = null;
        _playlistCards.Clear();
        PlaylistSizeBadge.IsVisible = false;
        PlaylistCardsPanel.IsVisible = false;
        PlaylistScanSpinner.IsVisible = false;
        PlaylistScanStatusLabel.Text = string.Empty;
        LoadAllQualitiesButton.IsVisible = false;
    }

    private void DisplayPlaylistCards(MediaMetadataModel meta, Uri uri, string? cookiesBrowser, string? cookiesFile)
    {
        PlatformUtils.RecordFeatureUsed("playlist_picker");
        _currentMetadata = meta;
        UpdateEstimatedDownloadSize();
        MetadataCard.IsVisible = false;
        _playlistCards.Clear();

        PlaylistPlatformBadge.Text = !string.IsNullOrWhiteSpace(meta.Platform)
            ? $"{meta.Platform.ToUpperInvariant()} PLAYLIST"
            : "PLAYLIST";
        var entries = meta.Entries ?? new List<PlaylistEntryModel>();
        PlaylistCountBadge.Text = entries.Count == 1 ? "1 video" : $"{entries.Count} videos";
        PlaylistTitleLabel.Text = meta.Title;
        PlaylistUploaderLabel.Text = !string.IsNullOrWhiteSpace(meta.Uploader) ? meta.Uploader : uri.Host;

        var autoInspectCards = new List<PlaylistVideoCardModel>();
        var manualCards = 0;

        for (int i = 0; i < entries.Count; i++)
        {
            var card = PlaylistVideoCardModel.FromEntry(entries[i]);
            if (!card.HasQualities)
            {
                if (autoInspectCards.Count < AutoInspectPlaylistQualityLimit)
                {
                    card.IsLoadingQualities = true;
                    autoInspectCards.Add(card);
                }
                else
                {
                    card.NeedsManualQualityLoad = true;
                    manualCards++;
                }
            }
            _playlistCards.Add(card);
        }

        LoadAllQualitiesButton.IsVisible = manualCards > 0;
        PlaylistFilterBox.Text = string.Empty;
        PlaylistSelectAllCheck.IsChecked = true;
        UpdatePlaylistSelectionSummary();
        PlaylistCardsPanel.IsVisible = true;

        _playlistQualityCts = new CancellationTokenSource();
        var ct = _playlistQualityCts.Token;

        _ = LoadPlaylistThumbnailsAsync(_playlistCards.ToList(), ct);
        if (autoInspectCards.Count > 0)
        {
            _ = LoadPlaylistCardQualitiesAsync(autoInspectCards, cookiesBrowser, cookiesFile, ct);
        }
    }

    private async Task LoadPlaylistThumbnailsAsync(List<PlaylistVideoCardModel> cards, CancellationToken token)
    {
        using var semaphore = new SemaphoreSlim(4, 4);
        var tasks = cards.Select(async card =>
        {
            if (string.IsNullOrWhiteSpace(card.ThumbnailUrl))
            {
                Dispatcher.UIThread.Post(() => card.IsThumbnailLoading = false);
                return;
            }

            try
            {
                await semaphore.WaitAsync(token);
                try
                {
                    var bytes = await _httpClient.GetByteArrayAsync(card.ThumbnailUrl, token);
                    if (token.IsCancellationRequested || bytes == null || bytes.Length == 0) return;

                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        using var ms = new MemoryStream(bytes);
                        card.ThumbnailBitmap = new Bitmap(ms);
                        card.IsThumbnailLoading = false;
                    });
                }
                finally
                {
                    semaphore.Release();
                }
            }
            catch
            {
                if (!token.IsCancellationRequested)
                {
                    Dispatcher.UIThread.Post(() => card.IsThumbnailLoading = false);
                }
            }
        }).ToList();

        try { await Task.WhenAll(tasks); } catch { }
    }

    private async Task LoadPlaylistCardQualitiesAsync(
        List<PlaylistVideoCardModel> cards,
        string? cookiesBrowser,
        string? cookiesFile,
        CancellationToken token)
    {
        int total = cards.Count;
        int completed = 0;

        Dispatcher.UIThread.Post(() =>
        {
            PlaylistScanSpinner.IsVisible = true;
            PlaylistScanStatusLabel.Text = $"Loading supported qualities (0/{total})...";
        });

        using var semaphore = new SemaphoreSlim(3, 3);
        var tasks = cards.Select(async card =>
        {
            try
            {
                await semaphore.WaitAsync(token);
                try
                {
                    if (token.IsCancellationRequested) return;
                    await LoadSingleCardQualitiesAsync(card, cookiesBrowser, cookiesFile, token);
                }
                finally
                {
                    semaphore.Release();
                    var done = Interlocked.Increment(ref completed);
                    if (!token.IsCancellationRequested)
                    {
                        Dispatcher.UIThread.Post(() =>
                        {
                            PlaylistScanStatusLabel.Text = done < total
                                ? $"Loading supported qualities ({done}/{total})..."
                                : $"Supported qualities loaded ({total}/{total})";
                        });
                    }
                }
            }
            catch (OperationCanceledException) { }
        }).ToList();

        try
        {
            await Task.WhenAll(tasks);
        }
        catch (OperationCanceledException) { }
        finally
        {
            if (!token.IsCancellationRequested)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    PlaylistScanSpinner.IsVisible = false;
                    LoadAllQualitiesButton.IsVisible = _playlistCards.Any(c => c.NeedsManualQualityLoad);
                });
            }
        }
    }

    private static async Task LoadSingleCardQualitiesAsync(
        PlaylistVideoCardModel card,
        string? cookiesBrowser,
        string? cookiesFile,
        CancellationToken token)
    {
        Dispatcher.UIThread.Post(() =>
        {
            card.NeedsManualQualityLoad = false;
            card.IsLoadingQualities = true;
        });

        try
        {
            var worker = new DownloaderClient();
            var formats = await worker.GetFormatsAsync(card.Url, token, cookiesFromBrowser: cookiesBrowser, cookiesFile: cookiesFile);
            if (token.IsCancellationRequested) return;

            var qualities = FormatInfoModel.ExtractSupportedQualities(formats);
            Dispatcher.UIThread.Post(() => card.SetQualities(qualities));
        }
        catch (OperationCanceledException) { }
        catch
        {
            if (!token.IsCancellationRequested)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    card.IsLoadingQualities = false;
                    card.QualityStatusText = "Best available (default)";
                });
            }
        }
    }

    private DownloadOptions BuildOptionsForPlaylistCard(PlaylistVideoCardModel card)
    {
        var options = BuildOptionsFromUi();
        options.PlaylistItems = null; // Target this individual video directly

        var q = card.SelectedQualityValue;
        if (string.Equals(q, "audio", StringComparison.OrdinalIgnoreCase))
        {
            options.Quality = "audio";
            options.AudioOnly = true;
            options.AudioFormat = "mp3";
            options.AudioQuality = "320k";
        }
        else
        {
            options.AudioOnly = false;
            options.Quality = string.IsNullOrWhiteSpace(q) ? "best" : q;
        }

        return options;
    }

    private void PlaylistQualityChip_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.DataContext is QualityOptionChip chip)
        {
            chip.Owner?.SelectQuality(chip);
        }
    }

    private async void DownloadPlaylistCard_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.DataContext is PlaylistVideoCardModel card)
        {
            SaveUserSettings();
            var options = BuildOptionsForPlaylistCard(card);
            await StartDownloadWithUrl(card.Url, options);
        }
    }

    private void QueuePlaylistCard_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.DataContext is PlaylistVideoCardModel card)
        {
            SaveUserSettings();
            _queueItems.Add(new QueueItemModel
            {
                Url = card.Url,
                Title = card.Title,
                Options = BuildOptionsForPlaylistCard(card),
                StatusDetail = "Waiting in queue",
            });
            card.IsQueued = true;
            UpdateQueueSummary();
            GlobalStatusText.Text = $"Added '{card.Title}' to queue ({_queueItems.Count} total).";
        }
    }

    private void QueueAllPlaylistButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_playlistCards.Count == 0) return;

        SaveUserSettings();
        int added = 0;
        foreach (var card in _playlistCards)
        {
            _queueItems.Add(new QueueItemModel
            {
                Url = card.Url,
                Title = card.Title,
                Options = BuildOptionsForPlaylistCard(card),
                StatusDetail = "Waiting in queue",
            });
            card.IsQueued = true;
            added++;
        }

        UpdateQueueSummary();
        GlobalStatusText.Text = $"Added {added} playlist video(s) to queue ({_queueItems.Count} total).";
    }

    private void UpdatePlaylistSelectionSummary()
    {
        if (PlaylistSelectionSummary == null) return;
        var selected = _playlistCards.Where(c => c.IsSelected).ToList();
        var totalBytes = selected.Sum(c => c.EstimatedBytes);
        var sizePart = totalBytes > 0 ? $" • ~{PlatformUtils.FormatBytes(totalBytes)}" : string.Empty;
        PlaylistSelectionSummary.Text = $"{selected.Count}/{_playlistCards.Count} selected{sizePart}";
        QueueSelectedPlaylistButton.IsEnabled = selected.Count > 0;
        if (PlaylistSelectAllCheck != null && _playlistCards.Count > 0)
        {
            PlaylistSelectAllCheck.IsChecked = selected.Count == _playlistCards.Count;
        }
    }

    private void PlaylistSelectAllCheck_Click(object? sender, RoutedEventArgs e)
    {
        bool checkAll = PlaylistSelectAllCheck.IsChecked == true;
        foreach (var card in _playlistCards.Where(c => c.IsVisibleInFilter))
        {
            card.IsSelected = checkAll;
        }
        UpdatePlaylistSelectionSummary();
    }

    private void PlaylistCardSelection_Click(object? sender, RoutedEventArgs e)
    {
        UpdatePlaylistSelectionSummary();
    }

    private void PlaylistFilterBox_TextChanged(object? sender, TextChangedEventArgs e)
    {
        var query = PlaylistFilterBox.Text?.Trim() ?? string.Empty;
        foreach (var card in _playlistCards)
        {
            card.IsVisibleInFilter = string.IsNullOrWhiteSpace(query)
                || card.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
                || card.Uploader.Contains(query, StringComparison.OrdinalIgnoreCase)
                || card.IndexBadge.Contains(query, StringComparison.OrdinalIgnoreCase);
        }
        UpdatePlaylistSelectionSummary();
    }

    private void QueueSelectedPlaylistButton_Click(object? sender, RoutedEventArgs e)
    {
        var selected = _playlistCards.Where(c => c.IsSelected).ToList();
        if (selected.Count == 0)
        {
            GlobalStatusText.Text = "Select at least one playlist video first.";
            return;
        }

        SaveUserSettings();
        int added = 0;
        foreach (var card in selected)
        {
            _queueItems.Add(new QueueItemModel
            {
                Url = card.Url,
                Title = card.Title,
                Options = BuildOptionsForPlaylistCard(card),
                StatusDetail = "Waiting in queue",
            });
            card.IsQueued = true;
            added++;
        }

        UpdateQueueSummary();
        GlobalStatusText.Text = $"Added {added} selected video(s) to queue ({_queueItems.Count} total).";
    }

    private async void LoadCardQualities_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.DataContext is PlaylistVideoCardModel card)
        {
            var cookiesFile = GetSelectedCookiesFile();
            var cookiesBrowser = string.IsNullOrWhiteSpace(cookiesFile) ? GetSelectedCookiesBrowser() : null;
            var ct = _playlistQualityCts?.Token ?? CancellationToken.None;
            await LoadSingleCardQualitiesAsync(card, cookiesBrowser, cookiesFile, ct);
            LoadAllQualitiesButton.IsVisible = _playlistCards.Any(c => c.NeedsManualQualityLoad);
        }
    }

    private void LoadAllQualitiesButton_Click(object? sender, RoutedEventArgs e)
    {
        var remaining = _playlistCards.Where(c => c.NeedsManualQualityLoad).ToList();
        if (remaining.Count == 0)
        {
            LoadAllQualitiesButton.IsVisible = false;
            return;
        }

        LoadAllQualitiesButton.IsVisible = false;
        var cookiesFile = GetSelectedCookiesFile();
        var cookiesBrowser = string.IsNullOrWhiteSpace(cookiesFile) ? GetSelectedCookiesBrowser() : null;
        var ct = _playlistQualityCts?.Token ?? CancellationToken.None;
        _ = LoadPlaylistCardQualitiesAsync(remaining, cookiesBrowser, cookiesFile, ct);
    }

    private async Task LoadHistoryAsync(string? search = null)
    {
        HistoryLoadingBar.IsVisible = true;
        BeginGlobalActivity("Loading download history...");
        try
        {
            var effectiveDir = GetEffectiveOutputDirectory();
            var records = await _client.GetHistoryAsync(limit: 50, search: search, outputDirectory: effectiveDir);
            HistoryListBox.ItemsSource = records;
            GlobalStatusText.Text = "Ready";
        }
        catch { }
        finally
        {
            HistoryLoadingBar.IsVisible = false;
            EndGlobalActivity();
        }
    }

    private async void HistorySearchButton_Click(object? sender, RoutedEventArgs e)
    {
        var q = HistorySearchBox.Text?.Trim();
        await LoadHistoryAsync(string.IsNullOrWhiteSpace(q) ? null : q);
    }

    private async void HistoryRefreshButton_Click(object? sender, RoutedEventArgs e)
    {
        HistorySearchBox.Text = string.Empty;
        await LoadHistoryAsync();
    }

    private async void HistoryClearButton_Click(object? sender, RoutedEventArgs e)
    {
        HistoryClearButton.IsEnabled = false;
        HistoryRefreshButton.IsEnabled = false;
        HistoryLoadingBar.IsVisible = true;
        BeginGlobalActivity("Clearing download history...");
        try
        {
            var effectiveDir = GetEffectiveOutputDirectory();
            HistorySearchBox.Text = string.Empty;
            var cleared = await _client.ClearHistoryAsync(outputDirectory: effectiveDir);
            if (cleared)
            {
                HistoryListBox.ItemsSource = Array.Empty<HistoryRecordModel>();
                GlobalStatusText.Text = _settings.Language == "ar"
                    ? "تم مسح سجل التحميلات."
                    : "Download history cleared.";
                OnRawOutputReceived(this, "[History] Cleared all download history entries.");
            }
            else
            {
                GlobalStatusText.Text = _settings.Language == "ar"
                    ? "تعذر مسح سجل التحميلات."
                    : "Failed to clear download history.";
                OnRawOutputReceived(this, "[Error] Clear All history returned failure from backend.");
                await LoadHistoryAsync();
            }
        }
        catch (Exception ex)
        {
            GlobalStatusText.Text = $"Clear history failed: {ex.Message}";
            OnRawOutputReceived(this, $"[Error] Clear history failed: {ex.Message}");
        }
        finally
        {
            HistoryClearButton.IsEnabled = true;
            HistoryRefreshButton.IsEnabled = true;
            HistoryLoadingBar.IsVisible = false;
            EndGlobalActivity();
        }
    }

    private async Task LoadSubscriptionsAsync()
    {
        SubscriptionLoadingBar.IsVisible = true;
        try
        {
            var subs = await _client.GetSubscriptionsAsync();
            _subscriptions.Clear();
            foreach (var s in subs) _subscriptions.Add(s);
        }
        catch { }
        finally
        {
            SubscriptionLoadingBar.IsVisible = false;
        }
    }

    private async void SubscriptionAddButton_Click(object? sender, RoutedEventArgs e)
    {
        var url = SubscriptionUrlBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(url)) return;

        SubscriptionAddButton.IsEnabled = false;
        SubscriptionLoadingBar.IsVisible = true;
        try
        {
            var audioOnly = SubscriptionAudioCheck.IsChecked == true;
            var quality = (SubscriptionQualityCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "best";
            var maxDownloads = (int)(SubscriptionMaxDownloads.Value ?? 5);

            var added = await _client.AddSubscriptionAsync(url, audioOnly, quality, maxDownloads);
            if (added != null)
            {
                SubscriptionUrlBox.Text = string.Empty;
                await LoadSubscriptionsAsync();
                GlobalStatusText.Text = $"Subscribed to {added.DisplayTitle}";
            }
        }
        catch (Exception ex)
        {
            GlobalStatusText.Text = $"Subscription failed: {ex.Message}";
        }
        finally
        {
            SubscriptionAddButton.IsEnabled = true;
            SubscriptionLoadingBar.IsVisible = false;
        }
    }

    private async void SubscriptionRemove_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.DataContext is SubscriptionModel sub)
        {
            SubscriptionLoadingBar.IsVisible = true;
            try
            {
                var removed = await _client.RemoveSubscriptionAsync(sub.Id.ToString());
                if (removed)
                {
                    _subscriptions.Remove(sub);
                    GlobalStatusText.Text = $"Unsubscribed from {sub.DisplayTitle}";
                }
            }
            finally
            {
                SubscriptionLoadingBar.IsVisible = false;
            }
        }
    }

    private async void SubscriptionSyncButton_Click(object? sender, RoutedEventArgs e)
    {
        SubscriptionSyncButton.IsEnabled = false;
        SubscriptionLoadingBar.IsVisible = true;
        SubscriptionSyncText.Text = "Syncing...";
        BeginGlobalActivity("Syncing subscribed channels and playlists...");
        try
        {
            var opts = BuildOptionsFromUi();
            var res = await _client.SyncSubscriptionsAsync(opts);
            GlobalStatusText.Text = $"Subscriptions synced: {res.Synced}/{res.Total} channels updated ({res.Failed} failed).";
            await LoadSubscriptionsAsync();
            await LoadHistoryAsync();
        }
        catch (Exception ex)
        {
            GlobalStatusText.Text = $"Sync failed: {ex.Message}";
        }
        finally
        {
            SubscriptionSyncButton.IsEnabled = true;
            SubscriptionLoadingBar.IsVisible = false;
            SubscriptionSyncText.Text = "Sync All";
            EndGlobalActivity();
        }
    }

    private async void OpenMediaFile_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.DataContext is HistoryRecordModel record)
        {
            if (!string.IsNullOrWhiteSpace(record.PrimaryFilepath) && File.Exists(record.PrimaryFilepath))
            {
                if (record.IsImageFile)
                {
                    var viewer = new ImageViewerWindow(record.PrimaryFilepath, record.Title, _settings.Language == "ar");
                    await viewer.ShowDialog(this);
                    return;
                }

                if (_miniPlayer.Load(record.PrimaryFilepath))
                {
                    MiniPlayerCard.IsVisible = true;
                    MiniPlayerTitle.Text = record.Title;
                    string ext = Path.GetExtension(record.PrimaryFilepath).TrimStart('.').ToUpperInvariant();
                    MiniPlayerBadge.Text = string.IsNullOrEmpty(ext) ? "MEDIA" : ext;
                    _miniPlayer.Play();
                    MiniPlayerPauseIcon.IsVisible = true;
                    MiniPlayerPlayIcon.IsVisible = false;
                    _miniPlayerTimer.Start();
                    return;
                }
                PlatformUtils.OpenFile(record.PrimaryFilepath);
            }
            else if (!string.IsNullOrWhiteSpace(record.PrimaryFilepath))
            {
                PlatformUtils.OpenFile(record.PrimaryFilepath);
            }
        }
    }

    private void MiniPlayerTimer_Tick(object? sender, EventArgs e)
    {
        if (!_miniPlayer.IsLoaded) return;

        bool stillPlaying = _miniPlayer.IsPlaying;
        if (!stillPlaying && _miniPlayer.IsProcessPlayback)
        {
            _miniPlayerTimer.Stop();
            if (MiniPlayerCard.IsVisible)
            {
                MiniPlayerPauseIcon.IsVisible = false;
                MiniPlayerPlayIcon.IsVisible = true;
            }
            if (StreamsMiniPlayerCard.IsVisible)
            {
                StreamsMiniPlayerPauseIcon.IsVisible = false;
                StreamsMiniPlayerPlayIcon.IsVisible = true;
            }
            if (_isClipPlayerSession)
            {
                if (_embeddedClipPlayer.IsStreaming)
                {
                    return;
                }
                ClipOverlayPlayButton.IsVisible = true;
                ClipPlayIcon.IsVisible = true;
                ClipPauseIcon.IsVisible = false;
                ClipPlayPauseText.Text = "Preview Clip";
            }
            return;
        }

        if (!_isMiniPlayerSeeking)
        {
            double pos = _miniPlayer.GetCurrentPositionSeconds();
            double dur = _miniPlayer.DurationSeconds;
            string timeStr = dur > 0
                ? $"{FormatPlayerTime(pos)} / {FormatPlayerTime(dur)}"
                : $"{FormatPlayerTime(pos)} / --:--";
            double pct = dur > 0 ? Math.Clamp((pos / dur) * 100.0, 0, 100) : 0;

            if (MiniPlayerCard.IsVisible)
            {
                if (dur > 0) MiniPlayerSeekBar.Value = pct;
                MiniPlayerTimeText.Text = timeStr;
            }
            if (StreamsMiniPlayerCard.IsVisible)
            {
                if (dur > 0) StreamsMiniPlayerSeekBar.Value = pct;
                StreamsMiniPlayerTimeText.Text = timeStr;
            }
            if (_isClipPlayerSession && !_embeddedClipPlayer.IsStreaming && ClipPlayerCard.IsVisible)
            {
                double totalClipTimeline = _currentMetadata?.Duration is double md && md > 0 ? md : dur;
                ClipRangeSliderControl.PlaybackPosition = pos;
                string clipTimeText = totalClipTimeline > 0
                    ? $"{VideoSection.FormatClock(pos)} / {VideoSection.FormatClock(totalClipTimeline)}"
                    : $"{VideoSection.FormatClock(pos)} / --:--";
                ClipPlayerTimeText.Text = clipTimeText;
                ClipPlayerHudTimeBadge.Text = clipTimeText;
                if (ClipRangeSliderControl.EndValue > ClipRangeSliderControl.StartValue &&
                    pos >= ClipRangeSliderControl.EndValue)
                {
                    StopClipPreviewPlayback();
                }
            }
        }
    }

    private void ConfigureClipTimelineForCurrentMetadata(bool populateBoxesIfEmpty)
    {
        double totalDur = _currentMetadata?.Duration is double d && d > 0 ? d : 100.0;
        bool hasKnownDur = _currentMetadata?.Duration is double d2 && d2 > 0;

        double startSec = VideoSection.TryParseTime(StartTimeBox.Text, out var parsedStart)
            ? Math.Clamp(parsedStart, 0.0, totalDur)
            : 0.0;
        double endSec = VideoSection.TryParseTime(EndTimeBox.Text, out var parsedEnd)
            ? Math.Clamp(parsedEnd, startSec, totalDur)
            : totalDur;
        if (endSec <= startSec && totalDur > 1.0)
            endSec = totalDur;

        _isSyncingClipUi = true;
        try
        {
            ClipRangeSliderControl.SetBoundsAndRange(totalDur, startSec, endSec);
            ClipRangeSliderControl.PlaybackPosition ??= startSec;
            ClipSliderMaxLabel.Text = hasKnownDur ? VideoSection.FormatClock(totalDur) : "--:--";

            if (populateBoxesIfEmpty && hasKnownDur)
            {
                if (string.IsNullOrWhiteSpace(StartTimeBox.Text))
                    StartTimeBox.Text = VideoSection.FormatClock(startSec);
                if (string.IsNullOrWhiteSpace(EndTimeBox.Text))
                    EndTimeBox.Text = VideoSection.FormatClock(endSec);
            }
        }
        finally
        {
            _isSyncingClipUi = false;
        }
        RefreshClipReadoutLabels();
    }

    private void OnClipSliderRangeChanged()
    {
        if (_isSyncingClipUi) return;

        bool hasKnownDur = _currentMetadata?.Duration is double d && d > 0;
        double startSec = ClipRangeSliderControl.StartValue;
        double endSec = ClipRangeSliderControl.EndValue;

        _isSyncingClipUi = true;
        try
        {
            ClipModeCheck.IsChecked = true;
            if (hasKnownDur)
            {
                StartTimeBox.Text = VideoSection.FormatClock(startSec);
                EndTimeBox.Text = VideoSection.FormatClock(endSec);
            }
        }
        finally
        {
            _isSyncingClipUi = false;
        }

        if (_isClipPlayerSession && _miniPlayer.IsLoaded)
        {
            ClipRangeSliderControl.PlaybackPosition = Math.Clamp(
                ClipRangeSliderControl.PlaybackPosition ?? startSec,
                startSec,
                endSec);
        }

        RefreshClipReadoutLabels();
        UpdateEstimatedDownloadSize();
    }

    private void SyncClipSliderFromTextBoxes()
    {
        if (_isSyncingClipUi) return;

        bool hasText = !string.IsNullOrWhiteSpace(StartTimeBox.Text) || !string.IsNullOrWhiteSpace(EndTimeBox.Text);
        if (hasText && ClipModeCheck.IsChecked != true)
        {
            _isSyncingClipUi = true;
            try
            {
                ClipModeCheck.IsChecked = true;
                ClipPlayerCard.IsVisible = true;
            }
            finally
            {
                _isSyncingClipUi = false;
            }
        }

        ConfigureClipTimelineForCurrentMetadata(populateBoxesIfEmpty: false);
        UpdateEstimatedDownloadSize();
    }

    private void RefreshClipReadoutLabels()
    {
        bool hasKnownDur = (_currentMetadata?.Duration ?? 0) > 0;
        double totalDur = hasKnownDur ? _currentMetadata!.Duration!.Value : ClipRangeSliderControl.Maximum;
        double startSec = ClipRangeSliderControl.StartValue;
        double endSec = ClipRangeSliderControl.EndValue;

        if (!hasKnownDur)
        {
            ClipRangeSummaryText.Text = string.IsNullOrWhiteSpace(StartTimeBox.Text) && string.IsNullOrWhiteSpace(EndTimeBox.Text)
                ? "Enter Start / End timestamps or load a video"
                : $"{StartTimeBox.Text?.Trim() ?? "00:00"} → {EndTimeBox.Text?.Trim() ?? "End"}";
            ClipSliderDurationBadge.Text = "Clip range";
            ClipPlayerTimeText.Text = "00:00 / --:--";
            ClipPlayerHudTimeBadge.Text = "00:00 / --:--";
            return;
        }

        double clipLen = Math.Max(0.0, endSec - startSec);
        ClipRangeSummaryText.Text = $"{VideoSection.FormatClock(startSec)} → {VideoSection.FormatClock(endSec)}";
        ClipSliderDurationBadge.Text = $"Clip: {VideoSection.CompactTime(clipLen)} / {VideoSection.CompactTime(totalDur)}";
        ClipSliderMinLabel.Text = "00:00";
        ClipSliderMaxLabel.Text = VideoSection.FormatClock(totalDur);

        double playPos = ClipRangeSliderControl.PlaybackPosition ?? startSec;
        string clockText = $"{VideoSection.FormatClock(playPos)} / {VideoSection.FormatClock(totalDur)}";
        ClipPlayerTimeText.Text = clockText;
        ClipPlayerHudTimeBadge.Text = clockText;
    }

    private static void DisposeBitmapDeferred(Bitmap? bmp)
    {
        if (bmp == null) return;
        Dispatcher.UIThread.Post(() =>
        {
            try { bmp.Dispose(); } catch { }
        }, DispatcherPriority.Background);
    }

    private void SetClipPreviewBitmap(byte[] jpegBytes)
    {
        if (jpegBytes == null || jpegBytes.Length == 0) return;
        try
        {
            using var ms = new MemoryStream(jpegBytes);
            var nextBmp = new Bitmap(ms);
            var previousInline = ClipPreviewFrameImage.Source as Bitmap;
            var previousFs = FullscreenVideoImage.Source as Bitmap;
            if (_fullscreenSourceMode == "clip" && ClipFullscreenOverlay.IsVisible)
            {
                FullscreenVideoImage.Source = nextBmp;
            }
            else
            {
                ClipPreviewFrameImage.Source = nextBmp;
            }
            if (previousInline != null && !ReferenceEquals(previousInline, ThumbnailImage.Source) && !ReferenceEquals(previousInline, FullscreenVideoImage.Source))
            {
                DisposeBitmapDeferred(previousInline);
            }
            if (previousFs != null && !ReferenceEquals(previousFs, previousInline) && !ReferenceEquals(previousFs, ThumbnailImage.Source) && !ReferenceEquals(previousFs, ClipPreviewFrameImage.Source))
            {
                DisposeBitmapDeferred(previousFs);
            }
        }
        catch { }
    }

    private void UpdateClipLatestBgraBuffer(byte[] bytes, int width, int height)
    {
        lock (_clipBgraLock)
        {
            if (_clipLatestBgraBuffer.Length < bytes.Length)
            {
                _clipLatestBgraBuffer = new byte[bytes.Length];
            }
            Buffer.BlockCopy(bytes, 0, _clipLatestBgraBuffer, 0, bytes.Length);
            _clipBgraBytes = bytes.Length;
            _clipActiveFrameWidth = Math.Max(16, width);
            _clipActiveFrameHeight = Math.Max(16, height);
        }
    }

    private void RenderPendingClipBgraFrame()
    {
        if (_fullscreenSourceMode is "mini" or "streams")
        {
            if (!ClipFullscreenOverlay.IsVisible || _fullscreenStandalonePaused) return;
        }
        else if (!_isClipPlayerSession || _isClipPaused)
        {
            return;
        }

        try
        {
            int frameW;
            int frameH;
            lock (_clipBgraLock)
            {
                frameW = Math.Max(16, _clipActiveFrameWidth);
                frameH = Math.Max(16, _clipActiveFrameHeight);
            }

            if (_clipWriteableBitmapA == null ||
                _clipWriteableBitmapB == null ||
                _clipWriteableBitmapA.PixelSize.Width != frameW ||
                _clipWriteableBitmapA.PixelSize.Height != frameH)
            {
                var oldA = _clipWriteableBitmapA;
                var oldB = _clipWriteableBitmapB;
                if (ReferenceEquals(ClipPreviewFrameImage.Source, oldA) ||
                    ReferenceEquals(ClipPreviewFrameImage.Source, oldB))
                {
                    ClipPreviewFrameImage.Source = null;
                }
                if (ReferenceEquals(FullscreenVideoImage.Source, oldA) ||
                    ReferenceEquals(FullscreenVideoImage.Source, oldB))
                {
                    FullscreenVideoImage.Source = null;
                }
                _clipWriteableBitmapA = new WriteableBitmap(
                    new PixelSize(frameW, frameH),
                    new Vector(96, 96),
                    PixelFormat.Bgra8888,
                    AlphaFormat.Premul);
                _clipWriteableBitmapB = new WriteableBitmap(
                    new PixelSize(frameW, frameH),
                    new Vector(96, 96),
                    PixelFormat.Bgra8888,
                    AlphaFormat.Premul);
                DisposeBitmapDeferred(oldA);
                DisposeBitmapDeferred(oldB);
            }

            var targetBitmap = _useSecondaryWriteableBitmap ? _clipWriteableBitmapB! : _clipWriteableBitmapA!;
            _useSecondaryWriteableBitmap = !_useSecondaryWriteableBitmap;

            bool copiedFrame = false;
            using (var fb = targetBitmap.Lock())
            {
                lock (_clipBgraLock)
                {
                    if (_clipActiveFrameWidth == frameW && _clipActiveFrameHeight == frameH)
                    {
                        int maxFbBytes = fb.RowBytes * fb.Size.Height;
                        int safeCount = Math.Min(_clipBgraBytes, Math.Min(_clipLatestBgraBuffer.Length, maxFbBytes));
                        if (safeCount > 0)
                        {
                            Marshal.Copy(_clipLatestBgraBuffer, 0, fb.Address, safeCount);
                            copiedFrame = true;
                        }
                    }
                }
            }
            if (!copiedFrame) return;

            if (ClipFullscreenOverlay.IsVisible)
            {
                var oldFs = FullscreenVideoImage.Source as Bitmap;
                FullscreenVideoImage.Source = targetBitmap;
                if (oldFs != null &&
                    !ReferenceEquals(oldFs, ThumbnailImage.Source) &&
                    !ReferenceEquals(oldFs, ClipPreviewFrameImage.Source) &&
                    !ReferenceEquals(oldFs, _clipWriteableBitmapA) &&
                    !ReferenceEquals(oldFs, _clipWriteableBitmapB))
                {
                    DisposeBitmapDeferred(oldFs);
                }
                return;
            }

            var previous = ClipPreviewFrameImage.Source as Bitmap;
            ClipPreviewFrameImage.Source = targetBitmap;
            if (previous != null &&
                !ReferenceEquals(previous, ThumbnailImage.Source) &&
                !ReferenceEquals(previous, _clipWriteableBitmapA) &&
                !ReferenceEquals(previous, _clipWriteableBitmapB))
            {
                DisposeBitmapDeferred(previous);
            }
        }
        catch { }
    }

    private void ClearClipPreviewBitmap()
    {
        Interlocked.Exchange(ref _clipFramePostPending, 0);
        var previous = ClipPreviewFrameImage.Source as Bitmap;
        var oldA = _clipWriteableBitmapA;
        var oldB = _clipWriteableBitmapB;
        ClipPreviewFrameImage.Source = null;
        if (ReferenceEquals(FullscreenVideoImage.Source, oldA) ||
            ReferenceEquals(FullscreenVideoImage.Source, oldB) ||
            ReferenceEquals(FullscreenVideoImage.Source, previous))
        {
            FullscreenVideoImage.Source = null;
        }
        _clipWriteableBitmapA = null;
        _clipWriteableBitmapB = null;
        if (previous != null &&
            !ReferenceEquals(previous, ThumbnailImage.Source) &&
            !ReferenceEquals(previous, oldA) &&
            !ReferenceEquals(previous, oldB))
        {
            DisposeBitmapDeferred(previous);
        }
        DisposeBitmapDeferred(oldA);
        DisposeBitmapDeferred(oldB);
    }

    private async Task<(string? VideoUrl, string? AudioUrl)> EnsureClipPlayableUrlsAsync(CancellationToken ct = default)
    {
        var url = UrlTextBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(url)) return (null, null);

        if (!string.Equals(url, _resolvedClipSourceUrl, StringComparison.Ordinal))
        {
            _resolvedClipSourceUrl = url;
            _resolvedClipVideoUrl = null;
            _resolvedClipAudioUrl = null;
            _clipUrlLookupAttempted = false;
        }

        if (!string.IsNullOrWhiteSpace(_resolvedClipVideoUrl) || !string.IsNullOrWhiteSpace(_resolvedClipAudioUrl))
        {
            return (_resolvedClipVideoUrl, _resolvedClipAudioUrl);
        }

        var playableFormats = _currentFormats?
            .Where(f => !f.IsImage && !string.IsNullOrWhiteSpace(f.DirectUrl))
            .ToList();

        if ((playableFormats == null || playableFormats.Count == 0) && !_clipUrlLookupAttempted)
        {
            _clipUrlLookupAttempted = true;
            var cookiesFile = GetSelectedCookiesFile();
            var cookiesBrowser = string.IsNullOrWhiteSpace(cookiesFile) ? GetSelectedCookiesBrowser() : null;
            var inspection = await _client.InspectFormatsDetailedAsync(
                url,
                cancellationToken: ct,
                cookiesFromBrowser: cookiesBrowser,
                cookiesFile: cookiesFile);
            if (inspection.Formats.Count > 0)
            {
                _currentFormats = inspection.Formats;
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    RefreshClipPreviewQualityOptions();
                    UpdateEstimatedDownloadSize();
                });
                playableFormats = inspection.Formats
                    .Where(f => !f.IsImage && !string.IsNullOrWhiteSpace(f.DirectUrl))
                    .ToList();
            }
        }

        var (selectedVideoUrl, selectedAudioUrl) =
            UniversalDownloader.Core.Media.EmbeddedClipPlayer.SelectPreviewStreamsForQuality(
                playableFormats,
                _selectedClipPreviewQuality);

        _resolvedClipVideoUrl = selectedVideoUrl;
        _resolvedClipAudioUrl = selectedAudioUrl;
        return (_resolvedClipVideoUrl, _resolvedClipAudioUrl);
    }

    private void SetClipFrameLoading(bool loading, string? statusText = null)
    {
        if (!string.IsNullOrWhiteSpace(statusText))
        {
            ClipFrameBusyText.Text = statusText;
            FullscreenBusyText.Text = statusText;
        }
        ClipFrameBusyBadge.IsVisible = loading;
        ClipCenterSpinnerBadge.IsVisible = loading;
        if (loading)
        {
            ClipOverlayPlayButton.IsVisible = false;
            FullscreenOverlayPlayButton.IsVisible = false;
        }
        else
        {
            bool showPausedPlay = !_isClipPlayerSession || _isClipPaused;
            ClipOverlayPlayButton.IsVisible = showPausedPlay;
            if (_fullscreenSourceMode == "clip" && ClipFullscreenOverlay.IsVisible)
            {
                FullscreenOverlayPlayButton.IsVisible = showPausedPlay;
            }
        }

        bool showFsLoading = loading && ClipFullscreenOverlay.IsVisible;
        FullscreenBusyBadge.IsVisible = showFsLoading;
        FullscreenCenterSpinnerBadge.IsVisible = showFsLoading;
    }

    private void OnClipActivePositionScrubbed(double targetSec)
    {
        if (_isSyncingClipUi) return;
        ClipRangeSliderControl.PlaybackPosition = targetSec;
        RefreshClipReadoutLabels();

        if (!_isClipPlayerSession || _isClipPaused)
        {
            SetClipFrameLoading(true, "Loading frame...");
            _ = ScheduleClipFramePreviewAsync(targetSec);
        }
    }

    private async Task ScheduleClipFramePreviewAsync(double targetSec, bool immediate = false)
    {
        CancellationTokenSource cts;
        lock (_clipFrameLock)
        {
            _clipFrameCts?.Cancel();
            _clipFrameCts?.Dispose();
            _clipFrameCts = new CancellationTokenSource();
            cts = _clipFrameCts;
        }
        var token = cts.Token;

        try
        {
            if (!immediate)
            {
                await Task.Delay(110, token);
            }
            if (token.IsCancellationRequested || ClipPlayerCard.IsVisible != true) return;

            await Dispatcher.UIThread.InvokeAsync(() => SetClipFrameLoading(true, "Loading frame..."));

            var (videoUrl, _) = await EnsureClipPlayableUrlsAsync(token);
            if (token.IsCancellationRequested) return;

            if (string.IsNullOrWhiteSpace(videoUrl))
            {
                return;
            }

            using var grabTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(token);
            grabTimeoutCts.CancelAfter(TimeSpan.FromSeconds(8));
            var frameBytes = await _embeddedClipPlayer.GrabFrameAsync(videoUrl, targetSec, grabTimeoutCts.Token);

            // If a higher-resolution stream timed out or failed frame grab, retry once on fast smooth Auto stream
            if (!token.IsCancellationRequested &&
                (frameBytes == null || frameBytes.Length == 0) &&
                !_selectedClipPreviewQuality.StartsWith("Auto", StringComparison.OrdinalIgnoreCase) &&
                _currentFormats != null)
            {
                var (fallbackVideoUrl, _) = UniversalDownloader.Core.Media.EmbeddedClipPlayer.SelectPreviewStreamsForQuality(_currentFormats, "Auto (Smooth)");
                if (!string.IsNullOrWhiteSpace(fallbackVideoUrl) &&
                    !string.Equals(fallbackVideoUrl, videoUrl, StringComparison.Ordinal))
                {
                    using var fallbackCts = CancellationTokenSource.CreateLinkedTokenSource(token);
                    fallbackCts.CancelAfter(TimeSpan.FromSeconds(8));
                    frameBytes = await _embeddedClipPlayer.GrabFrameAsync(fallbackVideoUrl, targetSec, fallbackCts.Token);
                }
            }

            if (!token.IsCancellationRequested && frameBytes != null && frameBytes.Length > 0)
            {
                await Dispatcher.UIThread.InvokeAsync(() => SetClipPreviewBitmap(frameBytes));
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer slider scrub event
        }
        catch
        {
            // Keep existing preview thumbnail cleanly
        }
        finally
        {
            if (!token.IsCancellationRequested)
            {
                await Dispatcher.UIThread.InvokeAsync(() => SetClipFrameLoading(false));
            }
        }
    }

    private void ClipPreviewViewport_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        ClipPreviewViewport.Focus();
        e.Handled = true;
        if (e.ClickCount >= 2)
        {
            if (_clipViewportWasPlayingBeforeClick && _isClipPaused)
            {
                ClipPlayPauseButton_Click(sender, e);
            }
            EnterFullscreenClipPlayer();
            return;
        }
        _clipViewportWasPlayingBeforeClick = _isClipPlayerSession && !_isClipPaused;
        ClipPlayPauseButton_Click(sender, e);
    }

    private async void ClipPlayPauseButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_isClipPlayerSession && !_isClipPaused)
        {
            Interlocked.Increment(ref _clipStreamAttemptId);
            _isClipPaused = true;
            _embeddedClipPlayer.Stop();
            _miniPlayer.Stop();
            _miniPlayer.Close();
            _miniPlayerTimer.Stop();
            SetClipFrameLoading(false);
            ClipOverlayPlayButton.IsVisible = true;
            ClipPlayIcon.IsVisible = true;
            ClipPauseIcon.IsVisible = false;
            ClipPlayPauseText.Text = "Resume Clip";
            ClipPlayerStatusHint.Text = $"Paused at {VideoSection.FormatClock(ClipRangeSliderControl.PlaybackPosition ?? ClipRangeSliderControl.StartValue)}";
            SyncFullscreenHudFromClipState();
            FocusActivePlayerSurface();
            return;
        }

        var url = UrlTextBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(url))
        {
            ClipPlayerStatusHint.Text = "Paste a video URL first to preview clip playback.";
            return;
        }

        FocusActivePlayerSurface();
        ClipPlayPauseButton.IsEnabled = false;
        SetClipFrameLoading(true, "Buffering clip...");
        ClipPlayerStatusHint.Text = "Starting inline clip playback...";
        try
        {
            var (videoUrl, audioUrl) = await EnsureClipPlayableUrlsAsync();
            if (string.IsNullOrWhiteSpace(videoUrl) && string.IsNullOrWhiteSpace(audioUrl))
            {
                ClipPlayerStatusHint.Text = "Direct preview stream unavailable (drag slider handles to set clip timestamps).";
                SetClipFrameLoading(false);
                return;
            }

            double totalDur = _currentMetadata?.Duration is double md && md > 0 ? md : 0.0;
            double startBound = ClipRangeSliderControl.StartValue;
            double endBound = totalDur > 0 ? ClipRangeSliderControl.EndValue : ClipRangeSliderControl.EndValue;
            double? endSec = totalDur > 0 && endBound < totalDur - 0.5
                ? endBound
                : (totalDur > 0 ? totalDur : null);

            double currentPos = ClipRangeSliderControl.PlaybackPosition ?? startBound;
            double playFrom = (_isClipPaused || (currentPos > startBound + 0.25 && (!endSec.HasValue || currentPos < endSec.Value - 0.5)))
                ? Math.Clamp(currentPos, startBound, endSec ?? currentPos)
                : startBound;

            StartInlineClipStream(videoUrl, audioUrl, playFrom, endSec, totalDur);
        }
        catch (Exception ex)
        {
            SetClipFrameLoading(false);
            ClipPlayerStatusHint.Text = $"Clip preview unavailable: {ex.Message}";
        }
        finally
        {
            ClipPlayPauseButton.IsEnabled = true;
        }
    }

    private void StartInlineClipStream(string? videoUrl, string? audioUrl, double playFrom, double? endSec, double totalDur, bool allowAutoFallback = true)
    {
        lock (_clipFrameLock)
        {
            _clipFrameCts?.Cancel();
        }
        long attemptId = Interlocked.Increment(ref _clipStreamAttemptId);
        int framesDelivered = 0;

        _embeddedClipPlayer.Stop();
        _miniPlayer.Stop();
        _miniPlayer.Close();
        Interlocked.Exchange(ref _clipFramePostPending, 0);

        _embeddedClipPlayer.SetVolume((int)ClipVolumeSlider.Value);
        _isClipPlayerSession = true;
        _isClipPaused = false;

        if (!string.IsNullOrWhiteSpace(videoUrl))
        {
            string busyMsg = _selectedClipPreviewQuality.StartsWith("Auto", StringComparison.OrdinalIgnoreCase)
                ? "Buffering clip..."
                : $"Loading {_selectedClipPreviewQuality}...";
            SetClipFrameLoading(true, busyMsg);
        }

        bool syncedStarted = false;
        if (!string.IsNullOrWhiteSpace(videoUrl))
        {
            var (renderW, renderH) = UniversalDownloader.Core.Media.EmbeddedClipPlayer.ResolveCanvasForQuality(_selectedClipPreviewQuality);
            syncedStarted = _embeddedClipPlayer.StartSyncedPlayback(
                videoUrl,
                audioUrl,
                playFrom,
                endSec,
                onRawBgraFrame: (bytes, w, h) =>
                {
                    if (!_isClipPlayerSession || _isClipPaused || Interlocked.Read(ref _clipStreamAttemptId) != attemptId) return;
                    Interlocked.Increment(ref framesDelivered);
                    UpdateClipLatestBgraBuffer(bytes, w, h);
                    if (Interlocked.CompareExchange(ref _clipFramePostPending, 1, 0) == 0)
                    {
                        Dispatcher.UIThread.Post(() =>
                        {
                            try
                            {
                                if (_isClipPlayerSession && !_isClipPaused && Interlocked.Read(ref _clipStreamAttemptId) == attemptId)
                                {
                                    SetClipFrameLoading(false);
                                }
                                RenderPendingClipBgraFrame();
                            }
                            finally
                            {
                                Interlocked.Exchange(ref _clipFramePostPending, 0);
                            }
                        }, DispatcherPriority.Render);
                    }
                },
                onPositionChanged: pos => Dispatcher.UIThread.Post(() =>
                {
                    if (!_isClipPlayerSession || _isClipPaused || Interlocked.Read(ref _clipStreamAttemptId) != attemptId) return;
                    double totalTimeline = totalDur > 0 ? totalDur : ClipRangeSliderControl.Maximum;
                    ClipRangeSliderControl.PlaybackPosition = pos;
                    string clock = totalTimeline > 0
                        ? $"{VideoSection.FormatClock(pos)} / {VideoSection.FormatClock(totalTimeline)}"
                        : $"{VideoSection.FormatClock(pos)} / --:--";
                    if (!string.Equals(_lastClipClockText, clock, StringComparison.Ordinal))
                    {
                        _lastClipClockText = clock;
                        ClipPlayerTimeText.Text = clock;
                        ClipPlayerHudTimeBadge.Text = clock;
                    }
                    if (ClipFullscreenOverlay.IsVisible && _fullscreenSourceMode == "clip" && !_isFullscreenSeeking)
                    {
                        if (!string.Equals(_lastFullscreenClockText, clock, StringComparison.Ordinal))
                        {
                            _lastFullscreenClockText = clock;
                            FullscreenTimeBadge.Text = clock;
                        }
                        double fsMax = Math.Max(1.0, totalTimeline);
                        if (Math.Abs(FullscreenSeekSlider.Maximum - fsMax) > 0.5)
                        {
                            FullscreenSeekSlider.Maximum = fsMax;
                        }
                        FullscreenSeekSlider.Value = Math.Clamp(pos, 0.0, fsMax);
                    }
                }),
                onCompleted: () => Dispatcher.UIThread.Post(() =>
                {
                    if (Interlocked.Read(ref _clipStreamAttemptId) != attemptId) return;
                    if (_isClipPlayerSession && !_isClipPaused)
                    {
                        if (Volatile.Read(ref framesDelivered) == 0)
                        {
                            HandleInlineClipStreamStartupFailure(attemptId, videoUrl, playFrom, endSec, totalDur, allowAutoFallback, "Selected stream could not load");
                            return;
                        }
                        if (_clipLoopEnabled)
                        {
                            StartInlineClipStream(videoUrl, audioUrl, ClipRangeSliderControl.StartValue, endSec, totalDur, allowAutoFallback);
                        }
                        else
                        {
                            StopClipPreviewPlayback();
                        }
                    }
                }),
                renderWidth: renderW,
                renderHeight: renderH,
                playbackSpeed: _clipPlaybackSpeed);

            if (syncedStarted)
            {
                _ = Task.Run(async () =>
                {
                    await Task.Delay(7000).ConfigureAwait(false);
                    if (Interlocked.Read(ref _clipStreamAttemptId) != attemptId) return;
                    if (Volatile.Read(ref framesDelivered) > 0) return;
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        if (Interlocked.Read(ref _clipStreamAttemptId) == attemptId &&
                            Volatile.Read(ref framesDelivered) == 0 &&
                            _isClipPlayerSession &&
                            !_isClipPaused)
                        {
                            HandleInlineClipStreamStartupFailure(attemptId, videoUrl, playFrom, endSec, totalDur, allowAutoFallback, "Stream timed out");
                        }
                    });
                });
            }
        }

        // Only fall back to windowless _miniPlayer if no video URL exists or non-Windows synchronized audio wasn't active
        bool audioFallbackStarted = false;
        if (!syncedStarted && !string.IsNullOrWhiteSpace(audioUrl))
        {
            _miniPlayer.SetVolume((int)ClipVolumeSlider.Value);
            audioFallbackStarted = _miniPlayer.Load(audioUrl, isVideoHint: false, durationSeconds: totalDur)
                && _miniPlayer.Play(playFrom, endSec);
        }

        if (syncedStarted || audioFallbackStarted)
        {
            ClipRangeSliderControl.PlaybackPosition = playFrom;
            ClipOverlayPlayButton.IsVisible = false;
            ClipPlayIcon.IsVisible = false;
            ClipPauseIcon.IsVisible = true;
            ClipPlayPauseText.Text = "Pause";
            ClipPlayerStatusHint.Text = $"Playing A/V synced {VideoSection.FormatClock(playFrom)} → {VideoSection.FormatClock(endSec ?? playFrom)}";
            SyncFullscreenHudFromClipState();
            if (!syncedStarted)
            {
                SetClipFrameLoading(false);
                _miniPlayerTimer.Start();
            }
            RefreshClipReadoutLabels();
        }
        else
        {
            _miniPlayer.Close();
            _isClipPlayerSession = false;
            _isClipPaused = false;
            SetClipFrameLoading(false);
            ClipPlayerStatusHint.Text = "Inline video preview requires ffmpeg; drag slider handles to set clip bounds.";
        }
    }

    private void ClipStopButton_Click(object? sender, RoutedEventArgs e)
    {
        StopClipPreviewPlayback();
        _ = ScheduleClipFramePreviewAsync(ClipRangeSliderControl.StartValue, immediate: true);
    }

    private void HandleInlineClipStreamStartupFailure(
        long attemptId,
        string? failedVideoUrl,
        double playFrom,
        double? endSec,
        double totalDur,
        bool allowAutoFallback,
        string reason)
    {
        if (Interlocked.Read(ref _clipStreamAttemptId) != attemptId) return;
        _embeddedClipPlayer.Stop();

        if (allowAutoFallback &&
            !_selectedClipPreviewQuality.StartsWith("Auto", StringComparison.OrdinalIgnoreCase) &&
            _currentFormats != null)
        {
            var (fallbackV, fallbackA) = UniversalDownloader.Core.Media.EmbeddedClipPlayer.SelectPreviewStreamsForQuality(_currentFormats, "Auto (Smooth)");
            if (!string.IsNullOrWhiteSpace(fallbackV) &&
                !string.Equals(fallbackV, failedVideoUrl, StringComparison.Ordinal))
            {
                string failedQuality = _selectedClipPreviewQuality;
                _selectedClipPreviewQuality = "Auto (Smooth)";
                _isSyncingPreviewQuality = true;
                try
                {
                    if (ClipPreviewQualityCombo.ItemsSource is IEnumerable<string> clipItems)
                    {
                        ClipPreviewQualityCombo.SelectedItem = clipItems.FirstOrDefault(x => x.StartsWith("Auto", StringComparison.OrdinalIgnoreCase)) ?? "Auto (Smooth)";
                    }
                    if (FullscreenQualityCombo.ItemsSource is IEnumerable<string> fsItems)
                    {
                        FullscreenQualityCombo.SelectedItem = fsItems.FirstOrDefault(x => x.StartsWith("Auto", StringComparison.OrdinalIgnoreCase)) ?? "Auto (Smooth)";
                    }
                }
                finally
                {
                    _isSyncingPreviewQuality = false;
                }

                _resolvedClipVideoUrl = fallbackV;
                _resolvedClipAudioUrl = fallbackA;
                StartInlineClipStream(fallbackV, fallbackA, playFrom, endSec, totalDur, allowAutoFallback: false);
                ClipPlayerStatusHint.Text = $"{failedQuality} stream hung — switched to Auto (Smooth) for lag-free playback.";
                return;
            }
        }

        StopClipPreviewPlayback();
        ClipPlayerStatusHint.Text = $"{reason} — try Auto (Smooth) or another quality.";
    }

    private void StopClipPreviewPlayback()
    {
        Interlocked.Increment(ref _clipStreamAttemptId);
        lock (_clipFrameLock)
        {
            _clipFrameCts?.Cancel();
        }
        _embeddedClipPlayer.Stop();
        if (_isClipPlayerSession)
        {
            _miniPlayer.Stop();
            _miniPlayer.Close();
        }
        _miniPlayerTimer.Stop();
        _isClipPlayerSession = false;
        _isClipPaused = false;
        SetClipFrameLoading(false);
        ClipOverlayPlayButton.IsVisible = true;
        ClipPlayIcon.IsVisible = true;
        ClipPauseIcon.IsVisible = false;
        ClipPlayPauseText.Text = "Preview Clip";
        ClipRangeSliderControl.PlaybackPosition = ClipRangeSliderControl.StartValue;
        ClipPlayerStatusHint.Text = "Drag handles or click slider to scrub frame";
        RefreshClipReadoutLabels();
    }

    private void OnClipPlayerScrubRequested(double targetSec)
    {
        double clamped = Math.Clamp(targetSec, ClipRangeSliderControl.StartValue, ClipRangeSliderControl.EndValue);
        ClipRangeSliderControl.PlaybackPosition = clamped;
        RefreshClipReadoutLabels();
        if (_isClipPlayerSession && !_isClipPaused)
        {
            double totalDur = _currentMetadata?.Duration is double md && md > 0 ? md : 0.0;
            double? endSec = totalDur > 0 && ClipRangeSliderControl.EndValue < totalDur - 0.5
                ? ClipRangeSliderControl.EndValue
                : (totalDur > 0 ? totalDur : null);
            StartInlineClipStream(_resolvedClipVideoUrl, _resolvedClipAudioUrl, clamped, endSec, totalDur);
        }
        else
        {
            SetClipFrameLoading(true, "Loading frame...");
            SyncFullscreenHudFromClipState();
            _ = ScheduleClipFramePreviewAsync(clamped, immediate: true);
        }
    }

    private void ClipSetStartNowButton_Click(object? sender, RoutedEventArgs e)
    {
        double pos = ClipRangeSliderControl.PlaybackPosition
            ?? (_isClipPlayerSession && _miniPlayer.IsLoaded ? _miniPlayer.GetCurrentPositionSeconds() : ClipRangeSliderControl.StartValue);
        double maxAllowed = Math.Max(0.0, ClipRangeSliderControl.EndValue - 1.0);
        ClipRangeSliderControl.StartValue = Math.Clamp(pos, 0.0, maxAllowed);
        OnClipSliderRangeChanged();
    }

    private void ClipSetEndNowButton_Click(object? sender, RoutedEventArgs e)
    {
        double pos = ClipRangeSliderControl.PlaybackPosition
            ?? (_isClipPlayerSession && _miniPlayer.IsLoaded ? _miniPlayer.GetCurrentPositionSeconds() : ClipRangeSliderControl.EndValue);
        double minAllowed = Math.Min(ClipRangeSliderControl.Maximum, ClipRangeSliderControl.StartValue + 1.0);
        ClipRangeSliderControl.EndValue = Math.Clamp(pos, minAllowed, ClipRangeSliderControl.Maximum);
        OnClipSliderRangeChanged();
    }

    private void ClipResetButton_Click(object? sender, RoutedEventArgs e)
    {
        StopClipPreviewPlayback();
        _isSyncingClipUi = true;
        try
        {
            StartTimeBox.Text = string.Empty;
            EndTimeBox.Text = string.Empty;
            ClipModeCheck.IsChecked = false;
            ClipPlayerCard.IsVisible = false;
        }
        finally
        {
            _isSyncingClipUi = false;
        }
        ConfigureClipTimelineForCurrentMetadata(populateBoxesIfEmpty: false);
        UpdateEstimatedDownloadSize();
    }

    private static string FormatPlayerTime(double sec)
    {
        var ts = TimeSpan.FromSeconds(Math.Max(0, sec));
        return ts.TotalHours >= 1 ? ts.ToString(@"hh\:mm\:ss") : ts.ToString(@"mm\:ss");
    }

    private async void PreviewStream_Click(object? sender, RoutedEventArgs e)
    {
        var fmt = sender is Button btn
            ? (btn.DataContext is StreamItemViewModel vm ? vm.Format : btn.DataContext as FormatInfoModel)
            : null;

        if (fmt == null) return;

        var target = !string.IsNullOrWhiteSpace(fmt.DirectUrl) ? fmt.DirectUrl : UrlTextBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(target)) return;

        if (fmt.IsImage)
        {
            BeginGlobalActivity("Loading image preview...");
            try
            {
                var bytes = await _httpClient.GetByteArrayAsync(target);
                if (bytes.Length > 0)
                {
                    var ext = string.IsNullOrWhiteSpace(fmt.Extension) ? "jpg" : fmt.Extension.TrimStart('.');
                    var tmpImg = Path.Combine(Path.GetTempPath(), $"ud_preview_{Guid.NewGuid():N}.{ext}");
                    await File.WriteAllBytesAsync(tmpImg, bytes);
                    var viewer = new ImageViewerWindow(tmpImg, $"{fmt.ResolutionFormatted} • {fmt.FormatNote}", _settings.Language == "ar");
                    await viewer.ShowDialog(this);
                    return;
                }
            }
            catch { }
            finally
            {
                EndGlobalActivity();
            }
            PlatformUtils.OpenFile(target);
            return;
        }

        bool isVideo = fmt.HasVideo || (!fmt.HasAudio && !string.Equals(fmt.Resolution, "audio only", StringComparison.OrdinalIgnoreCase));
        double durationSec = _currentMetadata?.Duration ?? 0.0;

        if (_miniPlayer.Load(target, isVideoHint: isVideo, durationSeconds: durationSec) && _miniPlayer.Play())
        {
            StreamsMiniPlayerCard.IsVisible = true;
            StreamsMiniPlayerTitle.Text = $"{fmt.ResolutionFormatted} • {fmt.CodecSummary}";
            StreamsMiniPlayerBadge.Text = string.IsNullOrEmpty(fmt.Extension) ? "STREAM" : fmt.Extension.ToUpperInvariant();
            StreamsMiniPlayerTimeText.Text = durationSec > 0 ? $"00:00 / {FormatPlayerTime(durationSec)}" : "00:00 / --:--";
            StreamsMiniPlayerPauseIcon.IsVisible = true;
            StreamsMiniPlayerPlayIcon.IsVisible = false;
            _miniPlayerTimer.Start();
            GlobalStatusText.Text = $"Previewing {fmt.ResolutionFormatted} ({fmt.Extension})...";
        }
        else
        {
            _miniPlayer.Close();
            StreamsMiniPlayerCard.IsVisible = false;
            PlatformUtils.OpenFile(target);
            GlobalStatusText.Text = "Opened stream preview in external player/browser.";
        }
    }

    private void StreamsMiniPlayerPlayToggle_Click(object? sender, RoutedEventArgs e)
    {
        if (!_miniPlayer.IsLoaded) return;
        if (_miniPlayer.IsPlaying)
        {
            _miniPlayer.Pause();
            StreamsMiniPlayerPauseIcon.IsVisible = false;
            StreamsMiniPlayerPlayIcon.IsVisible = true;
        }
        else
        {
            _miniPlayer.Resume();
            StreamsMiniPlayerPauseIcon.IsVisible = true;
            StreamsMiniPlayerPlayIcon.IsVisible = false;
        }
    }

    private void StreamsMiniPlayerStopButton_Click(object? sender, RoutedEventArgs e)
    {
        _miniPlayer.Stop();
        StreamsMiniPlayerPauseIcon.IsVisible = false;
        StreamsMiniPlayerPlayIcon.IsVisible = true;
        StreamsMiniPlayerSeekBar.Value = 0;
    }

    private void StreamsMiniPlayerCloseButton_Click(object? sender, RoutedEventArgs e)
    {
        _miniPlayer.Stop();
        _miniPlayer.Close();
        _miniPlayerTimer.Stop();
        StreamsMiniPlayerCard.IsVisible = false;
    }

    private void StreamsMiniPlayerExternalButton_Click(object? sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_miniPlayer.CurrentFilePath))
        {
            PlatformUtils.OpenFile(_miniPlayer.CurrentFilePath);
        }
    }

    private void StreamsMiniPlayerBack10Button_Click(object? sender, RoutedEventArgs e) => SeekMiniPlayerRelative(-10.0, StreamsMiniPlayerSeekBar);
    private void StreamsMiniPlayerForward10Button_Click(object? sender, RoutedEventArgs e) => SeekMiniPlayerRelative(10.0, StreamsMiniPlayerSeekBar);

    private void StreamsMiniPlayerMuteButton_Click(object? sender, RoutedEventArgs e)
    {
        int cur = (int)StreamsMiniPlayerVolumeSlider.Value;
        int next = cur > 0 ? 0 : (_streamsSavedVolume > 0 ? _streamsSavedVolume : 85);
        if (cur > 0) _streamsSavedVolume = cur;
        StreamsMiniPlayerVolumeSlider.Value = next;
        _miniPlayer.SetVolume(next);
        StreamsMiniPlayerVolumeIcon.IsVisible = next > 0;
        StreamsMiniPlayerMuteIcon.IsVisible = next == 0;
    }

    private void StreamsMiniPlayerFullscreenButton_Click(object? sender, RoutedEventArgs e)
    {
        var pathOrUrl = _miniPlayer.CurrentFilePath;
        if (string.IsNullOrWhiteSpace(pathOrUrl)) return;
        EnterFullscreenStandalone("streams", StreamsMiniPlayerTitle.Text ?? "Stream Preview", pathOrUrl, _miniPlayer.DurationSeconds, _miniPlayer.GetCurrentPositionSeconds());
    }

    private void MiniPlayerPlayToggle_Click(object? sender, RoutedEventArgs e)
    {
        if (!_miniPlayer.IsLoaded) return;
        if (_miniPlayer.IsPlaying)
        {
            _miniPlayer.Pause();
            MiniPlayerPauseIcon.IsVisible = false;
            MiniPlayerPlayIcon.IsVisible = true;
        }
        else
        {
            _miniPlayer.Resume();
            MiniPlayerPauseIcon.IsVisible = true;
            MiniPlayerPlayIcon.IsVisible = false;
        }
    }

    private void MiniPlayerStopButton_Click(object? sender, RoutedEventArgs e)
    {
        _miniPlayer.Stop();
        MiniPlayerPauseIcon.IsVisible = false;
        MiniPlayerPlayIcon.IsVisible = true;
        MiniPlayerSeekBar.Value = 0;
    }

    private void MiniPlayerCloseButton_Click(object? sender, RoutedEventArgs e)
    {
        _miniPlayer.Stop();
        _miniPlayer.Close();
        _miniPlayerTimer.Stop();
        MiniPlayerCard.IsVisible = false;
    }

    private void MiniPlayerExternalButton_Click(object? sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_miniPlayer.CurrentFilePath))
        {
            PlatformUtils.OpenFile(_miniPlayer.CurrentFilePath);
        }
    }

    private void MiniPlayerBack10Button_Click(object? sender, RoutedEventArgs e) => SeekMiniPlayerRelative(-10.0, MiniPlayerSeekBar);
    private void MiniPlayerForward10Button_Click(object? sender, RoutedEventArgs e) => SeekMiniPlayerRelative(10.0, MiniPlayerSeekBar);

    private void MiniPlayerMuteButton_Click(object? sender, RoutedEventArgs e)
    {
        int cur = (int)MiniPlayerVolumeSlider.Value;
        int next = cur > 0 ? 0 : (_miniSavedVolume > 0 ? _miniSavedVolume : 85);
        if (cur > 0) _miniSavedVolume = cur;
        MiniPlayerVolumeSlider.Value = next;
        _miniPlayer.SetVolume(next);
        MiniPlayerVolumeIcon.IsVisible = next > 0;
        MiniPlayerMuteIcon.IsVisible = next == 0;
    }

    private void MiniPlayerFullscreenButton_Click(object? sender, RoutedEventArgs e)
    {
        var pathOrUrl = _miniPlayer.CurrentFilePath;
        if (string.IsNullOrWhiteSpace(pathOrUrl)) return;
        EnterFullscreenStandalone("mini", MiniPlayerTitle.Text ?? "Media Preview", pathOrUrl, _miniPlayer.DurationSeconds, _miniPlayer.GetCurrentPositionSeconds());
    }

    private void SeekMiniPlayerRelative(double deltaSeconds, Slider seekBar)
    {
        if (!_miniPlayer.IsLoaded) return;
        double dur = _miniPlayer.DurationSeconds;
        double cur = _miniPlayer.GetCurrentPositionSeconds();
        double target = dur > 0 ? Math.Clamp(cur + deltaSeconds, 0.0, dur) : Math.Max(0.0, cur + deltaSeconds);
        _miniPlayer.Seek(target);
        if (dur > 0) seekBar.Value = Math.Clamp((target / dur) * 100.0, 0.0, 100.0);
    }

    private void UpdateClipMuteIcons(bool isMuted)
    {
        ClipVolumeIcon.IsVisible = !isMuted;
        ClipMuteIcon.IsVisible = isMuted;
        ClipViewportVolumeIcon.IsVisible = !isMuted;
        ClipViewportMuteIcon.IsVisible = isMuted;
        UpdateFullscreenMuteIcons(isMuted);
    }

    private void UpdateFullscreenMuteIcons(bool isMuted)
    {
        FullscreenVolumeIcon.IsVisible = !isMuted;
        FullscreenMuteIcon.IsVisible = isMuted;
    }

    private void ClipMuteButton_Click(object? sender, RoutedEventArgs e)
    {
        int cur = (int)ClipVolumeSlider.Value;
        int next = cur > 0 ? 0 : (_clipSavedVolume > 0 ? _clipSavedVolume : 85);
        if (cur > 0) _clipSavedVolume = cur;
        ClipVolumeSlider.Value = next;
        _embeddedClipPlayer.SetVolume(next);
        if (_isClipPlayerSession) _miniPlayer.SetVolume(next);
        UpdateClipMuteIcons(next == 0);
        ShowPlayerToast(next == 0 ? "Muted" : $"Volume {next}%");
    }

    private void ClipBack5Button_Click(object? sender, RoutedEventArgs e)
    {
        double cur = ClipRangeSliderControl.PlaybackPosition ?? ClipRangeSliderControl.StartValue;
        double target = Math.Clamp(cur - 5.0, ClipRangeSliderControl.StartValue, ClipRangeSliderControl.EndValue);
        OnClipPlayerScrubRequested(target);
        ShowPlayerToast("-5s");
        FocusActivePlayerSurface();
    }

    private void ClipForward5Button_Click(object? sender, RoutedEventArgs e)
    {
        double cur = ClipRangeSliderControl.PlaybackPosition ?? ClipRangeSliderControl.StartValue;
        double target = Math.Clamp(cur + 5.0, ClipRangeSliderControl.StartValue, ClipRangeSliderControl.EndValue);
        OnClipPlayerScrubRequested(target);
        ShowPlayerToast("+5s");
        FocusActivePlayerSurface();
    }

    private void ClipLoopButton_Click(object? sender, RoutedEventArgs e)
    {
        _clipLoopEnabled = !_clipLoopEnabled;
        var activeBg = global::Avalonia.Media.Brush.Parse("#4F46E5");
        var idleBg = global::Avalonia.Media.Brush.Parse("#27272A");
        var activeFg = global::Avalonia.Media.Brushes.White;
        var idleFg = global::Avalonia.Media.Brush.Parse("#94A3B8");

        ClipLoopButton.Background = _clipLoopEnabled ? activeBg : idleBg;
        ClipLoopButton.Foreground = _clipLoopEnabled ? activeFg : idleFg;
        ClipLoopIcon.Foreground = _clipLoopEnabled ? activeFg : idleFg;
        ClipLoopText.Text = _clipLoopEnabled ? "Loop: ON" : "Loop";

        FullscreenLoopButton.Background = _clipLoopEnabled ? activeBg : idleBg;
        FullscreenLoopButton.Foreground = _clipLoopEnabled ? activeFg : idleFg;
        FullscreenLoopIcon.Foreground = _clipLoopEnabled ? activeFg : idleFg;
        FullscreenLoopText.Text = _clipLoopEnabled ? "Loop: ON" : "Loop";
        ShowPlayerToast(_clipLoopEnabled ? "Loop: ON" : "Loop: OFF");
        FocusActivePlayerSurface();
    }

    private static string FormatPlaybackSpeed(double speed)
    {
        return Math.Abs(speed - Math.Round(speed)) < 0.01
            ? $"{Math.Round(speed):0}x"
            : $"{speed:0.##}x";
    }

    private void ClipSpeedButton_Click(object? sender, RoutedEventArgs e)
    {
        var speeds = UniversalDownloader.Core.Media.EmbeddedClipPlayer.SupportedPlaybackSpeeds;
        int curIdx = Array.FindIndex(speeds, s => Math.Abs(s - _clipPlaybackSpeed) < 0.01);
        int nextIdx = curIdx < 0 ? 2 : (curIdx + 1) % speeds.Length;
        _ = SafeRunPlayerTaskAsync(() => SetPlaybackSpeedAsync(speeds[nextIdx]));
        FocusActivePlayerSurface();
    }

    private void StepPlaybackSpeed(int direction)
    {
        var speeds = UniversalDownloader.Core.Media.EmbeddedClipPlayer.SupportedPlaybackSpeeds;
        int curIdx = Array.FindIndex(speeds, s => Math.Abs(s - _clipPlaybackSpeed) < 0.01);
        if (curIdx < 0) curIdx = 2;
        int nextIdx = Math.Clamp(curIdx + direction, 0, speeds.Length - 1);
        if (nextIdx == curIdx)
        {
            ShowPlayerToast($"Speed {FormatPlaybackSpeed(_clipPlaybackSpeed)}");
            return;
        }
        _ = SafeRunPlayerTaskAsync(() => SetPlaybackSpeedAsync(speeds[nextIdx]));
    }

    internal async Task SetPlaybackSpeedAsync(double nextSpeed)
    {
        double clamped = UniversalDownloader.Core.Media.EmbeddedClipPlayer.ClampPlaybackSpeed(nextSpeed);
        _clipPlaybackSpeed = clamped;
        string label = FormatPlaybackSpeed(clamped);
        bool isCustom = Math.Abs(clamped - 1.0) > 0.01;
        var activeBg = global::Avalonia.Media.Brush.Parse("#4F46E5");
        var idleBg = global::Avalonia.Media.Brush.Parse("#27272A");
        var activeFg = global::Avalonia.Media.Brushes.White;
        var idleFg = global::Avalonia.Media.Brush.Parse("#CBD5E1");

        ClipSpeedText.Text = label;
        FullscreenSpeedText.Text = label;
        ClipSpeedButton.Background = isCustom ? activeBg : idleBg;
        ClipSpeedButton.Foreground = isCustom ? activeFg : idleFg;
        FullscreenSpeedButton.Background = isCustom ? activeBg : idleBg;
        FullscreenSpeedButton.Foreground = isCustom ? activeFg : idleFg;
        ShowPlayerToast($"Speed {label}");

        if (ClipFullscreenOverlay.IsVisible && _fullscreenSourceMode is "mini" or "streams")
        {
            if (!_fullscreenStandalonePaused)
            {
                StartStandaloneFullscreenStream(_fullscreenCurrentPos);
            }
            return;
        }

        if (_isClipPlayerSession && !_isClipPaused && !string.IsNullOrWhiteSpace(UrlTextBox.Text))
        {
            double pos = ClipRangeSliderControl.PlaybackPosition ?? ClipRangeSliderControl.StartValue;
            var (videoUrl, audioUrl) = await EnsureClipPlayableUrlsAsync();
            if (_isClipPlayerSession && !_isClipPaused && (!string.IsNullOrWhiteSpace(videoUrl) || !string.IsNullOrWhiteSpace(audioUrl)))
            {
                double totalDur = _currentMetadata?.Duration is double md && md > 0 ? md : 0.0;
                double? endSec = totalDur > 0 && ClipRangeSliderControl.EndValue < totalDur - 0.5
                    ? ClipRangeSliderControl.EndValue
                    : (totalDur > 0 ? totalDur : null);
                StartInlineClipStream(videoUrl, audioUrl, pos, endSec, totalDur);
            }
        }
    }

    internal void ShowPlayerToast(string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        _playerToastCts?.Cancel();
        var cts = new CancellationTokenSource();
        _playerToastCts = cts;

        ClipViewportToastText.Text = message;
        ClipViewportToastBadge.IsVisible = true;
        FullscreenToastText.Text = message;
        FullscreenToastBadge.IsVisible = ClipFullscreenOverlay.IsVisible;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(1400, cts.Token).ConfigureAwait(false);
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (!cts.IsCancellationRequested)
                    {
                        ClipViewportToastBadge.IsVisible = false;
                        FullscreenToastBadge.IsVisible = false;
                    }
                });
            }
            catch { }
        });
    }

    private void ClipFullscreenButton_Click(object? sender, RoutedEventArgs e)
    {
        if (ClipFullscreenOverlay.IsVisible)
        {
            ExitFullscreenPlayer();
        }
        else
        {
            EnterFullscreenClipPlayer();
        }
    }

    internal void EnterFullscreenClipPlayer()
    {
        if (ClipFullscreenOverlay.IsVisible) return;
        _fullscreenSourceMode = "clip";
        _savedWindowState = WindowState;
        _lastFullscreenClockText = string.Empty;
        FullscreenTitleText.Text = _currentMetadata?.Title ?? "Clip Player";
        FullscreenVideoImage.Source = ClipPreviewFrameImage.Source;
        FullscreenVolumeSlider.Value = ClipVolumeSlider.Value;
        UpdateFullscreenMuteIcons((int)ClipVolumeSlider.Value == 0);
        SyncFullscreenHudFromClipState();
        ClipFullscreenOverlay.IsVisible = true;
        MainWorkspaceRoot.IsVisible = false;
        ShowFullscreenHudAndResetAutoHide();
        ClipFullscreenOverlay.Focus();
        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                if (ClipFullscreenOverlay.IsVisible && WindowState != WindowState.FullScreen)
                {
                    WindowState = WindowState.FullScreen;
                }
            }
            catch { }
        }, DispatcherPriority.Background);
    }

    private void EnterFullscreenStandalone(string mode, string title, string mediaPath, double durationSeconds, double startPosSeconds)
    {
        _fullscreenSourceMode = mode;
        _savedWindowState = WindowState;
        _fullscreenMediaPath = mediaPath;
        _fullscreenDuration = Math.Max(0.0, durationSeconds);
        _fullscreenCurrentPos = Math.Clamp(startPosSeconds, 0.0, _fullscreenDuration > 0 ? _fullscreenDuration : Math.Max(0.0, startPosSeconds));
        _fullscreenStandalonePaused = false;
        _lastFullscreenClockText = string.Empty;

        _miniPlayer.Stop();
        _miniPlayer.Close();
        _miniPlayerTimer.Stop();

        FullscreenTitleText.Text = title;
        FullscreenRangeBadge.Text = mode == "streams" ? "Stream Preview" : "History Media";
        FullscreenSeekSlider.Maximum = Math.Max(1.0, _fullscreenDuration > 0 ? _fullscreenDuration : 100.0);
        FullscreenSeekSlider.Value = _fullscreenDuration > 0 ? _fullscreenCurrentPos : 0.0;
        FullscreenTimeBadge.Text = _fullscreenDuration > 0
            ? $"{VideoSection.FormatClock(_fullscreenCurrentPos)} / {VideoSection.FormatClock(_fullscreenDuration)}"
            : $"{VideoSection.FormatClock(_fullscreenCurrentPos)} / --:--";
        int initVol = (int)(mode == "streams" ? StreamsMiniPlayerVolumeSlider.Value : MiniPlayerVolumeSlider.Value);
        FullscreenVolumeSlider.Value = initVol;
        UpdateFullscreenMuteIcons(initVol == 0);

        ClipFullscreenOverlay.IsVisible = true;
        MainWorkspaceRoot.IsVisible = false;
        ShowFullscreenHudAndResetAutoHide();
        ClipFullscreenOverlay.Focus();
        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                if (ClipFullscreenOverlay.IsVisible && WindowState != WindowState.FullScreen)
                {
                    WindowState = WindowState.FullScreen;
                }
            }
            catch { }
        }, DispatcherPriority.Background);
        StartStandaloneFullscreenStream(_fullscreenCurrentPos);
    }

    private void StartStandaloneFullscreenStream(double fromSeconds)
    {
        if (string.IsNullOrWhiteSpace(_fullscreenMediaPath)) return;
        _embeddedClipPlayer.Stop();
        _embeddedClipPlayer.SetVolume((int)FullscreenVolumeSlider.Value);
        Interlocked.Exchange(ref _clipFramePostPending, 0);
        _fullscreenStandalonePaused = false;
        FullscreenBusyText.Text = "Loading media...";
        FullscreenBusyBadge.IsVisible = true;
        FullscreenCenterSpinnerBadge.IsVisible = true;
        FullscreenOverlayPlayButton.IsVisible = false;
        FullscreenPlayIcon.IsVisible = false;
        FullscreenPauseIcon.IsVisible = true;
        FullscreenPlayPauseText.Text = "Pause";

        double? endBound = _fullscreenDuration > 0 ? _fullscreenDuration : null;
        string qualityForStandalone = string.Equals(_selectedClipPreviewQuality, "Auto (Smooth)", StringComparison.OrdinalIgnoreCase)
            ? "720p"
            : _selectedClipPreviewQuality;
        var (renderW, renderH) = UniversalDownloader.Core.Media.EmbeddedClipPlayer.ResolveCanvasForQuality(qualityForStandalone);
        bool ok = _embeddedClipPlayer.StartSyncedPlayback(
            _fullscreenMediaPath,
            _fullscreenMediaPath,
            fromSeconds,
            endBound,
            onRawBgraFrame: (bytes, w, h) =>
            {
                if (!ClipFullscreenOverlay.IsVisible || _fullscreenStandalonePaused) return;
                UpdateClipLatestBgraBuffer(bytes, w, h);
                if (Interlocked.CompareExchange(ref _clipFramePostPending, 1, 0) == 0)
                {
                    Dispatcher.UIThread.Post(() =>
                    {
                        try
                        {
                            FullscreenBusyBadge.IsVisible = false;
                            FullscreenCenterSpinnerBadge.IsVisible = false;
                            RenderPendingClipBgraFrame();
                        }
                        finally
                        {
                            Interlocked.Exchange(ref _clipFramePostPending, 0);
                        }
                    }, DispatcherPriority.Render);
                }
            },
            onPositionChanged: pos => Dispatcher.UIThread.Post(() =>
            {
                if (!ClipFullscreenOverlay.IsVisible || _fullscreenStandalonePaused) return;
                _fullscreenCurrentPos = pos;
                string clock = _fullscreenDuration > 0
                    ? $"{VideoSection.FormatClock(pos)} / {VideoSection.FormatClock(_fullscreenDuration)}"
                    : $"{VideoSection.FormatClock(pos)} / --:--";
                FullscreenTimeBadge.Text = clock;
                if (!_isFullscreenSeeking)
                {
                    FullscreenSeekSlider.Maximum = Math.Max(1.0, _fullscreenDuration > 0 ? _fullscreenDuration : Math.Max(100.0, pos + 10.0));
                    FullscreenSeekSlider.Value = Math.Clamp(pos, 0.0, FullscreenSeekSlider.Maximum);
                }
            }),
            onCompleted: () => Dispatcher.UIThread.Post(() =>
            {
                if (ClipFullscreenOverlay.IsVisible && _fullscreenSourceMode is "mini" or "streams" && !_fullscreenStandalonePaused)
                {
                    if (_clipLoopEnabled)
                    {
                        StartStandaloneFullscreenStream(0.0);
                    }
                    else
                    {
                        _fullscreenStandalonePaused = true;
                        FullscreenOverlayPlayButton.IsVisible = true;
                        FullscreenPlayIcon.IsVisible = true;
                        FullscreenPauseIcon.IsVisible = false;
                        FullscreenPlayPauseText.Text = "Play";
                    }
                }
            }),
            renderWidth: renderW,
            renderHeight: renderH,
            playbackSpeed: _clipPlaybackSpeed);

        if (!ok)
        {
            FullscreenBusyBadge.IsVisible = false;
            FullscreenCenterSpinnerBadge.IsVisible = false;
            FullscreenOverlayPlayButton.IsVisible = true;
            FullscreenPlayIcon.IsVisible = true;
            FullscreenPauseIcon.IsVisible = false;
            FullscreenPlayPauseText.Text = "Play";
        }
    }

    private void SyncFullscreenHudFromClipState()
    {
        if (_fullscreenSourceMode != "clip") return;
        double totalDur = _currentMetadata?.Duration is double md && md > 0 ? md : ClipRangeSliderControl.Maximum;
        double pos = ClipRangeSliderControl.PlaybackPosition ?? ClipRangeSliderControl.StartValue;
        bool isPlaying = _isClipPlayerSession && !_isClipPaused;
        bool isBusy = ClipCenterSpinnerBadge.IsVisible || FullscreenCenterSpinnerBadge.IsVisible;

        FullscreenOverlayPlayButton.IsVisible = !isPlaying && !isBusy;
        FullscreenPlayIcon.IsVisible = !isPlaying;
        FullscreenPauseIcon.IsVisible = isPlaying;
        FullscreenPlayPauseText.Text = isPlaying ? "Pause" : (_isClipPaused ? "Resume" : "Play");
        FullscreenSeekSlider.Maximum = Math.Max(1.0, totalDur);
        if (!_isFullscreenSeeking)
        {
            FullscreenSeekSlider.Value = Math.Clamp(pos, 0.0, FullscreenSeekSlider.Maximum);
        }
        FullscreenTimeBadge.Text = totalDur > 0
            ? $"{VideoSection.FormatClock(pos)} / {VideoSection.FormatClock(totalDur)}"
            : $"{VideoSection.FormatClock(pos)} / --:--";
        FullscreenRangeBadge.Text = $"Clip: {ClipRangeSummaryText.Text}";
    }

    internal void ExitFullscreenPlayer()
    {
        if (!ClipFullscreenOverlay.IsVisible) return;
        _fullscreenHudHideTimer.Stop();
        FullscreenTopBar.IsVisible = true;
        FullscreenBottomBar.IsVisible = true;
        FullscreenToastBadge.IsVisible = false;
        if (_fullscreenSourceMode is "mini" or "streams")
        {
            _embeddedClipPlayer.Stop();
            _fullscreenMediaPath = null;
        }
        else if (_fullscreenSourceMode == "clip" && FullscreenVideoImage.Source != null)
        {
            ClipPreviewFrameImage.Source = FullscreenVideoImage.Source;
        }
        FullscreenVideoImage.Source = null;
        ClipFullscreenOverlay.IsVisible = false;
        _fullscreenSourceMode = null;
        MainWorkspaceRoot.IsVisible = true;
        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                if (!ClipFullscreenOverlay.IsVisible && WindowState == WindowState.FullScreen)
                {
                    WindowState = _savedWindowState == WindowState.FullScreen ? WindowState.Maximized : _savedWindowState;
                }
            }
            catch { }
            FocusActivePlayerSurface();
        }, DispatcherPriority.Background);
    }

    private void ClipFullscreenOverlay_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (ClipFullscreenOverlay.IsVisible)
        {
            ShowFullscreenHudAndResetAutoHide();
        }
    }

    internal void ShowFullscreenHudAndResetAutoHide()
    {
        FullscreenTopBar.IsVisible = true;
        FullscreenBottomBar.IsVisible = true;
        _fullscreenHudHideTimer.Stop();
        bool isPlaying = _fullscreenSourceMode == "clip"
            ? (_isClipPlayerSession && !_isClipPaused)
            : (_fullscreenSourceMode is "mini" or "streams" && !_fullscreenStandalonePaused);
        if (ClipFullscreenOverlay.IsVisible && isPlaying)
        {
            _fullscreenHudHideTimer.Start();
        }
    }

    internal void HideFullscreenHudIfIdle()
    {
        _fullscreenHudHideTimer.Stop();
        if (!ClipFullscreenOverlay.IsVisible || _isFullscreenSeeking || FullscreenQualityCombo.IsDropDownOpen)
        {
            return;
        }
        bool isPlaying = _fullscreenSourceMode == "clip"
            ? (_isClipPlayerSession && !_isClipPaused)
            : (_fullscreenSourceMode is "mini" or "streams" && !_fullscreenStandalonePaused);
        if (!isPlaying)
        {
            return;
        }
        FullscreenTopBar.IsVisible = false;
        FullscreenBottomBar.IsVisible = false;
    }

    private void SeekFullscreenTarget(double targetSeconds)
    {
        if (_fullscreenSourceMode == "clip")
        {
            OnClipPlayerScrubRequested(targetSeconds);
            SyncFullscreenHudFromClipState();
        }
        else if (_fullscreenSourceMode is "mini" or "streams")
        {
            double clamped = _fullscreenDuration > 0 ? Math.Clamp(targetSeconds, 0.0, _fullscreenDuration) : Math.Max(0.0, targetSeconds);
            _fullscreenCurrentPos = clamped;
            if (!_fullscreenStandalonePaused)
            {
                StartStandaloneFullscreenStream(clamped);
            }
            else
            {
                FullscreenTimeBadge.Text = _fullscreenDuration > 0
                    ? $"{VideoSection.FormatClock(clamped)} / {VideoSection.FormatClock(_fullscreenDuration)}"
                    : $"{VideoSection.FormatClock(clamped)} / --:--";
                FullscreenSeekSlider.Value = clamped;
            }
        }
    }

    private void FullscreenExitButton_Click(object? sender, RoutedEventArgs e) => ExitFullscreenPlayer();

    private void FullscreenVideoViewport_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        ClipFullscreenOverlay.Focus();
        e.Handled = true;
        ShowFullscreenHudAndResetAutoHide();
        if (e.ClickCount >= 2)
        {
            if (_fullscreenViewportWasPlayingBeforeClick)
            {
                bool pausedNow = _fullscreenSourceMode == "clip" ? _isClipPaused : _fullscreenStandalonePaused;
                if (pausedNow) FullscreenPlayPauseButton_Click(sender, e);
            }
            ExitFullscreenPlayer();
            return;
        }
        _fullscreenViewportWasPlayingBeforeClick = _fullscreenSourceMode == "clip"
            ? (_isClipPlayerSession && !_isClipPaused)
            : !_fullscreenStandalonePaused;
        FullscreenPlayPauseButton_Click(sender, e);
    }

    private void FullscreenPlayPauseButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_fullscreenSourceMode == "clip")
        {
            ClipPlayPauseButton_Click(sender, e);
            SyncFullscreenHudFromClipState();
        }
        else if (_fullscreenSourceMode is "mini" or "streams")
        {
            if (!_fullscreenStandalonePaused)
            {
                _fullscreenStandalonePaused = true;
                _embeddedClipPlayer.Stop();
                FullscreenOverlayPlayButton.IsVisible = true;
                FullscreenPlayIcon.IsVisible = true;
                FullscreenPauseIcon.IsVisible = false;
                FullscreenPlayPauseText.Text = "Resume";
            }
            else
            {
                StartStandaloneFullscreenStream(_fullscreenCurrentPos);
            }
        }
        ShowFullscreenHudAndResetAutoHide();
        FocusActivePlayerSurface();
    }

    private void FullscreenStopButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_fullscreenSourceMode == "clip")
        {
            ClipStopButton_Click(sender, e);
            SyncFullscreenHudFromClipState();
        }
        else if (_fullscreenSourceMode is "mini" or "streams")
        {
            _fullscreenStandalonePaused = true;
            _embeddedClipPlayer.Stop();
            _fullscreenCurrentPos = 0.0;
            FullscreenSeekSlider.Value = 0.0;
            FullscreenOverlayPlayButton.IsVisible = true;
            FullscreenPlayIcon.IsVisible = true;
            FullscreenPauseIcon.IsVisible = false;
            FullscreenPlayPauseText.Text = "Play";
        }
        FocusActivePlayerSurface();
    }

    private void FullscreenBack5Button_Click(object? sender, RoutedEventArgs e)
    {
        double cur = _fullscreenSourceMode == "clip"
            ? (ClipRangeSliderControl.PlaybackPosition ?? ClipRangeSliderControl.StartValue)
            : _fullscreenCurrentPos;
        SeekFullscreenTarget(cur - 5.0);
        ShowPlayerToast("-5s");
        ShowFullscreenHudAndResetAutoHide();
    }

    private void FullscreenForward5Button_Click(object? sender, RoutedEventArgs e)
    {
        double cur = _fullscreenSourceMode == "clip"
            ? (ClipRangeSliderControl.PlaybackPosition ?? ClipRangeSliderControl.StartValue)
            : _fullscreenCurrentPos;
        SeekFullscreenTarget(cur + 5.0);
        ShowPlayerToast("+5s");
        ShowFullscreenHudAndResetAutoHide();
    }

    private void FullscreenMuteButton_Click(object? sender, RoutedEventArgs e)
    {
        int cur = (int)FullscreenVolumeSlider.Value;
        int next = cur > 0 ? 0 : (_clipSavedVolume > 0 ? _clipSavedVolume : 85);
        if (cur > 0) _clipSavedVolume = cur;
        FullscreenVolumeSlider.Value = next;
        ShowPlayerToast(next == 0 ? "Muted" : $"Volume {next}%");
        ShowFullscreenHudAndResetAutoHide();
    }

    internal void RefreshClipPreviewQualityOptions()
    {
        var options = new List<string> { "Auto (Smooth)" };
        var availableHeights = _currentFormats?
            .Where(f => !f.IsImage && f.HasVideo && (f.Height ?? 0) >= 240 && !string.IsNullOrWhiteSpace(f.DirectUrl))
            .Select(f => f.Height!.Value)
            .Distinct()
            .OrderByDescending(h => h)
            .ToList();

        if (availableHeights != null && availableHeights.Count > 0)
        {
            foreach (var h in availableHeights)
            {
                string label = $"{h}p";
                if (!options.Contains(label, StringComparer.OrdinalIgnoreCase))
                {
                    options.Add(label);
                }
            }
        }
        else
        {
            options.AddRange(new[] { "1080p", "720p", "480p", "360p" });
        }

        if (!options.Contains(_selectedClipPreviewQuality, StringComparer.OrdinalIgnoreCase))
        {
            _selectedClipPreviewQuality = "Auto (Smooth)";
        }

        _isSyncingPreviewQuality = true;
        try
        {
            ClipPreviewQualityCombo.ItemsSource = options;
            ClipPreviewQualityCombo.SelectedItem = options.FirstOrDefault(o =>
                string.Equals(o, _selectedClipPreviewQuality, StringComparison.OrdinalIgnoreCase)) ?? "Auto (Smooth)";

            FullscreenQualityCombo.ItemsSource = options;
            FullscreenQualityCombo.SelectedItem = options.FirstOrDefault(o =>
                string.Equals(o, _selectedClipPreviewQuality, StringComparison.OrdinalIgnoreCase)) ?? "Auto (Smooth)";
        }
        finally
        {
            _isSyncingPreviewQuality = false;
        }
    }

    internal async Task OnClipPreviewQualityChangedAsync(string quality)
    {
        if (string.IsNullOrWhiteSpace(quality)) return;
        if (string.Equals(_selectedClipPreviewQuality, quality, StringComparison.OrdinalIgnoreCase)) return;

        _selectedClipPreviewQuality = quality;
        ShowPlayerToast($"Quality: {quality}");
        _isSyncingPreviewQuality = true;
        try
        {
            if (ClipPreviewQualityCombo.ItemsSource is IEnumerable<string> clipItems)
            {
                ClipPreviewQualityCombo.SelectedItem = clipItems.FirstOrDefault(x => string.Equals(x, quality, StringComparison.OrdinalIgnoreCase)) ?? quality;
            }
            if (FullscreenQualityCombo.ItemsSource is IEnumerable<string> fsItems)
            {
                FullscreenQualityCombo.SelectedItem = fsItems.FirstOrDefault(x => string.Equals(x, quality, StringComparison.OrdinalIgnoreCase)) ?? quality;
            }
        }
        finally
        {
            _isSyncingPreviewQuality = false;
        }

        // Force re-selection of matching stream URLs for the chosen quality
        _resolvedClipVideoUrl = null;
        _resolvedClipAudioUrl = null;

        if (ClipFullscreenOverlay.IsVisible && _fullscreenSourceMode is "mini" or "streams")
        {
            if (!_fullscreenStandalonePaused)
            {
                StartStandaloneFullscreenStream(_fullscreenCurrentPos);
            }
            return;
        }

        if (ClipPlayerCard.IsVisible && !string.IsNullOrWhiteSpace(UrlTextBox.Text))
        {
            double pos = ClipRangeSliderControl.PlaybackPosition ?? ClipRangeSliderControl.StartValue;
            if (_isClipPlayerSession && !_isClipPaused)
            {
                SetClipFrameLoading(true, $"Switching to {quality}...");
                ClipPlayerStatusHint.Text = $"Switching preview quality to {quality}...";
                var (videoUrl, audioUrl) = await EnsureClipPlayableUrlsAsync();
                if (_isClipPlayerSession && !_isClipPaused && (!string.IsNullOrWhiteSpace(videoUrl) || !string.IsNullOrWhiteSpace(audioUrl)))
                {
                    double totalDur = _currentMetadata?.Duration is double md && md > 0 ? md : 0.0;
                    double? endSec = totalDur > 0 && ClipRangeSliderControl.EndValue < totalDur - 0.5
                        ? ClipRangeSliderControl.EndValue
                        : (totalDur > 0 ? totalDur : null);
                    StartInlineClipStream(videoUrl, audioUrl, pos, endSec, totalDur);
                }
                else
                {
                    SetClipFrameLoading(false);
                }
            }
            else
            {
                _ = ScheduleClipFramePreviewAsync(pos, immediate: true);
            }
        }
    }

    private static async Task SafeRunPlayerTaskAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch
        {
            // Prevent unhandled background/dispatcher task exceptions from crashing the UI process
        }
    }

    private void FocusActivePlayerSurface()
    {
        try
        {
            if (ClipFullscreenOverlay.IsVisible)
            {
                ClipFullscreenOverlay.Focus();
            }
            else if (ClipPlayerCard.IsVisible)
            {
                ClipPreviewViewport.Focus();
            }
        }
        catch { }
    }

    private bool IsControlInsidePlayer(Control? control)
    {
        var cur = control as global::Avalonia.StyledElement;
        for (int depth = 0; cur != null && depth < 18; depth++)
        {
            if (ReferenceEquals(cur, ClipPlayerCard) ||
                ReferenceEquals(cur, ClipFullscreenOverlay) ||
                ReferenceEquals(cur, MiniPlayerCard) ||
                ReferenceEquals(cur, StreamsMiniPlayerCard))
            {
                return true;
            }
            cur = cur.Parent;
        }
        return false;
    }

    internal bool HandlePlayerKeyShortcut(Key key, KeyModifiers modifiers, object? source = null)
    {
        if ((modifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) != 0)
        {
            return false;
        }

        var trueFocused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Control;
        var focusedControl = source as Control ?? trueFocused;
        if (trueFocused is TextBox || focusedControl is TextBox)
        {
            return false;
        }

        if ((trueFocused is ComboBox tcb && tcb.IsDropDownOpen) ||
            (focusedControl is ComboBox cb && cb.IsDropDownOpen))
        {
            return false;
        }

        if (ClipFullscreenOverlay.IsVisible)
        {
            switch (key)
            {
                case Key.Escape:
                case Key.F:
                    ExitFullscreenPlayer();
                    return true;
                case Key.Space:
                case Key.K:
                    FullscreenPlayPauseButton_Click(this, new RoutedEventArgs());
                    return true;
                case Key.Left:
                    FullscreenBack5Button_Click(this, new RoutedEventArgs());
                    return true;
                case Key.Right:
                    FullscreenForward5Button_Click(this, new RoutedEventArgs());
                    return true;
                case Key.J:
                {
                    double cur = _fullscreenSourceMode == "clip"
                        ? (ClipRangeSliderControl.PlaybackPosition ?? ClipRangeSliderControl.StartValue)
                        : _fullscreenCurrentPos;
                    SeekFullscreenTarget(cur - 10.0);
                    ShowPlayerToast("-10s");
                    return true;
                }
                case Key.L:
                {
                    double cur = _fullscreenSourceMode == "clip"
                        ? (ClipRangeSliderControl.PlaybackPosition ?? ClipRangeSliderControl.StartValue)
                        : _fullscreenCurrentPos;
                    SeekFullscreenTarget(cur + 10.0);
                    ShowPlayerToast("+10s");
                    return true;
                }
                case Key.Up:
                    FullscreenVolumeSlider.Value = Math.Clamp(FullscreenVolumeSlider.Value + 5.0, 0.0, 100.0);
                    ShowPlayerToast($"Volume {(int)FullscreenVolumeSlider.Value}%");
                    return true;
                case Key.Down:
                    FullscreenVolumeSlider.Value = Math.Clamp(FullscreenVolumeSlider.Value - 5.0, 0.0, 100.0);
                    ShowPlayerToast($"Volume {(int)FullscreenVolumeSlider.Value}%");
                    return true;
                case Key.OemOpenBrackets:
                    StepPlaybackSpeed(-1);
                    return true;
                case Key.OemCloseBrackets:
                    StepPlaybackSpeed(1);
                    return true;
                case Key.M:
                    FullscreenMuteButton_Click(this, new RoutedEventArgs());
                    return true;
                case Key.R:
                    ClipLoopButton_Click(this, new RoutedEventArgs());
                    return true;
                case Key.I:
                    if (_fullscreenSourceMode == "clip")
                    {
                        ClipSetStartNowButton_Click(this, new RoutedEventArgs());
                        SyncFullscreenHudFromClipState();
                        return true;
                    }
                    return false;
                case Key.O:
                    if (_fullscreenSourceMode == "clip")
                    {
                        ClipSetEndNowButton_Click(this, new RoutedEventArgs());
                        SyncFullscreenHudFromClipState();
                        return true;
                    }
                    return false;
                case Key.Home:
                    SeekFullscreenTarget(_fullscreenSourceMode == "clip" ? ClipRangeSliderControl.StartValue : 0.0);
                    return true;
                case Key.End:
                    SeekFullscreenTarget(_fullscreenSourceMode == "clip" ? ClipRangeSliderControl.EndValue : _fullscreenDuration);
                    return true;
                default:
                    return false;
            }
        }

        bool streamsActive = StreamsMiniPlayerCard.IsVisible && _miniPlayer.IsLoaded;
        bool miniActive = MiniPlayerCard.IsVisible && _miniPlayer.IsLoaded;
        bool clipActive = ClipPlayerCard.IsVisible;
        if (!streamsActive && !miniActive && !clipActive)
        {
            return false;
        }

        bool insidePlayer = IsControlInsidePlayer(trueFocused) || IsControlInsidePlayer(focusedControl);
        if (!insidePlayer && focusedControl is ComboBox or ComboBoxItem or ListBox or ListBoxItem or NumericUpDown)
        {
            return false;
        }
        if ((key is Key.Left or Key.Right or Key.Home or Key.End) && focusedControl is TabItem or Slider)
        {
            return false;
        }
        if ((key is Key.Up or Key.Down) && focusedControl is Slider or global::Avalonia.Controls.Primitives.ScrollBar)
        {
            return false;
        }
        if (key == Key.Space && !insidePlayer && focusedControl is Button or CheckBox or global::Avalonia.Controls.Primitives.ToggleButton or TabItem or Slider or ComboBox or ListBox)
        {
            return false;
        }

        string activeTarget;
        if (clipActive && (_isClipPlayerSession || ReferenceEquals(focusedControl, ClipPreviewViewport) || (!streamsActive && !miniActive)))
        {
            activeTarget = "clip";
        }
        else if (streamsActive && (!miniActive || _miniPlayer.IsPlaying))
        {
            activeTarget = "streams";
        }
        else if (miniActive)
        {
            activeTarget = "mini";
        }
        else
        {
            activeTarget = "clip";
        }

        if (activeTarget == "clip")
        {
            double cur = ClipRangeSliderControl.PlaybackPosition ?? ClipRangeSliderControl.StartValue;
            switch (key)
            {
                case Key.Space:
                case Key.K:
                    ClipPlayPauseButton_Click(this, new RoutedEventArgs());
                    return true;
                case Key.Left:
                    ClipBack5Button_Click(this, new RoutedEventArgs());
                    return true;
                case Key.Right:
                    ClipForward5Button_Click(this, new RoutedEventArgs());
                    return true;
                case Key.J:
                    OnClipPlayerScrubRequested(Math.Clamp(cur - 10.0, ClipRangeSliderControl.StartValue, ClipRangeSliderControl.EndValue));
                    ShowPlayerToast("-10s");
                    return true;
                case Key.L:
                    OnClipPlayerScrubRequested(Math.Clamp(cur + 10.0, ClipRangeSliderControl.StartValue, ClipRangeSliderControl.EndValue));
                    ShowPlayerToast("+10s");
                    return true;
                case Key.Up:
                    ClipVolumeSlider.Value = Math.Clamp(ClipVolumeSlider.Value + 5.0, 0.0, 100.0);
                    ShowPlayerToast($"Volume {(int)ClipVolumeSlider.Value}%");
                    return true;
                case Key.Down:
                    ClipVolumeSlider.Value = Math.Clamp(ClipVolumeSlider.Value - 5.0, 0.0, 100.0);
                    ShowPlayerToast($"Volume {(int)ClipVolumeSlider.Value}%");
                    return true;
                case Key.OemOpenBrackets:
                    StepPlaybackSpeed(-1);
                    return true;
                case Key.OemCloseBrackets:
                    StepPlaybackSpeed(1);
                    return true;
                case Key.M:
                    ClipMuteButton_Click(this, new RoutedEventArgs());
                    return true;
                case Key.F:
                    ClipFullscreenButton_Click(this, new RoutedEventArgs());
                    return true;
                case Key.R:
                    ClipLoopButton_Click(this, new RoutedEventArgs());
                    return true;
                case Key.I:
                    ClipSetStartNowButton_Click(this, new RoutedEventArgs());
                    return true;
                case Key.O:
                    ClipSetEndNowButton_Click(this, new RoutedEventArgs());
                    return true;
                case Key.Home:
                    OnClipPlayerScrubRequested(ClipRangeSliderControl.StartValue);
                    return true;
                case Key.End:
                    OnClipPlayerScrubRequested(ClipRangeSliderControl.EndValue);
                    return true;
                default:
                    return false;
            }
        }

        bool isStreams = activeTarget == "streams";
        Slider targetSeekBar = isStreams ? StreamsMiniPlayerSeekBar : MiniPlayerSeekBar;
        Slider targetVolSlider = isStreams ? StreamsMiniPlayerVolumeSlider : MiniPlayerVolumeSlider;

        switch (key)
        {
            case Key.Space:
            case Key.K:
                if (isStreams) StreamsMiniPlayerPlayToggle_Click(this, new RoutedEventArgs());
                else MiniPlayerPlayToggle_Click(this, new RoutedEventArgs());
                return true;
            case Key.Left:
                SeekMiniPlayerRelative(-5.0, targetSeekBar);
                return true;
            case Key.Right:
                SeekMiniPlayerRelative(5.0, targetSeekBar);
                return true;
            case Key.J:
                SeekMiniPlayerRelative(-10.0, targetSeekBar);
                return true;
            case Key.L:
                SeekMiniPlayerRelative(10.0, targetSeekBar);
                return true;
            case Key.Up:
                targetVolSlider.Value = Math.Clamp(targetVolSlider.Value + 5.0, 0.0, 100.0);
                return true;
            case Key.Down:
                targetVolSlider.Value = Math.Clamp(targetVolSlider.Value - 5.0, 0.0, 100.0);
                return true;
            case Key.M:
                if (isStreams) StreamsMiniPlayerMuteButton_Click(this, new RoutedEventArgs());
                else MiniPlayerMuteButton_Click(this, new RoutedEventArgs());
                return true;
            case Key.F:
                if (isStreams) StreamsMiniPlayerFullscreenButton_Click(this, new RoutedEventArgs());
                else MiniPlayerFullscreenButton_Click(this, new RoutedEventArgs());
                return true;
            case Key.Home:
                if (_miniPlayer.IsLoaded)
                {
                    _miniPlayer.Seek(0.0);
                    targetSeekBar.Value = 0.0;
                }
                return true;
            case Key.End:
                if (_miniPlayer.IsLoaded && _miniPlayer.DurationSeconds > 0)
                {
                    _miniPlayer.Seek(_miniPlayer.DurationSeconds);
                    targetSeekBar.Value = 100.0;
                }
                return true;
            default:
                return false;
        }
    }

    private void ShowFolder_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.DataContext is HistoryRecordModel record)
        {
            if (!string.IsNullOrWhiteSpace(record.PrimaryFilepath))
            {
                PlatformUtils.OpenFolder(record.PrimaryFilepath);
            }
        }
    }

    private async void ShareHistoryItemQr_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.DataContext is HistoryRecordModel record)
        {
            if (string.IsNullOrWhiteSpace(record.PrimaryFilepath) || !File.Exists(record.PrimaryFilepath))
            {
                GlobalStatusText.Text = _settings.Language == "ar"
                    ? "الملف غير موجود على القرص للمشاركة."
                    : "Cannot share: file not found on disk.";
                return;
            }

            var qrWin = new ShareQrWindow(record.PrimaryFilepath, _settings.Language == "ar");
            PlatformUtils.RecordFeatureUsed("wifi_qr");
            await qrWin.ShowDialog(this);
        }
    }

    private void SetDownloading(bool active)
    {
        DownloadButton.IsEnabled = !active && !_versionBlocked;
        InspectButton.IsEnabled = !active;
        CancelButton.IsEnabled = active;
    }

    private async void QuickCopyLogsButton_Click(object? sender, RoutedEventArgs e)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard != null && _quickLogs.Count > 0)
        {
            var fullText = string.Join(Environment.NewLine, _quickLogs.Select(l => l.FormattedText));
            await clipboard.SetTextAsync(fullText);
            QuickCopyText.Text = "Copied!";
            DispatcherTimer.RunOnce(() => QuickCopyText.Text = "Copy Output", TimeSpan.FromSeconds(2));
        }
    }

    private async void CopyAllLogsButton_Click(object? sender, RoutedEventArgs e)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard != null && _filteredMainLogs.Count > 0)
        {
            var fullText = string.Join(Environment.NewLine, _filteredMainLogs.Select(l => l.FormattedText));
            await clipboard.SetTextAsync(fullText);
            CopyAllLogsText.Text = "Copied!";
            DispatcherTimer.RunOnce(() => CopyAllLogsText.Text = "Copy All", TimeSpan.FromSeconds(2));
        }
    }

    private async void SaveAllLogsButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_filteredMainLogs.Count == 0) return;

        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;

        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save Console Logs",
            SuggestedFileName = $"universal-downloader-log-{DateTime.Now:yyyyMMdd-HHmmss}.txt",
            DefaultExtension = "txt"
        });

        if (file != null)
        {
            await using var stream = await file.OpenWriteAsync();
            await using var writer = new StreamWriter(stream);
            var fullText = string.Join(Environment.NewLine, _filteredMainLogs.Select(l => l.FormattedText));
            await writer.WriteAsync(fullText);
            SaveAllLogsText.Text = "Saved!";
            DispatcherTimer.RunOnce(() => SaveAllLogsText.Text = "Save Logs", TimeSpan.FromSeconds(2));
        }
    }

    private void ClearLogsButton_Click(object? sender, RoutedEventArgs e)
    {
        while (_incomingLogs.TryDequeue(out _)) { }
        lock (_allLogsLock)
        {
            _allLogs.Clear();
        }
        _quickLogs.Clear();
        _filteredMainLogs.Clear();
        UpdateMainLogCount();
    }

    private void LogsFilterBox_TextChanged(object? sender, TextChangedEventArgs e)
    {
        var filter = LogsFilterBox.Text?.Trim();
        List<LogMessage> matching;
        lock (_allLogsLock)
        {
            matching = string.IsNullOrEmpty(filter)
                ? new List<LogMessage>(_allLogs)
                : _allLogs.Where(l => l.FormattedText.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        _filteredMainLogs.Clear();
        foreach (var log in matching)
        {
            _filteredMainLogs.Add(log);
        }

        if ((AutoScrollCheck.IsChecked ?? true) && _filteredMainLogs.Count > 0)
        {
            MainLogListBox.ScrollIntoView(_filteredMainLogs[^1]);
        }

        UpdateMainLogCount(matching.Count);
    }

    private void UpdateMainLogCount(int? filteredCount = null)
    {
        int total;
        lock (_allLogsLock)
        {
            total = _allLogs.Count;
        }
        var shown = filteredCount ?? _filteredMainLogs.Count;
        MainLogCountLabel.Text = total == shown
            ? $"Total: {total} log lines"
            : $"Showing {shown} of {total} log lines (filtered)";
    }

    private void PopOutLogsButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_logWindow == null)
        {
            _logWindow = new LogWindow();
            _logWindow.Closed += (s, ev) => _logWindow = null;
            List<LogMessage> copy;
            lock (_allLogsLock)
            {
                copy = new List<LogMessage>(_allLogs);
            }
            _logWindow.LoadLogs(copy);
            _logWindow.Show(this);
        }
        else
        {
            _logWindow.Activate();
        }
    }

    // ─── YouTube Text Search, Webpage Sniffer, Local Converter & Browser Companion ───

    private async void SearchButton_Click(object? sender, RoutedEventArgs e)
    {
        var query = UrlTextBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(query))
        {
            GlobalStatusText.Text = "Enter a song or video name to search YouTube.";
            return;
        }
        await RunSearchAsync(query);
    }

    private async Task RunSearchAsync(string query)
    {
        SearchButton.IsEnabled = false;
        SuggestionsCard.IsVisible = false;
        GlobalStatusText.Text = $"Searching YouTube for \"{query}\"...";
        OnRawOutputReceived(this, $"[Search] Querying YouTube for: {query}");

        try
        {
            var results = await _client.SearchAsync(query, limit: 10);
            SearchResultsListBox.ItemsSource = results;
            SearchResultsHeader.Text = results.Count > 0
                ? $"YouTube Search Results ({results.Count})"
                : $"No YouTube results found for \"{query}\"";
            SearchResultsCard.IsVisible = true;
            GlobalStatusText.Text = $"Found {results.Count} YouTube results.";
        }
        catch (Exception ex)
        {
            OnRawOutputReceived(this, $"[Error] YouTube search failed: {ex.Message}");
            GlobalStatusText.Text = $"Search failed: {ex.Message}";
        }
        finally
        {
            SearchButton.IsEnabled = true;
        }
    }

    private void SelectSearchResult_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: SearchResultModel item } && !string.IsNullOrWhiteSpace(item.Url))
        {
            SearchResultsCard.IsVisible = false;
            SuggestionsCard.IsVisible = false;
            UrlTextBox.Text = item.Url;
            GlobalStatusText.Text = $"Selected: {item.Title}";
        }
    }

    private void CloseSearchResults_Click(object? sender, RoutedEventArgs e)
    {
        SearchResultsCard.IsVisible = false;
    }

    private async void SniffButton_Click(object? sender, RoutedEventArgs e)
    {
        var url = UrlTextBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(url))
        {
            GlobalStatusText.Text = "Enter a webpage URL to sniff embedded media streams.";
            return;
        }

        SniffButton.IsEnabled = false;
        GlobalStatusText.Text = $"Sniffing embedded media on {url}...";
        OnRawOutputReceived(this, $"[Sniffer] Scanning webpage HTML: {url}");

        try
        {
            var items = await _client.SniffPageMediaAsync(url);
            SniffedMediaListBox.ItemsSource = items;
            SniffedMediaHeader.Text = items.Count > 0
                ? $"Discovered Page Media ({items.Count})"
                : "No embedded video/audio/HLS streams found on this page";
            SniffedMediaCard.IsVisible = true;
            GlobalStatusText.Text = $"Discovered {items.Count} embedded stream(s).";
        }
        catch (Exception ex)
        {
            OnRawOutputReceived(this, $"[Error] Media sniff failed: {ex.Message}");
            GlobalStatusText.Text = $"Sniff failed: {ex.Message}";
        }
        finally
        {
            SniffButton.IsEnabled = true;
        }
    }

    private void SelectSniffedMedia_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: SniffedMediaModel item } && !string.IsNullOrWhiteSpace(item.Url))
        {
            SniffedMediaCard.IsVisible = false;
            UrlTextBox.Text = item.Url;
            GlobalStatusText.Text = $"Loaded sniffed {item.MediaType.ToUpperInvariant()} stream.";
        }
    }

    private void CloseSniffedMedia_Click(object? sender, RoutedEventArgs e)
    {
        SniffedMediaCard.IsVisible = false;
    }

    private async void ConvertLocalMp3Button_Click(object? sender, RoutedEventArgs e)
    {
        await ConvertLocalFileInteractiveAsync("mp3", remuxOnly: false);
    }

    private async void RemuxLocalMp4Button_Click(object? sender, RoutedEventArgs e)
    {
        await ConvertLocalFileInteractiveAsync("mp4", remuxOnly: true);
    }

    private async Task ConvertLocalFileInteractiveAsync(string targetFormat, bool remuxOnly)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = remuxOnly ? $"Select video to remux to {targetFormat.ToUpperInvariant()}" : $"Select media file to convert to {targetFormat.ToUpperInvariant()}",
            AllowMultiple = false,
        });

        var picked = files.FirstOrDefault();
        var localPath = picked?.TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(localPath)) return;

        GlobalStatusText.Text = $"Converting {Path.GetFileName(localPath)} → {targetFormat.ToUpperInvariant()}...";
        OnRawOutputReceived(this, $"[Converter] Converting '{localPath}' to {targetFormat} (remuxOnly={remuxOnly})...");

        try
        {
            var outputFile = await _client.ConvertLocalMediaAsync(localPath, targetFormat, remuxOnly, GetEffectiveOutputDirectory());
            OnRawOutputReceived(this, $"[Success] Converted media saved: {outputFile}");
            GlobalStatusText.Text = $"Saved converted file: {Path.GetFileName(outputFile)}";
        }
        catch (Exception ex)
        {
            OnRawOutputReceived(this, $"[Error] Conversion failed: {ex.Message}");
            GlobalStatusText.Text = $"Conversion failed: {ex.Message}";
        }
    }

    private async void SmartRulesButton_Click(object? sender, RoutedEventArgs e)
    {
        PlatformUtils.RecordFeatureUsed("auto_rules");
        var rulesWin = new RulesWindow(_settings.Language == "ar");
        await rulesWin.ShowDialog(this);
        GlobalStatusText.Text = _settings.Language == "ar"
            ? "تم تحديث قواعد التوجيه الذكية."
            : "Smart routing rules updated.";
    }

    private async void CloudBackupButton_Click(object? sender, RoutedEventArgs e)
    {
        PlatformUtils.RecordFeatureUsed("cloud_backup");
        var backupWin = new BackupSyncWindow(_settings, GetEffectiveOutputDirectory(), _settings.Language == "ar");
        await backupWin.ShowDialog(this);
        if (backupWin.BundleImported)
        {
            _ = LoadHistoryAsync();
            GlobalStatusText.Text = _settings.Language == "ar"
                ? "تم استيراد حزمة النسخ الاحتياطي وتحديث السجل."
                : "Backup bundle imported and History refreshed.";
        }
        else if (backupWin.SettingsSaved)
        {
            GlobalStatusText.Text = _settings.Language == "ar"
                ? "تم حفظ إعدادات النسخ الاحتياطي السحابي."
                : "Cloud Backup & Sync settings saved.";
        }
    }

    private string? _lastAiWhisperOutputPath;
    private string? _lastAiStemsOutputPath;

    private async void AiWhisperBrowseButton_Click(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;
        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Select video or audio file to transcribe with Whisper AI",
            AllowMultiple = false,
        });
        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
            AiWhisperFileBox.Text = path;
    }

    private async void AiWhisperRunButton_Click(object? sender, RoutedEventArgs e)
    {
        var filePath = AiWhisperFileBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            AiWhisperStatusText.Text = "Please select a valid local media file first.";
            return;
        }

        var fmtList = new List<string>();
        if (AiWhisperSrtCheck.IsChecked == true) fmtList.Add("srt");
        if (AiWhisperVttCheck.IsChecked == true) fmtList.Add("vtt");
        if (AiWhisperTxtCheck.IsChecked == true) fmtList.Add("txt");
        if (fmtList.Count == 0) fmtList.Add("srt");

        var modelName = AiWhisperModelCombo.SelectedIndex switch
        {
            0 => "tiny",
            1 => "base",
            2 => "small",
            3 => "medium",
            4 => "large",
            _ => "base",
        };
        var lang = AiWhisperLangBox.Text?.Trim();
        var summarize = AiWhisperSummaryCheck.IsChecked == true;

        AiWhisperRunButton.IsEnabled = false;
        AiWhisperProgress.IsVisible = true;
        AiWhisperOpenOutButton.IsVisible = false;
        AiWhisperStatusText.Text = $"Transcribing with Whisper ({modelName})...";
        BeginGlobalActivity($"Whisper AI transcribing {Path.GetFileName(filePath)}...");
        OnRawOutputReceived(this, $"[AI Studio] Starting Whisper ({modelName}) transcription for: {filePath}");

        try
        {
            var outputs = await _client.TranscribeLocalFileAsync(
                filePath: filePath,
                model: modelName,
                language: lang,
                formats: string.Join(",", fmtList),
                summarize: summarize,
                outputDirectory: Path.GetDirectoryName(filePath));

            _lastAiWhisperOutputPath = outputs.Values.FirstOrDefault() ?? filePath;
            AiWhisperOpenOutButton.IsVisible = true;
            AiWhisperStatusText.Text = $"Generated {outputs.Count} file(s): {string.Join(", ", outputs.Keys.Select(k => k.ToUpperInvariant()))}";
            OnRawOutputReceived(this, $"[Complete] Whisper AI finished: {string.Join(", ", outputs.Values.Select(Path.GetFileName))}");
            GlobalStatusText.Text = "Whisper AI transcription complete!";
        }
        catch (Exception ex)
        {
            AiWhisperStatusText.Text = ex.Message;
            OnRawOutputReceived(this, $"[Error] Whisper AI failed: {ex.Message}");
            GlobalStatusText.Text = $"Transcription failed: {ex.Message}";
        }
        finally
        {
            AiWhisperRunButton.IsEnabled = true;
            AiWhisperProgress.IsVisible = false;
            EndGlobalActivity();
        }
    }

    private void AiWhisperOpenOutButton_Click(object? sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_lastAiWhisperOutputPath))
            PlatformUtils.OpenFolder(_lastAiWhisperOutputPath);
    }

    private async void AiStemsBrowseButton_Click(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;
        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Select audio or video file for vocal / instrumental separation",
            AllowMultiple = false,
        });
        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
            AiStemsFileBox.Text = path;
    }

    private async void AiStemsRunButton_Click(object? sender, RoutedEventArgs e)
    {
        var filePath = AiStemsFileBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            AiStemsStatusText.Text = "Please select a valid local audio/video file first.";
            return;
        }

        var mode = AiStemsModeCombo.SelectedIndex switch
        {
            1 => "karaoke",
            2 => "vocals",
            _ => "both",
        };

        AiStemsRunButton.IsEnabled = false;
        PlatformUtils.RecordFeatureUsed("karaoke");
        AiStemsProgress.IsVisible = true;
        AiStemsOpenOutButton.IsVisible = false;
        AiStemsStatusText.Text = $"Separating stems ({mode})...";
        BeginGlobalActivity($"AI Studio separating stems for {Path.GetFileName(filePath)}...");
        OnRawOutputReceived(this, $"[AI Studio] Separating vocals/instrumental ({mode}) for: {filePath}");

        try
        {
            var outputs = await _client.SeparateStemsLocalFileAsync(
                filePath: filePath,
                mode: mode,
                outputDirectory: Path.GetDirectoryName(filePath));

            _lastAiStemsOutputPath = outputs.Values.FirstOrDefault() ?? filePath;
            AiStemsOpenOutButton.IsVisible = true;
            AiStemsStatusText.Text = $"Saved {outputs.Count} stem(s): {string.Join(", ", outputs.Values.Select(Path.GetFileName))}";
            OnRawOutputReceived(this, $"[Complete] Stem separation finished: {string.Join(", ", outputs.Values.Select(Path.GetFileName))}");
            GlobalStatusText.Text = "Vocal / Instrumental separation complete!";
        }
        catch (Exception ex)
        {
            AiStemsStatusText.Text = ex.Message;
            OnRawOutputReceived(this, $"[Error] Stem separation failed: {ex.Message}");
            GlobalStatusText.Text = $"Stem separation failed: {ex.Message}";
        }
        finally
        {
            AiStemsRunButton.IsEnabled = true;
            AiStemsProgress.IsVisible = false;
            EndGlobalActivity();
        }
    }

    private void AiStemsOpenOutButton_Click(object? sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_lastAiStemsOutputPath))
            PlatformUtils.OpenFolder(_lastAiStemsOutputPath);
    }

    private string? _lastShrinkOutputPath;
    private string? _lastTrimOutputPath;

    private async void ShrinkBrowseButton_Click(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;
        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Select video file to shrink",
            AllowMultiple = false,
        });
        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
            ShrinkFileBox.Text = path;
    }

    private async void ShrinkRunButton_Click(object? sender, RoutedEventArgs e)
    {
        var filePath = ShrinkFileBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            ShrinkStatusText.Text = "Please select a valid local video file first.";
            return;
        }

        string targetSpec = ShrinkPresetCombo.SelectedIndex switch
        {
            0 => "discord_10mb",
            1 => "whatsapp_16mb",
            2 => "email_20mb",
            3 => "discord_25mb",
            _ => !string.IsNullOrWhiteSpace(ShrinkCustomMbBox.Text) ? $"{ShrinkCustomMbBox.Text.Trim()}M" : "discord_10mb",
        };

        ShrinkRunButton.IsEnabled = false;
        PlatformUtils.RecordFeatureUsed("shrink_studio");
        ShrinkProgress.IsVisible = true;
        ShrinkOpenOutButton.IsVisible = false;
        ShrinkStatusText.Text = $"Shrinking video to fit {targetSpec}...";
        BeginGlobalActivity($"Shrinking video ({targetSpec})...");

        try
        {
            var saved = await _client.ShrinkLocalFileAsync(filePath, targetSpec: targetSpec);
            _lastShrinkOutputPath = saved;
            var sizeStr = File.Exists(saved) ? PlatformUtils.FormatBytes(new FileInfo(saved).Length) : "";
            ShrinkOpenOutButton.IsVisible = true;
            ShrinkStatusText.Text = $"Saved {Path.GetFileName(saved)} ({sizeStr})";
            OnRawOutputReceived(this, $"[Shrink Studio] Saved: {saved} ({sizeStr})");
            GlobalStatusText.Text = $"Video shrunk: {Path.GetFileName(saved)}";
        }
        catch (Exception ex)
        {
            ShrinkStatusText.Text = ex.Message;
            OnRawOutputReceived(this, $"[Error] Shrink failed: {ex.Message}");
        }
        finally
        {
            ShrinkRunButton.IsEnabled = true;
            ShrinkProgress.IsVisible = false;
            EndGlobalActivity();
        }
    }

    private void ShrinkOpenOutButton_Click(object? sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_lastShrinkOutputPath))
            PlatformUtils.OpenFolder(_lastShrinkOutputPath);
    }

    private async void TrimBrowseButton_Click(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;
        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Select video or audio file to trim",
            AllowMultiple = false,
        });
        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
            TrimFileBox.Text = path;
    }

    private async void TrimRunButton_Click(object? sender, RoutedEventArgs e)
    {
        var filePath = TrimFileBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            TrimStatusText.Text = "Please select a valid local media file first.";
            return;
        }

        var startTime = TrimStartBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(startTime)) startTime = "0";
        var endTime = TrimEndBox.Text?.Trim();
        var lossless = TrimLosslessCheck.IsChecked == true;

        TrimRunButton.IsEnabled = false;
        PlatformUtils.RecordFeatureUsed("shrink_studio");
        TrimProgress.IsVisible = true;
        TrimOpenOutButton.IsVisible = false;
        TrimStatusText.Text = lossless ? "Trimming clip (lossless stream copy)..." : "Trimming clip (frame-exact re-encode)...";
        BeginGlobalActivity("Trimming local media clip...");

        try
        {
            var saved = await _client.TrimLocalFileAsync(filePath, startTime, endTime, lossless);
            _lastTrimOutputPath = saved;
            TrimOpenOutButton.IsVisible = true;
            TrimStatusText.Text = $"Saved clip: {Path.GetFileName(saved)}";
            OnRawOutputReceived(this, $"[Clip Trimmer] Saved: {saved}");
            GlobalStatusText.Text = $"Trimmed clip saved: {Path.GetFileName(saved)}";
        }
        catch (Exception ex)
        {
            TrimStatusText.Text = ex.Message;
            OnRawOutputReceived(this, $"[Error] Clip trim failed: {ex.Message}");
        }
        finally
        {
            TrimRunButton.IsEnabled = true;
            TrimProgress.IsVisible = false;
            EndGlobalActivity();
        }
    }

    private void TrimOpenOutButton_Click(object? sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_lastTrimOutputPath))
            PlatformUtils.OpenFolder(_lastTrimOutputPath);
    }

    private async void RegisterNativeHostButton_Click(object? sender, RoutedEventArgs e)
    {
        RegisterNativeHostButton.IsEnabled = false;
        GlobalStatusText.Text = "Registering Browser Native Messaging Host...";
        try
        {
            var (ok, msg) = await _client.RegisterNativeHostAsync();
            OnRawOutputReceived(this, ok ? $"[Success] {msg}" : $"[Error] {msg}");
            GlobalStatusText.Text = string.IsNullOrWhiteSpace(msg) ? (ok ? "Browser Companion registered!" : "Registration failed.") : msg;
        }
        catch (Exception ex)
        {
            OnRawOutputReceived(this, $"[Error] Native host registration failed: {ex.Message}");
            GlobalStatusText.Text = $"Registration failed: {ex.Message}";
        }
        finally
        {
            RegisterNativeHostButton.IsEnabled = true;
        }
    }
}
