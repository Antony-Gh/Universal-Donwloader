using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace UniversalDownloader.Core;

/// <summary>
/// AOT/trim-safe P/Invoke bridge to the optional C++17 native acceleration library (<c>ud_native</c>),
/// with bit-identical managed Span fallbacks whenever the shared library is unavailable.
/// </summary>
public static unsafe partial class NativeAccelerator
{
    private const string LibraryName = "ud_native";
    private const uint ExpectedAbiVersion = 1;
    private const ulong FnvOffsetBasis64 = 14695981039346656037UL;
    private const ulong FnvPrime64 = 1099511628211UL;

    private static readonly uint[] ManagedCrcTable = BuildManagedCrcTable();
    private static readonly object InitLock = new();
    private static bool _initialized;
    private static bool _nativeLoaded;
    private static string? _loadedPath;

    static NativeAccelerator()
    {
        NativeLibrary.SetDllImportResolver(typeof(NativeAccelerator).Assembly, ResolveNativeLibrary);
    }

    public static bool IsNativeLoaded
    {
        get
        {
            EnsureInitialized();
            return _nativeLoaded;
        }
    }

    public static string? LoadedLibraryPath
    {
        get
        {
            EnsureInitialized();
            return _loadedPath;
        }
    }

    public static uint AbiVersion => IsNativeLoaded ? ud_native_abi_version() : ExpectedAbiVersion;

    private static void EnsureInitialized()
    {
        if (Volatile.Read(ref _initialized)) return;
        lock (InitLock)
        {
            if (_initialized) return;
            try
            {
                if (TryFindLibraryPath(out var candidate) && NativeLibrary.TryLoad(candidate, out _))
                {
                    uint abi = ud_native_abi_version();
                    if (abi == ExpectedAbiVersion)
                    {
                        _nativeLoaded = true;
                        _loadedPath = candidate;
                    }
                }
                else if (NativeLibrary.TryLoad(LibraryName, typeof(NativeAccelerator).Assembly, DllImportSearchPath.ApplicationDirectory, out _))
                {
                    if (ud_native_abi_version() == ExpectedAbiVersion)
                    {
                        _nativeLoaded = true;
                        _loadedPath = GetPlatformLibraryFileName();
                    }
                }
            }
            catch
            {
                _nativeLoaded = false;
                _loadedPath = null;
            }
            finally
            {
                Volatile.Write(ref _initialized, true);
            }
        }
    }

    private static IntPtr ResolveNativeLibrary(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (!string.Equals(libraryName, LibraryName, StringComparison.Ordinal))
            return IntPtr.Zero;

        if (TryFindLibraryPath(out var candidate) && NativeLibrary.TryLoad(candidate, out var handle))
            return handle;

        if (NativeLibrary.TryLoad(GetPlatformLibraryFileName(), assembly, searchPath, out handle))
            return handle;

        return IntPtr.Zero;
    }

    public static string GetPlatformLibraryFileName()
    {
        if (OperatingSystem.IsWindows()) return "ud_native.dll";
        if (OperatingSystem.IsMacOS()) return "libud_native.dylib";
        return "libud_native.so";
    }

