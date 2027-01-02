using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using UniversalDownloader.Core;
using UniversalDownloader.Core.Models;

namespace UniversalDownloader.Avalonia;

public sealed record NotificationEntry(
    string Timestamp,
    string Title,
    string Message,
    string AccentHex
);

public partial class MainWindow
{
    private readonly ObservableCollection<NotificationEntry> _appNotifications = new();
    private bool _isSidebarCollapsed;
    private bool _isSyncingAudioControls;
    private bool _isLoadingProfile;
    private bool _downloadOptionsExpanded = true;

    private static readonly DownloadProfileModel[] BuiltInProfiles =
    [
        new() { Name = "Default (Best Available)", QualityIndex = 0, CodecIndex = 0, AudioOnly = false, AudioFormatIndex = 0, ConcurrentFragments = 4, OrganizeIndex = 0, EmbedMetadata = true, EmbedThumbnail = true },
        new() { Name = "High-Quality Audio (MP3 320k)", QualityIndex = 4, CodecIndex = 0, AudioOnly = true, AudioFormatIndex = 1, ConcurrentFragments = 4, OrganizeIndex = 0, EmbedMetadata = true, EmbedThumbnail = true },
        new() { Name = "Archival 1080p + Subtitles", QualityIndex = 1, CodecIndex = 1, AudioOnly = false, AudioFormatIndex = 0, ConcurrentFragments = 6, OrganizeIndex = 1, EmbedMetadata = true, EmbedThumbnail = true, EmbedSubs = true, WriteThumbnail = true },
        new() { Name = "Fast Social Clip (720p Clean)", QualityIndex = 2, CodecIndex = 1, AudioOnly = false, AudioFormatIndex = 0, ConcurrentFragments = 6, OrganizeIndex = 0, EmbedMetadata = true, EmbedThumbnail = false, CleanFilenames = true },
    ];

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
        SelectNavPage(0);

        QualityComboBox.SelectionChanged += (_, _) =>
        {
            SyncAudioCheckFromQualityCombo();
            UpdateDownloadSummary();
        };
        CodecComboBox.SelectionChanged += (_, _) => UpdateDownloadSummary();
        OutputDirBox.TextChanged += (_, _) => UpdateDownloadSummary();
        MainTabControl.SelectionChanged += (_, _) => UpdateNavHighlightForSelectedTab();

