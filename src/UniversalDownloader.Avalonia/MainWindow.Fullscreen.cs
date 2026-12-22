using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UniversalDownloader.Core;
using UniversalDownloader.Core.Models;

namespace UniversalDownloader.Avalonia;

public partial class MainWindow
{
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
                    double safePos = double.IsFinite(pos) ? Math.Max(0.0, pos) : 0.0;
                    double fsMax = _fullscreenDuration > 0 && double.IsFinite(_fullscreenDuration)
                        ? Math.Max(1.0, _fullscreenDuration)
                        : Math.Max(100.0, safePos + 10.0);
                    FullscreenSeekSlider.Maximum = fsMax;
                    FullscreenSeekSlider.Value = Math.Clamp(safePos, 0.0, fsMax);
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
        double safeTotalDur = double.IsFinite(totalDur) ? Math.Max(1.0, totalDur) : 100.0;
        double safeClipPos = double.IsFinite(pos) ? Math.Clamp(pos, 0.0, safeTotalDur) : 0.0;
        FullscreenSeekSlider.Maximum = safeTotalDur;
        if (!_isFullscreenSeeking)
        {
            FullscreenSeekSlider.Value = safeClipPos;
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
}