    private static bool TryFindLibraryPath(out string fullPath)
    {
        var fileName = GetPlatformLibraryFileName();
        string[] probeDirs =
        {
            AppContext.BaseDirectory,
            Path.Combine(AppContext.BaseDirectory, "dist"),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "dist")),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "dist")),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Resources")),
            Directory.GetCurrentDirectory(),
            Path.Combine(Directory.GetCurrentDirectory(), "dist"),
        };

        foreach (var dir in probeDirs)
        {
            if (string.IsNullOrWhiteSpace(dir)) continue;
            var candidate = Path.Combine(dir, fileName);
            if (File.Exists(candidate))
            {
                fullPath = candidate;
                return true;
            }
        }

        // Fallback: extract embedded native library bundled inside single-file releases
        try
        {
            var entryAsm = Assembly.GetEntryAssembly();
            using var resStream = entryAsm?.GetManifestResourceStream(fileName);
            if (resStream != null)
            {
                var cacheRoot = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "UniversalDownloader",
                    "native_cache");
                Directory.CreateDirectory(cacheRoot);
                var cachedFile = Path.Combine(cacheRoot, fileName);
                var needsExtract = !File.Exists(cachedFile) || new FileInfo(cachedFile).Length != resStream.Length;
                if (needsExtract)
                {
                    using var fs = File.Create(cachedFile);
                    resStream.CopyTo(fs);
                }
                fullPath = cachedFile;
                return true;
            }
        }
        catch { }

        fullPath = string.Empty;
        return false;
    }

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    private static extern uint ud_native_abi_version();

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int ud_find_jpeg_bounds(
        byte* data,
        nuint len,
        nuint startOffset,
        nuint* outSoi,
        nuint* outEoi);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    private static extern uint ud_crc32(uint seed, byte* data, nuint len);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    private static extern ulong ud_fnv1a64(ulong seed, byte* data, nuint len);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int ud_contains_ascii_ci(
        byte* haystack,
        nuint haystackLen,
        byte* needleLower,
        nuint needleLen);

    [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int ud_fast_file_fingerprint(
        byte* utf8Path,
        ulong sampleBytes,
        ulong* outFileSize,
        ulong* outDigest64);

    /// <summary>
    /// Scans <paramref name="data"/> starting at <paramref name="startOffset"/> for the next complete JPEG frame
    /// bounded by SOI (<c>0xFF 0xD8</c>) .. EOI (<c>0xFF 0xD9</c>).
    /// Returns 1 when complete, 0 when partial (SOI found without EOI), or -1 when no SOI exists.
    /// </summary>
    public static int FindJpegBounds(ReadOnlySpan<byte> data, int startOffset, out int soiIndex, out int eoiExclusive)
    {
        soiIndex = 0;
        eoiExclusive = 0;
        if (data.Length < 4 || startOffset < 0 || startOffset + 1 >= data.Length)
            return -1;

        if (IsNativeLoaded)
        {
            fixed (byte* ptr = data)
            {
                nuint soi = 0;
                nuint eoi = 0;
                int rc = ud_find_jpeg_bounds(ptr, (nuint)data.Length, (nuint)startOffset, &soi, &eoi);
                soiIndex = checked((int)soi);
                eoiExclusive = checked((int)eoi);
                return rc;
            }
        }

        return FindJpegBoundsManaged(data, startOffset, out soiIndex, out eoiExclusive);
    }

    internal static int FindJpegBoundsManaged(ReadOnlySpan<byte> data, int startOffset, out int soiIndex, out int eoiExclusive)
    {
        soiIndex = 0;
        eoiExclusive = 0;
        if (data.Length < 4 || startOffset < 0 || startOffset + 1 >= data.Length)
            return -1;

        int soi = FindTwoByteMarkerManaged(data, startOffset, 0xFF, 0xD8);
        if (soi < 0)
            return -1;

        soiIndex = soi;
        int eoiMarker = FindTwoByteMarkerManaged(data, soi + 2, 0xFF, 0xD9);
        if (eoiMarker < 0)
            return 0;

        eoiExclusive = eoiMarker + 2;
        return 1;
    }

    private static int FindTwoByteMarkerManaged(ReadOnlySpan<byte> data, int start, byte b0, byte b1)
    {
        int pos = start;
        int limit = data.Length - 1;
        while (pos < limit)
        {
            int rel = data.Slice(pos, limit - pos).IndexOf(b0);
            if (rel < 0) return -1;
            int idx = pos + rel;
            if (data[idx + 1] == b1) return idx;
            pos = idx + 1;
        }
        return -1;
    }

    /// <summary>
    /// Computes IEEE 802.3 CRC-32 using C++ Slice-by-8 when available, or managed lookup table fallback.
    /// </summary>
    public static uint ComputeCrc32(ReadOnlySpan<byte> data, uint seed = 0)
    {
        if (data.IsEmpty) return seed;

        if (IsNativeLoaded)
        {
            fixed (byte* ptr = data)
            {
                return ud_crc32(seed, ptr, (nuint)data.Length);
            }
        }

        return ComputeCrc32Managed(data, seed);
    }

    internal static uint ComputeCrc32Managed(ReadOnlySpan<byte> data, uint seed = 0)
    {
        uint crc = ~seed;
        foreach (byte b in data)
        {
            crc = (crc >> 8) ^ ManagedCrcTable[(crc ^ b) & 0xFFU];
        }
        return ~crc;
    }

    /// <summary>
    /// Computes 64-bit FNV-1a digest over <paramref name="data"/>.
    /// </summary>
    public static ulong ComputeFnv1a64(ReadOnlySpan<byte> data, ulong seed = 0)
    {
        ulong startSeed = seed == 0 ? FnvOffsetBasis64 : seed;
        if (data.IsEmpty) return startSeed;

        if (IsNativeLoaded)
        {
            fixed (byte* ptr = data)
            {
                return ud_fnv1a64(seed, ptr, (nuint)data.Length);
            }
        }

        return ComputeFnv1a64Managed(data, startSeed);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong ComputeFnv1a64Managed(ReadOnlySpan<byte> data, ulong hash)
    {
        foreach (byte b in data)
        {
            hash ^= b;
            hash *= FnvPrime64;
        }
        return hash;
    }

    /// <summary>
    /// Zero-allocation case-insensitive ASCII search over raw bytes.
    /// <paramref name="lowercaseAsciiNeedle"/> must be pre-lowercased ASCII.
    /// </summary>
    public static bool ContainsAsciiIgnoreCase(ReadOnlySpan<byte> haystack, ReadOnlySpan<byte> lowercaseAsciiNeedle)
    {
        if (lowercaseAsciiNeedle.IsEmpty) return true;
        if (haystack.Length < lowercaseAsciiNeedle.Length) return false;

        if (IsNativeLoaded)
        {
            fixed (byte* hPtr = haystack)
            fixed (byte* nPtr = lowercaseAsciiNeedle)
            {
                return ud_contains_ascii_ci(hPtr, (nuint)haystack.Length, nPtr, (nuint)lowercaseAsciiNeedle.Length) != 0;
            }
        }

        byte first = lowercaseAsciiNeedle[0];
        int limit = haystack.Length - lowercaseAsciiNeedle.Length + 1;
        for (int i = 0; i < limit; i++)
        {
            if (ToAsciiLower(haystack[i]) != first) continue;
            bool match = true;
            for (int j = 1; j < lowercaseAsciiNeedle.Length; j++)
            {
                if (ToAsciiLower(haystack[i + j]) != lowercaseAsciiNeedle[j])
                {
                    match = false;
                    break;
                }
            }
            if (match) return true;
        }
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static byte ToAsciiLower(byte b) => (b >= (byte)'A' && b <= (byte)'Z') ? (byte)(b + 32) : b;

    /// <summary>
    /// Computes an O(sampleBytes) 64-bit file fingerprint by hashing head, middle, and tail windows + file size.
    /// Handles >4 GB media files safely via native 64-bit I/O or FileStream fallback.
    /// </summary>
    public static bool TryComputeFastFileFingerprint(
        string filePath,
        out long fileSize,
        out ulong digest64,
        int sampleBytes = 65536)
    {
        fileSize = 0;
        digest64 = 0;
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return false;

        ulong clampedWindow = (ulong)Math.Clamp(sampleBytes <= 0 ? 65536 : sampleBytes, 4096, 1024 * 1024);

        if (IsNativeLoaded)
        {
            var utf8 = Encoding.UTF8.GetBytes(filePath + '\0');
            fixed (byte* pathPtr = utf8)
            {
                ulong sz = 0;
                ulong dg = 0;
                if (ud_fast_file_fingerprint(pathPtr, clampedWindow, &sz, &dg) == 0)
                {
                    fileSize = checked((long)sz);
                    digest64 = dg;
                    return true;
                }
            }
        }

        return TryComputeFastFileFingerprintManaged(filePath, (int)clampedWindow, out fileSize, out digest64);
    }

    internal static bool TryComputeFastFileFingerprintManaged(
        string filePath,
        int sampleBytes,
        out long fileSize,
        out ulong digest64)
    {
        fileSize = 0;
        digest64 = 0;
        try
        {
            int window = Math.Clamp(sampleBytes <= 0 ? 65536 : sampleBytes, 4096, 1024 * 1024);
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            fileSize = fs.Length;
            ulong uSize = (ulong)fileSize;

            Span<byte> sizeBytes = stackalloc byte[8];
            for (int b = 0; b < 8; b++)
                sizeBytes[b] = (byte)((uSize >> (b * 8)) & 0xFFUL);

            ulong hash = ComputeFnv1a64Managed(sizeBytes, FnvOffsetBasis64);
            if (fileSize > 0)
            {
                Span<long> offsets = stackalloc long[3];
                int count = 0;
                offsets[count++] = 0;
                if (fileSize > window * 2L)
                    offsets[count++] = (fileSize - window) / 2L;
                if (fileSize > window)
                    offsets[count++] = fileSize - window;

                byte[] buf = new byte[window];
                for (int i = 0; i < count; i++)
                {
                    long off = offsets[i];
                    int toRead = (int)Math.Min(window, fileSize - off);
                    fs.Seek(off, SeekOrigin.Begin);
                    int got = 0;
                    while (got < toRead)
                    {
                        int n = fs.Read(buf, got, toRead - got);
                        if (n <= 0) break;
                        got += n;
                    }
                    hash = ComputeFnv1a64Managed(buf.AsSpan(0, got), hash);
                }
            }

            digest64 = hash;
            return true;
        }
        catch
        {
            fileSize = 0;
            digest64 = 0;
            return false;
        }
    }

    private static uint[] BuildManagedCrcTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int k = 0; k < 8; k++)
                c = (c & 1U) != 0 ? (0xEDB88320U ^ (c >> 1)) : (c >> 1);
            table[i] = c;
        }
        return table;
    }
}
