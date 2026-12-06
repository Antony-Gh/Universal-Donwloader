using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace UniversalDownloader.Core.Media;

/// <summary>
/// Lightweight in-app media player for audio and video files and streams.
/// Uses native OS multimedia subsystems on Windows (MCI / winmm) for local files,
/// with seamless automatic fallback to bundled/system ffplay for WebM/MKV/Opus and direct streams.
/// </summary>
public sealed class MiniMediaPlayer : IDisposable
{
    [DllImport("winmm.dll", EntryPoint = "mciSendStringA", CharSet = CharSet.Ansi)]
    private static extern int MciSendString(string command, StringBuilder? returnString, int returnLength, IntPtr hwndCallback);

    private const string Alias = "UmdMiniPlayer";
    private readonly bool _isWindows;
    private bool _isLoaded;
    private bool _isPlaying;
    private bool _isProcessPlayback;
    private bool _isVideoStream;
    private Process? _playerProcess;
    private Stopwatch? _processStopwatch;
    private double _processElapsedOffsetSeconds;
    private double? _processEndLimitSeconds;
    private double _durationSeconds;
    private string? _currentFilePath;
    private int _currentVolume = 85;

    public bool IsPlaying => CheckStillPlaying();
    public bool IsLoaded => _isLoaded;
    public bool IsProcessPlayback => _isProcessPlayback;
    public double DurationSeconds => _durationSeconds;
    public string? CurrentFilePath => _currentFilePath;

    public MiniMediaPlayer()
    {
        _isWindows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
    }

    private bool CheckStillPlaying()
    {
        if (_isProcessPlayback && _isPlaying && (_playerProcess == null || _playerProcess.HasExited))
        {
            _isPlaying = false;
            _processStopwatch?.Stop();
        }
        return _isPlaying;
    }

    /// <summary>
    /// Find runnable ffplay binary on the system or in the application bin directory.
    /// </summary>
    public static string? FindFfplay() => FindMediaBinary("ffplay");

    /// <summary>
    /// Find runnable ffmpeg binary on the system or in the application bin directory.
    /// </summary>
    public static string? FindFfmpeg() => FindMediaBinary("ffmpeg");

