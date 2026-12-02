using System;
using System.IO;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using UniversalDownloader.Core;

namespace UniversalDownloader.Avalonia;

public partial class ImageViewerWindow : Window
{
    private readonly string _filePath;
    private readonly bool _isArabic;
    private bool _isActualSize;

    public ImageViewerWindow() : this(string.Empty, "Image Viewer", false)
    {
    }

    public ImageViewerWindow(string filePath, string? title = null, bool isArabic = false)
    {
        InitializeComponent();
        _filePath = filePath;
        _isArabic = isArabic;

        if (_isArabic)
        {
            FlowDirection = FlowDirection.RightToLeft;
            ZoomToggleButton.Content = "تكبير 100%";
            OpenExternalButton.Content = "فتح بالتطبيق الافتراضي";
            OpenFolderButton.Content = "إظهار بالمجلد";
            CopyPathButton.Content = "نسخ المسار";
            CloseButton.Content = "إغلاق";
        }

        TitleText.Text = string.IsNullOrWhiteSpace(title) ? Path.GetFileName(filePath) : title;
        Title = TitleText.Text;

        LoadImage();
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
        };
    }

    private void LoadImage()
    {
        if (string.IsNullOrWhiteSpace(_filePath) || !File.Exists(_filePath))
        {
            MetaText.Text = _isArabic ? "الملف غير موجود على الجهاز." : "File not found on disk.";
            return;
        }

        try
        {
            var bytes = File.ReadAllBytes(_filePath);
            using var ms = new MemoryStream(bytes);
            var bmp = new Bitmap(ms);
            PreviewImage.Source = bmp;
            var px = bmp.PixelSize;
            MetaText.Text = $"{px.Width} × {px.Height} px • {PlatformUtils.FormatBytes(bytes.Length)} • {_filePath}";
        }
        catch (Exception ex)
        {
            MetaText.Text = ex.Message;
        }
    }

    private void ZoomToggleButton_Click(object? sender, RoutedEventArgs e)
    {
        _isActualSize = !_isActualSize;
        if (_isActualSize)
        {
            PreviewImage.Stretch = Stretch.None;
            ZoomToggleButton.Content = _isArabic ? "ملاءمة النافذة" : "Fit Window";
        }
        else
        {
            PreviewImage.Stretch = Stretch.Uniform;
            ZoomToggleButton.Content = _isArabic ? "تكبير 100%" : "100% Zoom";
        }
    }

    private void OpenExternalButton_Click(object? sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_filePath))
            PlatformUtils.OpenFile(_filePath);
    }

    private void OpenFolderButton_Click(object? sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_filePath))
            PlatformUtils.OpenFolder(_filePath);
    }

    private async void CopyPathButton_Click(object? sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_filePath)) return;
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard != null)
        {
            await clipboard.SetTextAsync(_filePath);
            StatusText.Text = _isArabic ? "تم نسخ المسار" : "Path copied!";
        }
    }

    private void CloseButton_Click(object? sender, RoutedEventArgs e) => Close();
}
