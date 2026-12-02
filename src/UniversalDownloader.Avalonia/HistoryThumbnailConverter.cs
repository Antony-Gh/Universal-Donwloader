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

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string path || string.IsNullOrWhiteSpace(path))
            return null;

        // Only decode local files synchronously; remote URLs are skipped to keep list scrolling instant
        if (path.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return null;

        if (_cache.TryGetValue(path, out var cached))
            return cached;

        if (_cache.Count >= MaxCacheEntries)
            _cache.Clear();

        Bitmap? decoded = null;
        try
        {
            if (File.Exists(path))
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
