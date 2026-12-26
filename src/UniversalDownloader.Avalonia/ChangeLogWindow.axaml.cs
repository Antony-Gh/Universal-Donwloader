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

    public ChangeLogWindow() : this("6.0.0", false)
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
            ReleaseSummaryTitle.Text = "مثبّت مخصص متعدد المنصات بواجهة Avalonia";
            ReleaseSummaryDesc.Text = "يقدم الإصدار 6.0.0 مثبّتاً مخصصاً متعدد المنصات (Windows وLinux وmacOS) يدعم التثبيت للمستخدم الحالي أو لكافة المستخدمين والترقية والإزالة الآمنة، مع كافة إصلاحات استقرار v5.9.1.";

            Feature1Title.Text = "معالج تثبيت مخصص لـ Windows وLinux وmacOS";
            Feature1Desc.Text = "تطبيق UniversalDownloader.Setup بواجهة داكنة متكاملة يدعم اختيار المسار ونطاق التثبيت والحزم المدمجة وأوامر التثبيت الصامت --silent.";

            Feature2Title.Text = "تكامل كامل مع النظام وإزالة نظيفة وآمنة";
            Feature2Desc.Text = "إنشاء الاختصارات وبروتوكولات udloader:// وdownloader://، وملفات .desktop على لينكس وحزم .app على ماك، مع حفظ بيانات المستخدم عند الإزالة افتراضياً.";

            Feature3Title.Text = "تحسينات التشغيل والانتظار وإزالة الروابط المكررة";
            Feature3Desc.Text = "تطوير مزامنة مشغل المقاطع وإدارة قوائم الانتظار ودعم إضافة الروابط المتعددة بدون تكرار في أندرويد مع تحليل JSON أسرع.";

            Feature4Title.Text = "تقارير أعطال أندرويد ولوحة إدارة السياسات والتحليلات";
            Feature4Desc.Text = "إرسال تقارير الأعطال من أندرويد، ورصد إصدار yt-dlp من سطح المكتب، وإتاحة تعديل سياسات الإصدارات وعرض كافة الأجهزة والأعطال من الواجهة.";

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
                                "- Introduce custom cross-platform Avalonia Setup Wizard (UniversalDownloader.Setup) for Windows, Linux, and macOS.\n" +
                                "- Support Current User & All Users scopes, native shortcuts, protocol handlers, macOS .app Info.plist, Linux .desktop entries, and --silent CLI flags.\n" +
                                "- Integrate Setup self-updates in UpdateChecker and automated Setup builds across win-x64, linux-x64, osx-arm64, and osx-x64.";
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
