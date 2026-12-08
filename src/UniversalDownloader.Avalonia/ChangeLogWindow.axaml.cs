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

    public ChangeLogWindow() : this("5.6.0", false)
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
            ReleaseSummaryTitle.Text = "سرعة التشغيل، التخزين المؤقت للإطارات، صوت Linux/macOS و Android ExoPlayer";
            ReleaseSummaryDesc.Text = "يقدم الإصدار 5.6.0 التحكم بسرعة التشغيل (0.5x–2.0x)، وإشعارات HUD العائمة، والنقر المزدوج لملء الشاشة، والتخزين المؤقت للإطارات، ومزامنة الصوت على Linux وmacOS، وترقية مشغل أندرويد إلى Media3 ExoPlayer.";

            Feature1Title.Text = "سرعة التشغيل (0.5x–2.0x) وإشعارات HUD العائمة";
            Feature1Desc.Text = "تغيير السرعة بضغطة زر أو عبر [ و ]، مع إشعارات فورية أعلى المشغل ونقر مزدوج لوضع ملء الشاشة وإخفاء تلقائي لأزرار التحكم.";

            Feature2Title.Text = "تخزين مؤقت فوري للإطارات وصوت متزامن لـ Linux وmacOS";
            Feature2Desc.Text = "ذاكرة LRU ذكية لـ 48 إطاراً للاستجابة الفورية عند السحب المتكرر، مع دعم PipeWire وPulseAudio وALSA وffplay على Linux وmacOS.";

            Feature3Title.Text = "ترقية مشغل أندرويد إلى Media3 ExoPlayer بجودة HD مع الصوت";
            Feature3Desc.Text = "دمج مسارات الفيديو عالية الدقة مع الصوت عبر MergingMediaSource مع انتقال لحظي لملء الشاشة دون إعادة تحميل وسرعات تشغيل متعددة.";

            Feature4Title.Text = "تقسيم ملفات المشغل واختبارات خالية من التحذيرات";
            Feature4Desc.Text = "فصل كود المشغل وملء الشاشة في ملفات منظمة مع تغطية اختبارات شاملة لسطح المكتب وأندرويد بدون أي تحذيرات.";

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
                                "- 0.5x-2.0x playback speed controls, [ / ] shortcuts, and auto-fading HUD toast badges (Desktop & Android).\n" +
                                "- Double-click viewport to toggle fullscreen & 2.5s auto-hiding fullscreen controls while playing.\n" +
                                "- Bounded 48-frame 0.5s LRU scrub frame cache for instant repeat seeks without respawning FFmpeg.\n" +
                                "- Cross-platform Linux & macOS PCM audio clock backend (PipeWire, PulseAudio, ALSA, ffplay).\n" +
                                "- Android Media3 ExoPlayer upgrade with MergingMediaSource paired HD video + Opus/AAC audio & zero-rebuffer fullscreen.";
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
