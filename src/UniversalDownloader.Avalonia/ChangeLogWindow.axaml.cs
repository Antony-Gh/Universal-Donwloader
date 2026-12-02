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

    public ChangeLogWindow() : this("5.1.0", false)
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
            ReleaseSummaryTitle.Text = "🌟 استوديو الذكاء الاصطناعي، القواعد الذكية، النقل عبر QR وفك ضغط 7z المدمج";
            ReleaseSummaryDesc.Text = "يقدم الإصدار 5.1.0 استوديو الذكاء الاصطناعي (Whisper وفصل الصوت والموسيقى)، ومنشئ القواعد الذكية، والنقل الفوري للهاتف عبر Wi-Fi QR، ومعاينة الصور بالسجل، وفك ضغط التحديثات المدمج.";

            Feature1Title.Text = "استوديو الذكاء الاصطناعي لسطح المكتب (Whisper وفصل الصوت)";
            Feature1Desc.Text = "توليد ترجمات SRT/VTT وملخصات تلقائية بدون إنترنت، أو فصل الغناء والموسيقى (كاريوكي) من أي ملف صوتي أو فيديو محلي.";

            Feature2Title.Text = "نقل الملفات للهاتف عبر Wi-Fi برمز QR بنقرة واحدة";
            Feature2Desc.Text = "أرسل أي ملف من سجل التحميلات مباشرة لهاتفك الأندرويد عبر الشبكة المحلية بدون كابلات.";

            Feature3Title.Text = "منشئ القواعد الذكية وعارض الصور المدمج في السجل";
            Feature3Desc.Text = "إنشاء قواعد توجيه تلقائية بواجهة مرئية، مع صور مصغرة وعارض صور مدمج بتكبير 100% في سجل الحاسوب.";

            Feature4Title.Text = "فك ضغط تحديثات .7z تلقائياً بدون برامج إضافية";
            Feature4Desc.Text = "دعم أصلي لفك ضغط أرشيفات .7z فائقة الضغط على الحاسوب والأندرويد لتحديثات سلسة بنقرة واحدة.";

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
                                "- Zero-dependency native .7z auto-update extraction on Desktop (SharpCompress) and Android (Commons Compress + XZ).\n" +
                                "- Cached Desktop History thumbnails and built-in dark Image Viewer lightbox (100% zoom, copy path, show folder).\n" +
                                "- 1-click PC-to-Android Wi-Fi QR Transfer with local HTTP Range streaming.\n" +
                                "- Visual Smart Auto-Rules Builder on Desktop and Android.\n" +
                                "- Desktop AI Media Studio tab for Whisper auto-subtitles/transcripts and vocal/instrumental stem separation.";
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
