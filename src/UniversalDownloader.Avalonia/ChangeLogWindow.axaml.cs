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

    public ChangeLogWindow() : this("4.9.0", false)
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
            ReleaseSummaryTitle.Text = "🚀 تشغيل فوري، تحميل صور الغلاف، تكامل أندرويد وضغط 7z فائق";
            ReleaseSummaryDesc.Text = "يقدم الإصدار 4.9.0 سرعة تشغيل فائقة لنسخة الحاسوب، تحميل صور الغلاف من فيسبوك وسناب شات، تسجيل الصور في السجل، وتكامل جميع مزايا الحاسوب على أندرويد.";

            Feature1Title.Text = "تشغيل فوري وسريع لنسخة سطح المكتب";
            Feature1Desc.Text = "إلغاء العمليات المعطلة للواجهة عند بدء التشغيل ونقل فحص المحرك وتحميل السجل للخلفية لفتح التطبيق خلال أجزاء من الثانية.";

            Feature2Title.Text = "تحميل صور الغلاف والبروفايل وعرضها في السجل";
            Feature2Desc.Text = "إمكانية تحميل صور الغلاف من فيسبوك وسناب شات وX بنقرة واحدة، مع تسجيل جميع صور البروفايل والغلاف تلقائياً في سجل التحميلات.";

            Feature3Title.Text = "تطابق كامل لمزايا سطح المكتب على أندرويد";
            Feature3Desc.Text = "إضافة الحجم المتوقع الفوري، تحديث الروابط المنتهية، فحص Checksum، توحيد مستوى الصوت، تحديد السرعة، وخيارات Wi-Fi والبطارية.";

            Feature4Title.Text = "ضغط الإصدارات بصيغة .7z فائقة الضغط ونافذة ما الجديد";
            Feature4Desc.Text = "ضغط جميع ملفات الإصدارات بتقنية LZMA2 لتقليل الحجم بشكل كبير، مع نافذة سجل التغييرات التلقائية بعد كل تحديث.";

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
                                "- Dramatically faster Desktop startup by removing UI-blocking SHA-256 and FFmpeg PATH probes.\n" +
                                "- Cover & banner photo downloads for Facebook, Snapchat, X, and YouTube (--cover).\n" +
                                "- Profile pictures & cover photos are now recorded in SQLite History (with image thumbnails on Android).\n" +
                                "- Full Desktop feature parity on Android (Est. Size, URL refresher, checksum validator, audio normalization, format/container picker, speed limiter, Wi-Fi/battery controls).\n" +
                                "- Ultra-compressed LZMA2 .7z release archives across Windows, Linux, macOS, Android, and Browser Extension.";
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
