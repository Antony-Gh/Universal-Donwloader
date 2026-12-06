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

    public ChangeLogWindow() : this("5.4.0", false)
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
            ReleaseSummaryTitle.Text = "شريط تمرير للمشغل لقص المقاطع، حساب أدق للأحجام وأيقونات شرح شاملة";
            ReleaseSummaryDesc.Text = "يقدم الإصدار 5.4.0 مشغلاً تفاعلياً مع شريط تمرير لاختيار بداية ونهاية المقطع على سطح المكتب وأندرويد، وحساباً دقيقاً لأعلى جودة فيديو مع الصوت، وعرضاً ذكياً لأزرار الصور الشخصية، وشرحاً تفصيلياً عبر أيقونات (i).";

            Feature1Title.Text = "مشغل تفاعلي مع شريط تمرير لقص المقاطع";
            Feature1Desc.Text = "معاينة الفيديو مباشرة وتحريك مؤشري البداية والنهاية على خط الزمن مع أزرار التحديد والعودة لتحميل الفيديو كامل بسهولة.";

            Feature2Title.Text = "حساب دقيق لحجم أعلى جودة وإصلاح شريط التحديث";
            Feature2Desc.Text = "عرض الحجم الحقيقي لأعلى جودة فيديو مدمجة مع الصوت، ومنع قص كلمة التحديث المتاحة، وإظهار أزرار البروفايل والغلاف لصفحات التواصل فقط.";

            Feature3Title.Text = "أيقونات معلومات (i) شاملة لكل زر وخيار";
            Feature3Desc.Text = "تلميحات ونوافذ توضيحية غنية تغطي جميع تبويبات التحميل والقوائم والجودات واستوديو الذكاء الاصطناعي والخصوصية.";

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
