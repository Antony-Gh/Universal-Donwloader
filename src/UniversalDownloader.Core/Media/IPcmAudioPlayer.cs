using System;
using System.Threading;

namespace UniversalDownloader.Core.Media;

/// <summary>
/// Cross-platform PCM audio sink abstraction exposing a live playback clock
/// so <see cref="EmbeddedClipPlayer"/> can lock BGRA video frames to speaker output on Windows, Linux, and macOS.
/// </summary>
public interface IPcmAudioPlayer : IDisposable
{
    bool IsOpen { get; }
    bool HasHardwareStarted { get; }
    int SlotCapacityBytes { get; }

    bool TryOpen();
    void SetVolume(int volumePercent);
    bool EnqueuePcm(byte[] buffer, int offset, int count, CancellationToken cancellationToken);
    void Drain(CancellationToken cancellationToken);
    double GetPlayedSeconds();
}

public static class PcmAudioPlayerFactory
{
    public static IPcmAudioPlayer? CreatePreferredPlayer(
        int sampleRate = 44100,
        int channels = 2,
        int bitsPerSample = 16,
        int slotCount = 24,
        int slotMs = 50)
    {
        if (OperatingSystem.IsWindows())
        {
            return new WaveOutPcmPlayer(sampleRate, channels, bitsPerSample, slotCount, slotMs);
        }

        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            return new UnixPcmAudioPlayer(sampleRate, channels, bitsPerSample, slotMs);
        }

        return null;
    }
}
