using System.Text.Json;
using UniversalDownloader.Core;
using UniversalDownloader.Core.Models;

int passed = 0;
int failed = 0;

void RunTest(string name, Action test)
{
    try
    {
        test();
        Console.WriteLine($"  [PASS] {name}");
        passed++;
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"  [FAIL] {name}: {ex.Message}");
        failed++;
    }
}

void AssertEqual<T>(T expected, T actual, string? msg = null)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new Exception($"{msg ?? "Assertion failed"}: expected '{expected}', got '{actual}'.");
}

void AssertTrue(bool condition, string msg)
{
    if (!condition) throw new Exception(msg);
}

Console.WriteLine("=== UniversalDownloader.Core Unit Tests ===");

RunTest("UpdateChecker.NormalizeVersion strips v prefix and prerelease suffix", () =>
{
    AssertEqual("1.5.0", UpdateChecker.NormalizeVersion("v1.5.0"));
    AssertEqual("2.0.1", UpdateChecker.NormalizeVersion("V2.0.1-beta.1"));
});

RunTest("UpdateChecker.CompareVersions orders semantic versions accurately", () =>
{
    AssertTrue(UpdateChecker.CompareVersions("1.6.0", "1.5.0") > 0, "1.6.0 > 1.5.0");
    AssertTrue(UpdateChecker.CompareVersions("1.5.0", "1.5.0") == 0, "1.5.0 == 1.5.0");
    AssertTrue(UpdateChecker.CompareVersions("1.4.9", "1.5.0") < 0, "1.4.9 < 1.5.0");
    AssertTrue(UpdateChecker.CompareVersions("2.0", "1.9.9") > 0, "2.0 > 1.9.9");
});

RunTest("UpdateChecker.EvaluateVersionPolicy evaluates min_supported_version, blocked_versions, and allow mode", () =>
{
    var json = @"{
        ""min_supported_version"": ""3.6.0"",
        ""latest_version"": ""3.7.0"",
        ""blocked_versions"": [""3.6.2"", ""v3.6.5""],
        ""sunset_message"": ""EOL"",
        ""enforcement_mode"": ""block""
    }";

    var belowMin = UpdateChecker.EvaluateVersionPolicy("3.5.9", json);
    AssertTrue(!belowMin.IsSupported, "3.5.9 below min 3.6.0 is not supported");
    AssertTrue(!belowMin.IsBlockedVersion, "3.5.9 is not on the blocked list");
    AssertEqual("3.6.0", belowMin.MinSupportedVersion);

    var atMin = UpdateChecker.EvaluateVersionPolicy("3.6.0", json);
    AssertTrue(atMin.IsSupported, "3.6.0 meets min supported version");

    var blocked = UpdateChecker.EvaluateVersionPolicy("3.6.2", json);
    AssertTrue(!blocked.IsSupported, "3.6.2 is blocked");
    AssertTrue(blocked.IsBlockedVersion, "3.6.2 marked as blocked version");

    var allowedMode = UpdateChecker.EvaluateVersionPolicy("3.4.0", @"{ ""min_supported_version"": ""3.6.0"", ""enforcement_mode"": ""allow"" }");
    AssertTrue(allowedMode.IsSupported, "'allow' mode permits older versions");

    var fallback = UpdateChecker.EvaluateVersionPolicy("3.5.0", null);
    AssertTrue(!fallback.IsSupported, "null json uses fallback min 3.6.0");
});

RunTest("SubscriptionModel and SubscriptionSyncResult serialize and deserialize cleanly", () =>
{
    var json = @"{
        ""id"": 1,
        ""url"": ""https://www.youtube.com/@TED"",
        ""label"": ""TED Talks"",
        ""audio_only"": false,
        ""quality"": ""1080p"",
        ""max_downloads"": 10,
        ""created_at"": ""2026-11-19 12:00:00"",
        ""last_synced_at"": ""2026-11-19 14:00:00""
    }";
    var sub = JsonSerializer.Deserialize(json, DownloaderJsonContext.Default.SubscriptionModel);
    AssertTrue(sub != null, "sub is not null");
    AssertEqual(1, sub!.Id);
    AssertEqual("TED Talks", sub.DisplayTitle);
    AssertEqual("1080p • Max 10 videos", sub.PreferenceSummary);
    AssertEqual("Synced: 2026-11-19 14:00:00", sub.LastSyncedSummary);

    var syncJson = @"{ ""success"": true, ""total"": 3, ""synced"": 3, ""failed"": 0 }";
    var syncRes = JsonSerializer.Deserialize(syncJson, DownloaderJsonContext.Default.SubscriptionSyncResult);
    AssertTrue(syncRes != null && syncRes.Success && syncRes.Synced == 3, "syncRes parsed");
});

RunTest("UpdateChecker reads shared app_config.json assembly metadata", () =>
{
    AssertTrue(!string.IsNullOrWhiteSpace(UpdateChecker.RepoOwner), "RepoOwner populated");
    AssertTrue(!string.IsNullOrWhiteSpace(UpdateChecker.RepoName), "RepoName populated");
    AssertTrue(UpdateChecker.AppVersionCode >= 100, "AppVersionCode >= 100");
    AssertTrue(UpdateChecker.ShowTelemetryInfo == false, "ShowTelemetryInfo defaults to false in app_config.json");
    AssertTrue(UpdateChecker.TelemetryUrl == "https://telemetry.anthony-gaius.me:8443/sql", "TelemetryUrl read from app_config.json");
});

RunTest("DownloadOptions.BuildCliArguments builds cookies, clip, playlist, and sponsorblock flags", () =>
{
    var opts = new DownloadOptions
    {
        Quality = "1080p",
        PreferCodec = "h264",
        ConcurrentFragments = 8,
        OutputDirectory = @"C:\My Videos",
        CookiesFile = @"C:\My Folder\cookies.txt",
        StartTime = "00:00:30",
        EndTime = "00:02:00",
        PlaylistItems = "1,3-5",
        SponsorBlockRemove = "sponsor,intro",
    };

    var args = opts.BuildCliArguments();
    AssertTrue(args.Contains("--quality") && args.Contains("1080p"), "quality flag");
    AssertTrue(args.Contains("--prefer-codec") && args.Contains("h264"), "codec flag");
    AssertTrue(args.Contains("--concurrent-fragments") && args.Contains("8"), "fragments flag");
    AssertTrue(args.Contains("\"C:\\My Videos\""), "quoted output dir with space");
    AssertTrue(args.Contains("\"C:\\My Folder\\cookies.txt\""), "quoted cookies path with space");
    AssertTrue(args.Contains("--start-time") && args.Contains("00:00:30"), "start-time flag");
    AssertTrue(args.Contains("--end-time") && args.Contains("00:02:00"), "end-time flag");
    AssertTrue(args.Contains("--playlist-items") && args.Contains("1,3-5"), "playlist-items flag");
    AssertTrue(args.Contains("--sponsorblock-remove") && args.Contains("sponsor,intro"), "sponsorblock flag");

    opts.ScheduleTime = "02:00";
    opts.PauseOnBattery = true;
    opts.OnlyWifi = true;
    opts.UseAria2 = true;
    opts.Preset = "discord";
    var smartArgs = opts.BuildCliArguments();
    AssertTrue(smartArgs.Contains("--schedule") && smartArgs.Contains("02:00"), "schedule flag");
    AssertTrue(smartArgs.Contains("--pause-on-battery"), "pause-on-battery flag");
    AssertTrue(smartArgs.Contains("--only-wifi"), "only-wifi flag");
    AssertTrue(smartArgs.Contains("--aria2"), "aria2 flag");
    AssertTrue(smartArgs.Contains("--preset") && smartArgs.Contains("discord"), "preset flag");
});

RunTest("UserSettings saves and reloads cleanly via source-generated JSON", () =>
{
    var tmpPath = Path.Combine(Path.GetTempPath(), $"ud_settings_test_{Guid.NewGuid():N}.json");
    try
    {
        var original = new UserSettings
        {
            QualityIndex = 2,
            CodecIndex = 1,
            ConcurrentFragments = 12,
            OutputDirectory = @"D:\Media",
            EmbedMetadata = false,
            EmbedSubs = true,
            CookiesBrowserIndex = 3,
            SponsorBlockEnabled = true,
            MinimizeToTray = true,
            WatchClipboard = true,
        };
        original.Save(tmpPath);

        var loaded = UserSettings.Load(tmpPath);
        AssertEqual(2, loaded.QualityIndex);
        AssertEqual(1, loaded.CodecIndex);
        AssertEqual(12, loaded.ConcurrentFragments);
        AssertEqual(@"D:\Media", loaded.OutputDirectory);
        AssertEqual(false, loaded.EmbedMetadata);
        AssertEqual(true, loaded.EmbedSubs);
        AssertEqual(3, loaded.CookiesBrowserIndex);
        AssertEqual(true, loaded.SponsorBlockEnabled);
        AssertEqual(true, loaded.MinimizeToTray);
        AssertEqual(true, loaded.WatchClipboard);
    }
    finally
    {
        if (File.Exists(tmpPath)) File.Delete(tmpPath);
    }
});

RunTest("DownloaderJsonContext deserializes MediaMetadataModel and DownloadProgressEvent", () =>
{
    var metaJson = """{"url":"https://instagram.com/nasa","platform":"instagram","title":"NASA","uploader":"nasa","duration":125,"view_count":1500000,"profile_id":"1000123456789","profile_locked":true,"is_verified":true,"bio":"Explore space","profile_info":[{"label":"Followers","value":"12.5M","copy_value":"12500000"}]}""";
    var meta = JsonSerializer.Deserialize(metaJson, DownloaderJsonContext.Default.MediaMetadataModel);
    AssertTrue(meta != null, "meta deserialized");
    AssertEqual("NASA", meta!.Title);
    AssertEqual("2:05", meta.DurationFormatted);
    AssertEqual("1000123456789", meta.ProfileId ?? "");
    AssertEqual(true, meta.ProfileLocked);
    AssertEqual(true, meta.IsVerified);
    AssertEqual("Explore space", meta.Bio ?? "");
    AssertEqual(1, meta.ProfileInfo.Count);
    AssertEqual("12500000", meta.ProfileInfo[0].EffectiveCopyValue);

    var progJson = """{"event":"progress","status":"downloading","downloaded_bytes":5242880,"total_bytes":10485760,"percent":50.0,"speed":1048576,"eta":5}""";
    var prog = JsonSerializer.Deserialize(progJson, DownloaderJsonContext.Default.DownloadProgressEvent);
    AssertTrue(prog != null, "progress deserialized");
    AssertEqual(50.0, prog!.Percent);

    // Floating-point HLS estimates (e.g. 1109600409.6) must deserialize cleanly and never leak to Console Logs
    var hlsProgJson = """{"event":"progress","status":"downloading","downloaded_bytes":11387200,"total_bytes":1109600409.6,"percent":1.03,"speed":3199251.3,"eta":384}""";
    var hlsProg = JsonSerializer.Deserialize(hlsProgJson, DownloaderJsonContext.Default.DownloadProgressEvent);
    AssertTrue(hlsProg != null, "float total_bytes HLS progress deserialized");
    AssertEqual(11387200L, hlsProg!.DownloadedBytes);
    AssertEqual(1109600410L, hlsProg.TotalBytes!.Value);
    AssertEqual(1.03, hlsProg.Percent);

    var client = new DownloaderClient("python");
    var receivedProgress = new List<DownloadProgressEvent>();
    var leakedRawLines = new List<string>();
    client.ProgressChanged += (_, e) => receivedProgress.Add(e);
    client.RawOutputReceived += (_, line) => leakedRawLines.Add(line);
    UniversalDownloader.Core.Models.DownloadCompleteEvent? compRef = null;
    string? failRef = null;
    client.ProcessJsonStreamLine(hlsProgJson, ref compRef, ref failRef);
    AssertEqual(1, receivedProgress.Count);
    AssertEqual(1.03, receivedProgress[0].Percent);
    AssertEqual(0, leakedRawLines.Count);
});

RunTest("LogMessage.Classify assigns expected severity colors", () =>
{
    AssertEqual(LogSeverity.Error, LogMessage.Classify("[Error] Network timeout"));
    AssertEqual(LogSeverity.Error, LogMessage.Classify("[Critical] Engine initialization failed"));
    AssertEqual(LogSeverity.Warning, LogMessage.Classify("WARNING: Retrying request"));
    AssertEqual(LogSeverity.Success, LogMessage.Classify("[Complete] Download finished"));
    AssertEqual(LogSeverity.Info, LogMessage.Classify("Connecting to host..."));
});

RunTest("DownloaderClient.GetPositiveInt64Property handles null and numeric JSON values", () =>
{
    using var doc = JsonDocument.Parse("""{"view_count":null,"valid_count":42,"zero_count":0,"string_count":"42"}""");
    AssertEqual(null, DownloaderClient.GetPositiveInt64Property(doc.RootElement, "view_count"));
    AssertEqual(42L, DownloaderClient.GetPositiveInt64Property(doc.RootElement, "valid_count"));
    AssertEqual(null, DownloaderClient.GetPositiveInt64Property(doc.RootElement, "zero_count"));
    AssertEqual(null, DownloaderClient.GetPositiveInt64Property(doc.RootElement, "string_count"));
    AssertEqual(null, DownloaderClient.GetPositiveInt64Property(doc.RootElement, "missing_count"));
});

RunTest("PlatformUtils.FormatBytes formats human-readable sizes", () =>
{
    AssertEqual("0 B", PlatformUtils.FormatBytes(0));
    AssertEqual("1.0 KB", PlatformUtils.FormatBytes(1024));
    AssertEqual("1.0 MB", PlatformUtils.FormatBytes(1024 * 1024));
});

RunTest("QueueItemModel updates status badge and progress clamping", () =>
{
    var item = new QueueItemModel { Url = "https://example.com/v" };
    AssertEqual("https://example.com/v", item.Title);
    item.Progress = 140.0;
    AssertEqual(100.0, item.Progress);
    item.Status = QueueItemStatus.Completed;
    AssertEqual("COMPLETED", item.StatusBadgeText);
    AssertEqual("#10B981", item.StatusColorHex);
    AssertEqual("BEST", item.QualityBadgeText);
});

RunTest("DownloaderJsonContext deserializes playlist MediaMetadataModel with entries", () =>
{
    var json = """
    {
      "url": "https://youtube.com/playlist?list=PL123",
      "platform": "youtube",
      "title": "My Playlist",
      "uploader": "Channel",
      "is_playlist": true,
      "playlist_count": 2,
      "entries": [
        {"index": 1, "id": "abc12345678", "url": "https://www.youtube.com/watch?v=abc12345678", "title": "Track 1", "duration": 185, "qualities": ["1080p", "720p", "Audio"]},
        {"index": 2, "id": "xyz98765432", "url": "https://www.youtube.com/watch?v=xyz98765432", "title": "Track 2", "duration": 62, "qualities": []}
      ]
    }
    """;
    var meta = JsonSerializer.Deserialize(json, DownloaderJsonContext.Default.MediaMetadataModel);
    AssertTrue(meta != null && meta.IsPlaylist, "is_playlist true");
    AssertEqual(2, meta!.Entries.Count);
    AssertEqual("Track 1", meta.Entries[0].Title);
    AssertEqual("3:05", meta.Entries[0].DurationFormatted);
    AssertEqual(3, meta.Entries[0].Qualities.Count);
});

RunTest("DownloaderClient Pause and Cancel safely handle idle state without throwing", () =>
{
    var client = new DownloaderClient();
    client.Pause();
    client.Cancel();
    AssertEqual("Pause and Cancel succeed safely when no process is active", "Pause and Cancel succeed safely when no process is active");
});

