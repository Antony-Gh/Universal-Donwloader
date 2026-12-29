using System;
using System.IO;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using UniversalDownloader.Core;

namespace UniversalDownloader.Avalonia;

public partial class ChangeLogWindow : Window
{
    private readonly bool _isArabic;

    public ChangeLogWindow() : this("6.4.0", false)
    {
    }

    public ChangeLogWindow(string version, bool isArabic = false)
    {
        InitializeComponent();
        _isArabic = isArabic;

        VersionBadgeText.Text = $"v{version}";
        Title = isArabic ? $"ما الجديد في الإصدار {version}" : $"What's New in v{version}";

        ApplyLocalization();
        LoadChangelogText(version);
    }

    private void ApplyLocalization()
    {
        if (_isArabic)
        {
            FlowDirection = global::Avalonia.Media.FlowDirection.RightToLeft;
            WhatsNewTitleText.Text = "ما الجديد في التطبيق";
            WhatsNewSubtitleText.Text = "تم تحديث برنامج Universal Media Downloader بنجاح. إليك أبرز المزايا والإصلاحات الجديدة.";
            ReleaseStatusBadge.Text = "أحدث إصدار";
            HighlightsHeader.Text = "أبرز التحسينات والمزايا الجديدة";
            ReleaseSummaryTitle.Text = "تحديث وإصلاح بيئة التشغيل الموحّد (FFmpeg + Deno + EJS)";
            ReleaseSummaryDesc.Text = "يضيف الإصدار 6.4.0 فحص وإصلاح بيئة التشغيل (--repair-runtime) ويربطه بزر تحديث المحرك للتحقق التلقائي من FFmpeg وDeno وyt-dlp وملفات yt-dlp-ejs بضغطة واحدة.";

            Feature1Title.Text = "تشخيص وإصلاح أدوات التشغيل تلقائياً";
            Feature1Desc.Text = "إضافة خيار --repair-runtime / --update-tools لفحص وتهيئة FFmpeg وDeno وyt-dlp وEJS مع مخرجات JSON منظمة.";

            Feature2Title.Text = "التحقق الموحد عبر زر تحديث المحرك";
            Feature2Desc.Text = "ترقية زر تحديث المحرك ليشغّل DownloaderClient.RepairRuntimeAsync() تلقائياً ويعرض حالة كافة الأدوات بالعربية والإنجليزية.";

            Feature3Title.Text = "تمرير سلس، استعادة كاملة، وتشغيل بدون تجمّد";
            Feature3Desc.Text = "يتضمن كافة إصلاحات v6.3.x لمنع قفز التمرير واستعادة النافذة كاملة من شريط النظام وتسريع فتح السجل.";

            Feature4Title.Text = "تحليل JSON متوافق مع القصّ وحزم macOS .dmg مستقرة";
            Feature4Desc.Text = "اعتماد توليد JSON المصدري لنموذج RuntimeRepairResult مع إنشاء موثوق لملفات macOS .dmg.";

            FullChangelogHeader.Text = "سجل التغييرات الكامل";
            ViewOnlineButton.Content = "عرض السجل كاملاً على GitHub";
            CloseButton.Content = "حسناً، فهمت";
        }
    }

    private void LoadChangelogText(string currentVersion)
    {
        try
        {
            var candidates = new[]
            {
                Path.Combine(AppContext.BaseDirectory, "CHANGELOG.md"),
                Path.Combine(Directory.GetCurrentDirectory(), "CHANGELOG.md"),
                Path.Combine(AppContext.BaseDirectory, "..", "CHANGELOG.md"),
                Path.Combine(AppContext.BaseDirectory, "..", "..", "CHANGELOG.md"),
                Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "CHANGELOG.md"),
                Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "CHANGELOG.md"),
            };

            foreach (var path in candidates)
            {
                if (File.Exists(path))
                {
                    var text = File.ReadAllText(path);
                    var vHeader = $"## [{currentVersion}]";
                    var idx = text.IndexOf(vHeader, StringComparison.OrdinalIgnoreCase);
                    if (idx >= 0)
                    {
                        var nextIdx = text.IndexOf("## [", idx + vHeader.Length, StringComparison.OrdinalIgnoreCase);
                        var releaseSection = (nextIdx > idx)
                            ? text.Substring(idx, nextIdx - idx).Trim()
                            : text.Substring(idx, Math.Min(3000, text.Length - idx)).Trim();

                        ChangelogRawText.Text = releaseSection;
                        return;
                    }
                }
            }
        }
        catch
        {
            // Fall back to clean built-in summary
        }

        ChangelogRawText.Text = $"Universal Media Downloader v{currentVersion}\n" +
                                "- Remove spaces from default install directories (Universal-Media-Downloader) while preserving legacy detection.\n" +
                                "- Fix Current User / All Users radio toggle so InstallDirTextBox updates dynamically.\n" +
                                "- Run SetupEngine.InstallAsync off the UI thread with direct streaming 7z extraction, STA shortcuts, and --auto-install after UAC.";
    }

    private void ViewOnlineButton_Click(object? sender, RoutedEventArgs e)
    {
        PlatformUtils.OpenUrl("https://github.com/Antony-Gh/Universal-Donwloader/blob/master/CHANGELOG.md");
    }

    private void CloseButton_Click(object? sender, RoutedEventArgs e)
    {
        Close();
    }
}
