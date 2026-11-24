using System.IO.Compression;
using System.Net.Http.Headers;
using System.Text;

namespace UniversalDownloader.Core;

public class RemoteZipEntry
{
    public string Path { get; set; } = string.Empty;
    public string Name => System.IO.Path.GetFileName(Path.TrimEnd('/', '\\'));
    public long UncompressedSize { get; set; }
    public long CompressedSize { get; set; }
    public ushort CompressionMethod { get; set; } // 0 = Stored, 8 = Deflated
    public uint Crc32 { get; set; }
    public long LocalHeaderOffset { get; set; }
    public bool IsDirectory => Path.EndsWith('/') || Path.EndsWith('\\');
    public bool IsEncrypted { get; set; }

    public string SizeFormatted => PlatformUtils.FormatBytes(UncompressedSize);
}

/// <summary>
/// Reads a remote ZIP archive's table of contents via HTTP Range requests without downloading the archive,
/// and allows partial extraction of single files.
/// </summary>
public static class RemoteZipReader
{
    private static readonly HttpClient _http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };

    private const uint SigLocalHeader = 0x04034B50;
    private const uint SigCentralDirectory = 0x02014B50;
    private const uint SigEndOfCentralDirectory = 0x06054B50;
    private const uint SigZip64Locator = 0x07064B50;
    private const uint SigZip64End = 0x06064B50;

    /// <summary>
    /// Reads the Central Directory from the tail of a remote ZIP file via HTTP Range requests.
    /// </summary>
    public static async Task<List<RemoteZipEntry>> FetchDirectoryAsync(string url, CancellationToken ct = default)
    {
        // 1. Send HEAD request to verify Range support and get Content-Length
        using var headReq = new HttpRequestMessage(HttpMethod.Head, url);
        headReq.Headers.TryAddWithoutValidation("User-Agent", "UniversalDownloader/2.0");
        using var headResp = await _http.SendAsync(headReq, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);

        long contentLength = headResp.Content.Headers.ContentLength ?? 0;
        if (contentLength <= 22)
        {
            throw new InvalidOperationException("Remote file is too small to be a valid ZIP archive or size is unknown.");
        }

        // 2. Fetch the last 64 KB (or full file if smaller) to locate the End of Central Directory (EOCD)
        long fetchLen = Math.Min(65536, contentLength);
        long tailStart = contentLength - fetchLen;

        byte[] tail = await FetchRangeBytesAsync(url, tailStart, fetchLen, ct).ConfigureAwait(false);

        // 3. Locate EOCD signature in tail
        int eocdPos = -1;
        for (int i = tail.Length - 22; i >= 0; i--)
        {
            if (BitConverter.ToUInt32(tail, i) == SigEndOfCentralDirectory)
            {
                eocdPos = i;
                break;
            }
        }

        if (eocdPos < 0)
        {
            throw new InvalidDataException("Could not find End of Central Directory record in remote ZIP file.");
        }

        long cdOffset;
        long cdLength;
        long totalEntries;

        // Check if ZIP64 locator is present before EOCD
        if (eocdPos >= 20 && BitConverter.ToUInt32(tail, eocdPos - 20) == SigZip64Locator)
        {
            int locPos = eocdPos - 20;
            long zip64EndOffset = BitConverter.ToInt64(tail, locPos + 8);
            byte[] zip64Bytes = await FetchRangeBytesAsync(url, zip64EndOffset, 56, ct).ConfigureAwait(false);
            if (BitConverter.ToUInt32(zip64Bytes, 0) != SigZip64End)
            {
                throw new InvalidDataException("Corrupted ZIP64 end record.");
            }

            totalEntries = BitConverter.ToInt64(zip64Bytes, 32);
            cdLength = BitConverter.ToInt64(zip64Bytes, 40);
            cdOffset = BitConverter.ToInt64(zip64Bytes, 48);
        }
        else
        {
            totalEntries = BitConverter.ToUInt16(tail, eocdPos + 10);
            cdLength = BitConverter.ToUInt32(tail, eocdPos + 12);
            cdOffset = BitConverter.ToUInt32(tail, eocdPos + 16);
        }

        if (cdLength <= 0 || totalEntries <= 0)
        {
            return new List<RemoteZipEntry>();
        }

        // 4. Fetch the full Central Directory
        byte[] cdBytes;
        if (cdOffset >= tailStart && (cdOffset + cdLength) <= (tailStart + tail.Length))
        {
            // Already inside fetched tail buffer!
            int localOffset = (int)(cdOffset - tailStart);
            cdBytes = new byte[cdLength];
            Array.Copy(tail, localOffset, cdBytes, 0, (int)cdLength);
        }
        else
        {
            cdBytes = await FetchRangeBytesAsync(url, cdOffset, cdLength, ct).ConfigureAwait(false);
        }

        // 5. Parse Central Directory headers
        var entries = new List<RemoteZipEntry>();
        int ptr = 0;
        while (ptr + 46 <= cdBytes.Length)
        {
            if (BitConverter.ToUInt32(cdBytes, ptr) != SigCentralDirectory)
            {
                break;
            }

            ushort flags = BitConverter.ToUInt16(cdBytes, ptr + 8);
            ushort method = BitConverter.ToUInt16(cdBytes, ptr + 10);
            uint crc32 = BitConverter.ToUInt32(cdBytes, ptr + 16);
            long compressedSize = BitConverter.ToUInt32(cdBytes, ptr + 20);
            long uncompressedSize = BitConverter.ToUInt32(cdBytes, ptr + 24);
            ushort nameLen = BitConverter.ToUInt16(cdBytes, ptr + 28);
            ushort extraLen = BitConverter.ToUInt16(cdBytes, ptr + 30);
            ushort commentLen = BitConverter.ToUInt16(cdBytes, ptr + 32);
            long localHeaderOffset = BitConverter.ToUInt32(cdBytes, ptr + 42);

            string name = Encoding.UTF8.GetString(cdBytes, ptr + 46, nameLen);

            // Read ZIP64 extra field if sizes or offset were 0xFFFFFFFF
            int extraPtr = ptr + 46 + nameLen;
            int extraEnd = extraPtr + extraLen;
            while (extraPtr + 4 <= extraEnd)
            {
                ushort tag = BitConverter.ToUInt16(cdBytes, extraPtr);
                ushort tagLen = BitConverter.ToUInt16(cdBytes, extraPtr + 2);
                if (tag == 0x0001) // ZIP64 Extended Information
                {
                    int z64Ptr = extraPtr + 4;
                    if (uncompressedSize == 0xFFFFFFFF && z64Ptr + 8 <= extraEnd)
                    {
                        uncompressedSize = BitConverter.ToInt64(cdBytes, z64Ptr);
                        z64Ptr += 8;
                    }
                    if (compressedSize == 0xFFFFFFFF && z64Ptr + 8 <= extraEnd)
                    {
                        compressedSize = BitConverter.ToInt64(cdBytes, z64Ptr);
                        z64Ptr += 8;
                    }
                    if (localHeaderOffset == 0xFFFFFFFF && z64Ptr + 8 <= extraEnd)
                    {
                        localHeaderOffset = BitConverter.ToInt64(cdBytes, z64Ptr);
                    }
                    break;
                }
                extraPtr += 4 + tagLen;
            }

            entries.Add(new RemoteZipEntry
            {
                Path = name,
                UncompressedSize = uncompressedSize,
                CompressedSize = compressedSize,
                CompressionMethod = method,
                Crc32 = crc32,
                LocalHeaderOffset = localHeaderOffset,
                IsEncrypted = (flags & 1) != 0,
            });

            ptr += 46 + nameLen + extraLen + commentLen;
        }

        return entries;
    }

    /// <summary>
    /// Extracts an individual file from a remote ZIP archive directly into a local stream without downloading the entire ZIP.
    /// </summary>
    public static async Task ExtractFileAsync(string url, RemoteZipEntry entry, Stream destinationStream, CancellationToken ct = default)
    {
        if (entry.IsDirectory) return;
        if (entry.IsEncrypted)
        {
            throw new NotSupportedException($"Encrypted ZIP files are not supported: {entry.Name}");
        }

        // 1. Read Local File Header (30 bytes)
        byte[] localHeader = await FetchRangeBytesAsync(url, entry.LocalHeaderOffset, 30, ct).ConfigureAwait(false);
        if (BitConverter.ToUInt32(localHeader, 0) != SigLocalHeader)
        {
            throw new InvalidDataException("Invalid local file header in remote ZIP.");
        }

        ushort nameLen = BitConverter.ToUInt16(localHeader, 26);
        ushort extraLen = BitConverter.ToUInt16(localHeader, 28);
        long dataOffset = entry.LocalHeaderOffset + 30 + nameLen + extraLen;

        // 2. Fetch compressed stream data
        byte[] compressedData = await FetchRangeBytesAsync(url, dataOffset, entry.CompressedSize, ct).ConfigureAwait(false);

        // 3. Decompress / Store
        if (entry.CompressionMethod == 0) // Stored (no compression)
        {
            await destinationStream.WriteAsync(compressedData, 0, compressedData.Length, ct).ConfigureAwait(false);
        }
        else if (entry.CompressionMethod == 8) // Deflated
        {
            using var ms = new MemoryStream(compressedData);
            using var deflate = new DeflateStream(ms, CompressionMode.Decompress);
            await deflate.CopyToAsync(destinationStream, ct).ConfigureAwait(false);
        }
        else
        {
            throw new NotSupportedException($"Unsupported ZIP compression method: {entry.CompressionMethod}");
        }
    }

    private static async Task<byte[]> FetchRangeBytesAsync(string url, long start, long length, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Range = new RangeHeaderValue(start, start + length - 1);
        req.Headers.TryAddWithoutValidation("User-Agent", "UniversalDownloader/2.0");

        using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();

        return await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
    }
}
