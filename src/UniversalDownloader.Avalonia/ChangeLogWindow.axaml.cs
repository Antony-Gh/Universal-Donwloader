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

    public ChangeLogWindow() : this("6.2.0", false)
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
            ReleaseSummaryTitle.Text = "إصلاح تنزيل يوتيوب ومثبّت ثنائي اللغة وحزم أخف";
            ReleaseSummaryDesc.Text = "يدمج الإصدار 6.2.0 حزمة yt-dlp-ejs مع تهيئة Deno تلقائياً لحل أخطاء توقيع يوتيوب و403 والصيغ، ويضيف واجهة عربية/إنجليزية للمثبّت مع pkexec في لينكس وإضافة المتصفح وملفات dmg لماك ونسخة التثبيت عبر الإنترنت.";

            Feature1Title.Text = "حل أخطاء توقيع يوتيوب و403 والصيغ غير المتاحة";
            Feature1Desc.Text = "تضمين ملفات حل التحدي yt-dlp-ejs ودعم التحديث التلقائي وتنزيل بيئة Deno عند الحاجة مع تدوير عملاء يوتيوب واستعادة الصيغ تلقائياً.";

            Feature2Title.Text = "مثبّت ثنائي اللغة مع pkexec وإضافة المتصفح وdmg";
            Feature2Desc.Text = "دعم كامل للعربية والإنجليزية مع RTL، وطلب صلاحيات pkexec في لينكس، وتسجيل مضيف إضافة المتصفح، وحزم dmg الموقعة لنظام macOS.";

            Feature3Title.Text = "تقليص حجم الحزم وإصدار Online Setup خفيف";
            Feature3Desc.Text = "تقليص حجم المثبّت إلى ~22.6 MB وإزالة النسخ المكررة في لينكس وماك وإطلاق مثبّت Online Setup الخفيف.";

            Feature4Title.Text = "توقيع ويندوز وWinGet وHomebrew وفحص CI";
            Feature4Desc.Text = "دعم توقيع ويندوز التلقائي، وتوليد حزم WinGet وHomebrew ولقطات F-Droid، وفحص المثبّت الصامت وحزم .deb تلقائياً في CI.";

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
