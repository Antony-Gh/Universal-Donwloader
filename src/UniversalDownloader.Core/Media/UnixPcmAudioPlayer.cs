using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;

namespace UniversalDownloader.Core.Media;

/// <summary>
/// Cross-platform Linux &amp; macOS raw PCM audio player backing <see cref="EmbeddedClipPlayer"/>.
/// Streams signed 16-bit little-endian PCM directly to PipeWire (<c>pw-cat</c>), PulseAudio (<c>paplay</c>),
/// ALSA (<c>aplay</c>), or bundled/system <c>ffplay</c> over stdin with instant software PCM volume scaling
/// and a real-time synchronized playback clock.
/// </summary>
public sealed class UnixPcmAudioPlayer : IPcmAudioPlayer
{
    public enum BackendKind
    {
        None = 0,
        PwCat,
        Paplay,
        Aplay,
        Ffplay,
    }

    private readonly int _sampleRate;
    private readonly int _channels;
    private readonly int _bitsPerSample;
    private readonly int _bytesPerSample;
    private readonly int _slotBytes;
    private readonly object _lock = new();
    private readonly Stopwatch _playbackClock = new();

    private Process? _sinkProcess;
    private Stream? _sinkStdin;
    private byte[] _scaledBuffer;
    private BackendKind _backendKind = BackendKind.None;
    private volatile bool _disposed;
    private volatile bool _hasHardwareStarted;
    private long _totalBytesSubmitted;
    private int _volumePercent = 85;

    public bool IsOpen
    {
        get
        {
            lock (_lock)
            {
                return !_disposed && _sinkProcess != null && !_sinkProcess.HasExited && _sinkStdin != null;
            }
        }
    }

    public bool HasHardwareStarted => _hasHardwareStarted;
    public int SlotCapacityBytes => _slotBytes;
    public BackendKind ActiveBackend
    {
        get
        {
            lock (_lock)
            {
                return _backendKind;
            }
        }
    }

    public UnixPcmAudioPlayer(int sampleRate = 44100, int channels = 2, int bitsPerSample = 16, int slotMs = 50)
    {
        _sampleRate = Math.Max(8000, sampleRate);
        _channels = Math.Clamp(channels, 1, 8);
        _bitsPerSample = bitsPerSample == 16 ? 16 : 16;
        _bytesPerSample = (_channels * _bitsPerSample) / 8;
        _slotBytes = Math.Max(2048, ((_sampleRate * Math.Max(20, slotMs)) / 1000) * _bytesPerSample);
        _scaledBuffer = new byte[_slotBytes];
    }

    public static string? FindExecutableOnPath(string binaryName)
    {
        if (string.IsNullOrWhiteSpace(binaryName)) return null;
        if (string.Equals(binaryName, "ffplay", StringComparison.OrdinalIgnoreCase))
        {
            return MiniMediaPlayer.FindFfplay();
        }

        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        var cleanPath = PlatformUtils.SanitizePathForMediaExecutables(pathEnv);
        foreach (var dir in cleanPath.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(dir.Trim(), binaryName);
                if (File.Exists(candidate) && PlatformUtils.IsBinaryRunnable(candidate))
                {
                    return candidate;
                }
            }
            catch { }
        }

