using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia.Media;

namespace UniversalDownloader.Setup.Services;

/// <summary>
/// Bilingual English / Arabic localization dictionary and RTL layout helpers for UniversalDownloader.Setup.
/// </summary>
public static class SetupLocalization
{
    public static bool DetectDefaultArabic()
    {
        try
        {
            var twoLetter = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            return string.Equals(twoLetter, "ar", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public static FlowDirection GetFlowDirection(bool isArabic) =>
        isArabic ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

    public static IReadOnlyDictionary<string, string> GetStrings(bool isArabic) =>
        isArabic ? ArabicStrings : EnglishStrings;

    public static string T(bool isArabic, string key)
    {
        var dict = GetStrings(isArabic);
        return dict.TryGetValue(key, out var val) ? val : (EnglishStrings.TryGetValue(key, out var en) ? en : key);
    }

    private static readonly Dictionary<string, string> EnglishStrings = new()
    {
        ["window.title"] = "Universal Media Downloader Setup",
        ["app.title"] = "Universal Media Downloader",
        ["header.subtitle"] = "Cross-Platform Setup & Maintenance Wizard",
        ["lang.toggle"] = "العربية",

        ["step.1"] = "1. Welcome",
        ["step.2"] = "2. Options",
        ["step.3"] = "3. Install",
        ["step.4"] = "4. Finish",

        ["welcome.title"] = "Welcome to Universal Media Downloader Setup",
        ["welcome.body"] = "This wizard installs Universal Media Downloader, creates system shortcuts, and optionally registers udloader:// links and browser native messaging.",
        ["welcome.existing.title"] = "Existing Installation Detected",
        ["welcome.existing.detected"] = "Detected existing installation",
        ["welcome.features.title"] = "What will be configured",
        ["welcome.feature.1"] = "Standalone desktop application with embedded extraction engine & FFmpeg support",
        ["welcome.feature.2"] = "Start Menu / Desktop / App Bundle integration plus custom URL & browser extension host",
        ["welcome.feature.3"] = "Clean uninstall support that preserves your downloads, settings, and history by default",
        ["welcome.payload.title"] = "Installer Package Source",
        ["welcome.payload.checking"] = "Checking payload...",
        ["welcome.license"] = "By continuing, you accept the MIT License terms of Universal Media Downloader.",

        ["options.title"] = "Installation Options",
        ["options.scope.title"] = "Install Scope",
        ["options.scope.current"] = "Current User Only (Recommended — no administrator prompt)",
        ["options.scope.all"] = "All Users (System-wide — requires administrator/root privileges)",
        ["options.dir.title"] = "Destination Folder",
        ["options.dir.browse"] = "Browse...",
        ["options.dir.picker"] = "Select Installation Directory",
        ["options.space.prefix"] = "Estimated required space: ~",
        ["options.space.fallback"] = "Estimated required space: ~80 MB",
        ["options.integration.title"] = "Shortcuts & System Integration",
        ["options.startmenu"] = "Create Start Menu / Applications launcher shortcut",
        ["options.desktop"] = "Create Desktop shortcut",
        ["options.protocols"] = "Register udloader:// and downloader:// browser links",
        ["options.native"] = "Register Browser Extension Native Messaging host (Chrome / Edge / Firefox)",
        ["options.launch"] = "Launch Universal Media Downloader when setup completes",

        ["uninstall.title"] = "Uninstall Universal Media Downloader",
        ["uninstall.cleanup.title"] = "Cleanup Options",
        ["uninstall.removedata"] = "Also remove local settings, download history database, and cookies",
        ["uninstall.note"] = "Your downloaded media files in your Downloads folder are never deleted.",

        ["progress.installing"] = "Installing Universal Media Downloader...",
        ["progress.upgrading"] = "Upgrading Universal Media Downloader...",
        ["progress.uninstalling"] = "Uninstalling Universal Media Downloader...",
        ["progress.preparing"] = "Preparing...",
        ["progress.starting"] = "Starting setup...",
        ["progress.removing"] = "Removing files...",
        ["progress.cancelling"] = "Cancelling...",

        ["finish.location"] = "Location",
        ["finish.ok.title"] = "Installation Complete",
        ["finish.ok.launched"] = "Installation succeeded and the application has been launched.",
        ["finish.ok.ready"] = "Installation succeeded. You can launch Universal Media Downloader now.",
        ["finish.cancelled.title"] = "Installation Cancelled",
        ["finish.cancelled.summary"] = "Setup was cancelled before completion.",
        ["finish.failed.title"] = "Installation Failed",
        ["finish.uninstall.ok.title"] = "Uninstall Complete",
        ["finish.uninstall.ok.summary"] = "Universal Media Downloader was removed from your computer.",
        ["finish.uninstall.failed.title"] = "Uninstall Failed",
        ["finish.admin.title"] = "Administrator Permission Required",
        ["finish.admin.install"] = "Elevation was cancelled. Choose 'Current User Only' to install without administrator privileges.",
        ["finish.admin.uninstall"] = "Administrator permission is required to uninstall a system-wide installation.",

        ["btn.close"] = "Close",
        ["btn.cancel"] = "Cancel",
        ["btn.back"] = "Back",
        ["btn.uninstall"] = "Uninstall",
        ["btn.launch"] = "Launch App",
        ["btn.configure"] = "Configure Install",
        ["btn.upgrade_repair"] = "Upgrade / Repair",
        ["btn.install_now"] = "Install Now",
        ["btn.install_now_admin"] = "Install Now (Admin)",
        ["btn.install_upgrade"] = "Install / Upgrade",
        ["btn.upgrade_admin"] = "Upgrade (Admin)",
        ["btn.uninstall_now"] = "Uninstall Now",
        ["btn.finish"] = "Finish",
    };

    private static readonly Dictionary<string, string> ArabicStrings = new()
    {
        ["window.title"] = "مثبّت Universal Media Downloader",
        ["app.title"] = "Universal Media Downloader",
        ["header.subtitle"] = "معالج التثبيت والصيانة متعدد المنصات",
        ["lang.toggle"] = "English",

        ["step.1"] = "١. الترحيب",
        ["step.2"] = "٢. الخيارات",
        ["step.3"] = "٣. التثبيت",
        ["step.4"] = "٤. الإنهاء",

        ["welcome.title"] = "مرحباً بك في معالج تثبيت Universal Media Downloader",
        ["welcome.body"] = "يقوم هذا المعالج بتثبيت التطبيق، وإنشاء الاختصارات، وتسجيل روابط udloader:// ومضيف إضافة المتصفح اختيارياً.",
        ["welcome.existing.title"] = "تم اكتشاف تثبيت حالي",
        ["welcome.existing.detected"] = "تم اكتشاف نسخة مثبّتة",
        ["welcome.features.title"] = "ما سيتم إعداده",
        ["welcome.feature.1"] = "تطبيق سطح مكتب مستقل مع محرك الاستخراج المدمج ودعم FFmpeg",
        ["welcome.feature.2"] = "تكامل قائمة ابدأ وسطح المكتب وحزمة التطبيقات مع الروابط المخصصة وإضافة المتصفح",
        ["welcome.feature.3"] = "إزالة نظيفة للتطبيق تحافظ افتراضياً على تنزيلاتك وإعداداتك وسجل التنزيل",
        ["welcome.payload.title"] = "مصدر حزمة التثبيت",
        ["welcome.payload.checking"] = "جارٍ التحقق من الحزمة...",
        ["welcome.license"] = "بالمتابعة، فإنك توافق على شروط ترخيص MIT الخاصة بتطبيق Universal Media Downloader.",

        ["options.title"] = "خيارات التثبيت",
        ["options.scope.title"] = "نطاق التثبيت",
        ["options.scope.current"] = "المستخدم الحالي فقط (مستحسن — بدون صلاحيات مسؤول)",
        ["options.scope.all"] = "جميع المستخدمين (على مستوى النظام — يتطلب صلاحيات المسؤول/الجذر)",
        ["options.dir.title"] = "مجلد التثبيت",
        ["options.dir.browse"] = "استعراض...",
        ["options.dir.picker"] = "اختر مجلد التثبيت",
        ["options.space.prefix"] = "المساحة التقديرية المطلوبة: ~",
        ["options.space.fallback"] = "المساحة التقديرية المطلوبة: ~80 MB",
        ["options.integration.title"] = "الاختصارات وتكامل النظام",
        ["options.startmenu"] = "إنشاء اختصار في قائمة ابدأ / قائمة التطبيقات",
        ["options.desktop"] = "إنشاء اختصار على سطح المكتب",
        ["options.protocols"] = "تسجيل روابط المتصفح udloader:// و downloader://",
        ["options.native"] = "تسجيل مضيف المراسلة الأصلي لإضافة المتصفح (Chrome / Edge / Firefox)",
        ["options.launch"] = "تشغيل Universal Media Downloader بعد اكتمال التثبيت",

        ["uninstall.title"] = "إزالة تثبيت Universal Media Downloader",
        ["uninstall.cleanup.title"] = "خيارات التنظيف",
        ["uninstall.removedata"] = "حذف الإعدادات المحلية وقاعدة بيانات السجل وملفات تعريف الارتباط أيضاً",
        ["uninstall.note"] = "لن يتم حذف ملفات الوسائط التي قمت بتنزيلها أبداً.",

        ["progress.installing"] = "جارٍ تثبيت Universal Media Downloader...",
        ["progress.upgrading"] = "جارٍ ترقية Universal Media Downloader...",
        ["progress.uninstalling"] = "جارٍ إزالة تثبيت Universal Media Downloader...",
        ["progress.preparing"] = "جارٍ التحضير...",
        ["progress.starting"] = "جارٍ بدء الإعداد...",
        ["progress.removing"] = "جارٍ إزالة الملفات...",
        ["progress.cancelling"] = "جارٍ الإلغاء...",

        ["finish.location"] = "المسار",
        ["finish.ok.title"] = "اكتمل التثبيت",
        ["finish.ok.launched"] = "نجح التثبيت وتم تشغيل التطبيق.",
        ["finish.ok.ready"] = "نجح التثبيت. يمكنك تشغيل Universal Media Downloader الآن.",
        ["finish.cancelled.title"] = "تم إلغاء التثبيت",
        ["finish.cancelled.summary"] = "تم إلغاء الإعداد قبل اكتماله.",
        ["finish.failed.title"] = "فشل التثبيت",
        ["finish.uninstall.ok.title"] = "اكتملت الإزالة",
        ["finish.uninstall.ok.summary"] = "تمت إزالة Universal Media Downloader من جهازك.",
        ["finish.uninstall.failed.title"] = "فشلت الإزالة",
        ["finish.admin.title"] = "صلاحيات المسؤول مطلوبة",
        ["finish.admin.install"] = "تم إلغاء طلب الصلاحيات. اختر 'المستخدم الحالي فقط' للتثبيت بدون صلاحيات مسؤول.",
        ["finish.admin.uninstall"] = "صلاحيات المسؤول مطلوبة لإزالة التثبيت على مستوى النظام.",

        ["btn.close"] = "إغلاق",
        ["btn.cancel"] = "إلغاء",
        ["btn.back"] = "السابق",
        ["btn.uninstall"] = "إزالة التثبيت",
        ["btn.launch"] = "تشغيل التطبيق",
        ["btn.configure"] = "إعداد التثبيت",
        ["btn.upgrade_repair"] = "ترقية / إصلاح",
        ["btn.install_now"] = "تثبيت الآن",
        ["btn.install_now_admin"] = "تثبيت الآن (مسؤول)",
        ["btn.install_upgrade"] = "تثبيت / ترقية",
        ["btn.upgrade_admin"] = "ترقية (مسؤول)",
        ["btn.uninstall_now"] = "إزالة الآن",
        ["btn.finish"] = "إنهاء",
    };
}
