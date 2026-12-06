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

    public ChangeLogWindow() : this("5.2.1", false)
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
            ReleaseSummaryTitle.Text = "بوابة قياس معزولة، حزم موثقة وأحجام أصغر بأكثر من 50%";
            ReleaseSummaryDesc.Text = "يضيف الإصدار 5.2.1 بوابة HTTPS معزولة لسياسة الإصدارات والقياس، وتهيئة تلقائية لقاعدة Neon Postgres، وتوحيد حزم الإصدارات مع فحص SHA-256، بجانب منتقي القوائم واستوديو الضغط والقص والمزامنة السحابية.";

            Feature1Title.Text = "بوابة القياس السحابية والتحقق من سلامة الإصدارات";
            Feature1Desc.Text = "بوابة HTTPS معزولة بدون أسرار قاعدة بيانات داخل التطبيق، وإعداد تلقائي لـ Neon Postgres، وفحص تكامل الأرشيف وSHA256SUMS، مع تحسينات استقرار IPv4 وUTF-8.";

            Feature2Title.Text = "منتقي قوائم التشغيل والقنوات المرئي";
            Feature2Desc.Text = "استعراض فيديوهات القوائم والقنوات بالصور المصغرة والمدة والحجم التقديري لكل عنصر واختيار ما تريد تحميله.";

            Feature3Title.Text = "استوديو ضغط وقص الوسائط (Discord / WhatsApp)";
            Feature3Desc.Text = "ضغط الفيديو بنقرة واحدة لتناسب Discord (< 10 MB) أو WhatsApp مع قص المقاطع بدون فقدان جودة داخل استوديو الذكاء الاصطناعي.";

            Feature4Title.Text = "النسخ الاحتياطي السحابي والمزامنة بين الأجهزة";
            Feature4Desc.Text = "مزامنة التحميلات وتصدير واستيراد الإعدادات والقواعد والسجل عبر OneDrive وGoogle Drive وS3 وWebDAV والمجلدات المحلية.";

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
                                "- Isolated HTTPS VPS telemetry & version-policy gateway backed by Neon PostgreSQL (zero credentials shipped in binaries).\n" +
                                "- Automated Neon Postgres schema provisioning (scripts/setup_neon_db.py) & BIGINT analytics formatting fix.\n" +
                                "- Unified versioned release archives with 7z integrity testing and SHA256SUMS verification across all platforms.\n" +
                                "- Portable Linux CI pytest suite, extractor health monitor improvements, and Python/Android deprecation cleanups.\n" +
                                "- Over 50% smaller builds alongside Visual Playlist Picker, Media Shrink & Clip Studio, and Cloud Sync.";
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
