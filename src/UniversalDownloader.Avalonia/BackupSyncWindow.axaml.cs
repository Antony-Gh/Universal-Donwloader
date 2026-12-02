using System;
using System.IO;
using System.Linq;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using UniversalDownloader.Core;

namespace UniversalDownloader.Avalonia;

public partial class BackupSyncWindow : Window
{
    private readonly UserSettings _settings;
    private readonly string _outputDirectory;
    private readonly bool _isArabic;
    private CancellationTokenSource? _syncCts;

    public bool SettingsSaved { get; private set; }
    public bool BundleImported { get; private set; }

    public BackupSyncWindow() : this(new UserSettings(), string.Empty, false)
    {
    }

    public BackupSyncWindow(UserSettings settings, string outputDirectory, bool isArabic = false)
    {
        InitializeComponent();
        _settings = settings;
        _outputDirectory = outputDirectory;
        _isArabic = isArabic;

        if (_isArabic)
        {
            FlowDirection = FlowDirection.RightToLeft;
            Title = "النسخ الاحتياطي السحابي والمزامنة";
            HeaderTitleText.Text = "النسخ الاحتياطي السحابي والمزامنة";
            HeaderSubtitleText.Text = "نسخ التحميلات تلقائياً إلى OneDrive أو Google Drive أو Dropbox أو WebDAV/NAS/S3، مع تصدير واستيراد الإعدادات والقواعد والسجل.";
            AutoBackupCheck.Content = "نسخ كل تحميل مكتمل تلقائياً إلى مجلد/سحابة النسخ الاحتياطي";
            DetectedCloudsLabel.Text = "مجلدات التخزين السحابي المكتشفة (اختيار بنقرة واحدة):";
            TargetLabel.Text = "وجهة النسخ الاحتياطي (مجلد سحابي، NAS، رابط WebDAV، أو s3://)";
            BrowseFolderButton.Content = "استعراض...";
            UserLabel.Text = "اسم المستخدم / مفتاح الوصول (اختياري)";
            PassLabel.Text = "كلمة المرور / المفتاح السري (اختياري)";
            MirrorNowButton.Content = "مزامنة التحميلات الآن";
            BundleHeaderText.Text = "حزمة نقل الإعدادات والقواعد والسجل";
            BundleDescText.Text = "تصدير إعداداتك وقواعدك الذكية وسجل التحميلات في ملف ZIP واحد لنقلها إلى جهاز آخر.";
            ExportBundleButton.Content = "تصدير حزمة المزامنة (.zip)";
            ImportBundleButton.Content = "استيراد حزمة المزامنة (.zip)";
            FooterHintText.Text = "تُطبق الإعدادات تلقائياً على جميع التحميلات القادمة.";
            CloseButton.Content = "إلغاء";
            SaveButton.Content = "حفظ الإعدادات";
        }

        AutoBackupCheck.IsChecked = _settings.AutoBackupEnabled;
        BackupTargetBox.Text = _settings.BackupTarget;
        BackupUserBox.Text = _settings.BackupUsername;
        BackupPassBox.Text = _settings.BackupPassword;

        PopulateDetectedCloudDrives();
        Closed += (_, _) => _syncCts?.Cancel();
    }

    private void PopulateDetectedCloudDrives()
    {
        var drives = BackupSyncService.DetectCloudSyncFolders();
        if (drives.Count == 0) return;

        DetectedCloudsPanel.IsVisible = true;
        foreach (var drive in drives)
        {
            var btn = new Button
            {
                Content = drive.Provider,
                Margin = new Thickness(0, 0, 8, 6),
                Padding = new Thickness(10, 5),
                Background = Brush.Parse("#1E293B"),
                Foreground = Brush.Parse("#38BDF8"),
                FontSize = 11,
            };
            ToolTip.SetTip(btn, drive.FolderPath);
            btn.Click += (_, _) =>
            {
                BackupTargetBox.Text = drive.FolderPath;
                AutoBackupCheck.IsChecked = true;
            };
            DetectedCloudsWrap.Children.Add(btn);
        }
    }

