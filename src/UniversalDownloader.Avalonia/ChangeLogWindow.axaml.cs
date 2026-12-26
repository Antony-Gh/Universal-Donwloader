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

    public ChangeLogWindow() : this("6.1.0", false)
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
            ReleaseSummaryTitle.Text = "ضغط LZMA2 للمثبّت والتحديث التلقائي عبر المنصات وحزم .deb";
            ReleaseSummaryDesc.Text = "يضغط الإصدار 6.1.0 حزم المثبّت بتقنية LZMA2 لتقليص الحجم، ويضيف التحديث التلقائي لنسخ Setup على Linux وmacOS، وحزم Debian .deb وأيقونات وتوقيع macOS، وبيانات Fastlane باللغة العربية.";

            Feature1Title.Text = "حزم مثبّت أصغر بتقنية LZMA2 وتحديث تلقائي متعدد المنصات";
            Feature1Desc.Text = "تضمين setup_payload.7z مع manifest ويندوز، ودعم الترقية الصامتة التلقائية عبر UpdateChecker على Windows وLinux وmacOS.";

            Feature2Title.Text = "حزم Linux .deb وتوقيع macOS وبيانات Fastlane العربية";
            Feature2Desc.Text = "بناء حزم .deb لتوزيعات ديبيان وأوبونتو، وتوليد أيقونات .icns وتوقيع macOS، وإضافة وصف أندرويد بالعربية وسجلات التغيير التلقائية.";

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
                                "- Compress embedded Setup bundles with LZMA2 (.7z) and add Windows app.manifest (asInvoker + PerMonitorV2).\n" +
                                "- Add cross-platform Setup self-updates on Linux & macOS via UpdateChecker.TryLaunchSelfUpdate().\n" +
                                "- Fix Linux/macOS Setup .7z workflow paths, add Linux .deb packaging, macOS .icns + ad-hoc codesign, and Arabic Fastlane metadata.";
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
