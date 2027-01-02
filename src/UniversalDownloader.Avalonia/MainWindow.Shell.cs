using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UniversalDownloader.Core;
using UniversalDownloader.Core.Models;

namespace UniversalDownloader.Avalonia;

public enum DownloadVisualState
{
    Idle,
    Preparing,
    Downloading,
    Paused,
    Completed,
    Failed
}

public sealed record NotificationEntry(
    string Timestamp,
    string Title,
    string Message,
    string AccentHex
);

public sealed record QualityPillViewModel(
    string Label,
    bool IsSelected,
    string BackgroundHex,
    string BorderHex,
    string ForegroundHex
);

public partial class MainWindow
{
    private readonly ObservableCollection<NotificationEntry> _appNotifications = new();
    private bool _isSidebarCollapsed;
    private bool _isSyncingAudioControls;
    private bool _isLoadingProfile;
    private bool _downloadOptionsExpanded = true;
    private bool _isRenamingProfile;
    private bool _pendingDeleteConfirm;
    private int _unreadNotificationCount;
    private string _lastNotifDedupeKey = string.Empty;
    private long _lastNotifDedupeMs;

    private DownloadVisualState _downloadVisualState = DownloadVisualState.Idle;
    private string _lastCompletedFilePath = string.Empty;
    private long _lastCompletedFileSize;
    private string _lastFailedError = string.Empty;
    private string _preparingStageText = string.Empty;

    private static readonly DownloadProfileModel[] BuiltInProfiles =
    [
        new() { Name = "Default (Best Available)", QualityIndex = 0, CodecIndex = 0, AudioOnly = false, AudioFormatIndex = 0, ConcurrentFragments = 4, OrganizeIndex = 0, EmbedMetadata = true, EmbedThumbnail = true },
        new() { Name = "High-Quality Audio (MP3 320k)", QualityIndex = 4, CodecIndex = 0, AudioOnly = true, AudioFormatIndex = 1, ConcurrentFragments = 4, OrganizeIndex = 0, EmbedMetadata = true, EmbedThumbnail = true },
        new() { Name = "Archival 1080p + Subtitles", QualityIndex = 1, CodecIndex = 1, AudioOnly = false, AudioFormatIndex = 0, ConcurrentFragments = 6, OrganizeIndex = 1, EmbedMetadata = true, EmbedThumbnail = true, EmbedSubs = true, WriteThumbnail = true },
        new() { Name = "Fast Social Clip (720p Clean)", QualityIndex = 2, CodecIndex = 1, AudioOnly = false, AudioFormatIndex = 0, ConcurrentFragments = 6, OrganizeIndex = 0, EmbedMetadata = true, EmbedThumbnail = false, CleanFilenames = true },
    ];

    internal DownloadVisualState CurrentDownloadVisualState => _downloadVisualState;
    internal int UnreadNotificationCount => _unreadNotificationCount;

    internal void InitializeModernShell()
    {
        NotificationListBox.ItemsSource = _appNotifications;
        UpdateNotificationBadge();

        _isSidebarCollapsed = _settings.SidebarCollapsed;
        ApplySidebarState();

        _downloadOptionsExpanded = _settings.DownloadOptionsExpanded;
        ApplyDownloadOptionsExpandedState();

        AudioOnlyCheck.IsChecked = _settings.AudioOnly;
        if (AudioFormatComboBox != null)
        {
            AudioFormatComboBox.SelectedIndex = Math.Clamp(_settings.AudioFormatIndex, 0, Math.Max(0, AudioFormatComboBox.ItemCount - 1));
            AudioFormatComboBox.SelectionChanged += (_, _) => UpdateDownloadSummary();
        }
        WatchClipboardCheck.IsChecked = _settings.WatchClipboard;
        AutoScanDownloadsCheck.IsChecked = _settings.AutoScanDownloads;
        SettingsOrganizeComboBox.SelectedIndex = Math.Clamp(_settings.OrganizeIndex, 0, Math.Max(0, SettingsOrganizeComboBox.ItemCount - 1));
        CleanFilenamesCheck.IsChecked = _settings.CleanFilenames;
        OrganizeComboBox.SelectedIndex = Math.Clamp(_settings.OrganizeIndex, 0, Math.Max(0, OrganizeComboBox.ItemCount - 1));

        PopulateDownloadProfilesCombo();
        if (!string.IsNullOrWhiteSpace(_settings.DefaultProfileName))
        {
            var defaultProfile = FindProfileByName(_settings.DefaultProfileName);
            if (defaultProfile != null)
            {
                ApplyDownloadProfile(defaultProfile);
                _settings.SelectedProfileName = defaultProfile.Name;
                PopulateDownloadProfilesCombo();
            }
        }
        UpdateProfileButtonsVisibility();
        RefreshRecentUrlsUi();
        SelectNavPage(0);

        QualityComboBox.SelectionChanged += (_, _) =>
        {
            SyncAudioCheckFromQualityCombo();
            SyncQualityPillsHighlight();
            UpdateDownloadSummary();
        };
        CodecComboBox.SelectionChanged += (_, _) => UpdateDownloadSummary();
        OutputDirBox.TextChanged += (_, _) => UpdateDownloadSummary();
        MainTabControl.SelectionChanged += (_, _) => UpdateNavHighlightForSelectedTab();

        if (DownloadTabDropArea != null)
        {
            DownloadTabDropArea.AddHandler(DragDrop.DragOverEvent, UrlArea_DragOver);
            DownloadTabDropArea.AddHandler(DragDrop.DropEvent, UrlArea_Drop);
        }

        SizeChanged += MainWindow_SizeChanged;
        UpdateAudioModeVideoCardState();
        SetDownloadVisualState(DownloadVisualState.Idle);
        UpdateEmptyStates();
    }

