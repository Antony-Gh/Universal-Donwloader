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

    public ChangeLogWindow() : this("9.0.0", false)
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
            ReleaseSummaryTitle.Text = "واجهة Fluent الحديثة والقائمة الجانبية وملفات الإعدادات المسبقة";
            ReleaseSummaryDesc.Text = "يقدم الإصدار 9.0.0 إعادة تصميم شاملة بنظام Fluent Dark مع قائمة جانبية قابلة للطي، وصفحات مخصصة للإعدادات وحول التطبيق، وبطاقات منظمة للخيارات وملخص تحميل فوري ومركز إشعارات.";

            Feature1Title.Text = "قائمة جانبية قابلة للطي وصفحتا الإعدادات وحول التطبيق";
            Feature1Desc.Text = "تنقل منظم بين الرئيسية والأدوات والتطبيق مع اختصارات لوحة المفاتيح ومؤشر جاهزية المحرك وفحص أدوات التشغيل.";

            Feature2Title.Text = "بطاقة المعاينة المتوازنة وملفات الإعدادات وشريط التحميل";
            Feature2Desc.Text = "معاينة شاملة تتضمن الوصف وتاريخ الرفع وأزرار الجودة السريعة، مع شبكة خيارات منسقة، وحالات فارغة ذكية، ومركز إشعارات.";

            Feature3Title.Text = "روابط downloader:// ومنع تكرار العمليات";
            Feature3Desc.Text = "فتح الروابط مباشرة في نافذة واحدة عبر Mutex موحد وتشغيل بدون تعارض صلاحيات UAC.";

            Feature4Title.Text = "حفظ ثيم المستخدم وتثبيت All Users النظيف";
            Feature4Desc.Text = "الحفاظ على الثيم المختار وتوجيه التثبيت إلى Program Files\\Universal-Media-Downloader وإزالة النسخ القديمة.";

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
