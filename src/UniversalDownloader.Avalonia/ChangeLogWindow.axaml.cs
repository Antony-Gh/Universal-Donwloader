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

    public ChangeLogWindow() : this("6.1.1", false)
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
            ReleaseSummaryTitle.Text = "إصلاحات المثبّت: مسارات بدون مسافات واستجابة فورية";
            ReleaseSummaryDesc.Text = "يُزيل الإصدار 6.1.1 المسافات من مجلدات التثبيت الافتراضية (Universal-Media-Downloader)، ويُصلح تحديث المسار عند التبديل لكافة المستخدمين، ويمنع تجمّد الواجهة أثناء فك الضغط مع المتابعة التلقائية بعد صلاحيات المسؤول.";

            Feature1Title.Text = "منع تجمّد المثبّت والمتابعة التلقائية بعد UAC";
            Feature1Desc.Text = "تشغيل التثبيت وفك ضغط 7z في الخلفية بعيداً عن خيط الواجهة مع دعم --auto-install لبدء التثبيت فوراً بعد الموافقة على صلاحيات المسؤول.";

            Feature2Title.Text = "مسارات نظيفة بدون مسافات وتبديل تلقائي للنطاق";
            Feature2Desc.Text = "تحديث مسار التثبيت تلقائياً عند التبديل بين المستخدم الحالي وكافة المستخدمين مع استخدام Universal-Media-Downloader بدون مسافات.";

            Feature3Title.Text = "تحسينات التشغيل والانتظار وإزالة الروابط المكررة";
            Feature3Desc.Text = "تطوير مزامنة مشغل المقاطع وإدارة قوائم الانتظار ودعم إضافة الروابط المتعددة بدون تكرار في أندرويد مع تحليل JSON أسرع.";

            Feature4Title.Text = "تقارير أعطال أندرويد ولوحة إدارة السياسات والتحليلات";
            Feature4Desc.Text = "إرسال تقارير الأعطال من أندرويد، ورصد إصدار yt-dlp من سطح المكتب، وإتاحة تعديل سياسات الإصدارات وعرض كافة الأجهزة والأعطال من الواجهة.";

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