        SizeChanged += MainWindow_SizeChanged;
        UpdateDownloadSummary();
        UpdateEmptyStates();
    }

    private void MainWindow_SizeChanged(object? sender, SizeChangedEventArgs e)
    {
        bool compact = e.NewSize.Width < 960;
        if (DownloadOptionsSectionsGrid != null)
        {
            if (compact)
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
            if (e.NewSize.Width < 980)
            {
                DownloadSummaryGrid.ColumnDefinitions = ColumnDefinitions.Parse("*,Auto");
                Grid.SetRow(DownloadSummaryStatusBlock, 0); Grid.SetColumn(DownloadSummaryStatusBlock, 0); Grid.SetRowSpan(DownloadSummaryStatusBlock, 1);
                Grid.SetRow(DownloadSummaryMetricsPanel, 1); Grid.SetColumn(DownloadSummaryMetricsPanel, 0);
                DownloadSummaryMetricsPanel.Margin = new Thickness(0, 8, 0, 0);
                Grid.SetRow(DownloadSummaryActionsPanel, 0); Grid.SetColumn(DownloadSummaryActionsPanel, 1); Grid.SetRowSpan(DownloadSummaryActionsPanel, 2);
            }
            else
            {
                DownloadSummaryGrid.ColumnDefinitions = ColumnDefinitions.Parse("Auto,*,16,Auto,16,Auto");
                Grid.SetRow(DownloadSummaryStatusBlock, 0); Grid.SetColumn(DownloadSummaryStatusBlock, 0); Grid.SetRowSpan(DownloadSummaryStatusBlock, 1);
                Grid.SetRow(DownloadSummaryMetricsPanel, 0); Grid.SetColumn(DownloadSummaryMetricsPanel, 3);
                DownloadSummaryMetricsPanel.Margin = new Thickness(0);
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
        SidebarBrandStack.IsVisible = expanded;
        SidebarToolsHeader.IsVisible = expanded;
        SidebarAppHeader.IsVisible = expanded;
        SidebarEngineTextStack.IsVisible = expanded;

        TextBlock[] labels =
        [
            NavDownloadText, NavQueueText, NavStreamsText, NavHistoryText, NavSubscriptionsText,
            NavAiStudioText, NavLogsText, NavPrivacyText, NavSettingsText, NavCreditsText, NavAboutText
        ];
        foreach (var lbl in labels)
        {
            if (lbl != null) lbl.IsVisible = expanded;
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
        UrlTextBox.Focus();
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
        }
        finally
        {
            _isSyncingAudioControls = false;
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
        if (sender is Button btn && btn.DataContext is string qLabel && !string.IsNullOrWhiteSpace(qLabel))
        {
            if (qLabel.Contains("Audio", StringComparison.OrdinalIgnoreCase))
            {
                AudioOnlyCheck.IsChecked = true;
            }
            else
            {
                AudioOnlyCheck.IsChecked = false;
                SelectQualityItemMatching(qLabel.Split(' ')[0]);
            }
            UpdateDownloadSummary();
            GlobalStatusText.Text = $"Selected quality: {qLabel}";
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

        if (!_isDownloading && !_isDownloadPaused && SummaryStateTitle != null)
        {
            bool hasUrl = !string.IsNullOrWhiteSpace(UrlTextBox?.Text);
            SummaryStateTitle.Text = Localization.Get(_settings.Language, "ReadyToDownload");
            SummaryStateSubtitle.Text = hasUrl
                ? Localization.Get(_settings.Language, "ConfigureAndDownload")
                : (_settings.Language == "ar" ? "أدخل رابط وسائط بالأعلى للبدء" : "Enter a media URL above to start");
        }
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
            if (!string.IsNullOrWhiteSpace(_settings.SelectedProfileName))
            {
                for (int i = 0; i < DownloadProfileCombo.Items.Count; i++)
                {
                    if (string.Equals(DownloadProfileCombo.Items[i]?.ToString(), _settings.SelectedProfileName, StringComparison.OrdinalIgnoreCase))
                    {
                        matchIdx = i;
                        break;
                    }
                }
            }
            DownloadProfileCombo.SelectedIndex = matchIdx;
        }
        finally
        {
            _isLoadingProfile = false;
        }
    }

    private void DownloadProfileCombo_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_isLoadingProfile || DownloadProfileCombo?.SelectedItem == null) return;
        var name = DownloadProfileCombo.SelectedItem.ToString();
        if (string.IsNullOrWhiteSpace(name)) return;

        var profile = _settings.DownloadProfiles.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
                      ?? BuiltInProfiles.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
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
            UpdateDownloadSummary();
        }
        finally
        {
            _isLoadingProfile = false;
        }
    }

    private void SaveProfileButton_Click(object? sender, RoutedEventArgs e)
    {
        var profileName = $"Custom ({GetSelectedQualityString()}, {DateTime.Now:HHmm})";
        var profile = new DownloadProfileModel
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
        _settings.DownloadProfiles.RemoveAll(p => string.Equals(p.Name, profileName, StringComparison.OrdinalIgnoreCase));
        _settings.DownloadProfiles.Add(profile);
        _settings.SelectedProfileName = profileName;
        PopulateDownloadProfilesCombo();
        SaveUserSettings();
        GlobalStatusText.Text = $"{Localization.Get(_settings.Language, "ProfileSaved")} ({profileName})";
    }

    internal void RecordAppNotification(string title, string message, string accentHex = "#38BDF8")
    {
        void AddEntry()
        {
            _appNotifications.Insert(0, new NotificationEntry(DateTime.Now.ToString("HH:mm"), title, message, accentHex));
            while (_appNotifications.Count > 25)
            {
                _appNotifications.RemoveAt(_appNotifications.Count - 1);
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
        int count = _appNotifications.Count;
        if (NotificationCountBadge != null && NotificationCountText != null)
        {
            NotificationCountBadge.IsVisible = count > 0;
            NotificationCountText.Text = count > 99 ? "99+" : count.ToString();
        }
        if (EmptyNotificationsText != null)
        {
            EmptyNotificationsText.IsVisible = count == 0;
        }
    }

    private void NotificationsButton_Click(object? sender, RoutedEventArgs e)
    {
        if (NotificationPopupBorder != null)
        {
            NotificationPopupBorder.IsVisible = !NotificationPopupBorder.IsVisible;
        }
    }

    private void ClearNotificationsButton_Click(object? sender, RoutedEventArgs e)
    {
        _appNotifications.Clear();
        UpdateNotificationBadge();
    }

    private void SettingsOrganizeCombo_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (SettingsOrganizeComboBox == null || OrganizeComboBox == null) return;
        OrganizeComboBox.SelectedIndex = Math.Clamp(SettingsOrganizeComboBox.SelectedIndex, 0, Math.Max(0, OrganizeComboBox.ItemCount - 1));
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
            if (key == Key.Enter && MainTabControl.SelectedIndex == 0 && DownloadButton.IsEnabled)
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

        VideoSettingsHeader.Text = t("VideoSettings");
        AudioSettingsHeader.Text = t("AudioSettings");
        AudioOnlyCheck.Content = t("DownloadAudioOnly");
        AudioFormatHeader.Text = t("AudioFormat");
        PerformanceSettingsHeader.Text = t("Performance");
        StorageSettingsHeader.Text = t("Storage");
        AuthSettingsHeader.Text = t("Authentication");
        MetadataSectionHeader.Text = t("MetadataSection");
        AdvancedSummaryHint.Text = t("AdvancedHint");

        SummaryQualityLabel.Text = t("SelectedQuality");
        SummarySizeLabel.Text = t("EstimatedSize");
        SummaryDestLabel.Text = t("Destination");
        QuickScheduleButtonText.Text = t("ScheduleDownload");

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

        UpdateNavHighlightForSelectedTab();
        UpdateDownloadSummary();
    }
}
