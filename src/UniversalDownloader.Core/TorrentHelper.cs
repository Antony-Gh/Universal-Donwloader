using System.Web;

namespace UniversalDownloader.Core;

public static class TorrentHelper
{
    public static bool IsTorrentOrMagnet(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        var clean = url.Trim();
        if (clean.StartsWith("magnet:?", StringComparison.OrdinalIgnoreCase)) return true;
        var pathOnly = clean.Split('?')[0].ToLowerInvariant();
        if (pathOnly.EndsWith(".torrent", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    public static string ExtractTorrentName(string target)
    {
        if (string.IsNullOrWhiteSpace(target)) return "Torrent Download";
        var clean = target.Trim();
        if (clean.StartsWith("magnet:?", StringComparison.OrdinalIgnoreCase))
        {
            var uri = new Uri(clean);
            var query = HttpUtility.ParseQueryString(uri.Query);
            var dn = query["dn"];
            if (!string.IsNullOrWhiteSpace(dn)) return dn;

            var xt = query["xt"];
            if (!string.IsNullOrWhiteSpace(xt))
            {
                var parts = xt.Split(':');
                var hash = parts.Length > 0 ? parts[^1] : xt;
                return $"Torrent [{hash[..Math.Min(8, hash.Length)]}]";
            }
            return "BitTorrent Magnet Download";
        }

        var path = clean.Split('?')[0];
        var name = Path.GetFileNameWithoutExtension(path);
        return string.IsNullOrWhiteSpace(name) ? "Torrent Download" : name;
    }

    public static string? ExtractBtih(string target)
    {
        if (string.IsNullOrWhiteSpace(target) || !target.StartsWith("magnet:?", StringComparison.OrdinalIgnoreCase))
            return null;

        try
        {
            var uri = new Uri(target.Trim());
            var query = HttpUtility.ParseQueryString(uri.Query);
            var xt = query["xt"];
            if (!string.IsNullOrWhiteSpace(xt))
            {
                var parts = xt.Split(':');
                return parts.Length > 0 ? parts[^1] : xt;
            }
        }
        catch
        {
            // Ignore parse errors
        }
        return null;
    }
}