        return null;
    }

    public static (BackendKind Kind, string ExecutablePath) DiscoverBackend()
    {
        if (OperatingSystem.IsLinux())
        {
            foreach (var (kind, bin) in new[]
            {
                (BackendKind.PwCat, "pw-cat"),
                (BackendKind.Paplay, "paplay"),
                (BackendKind.Aplay, "aplay"),
                (BackendKind.Ffplay, "ffplay"),
            })
            {
                var resolved = FindExecutableOnPath(bin);
                if (!string.IsNullOrWhiteSpace(resolved))
                {
                    return (kind, resolved);
                }
            }
        }
        else if (OperatingSystem.IsMacOS())
        {
            var ffplay = FindExecutableOnPath("ffplay");
            if (!string.IsNullOrWhiteSpace(ffplay))
            {
                return (BackendKind.Ffplay, ffplay);
            }
        }

        return (BackendKind.None, string.Empty);
    }

    public static IReadOnlyList<string> BuildBackendInvocationArgs(BackendKind kind, int sampleRate, int channels)
    {
        string rateStr = sampleRate.ToString(CultureInfo.InvariantCulture);
        string chanStr = channels.ToString(CultureInfo.InvariantCulture);

        return kind switch
        {
            BackendKind.PwCat => new[]
            {
                "--playback", "--raw",
                "--rate", rateStr,
                "--channels", chanStr,
                "--format", "s16",
                "-",
            },
            BackendKind.Paplay => new[]
            {
                "--raw",
                $"--rate={rateStr}",
                $"--channels={chanStr}",
                "--format=s16le",
                "--latency-msec=60",
            },
            BackendKind.Aplay => new[]
            {
                "-q", "-t", "raw",
                "-f", "S16_LE",
                "-r", rateStr,
                "-c", chanStr,
                "-",
            },
            BackendKind.Ffplay => new[]
            {
                "-hide_banner", "-loglevel", "error",
                "-nodisp", "-autoexit",
                "-f", "s16le",
                "-ar", rateStr,
                "-ac", chanStr,
                "-i", "pipe:0",
            },
            _ => Array.Empty<string>(),
        };
    }

    /// <summary>
    /// Applies real-time volume scaling (0-100%) to signed 16-bit little-endian PCM samples cleanly with saturation clamping.
    /// </summary>
    public static void ScalePcm16LeSamples(byte[] src, int srcOffset, byte[] dst, int dstOffset, int byteCount, int volumePercent)
    {
        int clampedVol = Math.Clamp(volumePercent, 0, 100);
        if (byteCount <= 0) return;

        if (clampedVol >= 100)
        {
            Buffer.BlockCopy(src, srcOffset, dst, dstOffset, byteCount);
            return;
        }
        if (clampedVol == 0)
        {
            Array.Clear(dst, dstOffset, byteCount);
            return;
        }

        // Quadratic perceptual gain curve matches human hearing better than linear scaling
        double gain = (clampedVol / 100.0);
        double perceptual = gain * gain;
        int pairs = byteCount / 2;
        for (int i = 0; i < pairs; i++)
        {
            int si = srcOffset + (i * 2);
            int di = dstOffset + (i * 2);
            short sample = (short)(src[si] | (src[si + 1] << 8));
            int scaled = (int)Math.Round(sample * perceptual);
            short clamped = (short)Math.Clamp(scaled, short.MinValue, short.MaxValue);
            dst[di] = (byte)(clamped & 0xFF);
            dst[di + 1] = (byte)((clamped >> 8) & 0xFF);
        }

        if ((byteCount & 1) != 0)
        {
            dst[dstOffset + byteCount - 1] = 0;
        }
    }

    public bool TryOpen()
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS()) return false;

        lock (_lock)
        {
            if (_disposed) return false;
            if (_sinkProcess != null && !_sinkProcess.HasExited && _sinkStdin != null) return true;

            var (kind, execPath) = DiscoverBackend();
            if (kind == BackendKind.None || string.IsNullOrWhiteSpace(execPath))
            {
                return false;
            }

            var psi = new ProcessStartInfo
            {
                FileName = execPath,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
            };
            var curPath = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            psi.EnvironmentVariables["PATH"] = PlatformUtils.SanitizePathForMediaExecutables(curPath);

            foreach (var arg in BuildBackendInvocationArgs(kind, _sampleRate, _channels))
            {
                psi.ArgumentList.Add(arg);
            }

            try
            {
                var proc = Process.Start(psi);
                if (proc == null) return false;

                proc.OutputDataReceived += (_, _) => { };
                proc.ErrorDataReceived += (_, _) => { };
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();

                _sinkProcess = proc;
                _sinkStdin = proc.StandardInput.BaseStream;
                _backendKind = kind;
                return true;
            }
            catch
            {
                return false;
            }
        }
    }

    public void SetVolume(int volumePercent)
    {
        lock (_lock)
        {
            _volumePercent = Math.Clamp(volumePercent, 0, 100);
        }
    }

    public bool EnqueuePcm(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        if (count <= 0 || buffer == null) return true;

        int cursor = offset;
        int remaining = count;
        int bytesPerSec = _sampleRate * _bytesPerSample;

        while (remaining > 0 && !cancellationToken.IsCancellationRequested)
        {
            int chunkLen = Math.Min(remaining, _slotBytes);
            Stream? stdin;
            Process? proc;
            int vol;

            lock (_lock)
            {
                if (_disposed || _sinkStdin == null || _sinkProcess == null || _sinkProcess.HasExited)
                {
                    return false;
                }
                stdin = _sinkStdin;
                proc = _sinkProcess;
                vol = _volumePercent;
                if (_scaledBuffer.Length < chunkLen)
                {
                    _scaledBuffer = new byte[chunkLen];
                }
            }

            // Pace OS pipe writes when submitted PCM exceeds 450ms ahead of real time so clock tracks hardware output accurately
            double submittedSoFar = Interlocked.Read(ref _totalBytesSubmitted) / (double)bytesPerSec;
            double ahead = submittedSoFar - _playbackClock.Elapsed.TotalSeconds;
            if (_hasHardwareStarted && ahead > 0.45)
            {
                int paceMs = Math.Clamp((int)Math.Round((ahead - 0.35) * 1000.0), 5, 150);
                if (cancellationToken.WaitHandle.WaitOne(paceMs)) return false;
            }

            try
            {
                ScalePcm16LeSamples(buffer, cursor, _scaledBuffer, 0, chunkLen, vol);
                stdin.Write(_scaledBuffer, 0, chunkLen);
                stdin.Flush();

                long totalAfter = Interlocked.Add(ref _totalBytesSubmitted, chunkLen);
                if (!_hasHardwareStarted && totalAfter >= Math.Min(_slotBytes, 4410))
                {
                    _playbackClock.Start();
                    _hasHardwareStarted = true;
                }
                if (proc.HasExited) return false;
            }
            catch
            {
                return false;
            }

            cursor += chunkLen;
            remaining -= chunkLen;
        }

        return !cancellationToken.IsCancellationRequested;
    }

    public void Drain(CancellationToken cancellationToken)
    {
        long submitted = Interlocked.Read(ref _totalBytesSubmitted);
        if (submitted <= 0) return;

        Stream? stdin;
        lock (_lock)
        {
            stdin = _sinkStdin;
            _sinkStdin = null;
        }
        try { stdin?.Close(); } catch { }

        double totalAudioDur = submitted / (double)(_sampleRate * _bytesPerSample);
        var deadline = Environment.TickCount64 + 1500;
        while (!cancellationToken.IsCancellationRequested && Environment.TickCount64 < deadline)
        {
            if (GetPlayedSeconds() >= totalAudioDur - 0.04) break;
            Thread.Sleep(25);
        }
    }

    public double GetPlayedSeconds()
    {
        if (_disposed || !_hasHardwareStarted) return 0.0;
        double submittedDur = Interlocked.Read(ref _totalBytesSubmitted) / (double)(_sampleRate * _bytesPerSample);
        return Math.Min(submittedDur, _playbackClock.Elapsed.TotalSeconds);
    }

    public void Dispose()
    {
        _disposed = true;
        _hasHardwareStarted = false;
        _playbackClock.Stop();

        Process? proc;
        Stream? stdin;
        lock (_lock)
        {
            proc = _sinkProcess;
            stdin = _sinkStdin;
            _sinkProcess = null;
            _sinkStdin = null;
            _backendKind = BackendKind.None;
        }

        try { stdin?.Dispose(); } catch { }
        if (proc != null)
        {
            try
            {
                if (!proc.HasExited) proc.Kill(entireProcessTree: true);
            }
            catch { }
            try { proc.Dispose(); } catch { }
        }
    }
}
