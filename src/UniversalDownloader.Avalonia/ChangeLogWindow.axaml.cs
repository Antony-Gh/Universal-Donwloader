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

    public ChangeLogWindow() : this("5.5.0", false)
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
            ReleaseSummaryTitle.Text = "مشغل فيديو مدمج فائق السلاسة، تبديل الجودة، واختصارات لوحة المفاتيح";
            ReleaseSummaryDesc.Text = "يقدم الإصدار 5.5.0 مشغلاً مدمجاً متزامناً مع الصوت بدون نوافذ خارجية، ووضع ملء الشاشة السريع، وتبديل جودة المعاينة بسلاسة، واختصارات لوحة المفاتيح، ومؤشرات التحميل الدائرية المزدوجة.";

            Feature1Title.Text = "مشغل مدمج متزامن مع الصوت ووضع ملء الشاشة";
            Feature1Desc.Text = "تشغيل الفيديو مباشرة داخل التطبيق بتزامن كامل مع الصوت دون تجميد أو تقطيع، مع وضع ملء الشاشة وأزرار التكرار والكتم والتقديم والترجيع.";

            Feature2Title.Text = "تبديل جودة المعاينة واختصارات لوحة المفاتيح";
            Feature2Desc.Text = "التبديل بين Auto و360p و480p و720p و1080p بسلاسة، والتحكم بالأسهم (±5ث) وJ/L (±10ث) وSpace/K وM وF وR وI/O دون التأثير على حقول الكتابة.";

            Feature3Title.Text = "مؤشرات التحميل المزدوجة ومسح السجل الفوري";
            Feature3Desc.Text = "مؤشر Dual Counter-Rotating Rings يظهر فوراً أثناء السحب أو التقديم، مع إصلاح زر مسح السجل الكامل ومنع الأعطال المفاجئة.";

            Feature4Title.Text = "بناء سريع للملف التنفيذي (--exe-only) ومزامنة التحديثات";
            Feature4Desc.Text = "خيار بناء وتشغيل ملف exe مباشرة للمطورين مع مزامنة تلقائية لسياسة الإصدارات عند النشر عبر GitHub.";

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
                                "- Hardware-audio-synced embedded video player directly above the timeline slider on Desktop & Android.\n" +
                                "- Smooth Fullscreen Cinema Mode, Mute, Loop, -5s/+5s seek, and instant-feedback Dual Counter-Rotating Ring spinners.\n" +
                                "- Live quality switching (Auto Smooth / 360p / 480p / 720p / 1080p) and YouTube-style keyboard shortcuts.\n" +
                                "- Instant Clear All History fix, crash-safe audio/bitmap lifecycle, and --exe-only quick build option.\n" +
                                "- Automated Neon app_version_policy synchronization on tag releases and VPS telemetry worker.";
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
