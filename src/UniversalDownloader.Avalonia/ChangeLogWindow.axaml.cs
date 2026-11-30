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

    public ChangeLogWindow() : this("4.8.3", false)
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
            ReleaseSummaryTitle.Text = "🛑 إيقاف التحديثات، الحساب التلقائي للحجم وتوافق شامل";
            ReleaseSummaryDesc.Text = "يقدم الإصدار 4.8.3 إمكانية إيقاف تنزيل التحديثات فورياً وحذف الملفات المؤقتة، مع الحساب التلقائي لحجم التنزيل وتوافق كامل للأندرويد.";

            Feature1Title.Text = "إلغاء تنزيل التحديثات وتنظيف الملفات المؤقتة";
            Feature1Desc.Text = "إضافة أزرار باللون الأحمر لإلغاء تنزيل مثبت البرنامج أو تحديث محرك yt-dlp فورياً، مع الحذف التلقائي للملفات غير المكتملة.";

            Feature2Title.Text = "حساب دقيق لحجم التنزيل المتوقع";
            Feature2Desc.Text = "إعادة حساب حجم التنزيل فورياً عند تغيير الدقة (من 4K إلى 360p) أو اختيار الصوت (MP3) أو تغيير الترميز (AV1/VP9/H.264).";

            Feature3Title.Text = "استخراج سلس ومستقر لفيديوهات يوتيوب";
            Feature3Desc.Text = "معالجة أخطاء HTTP 403 Forbidden وتجاوز التوقفات المفاجئة بفضل تقسيم الاتصال وتدوير العملاء ودعم بيئة جافاسكريبت.";

            Feature4Title.Text = "خيار الاحتفاظ بملف البيانات الوصفية أو حذفه";
            Feature4Desc.Text = "إمكانية اختيار حذف ملف .info.json أو الإبقاء عليه بعد انتهاء التنزيل.";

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
                                "- Update download cancellation buttons & automatic safe file cleanup.\n" +
                                "- Dynamic estimated download size on resolution, codec, and audio-only changes.\n" +
                                "- Resilient YouTube stream extraction with automatic player client rotation.\n" +
                                "- OEM compatibility and FFmpeg DLL isolation for Windows laptops.\n" +
                                "- Android release compilation optimization and multi-format audio/video options.";
    }

    private void ViewOnlineButton_Click(object? sender, RoutedEventArgs e)
    {
        PlatformUtils.OpenUrl("https://github.com/anthonygaius/Universal_Downloader/blob/master/CHANGELOG.md");
    }

    private void CloseButton_Click(object? sender, RoutedEventArgs e)
    {
        Close();
    }
}
