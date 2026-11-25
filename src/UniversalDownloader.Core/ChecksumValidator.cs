using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace UniversalDownloader.Core;

public record ChecksumValidationResult(bool Matches, string ComputedHash, string Algorithm, string ExpectedHash);

public static class ChecksumValidator
{
    private static readonly Regex HexRegex = new(@"\b([a-fA-F0-9]{32,128})\b", RegexOptions.Compiled);

    public static string? DeduceAlgorithm(string hash)
    {
        if (string.IsNullOrWhiteSpace(hash)) return null;
        var clean = hash.Trim().ToLowerInvariant();
        return clean.Length switch
        {
            64 => "SHA256",
            32 => "MD5",
            40 => "SHA1",
            128 => "SHA512",
            _ => null
        };
    }

    public static (string? Hash, string? Algorithm) DetectClipboardHash(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 500)
            return (null, null);

        var matches = HexRegex.Matches(text);
        foreach (Match match in matches)
        {
            var val = match.Groups[1].Value.ToLowerInvariant();
            var algo = DeduceAlgorithm(val);
            if (algo != null)
            {
                return (val, algo);
            }
        }
        return (null, null);
    }

    public static ChecksumValidationResult VerifyFileHash(string filePath, string expectedHash, string? algorithm = null)
    {
        if (!File.Exists(filePath))
            throw new FileNotFoundException("File not found for hash verification", filePath);

        var cleanExpected = expectedHash.Trim().ToLowerInvariant();
        var algo = algorithm?.ToUpperInvariant() ?? DeduceAlgorithm(cleanExpected);
        if (algo == null)
            return new ChecksumValidationResult(false, string.Empty, "UNKNOWN", cleanExpected);

        using var stream = File.OpenRead(filePath);
        byte[] hashBytes;
        if (algo == "SHA256")
        {
            using var sha = SHA256.Create();
            hashBytes = sha.ComputeHash(stream);
        }
        else if (algo == "MD5")
        {
            using var md5 = MD5.Create();
            hashBytes = md5.ComputeHash(stream);
        }
        else if (algo == "SHA1")
        {
            using var sha1 = SHA1.Create();
            hashBytes = sha1.ComputeHash(stream);
        }
        else if (algo == "SHA512")
        {
            using var sha512 = SHA512.Create();
            hashBytes = sha512.ComputeHash(stream);
        }
        else
        {
            return new ChecksumValidationResult(false, string.Empty, algo, cleanExpected);
        }

        var computedHex = Convert.ToHexString(hashBytes).ToLowerInvariant();
        var matches = string.Equals(computedHex, cleanExpected, StringComparison.OrdinalIgnoreCase);
        return new ChecksumValidationResult(matches, computedHex, algo, cleanExpected);
    }

    public static async Task<(string? Hash, string? Algorithm)> ProbeRemoteSidecarAsync(string url, string? targetFilename = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return (null, null);

        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        var baseUrl = url.Split('?')[0];
        var expectedName = targetFilename ?? Path.GetFileName(baseUrl);

        var suffixes = new[]
        {
            (".sha256", "SHA256"),
            (".sha256sum", "SHA256"),
            (".md5", "MD5"),
            (".md5sum", "MD5")
        };

        foreach (var (suffix, algo) in suffixes)
        {
            try
            {
                var sidecarUrl = $"{baseUrl}{suffix}";
                using var resp = await client.GetAsync(sidecarUrl, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
                if (resp.IsSuccessStatusCode)
                {
                    var text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    var lines = text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                    foreach (var rawLine in lines)
                    {
                        var line = rawLine.Trim();
                        if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#')) continue;
                        var parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                        if (parts.Length > 0)
                        {
                            var candidate = parts[0].Trim().ToLowerInvariant();
                            if (DeduceAlgorithm(candidate) == algo)
                            {
                                if (parts.Length > 1 && !string.IsNullOrWhiteSpace(expectedName))
                                {
                                    var entryFile = Path.GetFileName(parts[1].TrimStart('*'));
                                    if (string.Equals(entryFile, expectedName, StringComparison.OrdinalIgnoreCase))
                                    {
                                        return (candidate, algo);
                                    }
                                }
                                else if (parts.Length == 1)
                                {
                                    return (candidate, algo);
                                }
                            }
                        }
                    }
                }
            }
            catch
            {
                // Try next suffix
            }
        }
        return (null, null);
    }
}
