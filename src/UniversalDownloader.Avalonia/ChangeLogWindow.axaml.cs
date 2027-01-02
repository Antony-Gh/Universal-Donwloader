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

    public ChangeLogWindow() : this("9.1.0", false)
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
            ReleaseSummaryTitle.Text = "لوحة حالة تحميل ذكية بـ 6 حالات، إدارة الملفات ومعاينة محمية";
            ReleaseSummaryDesc.Text = "يربط الإصدار 9.1.0 جميع عناصر الواجهة بأحداث المحرك الفعلية: لوحة حالة ديناميكية (فتح الملف والمجلد وإعادة المحاولة)، معاينة آمنة من التداخل، سحب وإفلات الروابط، إدارة كاملة لملفات الإعدادات، وإشعارات دون تكرار.";

            Feature1Title.Text = "لوحة حالة تحميل بـ 6 حالات فورية";
            Feature1Desc.Text = "تتكيف تلقائياً بين الجاهزية والتحضير والتحميل والإيقاف المؤقت والاكتمال (فتح الملف/المجلد) والفشل (تشخيص واضح وإعادة المحاولة).";

            Feature2Title.Text = "معاينة وسائط مقاومة لتداخل الطلبات";
            Feature2Desc.Text = "حماية رقمية تمنع النتائج القديمة من الكتابة فوق الرابط الجديد، مع شارة الصوت وتلوين الجودات المختارة وزر إعادة المحاولة.";

            Feature3Title.Text = "إدارة كاملة لملفات الإعدادات والروابط";
            Feature3Desc.Text = "حفظ وتحديث وتسمية وحذف الملفات وتعيين الافتراضي، مع دعم سحب وإفلات الروابط واكتشاف الروابط المتعددة وقائمة آخر الروابط.";

            Feature4Title.Text = "قائمة جانبية متمركزة وإشعارات ذكية";
            Feature4Desc.Text = "أيقونات متمركزة عند الطي مع تلميحات ثنائية اللغة، تعطيل خيارات الفيديو غير المتوافقة في وضع الصوت، وتقليل تكرار الإشعارات.";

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
