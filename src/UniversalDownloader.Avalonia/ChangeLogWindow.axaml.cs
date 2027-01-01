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

    public ChangeLogWindow() : this("6.6.0", false)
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
            ReleaseSummaryTitle.Text = "جاهزية NativeAOT والتقليص + مكتبة C++17 للسرعة الفائقة";
            ReleaseSummaryDesc.Text = "يفرض الإصدار 6.6.0 توليد كود JSON في وقت الترجمة وربط XAML المترجم وبناءات مقلّصة عبر ويندوز ولينكس وماك، مع مكتبة C++17 الأصلية (ud_native) لتسريع مسح إطارات المعاينة وبصمة الملفات.";

            Feature1Title.Text = "جاهزية كاملة للتقليص وNativeAOT";
            Feature1Desc.Text = "تحويل جميع استدعاءات JSON وربط XAML إلى DownloaderJsonContext والربط المترجم دون أي تحذيرات IL2026 أو IL3050.";

            Feature2Title.Text = "مكتبة C++17 الأصلية (ud_native) للغتي C# وبايثون";
            Feature2Desc.Text = "تسريع فحص إطارات JPEG، وحساب CRC-32 وFNV-1a64، وكشف صفحات التحدي، وبصمة الوسائط الكبيرة مع بدائل متطابقة تماماً عند غياب المكتبة.";

            Feature3Title.Text = "حزم سطح مكتب أصغر وأسرع إقلاعاً";
            Feature3Desc.Text = "تفعيل PublishTrimmed لحزم UniversalDownloader عبر ويندوز ولينكس وماك مع المثبتات الخفيفة والمجمّعة.";

            Feature4Title.Text = "حفظ توافق محرك yt-dlp بالكامل";
            Feature4Desc.Text = "إبقاء محرك universal_downloader بلغة بايثون لدعم التحديثات السريعة ومحلل تحديات EJS على جميع المنصات.";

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