    private static string? FindMediaBinary(string stem)
    {
        var exeName = OperatingSystem.IsWindows() ? $"{stem}.exe" : stem;
        var candidates = new System.Collections.Generic.List<string>
        {
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, exeName),
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dist", exeName),
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "UniversalDownloader",
                "bin",
                exeName
            ),
        };

        if (OperatingSystem.IsWindows())
        {
            candidates.Add($@"C:\ffmpeg\bin\{exeName}");
            candidates.Add($@"C:\Program Files\ffmpeg\bin\{exeName}");
            candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "scoop", "shims", exeName));
        }

        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                candidates.Add(Path.Combine(dir.Trim(), exeName));
            }
            catch { }
        }

        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate) && PlatformUtils.IsBinaryRunnable(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>
    /// Load a local media file or streaming URL for playback.
    /// </summary>
    public bool Load(string filePathOrUrl, bool? isVideoHint = null, double durationSeconds = 0.0)
    {
        Close();

        if (string.IsNullOrWhiteSpace(filePathOrUrl))
            return false;

        bool isUrl = filePathOrUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                     filePathOrUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

        if (!isUrl && !File.Exists(filePathOrUrl))
            return false;

        _currentFilePath = isUrl ? filePathOrUrl : Path.GetFullPath(filePathOrUrl);

        if (isUrl)
        {
            if (FindFfplay() == null)
            {
                _currentFilePath = null;
                return false;
            }

            bool isAudioUrl = _currentFilePath.Contains("mime=audio", StringComparison.OrdinalIgnoreCase) ||
                              _currentFilePath.Contains("mime%3daudio", StringComparison.OrdinalIgnoreCase) ||
                              _currentFilePath.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase) ||
                              _currentFilePath.EndsWith(".m4a", StringComparison.OrdinalIgnoreCase) ||
                              _currentFilePath.EndsWith(".opus", StringComparison.OrdinalIgnoreCase) ||
                              _currentFilePath.EndsWith(".flac", StringComparison.OrdinalIgnoreCase) ||
                              _currentFilePath.EndsWith(".wav", StringComparison.OrdinalIgnoreCase);

            _isVideoStream = isVideoHint ?? !isAudioUrl;
            _isLoaded = true;
            _isProcessPlayback = true;
            _processElapsedOffsetSeconds = 0.0;
            _durationSeconds = durationSeconds > 0 ? durationSeconds : 0.0;
            return true;
        }

        if (_isWindows)
        {
            string ext = Path.GetExtension(_currentFilePath).ToLowerInvariant();
            bool suppressVideoWindow = isVideoHint == false;
            // Native MCI supports mp3, mp4, wav, wma, avi; skip MCI for video files when audio-only windowless mode is requested
            bool isAudioOnlyMci = ext is ".mp3" or ".wav" or ".wma";
            bool isMciCandidate = suppressVideoWindow ? isAudioOnlyMci : (isAudioOnlyMci || ext is ".mp4" or ".avi");

            if (isMciCandidate)
            {
                string shortPath = GetShortPath(_currentFilePath);
                int res = MciSendString($"open \"{shortPath}\" type mpegvideo alias {Alias}", null, 0, IntPtr.Zero);
                if (res != 0)
                {
                    res = MciSendString($"open \"{shortPath}\" alias {Alias}", null, 0, IntPtr.Zero);
                }

                if (res == 0)
                {
                    MciSendString($"set {Alias} time format milliseconds", null, 0, IntPtr.Zero);
                    _durationSeconds = QueryLengthMilliseconds() / 1000.0;
                    _isLoaded = true;
                    _isProcessPlayback = false;
                    SetVolume(_currentVolume);
                    return true;
                }
            }

            // Fallback to process playback (ffplay) for MKV, WebM, FLAC, Opus
            if (FindFfplay() != null)
            {
                _isVideoStream = isVideoHint ?? !(ext is ".mp3" or ".m4a" or ".flac" or ".opus" or ".ogg" or ".wav" or ".aac");
                _isLoaded = true;
                _isProcessPlayback = true;
                _processElapsedOffsetSeconds = 0.0;
                _durationSeconds = durationSeconds > 0 ? durationSeconds : 0.0;
                return true;
            }

            return false;
        }

        // POSIX simulation/fallback
        _isLoaded = true;
        _durationSeconds = durationSeconds > 0 ? durationSeconds : 120.0;
        return true;
    }

    public bool Play() => Play(0.0, null);

    public bool Play(double startSeconds, double? endSeconds = null)
    {
        if (!_isLoaded || string.IsNullOrWhiteSpace(_currentFilePath)) return false;

        double clampedStart = Math.Max(0.0, _durationSeconds > 0 ? Math.Min(startSeconds, _durationSeconds) : startSeconds);
        double? clampedEnd = endSeconds.HasValue && endSeconds.Value > clampedStart
            ? (_durationSeconds > 0 ? Math.Min(endSeconds.Value, _durationSeconds) : endSeconds.Value)
            : null;

        if (_isProcessPlayback)
        {
            var ffplay = FindFfplay();
            if (ffplay == null) return false;

            StopProcess();
            try
            {
                bool isUrl = _currentFilePath.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                             _currentFilePath.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

                var psi = new ProcessStartInfo
                {
                    FileName = ffplay,
                    UseShellExecute = false,
                    CreateNoWindow = !_isVideoStream,
                };

                var curPath = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
                psi.EnvironmentVariables["PATH"] = PlatformUtils.SanitizePathForMediaExecutables(curPath);

                if (isUrl)
                {
                    psi.ArgumentList.Add("-reconnect");
                    psi.ArgumentList.Add("1");
                    psi.ArgumentList.Add("-reconnect_streamed");
                    psi.ArgumentList.Add("1");
                    psi.ArgumentList.Add("-reconnect_delay_max");
                    psi.ArgumentList.Add("5");
                    psi.ArgumentList.Add("-user_agent");
                    psi.ArgumentList.Add("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0.0.0 Safari/537.36");
                }

                if (clampedStart > 0.05)
                {
                    psi.ArgumentList.Add("-ss");
                    psi.ArgumentList.Add(clampedStart.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
                }

                if (clampedEnd.HasValue)
                {
                    double clipLen = clampedEnd.Value - clampedStart;
                    if (clipLen > 0.1)
                    {
                        psi.ArgumentList.Add("-t");
                        psi.ArgumentList.Add(clipLen.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
                    }
                }

                psi.ArgumentList.Add("-autoexit");
                psi.ArgumentList.Add("-volume");
                psi.ArgumentList.Add(_currentVolume.ToString());

                if (_isVideoStream)
                {
                    psi.ArgumentList.Add("-x");
                    psi.ArgumentList.Add("960");
                    psi.ArgumentList.Add("-y");
                    psi.ArgumentList.Add("540");
                    psi.ArgumentList.Add("-window_title");
                    psi.ArgumentList.Add("Media Preview");
                }
                else
                {
                    psi.ArgumentList.Add("-nodisp");
                }

                psi.ArgumentList.Add(_currentFilePath);

                _playerProcess = Process.Start(psi);
                if (_playerProcess == null)
                {
                    _isPlaying = false;
                    return false;
                }

                if (_playerProcess.WaitForExit(200) && _playerProcess.ExitCode != 0)
                {
                    _isPlaying = false;
                    return false;
                }

                _processElapsedOffsetSeconds = clampedStart;
                _processEndLimitSeconds = clampedEnd;
                _processStopwatch = Stopwatch.StartNew();
                _isPlaying = !_playerProcess.HasExited;
                return _isPlaying;
            }
            catch
            {
                _isPlaying = false;
                return false;
            }
        }

        if (_isWindows)
        {
            if (clampedStart > 0.0)
            {
                long ms = (long)(clampedStart * 1000.0);
                MciSendString($"seek {Alias} to {ms}", null, 0, IntPtr.Zero);
            }
            int res = MciSendString($"play {Alias}", null, 0, IntPtr.Zero);
            _isPlaying = (res == 0);
            return _isPlaying;
        }

        _isPlaying = true;
        return true;
    }

    public bool Pause()
    {
        if (!_isLoaded) return false;

        if (_isProcessPlayback)
        {
            _processElapsedOffsetSeconds = GetCurrentPositionSeconds();
            StopProcess(resetOffset: false);
            _isPlaying = false;
            return true;
        }

        if (_isWindows)
        {
            MciSendString($"pause {Alias}", null, 0, IntPtr.Zero);
            _isPlaying = false;
            return true;
        }

        _isPlaying = false;
        return true;
    }

    public bool Resume()
    {
        if (!_isLoaded) return false;

        if (_isProcessPlayback)
        {
            return Play(_processElapsedOffsetSeconds, _processEndLimitSeconds);
        }

        if (_isWindows)
        {
            int res = MciSendString($"resume {Alias}", null, 0, IntPtr.Zero);
            _isPlaying = (res == 0);
            return _isPlaying;
        }

        _isPlaying = true;
        return true;
    }

    public bool Stop()
    {
        if (!_isLoaded) return false;

        if (_isProcessPlayback)
        {
            _processElapsedOffsetSeconds = GetCurrentPositionSeconds();
            StopProcess(resetOffset: false);
            _isPlaying = false;
            return true;
        }

        if (_isWindows)
        {
            MciSendString($"stop {Alias}", null, 0, IntPtr.Zero);
            MciSendString($"seek {Alias} to 0", null, 0, IntPtr.Zero);
            _isPlaying = false;
            return true;
        }

        _isPlaying = false;
        return true;
    }

    public bool Seek(double seconds)
    {
        if (!_isLoaded) return false;

        double clamped = Math.Max(0, _durationSeconds > 0 ? Math.Min(seconds, _durationSeconds) : seconds);

        if (_isProcessPlayback)
        {
            bool wasPlaying = _isPlaying;
            _processElapsedOffsetSeconds = clamped;
            if (wasPlaying)
            {
                return Play(clamped, _processEndLimitSeconds);
            }
            return true;
        }

        long ms = (long)(clamped * 1000.0);

        if (_isWindows)
        {
            int res = MciSendString($"seek {Alias} to {ms}", null, 0, IntPtr.Zero);
            if (_isPlaying)
            {
                MciSendString($"play {Alias}", null, 0, IntPtr.Zero);
            }
            return res == 0;
        }

        return true;
    }

    public void SetVolume(int volumePercent)
    {
        _currentVolume = Math.Clamp(volumePercent, 0, 100);
        if (!_isLoaded || _isProcessPlayback) return;

        int mciVolume = _currentVolume * 10; // MCI volume scale 0-1000
        if (_isWindows)
        {
            MciSendString($"setaudio {Alias} volume to {mciVolume}", null, 0, IntPtr.Zero);
        }
    }

    public double GetCurrentPositionSeconds()
    {
        if (!_isLoaded) return 0.0;

        if (_isProcessPlayback)
        {
            CheckStillPlaying();
            double elapsed = _processElapsedOffsetSeconds + (_isPlaying && _processStopwatch != null ? _processStopwatch.Elapsed.TotalSeconds : 0.0);
            return _durationSeconds > 0 ? Math.Min(elapsed, _durationSeconds) : elapsed;
        }

        if (_isWindows)
        {
            var sb = new StringBuilder(128);
            int res = MciSendString($"status {Alias} position", sb, sb.Capacity, IntPtr.Zero);
            if (res == 0 && long.TryParse(sb.ToString().Trim(), out long ms))
            {
                return ms / 1000.0;
            }
        }

        return 0.0;
    }

    private long QueryLengthMilliseconds()
    {
        if (!_isWindows) return 0;

        var sb = new StringBuilder(128);
        int res = MciSendString($"status {Alias} length", sb, sb.Capacity, IntPtr.Zero);
        if (res == 0 && long.TryParse(sb.ToString().Trim(), out long ms))
        {
            return ms;
        }

        return 0;
    }

    private void StopProcess(bool resetOffset = true)
    {
        _processStopwatch?.Stop();
        if (resetOffset)
        {
            _processElapsedOffsetSeconds = 0.0;
            _processEndLimitSeconds = null;
        }
        if (_playerProcess != null)
        {
            try
            {
                if (!_playerProcess.HasExited)
                {
                    _playerProcess.Kill(entireProcessTree: true);
                }
            }
            catch { }
            finally
            {
                _playerProcess.Dispose();
                _playerProcess = null;
            }
        }
    }

    public void Close()
    {
        StopProcess();

        if (_isWindows)
        {
            MciSendString($"stop {Alias}", null, 0, IntPtr.Zero);
            MciSendString($"close {Alias}", null, 0, IntPtr.Zero);
        }

        _isLoaded = false;
        _isPlaying = false;
        _isProcessPlayback = false;
        _isVideoStream = false;
        _durationSeconds = 0.0;
        _currentFilePath = null;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Auto)]
    private static extern int GetShortPathName(string lpszLongPath, StringBuilder lpszShortPath, int cchBuffer);

    private static string GetShortPath(string path)
    {
        try
        {
            var sb = new StringBuilder(512);
            int len = GetShortPathName(path, sb, sb.Capacity);
            if (len > 0)
            {
                return sb.ToString();
            }
        }
        catch { }
        return path;
    }

    public void Dispose()
    {
        Close();
    }
}
