namespace UniversalDownloader.Core.Models;

/// <summary>
/// Configuration options to customize media download.
/// </summary>
public class DownloadOptions
{
    public string Quality { get; set; } = "best";
    public bool AudioOnly { get; set; }
    public string AudioFormat { get; set; } = "mp3";
    public string AudioQuality { get; set; } = "192k";
    public bool NormalizeAudio { get; set; }

    public bool EmbedMetadata { get; set; } = true;
    public bool? KeepMetadata { get; set; }
    public bool EmbedThumbnail { get; set; } = true;
    public bool WriteThumbnail { get; set; }

    public bool WriteSubs { get; set; }
    public bool EmbedSubs { get; set; }
    public string? SubLangs { get; set; }
    public bool AutoSubs { get; set; }
    public bool DualSubs { get; set; }

    public string? OutputDirectory { get; set; }
    public string? OutputTemplate { get; set; }
    public string? Organize { get; set; }
    public bool CleanFilenames { get; set; }
    public bool VerifyIntegrity { get; set; }
    public bool WriteChecksum { get; set; }
    public string? Checksum { get; set; }
    public bool AutoChecksum { get; set; }

    public string? DownloadSections { get; set; }
    public string? Section { get => DownloadSections; set => DownloadSections = value; }
    public string? ShrinkTo { get; set; }
    public string? StartTime { get; set; }
    public string? EndTime { get; set; }
    public string? RecordDuration { get; set; }
    public bool LiveFromStart { get; set; }
    public string? PlaylistItems { get; set; }
    public string? SponsorBlockRemove { get; set; }
    public string? SponsorBlockMark { get; set; }

    public string? PreferCodec { get; set; }
    public bool BundleZip { get; set; }
    public string? ZipOutput { get; set; }
    public int ConcurrentFragments { get; set; } = 4;
    public int Concurrency { get; set; } = 1;

    public string? LimitRate { get; set; }
    public bool SpeedSchedule { get; set; }
    public string? PeakWindow { get; set; }
    public string? PeakRate { get; set; }
    public string? OffPeakRate { get; set; }
    public string? MinFilesize { get; set; }
    public string? MaxFilesize { get; set; }

    public string? Proxy { get; set; }
    public string? RefreshUrl { get; set; }
    public bool GeoBypass { get; set; }

    public string? CookiesFile { get; set; }
    public string? CookiesFromBrowser { get; set; }

    public bool NoHistory { get; set; }
    public bool Notify { get; set; }

    public string? ScheduleTime { get; set; }
    public bool PauseOnBattery { get; set; }
    public bool OnlyWifi { get; set; }
    public bool UseAria2 { get; set; }

    public bool TranscribeAudio { get; set; }
    public string WhisperModel { get; set; } = "base";
    public string? WhisperLanguage { get; set; }
    public bool SummarizeTranscript { get; set; }

    public bool ToGif { get; set; }
    public int GifFps { get; set; } = 15;
    public int GifWidth { get; set; } = 480;
    public string? FrameGrabTimestamp { get; set; }
    public bool TagMusic { get; set; }
    public bool ShareOnLan { get; set; }
    public int SharePort { get; set; }
    public bool CheckDuplicates { get; set; }
    public string? Preset { get; set; }
    public bool RulesEnabled { get; set; } = true;
    public string? RulesFile { get; set; }
    public bool Karaoke { get; set; }
    public bool IsolateVocals { get; set; }
    public string? BackupTarget { get; set; }
    public string? BackupUser { get; set; }
    public string? BackupPassword { get; set; }