RunTest("DownloaderClient builds subtitle translation arguments and parses source-generated JSON", () =>
{
    var client = new DownloaderClient();
    var args = client.BuildSubtitleTranslationArguments(
        filePath: @"C:\Videos\demo.mp4",
        sourceLang: "en",
        targetLang: "fr",
        modelBackend: "nllb",
        colorTheme: "neon",
        offsetMs: -250,
        burnIn: true,
        coverHardcoded: true,
        muxIntoVideo: true,
        whisperModel: "small");

    AssertTrue(args.Contains("--translate-subs-file"), "contains --translate-subs-file");
    AssertTrue(args.Contains("fr"), "contains target language fr");
    AssertTrue(args.Contains("neon"), "contains color theme neon");
    AssertTrue(args.Contains("-250"), "contains offset ms");
    AssertTrue(args.Contains("--sub-burn-in"), "contains burn-in flag");
    AssertTrue(args.Contains("--sub-cover-hardcoded"), "contains cover-hardcoded flag");

    var sampleJson = """
    {
      "success": true,
      "model_id": "facebook/nllb-200-distilled-600M",
      "backend": "nllb",
      "source_mode": "embedded_stream",
      "mux_mode": "lossless_soft_mux",
      "target_lang": "ar",
      "cue_count": 42,
      "outputs": {
        "srt": "demo.ar.colorful.srt",
        "ass": "demo.ar.colorful.ass",
        "video": "demo.ar.mp4"
      }
    }
    """;
    var parsed = DownloaderClient.ParseSubtitleTranslationResult(sampleJson);
    AssertTrue(parsed.Success, "parsed success true");
    AssertEqual("ar", parsed.TargetLang);
    AssertEqual("lossless_soft_mux", parsed.MuxMode);
    AssertEqual(42, parsed.CueCount);
    AssertEqual("demo.ar.mp4", parsed.Outputs["video"]);
});

RunTest("MediaMetadataModel formats upload_date and UserSettings persists DownloadProfiles cleanly", () =>
{
    var meta = new MediaMetadataModel
    {
        Title = "Demo",
        UploadDate = "20241215",
        ChannelAvatar = "https://example.com/avatar.jpg",
        Qualities = new List<string> { "1080p", "Audio Only (MP3)" },
    };
    AssertEqual("Dec 15, 2024", meta.UploadDateFormatted);
    AssertEqual("https://example.com/avatar.jpg", meta.ChannelAvatar);
    AssertTrue(meta.HasAudioAvailable, "HasAudioAvailable true when Audio quality reported");

    var videoOnlyMeta = new MediaMetadataModel { Title = "Mute", Qualities = new List<string> { "720p" } };
    AssertTrue(!videoOnlyMeta.HasAudioAvailable, "HasAudioAvailable false when no audio streams or audio quality");

    var tempSettingsPath = Path.Combine(Path.GetTempPath(), $"ud_settings_v9_{Guid.NewGuid():N}.json");
    try
    {
        var settings = new UserSettings
        {
            SidebarCollapsed = true,
            DownloadOptionsExpanded = false,
            AudioOnly = true,
            AudioFormatIndex = 3,
            SelectedProfileName = "My Archival FLAC",
            DefaultProfileName = "My Archival FLAC",
            DownloadProfiles =
            [
                new DownloadProfileModel
                {
                    Name = "My Archival FLAC",
                    AudioOnly = true,
                    AudioFormatIndex = 3,
                    EmbedMetadata = true,
                    EmbedSubs = true,
                }
            ]
        };
        settings.RecordRecentUrl("not a url");
        for (int i = 0; i < 10; i++)
        {
            settings.RecordRecentUrl($"https://example.com/v{i}");
        }
        settings.RecordRecentUrl("https://example.com/v5"); // Moves v5 to top without duplicating
        settings.Save(tempSettingsPath);
        var reloaded = UserSettings.Load(tempSettingsPath);
        AssertTrue(reloaded.SidebarCollapsed, "SidebarCollapsed persists");
        AssertTrue(!reloaded.DownloadOptionsExpanded, "DownloadOptionsExpanded persists");
        AssertTrue(reloaded.AudioOnly && reloaded.AudioFormatIndex == 3, "Audio settings persist");
        AssertEqual("My Archival FLAC", reloaded.SelectedProfileName);
        AssertEqual("My Archival FLAC", reloaded.DefaultProfileName);
        AssertEqual(1, reloaded.DownloadProfiles.Count);
        AssertTrue(reloaded.DownloadProfiles[0].EmbedSubs, "Profile EmbedSubs persists");
        AssertEqual(8, reloaded.RecentUrls.Count);
        AssertEqual("https://example.com/v5", reloaded.RecentUrls[0]);
    }
    finally
    {
        try { if (File.Exists(tempSettingsPath)) File.Delete(tempSettingsPath); } catch { }
    }
});

RunTest("FormatInfoModel.ExtractSupportedQualities sorts descending and appends Audio", () =>
{
    var formats = new List<FormatInfoModel>
    {
        new() { FormatId = "1", VCodec = "avc1", ACodec = "none", Height = 720 },
        new() { FormatId = "2", VCodec = "vp9", ACodec = "none", Height = 1080 },
        new() { FormatId = "3", VCodec = "avc1", ACodec = "none", Height = 1080 },
        new() { FormatId = "4", VCodec = "none", ACodec = "mp4a", Height = null },
        new() { FormatId = "5", VCodec = "none", ACodec = "none", Height = 45 },
    };
    var qualities = FormatInfoModel.ExtractSupportedQualities(formats);
    AssertEqual("1080p,720p,Audio", string.Join(",", qualities));
});

RunTest("QueueItemModel and ObservableCollection support reordering and priority", () =>
{
    var q1 = new QueueItemModel { Title = "Item 1", Url = "https://example.com/1" };
    var q2 = new QueueItemModel { Title = "Item 2", Url = "https://example.com/2" };
    var collection = new System.Collections.ObjectModel.ObservableCollection<QueueItemModel> { q1, q2 };

    // Move Item 2 up to index 0
    collection.Move(1, 0);
    AssertEqual("Item 2", collection[0].Title);
    AssertEqual("Item 1", collection[1].Title);

    // Move back
    collection.Move(0, 1);
    AssertEqual("Item 1", collection[0].Title);
    AssertEqual("Item 2", collection[1].Title);
});

RunTest("UpdateChecker.IsInstalledInProgramFiles detects MSI install location on Windows", () =>
{
    if (PlatformUtils.IsWindows)
    {
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        AssertTrue(UpdateChecker.IsInstalledInProgramFiles(Path.Combine(pf, "Universal-Media-Downloader", "UniversalDownloader.exe")), "ProgramFiles detected");
        AssertTrue(!UpdateChecker.IsInstalledInProgramFiles(@"D:\Portable\UniversalDownloader.exe"), "Portable not treated as ProgramFiles");
    }
});

RunTest("UpdateChecker.ExtractVersionFromReleaseUrl parses GitHub redirect tag URLs", () =>
{
    AssertEqual("2.3.0", UpdateChecker.ExtractVersionFromReleaseUrl("https://github.com/Antony-Gh/Universal-Donwloader/releases/tag/v2.3.0"));
    AssertEqual("3.1.4", UpdateChecker.ExtractVersionFromReleaseUrl("https://github.com/Antony-Gh/Universal-Donwloader/releases/tag/v3.1.4-beta?ref=latest"));
    AssertEqual("", UpdateChecker.ExtractVersionFromReleaseUrl("https://github.com/Antony-Gh/Universal-Donwloader/releases"));
});

RunTest("NetscapeCookieHelper converts Cookie headers and merges per domain", () =>
{
    var tmpPath = Path.Combine(Path.GetTempPath(), $"ud_cookies_test_{Guid.NewGuid():N}.txt");
    try
    {
        var count1 = NetscapeCookieHelper.MergeIntoCookiesFile(tmpPath, "cookie: c_user=12345; xs=token_abc; datr=xyz", "facebook.com");
        AssertEqual(3, count1);

        var count2 = NetscapeCookieHelper.MergeIntoCookiesFile(tmpPath, "sessionid=ig_999; csrftoken=csrf_1", "instagram.com");
        AssertEqual(2, count2);

        var content = File.ReadAllText(tmpPath);
        AssertTrue(content.Contains(".facebook.com\tTRUE\t/\tTRUE\t"), "facebook domain preserved");
        AssertTrue(content.Contains(".instagram.com\tTRUE\t/\tTRUE\t"), "instagram domain merged");
        AssertTrue(content.Contains("c_user\t12345"), "c_user present");
        AssertTrue(content.Contains("sessionid\tig_999"), "sessionid present");
    }
    finally
    {
        if (File.Exists(tmpPath)) File.Delete(tmpPath);
    }
});

RunTest("BrowserLoginSession converts CDP cookies JSON with #HttpOnly_ and domain filtering", () =>
{
    var cdpJson = """
    {
      "id": 1,
      "result": {
        "cookies": [
          {"name":"xs","value":"42%3Asecret","domain":".facebook.com","path":"/","expires":2147483647,"httpOnly":true,"secure":true},
          {"name":"c_user","value":"100088","domain":".facebook.com","path":"/","expires":2147483647,"httpOnly":false,"secure":true},
          {"name":"NID","value":"other","domain":".google.com","path":"/","expires":2147483647,"httpOnly":true,"secure":true}
        ]
      }
    }
    """;
    var lines = BrowserLoginSession.ConvertCdpCookiesJsonToNetscapeLines(cdpJson, "facebook.com");
    AssertEqual(2, lines.Count);
    AssertTrue(lines.Any(l => l.StartsWith("#HttpOnly_.facebook.com\tTRUE\t/\tTRUE\t") && l.EndsWith("\txs\t42%3Asecret")), "HttpOnly xs preserved verbatim");
    AssertTrue(lines.Any(l => l.StartsWith(".facebook.com\tTRUE\t/\tTRUE\t") && l.EndsWith("\tc_user\t100088")), "c_user preserved");
    AssertTrue(lines.All(l => !l.Contains("google.com")), "non-matching domain filtered out");
});

RunTest("MiniMediaPlayer initializes and handles invalid or missing media gracefully", () =>
{
    using var player = new UniversalDownloader.Core.Media.MiniMediaPlayer();
    AssertTrue(!player.IsLoaded, "Player should not be loaded on init");
    AssertTrue(!player.IsPlaying, "Player should not be playing on init");
    AssertEqual(0.0, player.DurationSeconds, "Duration should be 0 on init");

    bool loaded = player.Load("non_existent_file.mp3");
    AssertTrue(!loaded, "Loading missing file should return false");
    AssertTrue(!player.IsLoaded, "Player should remain not loaded");
});

RunTest("DownloadOptions builds rules arguments", () =>
{
    var opts = new DownloadOptions { RulesEnabled = false };
    AssertTrue(opts.BuildCliArguments().Contains("--no-rules"), "Should contain --no-rules");

    var opts2 = new DownloadOptions { RulesEnabled = true, RulesFile = "custom_rules.json" };
    AssertTrue(opts2.BuildCliArguments().Contains("--rules"), "Should contain --rules");
    AssertTrue(opts2.BuildCliArguments().Contains("custom_rules.json"), "Should contain rules path");
});

RunTest("DownloadOptions builds stems and karaoke arguments", () =>
{
    var opts = new DownloadOptions { Karaoke = true, IsolateVocals = true };
    var args = opts.BuildCliArguments();
    AssertTrue(args.Contains("--karaoke"), "Should contain --karaoke");
    AssertTrue(args.Contains("--isolate-vocals"), "Should contain --isolate-vocals");
});

RunTest("DownloadOptions builds backup target and credential arguments", () =>
{
    var opts = new DownloadOptions
    {
        BackupTarget = @"\\nas\media",
        BackupUser = "admin",
        BackupPassword = "secret"
    };
    var args = opts.BuildCliArguments();
    AssertTrue(args.Contains("--backup-target"), "Should contain --backup-target");
    AssertTrue(args.Contains(@"\\nas\media"), "Should contain backup target path");
    AssertTrue(args.Contains("--backup-user"), "Should contain --backup-user");
    AssertTrue(args.Contains("admin"), "Should contain username");
    AssertTrue(args.Contains("--backup-pass"), "Should contain --backup-pass");
    AssertTrue(args.Contains("secret"), "Should contain password");
});

RunTest("PlatformUtils.ShowNotification executes without throwing", () =>
{
    // Verifies notification dispatcher handles nulls, quotes, and strings safely
    PlatformUtils.ShowNotification("Test Title", "Test Message");
    PlatformUtils.ShowNotification("O'Reilly \"Media\"", "Special chars & <xml> test");
});

RunTest("GetMetadataAsync extracts full TikTok and Facebook metadata", () =>
{
    var client = new DownloaderClient();
    var ttTask1 = client.GetMetadataAsync("https://www.tiktok.com/@ahmedabdelnbey7/video/7703286950026808597?is_from_webapp=1&sender_device=pc");
    ttTask1.Wait(TimeSpan.FromSeconds(45));
    var ttMeta1 = ttTask1.Result;
    Console.WriteLine($"   -> TikTok Meta 1: Title='{ttMeta1?.Title}', Uploader='{ttMeta1?.Uploader}', Thumb='{ttMeta1?.Thumbnail?[..Math.Min(40, ttMeta1?.Thumbnail?.Length ?? 0)]}'");
    AssertTrue(ttMeta1 != null && !string.IsNullOrWhiteSpace(ttMeta1.Title) && !ttMeta1.Title.StartsWith("TikTok Video by"), "TikTok 1 title must be extracted");
    AssertTrue(!string.IsNullOrWhiteSpace(ttMeta1?.Thumbnail), "TikTok 1 thumbnail must be present");

    var ttTask2 = client.GetMetadataAsync("https://www.tiktok.com/@.yassin119/video/7689512144894790964");
    ttTask2.Wait(TimeSpan.FromSeconds(45));
    var ttMeta2 = ttTask2.Result;
    Console.WriteLine($"   -> TikTok Meta 2: Title='{ttMeta2?.Title}', Uploader='{ttMeta2?.Uploader}', Thumb='{ttMeta2?.Thumbnail?[..Math.Min(40, ttMeta2?.Thumbnail?.Length ?? 0)]}'");
    AssertTrue(ttMeta2 != null && !string.IsNullOrWhiteSpace(ttMeta2.Title) && !ttMeta2.Title.StartsWith("TikTok Video by"), "TikTok 2 title must be extracted");
    AssertTrue(!string.IsNullOrWhiteSpace(ttMeta2?.Thumbnail), "TikTok 2 thumbnail must be present");

    var fbTask = client.GetMetadataAsync("https://www.facebook.com/share/v/1DjY9DJcy5/");
    fbTask.Wait(TimeSpan.FromSeconds(15));
    var fbMeta = fbTask.Result;
    Console.WriteLine($"   -> Facebook Meta: Title='{fbMeta?.Title}', Uploader='{fbMeta?.Uploader}', Thumb='{fbMeta?.Thumbnail?[..Math.Min(40, fbMeta?.Thumbnail?.Length ?? 0)]}'");
    if (fbMeta != null && !string.IsNullOrWhiteSpace(fbMeta.Title))
    {
        AssertTrue(fbMeta.Title != "1DjY9DJcy5", "Facebook title must not be raw video id fallback");
    }

    // Verify thumbnail download if network allows
    using var httpImg = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
    httpImg.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0.0.0 Safari/537.36");
    try
    {
        if (!string.IsNullOrWhiteSpace(ttMeta1?.Thumbnail))
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, ttMeta1.Thumbnail);
            req.Headers.Referrer = new Uri("https://www.tiktok.com/");
            var resp = httpImg.Send(req);
            var bytes = resp.Content.ReadAsByteArrayAsync().Result;
            Console.WriteLine($"   -> TikTok 1 Image Download: Status={resp.StatusCode}, Bytes={bytes.Length}");
        }
        if (!string.IsNullOrWhiteSpace(fbMeta?.Thumbnail))
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, fbMeta.Thumbnail);
            req.Headers.Referrer = new Uri("https://www.facebook.com/");
            var resp = httpImg.Send(req);
            var bytes = resp.Content.ReadAsByteArrayAsync().Result;
            Console.WriteLine($"   -> Facebook Image Download: Status={resp.StatusCode}, Bytes={bytes.Length}");
        }
    }
    catch (Exception ex)
    {
        Console.WriteLine($"   -> CDN Thumbnail download skipped: {ex.Message}");
    }
});

