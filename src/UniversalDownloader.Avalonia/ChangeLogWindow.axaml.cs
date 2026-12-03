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

    public ChangeLogWindow() : this("5.2.0", false)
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
            ReleaseSummaryTitle.Text = "⚡ أحجام أصغر بأكثر من 50%، استوديو الضغط والقص، منتقي القوائم والمزامنة السحابية";
            ReleaseSummaryDesc.Text = "يقدم الإصدار 5.2.0 تقليصاً كبيراً لحجم الحزم، والتحويل التلقائي لـ IPv4 ودعم UTF-8 الكامل، وإصلاح معاينة البث وصور فيسبوك، إلى جانب منتقي القوائم واستوديو الضغط والقص والنسخ الاحتياطي السحابي.";

            Feature1Title.Text = "حزم أصغر بنسبة 50%+، استقرار IPv4 وإصلاح معاينة البث";
            Feature1Desc.Text = "تقليص حجم الملفات وتحسين الأصول، مع التحويل التلقائي لـ IPv4 لبيانات يوتيوب وفيسبوك، ودعم UTF-8 ومعاينة الفيديو في المشغل المدمج.";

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
                                "- Over 50% smaller Desktop & Android release archives with compressed assets and trimmed payloads.\n" +
                                "- Automatic IPv4 failover, YouTube oEmbed fallback, verified Facebook profile thumbnails, UTF-8 piped stdio, and fixed stream previews.\n" +
                                "- Visual Playlist & Channel Video Picker with selective queueing and size estimates.\n" +
                                "- Media Shrink & Clip Studio (Discord < 10 MB, WhatsApp, lossless trimming).\n" +
                                "- Cloud Backup & Cross-Machine Sync UI (Google Drive, OneDrive, S3, WebDAV & Portable Bundles).";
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
