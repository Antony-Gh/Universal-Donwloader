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

    public ChangeLogWindow() : this("5.9.0", false)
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
            ReleaseSummaryTitle.Text = "استقرار الواجهة، فحص روابط يوتيوب، وتقارير الأعطال المتكاملة";
            ReleaseSummaryDesc.Text = "يصلح الإصدار 5.9.0 خطأ التخطيط في واجهة Avalonia (Invalid Arrange rectangle)، ويحسّن فحص روابط يوتيوب بالتبديل التلقائي بين عملاء التشغيل، ويضيف تقارير أعطال أندرويد ولوحة تحكم سياسات الإصدار.";

            Feature1Title.Text = "إصلاح خطأ التخطيط والمهام غير المراقبة في Avalonia";
            Feature1Desc.Text = "تأمين أبعاد عناصر DualRingSpinner وClipRangeSlider ومخطط السرعة وأشرطة التقدم ضد القيم غير المحدودة، وتسجيل معرف الجهاز وتتبع المكدس الحقيقي في CrashReporter.";

            Feature2Title.Text = "فحص أكثر مرونة لروابط يوتيوب وعرض الأخطاء الحقيقية";
            Feature2Desc.Text = "الكشف التلقائي عن روابط يوتيوب والتبديل بين ملفات العملاء عند الفشل مع إظهار رسالة خطأ yt-dlp الدقيقة وتضمين دعم yt-dlp-ejs.";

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
                                "- Fix Avalonia 'Invalid Arrange rectangle.' layout & unobserved-task crash with finite bounds guards and deferred DualRingSpinner metrics.\n" +
                                "- Capture real device install_id and flattened inner stack traces in Desktop CrashReporter, plus uncaught crash reporting on Android.\n" +
                                "- Auto-detect YouTube in engine.inspect(), rotate player clients on failure, surface exact yt-dlp errors, and enable yt-dlp[default] EJS.\n" +
                                "- Improve playback/queue workflows, deduplicated Android batch queuing, and full analytics GUI with live Version Policy editing.";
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