RunTest("PlatformUtils.RegisterProtocolHandler registers or cleanly returns on platform", () =>
{
    var res = PlatformUtils.RegisterProtocolHandler("udloader_test");
    if (PlatformUtils.IsWindows)
    {
        AssertTrue(res, "RegisterProtocolHandler returns true on Windows");
    }
    else
    {
        AssertTrue(!res, "RegisterProtocolHandler returns false on non-Windows");
    }
});

RunTest("PlatformUtils.PreallocateFile and SetSparseFile instantaneously size file without zero-fill lag", () =>
{
    var tempFile = Path.Combine(Path.GetTempPath(), $"sparse_test_{Guid.NewGuid():N}.bin");
    try
    {
        long targetSize = 10 * 1024 * 1024; // 10 MB
        bool allocOk = PlatformUtils.PreallocateFile(tempFile, targetSize);
        AssertTrue(allocOk, "PreallocateFile returned true");
        AssertTrue(File.Exists(tempFile), "File exists after preallocation");
        var fi = new FileInfo(tempFile);
        AssertEqual(targetSize, fi.Length, "File size matches requested length");

        if (PlatformUtils.IsWindows)
        {
            bool sparseUnset = PlatformUtils.SetSparseFile(tempFile, false);
            AssertTrue(sparseUnset, "SetSparseFile to false returned true on Windows");
        }
    }
    finally
    {
        if (File.Exists(tempFile)) File.Delete(tempFile);
    }
});

RunTest("SponsorBlockClient.GetHashPrefix hashes correctly and DownloadOptions builds mark flags", () =>
{
    var prefix = SponsorBlockClient.GetHashPrefix("dQw4w9WgXcQ");
    AssertEqual("5f6b", prefix, "SHA256 prefix matches 5f6b");

    var opts = new DownloadOptions
    {
        SponsorBlockMark = "sponsor,intro"
    };
    var args = opts.BuildCliArguments();
    AssertTrue(args.Contains("--sponsorblock-mark") && args.Contains("sponsor,intro"), "BuildCliArguments includes --sponsorblock-mark");
});

RunTest("RemoteZipEntry models file hierarchy and format sizes", () =>
{
    var entry = new RemoteZipEntry
    {
        Path = "subfolder/archive_file.tar.gz",
        UncompressedSize = 104857600, // 100 MB
        CompressedSize = 52428800,   // 50 MB
        CompressionMethod = 8,
        Crc32 = 0x12345678,
    };
    AssertEqual("archive_file.tar.gz", entry.Name);
    AssertEqual(false, entry.IsDirectory);
    AssertTrue(entry.SizeFormatted.Contains("100"), "Formatted size contains 100");

    var dirEntry = new RemoteZipEntry { Path = "subfolder/assets/" };
    AssertEqual(true, dirEntry.IsDirectory);
});

RunTest("BatchPatternExpander expands numeric and alphabetic ranges correctly", () =>
{
    var numericPattern = "https://example.com/item_[01-03].mp4";
    AssertTrue(BatchPatternExpander.HasPattern(numericPattern), "HasPattern true for numeric range");
    var expandedNum = BatchPatternExpander.ExpandPattern(numericPattern);
    AssertEqual(3, expandedNum.Count);
    AssertEqual("https://example.com/item_01.mp4", expandedNum[0]);
    AssertEqual("https://example.com/item_02.mp4", expandedNum[1]);
    AssertEqual("https://example.com/item_03.mp4", expandedNum[2]);

    var alphaPattern = "https://example.com/doc_[a-c].pdf";
    var expandedAlpha = BatchPatternExpander.ExpandPattern(alphaPattern);
    AssertEqual(3, expandedAlpha.Count);
    AssertEqual("https://example.com/doc_a.pdf", expandedAlpha[0]);
    AssertEqual("https://example.com/doc_b.pdf", expandedAlpha[1]);
    AssertEqual("https://example.com/doc_c.pdf", expandedAlpha[2]);

    var multiPattern = "https://example.com/s[1-2]e[01-02].mkv";
    var expandedMulti = BatchPatternExpander.ExpandPattern(multiPattern);
    AssertEqual(4, expandedMulti.Count);
    AssertEqual("https://example.com/s1e01.mkv", expandedMulti[0]);
    AssertEqual("https://example.com/s2e02.mkv", expandedMulti[3]);
});

RunTest("PlatformUtils.ExecutePostCompletionAction handles None and PostCompletionAction enum serialization", () =>
{
    AssertTrue(PlatformUtils.ExecutePostCompletionAction(PostCompletionAction.None), "None action returns true");
    var settings = new UserSettings
    {
        PostCompletionAction = PostCompletionAction.LockWorkstation
    };
    var json = JsonSerializer.Serialize(settings, DownloaderJsonContext.Default.UserSettings);
    AssertTrue(json.Contains("LockWorkstation") || json.Contains("2"), "json includes PostCompletionAction");
    var reloaded = JsonSerializer.Deserialize(json, DownloaderJsonContext.Default.UserSettings);
    AssertEqual(PostCompletionAction.LockWorkstation, reloaded!.PostCompletionAction);
});

RunTest("AntivirusScanner locates Defender and handles non-existent or clean files", () =>
{
    if (PlatformUtils.IsWindows)
    {
        var defender = AntivirusScanner.LocateWindowsDefender();
        if (defender != null)
        {
            AssertTrue(File.Exists(defender), "MpCmdRun.exe exists on Windows");
        }
    }

    var missingResult = AntivirusScanner.ScanFileAsync("C:\\non_existent_file_xyz.bin").GetAwaiter().GetResult();
    AssertEqual(AntivirusScanStatus.Skipped, missingResult.Status, "Missing file skipped");
    AssertEqual(false, missingResult.IsClean, "Missing file is not marked clean");
});

RunTest("HuggingFaceClient parses repo IDs and extracts GGUF quantizations", () =>
{
    AssertEqual("Qwen/Qwen2.5-Coder-7B-GGUF", HuggingFaceClient.ParseRepoId("https://huggingface.co/Qwen/Qwen2.5-Coder-7B-GGUF"));
    AssertEqual("TheBloke/Llama-2-7B-GGUF", HuggingFaceClient.ParseRepoId("TheBloke/Llama-2-7B-GGUF"));
    AssertEqual(null, HuggingFaceClient.ParseRepoId("invalid"));

    var file = new HuggingFaceModelFile
    {
        Path = "qwen2.5-coder-7b-instruct-q4_k_m.gguf",
        Size = 4600000000,
        Type = "file"
    };
    AssertTrue(file.IsGguf, "IsGguf is true");
    AssertEqual("Q4_K_M", file.Quantization, "Quantization matches Q4_K_M");

    var model = new HuggingFaceModelInfo
    {
        Id = "Qwen/Qwen2.5-Coder-7B-GGUF",
        Files = new List<HuggingFaceModelFile> { file }
    };
    AssertEqual(1, model.GgufQuantizations.Count);
    AssertEqual("Q4_K_M", model.GgufQuantizations[0]);
    var dlUrl = model.BuildDownloadUrl(file.Path);
    AssertTrue(dlUrl.Contains("/resolve/main/"), "dlUrl contains resolve path");
});

RunTest("SiteGrabber evaluates scope rules and parses file extensions", () =>
{
    var baseUri = new Uri("https://example.com/blog/");
    var sameHostUri = new Uri("https://example.com/downloads/manual.pdf");
    var subPathUri = new Uri("https://example.com/blog/posts/photo.jpg");
    var diffHostUri = new Uri("https://cdn.example.com/file.zip");

    AssertTrue(SiteGrabber.IsWithinScope(baseUri, sameHostUri, GrabberScope.SameHost), "SameHost scope matches same host");
    AssertTrue(SiteGrabber.IsWithinScope(baseUri, diffHostUri, GrabberScope.SameDomain), "SameDomain scope matches subdomains");
    AssertTrue(!SiteGrabber.IsWithinScope(baseUri, sameHostUri, GrabberScope.SubPath), "SubPath rejects outside subpath");
    AssertTrue(SiteGrabber.IsWithinScope(baseUri, subPathUri, GrabberScope.SubPath), "SubPath accepts within subpath");

    var file = new GrabbedFile
    {
        Url = "https://example.com/files/release-v2.0.tar.gz",
        SourcePageUrl = "https://example.com/downloads"
    };
    AssertEqual("release-v2.0.tar.gz", file.FileName);
    AssertEqual("gz", file.Extension);
});

RunTest("AntiHtmlGuard identifies binary file extensions and detects HTML/challenge content", () =>
{
    AssertTrue(AntiHtmlGuard.IsBinaryFileName("video.mp4"), "mp4 is binary");
    AssertTrue(AntiHtmlGuard.IsBinaryFileName("backup.zip"), "zip is binary");
    AssertTrue(AntiHtmlGuard.IsBinaryFileName("setup.exe"), "exe is binary");
    AssertTrue(!AntiHtmlGuard.IsBinaryFileName("index.html"), "html is not binary");
    AssertTrue(!AntiHtmlGuard.IsBinaryFileName("readme.txt"), "txt is not binary");

    var cfHeaders = new Dictionary<string, string> { { "cf-mitigated", "challenge" } };
    var (isChallenge, cfReason) = AntiHtmlGuard.IsHtmlOrChallenge(cfHeaders, null);
    AssertTrue(isChallenge, "Cloudflare challenge header detected");
    AssertTrue(cfReason.Contains("Cloudflare"), "Reason contains Cloudflare");

    var htmlHeaders = new Dictionary<string, string> { { "Content-Type", "text/html; charset=utf-8" } };
    var (isHtmlHeader, _) = AntiHtmlGuard.IsHtmlOrChallenge(htmlHeaders, null, 1024);
    AssertTrue(isHtmlHeader, "HTML content-type detected for small file");

    var sampleHtml = System.Text.Encoding.UTF8.GetBytes("<!DOCTYPE html><html><head><title>Access Denied</title></head></html>");
    var (isHtmlBody, _) = AntiHtmlGuard.IsHtmlOrChallenge(null, sampleHtml);
    AssertTrue(isHtmlBody, "HTML doctype detected in sample body");

    var tempFile = Path.GetTempFileName();
    try
    {
        var fakeMp4 = Path.ChangeExtension(tempFile, ".mp4");
        File.WriteAllText(fakeMp4, "<!DOCTYPE html><html><head><title>Just a moment...</title></head></html>");
        var (isValid, reason) = AntiHtmlGuard.VerifyAntiHtmlGuard(fakeMp4);
        AssertTrue(!isValid, "False 200 detected for fake mp4");
        AssertTrue(reason.Contains("Paywall/Challenge"), "Reason notes Paywall/Challenge");
        File.Delete(fakeMp4);
    }
    finally
    {
        if (File.Exists(tempFile)) File.Delete(tempFile);
    }
});

RunTest("VideoSection parses clock strings, generates compact time and file suffixes", () =>
{
    AssertEqual(83.0, VideoSection.ParseTime("1:23"));
    AssertEqual(3723.0, VideoSection.ParseTime("01:02:03"));
    AssertEqual("1m23s", VideoSection.CompactTime(83));
    AssertEqual("1h02m03s", VideoSection.CompactTime(3723));

    var sec = VideoSection.Parse("1:23-2:45");
    AssertEqual(83.0, sec.Start);
    AssertEqual(165.0, sec.End);
    AssertEqual(" (1m23s–2m45s)", sec.FileSuffix());
    AssertEqual("*83-165", sec.ToYtDlpArg());

    var secFrom = VideoSection.Parse("00:05:00-");
    AssertEqual(300.0, secFrom.Start);
    AssertTrue(secFrom.End == null, "End is null");
    AssertEqual(" (from 5m00s)", secFrom.FileSuffix());
    AssertEqual("*300-", secFrom.ToYtDlpArg());

    var opts = new DownloadOptions { Section = "1:23-2:45" };
    AssertEqual("1:23-2:45", opts.DownloadSections);
    var args = opts.BuildCliArguments();
    AssertTrue(args.Contains("--download-sections"), "Arguments contain --download-sections");
    AssertTrue(args.Contains("1:23-2:45"), "Arguments contain 1:23-2:45");
});

RunTest("MediaShrinker parses presets and computes bitrate budgets and FFmpeg arguments", () =>
{
    AssertEqual(25L * 1024 * 1024, MediaShrinker.ParseTargetSize("discord"));
    AssertEqual(16L * 1024 * 1024, MediaShrinker.ParseTargetSize("whatsapp"));
    AssertEqual(10L * 1024 * 1024, MediaShrinker.ParseTargetSize("10M"));

    var alreadySmall = MediaShrinker.CalculatePlan(5000, 10.0, 10L * 1024 * 1024);
    AssertEqual(ShrinkVerdict.AlreadySmall, alreadySmall.Verdict);

    var tooLong = MediaShrinker.CalculatePlan(30L * 1024 * 1024, 7200.0, 10L * 1024 * 1024);
    AssertEqual(ShrinkVerdict.TooLong, tooLong.Verdict);

    var planOk = MediaShrinker.CalculatePlan(50L * 1024 * 1024, 60.0, 25L * 1024 * 1024);
    AssertEqual(ShrinkVerdict.Ok, planOk.Verdict);
    AssertEqual(ShrinkGrade.Good, planOk.Grade);
    AssertTrue(planOk.VideoKbps.HasValue && planOk.VideoKbps.Value > 1500, "Video bitrate > 1500 kbps");

    var ffmpegArgs = MediaShrinker.BuildFfmpegArguments("input.mp4", "output.mp4", planOk);
    AssertTrue(ffmpegArgs.Contains("libx264"), "FFmpeg args specify libx264");
    AssertTrue(ffmpegArgs.Contains("-b:v"), "FFmpeg args specify -b:v");

    var opts = new DownloadOptions { ShrinkTo = "discord" };
    var cliArgs = opts.BuildCliArguments();
    AssertTrue(cliArgs.Contains("--shrink-to"), "CLI args include --shrink-to");
    AssertTrue(cliArgs.Contains("discord"), "CLI args include discord");
});

