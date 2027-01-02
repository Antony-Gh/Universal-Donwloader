using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UniversalDownloader.Core;

namespace UniversalDownloader.Avalonia;

public partial class MainWindow
{
    private string? _lastAiWhisperOutputPath;
    private string? _lastAiSubOutputPath;
    private string? _lastAiStemsOutputPath;
    private string? _lastShrinkOutputPath;
    private string? _lastTrimOutputPath;

    private async void ConvertLocalMp3Button_Click(object? sender, RoutedEventArgs e)
    {
        await ConvertLocalFileInteractiveAsync("mp3", remuxOnly: false);
    }

    private async void RemuxLocalMp4Button_Click(object? sender, RoutedEventArgs e)
    {
        await ConvertLocalFileInteractiveAsync("mp4", remuxOnly: true);
    }

    private async Task ConvertLocalFileInteractiveAsync(string targetFormat, bool remuxOnly)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = remuxOnly ? $"Select video to remux to {targetFormat.ToUpperInvariant()}" : $"Select media file to convert to {targetFormat.ToUpperInvariant()}",
            AllowMultiple = false,
        });

        var picked = files.FirstOrDefault();
        var localPath = picked?.TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(localPath)) return;

        GlobalStatusText.Text = $"Converting {Path.GetFileName(localPath)} → {targetFormat.ToUpperInvariant()}...";
        OnRawOutputReceived(this, $"[Converter] Converting '{localPath}' to {targetFormat} (remuxOnly={remuxOnly})...");

        try
        {
            var outputFile = await _client.ConvertLocalMediaAsync(localPath, targetFormat, remuxOnly, GetEffectiveOutputDirectory());
            OnRawOutputReceived(this, $"[Success] Converted media saved: {outputFile}");
            GlobalStatusText.Text = $"Saved converted file: {Path.GetFileName(outputFile)}";
        }
        catch (Exception ex)
        {
            OnRawOutputReceived(this, $"[Error] Conversion failed: {ex.Message}");
            GlobalStatusText.Text = $"Conversion failed: {ex.Message}";
        }
    }

    private async void SmartRulesButton_Click(object? sender, RoutedEventArgs e)
    {
        PlatformUtils.RecordFeatureUsed("auto_rules");
        var rulesWin = new RulesWindow(_settings.Language == "ar");
        await rulesWin.ShowDialog(this);
        GlobalStatusText.Text = _settings.Language == "ar"
            ? "تم تحديث قواعد التوجيه الذكية."
            : "Smart routing rules updated.";
    }

    private async void CloudBackupButton_Click(object? sender, RoutedEventArgs e)
    {
        PlatformUtils.RecordFeatureUsed("cloud_backup");
        var backupWin = new BackupSyncWindow(_settings, GetEffectiveOutputDirectory(), _settings.Language == "ar");
        await backupWin.ShowDialog(this);
        if (backupWin.BundleImported)
        {
            _ = LoadHistoryAsync();
            GlobalStatusText.Text = _settings.Language == "ar"
                ? "تم استيراد حزمة النسخ الاحتياطي وتحديث السجل."
                : "Backup bundle imported and History refreshed.";
        }
        else if (backupWin.SettingsSaved)
        {
            GlobalStatusText.Text = _settings.Language == "ar"
                ? "تم حفظ إعدادات النسخ الاحتياطي السحابي."
                : "Cloud Backup & Sync settings saved.";
        }
    }

    private async void AiWhisperBrowseButton_Click(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;
        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Select video or audio file to transcribe with Whisper AI",
            AllowMultiple = false,
        });
        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
            AiWhisperFileBox.Text = path;
    }

    private async void AiWhisperRunButton_Click(object? sender, RoutedEventArgs e)
    {
        var filePath = AiWhisperFileBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            AiWhisperStatusText.Text = "Please select a valid local media file first.";
            return;
        }

        var fmtList = new List<string>();
        if (AiWhisperSrtCheck.IsChecked == true) fmtList.Add("srt");
        if (AiWhisperVttCheck.IsChecked == true) fmtList.Add("vtt");
        if (AiWhisperTxtCheck.IsChecked == true) fmtList.Add("txt");
        if (fmtList.Count == 0) fmtList.Add("srt");

        var modelName = AiWhisperModelCombo.SelectedIndex switch
        {
            0 => "tiny",
            1 => "base",
            2 => "small",
            3 => "medium",
            4 => "large",
            _ => "base",
        };
        var lang = AiWhisperLangBox.Text?.Trim();
        var summarize = AiWhisperSummaryCheck.IsChecked == true;

        AiWhisperRunButton.IsEnabled = false;
        AiWhisperProgress.IsVisible = true;
        AiWhisperOpenOutButton.IsVisible = false;
        AiWhisperStatusText.Text = $"Transcribing with Whisper ({modelName})...";
        BeginGlobalActivity($"Whisper AI transcribing {Path.GetFileName(filePath)}...");
        OnRawOutputReceived(this, $"[AI Studio] Starting Whisper ({modelName}) transcription for: {filePath}");

        try
        {
            var outputs = await _client.TranscribeLocalFileAsync(
                filePath: filePath,
                model: modelName,
                language: lang,
                formats: string.Join(",", fmtList),
                summarize: summarize,
                outputDirectory: Path.GetDirectoryName(filePath));

            _lastAiWhisperOutputPath = outputs.Values.FirstOrDefault() ?? filePath;
            AiWhisperOpenOutButton.IsVisible = true;
            AiWhisperStatusText.Text = $"Generated {outputs.Count} file(s): {string.Join(", ", outputs.Keys.Select(k => k.ToUpperInvariant()))}";
            OnRawOutputReceived(this, $"[Complete] Whisper AI finished: {string.Join(", ", outputs.Values.Select(Path.GetFileName))}");
            GlobalStatusText.Text = "Whisper AI transcription complete!";
        }
        catch (Exception ex)
        {
            AiWhisperStatusText.Text = ex.Message;
            OnRawOutputReceived(this, $"[Error] Whisper AI failed: {ex.Message}");
            GlobalStatusText.Text = $"Transcription failed: {ex.Message}";
        }
        finally
        {
            AiWhisperRunButton.IsEnabled = true;
            AiWhisperProgress.IsVisible = false;
            EndGlobalActivity();
        }
    }

    private void AiWhisperOpenOutButton_Click(object? sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_lastAiWhisperOutputPath))
            PlatformUtils.OpenFolder(_lastAiWhisperOutputPath);
    }

    private async void AiStemsBrowseButton_Click(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;
        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Select audio or video file for vocal / instrumental separation",
            AllowMultiple = false,
        });
        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
            AiStemsFileBox.Text = path;
    }

    private async void AiStemsRunButton_Click(object? sender, RoutedEventArgs e)
    {
        var filePath = AiStemsFileBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            AiStemsStatusText.Text = "Please select a valid local audio/video file first.";
            return;
        }

        var mode = AiStemsModeCombo.SelectedIndex switch
        {
            1 => "karaoke",
            2 => "vocals",
            _ => "both",
        };

        AiStemsRunButton.IsEnabled = false;
        PlatformUtils.RecordFeatureUsed("karaoke");
        AiStemsProgress.IsVisible = true;
        AiStemsOpenOutButton.IsVisible = false;
        AiStemsStatusText.Text = $"Separating stems ({mode})...";
        BeginGlobalActivity($"AI Studio separating stems for {Path.GetFileName(filePath)}...");
        OnRawOutputReceived(this, $"[AI Studio] Separating vocals/instrumental ({mode}) for: {filePath}");

        try
        {
            var outputs = await _client.SeparateStemsLocalFileAsync(
                filePath: filePath,
                mode: mode,
                outputDirectory: Path.GetDirectoryName(filePath));

            _lastAiStemsOutputPath = outputs.Values.FirstOrDefault() ?? filePath;
            AiStemsOpenOutButton.IsVisible = true;
            AiStemsStatusText.Text = $"Saved {outputs.Count} stem(s): {string.Join(", ", outputs.Values.Select(Path.GetFileName))}";
            OnRawOutputReceived(this, $"[Complete] Stem separation finished: {string.Join(", ", outputs.Values.Select(Path.GetFileName))}");
            GlobalStatusText.Text = "Vocal / Instrumental separation complete!";
        }
        catch (Exception ex)
        {
            AiStemsStatusText.Text = ex.Message;
            OnRawOutputReceived(this, $"[Error] Stem separation failed: {ex.Message}");
            GlobalStatusText.Text = $"Stem separation failed: {ex.Message}";
        }
        finally
        {
            AiStemsRunButton.IsEnabled = true;
            AiStemsProgress.IsVisible = false;
            EndGlobalActivity();
        }
    }

    private void AiStemsOpenOutButton_Click(object? sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_lastAiStemsOutputPath))
            PlatformUtils.OpenFolder(_lastAiStemsOutputPath);
    }

    private async void ShrinkBrowseButton_Click(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;
        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Select video file to shrink",
            AllowMultiple = false,
        });
        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
            ShrinkFileBox.Text = path;
    }

    private async void ShrinkRunButton_Click(object? sender, RoutedEventArgs e)
    {
        var filePath = ShrinkFileBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            ShrinkStatusText.Text = "Please select a valid local video file first.";
            return;
        }

        string targetSpec = ShrinkPresetCombo.SelectedIndex switch
        {
            0 => "discord_10mb",
            1 => "whatsapp_16mb",
            2 => "email_20mb",
            3 => "discord_25mb",
            _ => !string.IsNullOrWhiteSpace(ShrinkCustomMbBox.Text) ? $"{ShrinkCustomMbBox.Text.Trim()}M" : "discord_10mb",
        };

        ShrinkRunButton.IsEnabled = false;
        PlatformUtils.RecordFeatureUsed("shrink_studio");
        ShrinkProgress.IsVisible = true;
        ShrinkOpenOutButton.IsVisible = false;
        ShrinkStatusText.Text = $"Shrinking video to fit {targetSpec}...";
        BeginGlobalActivity($"Shrinking video ({targetSpec})...");

        try
        {
            var saved = await _client.ShrinkLocalFileAsync(filePath, targetSpec: targetSpec);
            _lastShrinkOutputPath = saved;
            var sizeStr = File.Exists(saved) ? PlatformUtils.FormatBytes(new FileInfo(saved).Length) : "";
            ShrinkOpenOutButton.IsVisible = true;
            ShrinkStatusText.Text = $"Saved {Path.GetFileName(saved)} ({sizeStr})";
            OnRawOutputReceived(this, $"[Shrink Studio] Saved: {saved} ({sizeStr})");
            GlobalStatusText.Text = $"Video shrunk: {Path.GetFileName(saved)}";
        }
        catch (Exception ex)
        {
            ShrinkStatusText.Text = ex.Message;
            OnRawOutputReceived(this, $"[Error] Shrink failed: {ex.Message}");
        }
        finally
        {
            ShrinkRunButton.IsEnabled = true;
            ShrinkProgress.IsVisible = false;
            EndGlobalActivity();
        }
    }

    private void ShrinkOpenOutButton_Click(object? sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_lastShrinkOutputPath))
            PlatformUtils.OpenFolder(_lastShrinkOutputPath);
    }

    private async void TrimBrowseButton_Click(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;
        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Select video or audio file to trim",
            AllowMultiple = false,
        });
        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
            TrimFileBox.Text = path;
    }

    private async void TrimRunButton_Click(object? sender, RoutedEventArgs e)
    {
        var filePath = TrimFileBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            TrimStatusText.Text = "Please select a valid local media file first.";
            return;
        }

        var startTime = TrimStartBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(startTime)) startTime = "0";
        var endTime = TrimEndBox.Text?.Trim();
        var lossless = TrimLosslessCheck.IsChecked == true;

        TrimRunButton.IsEnabled = false;
        PlatformUtils.RecordFeatureUsed("shrink_studio");
        TrimProgress.IsVisible = true;
        TrimOpenOutButton.IsVisible = false;
        TrimStatusText.Text = lossless ? "Trimming clip (lossless stream copy)..." : "Trimming clip (frame-exact re-encode)...";
        BeginGlobalActivity("Trimming local media clip...");

        try
        {
            var saved = await _client.TrimLocalFileAsync(filePath, startTime, endTime, lossless);
            _lastTrimOutputPath = saved;
            TrimOpenOutButton.IsVisible = true;
            TrimStatusText.Text = $"Saved clip: {Path.GetFileName(saved)}";
            OnRawOutputReceived(this, $"[Clip Trimmer] Saved: {saved}");
            GlobalStatusText.Text = $"Trimmed clip saved: {Path.GetFileName(saved)}";
        }
        catch (Exception ex)
        {
            TrimStatusText.Text = ex.Message;
            OnRawOutputReceived(this, $"[Error] Clip trim failed: {ex.Message}");
        }
        finally
        {
            TrimRunButton.IsEnabled = true;
            TrimProgress.IsVisible = false;
            EndGlobalActivity();
        }
    }

    private void TrimOpenOutButton_Click(object? sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_lastTrimOutputPath))
            PlatformUtils.OpenFolder(_lastTrimOutputPath);
    }

    private async void RegisterNativeHostButton_Click(object? sender, RoutedEventArgs e)
    {
        RegisterNativeHostButton.IsEnabled = false;
        GlobalStatusText.Text = "Registering Browser Native Messaging Host...";
        try
        {
            var (ok, msg) = await _client.RegisterNativeHostAsync();
            OnRawOutputReceived(this, ok ? $"[Success] {msg}" : $"[Error] {msg}");
            GlobalStatusText.Text = string.IsNullOrWhiteSpace(msg) ? (ok ? "Browser Companion registered!" : "Registration failed.") : msg;
        }
        catch (Exception ex)
        {
            OnRawOutputReceived(this, $"[Error] Native host registration failed: {ex.Message}");
            GlobalStatusText.Text = $"Registration failed: {ex.Message}";
        }
        finally
        {
            RegisterNativeHostButton.IsEnabled = true;
        }
    }

    internal void ApplyAiStudioLanguage(Func<string, string> t)
    {
        if (AiSubHeader == null) return;
        AiSubHeader.Text = t("AiSubHeader");
        AiSubSubtitle.Text = t("AiSubSubtitle");
        AiSubFileBox.Watermark = t("AiSubFileWatermark");
        AiSubBrowseButton.Content = t("AiSubBrowse");
        AiSubSourceLangLabel.Text = t("AiSubSourceLang");
        AiSubTargetLangLabel.Text = t("AiSubTargetLang");
        AiSubModelLabel.Text = t("AiSubModelEngine");
        AiSubColorThemeLabel.Text = t("AiSubColorTheme");
        AiSubOffsetLabel.Text = t("AiSubOffsetMs");
        AiSubMuxCheck.Content = t("AiSubLosslessMux");
        AiSubBurnInCheck.Content = t("AiSubBurnIn");
        AiSubCoverBoxCheck.Content = t("AiSubCoverHardcoded");
        AiSubDownloadModelButton.Content = t("AiSubDownloadModel");
        AiSubRunButton.Content = t("AiSubRun");
        AiSubOpenOutButton.Content = t("AiSubOpenOut");
    }

    private static string GetSelectedComboTag(ComboBox combo, string fallback)
    {
        if (combo?.SelectedItem is ComboBoxItem item && item.Tag is string tag && !string.IsNullOrWhiteSpace(tag))
            return tag;
        return fallback;
    }

    private void AiSubBurnInCheck_Changed(object? sender, RoutedEventArgs e)
    {
        bool burnIn = AiSubBurnInCheck.IsChecked == true;
        AiSubCoverBoxCheck.IsEnabled = burnIn;
        if (!burnIn)
            AiSubCoverBoxCheck.IsChecked = false;
    }

    private async void AiSubBrowseButton_Click(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;
        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Select video or subtitle file (.mp4, .mkv, .srt, .vtt)",
            AllowMultiple = false,
        });
        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path))
            AiSubFileBox.Text = path;
    }

    private async void AiSubDownloadModelButton_Click(object? sender, RoutedEventArgs e)
    {
        var srcLang = GetSelectedComboTag(AiSubSourceLangCombo, "en");
        var tgtLang = GetSelectedComboTag(AiSubTargetLangCombo, "ar");
        var backend = GetSelectedComboTag(AiSubModelCombo, "auto");

        AiSubDownloadModelButton.IsEnabled = false;
        AiSubRunButton.IsEnabled = false;
        AiSubProgress.IsVisible = true;
        AiSubStatusText.Text = $"Downloading / verifying offline {backend.ToUpperInvariant()} model ({srcLang}->{tgtLang})...";
        BeginGlobalActivity("Preparing offline subtitle translation model...");
        OnRawOutputReceived(this, $"[AI Subtitles] Checking offline {backend} model for {srcLang} -> {tgtLang}...");

        try
        {
            var res = await _client.DownloadSubtitleTranslationModelAsync(srcLang, tgtLang, backend);
            var modelDir = res.Outputs.Values.FirstOrDefault() ?? "";
            AiSubStatusText.Text = $"Offline model ready: {res.ModelId}";
            OnRawOutputReceived(this, $"[Success] Offline translation model ready ({res.ModelId}): {modelDir}");
            GlobalStatusText.Text = $"Offline model ready: {res.ModelId}";
        }
        catch (Exception ex)
        {
            AiSubStatusText.Text = ex.Message;
            OnRawOutputReceived(this, $"[Error] Model download failed: {ex.Message}");
            GlobalStatusText.Text = $"Model download failed: {ex.Message}";
        }
        finally
        {
            AiSubDownloadModelButton.IsEnabled = true;
            AiSubRunButton.IsEnabled = true;
            AiSubProgress.IsVisible = false;
            EndGlobalActivity();
        }
    }

    private async void AiSubRunButton_Click(object? sender, RoutedEventArgs e)
    {
        var filePath = AiSubFileBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            AiSubStatusText.Text = "Please select a valid local video or subtitle file first.";
            return;
        }

        var srcLang = GetSelectedComboTag(AiSubSourceLangCombo, "en");
        var tgtLang = GetSelectedComboTag(AiSubTargetLangCombo, "ar");
        var backend = GetSelectedComboTag(AiSubModelCombo, "auto");
        var colorTheme = GetSelectedComboTag(AiSubColorThemeCombo, "vibrant");
        int offsetMs = int.TryParse(AiSubOffsetBox.Text?.Trim(), out var parsedOffset) ? parsedOffset : 0;
        bool muxVideo = AiSubMuxCheck.IsChecked == true;
        bool burnIn = AiSubBurnInCheck.IsChecked == true;
        bool coverHardcoded = AiSubCoverBoxCheck.IsChecked == true;

        AiSubRunButton.IsEnabled = false;
        AiSubDownloadModelButton.IsEnabled = false;
        AiSubProgress.IsVisible = true;
        AiSubOpenOutButton.IsVisible = false;
        PlatformUtils.RecordFeatureUsed("ai_subtitles");
        AiSubStatusText.Text = $"Translating subtitles ({srcLang} -> {tgtLang}, {colorTheme})...";
        BeginGlobalActivity($"Translating & aligning subtitles ({tgtLang})...");
        OnRawOutputReceived(this, $"[AI Subtitles] Starting offline subtitle pipeline: {filePath} -> {tgtLang} (theme={colorTheme}, mux={muxVideo}, burnIn={burnIn})");

        try
        {
            var res = await _client.TranslateVideoSubtitlesAsync(
                filePath: filePath,
                sourceLang: srcLang,
                targetLang: tgtLang,
                modelBackend: backend,
                colorTheme: colorTheme,
                offsetMs: offsetMs,
                burnIn: burnIn,
                coverHardcoded: coverHardcoded,
                muxIntoVideo: muxVideo || burnIn,
                outputDirectory: Path.GetDirectoryName(filePath));

            _lastAiSubOutputPath = res.Outputs.TryGetValue("video", out var vidPath) ? vidPath : (res.Outputs.Values.FirstOrDefault() ?? filePath);
            AiSubOpenOutButton.IsVisible = true;
            AiSubStatusText.Text = $"Done ({res.CueCount} cues, {res.MuxMode}): {Path.GetFileName(_lastAiSubOutputPath)}";
            OnRawOutputReceived(this, $"[Complete] Subtitles translated ({res.Backend}: {res.ModelId}), old tracks stripped, saved: {_lastAiSubOutputPath}");
            GlobalStatusText.Text = $"Translated {res.CueCount} cues -> {Path.GetFileName(_lastAiSubOutputPath)}";
        }
        catch (Exception ex)
        {
            AiSubStatusText.Text = ex.Message;
            OnRawOutputReceived(this, $"[Error] Subtitle translation failed: {ex.Message}");
            GlobalStatusText.Text = $"Subtitle translation failed: {ex.Message}";
        }
        finally
        {
            AiSubRunButton.IsEnabled = true;
            AiSubDownloadModelButton.IsEnabled = true;
            AiSubProgress.IsVisible = false;
            EndGlobalActivity();
        }
    }

    private void AiSubOpenOutButton_Click(object? sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_lastAiSubOutputPath))
            PlatformUtils.OpenFolder(_lastAiSubOutputPath);
    }
}
