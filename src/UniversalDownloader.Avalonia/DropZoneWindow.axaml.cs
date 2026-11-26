using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace UniversalDownloader.Avalonia;

public partial class DropZoneWindow : Window
{
    private static readonly IBrush DefaultBorderBrush = new SolidColorBrush(Color.Parse("#3B82F6"));
    private static readonly IBrush ActiveBorderBrush = new SolidColorBrush(Color.Parse("#6366F1"));
    private static readonly IBrush DefaultBgBrush = new SolidColorBrush(Color.Parse("#E610111A"));
    private static readonly IBrush ActiveBgBrush = new SolidColorBrush(Color.Parse("#E61E1B4B"));

    public event Action<string>? UrlDropped;
    public event Action? OpenAppRequested;

    public DropZoneWindow()
    {
        InitializeComponent();
        AddHandler(DragDrop.DragEnterEvent, OnDragEnter);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DragLeaveEvent, OnDragLeave);
        AddHandler(DragDrop.DropEvent, OnDrop);
    }

    private void Border_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            BeginMoveDrag(e);
        }
    }

    private void OnDragEnter(object? sender, DragEventArgs e)
    {
        RootBorder.BorderBrush = ActiveBorderBrush;
        RootBorder.Background = ActiveBgBrush;
        DropText.Foreground = new SolidColorBrush(Color.Parse("#A5B4FC"));
        e.DragEffects = DragDropEffects.Copy | DragDropEffects.Link;
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = DragDropEffects.Copy | DragDropEffects.Link;
    }

    private void OnDragLeave(object? sender, DragEventArgs e)
    {
        RootBorder.BorderBrush = DefaultBorderBrush;
        RootBorder.Background = DefaultBgBrush;
        DropText.Foreground = new SolidColorBrush(Color.Parse("#F8FAFC"));
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        OnDragLeave(sender, e);

        string? droppedText = null;
        if (e.Data.Contains(DataFormats.Text))
        {
            droppedText = e.Data.GetText();
        }
        else if (e.Data.Contains(DataFormats.Files))
        {
            var files = e.Data.GetFiles();
            if (files != null)
            {
                foreach (var file in files)
                {
                    droppedText = file.Path.LocalPath;
                    break;
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(droppedText))
        {
            UrlDropped?.Invoke(droppedText.Trim());
        }
    }

    private void Close_Click(object? sender, RoutedEventArgs e)
    {
        Hide();
    }

    private void OpenApp_Click(object? sender, RoutedEventArgs e)
    {
        OpenAppRequested?.Invoke();
    }
}