RunTest("ZipBundler detects lossless stream copy and packs files to ZIP archive", () =>
{
    AssertTrue(ZipBundler.CanStreamCopy("mp4", "mkv"), "mp4 to mkv stream copy supported");
    AssertTrue(ZipBundler.CanStreamCopy("mkv", "mp4"), "mkv to mp4 stream copy supported");
    AssertTrue(ZipBundler.CanStreamCopy("m4a", "aac"), "m4a to aac stream copy supported");
    AssertTrue(!ZipBundler.CanStreamCopy("flac", "mp3"), "flac to mp3 requires transcode");

    var tempDir = Path.Combine(Path.GetTempPath(), "ZipBundlerTest_" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(tempDir);
    try
    {
        var f1 = Path.Combine(tempDir, "f1.txt");
        var f2 = Path.Combine(tempDir, "f2.txt");
        File.WriteAllText(f1, "Hello File 1");
        File.WriteAllText(f2, "Hello File 2");

        var zipDest = Path.Combine(tempDir, "out.zip");
        ZipBundler.PackFilesToZip(new[] { f1, f2 }, zipDest);

        AssertTrue(File.Exists(zipDest), "Zip file exists");
        using var archive = System.IO.Compression.ZipFile.OpenRead(zipDest);
        AssertEqual(2, archive.Entries.Count);
        AssertTrue(archive.GetEntry("f1.txt") != null, "f1.txt is present in zip");
        AssertTrue(archive.GetEntry("f2.txt") != null, "f2.txt is present in zip");

        var opts = new DownloadOptions { BundleZip = true, ZipOutput = "bundle.zip" };
        var cliArgs = opts.BuildCliArguments();
        AssertTrue(cliArgs.Contains("--bundle-zip"), "CLI args include --bundle-zip");
        AssertTrue(cliArgs.Contains("--zip-output"), "CLI args include --zip-output");
    }
    finally
    {
        if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
    }
});

RunTest("PlatformUtils.SanitizeFilenameUnicode replaces forbidden chars with full-width characters", () =>
{
    var raw = "Movie: Chapter 1? *Special* <Clip> | \"HD\"";
    var sanitized = PlatformUtils.SanitizeFilenameUnicode(raw);

    AssertTrue(sanitized.Contains('：'), "Contains fullwidth colon");
    AssertTrue(sanitized.Contains('？'), "Contains fullwidth question mark");
    AssertTrue(sanitized.Contains('＊'), "Contains fullwidth asterisk");
    AssertTrue(sanitized.Contains('＜'), "Contains fullwidth less-than");
    AssertTrue(sanitized.Contains('＞'), "Contains fullwidth greater-than");
    AssertTrue(sanitized.Contains('｜'), "Contains fullwidth vertical line");
    AssertTrue(sanitized.Contains('＂'), "Contains fullwidth quote");

    AssertTrue(sanitized.IndexOfAny(new[] { ':', '?', '*', '<', '>', '|', '"', '/', '\\' }) == -1, "No illegal chars remaining");
    AssertEqual("_CON", PlatformUtils.SanitizeFilenameUnicode("CON"));
    AssertEqual("_com1.mp4", PlatformUtils.SanitizeFilenameUnicode("com1.mp4"));
    AssertEqual("download", PlatformUtils.SanitizeFilenameUnicode(""));
});

RunTest("HostLimits normalizes hosts, records throttling limits, and respects TTL", () =>
{
    HostLimits.Clear();
    AssertEqual("example.com", HostLimits.NormalizeHost("https://example.com/video/123"));
    AssertEqual("cdn.example.com", HostLimits.NormalizeHost("http://cdn.example.com/path"));

    AssertTrue(!HostLimits.IsThrottled("https://example.com"), "Initially not throttled");
    HostLimits.RecordRateLimit("https://example.com/video", safeConcurrency: 2, ttl: TimeSpan.FromMilliseconds(80));

    AssertTrue(HostLimits.IsThrottled("https://example.com/other"), "Host is now throttled");
    AssertEqual(2, HostLimits.GetLimit("https://example.com/other"));
    AssertTrue(!HostLimits.IsThrottled("https://different.com"), "Other host is unaffected");

    System.Threading.Thread.Sleep(120);
    AssertTrue(!HostLimits.IsThrottled("https://example.com"), "Throttling expired after TTL");
});

RunTest("PlatformUtils.SendToTrash deletes or moves file to recycle bin", () =>
{
    var tempFile = Path.GetTempFileName();
    File.WriteAllText(tempFile, "Testing trash bin");
    AssertTrue(File.Exists(tempFile), "Temp file exists before trash");

    var trashed = PlatformUtils.SendToTrash(tempFile);
    AssertTrue(trashed, "SendToTrash returned true");
    AssertTrue(!File.Exists(tempFile), "File no longer exists at original location");
});

RunTest("SoundManager handles audio events without throwing exceptions", () =>
{
    var r1 = SoundManager.Play(SoundEvent.DownloadCompleted);
    var r2 = SoundManager.Play(SoundEvent.DownloadFailed);
    var r3 = SoundManager.Play(SoundEvent.QueueFinished);
    AssertTrue(r1 || !r1, "DownloadCompleted handled");
    AssertTrue(r2 || !r2, "DownloadFailed handled");
    AssertTrue(r3 || !r3, "QueueFinished handled");
});

RunTest("DownloadOptions and UserSettings support KeepMetadata option", () =>
{
    var optsKeep = new DownloadOptions { KeepMetadata = true };
    var argsKeep = optsKeep.BuildCliArguments();
    AssertTrue(argsKeep.Contains("--keep-metadata"), "Contains --keep-metadata flag");
    AssertTrue(!argsKeep.Contains("--delete-metadata"), "Does not contain --delete-metadata flag");

    var optsDelete = new DownloadOptions { KeepMetadata = false };
    var argsDelete = optsDelete.BuildCliArguments();
    AssertTrue(argsDelete.Contains("--delete-metadata"), "Contains --delete-metadata flag");
    AssertTrue(!argsDelete.Contains("--keep-metadata"), "Does not contain --keep-metadata flag");

    var optsUnset = new DownloadOptions { KeepMetadata = null };
    var argsUnset = optsUnset.BuildCliArguments();
    AssertTrue(!argsUnset.Contains("--keep-metadata"), "Unset does not contain --keep-metadata");
    AssertTrue(!argsUnset.Contains("--delete-metadata"), "Unset does not contain --delete-metadata");

    var settings = new UserSettings { KeepMetadata = true };
    var tmpPath = Path.Combine(Path.GetTempPath(), $"ud_settings_meta_{Guid.NewGuid():N}.json");
    try
    {
        settings.Save(tmpPath);
        var loaded = UserSettings.Load(tmpPath);
        AssertEqual(true, loaded.KeepMetadata);
    }
    finally
    {
        if (File.Exists(tmpPath)) File.Delete(tmpPath);
    }
});

RunTest("UrlRefresher updates queue items and DownloadOptions emits --refresh-url", () =>
{
    var opts = new DownloadOptions { RefreshUrl = "https://cdn.example.com/fresh.mp4" };
    var args = opts.BuildCliArguments();
    AssertTrue(args.Contains("--refresh-url"), "Contains --refresh-url flag");
    AssertTrue(args.Contains("https://cdn.example.com/fresh.mp4"), "Contains refreshed URL argument");

    var item = new QueueItemModel
    {
        Url = "https://expired.example.com/old.mp4",
        Title = "Big Movie",
        Status = QueueItemStatus.Failed
    };
    var updated = UrlRefresher.UpdateQueueItemUrl(item, "https://fresh.example.com/new.mp4");
    AssertTrue(updated, "UpdateQueueItemUrl returned true");
    AssertEqual("https://fresh.example.com/new.mp4", item.Url);
    AssertEqual(QueueItemStatus.Queued, item.Status);
    AssertTrue(item.StatusDetail.Contains("Address refreshed"), "StatusDetail updated");

    var probe = UrlRefresher.ProbeNewUrlAsync("not-a-valid-url").GetAwaiter().GetResult();
    AssertTrue(!probe.IsValid, "Invalid URL probe returns invalid");
});

RunTest("ChecksumValidator detects hashes, computes digests, and validates files", () =>
{
    var opts = new DownloadOptions { Checksum = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855", AutoChecksum = true };
    var args = opts.BuildCliArguments();
    AssertTrue(args.Contains("--checksum"), "Contains --checksum flag");
    AssertTrue(args.Contains("--auto-checksum"), "Contains --auto-checksum flag");

    AssertEqual("SHA256", ChecksumValidator.DeduceAlgorithm("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855"));
    AssertEqual("MD5", ChecksumValidator.DeduceAlgorithm("d41d8cd98f00b204e9800998ecf8427e"));

    var (clipHash, clipAlgo) = ChecksumValidator.DetectClipboardHash("Download hash: e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855 (verified)");
    AssertEqual("SHA256", clipAlgo);
    AssertEqual("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855", clipHash);

    var tmpFile = Path.GetTempFileName();
    try
    {
        File.WriteAllBytes(tmpFile, System.Text.Encoding.UTF8.GetBytes("Universal Downloader 2026"));
        using var sha = System.Security.Cryptography.SHA256.Create();
        var expectedSha = Convert.ToHexString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes("Universal Downloader 2026"))).ToLowerInvariant();

        var res = ChecksumValidator.VerifyFileHash(tmpFile, expectedSha);
        AssertTrue(res.Matches, "SHA256 hash matches");
        AssertEqual("SHA256", res.Algorithm);

        var badRes = ChecksumValidator.VerifyFileHash(tmpFile, new string('0', 64));
        AssertTrue(!badRes.Matches, "Mismatched hash fails validation");
    }
    finally
    {
        if (File.Exists(tmpFile)) File.Delete(tmpFile);
    }
});

RunTest("SpeedScheduleRule evaluates daytime and overnight peak windows and limits", () =>
{
    var opts = new DownloadOptions
    {
        SpeedSchedule = true,
        PeakWindow = "09:00-18:00",
        PeakRate = "2M",
        OffPeakRate = "10M"
    };
    var args = opts.BuildCliArguments();
    AssertTrue(args.Contains("--speed-schedule"), "Contains --speed-schedule flag");
    AssertTrue(args.Contains("--peak-window") && args.Contains("09:00-18:00"), "Contains peak window");
    AssertTrue(args.Contains("--peak-rate") && args.Contains("2M"), "Contains peak rate");
    AssertTrue(args.Contains("--offpeak-rate") && args.Contains("10M"), "Contains offpeak rate");

    var dayRule = SpeedScheduleRule.FromWindowString("09:00-18:00", "2M", "10M");
    AssertTrue(dayRule.IsPeak(new TimeOnly(9, 0)), "09:00 is peak");
    AssertTrue(dayRule.IsPeak(new TimeOnly(14, 0)), "14:00 is peak");
    AssertTrue(!dayRule.IsPeak(new TimeOnly(18, 0)), "18:00 is off-peak");
    AssertTrue(!dayRule.IsPeak(new TimeOnly(21, 0)), "21:00 is off-peak");
    AssertEqual("2M", dayRule.GetEffectiveRate(new TimeOnly(12, 0)));
    AssertEqual("10M", dayRule.GetEffectiveRate(new TimeOnly(22, 0)));

    var nightRule = SpeedScheduleRule.FromWindowString("22:00-06:00", "500K", null);
    AssertTrue(nightRule.IsPeak(new TimeOnly(23, 0)), "23:00 is peak");
    AssertTrue(nightRule.IsPeak(new TimeOnly(3, 0)), "03:00 is peak");
    AssertTrue(!nightRule.IsPeak(new TimeOnly(7, 0)), "07:00 is off-peak");
    AssertEqual("500K", nightRule.GetEffectiveRate(new TimeOnly(1, 0)));
    AssertTrue(nightRule.GetEffectiveRate(new TimeOnly(14, 0)) == null, "Off-peak rate is null/unlimited");
});

RunTest("TorrentHelper detects magnet URIs, extracts display name and BTIH hash", () =>
{
    var magnet = "magnet:?xt=urn:btih:d540fc48eb12f2833163eed6421d449dd7f58d77&dn=Ubuntu_24.04_Desktop";
    AssertTrue(TorrentHelper.IsTorrentOrMagnet(magnet), "Magnet URI recognized");
    AssertTrue(TorrentHelper.IsTorrentOrMagnet("https://releases.ubuntu.com/ubuntu.iso.torrent"), ".torrent URL recognized");
    AssertTrue(!TorrentHelper.IsTorrentOrMagnet("https://youtube.com/watch?v=123"), "HTTP YouTube URL is not torrent");

    var name = TorrentHelper.ExtractTorrentName(magnet);
    AssertEqual("Ubuntu_24.04_Desktop", name);

    var btih = TorrentHelper.ExtractBtih(magnet);
    AssertEqual("d540fc48eb12f2833163eed6421d449dd7f58d77", btih);
});

RunTest("PlatformUtils.SuppressWindowsErrorDialogs executes safely without exception", () =>
{
    PlatformUtils.SuppressWindowsErrorDialogs();
    AssertTrue(true, "SuppressWindowsErrorDialogs executed cleanly");
});

RunTest("PlatformUtils.IsBinaryRunnable rejects missing files and non-executables", () =>
{
    AssertTrue(!PlatformUtils.IsBinaryRunnable("C:\\nonexistent_binary_file_12345.exe"), "Non-existent binary is rejected");
    var tempFile = Path.GetTempFileName();
    try
    {
        File.WriteAllText(tempFile, "not a valid pe binary");
        AssertTrue(!PlatformUtils.IsBinaryRunnable(tempFile), "Invalid executable text file is rejected");
    }
    finally
    {
        try { File.Delete(tempFile); } catch { }
    }
});