    private void MainWindow_SizeChanged(object? sender, SizeChangedEventArgs e)
    {
        bool compactOptions = e.NewSize.Width < 960;
        if (DownloadOptionsSectionsGrid != null)
        {
            if (compactOptions)
            {
                DownloadOptionsSectionsGrid.ColumnDefinitions = ColumnDefinitions.Parse("*");
                Grid.SetColumn(VideoSettingsCard, 0); Grid.SetRow(VideoSettingsCard, 0);
                Grid.SetColumn(AudioSettingsCard, 0); Grid.SetRow(AudioSettingsCard, 1);
                Grid.SetColumn(PerfSettingsCard, 0); Grid.SetRow(PerfSettingsCard, 2);
                Grid.SetColumn(StorageSettingsCard, 0); Grid.SetRow(StorageSettingsCard, 3);
                Grid.SetColumn(AuthSettingsCard, 0); Grid.SetRow(AuthSettingsCard, 4);
                Grid.SetColumn(MetadataSettingsCard, 0); Grid.SetRow(MetadataSettingsCard, 5);
            }
            else
            {
                DownloadOptionsSectionsGrid.ColumnDefinitions = ColumnDefinitions.Parse("*,12,*");
                Grid.SetColumn(VideoSettingsCard, 0); Grid.SetRow(VideoSettingsCard, 0);
                Grid.SetColumn(AudioSettingsCard, 2); Grid.SetRow(AudioSettingsCard, 0);
                Grid.SetColumn(PerfSettingsCard, 0); Grid.SetRow(PerfSettingsCard, 1);
                Grid.SetColumn(StorageSettingsCard, 2); Grid.SetRow(StorageSettingsCard, 1);
                Grid.SetColumn(AuthSettingsCard, 0); Grid.SetRow(AuthSettingsCard, 2);
                Grid.SetColumn(MetadataSettingsCard, 2); Grid.SetRow(MetadataSettingsCard, 2);
            }
        }

        if (DownloadSummaryGrid != null && DownloadSummaryStatusBlock != null && DownloadSummaryMetricsPanel != null && DownloadSummaryActionsPanel != null)
        {
            bool compactSummary = e.NewSize.Width < 980;
            if (compactSummary)
            {
                DownloadSummaryGrid.ColumnDefinitions = ColumnDefinitions.Parse("*,Auto");
                Grid.SetRow(DownloadSummaryStatusBlock, 0); Grid.SetColumn(DownloadSummaryStatusBlock, 0); Grid.SetRowSpan(DownloadSummaryStatusBlock, 1);
                Grid.SetRow(DownloadSummaryMetricsPanel, 1); Grid.SetColumn(DownloadSummaryMetricsPanel, 0);
                DownloadSummaryMetricsPanel.Margin = new Thickness(0, 8, 0, 0);
                if (SummaryLiveProgressPanel != null)
                {
                    Grid.SetRow(SummaryLiveProgressPanel, 1); Grid.SetColumn(SummaryLiveProgressPanel, 0);
                    SummaryLiveProgressPanel.Margin = new Thickness(0, 8, 0, 0);
                }
                Grid.SetRow(DownloadSummaryActionsPanel, 0); Grid.SetColumn(DownloadSummaryActionsPanel, 1); Grid.SetRowSpan(DownloadSummaryActionsPanel, 2);
            }
            else
            {
                DownloadSummaryGrid.ColumnDefinitions = ColumnDefinitions.Parse("Auto,*,16,Auto,16,Auto");
                Grid.SetRow(DownloadSummaryStatusBlock, 0); Grid.SetColumn(DownloadSummaryStatusBlock, 0); Grid.SetRowSpan(DownloadSummaryStatusBlock, 1);
                Grid.SetRow(DownloadSummaryMetricsPanel, 0); Grid.SetColumn(DownloadSummaryMetricsPanel, 3);
                DownloadSummaryMetricsPanel.Margin = new Thickness(0);
                if (SummaryLiveProgressPanel != null)
                {
                    Grid.SetRow(SummaryLiveProgressPanel, 0); Grid.SetColumn(SummaryLiveProgressPanel, 3);
                    SummaryLiveProgressPanel.Margin = new Thickness(0);
                }
                Grid.SetRow(DownloadSummaryActionsPanel, 0); Grid.SetColumn(DownloadSummaryActionsPanel, 5); Grid.SetRowSpan(DownloadSummaryActionsPanel, 1);
            }
        }
    }

    internal void SelectNavPage(int tabIndex)
    {
        if (MainTabControl != null && tabIndex >= 0 && tabIndex < MainTabControl.ItemCount)
        {
            MainTabControl.SelectedIndex = tabIndex;
        }
        UpdateNavHighlightForSelectedTab();
        if (NotificationPopupBorder != null)
            NotificationPopupBorder.IsVisible = false;
    }

