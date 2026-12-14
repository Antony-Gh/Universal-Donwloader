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

        Console.WriteLine($"\nResult: {passed} passed, {failed} failed.");
        return failed == 0 ? 0 : 1;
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