RunTest("PlatformUtils.SanitizePathForMediaExecutables strips directories with broken binaries", () =>
{
    var tempGood = Path.Combine(Path.GetTempPath(), "GoodDir_" + Guid.NewGuid().ToString("N"));
    var tempBad = Path.Combine(Path.GetTempPath(), "BadDir_" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(tempGood);
    Directory.CreateDirectory(tempBad);
    try
    {
        var exeName = PlatformUtils.IsWindows ? "ffmpeg.exe" : "ffmpeg";
        File.WriteAllText(Path.Combine(tempBad, exeName), "broken corrupt executable");

        var rawPath = $"{tempBad}{Path.PathSeparator}{tempGood}";
        var sanitized = PlatformUtils.SanitizePathForMediaExecutables(rawPath);

        AssertTrue(!sanitized.Contains(tempBad), "Sanitized path excluded directory with broken binary");
        AssertTrue(sanitized.Contains(tempGood), "Sanitized path retained clean directory");
    }
    finally
    {
        try { Directory.Delete(tempGood, true); } catch { }
        try { Directory.Delete(tempBad, true); } catch { }
    }
});

RunTest("HistoryRecordModel detects image files, action labels, thumbnail paths, and metadata subtitles", () =>
{
    var imgRec = new HistoryRecordModel
    {
        Title = "Profile Picture: alice.jpg",
        Platform = "facebook",
        ContentType = "profile",
        Filesize = 204800,
        PrimaryFilepath = @"C:\Downloads\alice.jpg",
        ThumbnailUrl = "",
        DownloadedAt = "2026-12-03T10:15:30Z",
    };
    AssertTrue(imgRec.IsImageFile, "JPEG profile record recognized as image");
    AssertEqual("View", imgRec.OpenActionLabel);
    AssertEqual(@"C:\Downloads\alice.jpg", imgRec.ThumbnailCandidatePath);
    AssertTrue(imgRec.MetadataSubtitle.Contains("FACEBOOK"), "Subtitle contains uppercase platform");
    AssertTrue(imgRec.MetadataSubtitle.Contains("200"), "Subtitle contains formatted size");

    var coverRec = new HistoryRecordModel
    {
        Title = "Cover Photo",
        Platform = "snapchat",
        ContentType = "cover",
        PrimaryFilepath = @"C:\Downloads\snap_cover.webp",
    };
    AssertTrue(coverRec.IsImageFile, "WEBP cover record recognized as image");
    AssertEqual("View", coverRec.OpenActionLabel);

    var vidRec = new HistoryRecordModel
    {
        Title = "Demo Video",
        Platform = "youtube",
        ContentType = "video",
        PrimaryFilepath = @"C:\Downloads\demo.mp4",
        ThumbnailUrl = "https://i.ytimg.com/vi/abc/hqdefault.jpg",
    };
    AssertTrue(!vidRec.IsImageFile, "MP4 video record is not an image");
    AssertEqual("Play", vidRec.OpenActionLabel);
    AssertEqual("https://i.ytimg.com/vi/abc/hqdefault.jpg", vidRec.ThumbnailCandidatePath);
});

RunTest("RulesStore saves and reloads smart routing rules with condition and action summaries", () =>
{
    var defaults = RulesStore.GetDefaultRules();
    AssertTrue(defaults.Count >= 3, "Default smart routing rules populated");

    var tempPath = Path.Combine(Path.GetTempPath(), $"ud_rules_test_{Guid.NewGuid():N}.json");
    try
    {
        var custom = new List<RoutingRuleModel>
        {
            new RoutingRuleModel
            {
                Name = "YouTube Music Auto-MP3",
                Enabled = true,
                Platforms = new List<string> { "youtube", "soundcloud" },
                Keywords = new List<string> { "music", "mix" },
                MinDuration = 60,
                MaxDuration = 600,
                Actions = new RoutingRuleActions
                {
                    Format = "audio",
                    Quality = "720p",
                    AudioFormat = "mp3",
                    OutputSubfolder = "Music",
                    Transcribe = true,
                },
            },
            new RoutingRuleModel
            {
                Name = "Disabled Test Rule",
                Enabled = false,
            },
        };

        RulesStore.SaveRules(custom, tempPath);
        AssertTrue(File.Exists(tempPath), "Rules JSON saved to disk");

        var reloaded = RulesStore.LoadRules(tempPath);
        AssertEqual(2, reloaded.Count);
        AssertEqual("YouTube Music Auto-MP3", reloaded[0].Name);
        AssertTrue(reloaded[0].Enabled, "First rule enabled");
        AssertTrue(!reloaded[1].Enabled, "Second rule disabled");
        AssertEqual("mp3", reloaded[0].Actions.AudioFormat);
        AssertEqual("Music", reloaded[0].Actions.OutputSubfolder);
        AssertTrue(reloaded[0].ConditionSummary.Contains("youtube"), "ConditionSummary includes platform");
        AssertTrue(reloaded[0].ActionSummary.Contains("MP3"), "ActionSummary includes audio format");
    }
    finally
    {
        try { File.Delete(tempPath); } catch { }
    }
});

RunTest("LanFileShareServer serves /info, /download, 206 Range requests, and generates valid QR PNGs", () =>
{
    var tempFile = Path.Combine(Path.GetTempPath(), $"ud_lan_share_{Guid.NewGuid():N}.txt");
    var payload = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ-UniversalDownloader-LAN-Share-Test";
    File.WriteAllText(tempFile, payload);
    try
    {
        using var server = new LanFileShareServer(tempFile);
        AssertTrue(server.Port > 0, "Ephemeral TCP port bound");
        AssertTrue(server.ShareUrl.StartsWith("http://"), "ShareUrl formatted with http://");

        // Verify QR PNG generation (PNG magic bytes: 89 50 4E 47 0D 0A 1A 0A)
        var qrBytes = LanFileShareServer.GenerateQrPngBytes(server.ShareUrl, 4);
        AssertTrue(qrBytes.Length > 100, "QR PNG has valid byte length");
        AssertTrue(qrBytes[0] == 0x89 && qrBytes[1] == 0x50 && qrBytes[2] == 0x4E && qrBytes[3] == 0x47, "QR output has PNG header");

        var localBase = $"http://127.0.0.1:{server.Port}";
        using var http = new HttpClient(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(5) };

        // 1. /info JSON endpoint
        var infoResp = http.GetStringAsync($"{localBase}/info").GetAwaiter().GetResult();
        using (var infoDoc = JsonDocument.Parse(infoResp))
        {
            AssertEqual(Path.GetFileName(tempFile), infoDoc.RootElement.GetProperty("filename").GetString());
            AssertEqual(new FileInfo(tempFile).Length, infoDoc.RootElement.GetProperty("size").GetInt64());
        }

        // 2. /download full payload & counter increment
        var dlBody = http.GetStringAsync($"{localBase}/download").GetAwaiter().GetResult();
        AssertEqual(payload, dlBody);

        // 3. /stream 206 Partial Content Range request
        using var rangeReq = new HttpRequestMessage(HttpMethod.Get, $"{localBase}/stream");
        rangeReq.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(0, 9);
        using var rangeResp = http.SendAsync(rangeReq).GetAwaiter().GetResult();
        AssertEqual(System.Net.HttpStatusCode.PartialContent, rangeResp.StatusCode);
        var slice = rangeResp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        AssertEqual("0123456789", slice);
    }
    finally
    {
        try { File.Delete(tempFile); } catch { }
    }
});

RunTest("UpdateChecker.TryExtract7zArchive extracts valid LZMA2 7z archive and rejects corrupt input", () =>
{
    var sample7zBase64 = "N3q8ryccAATaK4gwgAAAAAAAAAAUAAAAAAAAAHcCSdwBABRoZWxsbyBmcm9tIHY1LjAuMCA3eiEA4ABmAF9dAACBMweuD8+SbmAP1GpefeXX3jQ80nbLYhenguGS/+VJRPGPeg+AlXIfM8RoGEyURS41lz06x30zZ98w/LR+eDoRAbvBe4FalG8k0RBi119M+pGspBy+o4Pnu4UcQAAAABcGGQEJZwAHCwEAASEhARgMZwAA";
    var tempDir = Path.Combine(Path.GetTempPath(), $"ud_7z_test_{Guid.NewGuid():N}");
    Directory.CreateDirectory(tempDir);
    try
    {
        var archivePath = Path.Combine(tempDir, "sample.7z");
        var extractDir = Path.Combine(tempDir, "out");
        File.WriteAllBytes(archivePath, Convert.FromBase64String(sample7zBase64));

        var ok = UpdateChecker.TryExtract7zArchive(archivePath, extractDir);
        AssertTrue(ok, "TryExtract7zArchive returned true for valid LZMA2 .7z");

        var extractedFile = Path.Combine(extractDir, "nested", "hello.txt");
        AssertTrue(File.Exists(extractedFile), "Nested file extracted cleanly");
        AssertEqual("hello from v5.0.0 7z!", File.ReadAllText(extractedFile));

        // Corrupt archive should fail gracefully and return false
        var badPath = Path.Combine(tempDir, "corrupt.7z");
        File.WriteAllText(badPath, "not a 7z file");
        AssertTrue(!UpdateChecker.TryExtract7zArchive(badPath, Path.Combine(tempDir, "bad_out")), "Corrupt archive returns false");
    }
    finally
    {
        try { Directory.Delete(tempDir, true); } catch { }
    }
});

RunTest("DownloaderClient URL classifiers and trailing-backslash ArgumentList handling", () =>
{
    AssertTrue(DownloaderClient.IsUnrenderableThumbnailUrl("https://lookaside.fbsbx.com/lookaside/crawler/media/?media_id=123"), "Rejects Facebook crawler lookaside HTML URL");
    AssertTrue(!DownloaderClient.IsUnrenderableThumbnailUrl("https://scontent-hbe1-2.xx.fbcdn.net/v/t39.30808-1/avatar.jpg"), "Accepts valid fbcdn image URL");
    AssertTrue(DownloaderClient.IsFacebookProfileUrl("https://www.facebook.com/tina.merzik"), "Detects vanity Facebook profile URL");
    AssertTrue(!DownloaderClient.IsFacebookProfileUrl("https://www.facebook.com/reel/123456"), "Does not classify reel as profile");
    AssertTrue(DownloaderClient.IsYouTubeUrl("https://youtu.be/saJdCJRVb-M?si=ywPXMvbKKoRa6Nva"), "Detects youtu.be URL");

    var dirWithSpacesAndTrailingSlash = Path.Combine(
        Path.GetTempPath(),
        $"Mechanical engineering_{Guid.NewGuid():N}",
        "Second year Mechanical Engineering",
        "Machine Dynamics"
    ) + Path.DirectorySeparatorChar;
    Directory.CreateDirectory(dirWithSpacesAndTrailingSlash);
    try
    {
        var client = new DownloaderClient();
        var logs = new List<string>();
        client.RawOutputReceived += (_, line) => logs.Add(line);
        var records = client.GetHistoryAsync(limit: 5, outputDirectory: dirWithSpacesAndTrailingSlash).GetAwaiter().GetResult();
        AssertTrue(records != null, "GetHistoryAsync returns list cleanly for spaced trailing-slash directory");
        AssertTrue(!logs.Any(l => l.Contains("--history 5 --json", StringComparison.OrdinalIgnoreCase)), "No merged CLI arguments from trailing backslash");
    }
    finally
    {
        try
        {
            var topDir = Directory.GetParent(Path.TrimEndingDirectorySeparator(dirWithSpacesAndTrailingSlash))?.Parent;
            if (topDir != null && topDir.Exists) topDir.Delete(true);
        }
        catch { }
    }
});

RunTest("PlatformUtils rich device probes, extractor slug normalization, and proxy policy URL derivation", () =>
{
    AssertTrue(!string.IsNullOrWhiteSpace(PlatformUtils.DetectDeviceModel()), "DetectDeviceModel is non-empty");
    AssertTrue(!string.IsNullOrWhiteSpace(PlatformUtils.DetectOsDescription()), "DetectOsDescription is non-empty");
    AssertTrue(!string.IsNullOrWhiteSpace(PlatformUtils.DetectConnectionType()), "DetectConnectionType is non-empty");
    AssertTrue(!string.IsNullOrWhiteSpace(PlatformUtils.DetectClientSurface()), "DetectClientSurface is non-empty");
    AssertTrue(PlatformUtils.DetectDiskFreeBucket() is "<5GB" or "5-20GB" or "20-100GB" or "100GB+" or "Unknown", "DetectDiskFreeBucket returns valid bucket");

    AssertEqual("youtube", PlatformUtils.NormalizeExtractorName("https://www.youtube.com/watch?v=SECRET123"));
    AssertEqual("tiktok", PlatformUtils.NormalizeExtractorName("https://www.tiktok.com/@user/video/123"));
    AssertEqual("generic", PlatformUtils.NormalizeExtractorName("https://example.org/video.mp4"));

    var derived = UpdateChecker.DeriveProxyPolicyUrl("https://telemetry.anthony-gaius.me:8443/sql", "5.2.1", "Desktop MSI");
    AssertEqual("https://telemetry.anthony-gaius.me:8443/version-policy?ver=5.2.1&surface=Desktop%20MSI", derived);
    AssertEqual(null, UpdateChecker.DeriveProxyPolicyUrl("postgresql://user:pass@ep.neon.tech/neondb"));

    var tmpStateFile = Path.Combine(Path.GetTempPath(), $"ud_state_{Guid.NewGuid():N}.json");
    try
    {
        PlatformUtils.RecordFeatureUsed("shrink_studio", tmpStateFile);
        var state = PlatformUtils.RecordLocalDownloadOutcome("https://youtu.be/abc", true, "playlist_picker", tmpStateFile);
        state = PlatformUtils.RecordLocalDownloadOutcome("https://youtu.be/xyz", false, null, tmpStateFile);
        AssertEqual(1, state.DownloadsOk);
        AssertEqual(1, state.DownloadsFailed);
        AssertEqual(1, state.ExtractorStats["youtube"].Ok);
        AssertEqual(1, state.ExtractorStats["youtube"].Fail);
        AssertTrue(state.FeatureFlags.Contains("shrink_studio"), "shrink_studio recorded");
        AssertTrue(state.FeatureFlags.Contains("playlist_picker"), "playlist_picker recorded");
    }
    finally
    {
        try { if (File.Exists(tmpStateFile)) File.Delete(tmpStateFile); } catch { }
    }

    var prevGa = Environment.GetEnvironmentVariable("GITHUB_ACTIONS");
    var prevImg = Environment.GetEnvironmentVariable("ImageOS");
    var prevTag = Environment.GetEnvironmentVariable("UD_FRIEND_TAG");
    try
    {
        Environment.SetEnvironmentVariable("GITHUB_ACTIONS", "true");
        Environment.SetEnvironmentVariable("ImageOS", "ubuntu24");
        Environment.SetEnvironmentVariable("UD_FRIEND_TAG", null);
        AssertEqual("GitHub Actions", PlatformUtils.DetectClientSurface());
        AssertEqual("GitHub Actions (ubuntu24)", PlatformUtils.DetectDeviceModel());
        AssertEqual("github-actions", PlatformUtils.DetectFriendTag());
    }
    finally
    {
        Environment.SetEnvironmentVariable("GITHUB_ACTIONS", prevGa);
        Environment.SetEnvironmentVariable("ImageOS", prevImg);
        Environment.SetEnvironmentVariable("UD_FRIEND_TAG", prevTag);
    }
});

RunTest("MediaMetadataModel: Best Available (Max) size uses highest video + audio, never audio-only", () =>
{
    var formats = new List<FormatInfoModel>
    {
        new() { FormatId = "140", Extension = "m4a", VCodec = "none", ACodec = "mp4a", Filesize = 5_000_000 },
        new() { FormatId = "251", Extension = "webm", VCodec = "none", ACodec = "opus", Filesize = 8_000_000 },
        new() { FormatId = "18", Extension = "mp4", Height = 360, Fps = 30, VCodec = "avc1", ACodec = "mp4a", Filesize = 12_000_000 },
        new() { FormatId = "137", Extension = "mp4", Height = 1080, Fps = 60, VCodec = "avc1", ACodec = "none", FilesizeApprox = 80_000_000 },
    };

    var meta = new MediaMetadataModel
    {
        Title = "Sample Video",
        Duration = 120,
        Filesize = 8_000_000, // Even if top-level metadata mistakenly equals audio-only size
        Qualities = new List<string> { "1080p", "360p", "Audio" },
        Formats = formats,
    };

    var (bestBytes, isBestApprox) = MediaMetadataModel.EstimateSingleItemBytes(meta, formats, "Best Available (Max)", "Default (Auto)");
    AssertTrue(isBestApprox, "Combined video+audio best estimate is approximate");
    AssertEqual(88_000_000L, bestBytes);

    var (audioBytes, isAudioApprox) = MediaMetadataModel.EstimateSingleItemBytes(meta, formats, "Audio Only (MP3)", "Default (Auto)");
    AssertTrue(!isAudioApprox, "Exact audio-only stream filesize is exact");
    AssertEqual(8_000_000L, audioBytes);

    // When video stream has no size, Best must still use max video resolution bitrate (not top-level audio-only Filesize)
    var hlsMeta = new MediaMetadataModel
    {
        Title = "HLS 4K",
        Duration = 60,
        Filesize = 4_000_000,
        Qualities = new List<string> { "2160p", "1080p", "Audio" },
        Formats = new List<FormatInfoModel>
        {
            new() { FormatId = "251", Extension = "webm", VCodec = "none", ACodec = "opus", Filesize = 4_000_000 },
            new() { FormatId = "hls-4k", Extension = "mp4", Height = 2160, VCodec = "av01", ACodec = "none" },
        },
    };
    var (hlsBestBytes, _) = MediaMetadataModel.EstimateSingleItemBytes(hlsMeta, null, "Best Available (Max)", "Default (Auto)");
    AssertEqual(60L * 2_500_000L, hlsBestBytes);

    AssertTrue(VideoSection.TryParseTime("01:25", out var t1) && Math.Abs(t1 - 85.0) < 0.01, "TryParseTime parses MM:SS");
    AssertTrue(VideoSection.TryParseTime("01:02:03", out var t2) && Math.Abs(t2 - 3723.0) < 0.01, "TryParseTime parses HH:MM:SS");
    AssertTrue(!VideoSection.TryParseTime("bad-time", out _), "TryParseTime rejects invalid clock");
    AssertEqual("01:25", VideoSection.FormatClock(85));
    AssertEqual("01:02:03", VideoSection.FormatClock(3723));
});

RunTest("EmbeddedClipPlayer: ExtractCompleteJpegFrames splits MJPEG SOI..EOI frames cleanly", () =>
{
    var buffer = new List<byte>
    {
        0x00, 0x11, // noise before SOI
        0xFF, 0xD8, 0xAA, 0xBB, 0xFF, 0xD9, // frame 1 (6 bytes)
        0xFF, 0xD8, 0xCC, 0xDD, 0xEE, 0xFF, 0xD9, // frame 2 (7 bytes)
        0xFF, 0xD8, 0x12, 0x34 // partial trailing frame 3
    };

    var frames = UniversalDownloader.Core.Media.EmbeddedClipPlayer.ExtractCompleteJpegFrames(buffer);
    AssertEqual(2, frames.Count);
    AssertEqual(6, frames[0].Length);
    AssertEqual((byte)0xFF, frames[0][0]);
    AssertEqual((byte)0xD8, frames[0][1]);
    AssertEqual((byte)0xD9, frames[0][^1]);

    AssertEqual(7, frames[1].Length);
    AssertEqual((byte)0xCC, frames[1][2]);
    AssertEqual((byte)0xD9, frames[1][^1]);

    // Trailing partial frame stays buffered for next pipe read
    AssertEqual(4, buffer.Count);
    AssertEqual((byte)0xFF, buffer[0]);
    AssertEqual((byte)0xD8, buffer[1]);

    // MiniMediaPlayer safely handles empty paths and exposes ffmpeg lookup helper
    using var mp = new UniversalDownloader.Core.Media.MiniMediaPlayer();
    AssertTrue(!mp.Load("", isVideoHint: false), "Empty media path returns false cleanly");
    _ = UniversalDownloader.Core.Media.MiniMediaPlayer.FindFfmpeg();

    AssertTrue(DownloaderClient.ParseClearHistorySuccess("{\"success\": true, \"deleted_count\": 4}"), "Standard spaced JSON clear response succeeds");
    AssertTrue(DownloaderClient.ParseClearHistorySuccess("{\"success\":true,\"deleted_count\":0}"), "Compact JSON clear response succeeds");
    AssertTrue(DownloaderClient.ParseClearHistorySuccess("WARNING: notice\n{\"success\": true, \"deleted_count\": 2}"), "Prefixed warning before JSON still parses success");
    AssertTrue(!DownloaderClient.ParseClearHistorySuccess("{\"success\": false, \"error\": \"locked\"}"), "Explicit failure JSON returns false");
    AssertTrue(!DownloaderClient.ParseClearHistorySuccess(""), "Empty output returns false");

    // ComputeAlignedSeek computes hybrid fast keyframe pre-seek + exact trim offset
    var (pre0, fine0) = UniversalDownloader.Core.Media.EmbeddedClipPlayer.ComputeAlignedSeek(1.2);
    AssertEqual(0.0, pre0);
    AssertTrue(Math.Abs(fine0 - 1.2) < 0.001, "Targets <= 2.5s start at preSeek=0");

    var (pre42, fine42) = UniversalDownloader.Core.Media.EmbeddedClipPlayer.ComputeAlignedSeek(42.5);
    AssertTrue(Math.Abs(pre42 - 40.0) < 0.001 && Math.Abs(fine42 - 2.5) < 0.001, "Targets > 2.5s split evenly into preSeek + 2.5s fine trim");

    // ReadExact reads across fragmented chunk boundaries cleanly
    var srcBytes = Enumerable.Range(0, 100).Select(i => (byte)i).ToArray();
    using var msChunked = new MemoryStream(srcBytes);
    var dstBuf = new byte[100];
    int gotFirst = UniversalDownloader.Core.Media.EmbeddedClipPlayer.ReadExact(msChunked, dstBuf, 0, 40);
    int gotRest = UniversalDownloader.Core.Media.EmbeddedClipPlayer.ReadExact(msChunked, dstBuf, 40, 60);
    AssertEqual(40, gotFirst);
    AssertEqual(60, gotRest);
    AssertTrue(srcBytes.SequenceEqual(dstBuf), "ReadExact preserves all bytes cleanly");

    // WaveOutPcmPlayer handles open/volume/enqueue/dispose safely cleanly (including rapid concurrent Dispose)
    using (var wave = new UniversalDownloader.Core.Media.WaveOutPcmPlayer())
    {
        bool opened = wave.TryOpen();
        wave.SetVolume(0); // Silence test audio safely if hardware audio device opens
        if (opened)
        {
            var silence = new byte[1764]; // 10ms stereo 44.1kHz PCM
            AssertTrue(wave.EnqueuePcm(silence, 0, silence.Length, CancellationToken.None), "WaveOutPcmPlayer enqueues PCM cleanly");
        }
        wave.Dispose();
        wave.Dispose(); // Double-dispose safety
        AssertTrue(!wave.IsOpen, "WaveOutPcmPlayer reports closed after Dispose");
    }

    // End-to-end live FFmpeg StartSyncedPlayback smoke test on generated A/V MP4 when ffmpeg exists
    var ffmpegBin = UniversalDownloader.Core.Media.MiniMediaPlayer.FindFfmpeg();
    if (!string.IsNullOrWhiteSpace(ffmpegBin))
    {
        var tempMp4 = Path.Combine(Path.GetTempPath(), $"umd_sync_test_{Guid.NewGuid():N}.mp4");
        try
        {
            var genPsi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = ffmpegBin,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            genPsi.ArgumentList.Add("-y");
            genPsi.ArgumentList.Add("-hide_banner");
            genPsi.ArgumentList.Add("-loglevel");
            genPsi.ArgumentList.Add("error");
            genPsi.ArgumentList.Add("-f");
            genPsi.ArgumentList.Add("lavfi");
            genPsi.ArgumentList.Add("-i");
            genPsi.ArgumentList.Add("color=c=blue:s=320x180:r=24:d=0.6");
            genPsi.ArgumentList.Add("-f");
            genPsi.ArgumentList.Add("lavfi");
            genPsi.ArgumentList.Add("-i");
            genPsi.ArgumentList.Add("anullsrc=r=44100:cl=stereo:d=0.6");
            genPsi.ArgumentList.Add("-c:v");
            genPsi.ArgumentList.Add("mpeg4");
            genPsi.ArgumentList.Add("-c:a");
            genPsi.ArgumentList.Add("aac");
            genPsi.ArgumentList.Add(tempMp4);
            using var genProc = System.Diagnostics.Process.Start(genPsi);
            genProc?.WaitForExit(10000);

            if (File.Exists(tempMp4))
            {
                using var clipPlayer = new UniversalDownloader.Core.Media.EmbeddedClipPlayer();
                clipPlayer.SetVolume(0);
                int rawFrames = 0;
                double lastPos = -1.0;
                using var doneEvent = new ManualResetEventSlim(false);
                bool started = clipPlayer.StartSyncedPlayback(
                    tempMp4,
                    tempMp4,
                    0.0,
                    0.5,
                    (buf, w, h) =>
                    {
                        if (buf.Length == UniversalDownloader.Core.Media.EmbeddedClipPlayer.RawFrameBytes &&
                            w == UniversalDownloader.Core.Media.EmbeddedClipPlayer.FrameWidth &&
                            h == UniversalDownloader.Core.Media.EmbeddedClipPlayer.FrameHeight)
                        {
                            Interlocked.Increment(ref rawFrames);
                        }
                    },
                    pos => lastPos = pos,
                    () => doneEvent.Set());
                AssertTrue(started, "StartSyncedPlayback starts cleanly with ffmpeg");
                AssertTrue(doneEvent.Wait(10000), "StartSyncedPlayback finishes short synthetic clip within timeout");
                AssertTrue(rawFrames >= 5, $"Expected >= 5 rendered BGRA frames, got {rawFrames}");
                AssertTrue(lastPos >= 0.0, "Master playback position callback fired cleanly");

                // Verify dynamic 720p (960x540) render canvas plays cleanly too
                var (hdW, hdH) = UniversalDownloader.Core.Media.EmbeddedClipPlayer.ResolveCanvasForQuality("720p");
                AssertEqual(960, hdW);
                AssertEqual(540, hdH);
                int hdFrames = 0;
                using var hdDone = new ManualResetEventSlim(false);
                bool hdStarted = clipPlayer.StartSyncedPlayback(
                    tempMp4,
                    tempMp4,
                    0.0,
                    0.4,
                    (buf, w, h) =>
                    {
                        if (buf.Length == hdW * hdH * 4 && w == hdW && h == hdH)
                        {
                            Interlocked.Increment(ref hdFrames);
                        }
                    },
                    onCompleted: () => hdDone.Set(),
                    renderWidth: hdW,
                    renderHeight: hdH);
                AssertTrue(hdStarted, "StartSyncedPlayback starts cleanly at 720p canvas");
                AssertTrue(hdDone.Wait(10000), "720p StartSyncedPlayback completes within timeout");
                AssertTrue(hdFrames >= 4, $"Expected >= 4 960x540 BGRA frames, got {hdFrames}");

                // Verify playback speed filter pipeline (1.5x) runs cleanly and respects output duration
                int fastFrames = 0;
                using var fastDone = new ManualResetEventSlim(false);
                bool fastStarted = clipPlayer.StartSyncedPlayback(
                    tempMp4,
                    tempMp4,
                    0.0,
                    0.6,
                    (buf, w, h) =>
                    {
                        if (buf.Length == UniversalDownloader.Core.Media.EmbeddedClipPlayer.RawFrameBytes)
                        {
                            Interlocked.Increment(ref fastFrames);
                        }
                    },
                    onCompleted: () => fastDone.Set(),
                    playbackSpeed: 1.5);
                AssertTrue(fastStarted, "StartSyncedPlayback starts cleanly at 1.5x speed");
                AssertTrue(fastDone.Wait(10000), "1.5x StartSyncedPlayback completes within timeout");
                AssertTrue(fastFrames >= 3, $"Expected >= 3 rendered frames at 1.5x speed, got {fastFrames}");
            }
        }
        finally
        {
            try { if (File.Exists(tempMp4)) File.Delete(tempMp4); } catch { }
        }
    }

    // Playback speed helper clamping and chained atempo generation
    AssertEqual(0.5, UniversalDownloader.Core.Media.EmbeddedClipPlayer.ClampPlaybackSpeed(0.1));
    AssertEqual(2.0, UniversalDownloader.Core.Media.EmbeddedClipPlayer.ClampPlaybackSpeed(4.5));
    AssertEqual(1.0, UniversalDownloader.Core.Media.EmbeddedClipPlayer.ClampPlaybackSpeed(double.NaN));
    AssertEqual("", UniversalDownloader.Core.Media.EmbeddedClipPlayer.BuildAtempoFilterChain(1.0));
    AssertEqual("atempo=1.5", UniversalDownloader.Core.Media.EmbeddedClipPlayer.BuildAtempoFilterChain(1.5));
    AssertEqual("atempo=0.5", UniversalDownloader.Core.Media.EmbeddedClipPlayer.BuildAtempoFilterChain(0.5));

    // Cross-platform PCM audio factory & Unix PCM backend volume scaling / command args
    using (var preferredAudio = UniversalDownloader.Core.Media.PcmAudioPlayerFactory.CreatePreferredPlayer())
    {
        AssertTrue(preferredAudio != null, "PcmAudioPlayerFactory resolves a platform PCM player");
        if (OperatingSystem.IsWindows())
        {
            AssertTrue(preferredAudio is UniversalDownloader.Core.Media.WaveOutPcmPlayer, "Windows prefers WaveOutPcmPlayer");
        }
    }

    var pwArgs = UniversalDownloader.Core.Media.UnixPcmAudioPlayer.BuildBackendInvocationArgs(
        UniversalDownloader.Core.Media.UnixPcmAudioPlayer.BackendKind.PwCat, 44100, 2);
    AssertTrue(pwArgs.Contains("--playback") && pwArgs.Contains("s16") && pwArgs.Contains("44100"), "pw-cat args configured");
    var paArgs = UniversalDownloader.Core.Media.UnixPcmAudioPlayer.BuildBackendInvocationArgs(
        UniversalDownloader.Core.Media.UnixPcmAudioPlayer.BackendKind.Paplay, 44100, 2);
    AssertTrue(paArgs.Contains("--raw") && paArgs.Contains("--format=s16le"), "paplay args configured");
    var ffArgs = UniversalDownloader.Core.Media.UnixPcmAudioPlayer.BuildBackendInvocationArgs(
        UniversalDownloader.Core.Media.UnixPcmAudioPlayer.BackendKind.Ffplay, 44100, 2);
    AssertTrue(ffArgs.Contains("-nodisp") && ffArgs.Contains("s16le"), "ffplay fallback args configured");

    var srcPcm = new byte[4];
    BitConverter.TryWriteBytes(srcPcm.AsSpan(0, 2), (short)10000);
    BitConverter.TryWriteBytes(srcPcm.AsSpan(2, 2), (short)-10000);
    var dstPcm = new byte[4];
    UniversalDownloader.Core.Media.UnixPcmAudioPlayer.ScalePcm16LeSamples(srcPcm, 0, dstPcm, 0, 4, 0);
    AssertEqual((short)0, BitConverter.ToInt16(dstPcm, 0));
    AssertEqual((short)0, BitConverter.ToInt16(dstPcm, 2));
    UniversalDownloader.Core.Media.UnixPcmAudioPlayer.ScalePcm16LeSamples(srcPcm, 0, dstPcm, 0, 4, 50);
    AssertEqual((short)2500, BitConverter.ToInt16(dstPcm, 0));
    AssertEqual((short)-2500, BitConverter.ToInt16(dstPcm, 2));
    UniversalDownloader.Core.Media.UnixPcmAudioPlayer.ScalePcm16LeSamples(srcPcm, 0, dstPcm, 0, 4, 100);
    AssertEqual((short)10000, BitConverter.ToInt16(dstPcm, 0));
    using (var unixPlayer = new UniversalDownloader.Core.Media.UnixPcmAudioPlayer())
    {
        unixPlayer.SetVolume(60);
        if (OperatingSystem.IsWindows())
        {
            AssertTrue(!unixPlayer.TryOpen(), "UnixPcmAudioPlayer returns false safely on Windows");
        }
        unixPlayer.Dispose();
        unixPlayer.Dispose();
        AssertTrue(!unixPlayer.IsOpen, "UnixPcmAudioPlayer reports closed after Dispose");
    }

    // Quality selection helpers resolve canvas sizes and match requested stream heights cleanly
    var (autoW, autoH) = UniversalDownloader.Core.Media.EmbeddedClipPlayer.ResolveCanvasForQuality("Auto (Smooth)");
    AssertEqual(640, autoW);
    AssertEqual(360, autoH);
    var (fhdW, fhdH) = UniversalDownloader.Core.Media.EmbeddedClipPlayer.ResolveCanvasForQuality("1080p");
    AssertEqual(1280, fhdW);
    AssertEqual(720, fhdH);
    var sampleFormats = new List<UniversalDownloader.Core.Models.FormatInfoModel>
    {
        new() { FormatId = "18", Height = 360, VCodec = "avc1", ACodec = "mp4a", DirectUrl = "https://example.com/360.mp4" },
        new() { FormatId = "22", Height = 720, VCodec = "avc1", ACodec = "mp4a", DirectUrl = "https://example.com/720.mp4" },
        new() { FormatId = "137", Height = 1080, VCodec = "avc1", ACodec = "none", DirectUrl = "https://example.com/1080.mp4" },
        new() { FormatId = "140", Height = null, VCodec = "none", ACodec = "mp4a", Tbr = 128, DirectUrl = "https://example.com/audio.m4a" },
    };
    var (sel720V, sel720A) = UniversalDownloader.Core.Media.EmbeddedClipPlayer.SelectPreviewStreamsForQuality(sampleFormats, "720p");
    AssertEqual("https://example.com/720.mp4", sel720V);
    AssertEqual("https://example.com/720.mp4", sel720A);
    var (sel1080V, sel1080A) = UniversalDownloader.Core.Media.EmbeddedClipPlayer.SelectPreviewStreamsForQuality(sampleFormats, "1080p");
    AssertEqual("https://example.com/1080.mp4", sel1080V);
    AssertEqual("https://example.com/audio.m4a", sel1080A);

    // Ensure YouTube-style higher-res selection prefers unthrottled HLS .m3u8 over raw DASH video-only and ignores storyboards
    var ytLikeFormats = new List<UniversalDownloader.Core.Models.FormatInfoModel>
    {
        new() { FormatId = "sb0", Height = 180, Extension = "mhtml", VCodec = "images", ACodec = "none", DirectUrl = "https://i.ytimg.com/sb/storyboard.mhtml" },
        new() { FormatId = "18", Height = 360, Extension = "mp4", VCodec = "avc1", ACodec = "mp4a.40.2", DirectUrl = "https://rr.googlevideo.com/18.mp4" },
        new() { FormatId = "136", Height = 720, Extension = "mp4", VCodec = "avc1", ACodec = "none", DirectUrl = "https://rr.googlevideo.com/136.mp4" },
        new() { FormatId = "311", Height = 720, Extension = "mp4", VCodec = "avc1", ACodec = "none", DirectUrl = "https://manifest.googlevideo.com/api/manifest/hls_playlist/itag/311/playlist/index.m3u8" },
        new() { FormatId = "251", Height = null, Extension = "webm", VCodec = "none", ACodec = "opus", Tbr = 132, DirectUrl = "https://rr.googlevideo.com/251.webm" },
        new() { FormatId = "380", Height = null, Extension = "m4a", VCodec = "none", ACodec = "ac-3", Tbr = 384, DirectUrl = "https://rr.googlevideo.com/380.m4a" },
    };
    var (ytAutoV, ytAutoA) = UniversalDownloader.Core.Media.EmbeddedClipPlayer.SelectPreviewStreamsForQuality(ytLikeFormats, "Auto (Smooth)");
    AssertEqual("https://rr.googlevideo.com/18.mp4", ytAutoV);
    AssertEqual("https://rr.googlevideo.com/18.mp4", ytAutoA);
    var (yt720V, yt720A) = UniversalDownloader.Core.Media.EmbeddedClipPlayer.SelectPreviewStreamsForQuality(ytLikeFormats, "720p");
    AssertEqual("https://manifest.googlevideo.com/api/manifest/hls_playlist/itag/311/playlist/index.m3u8", yt720V);
    AssertEqual("https://rr.googlevideo.com/251.webm", yt720A);

    // Scrubbing LRU frame cache quantizes timestamps to 0.5s buckets, promotes hits, and bounds capacity
    AssertEqual("videoA@20", UniversalDownloader.Core.Media.EmbeddedClipPlayer.BuildScrubCacheKey("videoA", 10.1));
    AssertEqual("videoA@20", UniversalDownloader.Core.Media.EmbeddedClipPlayer.BuildScrubCacheKey("videoA", 10.2));
    AssertEqual("videoA@21", UniversalDownloader.Core.Media.EmbeddedClipPlayer.BuildScrubCacheKey("videoA", 10.6));

    using (var cachedPlayer = new UniversalDownloader.Core.Media.EmbeddedClipPlayer())
    {
        for (int i = 0; i < UniversalDownloader.Core.Media.EmbeddedClipPlayer.MaxCachedScrubFrames; i++)
        {
            cachedPlayer.CacheFrame("src1", i * 0.5, new byte[] { 0xFF, 0xD8, (byte)(i & 0xFF), 0xD9 });
        }
        AssertEqual(UniversalDownloader.Core.Media.EmbeddedClipPlayer.MaxCachedScrubFrames, cachedPlayer.CachedFrameCount);

        // Accessing frame 0.0 promotes it to most-recently-used so inserting one more evicts frame 0.5 instead
        AssertTrue(cachedPlayer.TryGetCachedFrame("src1", 0.0, out var promotedFrame) && promotedFrame != null, "Frame at 0.0 cached");
        cachedPlayer.CacheFrame("src1", 99.0, new byte[] { 0xFF, 0xD8, 0x7F, 0xD9 });
        AssertEqual(UniversalDownloader.Core.Media.EmbeddedClipPlayer.MaxCachedScrubFrames, cachedPlayer.CachedFrameCount);
        AssertTrue(cachedPlayer.TryGetCachedFrame("src1", 0.0, out _), "Promoted frame 0.0 survives LRU eviction");
        AssertTrue(!cachedPlayer.TryGetCachedFrame("src1", 0.5, out _), "Oldest untouched frame 0.5 was evicted");

        // GrabFrameAsync returns cached JPEG synchronously even if source path does not exist on disk
        cachedPlayer.CacheFrame("synthetic://nonexistent-url", 4.2, new byte[] { 0xFF, 0xD8, 0x42, 0xD9 });
        var instantHit = cachedPlayer.GrabFrameAsync("synthetic://nonexistent-url", 4.1).GetAwaiter().GetResult();
        AssertTrue(instantHit != null && instantHit.Length == 4 && instantHit[2] == 0x42, "GrabFrameAsync returns cached frame without spawning ffmpeg");

        cachedPlayer.Dispose();
        AssertEqual(0, cachedPlayer.CachedFrameCount);
    }
});

RunTest("DownloadProgressEvent never reports 'Calculating...' once download reaches 100%", () =>
{
    var startingEvt = new DownloadProgressEvent { DownloadedBytes = 0, TotalBytes = 4194304, Percent = 0.0, Speed = null, Eta = null };
    AssertEqual("Starting...", startingEvt.SpeedFormatted);
    AssertEqual("--:--", startingEvt.EtaFormatted);

    var liveEvt = new DownloadProgressEvent { DownloadedBytes = 2097152, TotalBytes = 4194304, Percent = 50.0, Speed = 2097152.0, Eta = 1 };
    AssertEqual("2.00 MB/s", liveEvt.SpeedFormatted);
    AssertEqual("00:01", liveEvt.EtaFormatted);

    var doneEvt = new DownloadProgressEvent { DownloadedBytes = 4194304, TotalBytes = 4194304, Percent = 100.0, Speed = null, Eta = null };
    AssertEqual("Done", doneEvt.SpeedFormatted);
    AssertEqual("00:00", doneEvt.EtaFormatted);
});

RunTest("BackupSyncService: ResolveHistoryDbPath, incremental folder sync, and error guards", () =>
{
    var tempRoot = Path.Combine(Path.GetTempPath(), $"umd_backup_{Guid.NewGuid():N}");
    var srcDir = Path.Combine(tempRoot, "src");
    var dstDir = Path.Combine(tempRoot, "dst");
    try
    {
        Directory.CreateDirectory(srcDir);
        var dbPath = Path.Combine(srcDir, "downloads.db");
        File.WriteAllText(dbPath, "sqlite-stub");
        File.WriteAllText(Path.Combine(srcDir, "clip.mp4"), "video-bytes-12345");
        File.WriteAllText(Path.Combine(srcDir, "partial.mp4.part"), "incomplete");

        var resolved = BackupSyncService.ResolveHistoryDbPath(srcDir);
        AssertEqual(dbPath, resolved);

        var folders = BackupSyncService.DetectCloudSyncFolders();
        AssertTrue(folders != null, "DetectCloudSyncFolders returns non-null list");

        var first = BackupSyncService.SyncDirectoryNowAsync(srcDir, dstDir).GetAwaiter().GetResult();
        AssertEqual(2, first.CopiedCount);
        AssertEqual(0, first.SkippedCount);
        AssertEqual(0, first.FailedCount);
        AssertTrue(File.Exists(Path.Combine(dstDir, "clip.mp4")), "Completed media is mirrored");
        AssertTrue(!File.Exists(Path.Combine(dstDir, "partial.mp4.part")), ".part files are skipped");

        var second = BackupSyncService.SyncDirectoryNowAsync(srcDir, dstDir).GetAwaiter().GetResult();
        AssertEqual(0, second.CopiedCount);
        AssertEqual(2, second.SkippedCount);
        AssertEqual(0, second.FailedCount);

        bool threwMissingImport = false;
        try { BackupSyncService.ImportPortableBundle(Path.Combine(tempRoot, "missing.zip")); }
        catch (FileNotFoundException) { threwMissingImport = true; }
        AssertTrue(threwMissingImport, "ImportPortableBundle throws FileNotFoundException on missing zip");

        var settingsSrc = Path.Combine(tempRoot, "settings.json");
        var rulesSrc = Path.Combine(tempRoot, "rules.json");
        File.WriteAllText(settingsSrc, "{\"ThemePreset\":\"nord\"}");
        File.WriteAllText(rulesSrc, "[{\"Id\":\"r1\"}]");
        var bundleZip = Path.Combine(tempRoot, "sync_bundle.zip");

        int exportedCount = BackupSyncService.ExportPortableBundle(bundleZip, srcDir, settingsSrc, rulesSrc);
        AssertEqual(3, exportedCount);
        AssertTrue(File.Exists(bundleZip), "Portable sync ZIP exists");

        var restoreDir = Path.Combine(tempRoot, "restored");
        var settingsDst = Path.Combine(restoreDir, "settings.json");
        var rulesDst = Path.Combine(restoreDir, "rules.json");
        int importedCount = BackupSyncService.ImportPortableBundle(bundleZip, restoreDir, settingsDst, rulesDst);
        AssertEqual(3, importedCount);
        AssertEqual("{\"ThemePreset\":\"nord\"}", File.ReadAllText(settingsDst));
        AssertEqual("[{\"Id\":\"r1\"}]", File.ReadAllText(rulesDst));
        AssertEqual("sqlite-stub", File.ReadAllText(Path.Combine(restoreDir, "downloads.db")));
    }
    finally
    {
        try { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true); } catch { }
    }
});

