using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using UniversalDownloader.Core;

namespace UniversalDownloader.Avalonia;

public partial class RefreshUrlWindow : Window
{
    private readonly long? _expectedSize;
    public string? NewUrl { get; private set; }

    public RefreshUrlWindow() : this(string.Empty, null, null)
    {
    }

    public RefreshUrlWindow(string currentUrl, string? title = null, long? expectedSize = null)
    {
        InitializeComponent();
        _expectedSize = expectedSize;
        CurrentUrlBox.Text = currentUrl ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(title))
        {
            Title = $"Refresh Address — {title}";
        }
    }

    private async void PasteClipboardButton_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard != null)
            {
                var text = await clipboard.GetTextAsync();
                if (!string.IsNullOrWhiteSpace(text))
                {
                    NewUrlBox.Text = text.Trim();
                }
            }
        }
        catch
        {
            // Clipboard access fallback
        }
    }

    private void CancelButton_Click(object? sender, RoutedEventArgs e)
    {
        Close(false);
    }

    private async void ValidateButton_Click(object? sender, RoutedEventArgs e)
    {
        var rawUrl = NewUrlBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            StatusText.Text = "Please enter a valid new URL.";
            StatusText.Foreground = new SolidColorBrush(Color.Parse("#EF4444"));
            return;
        }

        ValidationSpinner.IsVisible = true;
        ValidateButton.IsEnabled = false;
        StatusText.Text = "Probing new download address and checking HTTP Range headers...";
        StatusText.Foreground = new SolidColorBrush(Color.Parse("#38BDF8"));

        try
        {
            var probe = await UrlRefresher.ProbeNewUrlAsync(rawUrl, _expectedSize);
            if (probe.IsValid)
            {
                NewUrl = rawUrl;
                StatusText.Text = "Address verified successfully! Ready to apply.";
                StatusText.Foreground = new SolidColorBrush(Color.Parse("#22C55E"));
                await Task.Delay(300);
                Close(true);
            }
            else
            {
                StatusText.Text = $"Validation error: {probe.ErrorMessage ?? "Server refused or returned error"}";
                StatusText.Foreground = new SolidColorBrush(Color.Parse("#EF4444"));
            }
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Probe failed: {ex.Message}";
            StatusText.Foreground = new SolidColorBrush(Color.Parse("#EF4444"));
        }
        finally
        {
            ValidationSpinner.IsVisible = false;
            ValidateButton.IsEnabled = true;
        }
    }
}
