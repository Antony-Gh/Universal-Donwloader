using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace UniversalDownloader.Core.Media;

/// <summary>
/// Embedded in-window video frame extractor &amp; hardware-audio-synchronized BGRA frame player backed by FFmpeg.
/// Renders thumbnail scrubs and clip video playback directly inside Avalonia without spawning any external window,
/// keeping video frames locked to Windows waveOut speaker output via a shared master clock.
/// </summary>
public sealed class EmbeddedClipPlayer : IDisposable
{
    public const int FrameWidth = 640;
    public const int FrameHeight = 360;
    public const int TargetFps = 24;
    public const int RawFrameBytes = FrameWidth * FrameHeight * 4;
    public const int MaxCachedScrubFrames = 48;
    public static readonly double[] SupportedPlaybackSpeeds = { 0.5, 0.75, 1.0, 1.25, 1.5, 2.0 };

    public static double ClampPlaybackSpeed(double speed)
    {
        if (double.IsNaN(speed) || double.IsInfinity(speed)) return 1.0;
        return Math.Clamp(Math.Round(speed, 2), 0.5, 2.0);
    }

    public static string BuildAtempoFilterChain(double playbackSpeed)
    {
        double remaining = ClampPlaybackSpeed(playbackSpeed);
        if (Math.Abs(remaining - 1.0) <= 0.005) return string.Empty;

        var parts = new List<string>();
        while (remaining > 2.0)
        {
            parts.Add("atempo=2.0");
            remaining /= 2.0;
        }
        while (remaining < 0.5)
        {
            parts.Add("atempo=0.5");
            remaining /= 0.5;
        }
        parts.Add($"atempo={remaining.ToString("0.###", CultureInfo.InvariantCulture)}");
        return string.Join(",", parts);
    }

    private sealed record ScrubCacheEntry(string Key, byte[] FrameBytes);

    private readonly object _procLock = new();
    private readonly object _frameCacheLock = new();
    private readonly Dictionary<string, LinkedListNode<ScrubCacheEntry>> _frameCacheMap = new(StringComparer.Ordinal);
    private readonly LinkedList<ScrubCacheEntry> _frameCacheLru = new();
    private Process? _streamProcess;
    private CancellationTokenSource? _streamCts;
    private IPcmAudioPlayer? _activeAudioPlayer;
    private TcpListener? _audioListener;
    private int _volumePercent = 85;

    public bool IsStreaming
    {
        get
        {
            lock (_procLock)
            {
                return _streamProcess != null && !_streamProcess.HasExited;
            }
        }
    }

    public int VolumePercent
    {
        get
        {
            lock (_procLock)
            {
                return _volumePercent;
            }
        }
    }

    public void SetVolume(int volumePercent)
    {
        int clamped = Math.Clamp(volumePercent, 0, 100);
        IPcmAudioPlayer? audio;
        lock (_procLock)
        {
            _volumePercent = clamped;
            audio = _activeAudioPlayer;
        }
        audio?.SetVolume(clamped);
    }

    /// <summary>
    /// Maps a UI preview quality label (e.g. "Auto (Smooth)", "480p", "720p", "1080p")
    /// to an even-dimensioned display canvas that keeps CPU/pipe throughput smooth and lag-free.
    /// </summary>
    public static (int Width, int Height) ResolveCanvasForQuality(string? qualityPreference)
    {
        if (string.IsNullOrWhiteSpace(qualityPreference) ||
            qualityPreference.StartsWith("Auto", StringComparison.OrdinalIgnoreCase))
        {
            return (640, 360);
        }

        int parsedHeight = 0;
        var digits = new string(qualityPreference.TakeWhile(c => !char.IsDigit(c)).Any()
            ? qualityPreference.SkipWhile(c => !char.IsDigit(c)).TakeWhile(char.IsDigit).ToArray()
            : qualityPreference.TakeWhile(char.IsDigit).ToArray());
        if (int.TryParse(digits, out var h))
        {
            parsedHeight = h;
        }
        else if (qualityPreference.Contains("4K", StringComparison.OrdinalIgnoreCase))
        {
            parsedHeight = 2160;
        }

        return parsedHeight switch
        {
            >= 1080 => (1280, 720),
            >= 720 => (960, 540),
            >= 480 => (854, 480),
            _ => (640, 360),
        };
    }

    private static bool IsM3u8Url(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        return url.Contains(".m3u8", StringComparison.OrdinalIgnoreCase) ||
               url.Contains("hls_playlist", StringComparison.OrdinalIgnoreCase) ||
               url.Contains("manifest.googlevideo.com", StringComparison.OrdinalIgnoreCase);
    }

    private static int GetCodecSpeedRank(string? vcodec)
    {
        if (string.IsNullOrWhiteSpace(vcodec)) return 2;
        if (vcodec.StartsWith("avc", StringComparison.OrdinalIgnoreCase) ||
            vcodec.Contains("h264", StringComparison.OrdinalIgnoreCase)) return 3;
        if (vcodec.StartsWith("vp9", StringComparison.OrdinalIgnoreCase) ||
            vcodec.StartsWith("vp09", StringComparison.OrdinalIgnoreCase)) return 2;
        if (vcodec.StartsWith("av01", StringComparison.OrdinalIgnoreCase)) return 0; // Heavy software decode
        return 1;
    }

    /// <summary>
    /// Selects the optimal video + audio stream URLs for the requested preview quality,
    /// preferring fast progressive muxed formats (for Auto/360p) or unthrottled HLS/H264 streams
    /// at higher heights so switching quality starts in ~1s without hanging.
    /// </summary>
    public static (string? VideoUrl, string? AudioUrl) SelectPreviewStreamsForQuality(
        IReadOnlyList<Models.FormatInfoModel>? playableFormats,
        string? qualityPreference)
    {
        if (playableFormats == null || playableFormats.Count == 0)
        {
            return (null, null);
        }

        var validFormats = playableFormats
            .Where(f => !f.IsImage &&
                        !string.IsNullOrWhiteSpace(f.DirectUrl) &&
                        !string.Equals(f.Extension, "mhtml", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(f.VCodec, "images", StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (validFormats.Count == 0)
        {
            return (null, null);
        }

        Models.FormatInfoModel? chosenVideo;
        if (string.IsNullOrWhiteSpace(qualityPreference) ||
            qualityPreference.StartsWith("Auto", StringComparison.OrdinalIgnoreCase))
        {
            chosenVideo = validFormats
                .Where(f => f.HasVideo && f.HasAudio && !IsM3u8Url(f.DirectUrl))
                .OrderByDescending(f => (f.Height ?? 0) is >= 360 and <= 720 ? 2 : ((f.Height ?? 0) <= 1080 ? 1 : 0))
                .ThenBy(f => Math.Abs((f.Height ?? 480) - 480))
                .FirstOrDefault()
                ?? validFormats
                    .Where(f => f.HasVideo && f.HasAudio)
                    .OrderByDescending(f => !IsM3u8Url(f.DirectUrl) ? 1 : 0)
                    .ThenBy(f => Math.Abs((f.Height ?? 480) - 480))
                    .FirstOrDefault()
                ?? validFormats
                    .Where(f => f.HasVideo)
                    .OrderByDescending(f => IsM3u8Url(f.DirectUrl) ? 2 : 1)
                    .ThenByDescending(f => GetCodecSpeedRank(f.VCodec))
                    .ThenBy(f => Math.Abs((f.Height ?? 480) - 480))
                    .FirstOrDefault();
        }
        else
        {
            int targetHeight = 480;
            var digits = new string(qualityPreference.SkipWhile(c => !char.IsDigit(c)).TakeWhile(char.IsDigit).ToArray());
            if (int.TryParse(digits, out var h)) targetHeight = h;
            else if (qualityPreference.Contains("4K", StringComparison.OrdinalIgnoreCase)) targetHeight = 2160;

            chosenVideo = validFormats
                .Where(f => f.HasVideo)
                .OrderByDescending(f => (f.Height ?? 0) <= targetHeight ? 1 : 0)
                .ThenBy(f => Math.Abs((f.Height ?? 0) - targetHeight))
                // Rank: direct progressive muxed (3) > unthrottled HLS m3u8 (2) > direct separate stream (1)
                .ThenByDescending(f =>
                    (f.HasAudio && !IsM3u8Url(f.DirectUrl)) ? 3 :
                    (IsM3u8Url(f.DirectUrl) ? 2 : 1))
                .ThenByDescending(f => GetCodecSpeedRank(f.VCodec))
                .ThenByDescending(f => f.HasAudio ? 1 : 0)
                .FirstOrDefault();
        }

        var chosenAudio = (chosenVideo != null && chosenVideo.HasAudio)
            ? chosenVideo
            : validFormats
                .Where(f => f.HasAudio && !f.HasVideo)
                .OrderByDescending(f => !IsM3u8Url(f.DirectUrl) ? 2 : 1)
                // Prefer lightweight stereo Opus / AAC preview audio (fast start) over heavy 384kbps+ surround tracks
                .ThenByDescending(f => string.Equals(f.ACodec, "opus", StringComparison.OrdinalIgnoreCase) ? 3 :
                                       (f.ACodec.StartsWith("mp4a", StringComparison.OrdinalIgnoreCase) ? 2 : 0))
                .ThenByDescending(f => (f.Tbr ?? 0) is >= 64 and <= 192 ? 1 : 0)
                .ThenByDescending(f => f.Tbr ?? 0)
                .FirstOrDefault()
                ?? validFormats.FirstOrDefault(f => f.HasAudio);

        return (chosenVideo?.DirectUrl, chosenAudio?.DirectUrl);
    }

    /// <summary>
    /// Computes fast keyframe pre-seek + accurate post-input trim so video and audio start at the exact same timestamp
    /// without decoding an entire remote stream from 00:00.
    /// </summary>
    public static (double PreSeekSeconds, double FineSeekSeconds) ComputeAlignedSeek(double targetSeconds)
    {
        double safeTarget = Math.Max(0.0, targetSeconds);
        if (safeTarget <= 2.5)
        {
            return (0.0, safeTarget);
        }
        double preSeek = safeTarget - 2.5;
        return (preSeek, 2.5);
    }

    /// <summary>
    /// Reads exactly <paramref name="count"/> bytes from <paramref name="stream"/> unless EOF or cancellation occurs.
    /// </summary>
    public static int ReadExact(Stream stream, byte[] buffer, int offset, int count, CancellationToken cancellationToken = default)
    {
        int total = 0;
        while (total < count)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int read = stream.Read(buffer, offset + total, count - total);
            if (read <= 0) break;
            total += read;
        }
        return total;
    }

    /// <summary>
    /// Extracts complete JPEG frames (SOI 0xFF 0xD8 .. EOI 0xFF 0xD9) from an accumulated byte buffer,
    /// leaving any trailing partial frame bytes untouched in <paramref name="buffer"/>.
    /// </summary>
    public static List<byte[]> ExtractCompleteJpegFrames(List<byte> buffer)
    {
        var frames = new List<byte[]>();
        if (buffer.Count < 4) return frames;

        int searchFrom = 0;
        while (searchFrom < buffer.Count - 1)
        {
            int soi = -1;
            for (int i = searchFrom; i < buffer.Count - 1; i++)
            {
                if (buffer[i] == 0xFF && buffer[i + 1] == 0xD8)
                {
                    soi = i;
                    break;
                }
            }
            if (soi < 0)
            {
                buffer.Clear();
                return frames;
            }

            int eoi = -1;
            for (int j = soi + 2; j < buffer.Count - 1; j++)
            {
                if (buffer[j] == 0xFF && buffer[j + 1] == 0xD9)
                {
                    eoi = j + 2;
                    break;
                }
            }
            if (eoi < 0)
            {
                if (soi > 0)
                {
                    buffer.RemoveRange(0, soi);
                }
                return frames;
            }

            var frame = new byte[eoi - soi];
            buffer.CopyTo(soi, frame, 0, frame.Length);
            frames.Add(frame);
            searchFrom = eoi;
        }

        if (searchFrom > 0)
        {
            buffer.RemoveRange(0, searchFrom);
        }
        return frames;
    }

    private static void AddHttpArgsIfNeeded(ProcessStartInfo psi, string sourceUrlOrPath)
    {
        bool isUrl = sourceUrlOrPath.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                     sourceUrlOrPath.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        if (!isUrl) return;

        // Bound network I/O & probing so stalled/throttled HTTP segments never hang FFmpeg indefinitely
        psi.ArgumentList.Add("-rw_timeout");
        psi.ArgumentList.Add("8000000");
        psi.ArgumentList.Add("-probesize");
        psi.ArgumentList.Add("131072");
        psi.ArgumentList.Add("-analyzeduration");
        psi.ArgumentList.Add("1000000");

        if (!IsM3u8Url(sourceUrlOrPath))
        {
            psi.ArgumentList.Add("-reconnect");
            psi.ArgumentList.Add("1");
            psi.ArgumentList.Add("-reconnect_streamed");
            psi.ArgumentList.Add("1");
            psi.ArgumentList.Add("-reconnect_delay_max");
            psi.ArgumentList.Add("3");
        }

        psi.ArgumentList.Add("-user_agent");
        psi.ArgumentList.Add("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/134.0.0.0 Safari/537.36");
    }

    private static ProcessStartInfo CreateFfmpegStartInfo(string ffmpegPath)
    {
        var psi = new ProcessStartInfo
        {
            FileName = ffmpegPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        var curPath = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        psi.EnvironmentVariables["PATH"] = PlatformUtils.SanitizePathForMediaExecutables(curPath);
        return psi;
    }

    /// <summary>
    /// Quantizes a scrub timestamp to 0.5-second buckets paired with its media source URL/path.
    /// </summary>
    public static string BuildScrubCacheKey(string sourceUrlOrPath, double positionSeconds)
    {
        long halfSecBucket = (long)Math.Round(Math.Max(0.0, positionSeconds) * 2.0, MidpointRounding.AwayFromZero);
        return $"{sourceUrlOrPath}@{halfSecBucket}";
    }

    public int CachedFrameCount
    {
        get
        {
            lock (_frameCacheLock)
            {
                return _frameCacheMap.Count;
            }
        }
    }

    public bool TryGetCachedFrame(string sourceUrlOrPath, double positionSeconds, out byte[]? frameBytes)
    {
        frameBytes = null;
        if (string.IsNullOrWhiteSpace(sourceUrlOrPath)) return false;

        var key = BuildScrubCacheKey(sourceUrlOrPath, positionSeconds);
        lock (_frameCacheLock)
        {
            if (_frameCacheMap.TryGetValue(key, out var node))
            {
                _frameCacheLru.Remove(node);
                _frameCacheLru.AddFirst(node);
                frameBytes = node.Value.FrameBytes;
                return true;
            }
        }
        return false;
    }

    public void CacheFrame(string sourceUrlOrPath, double positionSeconds, byte[] frameBytes)
    {
        if (string.IsNullOrWhiteSpace(sourceUrlOrPath) || frameBytes == null || frameBytes.Length < 4) return;

        var key = BuildScrubCacheKey(sourceUrlOrPath, positionSeconds);
        lock (_frameCacheLock)
        {
            if (_frameCacheMap.TryGetValue(key, out var existing))
            {
                existing.Value = new ScrubCacheEntry(key, frameBytes);
                _frameCacheLru.Remove(existing);
                _frameCacheLru.AddFirst(existing);
                return;
            }

            var node = new LinkedListNode<ScrubCacheEntry>(new ScrubCacheEntry(key, frameBytes));
            _frameCacheLru.AddFirst(node);
            _frameCacheMap[key] = node;

            while (_frameCacheMap.Count > MaxCachedScrubFrames && _frameCacheLru.Last is { } oldest)
            {
                _frameCacheMap.Remove(oldest.Value.Key);
                _frameCacheLru.RemoveLast();
            }
        }
    }

    public void ClearFrameCache()
    {
        lock (_frameCacheLock)
        {
            _frameCacheMap.Clear();
            _frameCacheLru.Clear();
        }
    }

    /// <summary>
    /// Capture a single preview JPEG frame at <paramref name="positionSeconds"/> for live slider scrubbing,
    /// returning a bounded LRU cached frame immediately when revisiting a recently scrubbed timestamp bucket.
    /// </summary>
    public async Task<byte[]?> GrabFrameAsync(
        string sourceUrlOrPath,
        double positionSeconds,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(sourceUrlOrPath)) return null;
        if (TryGetCachedFrame(sourceUrlOrPath, positionSeconds, out var cachedBytes) && cachedBytes != null)
        {
            return cachedBytes;
        }

        var ffmpeg = MiniMediaPlayer.FindFfmpeg();
        if (ffmpeg == null) return null;

        var psi = CreateFfmpegStartInfo(ffmpeg);
        psi.ArgumentList.Add("-hide_banner");
        psi.ArgumentList.Add("-loglevel");
        psi.ArgumentList.Add("error");
        psi.ArgumentList.Add("-noaccurate_seek");
        AddHttpArgsIfNeeded(psi, sourceUrlOrPath);
        psi.ArgumentList.Add("-ss");
        psi.ArgumentList.Add(Math.Max(0.0, positionSeconds).ToString("0.###", CultureInfo.InvariantCulture));
        psi.ArgumentList.Add("-i");
        psi.ArgumentList.Add(sourceUrlOrPath);
        psi.ArgumentList.Add("-frames:v");
        psi.ArgumentList.Add("1");
        psi.ArgumentList.Add("-vf");
        psi.ArgumentList.Add($"scale={FrameWidth}:-2:flags=fast_bilinear");
        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add("image2pipe");
        psi.ArgumentList.Add("-vcodec");
        psi.ArgumentList.Add("mjpeg");
        psi.ArgumentList.Add("-q:v");
        psi.ArgumentList.Add("4");
        psi.ArgumentList.Add("pipe:1");

        using var proc = Process.Start(psi);
        if (proc == null) return null;

        // Drain stderr asynchronously so FFmpeg never blocks if any diagnostic line is emitted
        proc.ErrorDataReceived += (_, _) => { };
        proc.BeginErrorReadLine();

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(8));
        var effToken = timeoutCts.Token;

        try
        {
            using var reg = effToken.Register(() =>
            {
                try
                {
                    if (!proc.HasExited) proc.Kill(entireProcessTree: true);
                }
                catch { }
            });

            using var ms = new MemoryStream();
            await proc.StandardOutput.BaseStream.CopyToAsync(ms, effToken).ConfigureAwait(false);
            await proc.WaitForExitAsync(effToken).ConfigureAwait(false);
            var bytes = ms.ToArray();
            if (bytes.Length >= 4 && bytes[0] == 0xFF && bytes[1] == 0xD8)
            {
                CacheFrame(sourceUrlOrPath, positionSeconds, bytes);
                return bytes;
            }
            return null;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Stream hardware-audio-synchronized BGRA video frames and speaker PCM audio from a single FFmpeg pipeline.
    /// Zero separate windows are opened and video frame pacing tracks the live speaker hardware clock directly.
    /// </summary>
    public bool StartSyncedPlayback(
        string videoUrlOrPath,
        string? audioUrlOrPath,
        double startSeconds,
        double? endSeconds,
        Action<byte[], int, int> onRawBgraFrame,
        Action<double>? onPositionChanged = null,
        Action? onCompleted = null,
        int? renderWidth = null,
        int? renderHeight = null,
        double playbackSpeed = 1.0)
    {
        Stop();

        if (string.IsNullOrWhiteSpace(videoUrlOrPath)) return false;
        var ffmpeg = MiniMediaPlayer.FindFfmpeg();
        if (ffmpeg == null) return false;

        double speed = ClampPlaybackSpeed(playbackSpeed);
        bool hasCustomSpeed = Math.Abs(speed - 1.0) > 0.005;

        int canvasW = Math.Max(320, (renderWidth ?? FrameWidth) & ~1);
        int canvasH = Math.Max(180, (renderHeight ?? FrameHeight) & ~1);
        int frameBytes = canvasW * canvasH * 4;

        double safeStart = Math.Max(0.0, startSeconds);
        double? clipDuration = endSeconds.HasValue && endSeconds.Value > safeStart
            ? endSeconds.Value - safeStart
            : null;
        var (preSeek, fineSeek) = ComputeAlignedSeek(safeStart);
        double effectiveOutSeek = hasCustomSpeed ? (fineSeek / speed) : fineSeek;
        double? effectiveOutDuration = clipDuration.HasValue
            ? (hasCustomSpeed ? (clipDuration.Value / speed) : clipDuration.Value)
            : null;

        bool hasSeparateAudio = !string.IsNullOrWhiteSpace(audioUrlOrPath) &&
                                !string.Equals(audioUrlOrPath, videoUrlOrPath, StringComparison.Ordinal);

        IPcmAudioPlayer? audioPlayer = null;
        TcpListener? tcpListener = null;
        int audioPort = 0;

        // 24 x 50ms slots = 1.2s jitter cushion for smooth high-resolution synchronized audio on Windows, Linux, and macOS
        var probePlayer = PcmAudioPlayerFactory.CreatePreferredPlayer(sampleRate: 44100, channels: 2, bitsPerSample: 16, slotCount: 24, slotMs: 50);
        if (probePlayer != null)
        {
            if (probePlayer.TryOpen())
            {
                probePlayer.SetVolume(VolumePercent);
                audioPlayer = probePlayer;
                tcpListener = new TcpListener(IPAddress.Loopback, 0);
                tcpListener.Start(1);
                audioPort = ((IPEndPoint)tcpListener.LocalEndpoint).Port;
            }
            else
            {
                probePlayer.Dispose();
            }
        }

        var psi = CreateFfmpegStartInfo(ffmpeg);
        psi.ArgumentList.Add("-hide_banner");
        psi.ArgumentList.Add("-loglevel");
        psi.ArgumentList.Add("error");
        psi.ArgumentList.Add("-threads");
        psi.ArgumentList.Add("0");

        // Input 0: video stream (fast pre-seek before -i)
        AddHttpArgsIfNeeded(psi, videoUrlOrPath);
        if (preSeek > 0.05)
        {
            psi.ArgumentList.Add("-ss");
            psi.ArgumentList.Add(preSeek.ToString("0.###", CultureInfo.InvariantCulture));
        }
        psi.ArgumentList.Add("-i");
        psi.ArgumentList.Add(videoUrlOrPath);

        // Input 1: optional separate audio stream (identical fast pre-seek before -i)
        if (hasSeparateAudio)
        {
            AddHttpArgsIfNeeded(psi, audioUrlOrPath!);
            if (preSeek > 0.05)
            {
                psi.ArgumentList.Add("-ss");
                psi.ArgumentList.Add(preSeek.ToString("0.###", CultureInfo.InvariantCulture));
            }
            psi.ArgumentList.Add("-i");
            psi.ArgumentList.Add(audioUrlOrPath!);
        }

        // Video output -> stdout (raw canvasW x canvasH BGRA, trimmed accurately at fineSeek so video starts identically to audio)
        psi.ArgumentList.Add("-map");
        psi.ArgumentList.Add("0:v:0");
        if (effectiveOutSeek > 0.02)
        {
            psi.ArgumentList.Add("-ss");
            psi.ArgumentList.Add(effectiveOutSeek.ToString("0.###", CultureInfo.InvariantCulture));
        }
        if (effectiveOutDuration is double vLen && vLen > 0.05)
        {
            psi.ArgumentList.Add("-t");
            psi.ArgumentList.Add(vLen.ToString("0.###", CultureInfo.InvariantCulture));
        }
        string setptsPrefix = hasCustomSpeed
            ? $"setpts=PTS/{speed.ToString("0.###", CultureInfo.InvariantCulture)},"
            : string.Empty;
        psi.ArgumentList.Add("-vf");
        psi.ArgumentList.Add($"{setptsPrefix}fps={TargetFps},scale={canvasW}:{canvasH}:force_original_aspect_ratio=decrease:flags=fast_bilinear,pad={canvasW}:{canvasH}:(ow-iw)/2:(oh-ih)/2:color=#090A0F");
        psi.ArgumentList.Add("-pix_fmt");
        psi.ArgumentList.Add("bgra");
        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add("rawvideo");
        psi.ArgumentList.Add("pipe:1");

        // Synchronized Audio output -> loopback TCP PCM stream (44.1kHz stereo s16le)
        if (audioPort > 0)
        {
            int audioIdx = hasSeparateAudio ? 1 : 0;
            psi.ArgumentList.Add("-map");
            psi.ArgumentList.Add($"{audioIdx}:a:0?");
            if (effectiveOutSeek > 0.02)
            {
                psi.ArgumentList.Add("-ss");
                psi.ArgumentList.Add(effectiveOutSeek.ToString("0.###", CultureInfo.InvariantCulture));
            }
            if (effectiveOutDuration is double aLen && aLen > 0.05)
            {
                psi.ArgumentList.Add("-t");
                psi.ArgumentList.Add(aLen.ToString("0.###", CultureInfo.InvariantCulture));
            }
            if (hasCustomSpeed)
            {
                psi.ArgumentList.Add("-af");
                psi.ArgumentList.Add(BuildAtempoFilterChain(speed));
            }
            psi.ArgumentList.Add("-f");
            psi.ArgumentList.Add("s16le");
            psi.ArgumentList.Add("-ar");
            psi.ArgumentList.Add("44100");
            psi.ArgumentList.Add("-ac");
            psi.ArgumentList.Add("2");
            psi.ArgumentList.Add($"tcp://127.0.0.1:{audioPort}");
        }

        var cts = new CancellationTokenSource();
        Process? proc;
        try
        {
            proc = Process.Start(psi);
        }
        catch
        {
            cts.Dispose();
            tcpListener?.Stop();
            audioPlayer?.Dispose();
            return false;
        }
        if (proc == null)
        {
            cts.Dispose();
            tcpListener?.Stop();
            audioPlayer?.Dispose();
            return false;
        }

        // Continuously drain stderr so FFmpeg never stalls on full pipe buffer
        proc.ErrorDataReceived += (_, _) => { };
        proc.BeginErrorReadLine();

        lock (_procLock)
        {
            _streamCts = cts;
            _streamProcess = proc;
            _activeAudioPlayer = audioPlayer;
            _audioListener = tcpListener;
        }

        var firstVideoDecoded = new ManualResetEventSlim(false);
        var audioReadyOrSkipped = new ManualResetEventSlim(audioPort <= 0);
        var noAudioTrack = false;

        Task? audioTask = null;
        if (tcpListener != null && audioPlayer != null)
        {
            var localListener = tcpListener;
            var localAudio = audioPlayer;
            audioTask = Task.Run(async () =>
            {
                TcpClient? client = null;
                try
                {
                    // Wait for FFmpeg to connect to audio TCP endpoint (or exit if video has no audio track)
                    using var acceptReg = cts.Token.Register(() =>
                    {
                        try { localListener.Stop(); } catch { }
                    });
                    client = await localListener.AcceptTcpClientAsync(cts.Token).ConfigureAwait(false);
                    localListener.Stop();

                    using var netStream = client.GetStream();
                    var pcmBuf = new byte[localAudio.SlotCapacityBytes];
                    int firstRead = ReadExact(netStream, pcmBuf, 0, Math.Min(8820, pcmBuf.Length), cts.Token);
                    if (firstRead <= 0)
                    {
                        noAudioTrack = true;
                        audioReadyOrSkipped.Set();
                        return;
                    }

                    // Signal that audio is buffered and wait briefly for Frame #0 so A/V start together
                    audioReadyOrSkipped.Set();
                    firstVideoDecoded.Wait(TimeSpan.FromMilliseconds(1500), cts.Token);

                    if (!localAudio.EnqueuePcm(pcmBuf, 0, firstRead, cts.Token))
                    {
                        return;
                    }

                    while (!cts.Token.IsCancellationRequested)
                    {
                        int n = netStream.Read(pcmBuf, 0, pcmBuf.Length);
                        if (n <= 0) break;
                        if (!localAudio.EnqueuePcm(pcmBuf, 0, n, cts.Token)) break;
                    }

                    localAudio.Drain(cts.Token);
                }
                catch
                {
                    noAudioTrack = true;
                    audioReadyOrSkipped.Set();
                }
                finally
                {
                    try { client?.Dispose(); } catch { }
                    try { localListener.Stop(); } catch { }
                }
            }, cts.Token);
        }

        _ = Task.Run(async () =>
        {
            const int MaxBufferedFrames = 16;
            var freeSlots = new SemaphoreSlim(MaxBufferedFrames, MaxBufferedFrames);
            var bufferPool = new System.Collections.Concurrent.ConcurrentStack<byte[]>();
            for (int i = 0; i < MaxBufferedFrames; i++)
            {
                bufferPool.Push(new byte[frameBytes]);
            }
            var frameQueue = new System.Collections.Concurrent.ConcurrentQueue<(long Index, byte[] Buffer)>();
            bool readerDone = false;
            var frameArrived = new AutoResetEvent(false);

            var stream = proc.StandardOutput.BaseStream;
            var fallbackStopwatch = new Stopwatch();

            var readerTask = Task.Run(() =>
            {
                long idx = 0;
                try
                {
                    while (!cts.Token.IsCancellationRequested)
                    {
                        freeSlots.Wait(cts.Token);
                        if (!bufferPool.TryPop(out var buf))
                        {
                            buf = new byte[frameBytes];
                        }
                        int read = ReadExact(stream, buf, 0, frameBytes, cts.Token);
                        if (read < frameBytes)
                        {
                            bufferPool.Push(buf);
                            freeSlots.Release();
                            break;
                        }

                        frameQueue.Enqueue((idx, buf));
                        if (idx >= 2)
                        {
                            // Signal ready once 3 frames are pre-buffered (smooth 125ms head start)
                            firstVideoDecoded.Set();
                        }
                        idx++;
                        frameArrived.Set();
                    }
                }
                catch { }
                finally
                {
                    Volatile.Write(ref readerDone, true);
                    firstVideoDecoded.Set();
                    frameArrived.Set();
                }
            }, cts.Token);

            bool startedClock = false;

            try
            {
                while (!cts.Token.IsCancellationRequested)
                {
                    if (!frameQueue.TryDequeue(out var item))
                    {
                        if (Volatile.Read(ref readerDone)) break;
                        frameArrived.WaitOne(25);
                        continue;
                    }

                    if (!startedClock)
                    {
                        // Wait briefly for 3 pre-buffered frames + audio readiness so A/V start smoothly aligned
                        firstVideoDecoded.Wait(TimeSpan.FromMilliseconds(350), cts.Token);
                        audioReadyOrSkipped.Wait(TimeSpan.FromMilliseconds(2000), cts.Token);
                        fallbackStopwatch.Restart();
                        startedClock = true;
                        onRawBgraFrame(item.Buffer, canvasW, canvasH);
                        bufferPool.Push(item.Buffer);
                        freeSlots.Release();
                        double clock0 = (audioPlayer != null && !noAudioTrack && audioPlayer.HasHardwareStarted)
                            ? audioPlayer.GetPlayedSeconds()
                            : 0.0;
                        onPositionChanged?.Invoke(safeStart + (clock0 * speed));
                        continue;
                    }

                    double masterClock = (audioPlayer != null && !noAudioTrack && audioPlayer.HasHardwareStarted)
                        ? audioPlayer.GetPlayedSeconds()
                        : fallbackStopwatch.Elapsed.TotalSeconds;

                    // If video fell >65ms behind audio AND newer decoded frames are already waiting,
                    // drain stale frames immediately to catch right back up without ever freezing.
                    while (!frameQueue.IsEmpty &&
                           ((item.Index / (double)TargetFps) - masterClock) < -0.065 &&
                           frameQueue.TryDequeue(out var newer))
                    {
                        bufferPool.Push(item.Buffer);
                        freeSlots.Release();
                        item = newer;
                    }

                    double pts = item.Index / (double)TargetFps;
                    double lead = pts - masterClock;
                    if (lead > 0.010)
                    {
                        int waitMs = Math.Clamp((int)Math.Round(lead * 1000.0), 1, 150);
                        await Task.Delay(waitMs, cts.Token).ConfigureAwait(false);
                        masterClock = (audioPlayer != null && !noAudioTrack && audioPlayer.HasHardwareStarted)
                            ? audioPlayer.GetPlayedSeconds()
                            : fallbackStopwatch.Elapsed.TotalSeconds;
                    }

                    onRawBgraFrame(item.Buffer, canvasW, canvasH);
                    bufferPool.Push(item.Buffer);
                    freeSlots.Release();
                    onPositionChanged?.Invoke(safeStart + (masterClock * speed));
                }

                await readerTask.ConfigureAwait(false);
                if (audioTask != null)
                {
                    await audioTask.WaitAsync(TimeSpan.FromSeconds(2), cts.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch
            {
            }
            finally
            {
                firstVideoDecoded.Set();
                audioReadyOrSkipped.Set();
                try
                {
                    if (!proc.HasExited) proc.Kill(entireProcessTree: true);
                }
                catch { }
                try { await readerTask.ConfigureAwait(false); } catch { }
                try { frameArrived.Dispose(); } catch { }
                try { freeSlots.Dispose(); } catch { }
                proc.Dispose();

                lock (_procLock)
                {
                    if (ReferenceEquals(_activeAudioPlayer, audioPlayer))
                    {
                        _activeAudioPlayer = null;
                    }
                    if (ReferenceEquals(_audioListener, tcpListener))
                    {
                        _audioListener = null;
                    }
                }
                try { tcpListener?.Stop(); } catch { }
                try { audioPlayer?.Dispose(); } catch { }

                if (!cts.IsCancellationRequested)
                {
                    onCompleted?.Invoke();
                }
            }
        }, cts.Token);

        return true;
    }

    public void Stop()
    {
        CancellationTokenSource? cts;
        Process? proc;
        IPcmAudioPlayer? audio;
        TcpListener? listener;
        lock (_procLock)
        {
            cts = _streamCts;
            proc = _streamProcess;
            audio = _activeAudioPlayer;
            listener = _audioListener;
            _streamCts = null;
            _streamProcess = null;
            _activeAudioPlayer = null;
            _audioListener = null;
        }

        try { cts?.Cancel(); } catch { }
        try { listener?.Stop(); } catch { }
        try { audio?.Dispose(); } catch { }
        if (proc != null)
        {
            try
            {
                if (!proc.HasExited) proc.Kill(entireProcessTree: true);
            }
            catch { }
        }
        try { cts?.Dispose(); } catch { }
    }

    public void Dispose()
    {
        Stop();
        ClearFrameCache();
    }
}
