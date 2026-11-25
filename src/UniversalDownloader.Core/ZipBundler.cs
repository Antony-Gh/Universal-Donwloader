using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace UniversalDownloader.Core;

/// <summary>
/// Fast local packaging of downloaded media files and directories into ZIP archives,
/// and lossless stream-copy compatibility verification.
/// </summary>
public static class ZipBundler
{
    private static readonly HashSet<string> StreamCopyCompatibleVideo = new(StringComparer.OrdinalIgnoreCase)
    {
        "mp4", "mkv", "mov"
    };

    /// <summary>
    /// Checks whether converting between two container extensions can be performed losslessly via stream copy (-c copy).
    /// </summary>
    public static bool CanStreamCopy(string sourceExtension, string targetFormat)
    {
        var src = sourceExtension.TrimStart('.').ToLowerInvariant();
        var tgt = targetFormat.TrimStart('.').ToLowerInvariant();

        if (string.Equals(src, tgt, StringComparison.OrdinalIgnoreCase))
            return true;

        if (tgt == "mkv")
            return true; // Matroska accepts almost all common audio/video streams

        if (StreamCopyCompatibleVideo.Contains(src) && StreamCopyCompatibleVideo.Contains(tgt))
            return true;

        if ((src == "m4a" && tgt == "aac") || (src == "aac" && tgt == "m4a"))
            return true;

        return false;
    }

    /// <summary>
    /// Packs a list of files into a compressed ZIP archive.
    /// </summary>
    public static string PackFilesToZip(IEnumerable<string> filePaths, string zipOutputPath)
    {
        var outDir = Path.GetDirectoryName(Path.GetFullPath(zipOutputPath));
        if (!string.IsNullOrEmpty(outDir) && !Directory.Exists(outDir))
        {
            Directory.CreateDirectory(outDir);
        }

        using var zipStream = new FileStream(zipOutputPath, FileMode.Create, FileAccess.Write, FileShare.None);
        using var archive = new ZipArchive(zipStream, ZipArchiveMode.Create, leaveOpen: false);

        foreach (var file in filePaths)
        {
            if (File.Exists(file))
            {
                var entryName = Path.GetFileName(file);
                archive.CreateEntryFromFile(file, entryName, CompressionLevel.Optimal);
            }
        }

        return Path.GetFullPath(zipOutputPath);
    }

    /// <summary>
    /// Packs an entire directory or single file into a compressed ZIP archive.
    /// </summary>
    public static string PackToZip(string sourcePath, string zipOutputPath)
    {
        var fullSource = Path.GetFullPath(sourcePath);
        var outDir = Path.GetDirectoryName(Path.GetFullPath(zipOutputPath));
        if (!string.IsNullOrEmpty(outDir) && !Directory.Exists(outDir))
        {
            Directory.CreateDirectory(outDir);
        }

        if (File.Exists(fullSource))
        {
            return PackFilesToZip(new[] { fullSource }, zipOutputPath);
        }

        if (Directory.Exists(fullSource))
        {
            if (File.Exists(zipOutputPath))
            {
                File.Delete(zipOutputPath);
            }
            ZipFile.CreateFromDirectory(fullSource, zipOutputPath, CompressionLevel.Optimal, includeBaseDirectory: false);
            return Path.GetFullPath(zipOutputPath);
        }

        throw new FileNotFoundException($"Source path does not exist: {sourcePath}");
    }
}
