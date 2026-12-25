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

    public ChangeLogWindow() : this("5.9.1", false)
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
            ReleaseSummaryTitle.Text = "إصلاح عطل التشغيل الفوري وعرض رسائل الأخطاء الحرجة";
            ReleaseSummaryDesc.Text = "يصلح الإصدار 5.9.1 العطل الفوري عند بدء تشغيل نسخة سطح المكتب في v5.9.0، ويضمن حفظ سجل أعطال محلي وعرض نافذة خطأ واضحة عند حدوث أي فشل حرج بدلاً من الإغلاق الصامت.";

            Feature1Title.Text = "إصلاح عطل بدء التشغيل في نسخة سطح المكتب v5.9.0";
            Feature1Desc.Text = "تأجيل ربط معالج أخطاء Dispatcher.UIThread إلى مرحلة AppBuilder.AfterSetup لضمان تهيئة مشغل المنصة الفعلي بدلاً من NullDispatcherImpl.";

            Feature2Title.Text = "عرض نافذة خطأ واضحة وحفظ سجل الأعطال تلقائياً";
            Feature2Desc.Text = "عند حدوث أي خطأ غير معالج أثناء التشغيل، يتم حفظ سجل عطل محلي (crash_latest.log) وإرسال التقرير وعرض رسالة خطأ أصلية للمستخدم.";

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
                                "- Fix immediate v5.9.0 Desktop startup crash (PlatformNotSupportedException in Dispatcher.MainLoop) by deferring Dispatcher.UIThread.UnhandledException to AppBuilder.AfterSetup.\n" +
                                "- Ensure fatal startup/runtime crashes write sanitized local logs (crash_latest.log), flush telemetry, and display a native OS error dialog instead of closing silently.\n" +
                                "- Includes all v5.9.0 improvements: Avalonia arrange fixes, resilient YouTube inspect/client rotation, Android crash telemetry, and live Version Policy editing.";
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
