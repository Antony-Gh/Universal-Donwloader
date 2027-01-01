using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace UniversalDownloader.Core;

/// <summary>
/// Safeguard against false-200 responses where a web server returns an HTML error/paywall/challenge
/// page (such as Cloudflare Turnstile, captive portal, or expired login) instead of a requested binary file.
/// </summary>
public static class AntiHtmlGuard
{
    private static readonly HashSet<string> BinaryExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        // Video
        "mp4", "mkv", "webm", "avi", "mov", "flv", "wmv", "ts", "m2ts", "3gp", "vob",
        // Audio
        "mp3", "m4a", "flac", "wav", "aac", "ogg", "opus", "wma", "aiff", "alac",
        // Archives & disk images
        "zip", "tar", "gz", "bz2", "xz", "7z", "rar", "iso", "zst", "img",
        // Executables & installers
        "exe", "msi", "dmg", "pkg", "deb", "rpm", "bin", "appimage", "flatpak", "apk",
        // Binary documents & images
        "pdf", "doc", "docx", "xls", "xlsx", "ppt", "pptx",
        "jpg", "jpeg", "png", "gif", "webp", "bmp", "tiff", "avif", "ico"
    };

    private static readonly string[] ChallengeSignatures =
    {
        "just a moment...",
        "cf-turnstile",
        "window._cf_chl_opt",
        "attention required! | cloudflare",
        "<title>access denied</title>",
        "<title>login</title>",
        "<title>sign in</title>",
        "captcha",
        "recaptcha"
    };

    private static readonly (string Label, byte[] AsciiLowerBytes)[] ChallengeSignatureBytes = BuildChallengeSignatureBytes();

    private static (string Label, byte[] AsciiLowerBytes)[] BuildChallengeSignatureBytes()
    {
        var list = new (string, byte[])[ChallengeSignatures.Length];
        for (int i = 0; i < ChallengeSignatures.Length; i++)
        {
            list[i] = (ChallengeSignatures[i], Encoding.ASCII.GetBytes(ChallengeSignatures[i]));
        }
        return list;
    }

    private static readonly byte[] PrefixDoctypeHtml = Encoding.ASCII.GetBytes("<!doctype html");
    private static readonly byte[] PrefixHtml = Encoding.ASCII.GetBytes("<html");
    private static readonly byte[] PrefixXml = Encoding.ASCII.GetBytes("<?xml");

    /// <summary>
    /// Checks whether the given filename or path has a recognized binary extension.
    /// </summary>
    public static bool IsBinaryFileName(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return false;
        var ext = Path.GetExtension(fileName).TrimStart('.');
        return BinaryExtensions.Contains(ext);
    }

    /// <summary>
    /// Evaluates headers and/or body sample to determine if the response is an HTML paywall or challenge.
    /// </summary>
    public static (bool IsHtml, string Reason) IsHtmlOrChallenge(
        IReadOnlyDictionary<string, string>? headers,
        byte[]? bodySample,
        long? size = null)
    {
        if (headers != null)
        {
            foreach (var kvp in headers)
            {
                if (string.Equals(kvp.Key, "cf-mitigated", StringComparison.OrdinalIgnoreCase) &&
                    kvp.Value.IndexOf("challenge", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return (true, "Cloudflare anti-bot challenge detected (cf-mitigated: challenge)");
                }

                if (string.Equals(kvp.Key, "content-type", StringComparison.OrdinalIgnoreCase))
                {
                    var val = kvp.Value.ToLowerInvariant();
                    if (val.Contains("text/html") || val.Contains("application/xhtml+xml"))
                    {
                        if (!size.HasValue || size.Value < 2 * 1024 * 1024)
                        {
                            return (true, $"Server responded with HTML content-type ({kvp.Value}) for expected binary download");
                        }
                    }
                }
            }
        }

        if (bodySample != null && bodySample.Length > 0)
        {
            var len = Math.Min(bodySample.Length, 8192);
            var sampleSpan = bodySample.AsSpan(0, len);
            int start = 0;
            while (start < sampleSpan.Length && sampleSpan[start] <= 0x20)
                start++;
            var trimmed = sampleSpan.Slice(start);

            if (StartsWithAsciiIgnoreCase(trimmed, PrefixDoctypeHtml) ||
                StartsWithAsciiIgnoreCase(trimmed, PrefixHtml) ||
                StartsWithAsciiIgnoreCase(trimmed, PrefixXml))
            {
                return (true, "Response content begins with HTML/XML markup");
            }

            foreach (var (label, needle) in ChallengeSignatureBytes)
            {
                if (NativeAccelerator.ContainsAsciiIgnoreCase(sampleSpan, needle))
                {
                    return (true, $"Anti-bot or authentication barrier detected ('{label}')");
                }
            }
        }

        return (false, string.Empty);
    }

    private static bool StartsWithAsciiIgnoreCase(ReadOnlySpan<byte> source, ReadOnlySpan<byte> lowerPrefix)
    {
        if (source.Length < lowerPrefix.Length) return false;
        for (int i = 0; i < lowerPrefix.Length; i++)
        {
            byte b = source[i];
            if (b >= (byte)'A' && b <= (byte)'Z') b = (byte)(b + 32);
            if (b != lowerPrefix[i]) return false;
        }
        return true;
    }

    /// <summary>
    /// Inspects an existing file on disk and verifies that a binary file does not contain an HTML error page.
    /// </summary>
    public static (bool IsValid, string Reason) VerifyAntiHtmlGuard(string filePath)
    {
        if (!File.Exists(filePath))
        {
            return (false, "File does not exist on disk.");
        }

        if (!IsBinaryFileName(filePath))
        {
            return (true, "Non-binary file extension; skipped anti-HTML check.");
        }

        var fileInfo = new FileInfo(filePath);
        if (fileInfo.Length == 0)
        {
            return (false, "Downloaded file is empty (0 bytes).");
        }

        if (fileInfo.Length > 10 * 1024 * 1024)
        {
            return (true, "File size exceeds HTML error page threshold.");
        }

        try
        {
            using var fs = fileInfo.OpenRead();
            var buffer = new byte[Math.Min(8192, (int)fileInfo.Length)];
            var read = fs.Read(buffer, 0, buffer.Length);
            if (read > 0)
            {
                var (isHtml, reason) = IsHtmlOrChallenge(null, buffer, fileInfo.Length);
                if (isHtml)
                {
                    return (false, $"False-200 Paywall/Challenge detected: {reason}");
                }
            }
        }
        catch (Exception ex)
        {
            return (false, $"Could not inspect file: {ex.Message}");
        }

        return (true, "File passed anti-HTML validation.");
    }
}
