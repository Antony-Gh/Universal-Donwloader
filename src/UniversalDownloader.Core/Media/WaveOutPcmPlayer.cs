using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace UniversalDownloader.Core.Media;

/// <summary>
/// Low-latency Windows waveOut PCM audio player exposing an exact hardware audio playback clock
/// (<see cref="GetPlayedSeconds"/>) so inline video frames can stay tightly synchronized to speaker output.
/// Safe no-op if no audio output device exists or when running on non-Windows platforms.
/// </summary>
public sealed class WaveOutPcmPlayer : IPcmAudioPlayer
{
    private const uint WAVE_MAPPER = 0xFFFFFFFF;
    private const uint CALLBACK_NULL = 0x00000000;
    private const ushort WAVE_FORMAT_PCM = 1;
    private const uint WHDR_DONE = 0x00000001;
    private const uint TIME_SAMPLES = 0x0002;
    private const uint TIME_BYTES = 0x0004;
    private const int WAVERR_STILLPLAYING = 33;

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct WAVEFORMATEX
    {
        public ushort wFormatTag;
        public ushort nChannels;
        public uint nSamplesPerSec;
        public uint nAvgBytesPerSec;
        public ushort nBlockAlign;
        public ushort wBitsPerSample;
        public ushort cbSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WAVEHDR
    {
        public IntPtr lpData;
        public uint dwBufferLength;
        public uint dwBytesRecorded;
        public IntPtr dwUser;
        public uint dwFlags;
        public uint dwLoops;
        public IntPtr lpNext;
        public IntPtr reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MMTIME
    {
        public uint wType;
        public uint u0;
        public uint u1;
    }

    [DllImport("winmm.dll")]
    private static extern int waveOutOpen(
        out IntPtr phwo,
        uint uDeviceID,
        ref WAVEFORMATEX pwfx,
        IntPtr dwCallback,
        IntPtr dwInstance,
        uint fdwOpen);

    [DllImport("winmm.dll")]
    private static extern int waveOutPrepareHeader(IntPtr hwo, IntPtr pwh, uint cbwh);

    [DllImport("winmm.dll")]
    private static extern int waveOutUnprepareHeader(IntPtr hwo, IntPtr pwh, uint cbwh);

    [DllImport("winmm.dll")]
    private static extern int waveOutWrite(IntPtr hwo, IntPtr pwh, uint cbwh);

    [DllImport("winmm.dll")]
    private static extern int waveOutGetPosition(IntPtr hwo, ref MMTIME pmmt, uint cbmmt);

    [DllImport("winmm.dll")]
    private static extern int waveOutSetVolume(IntPtr hwo, uint dwVolume);

    [DllImport("winmm.dll")]
    private static extern int waveOutReset(IntPtr hwo);

    [DllImport("winmm.dll")]
    private static extern int waveOutClose(IntPtr hwo);

    private sealed class AudioSlot
    {
        public IntPtr HeaderPtr;
        public IntPtr DataPtr;
        public int Capacity;
        public bool Prepared;
        public bool InFlight;
    }

    private readonly int _sampleRate;
    private readonly int _channels;
    private readonly int _bitsPerSample;
    private readonly int _bytesPerSample;
    private readonly int _slotBytes;
    private readonly AudioSlot[] _slots;
    private readonly object _lock = new();
    private IntPtr _hWaveOut = IntPtr.Zero;
    private volatile bool _disposed;
    private volatile bool _hasHardwareStarted;
    private long _totalBytesSubmitted;
    private int _volumePercent = 85;
    private int _nextSlotIndex;

    public bool IsOpen { get { lock (_lock) return _hWaveOut != IntPtr.Zero && !_disposed; } }
    public bool HasHardwareStarted => _hasHardwareStarted;

    public WaveOutPcmPlayer(int sampleRate = 44100, int channels = 2, int bitsPerSample = 16, int slotCount = 16, int slotMs = 50)
    {
        _sampleRate = sampleRate;
        _channels = channels;
        _bitsPerSample = bitsPerSample;
        _bytesPerSample = (channels * bitsPerSample) / 8;
        _slotBytes = Math.Max(2048, ((sampleRate * slotMs) / 1000) * _bytesPerSample);
        _slots = new AudioSlot[Math.Max(4, slotCount)];
    }

    public bool TryOpen()
    {
        if (!OperatingSystem.IsWindows()) return false;

        lock (_lock)
        {
            if (_disposed) return false;
            if (_hWaveOut != IntPtr.Zero) return true;

            var wf = new WAVEFORMATEX
            {
                wFormatTag = WAVE_FORMAT_PCM,
                nChannels = (ushort)_channels,
                nSamplesPerSec = (uint)_sampleRate,
                nAvgBytesPerSec = (uint)(_sampleRate * _bytesPerSample),
                nBlockAlign = (ushort)_bytesPerSample,
                wBitsPerSample = (ushort)_bitsPerSample,
                cbSize = 0
            };

            int rc = waveOutOpen(out var handle, WAVE_MAPPER, ref wf, IntPtr.Zero, IntPtr.Zero, CALLBACK_NULL);
            if (rc != 0 || handle == IntPtr.Zero)
            {
                return false;
            }

            _hWaveOut = handle;
            for (int i = 0; i < _slots.Length; i++)
            {
                _slots[i] = new AudioSlot
                {
                    HeaderPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WAVEHDR>()),
                    DataPtr = Marshal.AllocHGlobal(_slotBytes),
                    Capacity = _slotBytes
                };
            }
            ApplyVolumeLocked(_volumePercent);
            return true;
        }
    }

    public int SlotCapacityBytes => _slotBytes;

    public void SetVolume(int volumePercent)
    {
        lock (_lock)
        {
            _volumePercent = Math.Clamp(volumePercent, 0, 100);
            if (_hWaveOut != IntPtr.Zero && !_disposed)
            {
                ApplyVolumeLocked(_volumePercent);
            }
        }
    }

    private void ApplyVolumeLocked(int volumePercent)
    {
        try
        {
            uint ch = (uint)Math.Clamp((volumePercent * 0xFFFF) / 100, 0, 0xFFFF);
            uint packed = (ch << 16) | ch;
            waveOutSetVolume(_hWaveOut, packed);
        }
        catch { }
    }

    /// <summary>
    /// Submit a chunk of interleaved signed 16-bit PCM audio (<paramref name="count"/> &lt;= <see cref="SlotCapacityBytes"/>).
    /// Blocks cleanly when the hardware buffer ring is full, creating natural backpressure.
    /// </summary>
    public bool EnqueuePcm(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        if (count <= 0 || buffer == null) return true;

        int cursor = offset;
        int remaining = count;
        int headerSize = Marshal.SizeOf<WAVEHDR>();

        while (remaining > 0 && !cancellationToken.IsCancellationRequested)
        {
            int chunkLen = Math.Min(remaining, _slotBytes);
            AudioSlot? readySlot = null;

            while (!cancellationToken.IsCancellationRequested)
            {
                lock (_lock)
                {
                    if (_disposed || _hWaveOut == IntPtr.Zero) return false;

                    for (int attempt = 0; attempt < _slots.Length; attempt++)
                    {
                        int idx = (_nextSlotIndex + attempt) % _slots.Length;
                        var slot = _slots[idx];
                        if (!slot.InFlight)
                        {
                            readySlot = slot;
                            _nextSlotIndex = (idx + 1) % _slots.Length;
                            break;
                        }

                        var hdr = Marshal.PtrToStructure<WAVEHDR>(slot.HeaderPtr);
                        if ((hdr.dwFlags & WHDR_DONE) != 0)
                        {
                            if (slot.Prepared)
                            {
                                waveOutUnprepareHeader(_hWaveOut, slot.HeaderPtr, (uint)headerSize);
                                slot.Prepared = false;
                            }
                            slot.InFlight = false;
                            readySlot = slot;
                            _nextSlotIndex = (idx + 1) % _slots.Length;
                            break;
                        }
                    }

                    if (readySlot != null)
                    {
                        Marshal.Copy(buffer, cursor, readySlot.DataPtr, chunkLen);
                        var nextHdr = new WAVEHDR
                        {
                            lpData = readySlot.DataPtr,
                            dwBufferLength = (uint)chunkLen,
                            dwBytesRecorded = 0,
                            dwUser = IntPtr.Zero,
                            dwFlags = 0,
                            dwLoops = 0,
                            lpNext = IntPtr.Zero,
                            reserved = IntPtr.Zero
                        };
                        Marshal.StructureToPtr(nextHdr, readySlot.HeaderPtr, false);

                        if (waveOutPrepareHeader(_hWaveOut, readySlot.HeaderPtr, (uint)headerSize) != 0)
                        {
                            return false;
                        }
                        readySlot.Prepared = true;

                        if (waveOutWrite(_hWaveOut, readySlot.HeaderPtr, (uint)headerSize) != 0)
                        {
                            waveOutUnprepareHeader(_hWaveOut, readySlot.HeaderPtr, (uint)headerSize);
                            readySlot.Prepared = false;
                            return false;
                        }

                        readySlot.InFlight = true;
                        _totalBytesSubmitted += chunkLen;
                        _hasHardwareStarted = true;
                        break;
                    }
                }

                // All slots are queued in audio driver; wait briefly for a slot to finish playing.
                Thread.Sleep(10);
            }

            if (readySlot == null) return false;
            cursor += chunkLen;
            remaining -= chunkLen;
        }

        return !cancellationToken.IsCancellationRequested;
    }

    /// <summary>
    /// Wait briefly until all submitted PCM buffers finish draining from the audio hardware.
    /// </summary>
    public void Drain(CancellationToken cancellationToken)
    {
        if (_totalBytesSubmitted <= 0) return;

        var totalAudioDur = (double)_totalBytesSubmitted / (_sampleRate * _bytesPerSample);
        var waitDeadline = Environment.TickCount64 + 1500;
        while (!cancellationToken.IsCancellationRequested && Environment.TickCount64 < waitDeadline)
        {
            if (GetPlayedSeconds() >= totalAudioDur - 0.04) break;
            Thread.Sleep(25);
        }
    }

    /// <summary>
    /// Returns exact playback position in seconds reported by the Windows waveOut audio driver.
    /// </summary>
    public double GetPlayedSeconds()
    {
        lock (_lock)
        {
            if (_disposed || _hWaveOut == IntPtr.Zero || !_hasHardwareStarted)
                return 0.0;

            var mmt = new MMTIME { wType = TIME_SAMPLES };
            int rc = waveOutGetPosition(_hWaveOut, ref mmt, (uint)Marshal.SizeOf<MMTIME>());
            if (rc == 0)
            {
                if (mmt.wType == TIME_SAMPLES)
                {
                    return mmt.u0 / (double)_sampleRate;
                }
                if (mmt.wType == TIME_BYTES)
                {
                    return mmt.u0 / (double)(_sampleRate * _bytesPerSample);
                }
            }

            return 0.0;
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _hasHardwareStarted = false;

        lock (_lock)
        {
            if (_hWaveOut != IntPtr.Zero)
            {
                IntPtr hWave = _hWaveOut;
                _hWaveOut = IntPtr.Zero;

                try { waveOutReset(hWave); } catch { }

                uint hdrSize = (uint)Marshal.SizeOf<WAVEHDR>();
                for (int retry = 0; retry < 15; retry++)
                {
                    bool anyStillPlaying = false;
                    for (int i = 0; i < _slots.Length; i++)
                    {
                        var slot = _slots[i];
                        if (slot == null || !slot.Prepared) continue;
                        int rc = 0;
                        try { rc = waveOutUnprepareHeader(hWave, slot.HeaderPtr, hdrSize); } catch { }
                        if (rc == WAVERR_STILLPLAYING)
                        {
                            anyStillPlaying = true;
                        }
                        else
                        {
                            slot.Prepared = false;
                            slot.InFlight = false;
                        }
                    }
                    if (!anyStillPlaying) break;
                    Thread.Sleep(10);
                }

                // Always close waveOut handle BEFORE freeing unmanaged slot memory so Windows driver
                // releases all callbacks and buffers cleanly without native access violations.
                try { waveOutClose(hWave); } catch { }

                for (int i = 0; i < _slots.Length; i++)
                {
                    var slot = _slots[i];
                    if (slot == null) continue;
                    _slots[i] = null!;
                    if (slot.HeaderPtr != IntPtr.Zero)
                    {
                        Marshal.FreeHGlobal(slot.HeaderPtr);
                        slot.HeaderPtr = IntPtr.Zero;
                    }
                    if (slot.DataPtr != IntPtr.Zero)
                    {
                        Marshal.FreeHGlobal(slot.DataPtr);
                        slot.DataPtr = IntPtr.Zero;
                    }
                }
            }
        }
    }
}
