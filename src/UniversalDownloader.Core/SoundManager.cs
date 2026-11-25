using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace UniversalDownloader.Core;

public enum SoundEvent
{
    DownloadCompleted,
    DownloadFailed,
    QueueFinished
}

/// <summary>
/// Cross-platform acoustic notification and sound effect engine.
/// </summary>
public static class SoundManager
{
    [DllImport("user32.dll")]
    private static extern bool MessageBeep(uint uType);

    private const uint MB_ICONHAND = 0x00000010;
    private const uint MB_ICONEXCLAMATION = 0x00000030;
    private const uint MB_ICONASTERISK = 0x00000040;

    public static bool Play(SoundEvent soundEvent)
    {
        try
        {
            if (PlatformUtils.IsWindows)
            {
                return soundEvent switch
                {
                    SoundEvent.DownloadCompleted => MessageBeep(MB_ICONASTERISK),
                    SoundEvent.DownloadFailed => MessageBeep(MB_ICONHAND),
                    SoundEvent.QueueFinished => MessageBeep(MB_ICONEXCLAMATION),
                    _ => MessageBeep(0)
                };
            }
            else if (PlatformUtils.IsMacOS)
            {
                var sound = soundEvent switch
                {
                    SoundEvent.DownloadCompleted => "/System/Library/Sounds/Glass.aiff",
                    SoundEvent.DownloadFailed => "/System/Library/Sounds/Basso.aiff",
                    _ => "/System/Library/Sounds/Hero.aiff"
                };
                Process.Start("afplay", $"\"{sound}\"");
                return true;
            }
            else if (PlatformUtils.IsLinux)
            {
                var sound = soundEvent switch
                {
                    SoundEvent.DownloadCompleted => "/usr/share/sounds/freedesktop/stereo/complete.oga",
                    SoundEvent.DownloadFailed => "/usr/share/sounds/freedesktop/stereo/dialog-error.oga",
                    _ => "/usr/share/sounds/freedesktop/stereo/service-login.oga"
                };
                Process.Start("paplay", $"\"{sound}\"");
                return true;
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Sound playback failed: {ex.Message}");
        }
        return false;
    }
}