    private void NavButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string tagStr && int.TryParse(tagStr, out int idx))
        {
            SelectNavPage(idx);
        }
    }

    private void UpdateNavHighlightForSelectedTab()
    {
        int idx = MainTabControl?.SelectedIndex ?? 0;
        Button[] navButtons =
        [
            NavDownloadButton, NavQueueButton, NavStreamsButton, NavHistoryButton,
            NavSubscriptionsButton, NavAiStudioButton, NavLogsButton, NavPrivacyButton,
            NavSettingsButton, NavCreditsButton, NavAboutButton
        ];

        for (int i = 0; i < navButtons.Length; i++)
        {
            var btn = navButtons[i];
            if (btn == null) continue;
            if (i == idx)
            {
                if (!btn.Classes.Contains("active")) btn.Classes.Add("active");
            }
            else
            {
                btn.Classes.Remove("active");
            }
        }

        if (ActivePageTitleText != null)
        {
            var key = idx switch
            {
                0 => "NavDownload",
                1 => "NavQueue",
                2 => "NavStreams",
                3 => "NavHistory",
                4 => "NavSubscriptions",
                5 => "NavAiStudio",
                6 => "NavLogs",
                7 => "NavPrivacy",
                8 => "NavSettings",
                9 => "NavCredits",
                10 => "NavAbout",
                _ => "NavDownload",
            };
            ActivePageTitleText.Text = Localization.Get(_settings.Language, key);
        }
    }

    private void SidebarToggleButton_Click(object? sender, RoutedEventArgs e)
    {
        _isSidebarCollapsed = !_isSidebarCollapsed;
        _settings.SidebarCollapsed = _isSidebarCollapsed;
        ApplySidebarState();
        SaveUserSettings();
    }

    private void ApplySidebarState()
    {
        if (SidebarBorder == null) return;
        SidebarBorder.Width = _isSidebarCollapsed ? 68 : 224;
        bool expanded = !_isSidebarCollapsed;
        if (SidebarLogoImage != null) SidebarLogoImage.IsVisible = expanded;
        SidebarBrandStack.IsVisible = expanded;
        SidebarToolsHeader.IsVisible = expanded;
        SidebarAppHeader.IsVisible = expanded;
        SidebarEngineTextStack.IsVisible = expanded;

        if (SidebarToggleButton != null)
        {
            Grid.SetColumn(SidebarToggleButton, expanded ? 2 : 0);
            Grid.SetColumnSpan(SidebarToggleButton, expanded ? 1 : 3);
            SidebarToggleButton.HorizontalAlignment = expanded
                ? global::Avalonia.Layout.HorizontalAlignment.Right
                : global::Avalonia.Layout.HorizontalAlignment.Center;
        }

        TextBlock[] labels =
        [
            NavDownloadText, NavQueueText, NavStreamsText, NavHistoryText, NavSubscriptionsText,
            NavAiStudioText, NavLogsText, NavPrivacyText, NavSettingsText, NavCreditsText, NavAboutText
        ];
        foreach (var lbl in labels)
        {
            if (lbl != null) lbl.IsVisible = expanded;
        }

        Button[] navButtons =
        [
            NavDownloadButton, NavQueueButton, NavStreamsButton, NavHistoryButton,
            NavSubscriptionsButton, NavAiStudioButton, NavLogsButton, NavPrivacyButton,
            NavSettingsButton, NavCreditsButton, NavAboutButton
        ];
        foreach (var btn in navButtons)
        {
            if (btn == null) continue;
            if (!expanded)
            {
                if (!btn.Classes.Contains("nav-collapsed")) btn.Classes.Add("nav-collapsed");
            }
            else
            {
                btn.Classes.Remove("nav-collapsed");
            }
        }
    }

    private void OptionsCollapseButton_Click(object? sender, RoutedEventArgs e)
    {
        _downloadOptionsExpanded = !_downloadOptionsExpanded;
        _settings.DownloadOptionsExpanded = _downloadOptionsExpanded;
        ApplyDownloadOptionsExpandedState();
        SaveUserSettings();
    }

    private void ApplyDownloadOptionsExpandedState()
    {
        if (DownloadOptionsBodyPanel != null)
        {
            DownloadOptionsBodyPanel.IsVisible = _downloadOptionsExpanded;
        }
        if (OptionsChevronUpIcon != null && OptionsChevronDownIcon != null)
        {
            OptionsChevronUpIcon.IsVisible = _downloadOptionsExpanded;
            OptionsChevronDownIcon.IsVisible = !_downloadOptionsExpanded;
        }
    }

    private void ClearUrlButton_Click(object? sender, RoutedEventArgs e)
    {
        UrlTextBox.Text = string.Empty;
        if (_downloadVisualState == DownloadVisualState.Completed || _downloadVisualState == DownloadVisualState.Failed)
        {
            SetDownloadVisualState(DownloadVisualState.Idle);
        }
        UrlTextBox.Focus();
    }

    private async void UrlTextBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        var raw = UrlTextBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(raw)) return;

        if (Uri.TryCreate(raw, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            _metadataCts?.Cancel();
            _metadataCts?.Dispose();
            _metadataCts = new CancellationTokenSource();
            _lastInspectedMetadataUrl = null;
            await FetchAndDisplayMetadataAsync(raw, uri, _metadataCts.Token);
        }
        else if (!TorrentHelper.IsTorrentOrMagnet(raw))
        {
            await RunSearchAsync(raw);
        }
    }

    private void UrlArea_DragOver(object? sender, DragEventArgs e)
    {
        var text = e.Data.GetText();
        var files = e.Data.GetFiles();
        if (!string.IsNullOrWhiteSpace(text) || (files != null && files.Any()))
        {
            e.DragEffects = DragDropEffects.Copy | DragDropEffects.Link;
        }
        else
        {
            e.DragEffects = DragDropEffects.None;
        }
        e.Handled = true;
    }

    private void UrlArea_Drop(object? sender, DragEventArgs e)
    {
        try
        {
            var droppedText = e.Data.GetText()?.Trim();
            if (!string.IsNullOrWhiteSpace(droppedText))
            {
                UrlTextBox.Text = droppedText;
                SelectNavPage(0);
                e.Handled = true;
                return;
            }

            var firstFile = e.Data.GetFiles()?.FirstOrDefault()?.Path.LocalPath;
            if (!string.IsNullOrWhiteSpace(firstFile) && File.Exists(firstFile))
            {
                var content = File.ReadAllText(firstFile).Trim();
                if (!string.IsNullOrWhiteSpace(content))
                {
                    UrlTextBox.Text = content;
                    SelectNavPage(0);
                    e.Handled = true;
                }
            }
        }
        catch { }
    }

    internal void UpdateUrlValidationFeedback(string? rawInput)
    {
        if (UrlValidationBanner == null || UrlValidationText == null || BatchUrlsToQueueButton == null) return;
        if (string.IsNullOrWhiteSpace(rawInput))
        {
            UrlValidationBanner.IsVisible = false;
            BatchUrlsToQueueButton.IsVisible = false;
            return;
        }

        // Detect multi-line / space-separated multiple URLs
        var candidateUrls = rawInput
            .Split(new[] { '\r', '\n', ' ' }, StringSplitOptions.RemoveEmptyEntries)
            .Where(s => Uri.TryCreate(s.Trim(), UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (candidateUrls.Count > 1)
        {
            UrlValidationBanner.BorderBrush = Brush.Parse("#2563EB");
            UrlValidationText.Foreground = Brush.Parse("#BFDBFE");
            UrlValidationText.Text = $"{Localization.Get(_settings.Language, "BatchDetectedPrompt")}: {candidateUrls.Count} URLs.";
            BatchUrlsToQueueButton.IsVisible = true;
            UrlValidationBanner.IsVisible = true;
            return;
        }

        BatchUrlsToQueueButton.IsVisible = false;
        if (TorrentHelper.IsTorrentOrMagnet(rawInput) ||
            (Uri.TryCreate(rawInput, UriKind.Absolute, out var validUri) &&
             (validUri.Scheme == Uri.UriSchemeHttp || validUri.Scheme == Uri.UriSchemeHttps)))
        {
            UrlValidationBanner.IsVisible = false;
            return;
        }

        // Flag obviously malformed URLs (e.g. broken scheme, www without scheme, or slash-containing string that isn't a search query)
        bool looksLikeBrokenUrl = rawInput.Contains("://", StringComparison.Ordinal)
                                  || rawInput.StartsWith("www.", StringComparison.OrdinalIgnoreCase)
                                  || (rawInput.Contains('.') && !rawInput.Contains(' '));
        if (looksLikeBrokenUrl)
        {
            UrlValidationBanner.BorderBrush = Brush.Parse("#D97706");
            UrlValidationText.Foreground = Brush.Parse("#FDE68A");
            UrlValidationText.Text = Localization.Get(_settings.Language, "InvalidUrlWarning");
            UrlValidationBanner.IsVisible = true;
        }
        else
        {
            UrlValidationBanner.IsVisible = false;
        }
    }

    private void BatchUrlsToQueueButton_Click(object? sender, RoutedEventArgs e)
    {
        var raw = UrlTextBox.Text;
        if (string.IsNullOrWhiteSpace(raw)) return;

        var urls = raw
            .Split(new[] { '\r', '\n', ' ' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim())
            .Where(s => Uri.TryCreate(s, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (urls.Count == 0) return;

        foreach (var u in urls)
        {
            _queueItems.Add(new QueueItemModel
            {
                Url = u,
                Title = u,
                Options = BuildOptionsFromUi(),
                Status = QueueItemStatus.Queued,
                StatusDetail = "Waiting in queue",
            });
            _settings.RecordRecentUrl(u);
        }
        SaveUserSettings();
        RefreshRecentUrlsUi();
        UpdateQueueSummary();
        UpdateEmptyStates();
        UrlTextBox.Text = string.Empty;
        SelectNavPage(1);
        GlobalStatusText.Text = $"Added {urls.Count} URLs to queue.";
    }

    internal void TrackRecentUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        _settings.RecordRecentUrl(url);
        SaveUserSettings();
        RefreshRecentUrlsUi();
    }

    private void RefreshRecentUrlsUi()
    {
        if (RecentUrlsButton == null || RecentUrlsListBox == null) return;
        var list = _settings.RecentUrls ?? new List<string>();
        RecentUrlsButton.IsVisible = list.Count > 0;
        RecentUrlsListBox.ItemsSource = list.ToList();
    }

    private void RecentUrlsButton_Click(object? sender, RoutedEventArgs e)
    {
        if (RecentUrlsDrawer != null)
        {
            RecentUrlsDrawer.IsVisible = !RecentUrlsDrawer.IsVisible;
        }
    }

    private void CloseRecentUrls_Click(object? sender, RoutedEventArgs e)
    {
        if (RecentUrlsDrawer != null) RecentUrlsDrawer.IsVisible = false;
    }

    private void RecentUrlItem_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.DataContext is string url && !string.IsNullOrWhiteSpace(url))
        {
            UrlTextBox.Text = url;
            if (RecentUrlsDrawer != null) RecentUrlsDrawer.IsVisible = false;
        }
    }

    private void AudioOnlyCheck_Changed(object? sender, RoutedEventArgs e)
    {
        if (_isSyncingAudioControls) return;
        _isSyncingAudioControls = true;
        try
        {
            bool audioOnly = AudioOnlyCheck.IsChecked == true;
            if (audioOnly)
            {
                SelectQualityItemMatching("Audio");
            }
            else if (GetSelectedQualityString() == "audio" && QualityComboBox.ItemCount > 0)
            {
                QualityComboBox.SelectedIndex = 0;
            }
            UpdateAudioModeVideoCardState();
            SyncQualityPillsHighlight();
            UpdateDownloadSummary();
        }
        finally
        {
            _isSyncingAudioControls = false;
        }
    }

    private void SyncAudioCheckFromQualityCombo()
    {
        if (_isSyncingAudioControls || AudioOnlyCheck == null) return;
        _isSyncingAudioControls = true;
        try
        {
            AudioOnlyCheck.IsChecked = GetSelectedQualityString() == "audio";
            UpdateAudioModeVideoCardState();
        }
        finally
        {
            _isSyncingAudioControls = false;
        }
    }

    private void UpdateAudioModeVideoCardState()
    {
        bool audioOnly = AudioOnlyCheck?.IsChecked == true;
        if (VideoSettingsCard != null && QualityComboBox != null && CodecComboBox != null)
        {
            QualityComboBox.IsEnabled = !audioOnly;
            CodecComboBox.IsEnabled = !audioOnly;
            ToolTip.SetTip(VideoSettingsCard, audioOnly
                ? Localization.Get(_settings.Language, "AudioModeDisablesVideo")
                : "Select target video resolution and preferred codec (H.264, VP9, AV1).");
        }
    }

    private void SelectQualityItemMatching(string keyword)
    {
        for (int i = 0; i < QualityComboBox.ItemCount; i++)
        {
            var item = QualityComboBox.Items[i];
            var text = (item is ComboBoxItem cbi ? cbi.Content?.ToString() : item?.ToString()) ?? "";
            if (text.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                QualityComboBox.SelectedIndex = i;
                return;
            }
        }
    }

    private void QualityPillChip_Click(object? sender, RoutedEventArgs e)
    {
        string? qLabel = (sender as Button)?.DataContext switch
        {
            QualityPillViewModel vm => vm.Label,
            string s => s,
            _ => null,
        };
        if (string.IsNullOrWhiteSpace(qLabel)) return;

        if (qLabel.Contains("Audio", StringComparison.OrdinalIgnoreCase))
        {
            AudioOnlyCheck.IsChecked = true;
        }
        else
        {
            AudioOnlyCheck.IsChecked = false;
            SelectQualityItemMatching(qLabel.Split(' ')[0]);
        }
        SyncQualityPillsHighlight();
        UpdateDownloadSummary();
        GlobalStatusText.Text = $"Selected quality: {qLabel}";
    }

    internal void UpdateSingleVideoQualityPills(IEnumerable<string>? qualities)
    {
        if (SingleVideoQualitiesItems == null || SingleVideoQualitiesPanel == null) return;
        var list = (qualities ?? Array.Empty<string>()).Where(q => !string.IsNullOrWhiteSpace(q)).ToList();
        if (list.Count == 0)
        {
            SingleVideoQualitiesItems.ItemsSource = null;
            SingleVideoQualitiesPanel.IsVisible = false;
            return;
        }

        var selectedKey = GetSelectedQualityString();
        bool audioSelected = selectedKey == "audio" || AudioOnlyCheck?.IsChecked == true;
        var vms = list.Select(label =>
        {
            bool match = audioSelected
                ? label.Contains("Audio", StringComparison.OrdinalIgnoreCase)
                : (!string.IsNullOrEmpty(selectedKey) && selectedKey != "best" &&
                   label.Contains(selectedKey, StringComparison.OrdinalIgnoreCase));
            return new QualityPillViewModel(
                label,
                match,
                match ? "#1D9BF0" : "#162036",
                match ? "#38BDF8" : "#2563EB",
                match ? "#FFFFFF" : "#93C5FD");
        }).ToList();

        SingleVideoQualitiesItems.ItemsSource = vms;
        SingleVideoQualitiesPanel.IsVisible = true;
    }

    internal void SyncQualityPillsHighlight()
    {
        if (SingleVideoQualitiesItems?.ItemsSource is IEnumerable<QualityPillViewModel> existing)
        {
            UpdateSingleVideoQualityPills(existing.Select(x => x.Label).ToList());
        }
    }

    internal void UpdateDownloadSummary()
    {
        if (SummaryQualityValue == null || SummaryDestValue == null) return;

        bool audioOnly = AudioOnlyCheck?.IsChecked == true || GetSelectedQualityString() == "audio";
        if (audioOnly)
        {
            var audioFmt = (AudioFormatComboBox?.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "MP3 (320k)";
            SummaryQualityValue.Text = $"Audio • {audioFmt}";
        }
        else
        {
            var qItem = QualityComboBox?.SelectedItem;
            var qText = (qItem is ComboBoxItem cbi ? cbi.Content?.ToString() : qItem?.ToString()) ?? "Best Available (Max)";
            SummaryQualityValue.Text = qText;
        }

        SummaryDestValue.Text = GetEffectiveOutputDirectory();

        if (_downloadVisualState == DownloadVisualState.Idle && SummaryStateTitle != null)
        {
            bool hasUrl = !string.IsNullOrWhiteSpace(UrlTextBox?.Text);
            SummaryStateTitle.Text = Localization.Get(_settings.Language, "ReadyToDownload");
            SummaryStateSubtitle.Text = hasUrl
                ? Localization.Get(_settings.Language, "ConfigureAndDownload")
                : (_settings.Language == "ar" ? "أدخل رابط وسائط بالأعلى للبدء" : "Enter a media URL above to start");
        }
    }

    internal void SetDownloadVisualState(
        DownloadVisualState state,
        string? primaryText = null,
        string? subtitleText = null,
        string? filePath = null,
        long fileSizeBytes = 0)
    {
        _downloadVisualState = state;
        if (SummaryStatusBadgeBorder == null) return;

        SummaryIdleIcon.IsVisible = false;
        SummaryPreparingSpinner.IsVisible = false;
        SummaryDownloadingIcon.IsVisible = false;
        SummaryPausedIcon.IsVisible = false;
        SummaryFailedIcon.IsVisible = false;

        DownloadSummaryMetricsPanel.IsVisible = false;
        SummaryLiveProgressPanel.IsVisible = false;
        DownloadButton.IsVisible = false;
        SummaryOpenFileButton.IsVisible = false;
        SummaryOpenFolderButton.IsVisible = false;
        SummaryRetryButton.IsVisible = false;
        SummaryViewLogsButton.IsVisible = false;
        SummaryResetButton.IsVisible = false;
        SummarySecondaryActionsRow.IsVisible = false;

        switch (state)
        {
            case DownloadVisualState.Idle:
                SummaryStatusBadgeBorder.Background = Brush.Parse("#064E3B");
                SummaryStatusBadgeBorder.BorderBrush = Brush.Parse("#10B981");
                SummaryIdleIcon.IsVisible = true;
                SummaryStateTitle.Foreground = Brush.Parse("#34D399");
                DownloadSummaryMetricsPanel.IsVisible = true;
                DownloadButton.IsVisible = true;
                DownloadButton.IsEnabled = !_versionBlocked;
                SummarySecondaryActionsRow.IsVisible = true;
                UpdateEstimatedDownloadSize();
                UpdateDownloadSummary();
                break;

            case DownloadVisualState.Preparing:
                _preparingStageText = primaryText ?? Localization.Get(_settings.Language, "PreparingDownload");
                SummaryStatusBadgeBorder.Background = Brush.Parse("#1E3A8A");
                SummaryStatusBadgeBorder.BorderBrush = Brush.Parse("#38BDF8");
                SummaryPreparingSpinner.IsVisible = true;
                SummaryStateTitle.Foreground = Brush.Parse("#38BDF8");
                SummaryStateTitle.Text = _preparingStageText;
                SummaryStateSubtitle.Text = !string.IsNullOrWhiteSpace(subtitleText)
                    ? subtitleText
                    : (_currentMetadata?.Title ?? "Resolving streams & initializing engine...");
                SummaryLiveProgressPanel.IsVisible = true;
                SummaryLiveProgressBar.IsIndeterminate = true;
                SummaryLiveProgressBar.Foreground = Brush.Parse("#38BDF8");
                SummaryLivePercentText.Text = "...";
                SummaryLiveStatsText.Text = _preparingStageText;
                SummaryLiveEtaText.Text = $"Destination: {GetEffectiveOutputDirectory()}";
                break;

            case DownloadVisualState.Downloading:
                SummaryStatusBadgeBorder.Background = Brush.Parse("#1E3A8A");
                SummaryStatusBadgeBorder.BorderBrush = Brush.Parse("#1D9BF0");
                SummaryDownloadingIcon.IsVisible = true;
                SummaryStateTitle.Foreground = Brush.Parse("#38BDF8");
                SummaryStateTitle.Text = primaryText ?? (_currentMetadata?.Title ?? Localization.Get(_settings.Language, "DownloadingState"));
                if (!string.IsNullOrWhiteSpace(subtitleText)) SummaryStateSubtitle.Text = subtitleText;
                SummaryLiveProgressPanel.IsVisible = true;
                SummaryLiveProgressBar.Foreground = Brush.Parse("#1D9BF0");
                break;

            case DownloadVisualState.Paused:
                SummaryStatusBadgeBorder.Background = Brush.Parse("#451A03");
                SummaryStatusBadgeBorder.BorderBrush = Brush.Parse("#F59E0B");
                SummaryPausedIcon.IsVisible = true;
                SummaryStateTitle.Foreground = Brush.Parse("#FBBF24");
                SummaryStateTitle.Text = Localization.Get(_settings.Language, "Paused");
                SummaryStateSubtitle.Text = subtitleText ?? Localization.Get(_settings.Language, "DownloadPaused");
                SummaryLiveProgressPanel.IsVisible = true;
                SummaryLiveProgressBar.IsIndeterminate = false;
                SummaryLiveProgressBar.Foreground = Brush.Parse("#F59E0B");
                SummaryLiveEtaText.Text = Localization.Get(_settings.Language, "Paused");
                break;

            case DownloadVisualState.Completed:
                _lastCompletedFilePath = filePath ?? _lastCompletedFilePath;
                _lastCompletedFileSize = fileSizeBytes > 0 ? fileSizeBytes : _downloadLastBytes;
                SummaryStatusBadgeBorder.Background = Brush.Parse("#064E3B");
                SummaryStatusBadgeBorder.BorderBrush = Brush.Parse("#10B981");
                SummaryIdleIcon.IsVisible = true;
                SummaryStateTitle.Foreground = Brush.Parse("#34D399");
                SummaryStateTitle.Text = Localization.Get(_settings.Language, "DownloadCompleteTitle");
                var displayName = !string.IsNullOrWhiteSpace(_lastCompletedFilePath)
                    ? Path.GetFileName(_lastCompletedFilePath)
                    : (primaryText ?? "Saved to output folder");
                SummaryStateSubtitle.Text = subtitleText ?? displayName;
                DownloadSummaryMetricsPanel.IsVisible = true;
                if (_lastCompletedFileSize > 0)
                {
                    EstimatedSizeTextBlock.Text = PlatformUtils.FormatBytes(_lastCompletedFileSize);
                }
                if (!string.IsNullOrWhiteSpace(_lastCompletedFilePath))
                {
                    var dir = Path.GetDirectoryName(_lastCompletedFilePath);
                    if (!string.IsNullOrWhiteSpace(dir)) SummaryDestValue.Text = dir;
                }
                bool fileExists = !string.IsNullOrWhiteSpace(_lastCompletedFilePath) && File.Exists(_lastCompletedFilePath);
                SummaryOpenFileButton.IsVisible = fileExists;
                SummaryOpenFolderButton.IsVisible = true;
                SummaryResetButton.IsVisible = true;
                break;

            case DownloadVisualState.Failed:
                _lastFailedError = subtitleText ?? primaryText ?? "Download failed.";
                SummaryStatusBadgeBorder.Background = Brush.Parse("#450A0A");
                SummaryStatusBadgeBorder.BorderBrush = Brush.Parse("#EF4444");
                SummaryFailedIcon.IsVisible = true;
                SummaryStateTitle.Foreground = Brush.Parse("#F87171");
                SummaryStateTitle.Text = Localization.Get(_settings.Language, "DownloadFailedTitle");
                SummaryStateSubtitle.Text = FormatFriendlyErrorMessage(_lastFailedError);
                DownloadSummaryMetricsPanel.IsVisible = true;
                SummaryRetryButton.IsVisible = true;
                SummaryViewLogsButton.IsVisible = true;
                SummaryResetButton.IsVisible = true;
                break;
        }
    }

    internal void UpdateSummaryLiveProgress(double percent, bool indeterminate, string statsText, string etaText, string? mediaTitle = null)
    {
        if (SummaryLiveProgressPanel == null || _downloadVisualState == DownloadVisualState.Paused) return;
        if (_downloadVisualState != DownloadVisualState.Downloading)
        {
            SetDownloadVisualState(DownloadVisualState.Downloading, primaryText: mediaTitle);
        }
        else if (!string.IsNullOrWhiteSpace(mediaTitle))
        {
            SummaryStateTitle.Text = mediaTitle;
        }

        SummaryLiveProgressBar.IsIndeterminate = indeterminate;
        SummaryLiveProgressBar.Value = percent;
        SummaryLivePercentText.Text = indeterminate ? "..." : $"{percent:F1}%";
        SummaryLiveStatsText.Text = statsText;
        SummaryLiveEtaText.Text = $"ETA: {etaText}";
        SummaryStateSubtitle.Text = statsText;
    }

    internal static string FormatFriendlyErrorMessage(string? rawError)
    {
        if (string.IsNullOrWhiteSpace(rawError)) return "Unknown download error. Check Console Logs.";
        if (rawError.Contains("403", StringComparison.OrdinalIgnoreCase) || rawError.Contains("Forbidden", StringComparison.OrdinalIgnoreCase))
            return "Access denied (HTTP 403). Try refreshing URL, updating engine, or attaching browser cookies.";
        if (rawError.Contains("Requested format is not available", StringComparison.OrdinalIgnoreCase))
            return "Requested quality/format is unavailable on the server. Pick 'Best Available' or inspect Streams.";
        if (rawError.Contains("DRM", StringComparison.OrdinalIgnoreCase) || rawError.Contains("encrypted", StringComparison.OrdinalIgnoreCase))
            return "Stream is DRM-protected and cannot be downloaded.";
        if (rawError.Contains("timed out", StringComparison.OrdinalIgnoreCase) || rawError.Contains("Unable to connect", StringComparison.OrdinalIgnoreCase))
            return "Network connection error or timeout. Check internet connection and click Retry.";
        var singleLine = rawError.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return singleLine.Length > 120 ? singleLine[..117] + "..." : singleLine;
    }

    private void SummaryOpenFileButton_Click(object? sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_lastCompletedFilePath) || !File.Exists(_lastCompletedFilePath))
        {
            SummaryOpenFolderButton_Click(sender, e);
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo { FileName = _lastCompletedFilePath, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            GlobalStatusText.Text = $"Cannot open file: {ex.Message}";
        }
    }

    private void SummaryOpenFolderButton_Click(object? sender, RoutedEventArgs e)
    {
        var dir = !string.IsNullOrWhiteSpace(_lastCompletedFilePath)
            ? Path.GetDirectoryName(_lastCompletedFilePath)
            : GetEffectiveOutputDirectory();
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) dir = GetEffectiveOutputDirectory();
        try
        {
            if (PlatformUtils.IsWindows && !string.IsNullOrWhiteSpace(_lastCompletedFilePath) && File.Exists(_lastCompletedFilePath))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"/select,\"{_lastCompletedFilePath}\"",
                    UseShellExecute = true
                });
            }
            else if (Directory.Exists(dir))
            {
                Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
            }
        }
        catch (Exception ex)
        {
            GlobalStatusText.Text = $"Cannot open folder: {ex.Message}";
        }
    }

    private void SummaryViewLogsButton_Click(object? sender, RoutedEventArgs e)
    {
        SelectNavPage(6);
    }

    private void SummaryResetButton_Click(object? sender, RoutedEventArgs e)
    {
        _lastCompletedFilePath = string.Empty;
        _lastCompletedFileSize = 0;
        _lastFailedError = string.Empty;
        ProgressCard.IsVisible = false;
        SetDownloadVisualState(DownloadVisualState.Idle);
    }

    private void QuickScheduleButton_Click(object? sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(UrlTextBox.Text))
        {
            UrlTextBox.Focus();
            GlobalStatusText.Text = "Enter a media URL first before scheduling.";
            return;
        }
        AddToQueueButton_Click(sender, e);
        QueueScheduleCheck.IsChecked = true;
        if (string.IsNullOrWhiteSpace(QueueScheduleTimeBox.Text))
        {
            QueueScheduleTimeBox.Text = DateTime.Now.AddHours(1).ToString("HH:00");
        }
        SelectNavPage(1);
        QueueScheduleTimeBox.Focus();
    }

    // --- Download Profiles CRUD Management ---

    private DownloadProfileModel? FindProfileByName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        return _settings.DownloadProfiles.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
               ?? BuiltInProfiles.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    private bool IsCustomProfileSelected(out DownloadProfileModel? customProfile)
    {
        var selectedName = DownloadProfileCombo?.SelectedItem?.ToString();
        customProfile = !string.IsNullOrWhiteSpace(selectedName)
            ? _settings.DownloadProfiles.FirstOrDefault(p => string.Equals(p.Name, selectedName, StringComparison.OrdinalIgnoreCase))
            : null;
        return customProfile != null;
    }

    private void PopulateDownloadProfilesCombo()
    {
        if (DownloadProfileCombo == null) return;
        _isLoadingProfile = true;
        try
        {
            DownloadProfileCombo.Items.Clear();
            foreach (var p in BuiltInProfiles)
            {
                DownloadProfileCombo.Items.Add(p.Name);
            }
            foreach (var custom in _settings.DownloadProfiles)
            {
                if (!BuiltInProfiles.Any(b => string.Equals(b.Name, custom.Name, StringComparison.OrdinalIgnoreCase)))
                {
                    DownloadProfileCombo.Items.Add(custom.Name);
                }
            }

            int matchIdx = 0;
            var targetName = !string.IsNullOrWhiteSpace(_settings.SelectedProfileName)
                ? _settings.SelectedProfileName
                : _settings.DefaultProfileName;
            if (!string.IsNullOrWhiteSpace(targetName))
            {
                for (int i = 0; i < DownloadProfileCombo.Items.Count; i++)
                {
                    if (string.Equals(DownloadProfileCombo.Items[i]?.ToString(), targetName, StringComparison.OrdinalIgnoreCase))
                    {
                        matchIdx = i;
                        break;
                    }
                }
            }
            DownloadProfileCombo.SelectedIndex = matchIdx;
            UpdateProfileButtonsVisibility();
        }
        finally
        {
            _isLoadingProfile = false;
        }
    }

    private void UpdateProfileButtonsVisibility()
    {
        bool isCustom = IsCustomProfileSelected(out _);
        if (UpdateProfileButton != null) UpdateProfileButton.IsVisible = isCustom;
        if (RenameProfileButton != null) RenameProfileButton.IsVisible = isCustom;
        if (DeleteProfileButton != null) DeleteProfileButton.IsVisible = isCustom;
        if (!isCustom) ResetDeleteConfirm();

        var selectedName = DownloadProfileCombo?.SelectedItem?.ToString();
        bool isDefault = !string.IsNullOrWhiteSpace(selectedName) &&
                         string.Equals(selectedName, _settings.DefaultProfileName, StringComparison.OrdinalIgnoreCase);
        if (DefaultProfileStarIcon != null)
        {
            DefaultProfileStarIcon.Foreground = Brush.Parse(isDefault ? "#FBBF24" : "#64748B");
        }
    }

    private void ResetDeleteConfirm()
    {
        _pendingDeleteConfirm = false;
        if (DeleteProfileConfirmText != null) DeleteProfileConfirmText.IsVisible = false;
    }

    private void DownloadProfileCombo_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        ResetDeleteConfirm();
        UpdateProfileButtonsVisibility();
        if (_isLoadingProfile || DownloadProfileCombo?.SelectedItem == null) return;
        var name = DownloadProfileCombo.SelectedItem.ToString();
        if (string.IsNullOrWhiteSpace(name)) return;

        var profile = FindProfileByName(name);
        if (profile == null) return;

        ApplyDownloadProfile(profile);
        _settings.SelectedProfileName = profile.Name;
        SaveUserSettings();
        GlobalStatusText.Text = $"Applied download profile: {profile.Name}";
    }

    internal void ApplyDownloadProfile(DownloadProfileModel profile)
    {
        _isLoadingProfile = true;
        try
        {
            QualityComboBox.SelectedIndex = Math.Clamp(profile.QualityIndex, 0, Math.Max(0, QualityComboBox.ItemCount - 1));
            CodecComboBox.SelectedIndex = Math.Clamp(profile.CodecIndex, 0, Math.Max(0, CodecComboBox.ItemCount - 1));
            AudioOnlyCheck.IsChecked = profile.AudioOnly;
            AudioFormatComboBox.SelectedIndex = Math.Clamp(profile.AudioFormatIndex, 0, Math.Max(0, AudioFormatComboBox.ItemCount - 1));
            FragmentsNumeric.Value = Math.Clamp(profile.ConcurrentFragments, 1, 16);
            OrganizeComboBox.SelectedIndex = Math.Clamp(profile.OrganizeIndex, 0, Math.Max(0, OrganizeComboBox.ItemCount - 1));
            EmbedMetadataCheck.IsChecked = profile.EmbedMetadata;
            EmbedThumbnailCheck.IsChecked = profile.EmbedThumbnail;
            EmbedSubsCheck.IsChecked = profile.EmbedSubs;
            WriteThumbnailCheck.IsChecked = profile.WriteThumbnail;
            AutoChecksumCheck.IsChecked = profile.AutoChecksum;
            CleanFilenamesCheck.IsChecked = profile.CleanFilenames;
            SponsorBlockCheck.IsChecked = profile.SponsorBlockEnabled;
            UpdateAudioModeVideoCardState();
            SyncQualityPillsHighlight();
            UpdateDownloadSummary();
        }
        finally
        {
            _isLoadingProfile = false;
        }
    }

    private DownloadProfileModel SnapshotCurrentProfile(string profileName) => new()
    {
        Name = profileName,
        QualityIndex = QualityComboBox.SelectedIndex,
        CodecIndex = CodecComboBox.SelectedIndex,
        AudioOnly = AudioOnlyCheck.IsChecked == true,
        AudioFormatIndex = AudioFormatComboBox.SelectedIndex,
        ConcurrentFragments = (int)(FragmentsNumeric.Value ?? 4),
        OrganizeIndex = OrganizeComboBox.SelectedIndex,
        EmbedMetadata = EmbedMetadataCheck.IsChecked == true,
        EmbedThumbnail = EmbedThumbnailCheck.IsChecked == true,
        EmbedSubs = EmbedSubsCheck.IsChecked == true,
        WriteThumbnail = WriteThumbnailCheck.IsChecked == true,
        AutoChecksum = AutoChecksumCheck.IsChecked == true,
        CleanFilenames = CleanFilenamesCheck.IsChecked == true,
        SponsorBlockEnabled = SponsorBlockCheck.IsChecked == true,
    };

    private void SaveProfileButton_Click(object? sender, RoutedEventArgs e)
    {
        _isRenamingProfile = false;
        ResetDeleteConfirm();
        if (ProfileEditorBar != null && ProfileNameInputBox != null)
        {
            ProfileNameInputBox.Text = $"Custom ({GetSelectedQualityString()}, {DateTime.Now:HHmm})";
            ProfileEditorBar.IsVisible = true;
            ProfileNameInputBox.Focus();
            ProfileNameInputBox.SelectAll();
        }
    }

    private void UpdateProfileButton_Click(object? sender, RoutedEventArgs e)
    {
        if (!IsCustomProfileSelected(out var existing) || existing == null) return;
        int idx = _settings.DownloadProfiles.IndexOf(existing);
        if (idx >= 0)
        {
            _settings.DownloadProfiles[idx] = SnapshotCurrentProfile(existing.Name);
            SaveUserSettings();
            GlobalStatusText.Text = $"{Localization.Get(_settings.Language, "ProfileSaved")} ({existing.Name})";
        }
    }

    private void RenameProfileButton_Click(object? sender, RoutedEventArgs e)
    {
        if (!IsCustomProfileSelected(out var existing) || existing == null) return;
        _isRenamingProfile = true;
        ResetDeleteConfirm();
        if (ProfileEditorBar != null && ProfileNameInputBox != null)
        {
            ProfileNameInputBox.Text = existing.Name;
            ProfileEditorBar.IsVisible = true;
            ProfileNameInputBox.Focus();
            ProfileNameInputBox.SelectAll();
        }
    }

    private void DeleteProfileButton_Click(object? sender, RoutedEventArgs e)
    {
        if (!IsCustomProfileSelected(out var existing) || existing == null) return;
        if (!_pendingDeleteConfirm)
        {
            _pendingDeleteConfirm = true;
            if (DeleteProfileConfirmText != null) DeleteProfileConfirmText.IsVisible = true;
            return;
        }
        ResetDeleteConfirm();
        var deletedName = existing.Name;
        _settings.DownloadProfiles.Remove(existing);
        if (string.Equals(_settings.SelectedProfileName, deletedName, StringComparison.OrdinalIgnoreCase))
            _settings.SelectedProfileName = string.Empty;
        if (string.Equals(_settings.DefaultProfileName, deletedName, StringComparison.OrdinalIgnoreCase))
            _settings.DefaultProfileName = string.Empty;
        PopulateDownloadProfilesCombo();
        SaveUserSettings();
        GlobalStatusText.Text = $"Deleted profile: {deletedName}";
    }

    private void SetDefaultProfileButton_Click(object? sender, RoutedEventArgs e)
    {
        var selectedName = DownloadProfileCombo?.SelectedItem?.ToString();
        if (string.IsNullOrWhiteSpace(selectedName)) return;

        bool alreadyDefault = string.Equals(_settings.DefaultProfileName, selectedName, StringComparison.OrdinalIgnoreCase);
        _settings.DefaultProfileName = alreadyDefault ? string.Empty : selectedName;
        UpdateProfileButtonsVisibility();
        SaveUserSettings();
        GlobalStatusText.Text = alreadyDefault
            ? "Cleared default startup profile."
            : $"Default startup profile set: {selectedName}";
    }

    private void ProfileNameInputBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ConfirmProfileSaveButton_Click(sender, e);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CancelProfileEditorButton_Click(sender, e);
            e.Handled = true;
        }
    }

    private void ConfirmProfileSaveButton_Click(object? sender, RoutedEventArgs e)
    {
        var name = ProfileNameInputBox?.Text?.Trim();
        if (string.IsNullOrWhiteSpace(name)) return;
        if (BuiltInProfiles.Any(b => string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            name = $"{name} (Custom)";
        }

        if (_isRenamingProfile && IsCustomProfileSelected(out var existing) && existing != null)
        {
            var oldName = existing.Name;
            existing.Name = name;
            if (string.Equals(_settings.DefaultProfileName, oldName, StringComparison.OrdinalIgnoreCase))
            {
                _settings.DefaultProfileName = name;
            }
        }
        else
        {
            var profile = SnapshotCurrentProfile(name);
            _settings.DownloadProfiles.RemoveAll(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
            _settings.DownloadProfiles.Add(profile);
        }

        _settings.SelectedProfileName = name;
        if (ProfileEditorBar != null) ProfileEditorBar.IsVisible = false;
        _isRenamingProfile = false;
        PopulateDownloadProfilesCombo();
        SaveUserSettings();
        GlobalStatusText.Text = $"{Localization.Get(_settings.Language, "ProfileSaved")} ({name})";
    }

    private void CancelProfileEditorButton_Click(object? sender, RoutedEventArgs e)
    {
        _isRenamingProfile = false;
        if (ProfileEditorBar != null) ProfileEditorBar.IsVisible = false;
    }

    // --- Event-Driven Notifications with Deduplication & Unread Count ---

    internal void RecordAppNotification(string title, string message, string accentHex = "#38BDF8")
    {
        var dedupeKey = $"{title}|{message}";
        var now = Environment.TickCount64;
        if (dedupeKey == _lastNotifDedupeKey && now - _lastNotifDedupeMs < 1500)
        {
            return;
        }
        _lastNotifDedupeKey = dedupeKey;
        _lastNotifDedupeMs = now;

        void AddEntry()
        {
            _appNotifications.Insert(0, new NotificationEntry(DateTime.Now.ToString("HH:mm"), title, message, accentHex));
            while (_appNotifications.Count > 25)
            {
                _appNotifications.RemoveAt(_appNotifications.Count - 1);
            }
            if (NotificationPopupBorder == null || !NotificationPopupBorder.IsVisible)
            {
                _unreadNotificationCount++;
            }
            UpdateNotificationBadge();
        }

        if (Dispatcher.UIThread.CheckAccess())
        {
            AddEntry();
        }
        else
        {
            Dispatcher.UIThread.Post(AddEntry);
        }
    }

    private void UpdateNotificationBadge()
    {
        if (NotificationCountBadge != null && NotificationCountText != null)
        {
            NotificationCountBadge.IsVisible = _unreadNotificationCount > 0;
            NotificationCountText.Text = _unreadNotificationCount > 99 ? "99+" : _unreadNotificationCount.ToString();
        }
        if (EmptyNotificationsText != null)
        {
            EmptyNotificationsText.IsVisible = _appNotifications.Count == 0;
        }
    }

    private void NotificationsButton_Click(object? sender, RoutedEventArgs e)
    {
        if (NotificationPopupBorder == null) return;
        bool opening = !NotificationPopupBorder.IsVisible;
        NotificationPopupBorder.IsVisible = opening;
        if (opening)
        {
            _unreadNotificationCount = 0;
            UpdateNotificationBadge();
        }
    }

    private void ClearNotificationsButton_Click(object? sender, RoutedEventArgs e)
    {
        _appNotifications.Clear();
        _unreadNotificationCount = 0;
        UpdateNotificationBadge();
    }

    private void SettingsOrganizeCombo_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (SettingsOrganizeComboBox == null || OrganizeComboBox == null) return;
        OrganizeComboBox.SelectedIndex = Math.Clamp(SettingsOrganizeComboBox.SelectedIndex, 0, Math.Max(0, OrganizeComboBox.ItemCount - 1));
        SaveUserSettings();
    }

    private void SettingsThemeButton_Click(object? sender, RoutedEventArgs e)
    {
        if (ThemeComboBox.ItemCount <= 0) return;
        ThemeComboBox.SelectedIndex = (ThemeComboBox.SelectedIndex + 1) % ThemeComboBox.ItemCount;
    }

    private void WatchClipboardCheck_Changed(object? sender, RoutedEventArgs e)
    {
        _settings.WatchClipboard = WatchClipboardCheck.IsChecked == true;
        SaveUserSettings();
    }

    private void AutoScanDownloadsCheck_Changed(object? sender, RoutedEventArgs e)
    {
        _settings.AutoScanDownloads = AutoScanDownloadsCheck.IsChecked == true;
        SaveUserSettings();
    }

    private async void AboutVerifyRuntimeButton_Click(object? sender, RoutedEventArgs e)
    {
        AboutVerifyRuntimeButton.IsEnabled = false;
        AboutRuntimeStatusText.Text = Localization.Get(_settings.Language, "VerifyingRuntime");
        BeginGlobalActivity("Verifying FFmpeg, Deno & yt-dlp runtime...");
        try
        {
            var res = await _client.RepairRuntimeAsync();
            AboutRuntimeStatusText.Text = res?.Message ?? "Runtime tools verified.";
            OnRawOutputReceived(this, $"[Runtime] {AboutRuntimeStatusText.Text}");
        }
        catch (Exception ex)
        {
            AboutRuntimeStatusText.Text = ex.Message;
        }
        finally
        {
            AboutVerifyRuntimeButton.IsEnabled = true;
            EndGlobalActivity();
        }
    }

    internal void UpdateEmptyStates()
    {
        if (QueueEmptyState != null && QueueListBox != null)
            QueueEmptyState.IsVisible = _queueItems.Count == 0;
        if (SidebarQueueCountBadge != null && SidebarQueueCountText != null)
        {
            int activeOrPending = _queueItems.Count(q => q.Status != QueueItemStatus.Completed);
            SidebarQueueCountBadge.IsVisible = activeOrPending > 0;
            SidebarQueueCountText.Text = activeOrPending.ToString();
        }
        if (StreamsEmptyState != null && StreamsListBox != null && StreamsLoadingPanel != null)
            StreamsEmptyState.IsVisible = !StreamsLoadingPanel.IsVisible && StreamsListBox.ItemCount == 0;
        if (HistoryEmptyState != null && HistoryListBox != null && HistoryLoadingBar != null)
            HistoryEmptyState.IsVisible = !HistoryLoadingBar.IsVisible && HistoryListBox.ItemCount == 0;
        if (SubscriptionsEmptyState != null && SubscriptionListBox != null && SubscriptionLoadingBar != null)
            SubscriptionsEmptyState.IsVisible = !SubscriptionLoadingBar.IsVisible && _subscriptions.Count == 0;
    }

    internal bool HandleShellKeyShortcut(Key key, KeyModifiers modifiers)
    {
        if (modifiers.HasFlag(KeyModifiers.Control) && !modifiers.HasFlag(KeyModifiers.Shift))
        {
            if (key == Key.L || key == Key.K)
            {
                SelectNavPage(0);
                UrlTextBox.Focus();
                UrlTextBox.SelectAll();
                return true;
            }
            if (key == Key.B)
            {
                SidebarToggleButton_Click(this, new RoutedEventArgs());
                return true;
            }
            if (key == Key.Enter && MainTabControl.SelectedIndex == 0 && DownloadButton.IsVisible && DownloadButton.IsEnabled)
            {
                DownloadButton_Click(this, new RoutedEventArgs());
                return true;
            }
            if (key >= Key.D1 && key <= Key.D9)
            {
                SelectNavPage(key - Key.D1);
                return true;
            }
        }
        return false;
    }

    internal void ApplyShellLanguage(Func<string, string> t)
    {
        NavDownloadText.Text = t("NavDownload");
        NavQueueText.Text = t("NavQueue");
        NavStreamsText.Text = t("NavStreams");
        NavHistoryText.Text = t("NavHistory");
        NavSubscriptionsText.Text = t("NavSubscriptions");
        SidebarToolsHeader.Text = t("NavToolsGroup");
        NavAiStudioText.Text = t("NavAiStudio");
        NavLogsText.Text = t("NavLogs");
        SidebarAppHeader.Text = t("NavAppGroup");
        NavPrivacyText.Text = t("NavPrivacy");
        NavSettingsText.Text = t("NavSettings");
        NavCreditsText.Text = t("NavCredits");
        NavAboutText.Text = t("NavAbout");
        SidebarEngineStatusText.Text = t("EngineReady");

        ToolTip.SetTip(SidebarToggleButton, t("SidebarToggleTip"));
        ToolTip.SetTip(NavDownloadButton, $"{t("NavDownload")} (Ctrl+1)");
        ToolTip.SetTip(NavQueueButton, $"{t("NavQueue")} (Ctrl+2)");
        ToolTip.SetTip(NavStreamsButton, $"{t("NavStreams")} (Ctrl+3)");
        ToolTip.SetTip(NavHistoryButton, $"{t("NavHistory")} (Ctrl+4)");
        ToolTip.SetTip(NavSubscriptionsButton, $"{t("NavSubscriptions")} (Ctrl+5)");
        ToolTip.SetTip(NavAiStudioButton, $"{t("NavAiStudio")} (Ctrl+6)");
        ToolTip.SetTip(NavLogsButton, $"{t("NavLogs")} (Ctrl+7)");
        ToolTip.SetTip(NavPrivacyButton, $"{t("NavPrivacy")} (Ctrl+8)");
        ToolTip.SetTip(NavSettingsButton, $"{t("NavSettings")} (Ctrl+9)");
        ToolTip.SetTip(NavCreditsButton, t("NavCredits"));
        ToolTip.SetTip(NavAboutButton, t("NavAbout"));

        VideoSettingsHeader.Text = t("VideoSettings");
        AudioSettingsHeader.Text = t("AudioSettings");
        AudioOnlyCheck.Content = t("DownloadAudioOnly");
        AudioFormatHeader.Text = t("AudioFormat");
        PerformanceSettingsHeader.Text = t("Performance");
        StorageSettingsHeader.Text = t("Storage");
        AuthSettingsHeader.Text = t("Authentication");
        MetadataSectionHeader.Text = t("MetadataSection");
        AdvancedSummaryHint.Text = t("AdvancedHint");
        AudioAvailabilityText.Text = t("AudioAvailable");

        SummaryQualityLabel.Text = t("SelectedQuality");
        SummarySizeLabel.Text = t("EstimatedSize");
        SummaryDestLabel.Text = t("Destination");
        QuickScheduleButtonText.Text = t("ScheduleDownload");
        SummaryOpenFileText.Text = t("OpenFile");
        SummaryOpenFolderText.Text = t("OpenFolder");
        SummaryRetryText.Text = t("RetryDownload");
        SummaryViewLogsText.Text = t("ViewLogs");
        SummaryResetButton.Content = t("ResetIdle");
        RetryMetadataButton.Content = t("RetryMetadata");
        MetadataErrorLogsButton.Content = t("ViewLogs");
        BatchUrlsToQueueButton.Content = t("SendBatchToQueue");
        RecentUrlsHeaderText.Text = t("RecentUrlsTip");
        ToolTip.SetTip(RecentUrlsButton, t("RecentUrlsTip"));

        ToolTip.SetTip(SaveProfileButton, t("SaveNewProfileTip"));
        ToolTip.SetTip(UpdateProfileButton, t("UpdateProfileTip"));
        ToolTip.SetTip(RenameProfileButton, t("RenameProfileTip"));
        ToolTip.SetTip(DeleteProfileButton, t("DeleteProfileTip"));
        ToolTip.SetTip(SetDefaultProfileButton, t("DefaultProfileTip"));
        DeleteProfileConfirmText.Text = t("ConfirmDelete");
        ProfileNameInputBox.Watermark = t("ProfileNameWatermark");
        ConfirmProfileSaveButton.Content = t("SaveAction");

        NotificationsButtonText.Text = t("Notifications");
        NotificationHeaderText.Text = t("Notifications");
        ClearNotificationsButton.Content = t("ClearNotifications");
        EmptyNotificationsText.Text = t("NoNotifications");

        QueueEmptyTitle.Text = t("EmptyQueueTitle");
        QueueEmptyDesc.Text = t("EmptyQueueDesc");
        StreamsEmptyTitle.Text = t("EmptyStreamsTitle");
        StreamsEmptyDesc.Text = t("EmptyStreamsDesc");
        HistoryEmptyTitle.Text = t("EmptyHistoryTitle");
        HistoryEmptyDesc.Text = t("EmptyHistoryDesc");
        SubscriptionsEmptyTitle.Text = t("EmptySubsTitle");
        SubscriptionsEmptyDesc.Text = t("EmptySubsDesc");

        SettingsPageTitle.Text = t("SettingsHeader");
        SettingsPageSubtitle.Text = t("SettingsSubtitle");
        WatchClipboardCheck.Content = t("WatchClipboard");
        AutoScanDownloadsCheck.Content = t("AutoScanDownloads");
        AboutPageTitle.Text = t("AboutHeader");
        AboutPageSubtitle.Text = t("AboutSubtitle");
        AboutVerifyRuntimeText.Text = t("VerifyRuntime");

        UpdateAudioModeVideoCardState();
        UpdateNavHighlightForSelectedTab();
        UpdateDownloadSummary();
    }
}
