using System;
using System.IO;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using UniversalDownloader.Core;

namespace UniversalDownloader.Avalonia;

public partial class ShareQrWindow : Window
{
    private readonly LanFileShareServer? _server;
    private readonly bool _isArabic;

    public ShareQrWindow() : this(string.Empty, false)
    {
    }

    public ShareQrWindow(string filePath, bool isArabic = false)
    {
        InitializeComponent();
        _isArabic = isArabic;

        if (_isArabic)
        {
            FlowDirection = FlowDirection.RightToLeft;
            Title = "إرسال للهاتف عبر Wi-Fi";
            HeaderTitleText.Text = "إرسال الملف للهاتف عبر Wi-Fi";
            HeaderSubtitleText.Text = "امسح رمز QR بكاميرا الهاتف أو الصق الرابط في تطبيق أندرويد (على نفس شبكة Wi-Fi).";
            CopyUrlButton.Content = "نسخ";
            TransferStatusText.Text = "في انتظار اتصال الهاتف...";
            FirewallHintText.Text = "يتوقف الخادم تلقائياً بمجرد إغلاق هذه النافذة.";
            CloseButton.Content = "إغلاق";
        }

        if (!string.IsNullOrWhiteSpace(filePath) && File.Exists(filePath))
        {
            try
            {
                _server = new LanFileShareServer(filePath);
                FileNameText.Text = _server.FileName;
                FileSizeText.Text = PlatformUtils.FormatBytes(_server.FileSize);
                ShareUrlBox.Text = _server.ShareUrl;

                var qrBytes = LanFileShareServer.GenerateQrPngBytes(_server.ShareUrl, pixelsPerModule: 10);
                using var ms = new MemoryStream(qrBytes);
                QrCodeImage.Source = new Bitmap(ms);

                _server.DownloadCountChanged += count =>
                {
                    Dispatcher.UIThread.Post(() =>
                    {
                        TransferStatusText.Text = _isArabic
                            ? $"تم تحميل الملف على الهاتف بنجاح ({count})"
                            : $"Transferred successfully to device ({count} download{(count == 1 ? "" : "s")})";
                    });
                };
            }
            catch (Exception ex)
            {
                TransferStatusText.Text = ex.Message;
                TransferStatusText.Foreground = Brush.Parse("#F87171");
            }
        }
        else
        {
            TransferStatusText.Text = _isArabic ? "الملف غير موجود." : "File not found on disk.";
            TransferStatusText.Foreground = Brush.Parse("#F87171");
        }

        Closed += (_, _) => _server?.Dispose();
    }

    private async void CopyUrlButton_Click(object? sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(ShareUrlBox.Text)) return;
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard != null)
        {
            await clipboard.SetTextAsync(ShareUrlBox.Text);
            TransferStatusText.Text = _isArabic ? "تم نسخ الرابط!" : "LAN link copied to clipboard!";
        }
    }

    private void CloseButton_Click(object? sender, RoutedEventArgs e) => Close();
}
