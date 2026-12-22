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
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using UniversalDownloader.Core;
using UniversalDownloader.Core.Models;

namespace UniversalDownloader.Avalonia;

public partial class MainWindow
{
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
            double pos = double.IsFinite(_miniPlayer.GetCurrentPositionSeconds()) ? Math.Max(0.0, _miniPlayer.GetCurrentPositionSeconds()) : 0.0;
            double dur = double.IsFinite(_miniPlayer.DurationSeconds) ? _miniPlayer.DurationSeconds : 0.0;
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
                        double fsMax = double.IsFinite(totalTimeline) ? Math.Max(1.0, totalTimeline) : 100.0;
                        double safePos = double.IsFinite(pos) ? Math.Clamp(pos, 0.0, fsMax) : 0.0;
                        if (Math.Abs(FullscreenSeekSlider.Maximum - fsMax) > 0.5)
                        {
                            FullscreenSeekSlider.Maximum = fsMax;
                        }
                        FullscreenSeekSlider.Value = safePos;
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

        if (fmt == null)
        {
            OnRawOutputReceived(this, "[Warning] Stream preview was requested without a selected format.");
            return;
        }

        var target = !string.IsNullOrWhiteSpace(fmt.DirectUrl) ? fmt.DirectUrl : UrlTextBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(target))
        {
            OnRawOutputReceived(this, "[Warning] Stream preview could not start because no preview URL is available.");
            return;
        }

        OnRawOutputReceived(this, $"[Info] Stream preview requested for {fmt.ResolutionFormatted} ({fmt.Extension}); using {(string.IsNullOrWhiteSpace(fmt.DirectUrl) ? "the source page" : "the direct stream URL")}.");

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
                    OnRawOutputReceived(this, "[Success] Image stream preview opened.");
                    return;
                }
            }
            catch (Exception ex)
            {
                OnRawOutputReceived(this, $"[Warning] In-app image preview failed ({ex.GetType().Name}); opening the stream externally.");
            }
            finally
            {
                EndGlobalActivity();
            }
            if (OpenStreamPreviewTarget(target))
            {
                OnRawOutputReceived(this, "[Info] Opened the image stream in the default browser.");
            }
            else
            {
                OnRawOutputReceived(this, "[Error] Could not open the image stream in the default browser.");
            }
            return;
        }

        bool isVideo = fmt.HasVideo || (!fmt.HasAudio && !string.Equals(fmt.Resolution, "audio only", StringComparison.OrdinalIgnoreCase));
        double durationSec = _currentMetadata?.Duration ?? 0.0;

        var playerLoaded = _miniPlayer.Load(target, isVideoHint: isVideo, durationSeconds: durationSec);
        var playbackStarted = playerLoaded && _miniPlayer.Play();
        if (playbackStarted)
        {
            StreamsMiniPlayerCard.IsVisible = true;
            StreamsMiniPlayerTitle.Text = $"{fmt.ResolutionFormatted} • {fmt.CodecSummary}";
            StreamsMiniPlayerBadge.Text = string.IsNullOrEmpty(fmt.Extension) ? "STREAM" : fmt.Extension.ToUpperInvariant();
            StreamsMiniPlayerTimeText.Text = durationSec > 0 ? $"00:00 / {FormatPlayerTime(durationSec)}" : "00:00 / --:--";
            StreamsMiniPlayerPauseIcon.IsVisible = true;
            StreamsMiniPlayerPlayIcon.IsVisible = false;
            _miniPlayerTimer.Start();
            GlobalStatusText.Text = $"Previewing {fmt.ResolutionFormatted} ({fmt.Extension})...";
            OnRawOutputReceived(this, "[Success] In-app stream preview started.");
        }
        else
        {
            OnRawOutputReceived(this, playerLoaded
                ? "[Warning] In-app stream playback did not start; trying the default browser."
                : "[Warning] The in-app player could not load this stream; trying the default browser.");
            _miniPlayer.Close();
            StreamsMiniPlayerCard.IsVisible = false;
            if (OpenStreamPreviewTarget(target))
            {
                GlobalStatusText.Text = "Opened stream preview in the default browser.";
                OnRawOutputReceived(this, "[Info] Opened the stream preview in the default browser.");
            }
            else
            {
                GlobalStatusText.Text = "Stream preview could not be opened.";
                OnRawOutputReceived(this, "[Error] Could not open the stream preview in the default browser.");
            }
        }
    }

    private static bool OpenStreamPreviewTarget(string target)
    {
        return Uri.TryCreate(target, UriKind.Absolute, out var uri) &&
               (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            ? PlatformUtils.OpenUrl(target)
            : PlatformUtils.OpenFile(target);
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
}
