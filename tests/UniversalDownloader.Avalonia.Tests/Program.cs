using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System;
using System.Collections.Generic;
using System.Linq;
using UniversalDownloader.Avalonia;
using UniversalDownloader.Core;

namespace UniversalDownloader.Avalonia.Tests;

internal static class Program
{
    private static readonly string[] DisallowedIconGlyphs = ["🚀", "✨", "⚡", "📋", "✂️", "☁️", "📲", "⬇"];

    private static int Main()
    {
        Console.WriteLine("=== UniversalDownloader.Avalonia Headless UI Tests ===");

        AppBuilder.Configure<App>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions())
            .SetupWithoutStarting();

        var isolatedSettingsDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"ud_ui_test_cfg_{Guid.NewGuid():N}");
        System.IO.Directory.CreateDirectory(isolatedSettingsDir);
        UserSettings.SettingsPathOverride = System.IO.Path.Combine(isolatedSettingsDir, "settings.json");

        try
        {
        int passed = 0;
        int failed = 0;

        void Run(string name, Action body)
        {
            try
            {
                body();
                Console.WriteLine($"  [PASS] {name}");
                passed++;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"  [FAIL] {name}: {ex}");
                failed++;
            }
        }

        Run("Localization covers every English key in Arabic without blank values", () =>
        {
            AssertTrue(Localization.EnglishStrings.Count > 100, "Expected 100+ localized strings");
            var missing = Localization.EnglishStrings.Keys
                .Where(k => !Localization.ArabicStrings.TryGetValue(k, out var arVal) || string.IsNullOrWhiteSpace(arVal))
                .ToList();
            AssertTrue(missing.Count == 0, $"Missing/blank Arabic localization keys: {string.Join(", ", missing)}");
            AssertEqual("Nord Frost", Localization.Get("en", "ThemeNord"));
            AssertEqual("نورد الجليدي", Localization.Get("ar", "ThemeNord"));
        });

        Run("MainWindow constructs in headless mode, starts Maximized, and uses vector SVG resources", () =>
        {
            var win = new MainWindow
            {
                SuppressSaveOnCloseForTest = true
            };
            try
            {
                AssertEqual(WindowState.Maximized, win.WindowState);
                AssertTrue(win.TryFindResource("SparkleIcon", out var res) && res is Geometry, "Expected SparkleIcon Geometry resource");
                AssertTrue(win.TryFindResource("DownloadArrowIcon", out var dlRes) && dlRes is Geometry, "Expected DownloadArrowIcon Geometry resource");

                win.ApplyTemplate();

                var toolbarIcons = win.WhatsNewToolbarButton.GetLogicalDescendants().OfType<PathIcon>().ToList();
                var authorIcons = win.AuthorWhatsNewButton.GetLogicalDescendants().OfType<PathIcon>().ToList();
                AssertTrue(toolbarIcons.Count == 1, $"Expected PathIcon inside WhatsNewToolbarButton, found {toolbarIcons.Count}");
                AssertTrue(authorIcons.Count == 1, $"Expected PathIcon inside AuthorWhatsNewButton, found {authorIcons.Count}");
                AssertNoDisallowedIconGlyphs(win, "MainWindow");

                AssertTrue(!win.ProfilePicButton.IsVisible && !win.CoverImageButton.IsVisible, "Profile & Cover buttons must be hidden when URL is empty");
                win.UrlTextBox.Text = "https://www.youtube.com/watch?v=dQw4w9WgXcQ";
                Dispatcher.UIThread.RunJobs();
                AssertTrue(!win.ProfilePicButton.IsVisible && !win.CoverImageButton.IsVisible, "Profile & Cover buttons must remain hidden for non-profile YouTube video URL");
                win.UrlTextBox.Text = "https://www.facebook.com/reel/123456";
                Dispatcher.UIThread.RunJobs();
                AssertTrue(!win.ProfilePicButton.IsVisible && !win.CoverImageButton.IsVisible, "Profile & Cover buttons must remain hidden for Facebook reel URL");
                win.UrlTextBox.Text = "https://www.facebook.com/zuck";
                Dispatcher.UIThread.RunJobs();
                AssertTrue(win.ProfilePicButton.IsVisible && win.CoverImageButton.IsVisible, "Profile & Cover buttons must appear for Facebook profile/page URL");
                win.UrlTextBox.Text = "https://www.facebook.com/pages/NASA/123456";
                Dispatcher.UIThread.RunJobs();
                AssertTrue(win.ProfilePicButton.IsVisible && win.CoverImageButton.IsVisible, "Profile & Cover buttons must appear for Facebook /pages/ URL");
                win.UrlTextBox.Text = string.Empty;
                Dispatcher.UIThread.RunJobs();
                AssertTrue(!win.ProfilePicButton.IsVisible && !win.CoverImageButton.IsVisible, "Profile & Cover buttons must hide again when URL is cleared");

                AssertEqual(global::Avalonia.Media.TextWrapping.Wrap, win.UpdateBannerMessage.TextWrapping);
                AssertEqual(global::Avalonia.Media.TextTrimming.None, win.UpdateBannerMessage.TextTrimming);
                AssertTrue(win.UpdateBannerMessage.Text!.Contains("available", StringComparison.OrdinalIgnoreCase), "Update banner default text shows full word 'available'");

                AssertTrue(!win.ClipPlayerCard.IsVisible, "ClipPlayerCard hidden when Whole Video mode active");
                win.ClipModeCheck.IsChecked = true;
                Dispatcher.UIThread.RunJobs();
                AssertTrue(win.ClipPlayerCard.IsVisible, "ClipPlayerCard opens when ClipModeCheck enabled");
                win.ClipRangeSliderControl.SetBoundsAndRange(300, 30, 120);
                var cardStack = (StackPanel)win.ClipPlayerCard.Child!;
                int viewportIdx = cardStack.Children.IndexOf(win.ClipPreviewViewport);
                int sliderIdx = cardStack.Children.IndexOf(win.ClipRangeSliderControl);
                AssertTrue(viewportIdx >= 0 && sliderIdx > viewportIdx, $"ClipPreviewViewport (idx={viewportIdx}) must appear directly above ClipRangeSliderControl (idx={sliderIdx}) inside ClipPlayerCard");
                AssertTrue(win.ClipPreviewFrameImage.IsVisible && win.ClipPlayerHudTimeBadge.IsVisible && win.ClipOverlayPlayButton.IsVisible, "Inline clip player HUD and image controls must exist");
                AssertTrue(Math.Abs(win.ClipVolumeSlider.Value - 85.0) < 0.01, "ClipVolumeSlider exists with default 85% volume");
                AssertTrue(win.ClipFullscreenButton.IsEnabled && win.ClipTransportFullscreenButton.IsEnabled && win.ClipViewportMuteButton.IsEnabled && win.ClipMuteButton.IsEnabled && win.ClipBack5Button.IsEnabled && win.ClipForward5Button.IsEnabled && win.ClipLoopButton.IsEnabled, "Clip player fullscreen, mute, skip, and loop buttons must exist");
                AssertTrue(win.MiniPlayerFullscreenButton.IsEnabled && win.MiniPlayerMuteButton.IsEnabled && win.MiniPlayerBack10Button.IsEnabled && win.MiniPlayerForward10Button.IsEnabled, "History MiniPlayer fullscreen, mute, and skip buttons must exist");
                AssertTrue(win.StreamsMiniPlayerFullscreenButton.IsEnabled && win.StreamsMiniPlayerMuteButton.IsEnabled && win.StreamsMiniPlayerBack10Button.IsEnabled && win.StreamsMiniPlayerForward10Button.IsEnabled, "Streams MiniPlayer fullscreen, mute, and skip buttons must exist");
                AssertTrue(win.FindResource("PlayArrowIcon") != null, "PlayArrowIcon vector resource must exist for mini-players");
                win.EnterFullscreenClipPlayer();
                Dispatcher.UIThread.RunJobs();
                AssertTrue(win.ClipFullscreenOverlay.IsVisible, "EnterFullscreenClipPlayer opens ClipFullscreenOverlay");
                AssertTrue(!win.MainWorkspaceRoot.IsVisible, "MainWorkspaceRoot hides during fullscreen so background tabs do not lag layout");
                AssertTrue(win.ClipFullscreenOverlay.Focusable, "ClipFullscreenOverlay must be Focusable");
                AssertTrue(win.HandlePlayerKeyShortcut(Key.Space, KeyModifiers.None, win.FullscreenExitButton), "Space while focused on FullscreenExitButton must toggle Play/Pause instead of exiting fullscreen");
                Dispatcher.UIThread.RunJobs();
                AssertTrue(win.ClipFullscreenOverlay.IsVisible, "Space in fullscreen must NOT exit ClipFullscreenOverlay");
                win.ExitFullscreenPlayer();
                Dispatcher.UIThread.RunJobs();
                AssertTrue(!win.ClipFullscreenOverlay.IsVisible, "ExitFullscreenPlayer closes ClipFullscreenOverlay");
                AssertTrue(win.MainWorkspaceRoot.IsVisible, "MainWorkspaceRoot restores when exiting fullscreen");
                AssertTrue(win.HandlePlayerKeyShortcut(Key.Space, KeyModifiers.None, win.ClipFullscreenButton), "Space while focused on ClipFullscreenButton must toggle Play/Pause instead of opening fullscreen");
                Dispatcher.UIThread.RunJobs();
                AssertTrue(!win.ClipFullscreenOverlay.IsVisible, "Space on ClipFullscreenButton must NOT toggle fullscreen");
                AssertTrue(win.ClipCenterSpinnerBadge.Child is DualRingSpinner && win.FullscreenCenterSpinnerBadge.Child is DualRingSpinner, "Inline and fullscreen center spinner badges must use DualRingSpinner");
                AssertTrue(win.ClipPreviewViewport.Focusable, "ClipPreviewViewport must be Focusable for keyboard player shortcuts");
                AssertEqual("Auto (Smooth)", win.ClipPreviewQualityCombo.SelectedItem?.ToString());
                AssertEqual("Auto (Smooth)", win.FullscreenQualityCombo.SelectedItem?.ToString());

                // Exercise keyboard shortcuts while ClipPlayerCard is active
                win.ClipRangeSliderControl.SetBoundsAndRange(300, 10, 200);
                win.ClipRangeSliderControl.PlaybackPosition = 30.0;
                AssertTrue(!win.HandlePlayerKeyShortcut(Key.Right, KeyModifiers.None, win.UrlTextBox), "Typing in a TextBox must never trigger player Right Arrow seek shortcut");
                AssertTrue(win.HandlePlayerKeyShortcut(Key.Right, KeyModifiers.None, win.ClipPreviewViewport), "Right Arrow seeks +5s on ClipPlayer");
                AssertTrue(win.ClipCenterSpinnerBadge.IsVisible && win.ClipFrameBusyBadge.IsVisible, "Seeking/scrubbing while paused immediately shows DualRingSpinner without delay");
                AssertTrue(Math.Abs((win.ClipRangeSliderControl.PlaybackPosition ?? 0) - 35.0) < 0.1, "Right Arrow advances position from 30s to 35s");
                AssertTrue(win.HandlePlayerKeyShortcut(Key.Left, KeyModifiers.None, win.ClipPreviewViewport), "Left Arrow seeks -5s on ClipPlayer");
                AssertTrue(Math.Abs((win.ClipRangeSliderControl.PlaybackPosition ?? 0) - 30.0) < 0.1, "Left Arrow rewinds position from 35s back to 30s");
                AssertTrue(win.HandlePlayerKeyShortcut(Key.L, KeyModifiers.None, win.ClipPreviewViewport), "L key seeks +10s on ClipPlayer");
                AssertTrue(Math.Abs((win.ClipRangeSliderControl.PlaybackPosition ?? 0) - 40.0) < 0.1, "L key advances position from 30s to 40s");
                AssertTrue(win.HandlePlayerKeyShortcut(Key.J, KeyModifiers.None, win.ClipPreviewViewport), "J key seeks -10s on ClipPlayer");
                AssertTrue(Math.Abs((win.ClipRangeSliderControl.PlaybackPosition ?? 0) - 30.0) < 0.1, "J key rewinds position from 40s to 30s");

                AssertTrue(win.HandlePlayerKeyShortcut(Key.M, KeyModifiers.None, win.ClipPreviewViewport), "M key toggles mute");
                AssertTrue(Math.Abs(win.ClipVolumeSlider.Value - 0.0) < 0.1, "M key sets ClipVolumeSlider to 0");
                AssertTrue(win.HandlePlayerKeyShortcut(Key.M, KeyModifiers.None, win.ClipPreviewViewport), "Second M key restores volume");
                AssertTrue(Math.Abs(win.ClipVolumeSlider.Value - 85.0) < 0.1, "Second M key restores saved volume 85%");
                AssertTrue(win.HandlePlayerKeyShortcut(Key.Up, KeyModifiers.None, win.ClipPreviewViewport), "Up Arrow steps volume +5%");
                AssertTrue(Math.Abs(win.ClipVolumeSlider.Value - 90.0) < 0.1, "Up Arrow updates ClipVolumeSlider from 85 to 90");
                AssertTrue(win.HandlePlayerKeyShortcut(Key.Down, KeyModifiers.None, win.ClipPreviewViewport), "Down Arrow steps volume -5%");
                AssertTrue(Math.Abs(win.ClipVolumeSlider.Value - 85.0) < 0.1, "Down Arrow updates ClipVolumeSlider back to 85");

                // Tray / minimize restore keeps full Maximized size instead of resetting to Normal
                win.WindowState = WindowState.Minimized;
                win.RestoreAndActivateWindow();
                Dispatcher.UIThread.RunJobs();
                AssertEqual(WindowState.Maximized, win.WindowState);

                // QuickLogListBox local scroll & BringIntoView guard keep DownloadTabScrollViewer at top (Offset.Y == 0)
                win.DownloadTabScrollViewer.Offset = new Vector(0, 0);
                for (int i = 0; i < 60; i++)
                {
                    win.OnRawOutputReceived(win, $"[Info] Background log line {i}");
                }
                win.FlushPendingLogs();
                MainWindow.ScrollListBoxToEndLocally(win.QuickLogListBox);
                win.QuickLogListBox.RaiseEvent(new RequestBringIntoViewEventArgs
                {
                    RoutedEvent = Control.RequestBringIntoViewEvent,
                    TargetObject = win.QuickLogListBox,
                });
                Dispatcher.UIThread.RunJobs();
                AssertTrue(Math.Abs(win.DownloadTabScrollViewer.Offset.Y) < 0.5, "QuickLogListBox updates must not scroll DownloadTabScrollViewer to the bottom");

                // PrewarmThumbnails skips remote URLs and non-existent local files cleanly off UI thread
                HistoryThumbnailConverter.PrewarmThumbnails(new[]
                {
                    new UniversalDownloader.Core.Models.HistoryRecordModel { PrimaryFilepath = "https://example.com/a.mp4", ThumbnailUrl = "https://example.com/thumb.jpg" },
                    new UniversalDownloader.Core.Models.HistoryRecordModel { PrimaryFilepath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "missing_ud_file_12345.mp4") },
                });

                AssertTrue(win.HandlePlayerKeyShortcut(Key.R, KeyModifiers.None, win.ClipPreviewViewport), "R key toggles loop mode");
                AssertEqual("Loop: ON", win.ClipLoopText.Text);
                AssertTrue(win.ClipSpeedButton.IsEnabled && win.FullscreenSpeedButton.IsEnabled, "Playback speed buttons must exist on both inline and fullscreen bars");
                AssertEqual("1x", win.ClipSpeedText.Text);
                AssertTrue(win.HandlePlayerKeyShortcut(Key.OemCloseBrackets, KeyModifiers.None, win.ClipPreviewViewport), "] key increases playback speed");
                Dispatcher.UIThread.RunJobs();
                AssertEqual("1.25x", win.ClipSpeedText.Text);
                AssertEqual("1.25x", win.FullscreenSpeedText.Text);
                AssertTrue(win.ClipViewportToastBadge.IsVisible && win.ClipViewportToastText.Text == "Speed 1.25x", "HUD toast shows feedback for speed change");
                AssertTrue(win.HandlePlayerKeyShortcut(Key.OemOpenBrackets, KeyModifiers.None, win.ClipPreviewViewport), "[ key decreases playback speed back to 1x");
                Dispatcher.UIThread.RunJobs();
                AssertEqual("1x", win.ClipSpeedText.Text);
                AssertTrue(win.HandlePlayerKeyShortcut(Key.I, KeyModifiers.None, win.ClipPreviewViewport), "I key sets Clip Start = current playhead");
                AssertTrue(Math.Abs(win.ClipRangeSliderControl.StartValue - 30.0) < 0.1, "I key updates Clip Start to 30s");
                AssertTrue(win.HandlePlayerKeyShortcut(Key.F, KeyModifiers.None, win.ClipPreviewViewport), "F key opens Fullscreen");
                Dispatcher.UIThread.RunJobs();
                AssertTrue(win.ClipFullscreenOverlay.IsVisible, "F key opens ClipFullscreenOverlay");
                AssertTrue(win.FullscreenTopBar.IsVisible && win.FullscreenBottomBar.IsVisible, "Fullscreen top and bottom HUD bars show immediately when entering fullscreen");
                AssertTrue(win.HandlePlayerKeyShortcut(Key.Escape, KeyModifiers.None, win.ClipFullscreenOverlay), "Escape key exits Fullscreen");
                Dispatcher.UIThread.RunJobs();
                AssertTrue(!win.ClipFullscreenOverlay.IsVisible, "Escape closes ClipFullscreenOverlay");

                win.ClipPreviewQualityCombo.SelectedItem = "720p";
                Dispatcher.UIThread.RunJobs();
                AssertEqual("720p", win.FullscreenQualityCombo.SelectedItem?.ToString());
                AssertTrue(Application.Current != null && Application.Current.Styles.Count >= 2, "App styles include FluentTheme and global pointerover Hand cursor styles");
                AssertTrue(win.HistoryClearButton.IsVisible && win.HistoryClearButton.IsEnabled, "HistoryClearButton is visible and enabled");

                win.StartTimeBox.Text = "00:30";
                win.EndTimeBox.Text = "02:00";
                Dispatcher.UIThread.RunJobs();
                AssertTrue(win.ClipModeCheck.IsChecked == true, "Typing clip times keeps ClipMode active");
                win.ClipModeCheck.IsChecked = false;
                Dispatcher.UIThread.RunJobs();
                AssertTrue(!win.ClipPlayerCard.IsVisible, "Unchecking ClipModeCheck hides ClipPlayerCard");
                AssertEqual(string.Empty, win.StartTimeBox.Text ?? string.Empty);
                AssertEqual(string.Empty, win.EndTimeBox.Text ?? string.Empty);

                // Progress updates replace 'Extracting...' status, compute fallback speed when omitted, and populate LiveBandwidthGraph
                win.LiveBandwidthGraph.Reset();
                win.StatusLabel.Text = "Extracting media streams and stream metadata...";
                win.OnProgressChanged(win, new UniversalDownloader.Core.Models.DownloadProgressEvent
                {
                    DownloadedBytes = 2 * 1024 * 1024,
                    TotalBytes = 4 * 1024 * 1024,
                    Percent = 50.0,
                    Speed = null,
                    Eta = null,
                });
                Dispatcher.UIThread.RunJobs();
                AssertTrue(win.StatusLabel.Text!.StartsWith("Downloading media", StringComparison.Ordinal), "Progress event transitions StatusLabel to Downloading");
                AssertTrue(!win.DetailsLabel.Text!.Contains("Calculating", StringComparison.OrdinalIgnoreCase), "DetailsLabel never stays stuck on Calculating...");
                AssertTrue(win.LiveBandwidthGraph.SampleCount >= 1 && win.LiveBandwidthGraph.CurrentSpeed > 0, "LiveBandwidthGraph receives non-zero fallback bandwidth sample immediately");

                var infoIcons = win.GetLogicalDescendants()
                    .OfType<PathIcon>()
                    .Where(p => p.Classes.Contains("info-icon"))
                    .ToList();
                AssertTrue(infoIcons.Count >= 30, $"Expected >= 30 rich (i) info icons across MainWindow, found {infoIcons.Count}");
                foreach (var icon in infoIcons)
                {
                    var tip = ToolTip.GetTip(icon)?.ToString();
                    AssertTrue(!string.IsNullOrWhiteSpace(tip) && tip!.Length >= 15, "Every info-icon must provide a rich tooltip description");
                }
            }
            finally
            {
                win.ForceExit();
                win.Close();
            }
        });

        Run("MainWindow language switching updates FlowDirection, ThemeComboBox labels, and preserves selection", () =>
        {
            var win = new MainWindow
            {
                SuppressSaveOnCloseForTest = true
            };
            try
            {
                win.ApplyLanguage("en");
                win.ThemeComboBox.SelectedIndex = 2; // Nord Frost
                AssertEqual("Nord Frost", win.ThemeNordItem.Content?.ToString());

                win.ApplyLanguage("ar");
                AssertEqual(global::Avalonia.Media.FlowDirection.RightToLeft, win.FlowDirection);
                AssertEqual(2, win.ThemeComboBox.SelectedIndex);
                AssertSame(win.ThemeNordItem, win.ThemeComboBox.SelectedItem);
                AssertEqual("نورد الجليدي", win.ThemeNordItem.Content?.ToString());
                AssertEqual("EN", win.LanguageToggleButton.Content?.ToString());

                win.ApplyLanguage("en");
                AssertEqual(global::Avalonia.Media.FlowDirection.LeftToRight, win.FlowDirection);
                AssertEqual(2, win.ThemeComboBox.SelectedIndex);
                AssertEqual("Nord Frost", win.ThemeNordItem.Content?.ToString());
                AssertEqual("عربي", win.LanguageToggleButton.Content?.ToString());
            }
            finally
            {
                win.ForceExit();
                win.Close();
            }
        });

        Run("ChangeLogWindow renders EN and AR with PathIcon SVGs and no emoji glyphs", () =>
        {
            var enWin = new ChangeLogWindow("5.4.0", isArabic: false);
            var arWin = new ChangeLogWindow("5.4.0", isArabic: true);
            try
            {
                AssertEqual(global::Avalonia.Media.FlowDirection.LeftToRight, enWin.FlowDirection);
                AssertEqual(global::Avalonia.Media.FlowDirection.RightToLeft, arWin.FlowDirection);
                AssertEqual("v5.4.0", enWin.VersionBadgeText.Text);
                AssertTrue(enWin.ChangelogRawText.Text!.Contains("[5.4.0]"), "Expected CHANGELOG.md [5.4.0] section to load");
                AssertTrue(!enWin.ReleaseSummaryTitle.Text!.Contains("⚡"), "English ReleaseSummaryTitle must not contain text emoji");
                AssertTrue(!arWin.ReleaseSummaryTitle.Text!.Contains("⚡"), "Arabic ReleaseSummaryTitle must not contain text emoji");

                var enPathIcons = enWin.GetLogicalDescendants().OfType<PathIcon>().ToList();
                AssertTrue(enPathIcons.Count >= 6, $"Expected >= 6 SVG PathIcons in ChangeLogWindow, found {enPathIcons.Count}");
                AssertNoDisallowedIconGlyphs(enWin, "ChangeLogWindow (EN)");
                AssertNoDisallowedIconGlyphs(arWin, "ChangeLogWindow (AR)");
            }
            finally
            {
                enWin.Close();
                arWin.Close();
            }
        });

        Run("All secondary Avalonia dialogs construct cleanly without XAML or binding errors", () =>
        {
            var windows = new List<Window>
            {
                new BackupSyncWindow(new UserSettings(), System.IO.Path.GetTempPath(), isArabic: false),
                new BackupSyncWindow(new UserSettings(), System.IO.Path.GetTempPath(), isArabic: true),
                new BrowserLoginWindow("https://www.youtube.com", "ar"),
                new CookiesHelperWindow("https://www.facebook.com"),
                new DropZoneWindow(),
                new ImageViewerWindow(string.Empty, "Preview", isArabic: true),
                new LogWindow(),
                new QuickDownloadWindow(),
                new RefreshUrlWindow("https://example.com/file.mp4", "Sample", 1024),
                new RulesWindow(isArabic: false),
                new RulesWindow(isArabic: true),
                new ShareQrWindow(string.Empty, isArabic: false)
            };

            try
            {
                foreach (var w in windows)
                {
                    w.ApplyTemplate();
                    AssertNoDisallowedIconGlyphs(w, w.GetType().Name);
                }

                var arRules = windows.OfType<RulesWindow>().Last();
                AssertEqual(global::Avalonia.Media.FlowDirection.RightToLeft, arRules.FlowDirection);
            }
            finally
            {
                foreach (var w in windows)
                {
                    w.Close();
                }
            }
        });

        Run("BandwidthGraphControl tracks samples, rolling 50-sample window, peak speed, and Reset()", () =>
        {
            var graph = new BandwidthGraphControl();
            AssertEqual(0, graph.SampleCount);
            AssertEqual(0.0, graph.CurrentSpeed);
            AssertEqual(1024.0 * 1024.0, graph.PeakSpeed);

            graph.AddSample(-500);
            AssertEqual(1, graph.SampleCount);
            AssertEqual(0.0, graph.CurrentSpeed);

            graph.AddSample(1_500_000);
            graph.AddSample(3_000_000);
            AssertEqual(3, graph.SampleCount);
            AssertEqual(3_000_000.0, graph.CurrentSpeed);
            AssertEqual(3_000_000.0, graph.PeakSpeed);

            for (int i = 0; i < 60; i++)
            {
                graph.AddSample(500_000 + i * 1000);
            }
            AssertEqual(50, graph.SampleCount);
            AssertTrue(graph.CurrentSpeed > 500_000, "CurrentSpeed tracks latest added sample");
            AssertEqual(1024.0 * 1024.0, graph.PeakSpeed);

            graph.Reset();
            AssertEqual(0, graph.SampleCount);
            AssertEqual(0.0, graph.CurrentSpeed);
            AssertEqual(1024.0 * 1024.0, graph.PeakSpeed);
        });

        Run("ClipRangeSlider and DualRingSpinner enforce bounds and styling defaults cleanly", () =>
        {
            var slider = new ClipRangeSlider();
            slider.SetBoundsAndRange(0.2, -10.0, 5.0);
            AssertEqual(1.0, slider.Maximum);
            AssertEqual(0.0, slider.StartValue);
            AssertEqual(1.0, slider.EndValue);

            slider.SetBoundsAndRange(120.0, 40.0, 15.0);
            AssertEqual(120.0, slider.Maximum);
            AssertEqual(40.0, slider.StartValue);
            AssertEqual(40.0, slider.EndValue);

            slider.PlaybackPosition = 42.5;
            AssertEqual(42.5, slider.PlaybackPosition);

            var spinner = new DualRingSpinner
            {
                Width = 36,
                Height = 36,
                OuterBrush = global::Avalonia.Media.Brushes.Cyan,
                InnerBrush = global::Avalonia.Media.Brushes.Indigo,
            };
            AssertTrue(!spinner.IsHitTestVisible, "DualRingSpinner is non-hit-testable overlay");
            AssertEqual(36.0, spinner.Width);
        });

        Run("MainWindow download lifecycle, BuildOptionsFromUi, Theme switching, and Queue work end-to-end", () =>
        {
            var win = new MainWindow
            {
                SuppressSaveOnCloseForTest = true
            };
            try
            {
                win.ApplyLanguage("en");

                // Verify all 6 theme presets apply without exceptions
                for (int idx = 0; idx <= 5; idx++)
                {
                    win.ThemeComboBox.SelectedIndex = idx;
                    Dispatcher.UIThread.RunJobs();
                    AssertEqual(idx, win.ThemeComboBox.SelectedIndex);
                }

                // Verify BuildOptionsFromUi mirrors control state accurately
                win.KeepMetadataCheck.IsChecked = true;
                win.SponsorBlockCheck.IsChecked = true;
                win.CleanFilenamesCheck.IsChecked = true;
                win.OrganizeComboBox.SelectedIndex = 2; // date
                win.FragmentsNumeric.Value = 6;
                win.ClipModeCheck.IsChecked = true;
                win.StartTimeBox.Text = "00:15";
                win.EndTimeBox.Text = "00:45";
                Dispatcher.UIThread.RunJobs();

                var built = win.BuildOptionsFromUi();
                AssertTrue(built.KeepMetadata == true, "BuildOptionsFromUi preserves KeepMetadata");
                AssertEqual("sponsor,intro,outro,selfpromo", built.SponsorBlockRemove);
                AssertTrue(built.CleanFilenames, "BuildOptionsFromUi preserves CleanFilenames");
                AssertEqual("date", built.Organize);
                AssertEqual(6, built.ConcurrentFragments);
                AssertEqual("00:15", built.StartTime);
                AssertEqual("00:45", built.EndTime);

                // Verify Status -> Progress -> Completion -> Failure state transitions
                win.LiveBandwidthGraph.Reset();
                win.OnStatusChanged(win, "Processing media stream merge...");
                Dispatcher.UIThread.RunJobs();
                AssertTrue(win.DownloadProgressBar.IsIndeterminate, "Processing status turns progress bar indeterminate");
                AssertEqual("Processing media stream merge...", win.StatusLabel.Text);

                win.OnProgressChanged(win, new UniversalDownloader.Core.Models.DownloadProgressEvent
                {
                    DownloadedBytes = 3 * 1024 * 1024,
                    TotalBytes = 6 * 1024 * 1024,
                    Percent = 50.0,
                    Speed = 1_500_000,
                    Eta = 2,
                });
                Dispatcher.UIThread.RunJobs();
                AssertTrue(!win.DownloadProgressBar.IsIndeterminate, "Live progress clears indeterminate state");
                AssertEqual(50.0, win.DownloadProgressBar.Value);
                AssertEqual("50.0%", win.PercentLabel.Text);
                AssertEqual("ETA: 00:02", win.EtaLabel.Text);

                win.OnDownloadCompleted(win, new UniversalDownloader.Core.Models.DownloadCompleteEvent
                {
                    Url = "https://example.com/clip.mp4",
                    Title = "Clip Demo",
                    Files = new List<string>()
                });
                Dispatcher.UIThread.RunJobs();
                AssertEqual(100.0, win.DownloadProgressBar.Value);
                AssertEqual("100%", win.PercentLabel.Text);
                AssertEqual("ETA: 00:00", win.EtaLabel.Text);
                AssertEqual("Download finished!", win.StatusLabel.Text);

                win.OnDownloadFailed(win, new UniversalDownloader.Core.Models.DownloadErrorEvent
                {
                    Url = "https://example.com/bad",
                    Error = "HTTP 403 Forbidden"
                });
                Dispatcher.UIThread.RunJobs();
                AssertEqual("Download failed", win.StatusLabel.Text);
                AssertTrue((win.GlobalStatusText.Text ?? string.Empty).Contains("HTTP 403 Forbidden", StringComparison.Ordinal), "GlobalStatusText displays error message");

                // Verify Queue addition & empty guard + Empty State toggle
                AssertTrue(win.QueueEmptyState.IsVisible, "Queue empty state visible when empty");
                int initialCount = win.QueueListBox.ItemCount;
                win.UrlTextBox.Text = "   ";
                win.AddToQueueButton_Click(win, new global::Avalonia.Interactivity.RoutedEventArgs());
                AssertEqual(initialCount, win.QueueListBox.ItemCount);

                win.UrlTextBox.Text = "https://www.youtube.com/watch?v=dQw4w9WgXcQ";
                win.AddToQueueButton_Click(win, new global::Avalonia.Interactivity.RoutedEventArgs());
                Dispatcher.UIThread.RunJobs();
                AssertEqual(initialCount + 1, win.QueueListBox.ItemCount);
                AssertTrue(!win.QueueEmptyState.IsVisible, "Queue empty state hides when item queued");

                // Verify Pause / Resume / Cancel transitions keep partial progress intact on Pause and reset on Cancel
                win.SetDownloading(true);
                win.OnProgressChanged(win, new UniversalDownloader.Core.Models.DownloadProgressEvent
                {
                    DownloadedBytes = 25 * 1024 * 1024,
                    TotalBytes = 100 * 1024 * 1024,
                    Percent = 25.0,
                    Speed = 2_000_000,
                    Eta = 38,
                });
                Dispatcher.UIThread.RunJobs();
                AssertTrue(win.PauseResumeButton.IsVisible, "Pause button visible during active download");
                AssertTrue(win.CancelButton.IsEnabled, "Cancel button enabled during active download");
                AssertEqual("Pause", win.PauseResumeButtonText.Text);

                win.PauseActiveDownload();
                win.ApplyPausedUiState();
                Dispatcher.UIThread.RunJobs();
                AssertTrue(win.PauseResumeButton.IsVisible, "Resume button stays visible while paused");
                AssertTrue(win.CancelButton.IsEnabled, "Cancel button stays enabled while paused");
                AssertEqual("Resume", win.PauseResumeButtonText.Text);
                AssertEqual(25.0, win.DownloadProgressBar.Value);
                AssertEqual(global::UniversalDownloader.Avalonia.Localization.Get("en", "DownloadPaused"), win.StatusLabel.Text);

                // Canceling while paused clears paused state and hides Pause/Resume
                win.CancelButton_Click(win, new global::Avalonia.Interactivity.RoutedEventArgs());
                Dispatcher.UIThread.RunJobs();
                AssertTrue(!win.PauseResumeButton.IsVisible, "Pause/Resume hidden after canceling paused download");
                AssertTrue(!win.CancelButton.IsEnabled, "Cancel disabled after canceling paused download");
                AssertEqual(global::UniversalDownloader.Avalonia.Localization.Get("en", "DownloadCanceled"), win.StatusLabel.Text);

                // Verify AI Subtitle Translator & Replacer controls & burn-in / localization state
                AssertTrue(win.AiSubMuxCheck.IsChecked == true, "Lossless soft-mux (-map -0:s) enabled by default");
                AssertTrue(win.AiSubBurnInCheck.IsChecked == false && !win.AiSubCoverBoxCheck.IsEnabled, "Cover-hardcoded disabled until Burn-in checked");
                win.AiSubBurnInCheck.IsChecked = true;
                Dispatcher.UIThread.RunJobs();
                AssertTrue(win.AiSubCoverBoxCheck.IsEnabled, "Cover-hardcoded enables when Burn-in is checked");
                win.ApplyLanguage("ar");
                Dispatcher.UIThread.RunJobs();
                AssertEqual(global::UniversalDownloader.Avalonia.Localization.Get("ar", "AiSubHeader"), win.AiSubHeader.Text);
                win.ApplyLanguage("en");
                Dispatcher.UIThread.RunJobs();

                // Verify V9.1.0 Collapsible Sidebar, 6-State Summary Dock, URL Validation/Batch, Audio Disable State, Profiles CRUD, and Unread/Dedup Notifications
                AssertTrue(!win.SidebarLogoImage.IsVisible || win.SidebarBorder.Width > 100, "Expanded sidebar shows logo");
                AssertTrue(win.HandleShellKeyShortcut(Key.B, KeyModifiers.Control), "Ctrl+B toggles sidebar collapse");
                Dispatcher.UIThread.RunJobs();
                AssertTrue(!win.SidebarBrandStack.IsVisible, "Collapsed sidebar hides brand text labels");
                AssertTrue(!win.SidebarLogoImage.IsVisible, "Collapsed sidebar hides oversized logo");
                AssertTrue(win.NavDownloadButton.Classes.Contains("nav-collapsed"), "Collapsed nav items get nav-collapsed class");
                AssertTrue(win.HandleShellKeyShortcut(Key.B, KeyModifiers.Control), "Second Ctrl+B expands sidebar back");
                Dispatcher.UIThread.RunJobs();
                AssertTrue(win.SidebarBrandStack.IsVisible && !win.NavDownloadButton.Classes.Contains("nav-collapsed"), "Expanded sidebar restores labels");

                win.SelectNavPage(8); // SettingsTab
                Dispatcher.UIThread.RunJobs();
                AssertTrue(win.NavSettingsButton.Classes.Contains("active"), "Settings nav pill active");
                AssertEqual("Settings", win.ActivePageTitleText.Text);

                win.SelectNavPage(10); // AboutTab
                Dispatcher.UIThread.RunJobs();
                AssertTrue(win.NavAboutButton.Classes.Contains("active"), "About nav pill active");
                AssertEqual("About", win.ActivePageTitleText.Text);

                win.SelectNavPage(0); // Back to Download
                Dispatcher.UIThread.RunJobs();
                AssertTrue(win.NavDownloadButton.Classes.Contains("active"), "Download nav pill active");

                // AudioOnly disables video quality/codec and highlights matching quality pill
                win.UpdateSingleVideoQualityPills(new[] { "1080p", "720p", "Audio Only (MP3)" });
                win.AudioOnlyCheck.IsChecked = true;
                win.AudioFormatComboBox.SelectedIndex = 3; // FLAC
                Dispatcher.UIThread.RunJobs();
                AssertTrue(!win.QualityComboBox.IsEnabled && !win.CodecComboBox.IsEnabled, "AudioOnly disables Video Quality and Codec selectors");
                var audioOpts = win.BuildOptionsFromUi();
                AssertTrue(audioOpts.AudioOnly, "AudioOnlyCheck enables AudioOnly in BuildOptionsFromUi");
                AssertEqual("flac", audioOpts.AudioFormat);
                AssertTrue((win.SummaryQualityValue.Text ?? "").Contains("FLAC", StringComparison.OrdinalIgnoreCase), "Summary updates to reflect Audio FLAC");
                var pills = ((System.Collections.Generic.IEnumerable<QualityPillViewModel>)win.SingleVideoQualitiesItems.ItemsSource!).ToList();
                AssertTrue(pills.Single(p => p.Label.Contains("Audio")).IsSelected, "Audio pill highlights when AudioOnly is checked");

                // Reset back to Video mode
                win.AudioOnlyCheck.IsChecked = false;
                Dispatcher.UIThread.RunJobs();
                AssertTrue(win.QualityComboBox.IsEnabled && win.CodecComboBox.IsEnabled, "Disabling AudioOnly re-enables Video Quality and Codec selectors");

                // Test URL validation banner (malformed vs multi-URL batch)
                win.UrlTextBox.Text = "htp://broken-url";
                Dispatcher.UIThread.RunJobs();
                AssertTrue(win.UrlValidationBanner.IsVisible && !win.BatchUrlsToQueueButton.IsVisible, "Malformed URL shows validation warning");
                win.UrlTextBox.Text = "https://example.com/a\nhttps://example.com/b";
                Dispatcher.UIThread.RunJobs();
                AssertTrue(win.UrlValidationBanner.IsVisible && win.BatchUrlsToQueueButton.IsVisible, "Multiple URLs surface batch Send to Queue button");

                // Test 6-state Dynamic Download Status Panel transitions
                win.SetDownloadVisualState(DownloadVisualState.Preparing, "Preparing download...", "Demo Video");
                Dispatcher.UIThread.RunJobs();
                AssertEqual(DownloadVisualState.Preparing, win.CurrentDownloadVisualState);
                AssertTrue(win.SummaryPreparingSpinner.IsVisible && win.SummaryLiveProgressBar.IsIndeterminate, "Preparing state shows spinner and indeterminate bar");
                AssertTrue(!win.DownloadButton.IsVisible, "Preparing hides DownloadButton to block duplicate submission");

                win.SetDownloading(true);
                win.OnProgressChanged(win, new UniversalDownloader.Core.Models.DownloadProgressEvent
                {
                    DownloadedBytes = 10 * 1024 * 1024,
                    TotalBytes = 40 * 1024 * 1024,
                    Percent = 25.0,
                    Speed = 1_500_000,
                    Eta = 20,
                });
                Dispatcher.UIThread.RunJobs();
                AssertEqual(DownloadVisualState.Downloading, win.CurrentDownloadVisualState);
                AssertEqual("25.0%", win.SummaryLivePercentText.Text);
                AssertEqual(25.0, win.SummaryLiveProgressBar.Value);
                AssertTrue(win.SummaryLiveProgressPanel.IsVisible && win.PauseResumeButton.IsVisible && win.CancelButton.IsVisible, "Downloading state shows live progress panel, Pause & Cancel buttons");

                win.ApplyPausedUiState();
                Dispatcher.UIThread.RunJobs();
                AssertEqual(DownloadVisualState.Paused, win.CurrentDownloadVisualState);
                AssertTrue(win.SummaryPausedIcon.IsVisible, "Paused state shows paused badge icon");

                win.OnDownloadCompleted(win, new UniversalDownloader.Core.Models.DownloadCompleteEvent
                {
                    Url = "https://example.com/demo.mp4",
                    Title = "Demo Finalized",
                    Files = new List<string>()
                });
                Dispatcher.UIThread.RunJobs();
                AssertEqual(DownloadVisualState.Completed, win.CurrentDownloadVisualState);
                AssertTrue(win.SummaryOpenFolderButton.IsVisible && win.SummaryResetButton.IsVisible, "Completed state reveals Open Folder & New Download actions");

                win.OnDownloadFailed(win, new UniversalDownloader.Core.Models.DownloadErrorEvent
                {
                    Url = "https://example.com/fail.mp4",
                    Error = "HTTP 403 Forbidden"
                });
                Dispatcher.UIThread.RunJobs();
                AssertEqual(DownloadVisualState.Failed, win.CurrentDownloadVisualState);
                AssertTrue(win.SummaryRetryButton.IsVisible && win.SummaryViewLogsButton.IsVisible, "Failed state reveals Retry & View Logs actions");

                win.SetDownloadVisualState(DownloadVisualState.Idle);
                Dispatcher.UIThread.RunJobs();
                AssertEqual(DownloadVisualState.Idle, win.CurrentDownloadVisualState);
                AssertTrue(win.DownloadButton.IsVisible && win.DownloadButton.IsEnabled && !win.CancelButton.IsVisible, "Idle state restores Download Now and hides Cancel");

                // Verify Deduplicated & Unread Notifications
                int beforeNotifs = win.UnreadNotificationCount;
                win.RecordAppNotification("Test Complete", "File ready", "#34D399");
                win.RecordAppNotification("Test Complete", "File ready", "#34D399"); // Deduplicated inside 1500ms window
                Dispatcher.UIThread.RunJobs();
                AssertEqual(beforeNotifs + 1, win.UnreadNotificationCount);
                AssertTrue(win.NotificationCountBadge.IsVisible, "Notification badge illuminates on unread notification");
                AssertTrue(win.StreamsEmptyState.IsVisible, "Streams empty state visible when empty");
                win.HistoryLoadingBar.IsVisible = false;
                win.HistoryListBox.ItemsSource = Array.Empty<UniversalDownloader.Core.Models.HistoryRecordModel>();
                win.UpdateEmptyStates();
                AssertTrue(win.HistoryEmptyState.IsVisible, "History empty state visible when empty");
                AssertTrue(win.SubscriptionsEmptyState.IsVisible, "Subscriptions empty state visible when empty");
            }
            finally
            {
                win.ForceExit();
                win.Close();
            }
        });

        Run("Program.BuildAvaloniaApp configures AfterSetup and Dispatcher uses a real platform impl", () =>
        {
            var builder = global::UniversalDownloader.Avalonia.Program.BuildAvaloniaApp();
            AssertTrue(builder != null, "BuildAvaloniaApp returned non-null AppBuilder");

            global::UniversalDownloader.Avalonia.Program.AttachDispatcherUnhandledExceptionHandler();
            global::UniversalDownloader.Avalonia.Program.AttachDispatcherUnhandledExceptionHandler();

            var implField = typeof(Dispatcher).GetField("_impl", global::System.Reflection.BindingFlags.NonPublic | global::System.Reflection.BindingFlags.Instance);
            var impl = implField?.GetValue(Dispatcher.UIThread);
            AssertTrue(impl != null && !string.Equals(impl.GetType().Name, "NullDispatcherImpl", StringComparison.Ordinal),
                $"Dispatcher.UIThread must not use NullDispatcherImpl (got {impl?.GetType().FullName ?? "null"})");
        });

        Run("Program single-instance protocol normalization and NamedPipe IPC handoff work end-to-end", () =>
        {
            AssertEqual(
                "https://www.youtube.com/watch?v=b1XLD0Ggkfs",
                global::UniversalDownloader.Avalonia.Program.NormalizeArgumentUrl("downloader://www.youtube.com/watch?v=b1XLD0Ggkfs"));
            AssertEqual(
                "https://youtu.be/b1XLD0Ggkfs",
                global::UniversalDownloader.Avalonia.Program.NormalizeArgumentUrl("udloader://https//youtu.be/b1XLD0Ggkfs"));
            AssertEqual(
                "open",
                global::UniversalDownloader.Avalonia.Program.NormalizeArgumentUrl("downloader://open"));
            AssertEqual(
                "https://www.youtube.com/watch?v=dQw4w9WgXcQ#mp3",
                global::UniversalDownloader.Avalonia.Program.NormalizeArgumentUrl("downloader://https://www.youtube.com/watch?v=dQw4w9WgXcQ#mp3"));
            AssertEqual(
                "https://www.tiktok.com/@u/video/123",
                global::UniversalDownloader.Avalonia.Program.NormalizeArgumentUrl("udloader://download?url=https%3A%2F%2Fwww.tiktok.com%2F%40u%2Fvideo%2F123"));

            AssertEqual("HUD", global::UniversalDownloader.Avalonia.Program.BuildIpcPayloadFromArgs(new[] { "--minimized", "--hud" }));
            AssertEqual("URL https://youtu.be/abc", global::UniversalDownloader.Avalonia.Program.BuildIpcPayloadFromArgs(new[] { "--lang", "udloader://https://youtu.be/abc" }));
            AssertEqual("URL https://www.youtube.com/watch?v=b1XLD0Ggkfs", global::UniversalDownloader.Avalonia.Program.BuildIpcPayloadFromArgs(new[] { "downloader://www.youtube.com/watch?v=b1XLD0Ggkfs" }));
            AssertEqual("OPEN", global::UniversalDownloader.Avalonia.Program.BuildIpcPayloadFromArgs(Array.Empty<string>()));

            // Verify SuppressSaveOnCloseForTest prevents theme changes (like cycling to Emerald) from clobbering saved preferences
            var persistedBefore = new UserSettings { ThemePreset = "nord" };
            persistedBefore.Save();
            var guardedWin = new MainWindow { SuppressSaveOnCloseForTest = true };
            try
            {
                AssertEqual(2, guardedWin.ThemeComboBox.SelectedIndex);
                guardedWin.ThemeComboBox.SelectedIndex = 5; // emerald
                Dispatcher.UIThread.RunJobs();
            }
            finally
            {
                guardedWin.Close();
            }
            AssertEqual("nord", UserSettings.Load().ThemePreset);

            // Verify real theme selection persists cleanly and reloads as the chosen theme
            var liveWin = new MainWindow { SuppressSaveOnCloseForTest = false };
            try
            {
                liveWin.ForceExit();
                liveWin.ThemeComboBox.SelectedIndex = 3; // cyberpunk
                Dispatcher.UIThread.RunJobs();
            }
            finally
            {
                liveWin.Close();
            }
            AssertEqual("cyberpunk", UserSettings.Load().ThemePreset);
            var reloadedWin = new MainWindow { SuppressSaveOnCloseForTest = true };
            try
            {
                AssertEqual(3, reloadedWin.ThemeComboBox.SelectedIndex);
            }
            finally
            {
                reloadedWin.Close();
            }

            var testPipe = $"UD_TestPipe_{Guid.NewGuid():N}";
            string? receivedLine = null;
            using var ready = new System.Threading.ManualResetEventSlim(false);
            var serverTask = System.Threading.Tasks.Task.Run(() =>
            {
                using var server = new System.IO.Pipes.NamedPipeServerStream(
                    testPipe,
                    System.IO.Pipes.PipeDirection.In,
                    1,
                    System.IO.Pipes.PipeTransmissionMode.Byte,
                    System.IO.Pipes.PipeOptions.Asynchronous);
                ready.Set();
                server.WaitForConnection();
                using var reader = new System.IO.StreamReader(server, System.Text.Encoding.UTF8);
                receivedLine = reader.ReadLine();
            });

            AssertTrue(ready.Wait(3000), "Named pipe test server started");
            bool sent = global::UniversalDownloader.Avalonia.Program.TryForwardToExistingInstance(
                new[] { "udloader://download?url=https%3A%2F%2Fexample.com%2Fmedia.mp4" },
                pipeName: testPipe,
                timeoutMs: 2000);
            AssertTrue(sent, "TryForwardToExistingInstance connected and wrote payload");
            AssertTrue(serverTask.Wait(3000), "Named pipe server received message");
            AssertEqual("URL https://example.com/media.mp4", receivedLine);
        });

        Run("UniversalDownloader.Setup: CLI parsing, headless SetupMainWindow navigation, and SetupEngine install/uninstall", () =>
        {
            // Verify default install directories never contain spaces
            var curUserDir = global::UniversalDownloader.Setup.Services.SetupPaths.GetDefaultInstallDirectory(global::UniversalDownloader.Setup.Services.InstallScope.CurrentUser);
            var allUsersDir = global::UniversalDownloader.Setup.Services.SetupPaths.GetDefaultInstallDirectory(global::UniversalDownloader.Setup.Services.InstallScope.AllUsers);
            if (OperatingSystem.IsWindows())
            {
                AssertTrue(!System.IO.Path.GetFileName(curUserDir).Contains(' '), $"CurrentUser folder must not contain spaces: {curUserDir}");
                AssertTrue(curUserDir.EndsWith("Universal-Media-Downloader", StringComparison.OrdinalIgnoreCase), $"Expected Universal-Media-Downloader suffix: {curUserDir}");
                AssertTrue(!System.IO.Path.GetFileName(allUsersDir).Contains(' '), $"AllUsers folder must not contain spaces: {allUsersDir}");
                AssertTrue(allUsersDir.EndsWith("Universal-Media-Downloader", StringComparison.OrdinalIgnoreCase), $"Expected Universal-Media-Downloader suffix: {allUsersDir}");
            }

            var parsed = global::UniversalDownloader.Setup.Services.SetupCliArguments.Parse(new[]
            {
                "--silent", "--auto-install", "--all-users", "--install-dir", @"C:\Apps\UD", "--no-desktop", "--no-protocols", "--no-native-messaging", "--lang", "ar", "--launch"
            });
            AssertTrue(parsed.Silent, "Silent parsed");
            AssertTrue(parsed.AutoInstall, "AutoInstall parsed");
            AssertEqual(global::UniversalDownloader.Setup.Services.InstallScope.AllUsers, parsed.Scope!.Value);
            AssertEqual(@"C:\Apps\UD", parsed.InstallDirectory);
            AssertTrue(parsed.CreateDesktopShortcut == false, "--no-desktop parsed");
            AssertTrue(parsed.RegisterProtocols == false, "--no-protocols parsed");
            AssertTrue(parsed.RegisterNativeMessaging == false, "--no-native-messaging parsed");
            AssertEqual("ar", parsed.Language);
            AssertTrue(parsed.LaunchAfterInstall == true, "--launch parsed");

            var setupWin = new global::UniversalDownloader.Setup.SetupMainWindow(
                new global::UniversalDownloader.Setup.Services.SetupCliArguments { Language = "en" },
                skipDetectForTest: true);
            try
            {
                setupWin.ApplyTemplate();
                AssertNoDisallowedIconGlyphs(setupWin, "SetupMainWindow");
                AssertTrue(setupWin.WelcomePage.IsVisible, "Starts on WelcomePage");
                AssertEqual(global::Avalonia.Media.FlowDirection.LeftToRight, setupWin.FlowDirection);

                // Toggle to Arabic & verify RTL + localized labels
                setupWin.ApplyLanguage(true);
                AssertEqual(global::Avalonia.Media.FlowDirection.RightToLeft, setupWin.FlowDirection);
                AssertEqual("English", setupWin.LangToggleButton.Content?.ToString());
                AssertEqual(global::Avalonia.Media.FlowDirection.LeftToRight, setupWin.InstallDirTextBox.FlowDirection);
                setupWin.ApplyLanguage(false);
                AssertEqual(global::Avalonia.Media.FlowDirection.LeftToRight, setupWin.FlowDirection);

                setupWin.NavigateToStep(global::UniversalDownloader.Setup.SetupMainWindow.WizardStep.Options);
                AssertTrue(setupWin.OptionsPage.IsVisible && !setupWin.WelcomePage.IsVisible, "Navigates to OptionsPage");

                // Switching between Current User and All Users must update default install directory
                setupWin.ScopeAllUsersRadio.IsChecked = true;
                Dispatcher.UIThread.RunJobs();
                AssertEqual(allUsersDir, setupWin.InstallDirTextBox.Text);

                setupWin.ScopeCurrentUserRadio.IsChecked = true;
                Dispatcher.UIThread.RunJobs();
                AssertEqual(curUserDir, setupWin.InstallDirTextBox.Text);

                // Custom directory must be preserved when toggling scope
                setupWin.InstallDirTextBox.Text = @"D:\CustomApps\UD";
                setupWin.ScopeAllUsersRadio.IsChecked = true;
                Dispatcher.UIThread.RunJobs();
                AssertEqual(@"D:\CustomApps\UD", setupWin.InstallDirTextBox.Text);

                setupWin.DesktopShortcutCheck.IsChecked = false;
                setupWin.NativeMessagingCheck.IsChecked = false;
                var uiOpts = setupWin.BuildOptionsFromUi(global::UniversalDownloader.Setup.Services.SetupMode.Install);
                AssertTrue(!uiOpts.CreateDesktopShortcut, "BuildOptionsFromUi reflects DesktopShortcutCheck");
                AssertTrue(!uiOpts.RegisterNativeMessaging, "BuildOptionsFromUi reflects NativeMessagingCheck");
                AssertTrue(!string.IsNullOrWhiteSpace(uiOpts.InstallDirectory), "Default install directory populated");

                var setupBuilder = global::UniversalDownloader.Setup.Program.BuildAvaloniaApp();
                AssertTrue(setupBuilder != null, "Setup.Program.BuildAvaloniaApp returned non-null AppBuilder");
            }
            finally
            {
                setupWin.Close();
            }

            // Even with an existing CurrentUser installation detected, switching to AllUsers updates the install path
            var existingWin = new global::UniversalDownloader.Setup.SetupMainWindow(
                new global::UniversalDownloader.Setup.Services.SetupCliArguments(),
                existingOverride: new global::UniversalDownloader.Setup.Services.ExistingInstallationInfo
                {
                    InstallDirectory = curUserDir,
                    InstalledVersion = "6.1.0",
                    Scope = global::UniversalDownloader.Setup.Services.InstallScope.CurrentUser
                },
                skipDetectForTest: true);
            try
            {
                existingWin.NavigateToStep(global::UniversalDownloader.Setup.SetupMainWindow.WizardStep.Options);
                existingWin.ScopeAllUsersRadio.IsChecked = true;
                Dispatcher.UIThread.RunJobs();
                AssertEqual(allUsersDir, existingWin.InstallDirTextBox.Text);
            }
            finally
            {
                existingWin.Close();
            }

            // Switching or launching with AllUsers must never leave a CurrentUser AppData path or legacy spaced path
            var mismatchedCliWin = new global::UniversalDownloader.Setup.SetupMainWindow(
                new global::UniversalDownloader.Setup.Services.SetupCliArguments
                {
                    Scope = global::UniversalDownloader.Setup.Services.InstallScope.AllUsers
                },
                existingOverride: new global::UniversalDownloader.Setup.Services.ExistingInstallationInfo
                {
                    InstallDirectory = curUserDir,
                    InstalledVersion = "6.10.0",
                    Scope = global::UniversalDownloader.Setup.Services.InstallScope.CurrentUser
                },
                skipDetectForTest: true);
            try
            {
                AssertEqual(allUsersDir, mismatchedCliWin.InstallDirTextBox.Text);
            }
            finally
            {
                mismatchedCliWin.Close();
            }

            var legacyWin = new global::UniversalDownloader.Setup.SetupMainWindow(
                new global::UniversalDownloader.Setup.Services.SetupCliArguments(),
                existingOverride: new global::UniversalDownloader.Setup.Services.ExistingInstallationInfo
                {
                    InstallDirectory = global::UniversalDownloader.Setup.Services.SetupPaths.GetLegacyDefaultInstallDirectory(global::UniversalDownloader.Setup.Services.InstallScope.AllUsers),
                    InstalledVersion = "6.0.0",
                    Scope = global::UniversalDownloader.Setup.Services.InstallScope.AllUsers
                },
                skipDetectForTest: true);
            try
            {
                AssertEqual(allUsersDir, legacyWin.InstallDirTextBox.Text);
            }
            finally
            {
                legacyWin.Close();
            }

            // Isolated temp Zip payload install + old installation replacement + uninstall test
            var tempRoot = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"ud_setup_test_{Guid.NewGuid():N}");
            var payloadZip = System.IO.Path.Combine(tempRoot, "payload.zip");
            var installDir = System.IO.Path.Combine(tempRoot, "Universal-Media-Downloader");
            var oldSpacedDir = System.IO.Path.Combine(tempRoot, "Universal Media Downloader");
            var oldUserDir = System.IO.Path.Combine(tempRoot, "OldCurrentUser", "Universal-Media-Downloader");
            try
            {
                System.IO.Directory.CreateDirectory(tempRoot);
                System.IO.Directory.CreateDirectory(oldSpacedDir);
                System.IO.Directory.CreateDirectory(oldUserDir);
                var exeName = global::UniversalDownloader.Setup.Services.SetupPaths.GetMainExecutableName();
                System.IO.File.WriteAllText(System.IO.Path.Combine(oldSpacedDir, exeName), "OLD_SPACED");
                System.IO.File.WriteAllText(System.IO.Path.Combine(oldUserDir, exeName), "OLD_USER");
                System.IO.File.WriteAllText(
                    global::UniversalDownloader.Setup.Services.SetupPaths.GetManifestPath(oldUserDir),
                    "{\"install_directory\":\"" + oldUserDir.Replace("\\", "\\\\") + "\",\"installed_files\":[]}");

                using (var fs = System.IO.File.Create(payloadZip))
                using (var zip = new System.IO.Compression.ZipArchive(fs, System.IO.Compression.ZipArchiveMode.Create))
                {
                    var exeEntry = zip.CreateEntry(exeName);
                    using (var sw = new System.IO.StreamWriter(exeEntry.Open()))
                    {
                        sw.Write("FAKE_EXE_PAYLOAD");
                    }
                    var readmeEntry = zip.CreateEntry("README.md");
                    using (var sw = new System.IO.StreamWriter(readmeEntry.Open()))
                    {
                        sw.Write("# Test");
                    }
                }

                var engine = new global::UniversalDownloader.Setup.Services.SetupEngine();
                var opts = new global::UniversalDownloader.Setup.Services.SetupOptions
                {
                    Scope = global::UniversalDownloader.Setup.Services.InstallScope.CurrentUser,
                    InstallDirectory = installDir,
                    LaunchAfterInstall = false,
                    SkipOsIntegrationForTest = true
                };
                var payloadInfo = new global::UniversalDownloader.Setup.Services.PayloadSourceInfo
                {
                    Kind = global::UniversalDownloader.Setup.Services.PayloadKind.AdjacentZip,
                    LocalPath = payloadZip,
                    Description = "Test Zip"
                };
                var priorInstalls = new[]
                {
                    new global::UniversalDownloader.Setup.Services.ExistingInstallationInfo
                    {
                        InstallDirectory = oldSpacedDir,
                        Scope = global::UniversalDownloader.Setup.Services.InstallScope.AllUsers
                    },
                    new global::UniversalDownloader.Setup.Services.ExistingInstallationInfo
                    {
                        InstallDirectory = oldUserDir,
                        Scope = global::UniversalDownloader.Setup.Services.InstallScope.CurrentUser
                    }
                };

                var manifest = engine.InstallAsync(opts, overridePayload: payloadInfo, existingInstallationsOverride: priorInstalls).GetAwaiter().GetResult();
                AssertTrue(!System.IO.Directory.Exists(oldSpacedDir), "Legacy spaced installation directory was removed");
                AssertTrue(!System.IO.Directory.Exists(oldUserDir), "Prior user installation directory was removed");
                var installedExe = System.IO.Path.Combine(
                    global::UniversalDownloader.Setup.Services.SetupPaths.GetBinaryInstallDirectory(installDir),
                    global::UniversalDownloader.Setup.Services.SetupPaths.GetMainExecutableName());
                AssertTrue(System.IO.File.Exists(installedExe), "Installed executable extracted from zip payload");
                AssertTrue(System.IO.File.Exists(global::UniversalDownloader.Setup.Services.SetupPaths.GetManifestPath(installDir)), "install-manifest.json written");
                AssertTrue(manifest.InstalledFiles.Count >= 2, "Manifest tracks extracted files");

                var existing = new global::UniversalDownloader.Setup.Services.ExistingInstallationInfo
                {
                    InstallDirectory = installDir,
                    InstalledVersion = manifest.Version,
                    Scope = opts.Scope,
                    Manifest = manifest
                };
                engine.UninstallAsync(existing, opts).GetAwaiter().GetResult();
                AssertTrue(!System.IO.File.Exists(installedExe), "Uninstall removed installed executable");
                AssertTrue(!System.IO.Directory.Exists(installDir), "Uninstall cleaned empty install directory");

                // Isolated Native Messaging manifest creation test (Windows & Unix)
                var nmWinDir = System.IO.Path.Combine(tempRoot, "nm_win");
                var winCreated = global::UniversalDownloader.Setup.Services.WindowsIntegration.RegisterNativeMessaging(
                    global::UniversalDownloader.Setup.Services.InstallScope.CurrentUser,
                    installedExe,
                    manifestDirOverride: nmWinDir,
                    writeRegistry: false);
                AssertTrue(winCreated.Count == 3, "Windows Native Messaging created launcher + Chrome/Firefox JSONs");
                AssertTrue(System.IO.File.Exists(System.IO.Path.Combine(nmWinDir, "com.universaldownloader.coapp.chrome.json")), "Chrome native messaging manifest exists");

                var nmUnixHome = System.IO.Path.Combine(tempRoot, "nm_unix");
                var unixCreated = global::UniversalDownloader.Setup.Services.UnixIntegration.RegisterNativeMessaging(installedExe, homeRootOverride: nmUnixHome);
                AssertTrue(unixCreated.Count >= 4, "Unix Native Messaging created launcher + browser JSONs");
                global::UniversalDownloader.Setup.Services.UnixIntegration.UnregisterNativeMessaging(homeRootOverride: nmUnixHome);
                AssertTrue(!System.IO.File.Exists(System.IO.Path.Combine(nmUnixHome, ".mozilla", "native-messaging-hosts", "com.universaldownloader.coapp.json")), "Unix Native Messaging cleaned up");

                if (OperatingSystem.IsWindows())
                {
                    var lnkPath = System.IO.Path.Combine(tempRoot, "Universal Media Downloader.lnk");
                    global::UniversalDownloader.Setup.Services.WindowsIntegration.CreateShortcut(
                        lnkPath,
                        installedExe,
                        installDir,
                        "Universal Media Downloader Test Shortcut");
                    AssertTrue(System.IO.File.Exists(lnkPath) && new System.IO.FileInfo(lnkPath).Length > 0, "Source-generated COM created non-empty Windows .lnk shortcut");
                }
            }
            finally
            {
                try { if (System.IO.Directory.Exists(tempRoot)) System.IO.Directory.Delete(tempRoot, recursive: true); } catch { }
            }
        });

        Console.WriteLine($"\nResult: {passed} passed, {failed} failed.");
        return failed == 0 ? 0 : 1;
        }
        finally
        {
            UserSettings.SettingsPathOverride = null;
            try { if (System.IO.Directory.Exists(isolatedSettingsDir)) System.IO.Directory.Delete(isolatedSettingsDir, recursive: true); } catch { }
        }
    }

    private static void AssertNoDisallowedIconGlyphs(Control root, string scope)
    {
        foreach (var tb in root.GetLogicalDescendants().OfType<TextBlock>())
        {
            var txt = tb.Text ?? string.Empty;
            foreach (var glyph in DisallowedIconGlyphs)
            {
                if (txt.Contains(glyph, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException($"{scope} contains disallowed text/emoji icon '{glyph}' in TextBlock '{tb.Name}': {txt}");
                }
            }
        }
    }

    private static void AssertTrue(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void AssertEqual<T>(T expected, T actual)
    {
        if (!Equals(expected, actual))
        {
            throw new InvalidOperationException($"Expected '{expected}', got '{actual}'.");
        }
    }

    private static void AssertSame(object? expected, object? actual)
    {
        if (!ReferenceEquals(expected, actual))
        {
            throw new InvalidOperationException($"Expected same reference '{expected}', got '{actual}'.");
        }
    }
}