    /// <summary>
    /// Builds CLI argument list corresponding to these options.
    /// </summary>
    public List<string> BuildCliArguments()
    {
        var args = new List<string>();

        if (!string.IsNullOrWhiteSpace(Quality) && Quality != "best")
        {
            args.Add("--quality");
            args.Add(Quality);
        }

        if (AudioOnly)
        {
            args.Add("--audio-only");
            if (!string.IsNullOrWhiteSpace(AudioFormat))
            {
                args.Add("--audio-format");
                args.Add(AudioFormat);
            }
            if (!string.IsNullOrWhiteSpace(AudioQuality))
            {
                args.Add("--audio-quality");
                args.Add(AudioQuality);
            }
        }

        if (EmbedMetadata) args.Add("--embed-metadata");
        if (KeepMetadata.HasValue)
        {
            args.Add(KeepMetadata.Value ? "--keep-metadata" : "--delete-metadata");
        }
        if (EmbedThumbnail) args.Add("--embed-thumbnail");
        if (WriteThumbnail) args.Add("--write-thumbnail");
        if (NormalizeAudio) args.Add("--normalize-audio");

        if (WriteSubs) args.Add("--write-subs");
        if (EmbedSubs) args.Add("--embed-subs");
        if (!string.IsNullOrWhiteSpace(SubLangs))
        {
            args.Add("--sub-langs");
            args.Add(SubLangs);
        }
        if (AutoSubs) args.Add("--auto-subs");
        if (DualSubs) args.Add("--dual-subs");

        if (!string.IsNullOrWhiteSpace(OutputDirectory))
        {
            args.Add("--output");
            args.Add(OutputDirectory.Contains(' ') ? $"\"{OutputDirectory}\"" : OutputDirectory);
        }

        if (!string.IsNullOrWhiteSpace(OutputTemplate))
        {
            args.Add("--output-template");
            args.Add(OutputTemplate);
        }

        if (!string.IsNullOrWhiteSpace(Organize))
        {
            args.Add("--organize");
            args.Add(Organize);
        }

        if (CleanFilenames) args.Add("--clean-filenames");
        if (VerifyIntegrity) args.Add("--verify");
        if (WriteChecksum) args.Add("--write-checksum");
        if (!string.IsNullOrWhiteSpace(Checksum))
        {
            args.Add("--checksum");
            args.Add(Checksum);
        }
        if (AutoChecksum) args.Add("--auto-checksum");

        if (!string.IsNullOrWhiteSpace(DownloadSections))
        {
            args.Add("--download-sections");
            args.Add(DownloadSections);
        }

        if (!string.IsNullOrWhiteSpace(ShrinkTo))
        {
            args.Add("--shrink-to");
            args.Add(ShrinkTo);
        }

        if (BundleZip) args.Add("--bundle-zip");
        if (!string.IsNullOrWhiteSpace(ZipOutput))
        {
            args.Add("--zip-output");
            args.Add(ZipOutput);
        }

        if (!string.IsNullOrWhiteSpace(StartTime))
        {
            args.Add("--start-time");
            args.Add(StartTime);
        }

        if (!string.IsNullOrWhiteSpace(EndTime))
        {
            args.Add("--end-time");
            args.Add(EndTime);
        }

        if (!string.IsNullOrWhiteSpace(RecordDuration))
        {
            args.Add("--record-duration");
            args.Add(RecordDuration);
        }

        if (LiveFromStart) args.Add("--live-from-start");

        if (!string.IsNullOrWhiteSpace(PlaylistItems))
        {
            args.Add("--playlist-items");
            args.Add(PlaylistItems);
        }

        if (!string.IsNullOrWhiteSpace(SponsorBlockRemove))
        {
            args.Add("--sponsorblock-remove");
            args.Add(SponsorBlockRemove);
        }

        if (!string.IsNullOrWhiteSpace(SponsorBlockMark))
        {
            args.Add("--sponsorblock-mark");
            args.Add(SponsorBlockMark);
        }

        if (!string.IsNullOrWhiteSpace(PreferCodec))
        {
            args.Add("--prefer-codec");
            args.Add(PreferCodec);
        }

        if (ConcurrentFragments > 1)
        {
            args.Add("--concurrent-fragments");
            args.Add(ConcurrentFragments.ToString());
        }

        if (!string.IsNullOrWhiteSpace(LimitRate))
        {
            args.Add("--limit-rate");
            args.Add(LimitRate);
        }

        if (SpeedSchedule)
        {
            args.Add("--speed-schedule");
            if (!string.IsNullOrWhiteSpace(PeakWindow))
            {
                args.Add("--peak-window");
                args.Add(PeakWindow);
            }
            if (!string.IsNullOrWhiteSpace(PeakRate))
            {
                args.Add("--peak-rate");
                args.Add(PeakRate);
            }
            if (!string.IsNullOrWhiteSpace(OffPeakRate))
            {
                args.Add("--offpeak-rate");
                args.Add(OffPeakRate);
            }
        }

        if (!string.IsNullOrWhiteSpace(Proxy))
        {
            args.Add("--proxy");
            args.Add(Proxy);
        }

        if (!string.IsNullOrWhiteSpace(RefreshUrl))
        {
            args.Add("--refresh-url");
            args.Add(RefreshUrl.Contains(' ') ? $"\"{RefreshUrl}\"" : RefreshUrl);
        }

        if (GeoBypass) args.Add("--geo-bypass");
        if (NoHistory) args.Add("--no-history");
        if (Notify) args.Add("--notify");

        if (!string.IsNullOrWhiteSpace(CookiesFile))
        {
            args.Add("--cookies");
            args.Add(CookiesFile.Contains(' ') ? $"\"{CookiesFile}\"" : CookiesFile);
        }

        if (!string.IsNullOrWhiteSpace(CookiesFromBrowser))
        {
            args.Add("--cookies-from-browser");
            args.Add(CookiesFromBrowser);
        }

        if (!string.IsNullOrWhiteSpace(ScheduleTime))
        {
            args.Add("--schedule");
            args.Add(ScheduleTime.Trim());
        }

        if (PauseOnBattery) args.Add("--pause-on-battery");
        if (OnlyWifi) args.Add("--only-wifi");
        if (UseAria2) args.Add("--aria2");

        if (TranscribeAudio)
        {
            args.Add("--transcribe");
            if (!string.IsNullOrWhiteSpace(WhisperModel) && WhisperModel != "base")
            {
                args.Add("--whisper-model");
                args.Add(WhisperModel);
            }
            if (!string.IsNullOrWhiteSpace(WhisperLanguage))
            {
                args.Add("--whisper-lang");
                args.Add(WhisperLanguage);
            }
            if (SummarizeTranscript)
            {
                args.Add("--summarize");
            }
        }

        if (ToGif)
        {
            args.Add("--to-gif");
            if (GifFps != 15)
            {
                args.Add("--gif-fps");
                args.Add(GifFps.ToString());
            }
            if (GifWidth != 480)
            {
                args.Add("--gif-width");
                args.Add(GifWidth.ToString());
            }
        }

        if (!string.IsNullOrWhiteSpace(FrameGrabTimestamp))
        {
            args.Add("--frame-grab");
            args.Add(FrameGrabTimestamp.Trim());
        }

        if (TagMusic)
        {
            args.Add("--tag-music");
        }

        if (ShareOnLan)
        {
            args.Add("--share");
            if (SharePort > 0)
            {
                args.Add("--share-port");
                args.Add(SharePort.ToString());
            }
        }

        if (CheckDuplicates)
        {
            args.Add("--check-duplicates");
        }

        if (Karaoke)
        {
            args.Add("--karaoke");
        }

        if (IsolateVocals)
        {
            args.Add("--isolate-vocals");
        }

        if (!string.IsNullOrWhiteSpace(Preset))
        {
            args.Add("--preset");
            args.Add(Preset.Trim());
        }

        if (!RulesEnabled)
        {
            args.Add("--no-rules");
        }
        else if (!string.IsNullOrWhiteSpace(RulesFile))
        {
            args.Add("--rules");
            args.Add(RulesFile.Contains(' ') ? $"\"{RulesFile}\"" : RulesFile);
        }

        if (!string.IsNullOrWhiteSpace(BackupTarget))
        {
            args.Add("--backup-target");
            args.Add(BackupTarget.Contains(' ') ? $"\"{BackupTarget}\"" : BackupTarget);
        }

        if (!string.IsNullOrWhiteSpace(BackupUser))
        {
            args.Add("--backup-user");
            args.Add(BackupUser);
        }

        if (!string.IsNullOrWhiteSpace(BackupPassword))
        {
            args.Add("--backup-pass");
            args.Add(BackupPassword);
        }

        return args;
    }
}
