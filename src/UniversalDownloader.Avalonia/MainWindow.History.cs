using Avalonia.Controls;
using Avalonia.Interactivity;
using System;
using System.IO;
using System.Threading.Tasks;
using UniversalDownloader.Core;
using UniversalDownloader.Core.Models;

namespace UniversalDownloader.Avalonia;

public partial class MainWindow
{
    private async Task LoadHistoryAsync(string? search = null)
    {
        HistoryLoadingBar.IsVisible = true;
        BeginGlobalActivity("Loading download history...");
        try
        {
            var effectiveDir = GetEffectiveOutputDirectory();
            var records = await _client.GetHistoryAsync(limit: 50, search: search, outputDirectory: effectiveDir);
            // Pre-decode local thumbnails off the UI thread so binding HistoryListBox never stutters the UI.
            await Task.Run(() => HistoryThumbnailConverter.PrewarmThumbnails(records, maxItems: 30));
            HistoryListBox.ItemsSource = records;
            GlobalStatusText.Text = "Ready";
        }
        catch (Exception ex)
        {
            OnRawOutputReceived(this, $"[Error] Loading download history failed: {ex}");
        }
        finally
        {
            HistoryLoadingBar.IsVisible = false;
            UpdateEmptyStates();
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
            UpdateEmptyStates();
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
        catch (Exception ex)
        {
            OnRawOutputReceived(this, $"[Error] Loading subscriptions failed: {ex}");
        }
        finally
        {
            SubscriptionLoadingBar.IsVisible = false;
            UpdateEmptyStates();
        }
    }

    private async void SubscriptionAddButton_Click(object? sender, RoutedEventArgs e)
    {
        var url = SubscriptionUrlBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(url)) return;

        SubscriptionAddButton.IsEnabled = false;
        SubscriptionLoadingBar.IsVisible = true;
        OnRawOutputReceived(this, "[Info] Adding channel or playlist subscription.");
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
                OnRawOutputReceived(this, $"[Success] Subscribed to {added.DisplayTitle}.");
            }
            else
            {
                OnRawOutputReceived(this, "[Warning] Subscription was not added.");
            }
        }
        catch (Exception ex)
        {
            GlobalStatusText.Text = $"Subscription failed: {ex.Message}";
            OnRawOutputReceived(this, $"[Error] Subscription failed: {ex}");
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
                OnRawOutputReceived(this, $"[Info] Removing subscription: {sub.DisplayTitle}.");
                var removed = await _client.RemoveSubscriptionAsync(sub.Id.ToString());
                if (removed)
                {
                    _subscriptions.Remove(sub);
                    GlobalStatusText.Text = $"Unsubscribed from {sub.DisplayTitle}";
                    OnRawOutputReceived(this, $"[Success] Unsubscribed from {sub.DisplayTitle}.");
                }
                else
                {
                    OnRawOutputReceived(this, $"[Warning] Subscription removal was not confirmed for {sub.DisplayTitle}.");
                }
            }
            catch (Exception ex)
            {
                OnRawOutputReceived(this, $"[Error] Subscription removal failed: {ex}");
            }
            finally
            {
                SubscriptionLoadingBar.IsVisible = false;
                UpdateEmptyStates();
            }
        }
    }

    private async void SubscriptionSyncButton_Click(object? sender, RoutedEventArgs e)
    {
        SubscriptionSyncButton.IsEnabled = false;
        SubscriptionLoadingBar.IsVisible = true;
        SubscriptionSyncText.Text = "Syncing...";
        BeginGlobalActivity("Syncing subscribed channels and playlists...");
        OnRawOutputReceived(this, "[Info] Subscription sync started.");
        try
        {
            var opts = BuildOptionsFromUi();
            var res = await _client.SyncSubscriptionsAsync(opts);
            GlobalStatusText.Text = $"Subscriptions synced: {res.Synced}/{res.Total} channels updated ({res.Failed} failed).";
            OnRawOutputReceived(this, $"[Success] Subscription sync finished: {res.Synced}/{res.Total} succeeded; {res.Failed} failed.");
            await LoadSubscriptionsAsync();
            await LoadHistoryAsync();
        }
        catch (Exception ex)
        {
            GlobalStatusText.Text = $"Sync failed: {ex.Message}";
            OnRawOutputReceived(this, $"[Error] Subscription sync failed: {ex}");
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
}
