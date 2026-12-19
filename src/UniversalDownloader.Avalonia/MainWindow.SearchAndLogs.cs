using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UniversalDownloader.Core;
using UniversalDownloader.Core.Models;

namespace UniversalDownloader.Avalonia;

public partial class MainWindow
{
    private async void QuickCopyLogsButton_Click(object? sender, RoutedEventArgs e)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard != null && _quickLogs.Count > 0)
        {
            var fullText = string.Join(Environment.NewLine, _quickLogs.Select(l => l.FormattedText));
            await clipboard.SetTextAsync(fullText);
            QuickCopyText.Text = "Copied!";
            DispatcherTimer.RunOnce(() => QuickCopyText.Text = "Copy Output", TimeSpan.FromSeconds(2));
        }
    }

    private async void CopyAllLogsButton_Click(object? sender, RoutedEventArgs e)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard != null && _filteredMainLogs.Count > 0)
        {
            var fullText = string.Join(Environment.NewLine, _filteredMainLogs.Select(l => l.FormattedText));
            await clipboard.SetTextAsync(fullText);
            CopyAllLogsText.Text = "Copied!";
            DispatcherTimer.RunOnce(() => CopyAllLogsText.Text = "Copy All", TimeSpan.FromSeconds(2));
        }
    }

    private async void SaveAllLogsButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_filteredMainLogs.Count == 0) return;

        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;

        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save Console Logs",
            SuggestedFileName = $"universal-downloader-log-{DateTime.Now:yyyyMMdd-HHmmss}.txt",
            DefaultExtension = "txt"
        });

        if (file != null)
        {
            await using var stream = await file.OpenWriteAsync();
            await using var writer = new StreamWriter(stream);
            var fullText = string.Join(Environment.NewLine, _filteredMainLogs.Select(l => l.FormattedText));
            await writer.WriteAsync(fullText);
            SaveAllLogsText.Text = "Saved!";
            DispatcherTimer.RunOnce(() => SaveAllLogsText.Text = "Save Logs", TimeSpan.FromSeconds(2));
        }
    }

    private void ClearLogsButton_Click(object? sender, RoutedEventArgs e)
    {
        while (_incomingLogs.TryDequeue(out _)) { }
        lock (_allLogsLock)
        {
            _allLogs.Clear();
        }
        _quickLogs.Clear();
        _filteredMainLogs.Clear();
        UpdateMainLogCount();
    }

    private void LogsFilterBox_TextChanged(object? sender, TextChangedEventArgs e)
    {
        var filter = LogsFilterBox.Text?.Trim();
        List<LogMessage> matching;
        lock (_allLogsLock)
        {
            matching = string.IsNullOrEmpty(filter)
                ? new List<LogMessage>(_allLogs)
                : _allLogs.Where(l => l.FormattedText.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        _filteredMainLogs.Clear();
        foreach (var log in matching)
        {
            _filteredMainLogs.Add(log);
        }

        if ((AutoScrollCheck.IsChecked ?? true) && _filteredMainLogs.Count > 0)
        {
            MainLogListBox.ScrollIntoView(_filteredMainLogs[^1]);
        }

        UpdateMainLogCount(matching.Count);
    }

    private void UpdateMainLogCount(int? filteredCount = null)
    {
        int total;
        lock (_allLogsLock)
        {
            total = _allLogs.Count;
        }
        var shown = filteredCount ?? _filteredMainLogs.Count;
        MainLogCountLabel.Text = total == shown
            ? $"Total: {total} log lines"
            : $"Showing {shown} of {total} log lines (filtered)";
    }

    private void PopOutLogsButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_logWindow == null)
        {
            _logWindow = new LogWindow();
            _logWindow.Closed += (s, ev) => _logWindow = null;
            List<LogMessage> copy;
            lock (_allLogsLock)
            {
                copy = new List<LogMessage>(_allLogs);
            }
            _logWindow.LoadLogs(copy);
            _logWindow.Show(this);
        }
        else
        {
            _logWindow.Activate();
        }
    }

    // ─── YouTube Text Search & Webpage Sniffer ───

    private async void SearchButton_Click(object? sender, RoutedEventArgs e)
    {
        var query = UrlTextBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(query))
        {
            GlobalStatusText.Text = "Enter a song or video name to search YouTube.";
            return;
        }
        await RunSearchAsync(query);
    }

    private async Task RunSearchAsync(string query)
    {
        SearchButton.IsEnabled = false;
        SuggestionsCard.IsVisible = false;
        GlobalStatusText.Text = $"Searching YouTube for \"{query}\"...";
        OnRawOutputReceived(this, $"[Search] Querying YouTube for: {query}");

        try
        {
            var results = await _client.SearchAsync(query, limit: 10);
            SearchResultsListBox.ItemsSource = results;
            SearchResultsHeader.Text = results.Count > 0
                ? $"YouTube Search Results ({results.Count})"
                : $"No YouTube results found for \"{query}\"";
            SearchResultsCard.IsVisible = true;
            GlobalStatusText.Text = $"Found {results.Count} YouTube results.";
            OnRawOutputReceived(this, $"[Success] YouTube search returned {results.Count} result(s).");
        }
        catch (Exception ex)
        {
            OnRawOutputReceived(this, $"[Error] YouTube search failed: {ex.Message}");
            GlobalStatusText.Text = $"Search failed: {ex.Message}";
        }
        finally
        {
            SearchButton.IsEnabled = true;
        }
    }

    private void SelectSearchResult_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: SearchResultModel item } && !string.IsNullOrWhiteSpace(item.Url))
        {
            SearchResultsCard.IsVisible = false;
            SuggestionsCard.IsVisible = false;
            UrlTextBox.Text = item.Url;
            GlobalStatusText.Text = $"Selected: {item.Title}";
        }
    }

    private void CloseSearchResults_Click(object? sender, RoutedEventArgs e)
    {
        SearchResultsCard.IsVisible = false;
    }

    private async void SniffButton_Click(object? sender, RoutedEventArgs e)
    {
        var url = UrlTextBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(url))
        {
            GlobalStatusText.Text = "Enter a webpage URL to sniff embedded media streams.";
            return;
        }

        SniffButton.IsEnabled = false;
        GlobalStatusText.Text = $"Sniffing embedded media on {url}...";
        OnRawOutputReceived(this, $"[Sniffer] Scanning webpage HTML: {url}");

        try
        {
            var items = await _client.SniffPageMediaAsync(url);
            SniffedMediaListBox.ItemsSource = items;
            SniffedMediaHeader.Text = items.Count > 0
                ? $"Discovered Page Media ({items.Count})"
                : "No embedded video/audio/HLS streams found on this page";
            SniffedMediaCard.IsVisible = true;
            GlobalStatusText.Text = $"Discovered {items.Count} embedded stream(s).";
            OnRawOutputReceived(this, $"[Success] Page media scan found {items.Count} embedded stream(s).");
        }
        catch (Exception ex)
        {
            OnRawOutputReceived(this, $"[Error] Media sniff failed: {ex.Message}");
            GlobalStatusText.Text = $"Sniff failed: {ex.Message}";
        }
        finally
        {
            SniffButton.IsEnabled = true;
        }
    }

    private void SelectSniffedMedia_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: SniffedMediaModel item } && !string.IsNullOrWhiteSpace(item.Url))
        {
            SniffedMediaCard.IsVisible = false;
            UrlTextBox.Text = item.Url;
            GlobalStatusText.Text = $"Loaded sniffed {item.MediaType.ToUpperInvariant()} stream.";
        }
    }

    private void CloseSniffedMedia_Click(object? sender, RoutedEventArgs e)
    {
        SniffedMediaCard.IsVisible = false;
    }
}