    private async void BrowseFolderButton_Click(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;
        var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Select Backup / Cloud Sync Folder",
            AllowMultiple = false,
        });
        var path = folders.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
            BackupTargetBox.Text = path;
    }

    private async void MirrorNowButton_Click(object? sender, RoutedEventArgs e)
    {
        var target = BackupTargetBox.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(target))
        {
            MirrorStatusText.Text = _isArabic ? "يرجى تحديد مجلد أو رابط وجهة أولاً." : "Enter or browse a backup destination first.";
            return;
        }
        if (string.IsNullOrWhiteSpace(_outputDirectory) || !Directory.Exists(_outputDirectory))
        {
            MirrorStatusText.Text = _isArabic ? "مجلد التحميلات غير موجود بعد." : "Download directory does not exist yet.";
            return;
        }

        _syncCts?.Cancel();
        _syncCts = new CancellationTokenSource();
        MirrorNowButton.IsEnabled = false;
        SyncProgressBar.IsVisible = true;
        MirrorStatusText.Text = _isArabic ? "جاري المزامنة..." : "Syncing files...";

        try
        {
            var progress = new Progress<string>(msg =>
                Dispatcher.UIThread.Post(() => MirrorStatusText.Text = msg));

            var summary = await BackupSyncService.SyncDirectoryNowAsync(
                _outputDirectory,
                target,
                BackupUserBox.Text?.Trim(),
                BackupPassBox.Text?.Trim(),
                progress,
                _syncCts.Token);

            MirrorStatusText.Text = _isArabic
                ? $"اكتملت المزامنة: {summary.CopiedCount} ملف جديد، {summary.SkippedCount} متطابق ({PlatformUtils.FormatBytes(summary.BytesTransferred)})"
                : $"Sync complete: {summary.CopiedCount} copied, {summary.SkippedCount} up-to-date, {summary.FailedCount} failed ({PlatformUtils.FormatBytes(summary.BytesTransferred)})";
        }
        catch (Exception ex)
        {
            MirrorStatusText.Text = ex.Message;
        }
        finally
        {
            MirrorNowButton.IsEnabled = true;
            SyncProgressBar.IsVisible = false;
        }
    }

    private async void ExportBundleButton_Click(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;

        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export Universal Downloader Sync Bundle",
            SuggestedFileName = $"UniversalDownloader-Backup-{DateTime.Now:yyyyMMdd}.zip",
            DefaultExtension = "zip",
        });
        var destPath = file?.TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(destPath)) return;

        try
        {
            int count = BackupSyncService.ExportPortableBundle(destPath, _outputDirectory);
            BundleStatusText.Text = _isArabic
                ? $"تم تصدير {count} ملفات بنجاح إلى: {Path.GetFileName(destPath)}"
                : $"Exported {count} configuration/history item(s) to {Path.GetFileName(destPath)}";
        }
        catch (Exception ex)
        {
            BundleStatusText.Text = ex.Message;
        }
    }

    private async void ImportBundleButton_Click(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import Universal Downloader Sync Bundle (.zip)",
            AllowMultiple = false,
        });
        var srcPath = files.FirstOrDefault()?.TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(srcPath)) return;

        try
        {
            int restored = BackupSyncService.ImportPortableBundle(srcPath, _outputDirectory);
            BundleImported = restored > 0;
            BundleStatusText.Text = _isArabic
                ? $"تم استعادة {restored} ملفات بنجاح! يُنصح بإعادة فتح التطبيق لتطبيق كل الإعدادات."
                : $"Restored {restored} item(s) successfully! History & rules will refresh automatically.";
        }
        catch (Exception ex)
        {
            BundleStatusText.Text = ex.Message;
        }
    }

    private void SaveButton_Click(object? sender, RoutedEventArgs e)
    {
        _settings.AutoBackupEnabled = AutoBackupCheck.IsChecked == true;
        _settings.BackupTarget = BackupTargetBox.Text?.Trim() ?? string.Empty;
        _settings.BackupUsername = BackupUserBox.Text?.Trim() ?? string.Empty;
        _settings.BackupPassword = BackupPassBox.Text?.Trim() ?? string.Empty;
        _settings.Save();
        SettingsSaved = true;
        Close();
    }

    private void CloseButton_Click(object? sender, RoutedEventArgs e) => Close();
}
