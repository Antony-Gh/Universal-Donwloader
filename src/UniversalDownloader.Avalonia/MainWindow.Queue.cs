using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UniversalDownloader.Core;
using UniversalDownloader.Core.Models;

namespace UniversalDownloader.Avalonia;

public partial class MainWindow
{
    internal void AddToQueueButton_Click(object? sender, RoutedEventArgs e)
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
        OnRawOutputReceived(this, $"[Info] Added one item to the download queue ({_queueItems.Count} total).");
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
        OnRawOutputReceived(this, $"[Info] Added {lines.Count} item(s) to the download queue.");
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
        OnRawOutputReceived(this, $"[Info] Download queue started with {pending.Count} item(s).");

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
            var tasks = pending.Select(async (item, index) =>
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
                    OnRawOutputReceived(this, $"[Info] Queue item {index + 1}/{pending.Count} started.");

                    var worker = new DownloaderClient();
                    worker.RawOutputReceived += OnRawOutputReceived;
                    worker.ProgressChanged += (_, prog) =>
                    {
                        double pct = double.IsFinite(prog.Percent) ? Math.Clamp(prog.Percent, 0.0, 100.0) : 0.0;
                        Dispatcher.UIThread.Post(() =>
                        {
                            item.Progress = pct;
                            item.StatusDetail = $"{pct:F1}% • {prog.SpeedFormatted} • ETA {prog.EtaFormatted}";
                        });
                    };
                    worker.StatusChanged += (_, st) =>
                    {
                        Dispatcher.UIThread.Post(() => item.StatusDetail = st);
                    };

                    var result = await worker.DownloadAsync(item.Url, item.Options, token);
                    OnRawOutputReceived(this, $"[Success] Queue item {index + 1}/{pending.Count} completed.");
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (!string.IsNullOrWhiteSpace(result.Title)) item.Title = result.Title;
                        item.Progress = 100;
                        item.Status = QueueItemStatus.Completed;
                        item.StatusDetail = "Completed";
                        RecordAppNotification(
                            Localization.Get(_settings.Language, "QueueItemCompleteNotif"),
                            item.Title ?? item.Url,
                            "#34D399");
                        UpdateQueueSummary();
                    });
                }
                catch (OperationCanceledException)
                {
                    OnRawOutputReceived(this, $"[Warning] Queue item {index + 1}/{pending.Count} canceled.");
                    Dispatcher.UIThread.Post(() =>
                    {
                        item.Status = QueueItemStatus.Canceled;
                        item.StatusDetail = "Canceled";
                        UpdateQueueSummary();
                    });
                }
                catch (Exception ex)
                {
                    OnRawOutputReceived(this, $"[Error] Queue item {index + 1}/{pending.Count} failed: {ex.Message}");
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
            OnRawOutputReceived(this, "[Success] Download queue finished.");
            RecordAppNotification(
                Localization.Get(_settings.Language, "QueueBatchCompleteNotif"),
                $"{pending.Count} item(s) processed.",
                "#34D399");
        }
        catch (OperationCanceledException)
        {
            GlobalStatusText.Text = "Download queue stopped.";
            OnRawOutputReceived(this, "[Warning] Download queue stopped.");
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
        OnRawOutputReceived(this, "[Warning] Stopping download queue.");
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
        UpdateEmptyStates();
    }
}