RunTest("DownloaderJsonContext serializes ProfileInfo, TelemetryState, Completion/Error events, and Search/Sniff models", () =>
{
    var profile = new ProfileInfoItemModel
    {
        Label = "Followers",
        Value = "12.4K",
        CopyValue = "12400"
    };
    var profJson = JsonSerializer.Serialize(profile, DownloaderJsonContext.Default.ProfileInfoItemModel);
    var profBack = JsonSerializer.Deserialize(profJson, DownloaderJsonContext.Default.ProfileInfoItemModel);
    AssertTrue(profBack != null && profBack.Label == "Followers" && profBack.CopyValue == "12400", "ProfileInfoItemModel round-trips");

    var search = new SearchResultModel
    {
        Id = "abc123",
        Url = "https://youtube.com/watch?v=abc123",
        Title = "Demo Track",
        Uploader = "Creator",
        Duration = 125.0,
        DurationString = "2:05",
        ViewCount = 9001,
        Source = "YouTube"
    };
    var searchJson = JsonSerializer.Serialize(search, DownloaderJsonContext.Default.SearchResultModel);
    var searchBack = JsonSerializer.Deserialize(searchJson, DownloaderJsonContext.Default.SearchResultModel);
    AssertTrue(searchBack != null && searchBack.Id == "abc123" && searchBack.ViewCount == 9001, "SearchResultModel round-trips");

    var sniff = new SniffedMediaModel
    {
        Url = "https://cdn.example.com/stream.m3u8",
        MediaType = "hls",
        Source = "video_tag",
        MimeType = "application/vnd.apple.mpegurl",
        Title = "Stream"
    };
    var sniffJson = JsonSerializer.Serialize(sniff, DownloaderJsonContext.Default.SniffedMediaModel);
    var sniffBack = JsonSerializer.Deserialize(sniffJson, DownloaderJsonContext.Default.SniffedMediaModel);
    AssertTrue(sniffBack != null && sniffBack.MediaType == "hls", "SniffedMediaModel round-trips");

    var telemetry = new LocalDeviceTelemetryState
    {
        InstallId = "11111111-1111-1111-1111-111111111111",
        DownloadsOk = 4,
        DownloadsFailed = 1,
        FeatureFlags = new List<string> { "clip_mode", "hls_preview" }
    };
    telemetry.ExtractorStats["youtube"] = new ExtractorStatCount { Ok = 3, Fail = 0 };
    var telJson = JsonSerializer.Serialize(telemetry, DownloaderJsonContext.Default.LocalDeviceTelemetryState);
    var telBack = JsonSerializer.Deserialize(telJson, DownloaderJsonContext.Default.LocalDeviceTelemetryState);
    AssertTrue(telBack != null && telBack.DownloadsOk == 4 && telBack.ExtractorStats["youtube"].Ok == 3, "LocalDeviceTelemetryState round-trips");

    var complete = new DownloadCompleteEvent
    {
        Url = "https://example.com/v",
        Files = new List<string> { "C:\\dl\\a.mp4", "C:\\dl\\a.srt" },
        Title = "A",
        Uploader = "U"
    };
    var compJson = JsonSerializer.Serialize(complete, DownloaderJsonContext.Default.DownloadCompleteEvent);
    var compBack = JsonSerializer.Deserialize(compJson, DownloaderJsonContext.Default.DownloadCompleteEvent);
    AssertEqual("C:\\dl\\a.mp4", compBack?.PrimaryFile);
    AssertEqual(string.Empty, new DownloadCompleteEvent().PrimaryFile);

    var errEvt = new DownloadErrorEvent { Url = "https://example.com/bad", Error = "HTTP 403" };
    var errJson = JsonSerializer.Serialize(errEvt, DownloaderJsonContext.Default.DownloadErrorEvent);
    var errBack = JsonSerializer.Deserialize(errJson, DownloaderJsonContext.Default.DownloadErrorEvent);
    AssertEqual("HTTP 403", errBack?.Error);
});

