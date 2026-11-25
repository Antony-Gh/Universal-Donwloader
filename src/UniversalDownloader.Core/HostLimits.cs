using System;
using System.Collections.Concurrent;

namespace UniversalDownloader.Core;

/// <summary>
/// Thread-safe registry tracking learned per-host connection limits and rate-limit throttles.
/// </summary>
public static class HostLimits
{
    private record HostLimitEntry(int Limit, DateTimeOffset ExpiresAt);

    private static readonly ConcurrentDictionary<string, HostLimitEntry> Limits = new(StringComparer.OrdinalIgnoreCase);

    public static string NormalizeHost(string urlOrHost)
    {
        if (string.IsNullOrWhiteSpace(urlOrHost)) return string.Empty;
        var s = urlOrHost.Trim();
        if (s.Contains("://"))
        {
            if (Uri.TryCreate(s, UriKind.Absolute, out var uri))
            {
                return uri.Host;
            }
        }
        var slashIdx = s.IndexOf('/');
        return slashIdx > 0 ? s.Substring(0, slashIdx).ToLowerInvariant() : s.ToLowerInvariant();
    }

    public static void RecordRateLimit(string urlOrHost, int safeConcurrency = 1, TimeSpan? ttl = null)
    {
        var host = NormalizeHost(urlOrHost);
        if (string.IsNullOrEmpty(host)) return;

        var expiration = DateTimeOffset.UtcNow.Add(ttl ?? TimeSpan.FromMinutes(5));
        Limits[host] = new HostLimitEntry(Math.Max(1, safeConcurrency), expiration);
    }

    public static int? GetLimit(string urlOrHost)
    {
        var host = NormalizeHost(urlOrHost);
        if (string.IsNullOrEmpty(host)) return null;

        if (Limits.TryGetValue(host, out var entry))
        {
            if (DateTimeOffset.UtcNow < entry.ExpiresAt)
            {
                return entry.Limit;
            }
            Limits.TryRemove(host, out _);
        }
        return null;
    }

    public static bool IsThrottled(string urlOrHost)
    {
        return GetLimit(urlOrHost).HasValue;
    }

    public static void Clear(string? urlOrHost = null)
    {
        if (!string.IsNullOrEmpty(urlOrHost))
        {
            Limits.TryRemove(NormalizeHost(urlOrHost), out _);
        }
        else
        {
            Limits.Clear();
        }
    }
}
