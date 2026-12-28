using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using Avalonia.Data.Converters;
using Avalonia.Media.Imaging;

namespace UniversalDownloader.Avalonia;

/// <summary>
/// Converts a local image filepath (from HistoryRecordModel.ThumbnailCandidatePath) into a cached,
/// low-memory Avalonia Bitmap thumbnail without holding file locks on disk.
/// </summary>
public sealed class HistoryThumbnailConverter : IValueConverter
{
    public static readonly HistoryThumbnailConverter Instance = new();

    private static readonly ConcurrentDictionary<string, Bitmap?> _cache = new(StringComparer.OrdinalIgnoreCase);
    private const int MaxCacheEntries = 200;
    private const long MaxDecodeFileBytes = 8 * 1024 * 1024;

    public static void PrewarmThumbnails(
        System.Collections.Generic.IEnumerable<UniversalDownloader.Core.Models.HistoryRecordModel>? records,
        int maxItems = 25)
    {
        if (records == null) return;
        int count = 0;
        foreach (var record in records)
        {
            if (count >= maxItems) break;
            var path = record?.ThumbnailCandidatePath;
            if (string.IsNullOrWhiteSpace(path)) continue;
            if (path.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            DecodeOrGetCached(path);
            count++;
        }
    }

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string path || string.IsNullOrWhiteSpace(path))
            return null;

        // Only decode local files; remote URLs are skipped to keep list scrolling instant
        if (path.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return null;

        return DecodeOrGetCached(path);
    }

    private static Bitmap? DecodeOrGetCached(string path)
    {
        if (_cache.TryGetValue(path, out var cached))
            return cached;

        if (_cache.Count >= MaxCacheEntries)
            _cache.Clear();

        Bitmap? decoded = null;
        try
        {
            var info = new FileInfo(path);
            if (info.Exists && info.Length > 0 && info.Length <= MaxDecodeFileBytes)
            {
                var bytes = File.ReadAllBytes(path);
                using var ms = new MemoryStream(bytes);
                decoded = Bitmap.DecodeToWidth(ms, 88);
            }
        }
        catch
        {
            decoded = null;
        }

        _cache[path] = decoded;
        return decoded;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