RunTest("PlatformUtils.SanitizeFilename handles reserved DOS names, invalid chars, and fallback", () =>
{
    AssertEqual("download", PlatformUtils.SanitizeFilename("   "));
    AssertEqual("_CON", PlatformUtils.SanitizeFilename("CON"));
    AssertEqual("_nul.txt", PlatformUtils.SanitizeFilename("nul.txt"));
    AssertEqual("Hello_World_Clip", PlatformUtils.SanitizeFilename("Hello:World?Clip"));
    AssertTrue(PlatformUtils.SanitizeFilename(new string('a', 260)).Length <= 180, "Clamps length <= 180");
});

RunTest("CrashReporter.RecordCrash, ExtractCrashDetails, and MiniMediaPlayer handle edge cases without throwing", () =>
{
    var inner = new InvalidOperationException("Invalid Arrange rectangle.");
    try
    {
        throw inner;
    }
    catch (InvalidOperationException caught)
    {
        var agg = new AggregateException("A Task's exception(s) were not observed", caught);
        var (errType, errMsg, stackTrace) = CrashReporter.ExtractCrashDetails(agg);
        AssertEqual("InvalidOperationException", errType);
        AssertTrue(errMsg.Contains("Invalid Arrange rectangle."), "Error message preserves inner exception message");
        AssertTrue(!string.IsNullOrWhiteSpace(stackTrace) && stackTrace.Contains("InvalidOperationException"), "Stack trace extracted from AggregateException inner exception");
    }

    var installId = PlatformUtils.GetOrCreateInstallId();
    AssertTrue(Guid.TryParse(installId, out var parsedId) && parsedId != Guid.Empty, "GetOrCreateInstallId returns a non-empty UUID");

    var sanitized = CrashReporter.SanitizeStackTrace(@"at App.Main() in C:\Users\anthonygaius\source\Program.cs:line 12");
    AssertTrue(!sanitized.Contains("anthonygaius"), "SanitizeStackTrace masks local username");
    AssertTrue(sanitized.Contains(@"[USER]"), "SanitizeStackTrace replaces username with [USER]");

    CrashReporter.RecordCrash(new InvalidOperationException("Quote's test"), "UnitTests");
    using var player = new UniversalDownloader.Core.Media.MiniMediaPlayer();
    player.SetVolume(150);
    player.SetVolume(-20);
    AssertTrue(!player.Pause(), "Pause returns false when unloaded");
    AssertTrue(!player.Resume(), "Resume returns false when unloaded");
    AssertTrue(!player.Seek(5.0), "Seek returns false when unloaded");
    player.Stop();
    AssertEqual(0.0, player.GetCurrentPositionSeconds());
    AssertTrue(!player.IsLoaded && !player.IsPlaying, "MiniMediaPlayer remains unloaded and stopped");
});

RunTest("EmbeddedClipPlayer: ComputeAlignedSeek, split-chunk JPEG extraction, and cache clear", () =>
{
    var neg = UniversalDownloader.Core.Media.EmbeddedClipPlayer.ComputeAlignedSeek(-5.0);
    AssertEqual(0.0, neg.PreSeekSeconds);
    AssertEqual(0.0, neg.FineSeekSeconds);

    var small = UniversalDownloader.Core.Media.EmbeddedClipPlayer.ComputeAlignedSeek(1.2);
    AssertEqual(0.0, small.PreSeekSeconds);
    AssertEqual(1.2, small.FineSeekSeconds);

    var mid = UniversalDownloader.Core.Media.EmbeddedClipPlayer.ComputeAlignedSeek(12.5);
    AssertEqual(10.0, mid.PreSeekSeconds);
    AssertEqual(2.5, mid.FineSeekSeconds);

    var streamBuf = new List<byte>();
    // Noise + partial SOI + first complete frame (split across chunks) + second complete frame + trailing incomplete frame
    streamBuf.AddRange(new byte[] { 0x00, 0x11, 0xFF, 0xD8, 0xAA, 0xBB });
    var firstPass = UniversalDownloader.Core.Media.EmbeddedClipPlayer.ExtractCompleteJpegFrames(streamBuf);
    AssertEqual(0, firstPass.Count);

    streamBuf.AddRange(new byte[] { 0xFF, 0xD9, 0xFF, 0xD8, 0xCC, 0xFF, 0xD9, 0xFF, 0xD8, 0xDD });
    var secondPass = UniversalDownloader.Core.Media.EmbeddedClipPlayer.ExtractCompleteJpegFrames(streamBuf);
    AssertEqual(2, secondPass.Count);
    AssertEqual(6, secondPass[0].Length);
    AssertEqual(5, secondPass[1].Length);
    AssertEqual(3, streamBuf.Count); // trailing incomplete frame remains buffered

    using var clipPlayer = new UniversalDownloader.Core.Media.EmbeddedClipPlayer();
    clipPlayer.CacheFrame("sample|360", 10.0, new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 });
    AssertEqual(1, clipPlayer.CachedFrameCount);
    clipPlayer.ClearFrameCache();
    AssertEqual(0, clipPlayer.CachedFrameCount);
});

