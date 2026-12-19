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

    public ChangeLogWindow() : this("5.8.0", false)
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
            ReleaseSummaryTitle.Text = "إصلاح خطأ ما بعد التحميل (-1073741819) ورسم السرعة والمخطط البياني المباشر";
            ReleaseSummaryDesc.Text = "يصلح الإصدار 5.6.1 خطأ الذاكرة (-1073741819) بعد التحميل عند تفعيل التحقق التلقائي من البصمة على ويندوز 64-بت، ويُعيد عرض حالة التحميل والسرعة والوقت المتبقي ومخطط النطاق الترددي المباشر لجميع الروابط.";

            Feature1Title.Text = "إصلاح خطأ -1073741819 بعد التحميل على ويندوز";
            Feature1Desc.Text = "تحديد أنواع مؤشرات Win32 64-bit الصريحة لفحص الحافظة وتمرير الأوامر لمنع أي تعطل للذاكرة عند التحقق من البصمة بعد انتهاء التحميل.";

            Feature2Title.Text = "عرض حالة التحميل الفورية والسرعة والوقت المتبقي";
            Feature2Desc.Text = "تحديث الحالة مباشرة من 'استخراج الوسائط' إلى 'جاري التحميل' وحساب السرعة والوقت المتبقي تلقائياً لروابط TikTok والتحميل المباشر دون البقاء على 'Calculating...'.";

            Feature3Title.Text = "رسم منحنيات السرعة ومخطط النطاق الترددي فوراً";
            Feature3Desc.Text = "رسم المخطط البياني وإحصاءات السرعة القصوى والحالية بدءاً من أول حزمة مستلمة حتى للمقاطع السريعة والصغيرة.";

            Feature4Title.Text = "يتضمن كافة تحسينات مشغل الوسائط v5.6.0";
            Feature4Desc.Text = "يتضمن مشغل Media3 ExoPlayer لأندرويد، والتحكم بسرعة التشغيل (0.5x–2.0x)، وذاكرة التخزين المؤقت للإطارات، وصوت Linux وmacOS المتزامن.";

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
                                "- Fix -1073741819 (0xC0000005) post-download crash on 64-bit Windows with explicit ctypes WinDLL prototypes.\n" +
                                "- Transition StatusLabel cleanly from 'Extracting...' to 'Downloading media (...%)' on active downloads.\n" +
                                "- Compute smoothed byte-rate speed & ETA in ProgressRenderer and C# OnProgressChanged when omitted.\n" +
                                "- Render LiveBandwidthGraph curves immediately from sample #1 and show 'Done'/'00:00' instead of 'Calculating...'.\n" +
                                "- Includes full v5.6.0 Media3 ExoPlayer Android upgrade, 0.5x-2.0x speed, LRU frame cache, and Linux/macOS audio.";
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
