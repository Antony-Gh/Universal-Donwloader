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

    public ChangeLogWindow() : this("5.3.0", false)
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
            ReleaseSummaryTitle.Text = "تشخيصات جهاز شاملة، مراقبة كفاءة المستخرجات وتحليلات GeoIP";
            ReleaseSummaryDesc.Text = "يقدم الإصدار 5.3.0 قياساً أدق لبيانات العتاد والشبكة (Wi-Fi/Ethernet وGPU وOEM) وموثوقية المستخرجات بدون أي روابط، وتتبع GeoIP وسياسة الإصدارات عبر VPS، بجانب منتقي القوائم واستوديو الضغط والقص والمزامنة السحابية.";

            Feature1Title.Text = "تشخيصات العتاد وكفاءة المستخرجات وبوابة القياس المحسّنة";
            Feature1Desc.Text = "اكتشاف دقيق لموديل الجهاز والمعالج والرسوميات والقرص وحالة الشبكة، مع إحصائيات استخدام الميزات ونجاح المستخرجات بدون جمع أي روابط أو ملفات.";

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
                                "- Rich privacy-safe OEM, GPU, CPU, disk bucket, power source, and Wi-Fi/Ethernet probes across CLI, Desktop, and Android.\n" +
                                "- Zero-URL anonymous extractor reliability counters & feature adoption tracking synced via record_extractor_stat.\n" +
                                "- Transient in-memory GeoIP resolution and daily GET /version-policy traffic tracking on the VPS gateway.\n" +
                                "- Maintainer database inspector (scripts/view_analytics.py) with retention cohorts, crash rates, and CSV/JSON export.\n" +
                                "- Visual Playlist Picker, Media Shrink & Clip Studio, Karaoke Stems, and Cloud Sync.";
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