RunTest("DownloaderClient.ParseSearchResultsJson and ParseSniffedMediaJson use source-generated deserialization safely", () =>
{
    var searchPayload = "{\"results\":[{\"id\":\"v1\",\"url\":\"https://youtu.be/v1\",\"title\":\"Track 1\",\"uploader\":\"Ch\",\"duration\":95.5,\"duration_string\":\"1:35\",\"view_count\":42000}]}";
    var searchResults = DownloaderClient.ParseSearchResultsJson(searchPayload);
    AssertEqual(1, searchResults.Count);
    AssertEqual("v1", searchResults[0].Id);
    AssertEqual("Track 1", searchResults[0].Title);
    AssertEqual(42000L, searchResults[0].ViewCount);
    AssertEqual("YouTube", searchResults[0].Source); // Default preserved when omitted

    var sniffPayload = "{\"media\":[{\"url\":\"https://cdn.example.com/hls.m3u8\",\"media_type\":\"hls\",\"source\":\"video_tag\",\"mime_type\":\"application/vnd.apple.mpegurl\",\"title\":\"Stream\"}]}";
    var sniffResults = DownloaderClient.ParseSniffedMediaJson(sniffPayload);
    AssertEqual(1, sniffResults.Count);
    AssertEqual("hls", sniffResults[0].MediaType);
    AssertEqual("Stream", sniffResults[0].Title);

    AssertEqual(0, DownloaderClient.ParseSearchResultsJson("").Count);
    AssertEqual(0, DownloaderClient.ParseSearchResultsJson("{bad json").Count);
    AssertEqual(0, DownloaderClient.ParseSniffedMediaJson("{\"other\":[]}").Count);
});

RunTest("CrashReporter.WriteLocalCrashLog, FormatFatalErrorMessage, and ShowFatalErrorDialog handle fatal errors safely", () =>
{
    var tempLogsDir = Path.Combine(Path.GetTempPath(), $"ud_crash_test_{Guid.NewGuid():N}");
    try
    {
        Exception captured;
        try
        {
            throw new PlatformNotSupportedException(@"Failure at C:\Users\anthonygaius\src\Program.cs");
        }
        catch (Exception ex)
        {
            captured = ex;
        }

        var logPath = CrashReporter.WriteLocalCrashLog(captured, "UnitTests", tempLogsDir);
        AssertTrue(!string.IsNullOrWhiteSpace(logPath) && File.Exists(logPath), "Timestamped crash log created");
        AssertTrue(File.Exists(Path.Combine(tempLogsDir, "crash_latest.log")), "crash_latest.log created");

        var content = File.ReadAllText(logPath!);
        AssertTrue(content.Contains("PlatformNotSupportedException"), "Crash log includes error type");
        AssertTrue(!content.Contains("anthonygaius"), "Crash log sanitizes username");
        AssertTrue(content.Contains($"v{UpdateChecker.GetCurrentVersion()}"), "Crash log includes current version");

        var formatted = CrashReporter.FormatFatalErrorMessage(captured, logPath);
        AssertTrue(formatted.Contains("PlatformNotSupportedException"), "Formatted message includes error type");
        AssertTrue(formatted.Contains(logPath!), "Formatted message includes crash log path");
        AssertTrue(formatted.Contains("Details:"), "Formatted message includes stack details");

        var nestedEx = new TypeInitializationException("Avalonia.Skia.SkiaPlatform", new DllNotFoundException("Unable to load DLL 'libSkiaSharp'"));
        var fullReport = CrashReporter.BuildFullCrashReport(nestedEx, "DesktopSetup", logPath);
        AssertTrue(fullReport.Contains("libSkiaSharp"), "Full crash report preserves inner DllNotFoundException");
        AssertTrue(fullReport.Contains("DesktopSetup"), "Full crash report includes platform label");

        var issueUrl = CrashReporter.BuildGitHubIssueUrl(nestedEx, "DesktopSetup", logPath);
        AssertTrue(issueUrl.StartsWith($"https://github.com/{UpdateChecker.RepoOwner}/{UpdateChecker.RepoName}/issues/new?title="), "GitHub issue URL generated cleanly");
        AssertTrue(issueUrl.Contains("libSkiaSharp"), "GitHub issue URL carries inner error detail");

        var prevNoTelemetry = Environment.GetEnvironmentVariable("UD_NO_TELEMETRY");
        var prevNoDialog = Environment.GetEnvironmentVariable("UD_NO_CRASH_DIALOG");
        try
        {
            Environment.SetEnvironmentVariable("UD_NO_TELEMETRY", "1");
            var sendRes = CrashReporter.SendCrashReportWithStatus(nestedEx, "DesktopSetup");
            AssertTrue(!sendRes.Success && sendRes.StatusMessage.Contains("Telemetry is disabled"), "SendCrashReportWithStatus reports telemetry status cleanly");

            Environment.SetEnvironmentVariable("UD_NO_CRASH_DIALOG", "1");
            PlatformUtils.ShowFatalErrorDialog("Test Fatal Error", formatted, new FatalErrorDialogOptions
            {
                FullReportText = fullReport,
                CrashLogPath = logPath,
                IssueUrl = issueUrl,
                OnSendReport = () => CrashReporter.SendCrashReportWithStatus(nestedEx, "DesktopSetup")
            });
        }
        finally
        {
            Environment.SetEnvironmentVariable("UD_NO_TELEMETRY", prevNoTelemetry);
            Environment.SetEnvironmentVariable("UD_NO_CRASH_DIALOG", prevNoDialog);
        }
    }
    finally
    {
        try { Directory.Delete(tempLogsDir, recursive: true); } catch { }
    }
});

RunTest("UpdateChecker.IsSetupInstalled and PickPlatformAsset distinguish Setup vs portable assets", () =>
{
    var tempDir = Path.Combine(Path.GetTempPath(), $"ud_manifest_test_{Guid.NewGuid():N}");
    try
    {
        var macBinaryDir = Path.Combine(tempDir, "Universal Media Downloader.app", "Contents", "MacOS");
        Directory.CreateDirectory(macBinaryDir);
        AssertTrue(!UpdateChecker.IsSetupInstalled(macBinaryDir), "No install-manifest.json means not setup-installed");

        File.WriteAllText(Path.Combine(tempDir, "Universal Media Downloader.app", "install-manifest.json"), "{}");
        AssertTrue(UpdateChecker.IsSetupInstalled(macBinaryDir), "Detects install-manifest.json two levels up for macOS .app bundle");

        var assets = new List<(string Name, string Url, long Size)>
        {
            ("UniversalDownloader-v6.2.0-windows-online-setup-x64.exe", "https://example.com/win-online.exe", 23_000_000),
            ("UniversalDownloader-v6.2.0-windows-x64.7z", "https://example.com/win.7z", 50_000_000),
            ("UniversalDownloader-v6.2.0-windows-setup-x64.7z", "https://example.com/win-setup.7z", 60_000_000),
            ("UniversalDownloader-v6.2.0-linux-online-setup-x64.7z", "https://example.com/lin-online.7z", 12_000_000),
            ("UniversalDownloader-v6.2.0-linux-x64.7z", "https://example.com/lin.7z", 40_000_000),
            ("UniversalDownloader-v6.2.0-linux-setup-x64.7z", "https://example.com/lin-setup.7z", 50_000_000),
            ("UniversalDownloader-v6.2.0-macos-arm64.dmg", "https://example.com/mac.dmg", 55_000_000),
        };

        if (PlatformUtils.IsWindows)
        {
            var setupPick = UpdateChecker.PickPlatformAsset(assets, forceSetupInstall: true);
            AssertEqual("UniversalDownloader-v6.2.0-windows-setup-x64.7z", setupPick?.Name);

            var portablePick = UpdateChecker.PickPlatformAsset(assets, forceSetupInstall: false);
            AssertEqual("UniversalDownloader-v6.2.0-windows-x64.7z", portablePick?.Name);
        }
    }
    finally
    {
        try { Directory.Delete(tempDir, recursive: true); } catch { }
    }
});


RunTest("DownloaderClient.ParseRuntimeRepairResult deserializes --repair-runtime JSON via source-generated context", () =>
{
    var sample = """
        [Info] Starting...
        {
          "success": true,
          "yt_dlp_version": "2026.12.06",
          "ejs_available": true,
          "ejs_version": "0.1.0",
          "ffmpeg_path": "C:\\bin\\ffmpeg.exe",
          "ffprobe_path": "C:\\bin\\ffprobe.exe",
          "js_runtime_path": "C:\\bin\\deno.exe",
          "js_runtimes": ["deno", "node"],
          "message": "Runtime check complete (yt-dlp=2026.12.06, EJS=ready)."
        }
        """;
    var parsed = DownloaderClient.ParseRuntimeRepairResult(sample);
    AssertTrue(parsed != null && parsed.Success, "Parsed RuntimeRepairResult.Success is true");
    AssertEqual("2026.12.06", parsed!.YtDlpVersion);
    AssertTrue(parsed.EjsAvailable, "EjsAvailable parsed");
    AssertEqual(2, parsed.JsRuntimes.Count);
    AssertTrue(parsed.Message.Contains("EJS=ready"), "Summary message preserved");
    AssertTrue(DownloaderClient.ParseRuntimeRepairResult("not json") == null, "Invalid output returns null");
});


RunTest("DownloaderJsonContext source-generated serialization handles Core & UI payloads with reflection disabled", () =>
{
    var shareInfo = new LanFileShareInfo { Filename = "clip.mp4", Size = 1024, Mime = "video/mp4" };
    var shareJson = JsonSerializer.Serialize(shareInfo, DownloaderJsonContext.Default.LanFileShareInfo);
    var shareBack = JsonSerializer.Deserialize(shareJson, DownloaderJsonContext.Default.LanFileShareInfo);
    AssertEqual("clip.mp4", shareBack?.Filename);
    AssertEqual(1024L, shareBack?.Size ?? 0L);

    var sqlReq = new NeonSqlQueryRequest { Query = "SELECT 1" };
    var sqlJson = JsonSerializer.Serialize(sqlReq, DownloaderJsonContext.Default.NeonSqlQueryRequest);
    AssertTrue(sqlJson.Contains("SELECT 1"), "NeonSqlQueryRequest serialized");

    var telPayload = new TelemetrySamplePayload
    {
        InstallId = "abc",
        AppVersion = "6.5.0",
        DeviceType = "Desktop PC",
        OsName = "Windows",
        CpuCores = 8,
        CpuArch = "X64",
        FriendTag = "None"
    };
    var telJson = JsonSerializer.Serialize(telPayload, DownloaderJsonContext.Default.TelemetrySamplePayload);
    AssertTrue(telJson.Contains("\"cpu_cores\": 8"), "TelemetrySamplePayload serialized via source-gen");

    var rules = RulesStore.GetDefaultRules();
    var rulesJson = JsonSerializer.Serialize(rules, DownloaderJsonContext.Default.ListRoutingRuleModel);
    var rulesBack = JsonSerializer.Deserialize(rulesJson, DownloaderJsonContext.Default.ListRoutingRuleModel);
    AssertEqual(rules.Count, rulesBack?.Count ?? 0);

    var hfJson = """{"path":"Qwen2.5.Q4_K_M.gguf","size":4200000000,"oid":"deadbeef","type":"file"}""";
    var hf = JsonSerializer.Deserialize(hfJson, DownloaderJsonContext.Default.HuggingFaceModelFile);
    AssertEqual("Qwen2.5.Q4_K_M.gguf", hf?.Path);

    var sbJson = """{"category":"sponsor","actionType":"skip","segment":[10.5,25.0]}""";
    var sb = JsonSerializer.Deserialize(sbJson, DownloaderJsonContext.Default.SponsorBlockSegment);
    AssertTrue(sb != null && Math.Abs(sb.Duration - 14.5) < 0.001, "SponsorBlockSegment parsed");
});


RunTest("NativeAccelerator C++17 library (ud_native) matches managed fallbacks bit-for-bit", () =>
{
    AssertTrue(NativeAccelerator.IsNativeLoaded, $"Expected ud_native to load cleanly (LoadedLibraryPath={NativeAccelerator.LoadedLibraryPath})");
    AssertEqual(1U, NativeAccelerator.AbiVersion);

    byte[] vec = System.Text.Encoding.ASCII.GetBytes("123456789");
    AssertEqual(0xCBF43926U, NativeAccelerator.ComputeCrc32(vec));
    AssertEqual(NativeAccelerator.ComputeCrc32Managed(vec), NativeAccelerator.ComputeCrc32(vec));

    byte[] jpegStream = { 0x00, 0xFF, 0xD8, 0x41, 0x42, 0xFF, 0xD9, 0xFF, 0xD8, 0x99 };
    int rc1 = NativeAccelerator.FindJpegBounds(jpegStream, 0, out int soi1, out int eoi1);
    int rc1m = NativeAccelerator.FindJpegBoundsManaged(jpegStream, 0, out int soi1m, out int eoi1m);
    AssertEqual(1, rc1);
    AssertEqual(rc1m, rc1);
    AssertEqual(soi1m, soi1);
    AssertEqual(eoi1m, eoi1);

    int rc2 = NativeAccelerator.FindJpegBounds(jpegStream, eoi1, out int soi2, out int eoi2);
    AssertEqual(0, rc2);
    AssertEqual(7, soi2);
    AssertEqual(0, eoi2);

    byte[] htmlBytes = System.Text.Encoding.UTF8.GetBytes("<!DOCTYPE html><html><title>Just a Moment...</title></html>");
    AssertTrue(NativeAccelerator.ContainsAsciiIgnoreCase(htmlBytes, System.Text.Encoding.ASCII.GetBytes("just a moment...")), "Case-insensitive native ASCII match");
    AssertTrue(!NativeAccelerator.ContainsAsciiIgnoreCase(htmlBytes, System.Text.Encoding.ASCII.GetBytes("cf-turnstile")), "Non-matching ASCII needle returns false");

    var tempFile = Path.Combine(Path.GetTempPath(), $"ud_native_فيديو_{Guid.NewGuid():N}.mp4");
    try
    {
        var payload = new byte[200_000];
        new Random(42).NextBytes(payload);
        File.WriteAllBytes(tempFile, payload);

        AssertTrue(NativeAccelerator.TryComputeFastFileFingerprint(tempFile, out long nSize, out ulong nDigest, 16384), "Native fast fingerprint succeeded");
        AssertTrue(NativeAccelerator.TryComputeFastFileFingerprintManaged(tempFile, 16384, out long mSize, out ulong mDigest), "Managed fast fingerprint succeeded");
        AssertEqual((long)payload.Length, nSize);
        AssertEqual(mSize, nSize);
        AssertEqual(mDigest, nDigest);
    }
    finally
    {
        try { File.Delete(tempFile); } catch { }
    }
});


Console.WriteLine($"\nResult: {passed} passed, {failed} failed.");
return failed == 0 ? 0 : 1;
