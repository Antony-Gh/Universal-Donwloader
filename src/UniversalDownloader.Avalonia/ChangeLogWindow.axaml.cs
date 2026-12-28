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

    public ChangeLogWindow() : this("6.3.1", false)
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
            ReleaseSummaryTitle.Text = "تمرير سلس، استعادة بكامل الشاشة، وتشغيل فوري بدون تجمّد";
            ReleaseSummaryDesc.Text = "يحل الإصدار 6.3.0 مشكلة قفز التمرير للأسفل، ويعيد النافذة بكامل العرض والارتفاع عند الفتح أو النقر على أيقونة شريط النظام، ويزيل تجمّد الواجهة أثناء تحميل السجل، وينظّف تحذيرات المستخرج العام.";

            Feature1Title.Text = "منع سحب صفحة التحميل للأسفل أثناء التمرير";
            Feature1Desc.Text = "استبدال ScrollIntoView بتمرير داخلي لقائمة السجلات فقط ومنع وصول أحداث التمرير إلى حاوية صفحة التحميل الرئيسية.";

            Feature2Title.Text = "فتح النافذة بكامل حجمها من شريط النظام";
            Feature2Desc.Text = "إصلاح استدعاء SW_RESTORE الذي كان يصغّر النافذة عند استعادتها، والحفاظ على حالة التكبير التلقائي عند الفتح والعودة من الشريط.";

            Feature3Title.Text = "إزالة التجمّد عند بدء التشغيل وتحميل السجل";
            Feature3Desc.Text = "نقل فحص الملفات المدمجة وتهيئة المسارات للخلفية مع جدولة قراءة السجل وفك تشفير صور السجل المصغرة خارج خيط الواجهة.";

            Feature4Title.Text = "سجلات أنظف للمستخرج العام";
            Feature4Desc.Text = "إخفاء التحذيرات غير المؤثرة للمستخرج العام في سجل الواجهة مع تقديم إرشادات واضحة فقط عند حدوث فشل فعلي.";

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
