using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace UniversalDownloader.Core.Media;

/// <summary>
/// Embedded in-window video frame extractor &amp; MJPEG stream decoder backed by FFmpeg.
/// Renders thumbnail scrubs and clip video playback directly inside an Avalonia Image control
/// without spawning any external player window.
/// </summary>
public sealed class EmbeddedClipPlayer : IDisposable
{
    private readonly object _procLock = new();
    private Process? _streamProcess;
    private CancellationTokenSource? _streamCts;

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

        psi.ArgumentList.Add("-reconnect");
        psi.ArgumentList.Add("1");
        psi.ArgumentList.Add("-reconnect_streamed");
        psi.ArgumentList.Add("1");
        psi.ArgumentList.Add("-reconnect_delay_max");
        psi.ArgumentList.Add("3");
        psi.ArgumentList.Add("-user_agent");
        psi.ArgumentList.Add("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0.0.0 Safari/537.36");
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
    /// Capture a single preview JPEG frame at <paramref name="positionSeconds"/> for live slider scrubbing.
    /// </summary>
    public async Task<byte[]?> GrabFrameAsync(
        string sourceUrlOrPath,
        double positionSeconds,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(sourceUrlOrPath)) return null;
        var ffmpeg = MiniMediaPlayer.FindFfmpeg();
        if (ffmpeg == null) return null;

        var psi = CreateFfmpegStartInfo(ffmpeg);
        psi.ArgumentList.Add("-hide_banner");
        psi.ArgumentList.Add("-loglevel");
        psi.ArgumentList.Add("error");
        AddHttpArgsIfNeeded(psi, sourceUrlOrPath);
        psi.ArgumentList.Add("-ss");
        psi.ArgumentList.Add(Math.Max(0.0, positionSeconds).ToString("0.###", CultureInfo.InvariantCulture));
        psi.ArgumentList.Add("-i");
        psi.ArgumentList.Add(sourceUrlOrPath);
        psi.ArgumentList.Add("-frames:v");
        psi.ArgumentList.Add("1");
        psi.ArgumentList.Add("-vf");
        psi.ArgumentList.Add("scale=720:-2");
        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add("image2pipe");
        psi.ArgumentList.Add("-vcodec");
        psi.ArgumentList.Add("mjpeg");
        psi.ArgumentList.Add("-q:v");
        psi.ArgumentList.Add("4");
        psi.ArgumentList.Add("pipe:1");

        using var proc = Process.Start(psi);
        if (proc == null) return null;

        try
        {
            using var reg = cancellationToken.Register(() =>
            {
                try
                {
                    if (!proc.HasExited) proc.Kill(entireProcessTree: true);
                }
                catch { }
            });

            using var ms = new MemoryStream();
            await proc.StandardOutput.BaseStream.CopyToAsync(ms, cancellationToken).ConfigureAwait(false);
            await proc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            var bytes = ms.ToArray();
            return bytes.Length >= 4 && bytes[0] == 0xFF && bytes[1] == 0xD8 ? bytes : null;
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
    /// Stream real-time video frames inside the embedded player from <paramref name="startSeconds"/> to <paramref name="endSeconds"/>.
    /// </summary>
    public bool StartFrameStream(
        string sourceUrlOrPath,
        double startSeconds,
        double? endSeconds,
        Action<byte[]> onFrame,
        Action<double>? onPositionChanged = null,
        Action? onCompleted = null)
    {
        Stop();

        if (string.IsNullOrWhiteSpace(sourceUrlOrPath)) return false;
        var ffmpeg = MiniMediaPlayer.FindFfmpeg();
        if (ffmpeg == null) return false;

        double safeStart = Math.Max(0.0, startSeconds);
        double? clipDuration = endSeconds.HasValue && endSeconds.Value > safeStart
            ? endSeconds.Value - safeStart
            : null;

        var psi = CreateFfmpegStartInfo(ffmpeg);
        psi.ArgumentList.Add("-hide_banner");
        psi.ArgumentList.Add("-loglevel");
        psi.ArgumentList.Add("error");
        AddHttpArgsIfNeeded(psi, sourceUrlOrPath);
        psi.ArgumentList.Add("-ss");
        psi.ArgumentList.Add(safeStart.ToString("0.###", CultureInfo.InvariantCulture));
        psi.ArgumentList.Add("-re");
        if (clipDuration is double len && len > 0.1)
        {
            psi.ArgumentList.Add("-t");
            psi.ArgumentList.Add(len.ToString("0.###", CultureInfo.InvariantCulture));
        }
        psi.ArgumentList.Add("-i");
        psi.ArgumentList.Add(sourceUrlOrPath);
        psi.ArgumentList.Add("-an");
        psi.ArgumentList.Add("-vf");
        psi.ArgumentList.Add("fps=16,scale=720:-2");
        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add("image2pipe");
        psi.ArgumentList.Add("-vcodec");
        psi.ArgumentList.Add("mjpeg");
        psi.ArgumentList.Add("-q:v");
        psi.ArgumentList.Add("5");
        psi.ArgumentList.Add("pipe:1");

        var cts = new CancellationTokenSource();
        Process? proc;
        try
        {
            proc = Process.Start(psi);
        }
        catch
        {
            cts.Dispose();
            return false;
        }
        if (proc == null)
        {
            cts.Dispose();
            return false;
        }

        lock (_procLock)
        {
            _streamCts = cts;
            _streamProcess = proc;
        }

        _ = Task.Run(async () =>
        {
            var accumulator = new List<byte>(65536);
            var readBuf = new byte[16384];
            var stream = proc.StandardOutput.BaseStream;
            var sw = Stopwatch.StartNew();

            try
            {
                while (!cts.IsCancellationRequested)
                {
                    int read = await stream.ReadAsync(readBuf, 0, readBuf.Length, cts.Token).ConfigureAwait(false);
                    if (read <= 0) break;

                    for (int i = 0; i < read; i++)
                    {
                        accumulator.Add(readBuf[i]);
                    }

                    var frames = ExtractCompleteJpegFrames(accumulator);
                    if (frames.Count > 0)
                    {
                        onFrame(frames[^1]);
                        onPositionChanged?.Invoke(safeStart + sw.Elapsed.TotalSeconds);
                    }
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
                try
                {
                    if (!proc.HasExited) proc.Kill(entireProcessTree: true);
                }
                catch { }
                proc.Dispose();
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
        lock (_procLock)
        {
            cts = _streamCts;
            proc = _streamProcess;
            _streamCts = null;
            _streamProcess = null;
        }

        try { cts?.Cancel(); } catch { }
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
    }
}
