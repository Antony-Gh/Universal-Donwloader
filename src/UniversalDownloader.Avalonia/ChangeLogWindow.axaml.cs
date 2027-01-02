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

    public ChangeLogWindow() : this("6.10.0", false)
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
            ReleaseSummaryTitle.Text = "إصلاح مكتبة SkiaSharp للمثبت ونافذة الإبلاغ عن الأعطال";
            ReleaseSummaryDesc.Text = "يصلح الإصدار 6.10.0 خطأ فقدان ملف libSkiaSharp في المثبت المستقل، ويضيف اختبارات تشغيل الواجهة المعزولة في CI، مع نافذة أخطاء تدعم النسخ والإرسال الفوري للمطور.";

            Feature1Title.Text = "تضمين كامل لمكتبات SkiaSharp داخل المثبت";
            Feature1Desc.Text = "تجميع libSkiaSharp وHarfBuzzSharp وANGLE داخل ملف تثبيت واحد لويندوز ولينكس مع اختبارات تشغيل معزولة.";

            Feature2Title.Text = "نافذة أخطاء تفاعلية مع نسخ وإرسال للمطور";
            Feature2Desc.Text = "عرض التتبع الكامل حتى عند تعذر إقلاع الواجهة مع أزرار Copy Error وSend to Developer وReport on GitHub.";

            Feature3Title.Text = "دمج مكتبة C++17 (ud_native) داخل الحزمة";
            Feature3Desc.Text = "تضمين ud_native تلقائياً داخل ملف التشغيل المحمول مع استخراجها مؤقتاً عند البدء.";

            Feature4Title.Text = "حزم إضافة المتصفح وكشف التكرار السريع";
            Feature4Desc.Text = "يتضمن أرشيفات Chrome .zip وFirefox .xpi وتمرير IPC عبر الأنظمة وبصمة التكرار في C++17.";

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
