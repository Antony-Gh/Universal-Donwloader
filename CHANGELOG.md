# Changelog

All notable changes to **Universal Media Downloader** are documented in this file.

## [9.1.0] - 2027-01-02

### Dynamic 6-State Download Dock, Profiles CRUD, Race-Safe Media Preview & Deduplicated Notifications

Universal Media Downloader v9.1.0 refines the Fluent Midnight desktop experience by turning every control on the Download workspace into a live, engine-integrated workflow.

### Fixed & Added

- **6-State Dynamic Download Status Panel (`MainWindow.axaml`, `MainWindow.Shell.cs`, `MainWindow.axaml.cs`)**:
  - Bottom `DownloadSummaryCard` adapts in real time across **Idle**, **Preparing**, **Downloading** (live progress bar, percentage, speed, ETA), **Paused**, **Completed** (final file size, **Open File**, **Open Folder**, **New Download**), and **Failed** (human-readable error diagnosis, **Retry**, **View Logs**) driven exclusively by engine progress and completion events.
- **Dynamic Media Preview Hardening (`cli.py`, `MediaMetadataModel.cs`, `MainWindow.axaml.cs`)**:
  - Guarded asynchronous metadata and thumbnail requests with a monotonic sequence counter (`_metadataRequestSeq`) so rapid URL edits never let stale results overwrite newer entries, clearing failed URLs for retry.
  - Added vector thumbnail fallback graphics, optional `channel_avatar` rendering, engine-backed `Audio Track` availability indicator, interactive active quality-pill highlighting, and an actionable error/retry banner on failed lookups.
- **URL Validation, Drag-and-Drop, Batch Detection & Recent URLs (`UserSettings.cs`, `MainWindow.Shell.cs`)**:
  - Added `Enter`-key instant fetch/search, direct drag-and-drop URL/file handling on the Download view, malformed URL warnings, multi-URL batch detection (**Send to Queue**), and persistent **Recent Processed URLs** picker (`UserSettings.RecentUrls`).
- **Complete Download Profiles Lifecycle & Event Notifications (`MainWindow.Shell.cs`, `MainWindow.Queue.cs`)**:
  - Added inline profile creation naming, updating, renaming, two-click deletion confirmation, and startup default profile pinning (`DefaultProfileName`), alongside disabled-state video controls when Audio Only is enabled.
  - Wired deduplicated unread badge notifications across download start, pause, resume, completion, failure, cancellation, queue batch completion, and update checks, plus centered collapsed sidebar icons (`nav-collapsed`) and localized EN/AR hover tooltips.

---

## [9.0.0] - 2027-01-02

### Complete Fluent Midnight UI/UX Modernization, Collapsible Sidebar Shell, & Download Profiles

Universal Media Downloader v9.0.0 delivers a ground-up Windows 11 Fluent Dark UI/UX modernization across the entire desktop application while preserving 100% of existing engine functionality, user preferences, and bilingual EN/AR RTL support.

### Fixed & Added

- **Fluent Design Tokens & Dynamic Theme Engine (`App.axaml`, `ThemeManager.cs`)**:
  - Added centralized `DynamicResource` brush tokens (`AppBgBrush`, `SidebarBgBrush`, `HeaderBgBrush`, `CardBgBrush`, `SubCardBgBrush`, `InputBgBrush`, `BorderSubtleBrush`, `PrimaryAccentBrush`, `SecondaryAccentBrush`) and standardized inputs, dropdowns, cursors, hover/focus states, and card surfaces across `MainWindow` and all secondary dialogs.
  - Updated Default Dark theme to **Fluent Midnight** (`#0B111E` canvas, `#0E1525` sidebar, `#131B2E` elevated cards, `#162036` sub-cards, `#1D9BF0` / `#2563EB` accents) while retaining AMOLED, Nord Frost, Cyberpunk, Catppuccin, and Emerald presets.
- **Collapsible Sidebar Navigation & Dedicated Settings / About Pages (`MainWindow.axaml`, `MainWindow.Shell.cs`)**:
  - Replaced the crowded horizontal tab bar with a responsive collapsible sidebar (`Ctrl+B`, `224px` expanded <-> `68px` icon-only) grouped cleanly into **Main** (Download, Queue with live badge, Streams, History, Subscriptions), **Tools** (AI Studio, Console Logs), and **Application** (Privacy, Settings, Credits, About), plus a bottom **Engine Ready** status card.
  - Separated app-wide preferences, automation shortcuts, and local FFmpeg tools onto a dedicated **Settings** page and runtime health checks (`RepairRuntimeAsync`) onto the **About** page.
- **Redesigned Download Experience, Profiles, Empty States & Notification Center (`MainWindow.axaml`, `UserSettings.cs`)**:
  - Redesigned the **Download** page around a prominent URL bar (`Ctrl+L`, inline Clear button, Paste, Search, Sniff Page, Inspect Streams), balanced 3-column **Media Preview Card** (with real engine `upload_date`, `description`, and clickable quality pills), responsive 2-column collapsible **Download Options** sections (**Video Settings**, **Audio Settings** with synchronized `Download Audio Only` + MP3/M4A/AAC/FLAC/Opus/WAV format picker, **Performance**, **Storage**, **Authentication**, **Metadata**, and **Advanced Settings**), plus an always-visible **Download Summary & Primary Action Dock** (**Download Now**, **Add to Queue**, **Schedule Download**).
  - Added persistent `DownloadProfileModel` presets in `UserSettings`, contextual Empty States across Queue/Streams/History/Subscriptions, and a bottom-right **Notification Center** popover (`Notifications` bell badge) tracking completion, failure, and update events.

---

## [8.0.0] - 2027-01-02

### AI Subtitle Translator Studio (Offline NLLB-200 / MarianMT), Colorful Subtitles, & Track Replacement

Universal Media Downloader v8.0.0 introduces an end-to-end **AI Subtitle Translator & Colorful Sub Replacer** in AI Studio and the CLI (`--translate-subs-file`), allowing you to extract English subtitles (or auto-transcribe speech), translate offline to Arabic, French, and 15+ top languages, render vivid colorful captions, strip all old subtitle streams (`-map -0:s`), and re-align cleanly to your video.

### Fixed & Added

- **Offline NLLB-200 / MarianMT On-Demand Translation Engine (`subtitle_translator.py`, `DownloaderClient.cs`, `MainWindow.AiStudio.cs`)**:
  - Added on-demand Hugging Face model downloader (`--download-sub-model`) caching `facebook/nllb-200-distilled-600M` or lightweight `Helsinki-NLP/opus-mt-en-*` pairs directly into the user data directory with local-only offline inference once downloaded.
  - Supports **Arabic (`ar` + RTL)**, **French (`fr`)**, Spanish (`es`), German (`de`), Italian (`it`), Portuguese (`pt`), Russian (`ru`), Chinese (`zh`), Japanese (`ja`), Korean (`ko`), Turkish (`tr`), Hindi (`hi`), Dutch (`nl`), Polish (`pl`), Indonesian (`id`), Ukrainian (`uk`), Persian (`fa`), Urdu (`ur`), and English (`en`).
- **Subtitle Extraction, Colorful SRT/ASS Styling, & Alignment (`subtitles.py`)**:
  - Extracts soft English/target subtitle tracks via `ffprobe` + `ffmpeg`, falling back automatically to local Whisper AI transcription (`transcribe_media`) when no embedded subtitle stream exists.
  - Renders rich colorful `.ass` & `.srt` subtitles across 7 curated palettes (`Vibrant Gold & Cyan`, `Cyber Neon`, `Emerald Mint`, `Royal Amber & Violet`, `Coral Sunset`, `Rainbow Alternating Cues`, and `Classic`), with Unicode RLM punctuation safety (`\u200F`) for Arabic/Persian/Urdu RTL lines and millisecond sync offset (`--sub-offset-ms`).
- **Lossless Old-Subtitle Stripping & Optional Burn-In Box (`-map -0:s`)**:
  - Defaults to fast lossless container remuxing (`-c:v copy -c:a copy -map -0:s`) to delete all old subtitle streams and attach the new aligned track (`ass` in `.mkv`, `mov_text` in `.mp4` + companion `.ass`/`.srt`).
  - Optional **Burn-in Colorful ASS** (`--sub-burn-in`) and **Cover Hardcoded Old Subs** (`--sub-cover-hardcoded`, opaque `BorderStyle=3` dark box) toggles when masking burned-in captions on video frames.

---

## [7.2.0] - 2027-01-02

### Pause & Resume Downloads, Cleaner HLS Logs, & Faster Embedded-Stream Feedback

Universal Media Downloader v7.2.0 adds full Pause/Resume control over active downloads without losing partial segments or progress, silences misleading `yt-dlp` VOD HLS native-downloader warnings, and reports immediate embedded-player scan progress.

### Fixed & Added

- **Pause / Resume Download Controls (`MainWindow.axaml(.cs)`, `DownloaderClient.cs`, `Localization.cs`)**:
  - Added a dedicated **Pause / Resume** button (`PauseResumeButton` with EN/AR translations) alongside **Cancel** in the Download action bar.
  - Added `DownloaderClient.Pause()` and pause-aware cancellation handling in `RunProcessAsync`, preserving downloaded bytes, percentage, and `.part`/HLS segments on Pause and resuming cleanly with `--continue`.
  - Clicking **Cancel** during either an active or paused download clears paused state and resets controls cleanly.
- **Spurious VOD HLS Warning Suppression & Immediate Scan Status (`extractor.py`, `engine.py`)**:
  - Filtered `Live HLS streams are not supported by the native downloader` out of visible warnings in `YTDLPLogger` so non-livestream `.m3u8` downloads keep Console Logs clean.
  - Emits an immediate `"extracting"` status stage (`Scanning embedded player for direct media stream...`) when entering recursive iframe resolution.

---

## [7.1.0] - 2027-01-02

### Generic TLS 403 Recovery, Packed Player Unpacker, & Recursive Embed Stream Resolution

Universal Media Downloader v7.1.0 resolves `HTTP Error 403: Forbidden` and `Unsupported URL` failures on standalone/generic streaming sites that gate Python's default TLS stack or hide HLS/MP4 playlists inside nested `<iframe>` layers and Dean Edwards `p,a,c,k,e,d` scripts.

### Fixed & Added

- **Browser TLS Impersonation Fallback (`sniffer.py`, `extractor.py`)**:
  - Added automatic `ImpersonateTarget("chrome")` retry in `YTDLPExtractor.extract_info()` and `YTDLPExtractor.download()` when non-YouTube requests encounter 403/Cloudflare TLS rejections without CAPTCHA challenges.
  - Upgraded `sniffer.fetch_page_html()` to fall back cleanly to bundled `curl_cffi` (`impersonate="chrome"`) on HTTP 403/transport errors while failing fast with a clear prompt if an interactive CAPTCHA/Turnstile gate is present.
- **Dean Edwards Packed JS Unpacker & Recursive `<iframe>` Stream Discovery (`sniffer.py`, `engine.py`)**:
  - Added `unpack_packed_js()`, `extract_embed_urls_from_html()`, and `resolve_embedded_media_recursive()` (bounded depth, tracker-filtered, priority-sorted HLS/DASH/MP4 selection with accurate `Referer` / `Origin` tracking).
  - Wired `_fallback_generic_inspect()` and `_fallback_generic_download()` into `DownloadEngine` for `Platform.UNKNOWN`, enabling `--metadata`, `--formats`, and downloads to extract real video titles, streams, thumbnails, and clean output filenames while clarifying OpenGraph fallback status in [MainWindow.axaml.cs](file:///e:/Projects/Universal_Downloader/src/UniversalDownloader.Avalonia/MainWindow.axaml.cs).
- **HLS Progress Bar Parsing & Clean Console Logs (`DownloadProgressEvent.cs`, `DownloaderClient.cs`, `progress.py`)**:
  - Added AOT-safe flexible integer JSON converters on `DownloadProgressEvent` and integer normalization in `ProgressRenderer` so fractional HLS `total_bytes_estimate` values (`165117056.0`, `1109600409.6`) drive the UI Progress Bar smoothly instead of leaking raw JSON lines into Console Logs.

---

## [7.0.0] - 2027-01-02

### Deep-Link Protocol Loading (`downloader://`), Single-Instance Mutex/De-Elevation, & Theme Persistence Fix

Universal Media Downloader v7.0.0 fixes `downloader://` and `udloader://` protocol links so host-only links (such as `downloader://www.youtube.com/watch?v=...`) normalize cleanly and load immediately in the active window, enforces true single-instance locking with de-elevated post-install launch to stop duplicate background tray processes, and isolates UI tests so your chosen theme is never overwritten on new installs.

### Fixed & Added

- **Scheme-Free Protocol Normalization & Active Window Loading (`Program.cs`, `MainWindow.axaml.cs`)**:
  - Updated `Program.NormalizeArgumentUrl()` to restore `https://` on scheme-less `downloader://` / `udloader://` host URLs (e.g. `downloader://www.youtube.com/watch?v=...`) and repair `http//` / `https//` prefixes stripped by browsers.
  - Updated `MainWindow.HandleIpcCommand()` and `Opened` to switch directly to the Download tab, populate the normalized URL, inspect streams immediately, and prevent background clipboard scans from overwriting active deep links.
- **Single-Instance Mutex, Fast IPC, & De-Elevated Setup Launch (`Program.cs`, `App.axaml.cs`, `SetupEngine.cs`)**:
  - Added a session-scoped OS `Mutex` (`UniversalDownloader_SingleInstance_Mutex`), non-blocking `Dispatcher.UIThread.Post` IPC dispatch, and retry forwarding so duplicate processes and multiple background tray icons are eliminated when clicking browser links or closing windows.
  - Updated `SetupEngine.LaunchInstalledApp()` on Windows to launch the installed app via `explorer.exe` when Setup ran under UAC elevation so browser links can always connect to the running app's IPC pipe, and ensured tray icons dispose cleanly on exit.
- **User Theme Persistence & UI Test Isolation (`UserSettings.cs`, `MainWindow.axaml.cs`, `UniversalDownloader.Avalonia.Tests`)**:
  - Fixed `ThemeComboBox_SelectionChanged` and `SaveUserSettings()` to respect `SuppressSaveOnCloseForTest` and added `UserSettings.SettingsPathOverride` so headless UI test runs (including theme preset cycling) never overwrite your saved `settings.json` with `emerald`.

---

## [6.11.0] - 2027-01-02

### Clean Installer Scope Paths (`Program Files\Universal-Media-Downloader`), Old Installation Replacement, & Zero-Warning Release Builds

Universal Media Downloader v6.11.0 fixes the installer so selecting **All Users** always targets `C:\Program Files\Universal-Media-Downloader` (no spaces and never falling back to a per-user `AppData` path), updates the Windows MSI directory to `Universal-Media-Downloader`, automatically removes all older/conflicting installations before placing the new build, and eliminates the `Avalonia.DesignerSupport` `IL2104` trim warning across Windows, Linux, and macOS Release builds.

### Fixed & Added

- **Scope-Aware Default Install Paths & Spaceless Program Files (`SetupPaths.cs`, `SetupMainWindow.axaml.cs`, `Program.cs`, `Package.wxs`, `build_msi.py`)**:
  - Added `SetupPaths.ResolveInitialInstallDirectory()`, `IsDirectoryMismatchedWithScope()`, and `IsLegacyInstallDirectory()` so selecting **All Users** (or passing `--all-users`) always resolves to `C:\Program Files\Universal-Media-Downloader` on Windows (and `/opt/universal-downloader` / `/Applications/Universal-Media-Downloader.app` on Unix) instead of keeping an existing per-user `AppData\Local\Programs\...` or spaced `Program Files\Universal Media Downloader` folder.
  - Updated `installer/windows/Package.wxs` and `installer/windows/build_msi.py` so the WiX MSI installer also deploys into `Program Files\Universal-Media-Downloader` without spaces while keeping Start Menu/display titles human-readable.
- **Automatic Cleanup & Replacement of Older Installations (`SetupPaths.cs`, `SetupEngine.cs`, `WindowsIntegration.cs`)**:
  - Added `SetupPaths.DetectAllExistingInstallations()` and `WindowsIntegration.TryGetAllInstalledLocationsFromRegistry()` to discover prior Setup and MSI installations across current-user, per-machine, legacy spaced, and registry locations.
  - Updated `SetupEngine.InstallAsync()` to stop running `UniversalDownloader` / `downloader` processes, uninstall legacy MSI/registry entries, delete previous installation folders and shortcuts (including across UAC elevation via `--replace-dir`), and cleanly place the new version into the selected target directory.
- **Zero-Warning Trimmed Release Publishing (`src/Directory.Build.targets`)**:
  - Excluded IDE-only `Avalonia.DesignerSupport.dll` from `Release` publish inputs (`ResolvedFileToPublish` and dependency items) so trimmed single-file builds for `win-x64`, `linux-x64`, and `osx-x64` produce zero `IL2104` warnings while preserving `Debug` XAML designer support.

---

## [6.10.0] - 2027-01-02

### Setup Single-File `libSkiaSharp` Fix & Interactive Copy/Send Crash Dialog

Universal Media Downloader v6.10.0 fixes the `DllNotFoundException: Unable to load DLL 'libSkiaSharp'` startup crash on standalone `UniversalDownloader-Setup` installers, enforces isolated empty-directory GUI smoke tests in CI & Releases, bundles `ud_native` inside single-file desktop builds, and introduces a native crash dialog with scrollable details, **Copy Error**, **Send to Developer**, and **Report on GitHub**.

### Fixed & Added

- **Setup Single-File Native Library Bundling & Isolated Smoke Verification (`release.yml`, `ci.yml`, `build_and_publish.py`, `SetupMainWindow.axaml.cs`, `MainWindow.axaml.cs`)**:
  - Switched Windows and Linux `UniversalDownloader.Setup` builds back to self-contained trimmed single-file (`PublishSingleFile=true`, `IncludeNativeLibrariesForSelfExtract=true`, `PublishTrimmed=true`) so `libSkiaSharp`, `libHarfBuzzSharp`, and `av_libglesv2` are embedded in every standalone executable while preserving AOT/trim analyzer cleanliness and source-generated COM shortcuts.
  - Added isolated empty-directory GUI smoke checks (`UD_SETUP_SMOKE_EXIT=1` and `UD_APP_SMOKE_EXIT=1`, running directly on Windows and under `xvfb-run` on Linux) so missing native UI dependencies are caught before publishing.
  - Embedded `ud_native` (`ud_native.dll` / `libud_native.so` / `libud_native.dylib`) into single-file `UniversalDownloader.Avalonia` builds with automatic cache extraction in `NativeAccelerator`.
- **Interactive Native Crash Report Dialog (`NativeCrashDialog.cs`, `CrashReporter.cs`, `PlatformUtils.cs`, `Program.cs`)**:
  - Added a dependency-free Win32 / macOS / Linux crash report dialog that works even when Avalonia/Skia fails to initialize, featuring a scrollable stack-trace viewer, **Copy Error** clipboard button, **Send to Developer** live telemetry dispatcher (with automatic GitHub Issue fallback), and **Report on GitHub** pre-filled issue launcher.
  - Updated `Dispatcher.UIThread.UnhandledException` in both Desktop and Setup apps to catch unexpected UI exceptions and present the copy/send error dialog cleanly.

---

## [6.9.0] - 2027-01-02

### Browser Extension Store Packaging (`.zip`/`.xpi`), Cross-Platform Desktop IPC, & Framing Tests

Universal Media Downloader v6.9.0 adds store-ready Chrome Web Store `.zip` and Firefox AMO `.xpi` extension packages to every release, enables cross-platform single-instance IPC handoff on Linux and macOS over Unix domain sockets alongside deep-link query parsing, and expands Native Messaging framing tests.

### Added & Improved

- **Chrome `.zip` & Firefox `.xpi` Packaging (`scripts/package_extension.py`, `release.yml`, `build_and_publish.py`)**:
  - Added `scripts/package_extension.py` to validate Manifest V3 and Firefox `gecko.id` metadata and package `UniversalDownloader-v<ver>-browser-extension-chrome.zip` and `UniversalDownloader-v<ver>-browser-extension-firefox.xpi` alongside `.7z` and `SHA256SUMS.txt`.
- **Cross-Platform Desktop IPC & Action Deep Links (`Program.cs`, `native_host.py`)**:
  - Extended `Program.NormalizeArgumentUrl()` to unwrap action query deep links (`udloader://download?url=...`) and hardened `BuildIpcPayloadFromArgs()` against extra CLI flags (`--minimized`, `--lang`), verified via live `NamedPipeServerStream` tests.
  - Added POSIX `socket.AF_UNIX` forwarding (`CoreFxPipe_UniversalDownloader_IPC`) in `native_host.forward_to_desktop_ipc()` so browser extensions hand off URLs and cookies cleanly to active desktop GUIs on Linux and macOS as well as Windows.
- **Native Messaging & Extension Test Coverage (`test_native_host.py`, `test_browser_extension.py`, `UniversalDownloader.Avalonia.Tests`)**:
  - Added tests for truncated headers/bodies, zero-length frames, non-object JSON rejection, multi-message host streams, POSIX `AF_UNIX` IPC delivery, `.zip`/`.xpi` packaging, and Avalonia named-pipe roundtrip delivery.

---

## [6.8.0] - 2027-01-02

### C++17 Fingerprint Deduplication, Native Unit Tests, & Extractor Health Hardening

Universal Media Downloader v6.8.0 wires the C++17 `ud_native` fast file fingerprinting into SQLite history & duplicate detection for renamed/moved media, adds a standalone C++17 unit test suite (`ud_native_tests`), builds universal ARM64+x64 `libud_native.dylib` on macOS, and hardens CI extractor health checks.

### Added & Improved

- **Fast Fingerprint Deduplication (`history.py`, `duplicate_detector.py`)**:
  - Added automatic `file_fingerprint` SQLite column migration (`PRAGMA table_info(downloads)`) + index and stored O(sample_bytes) C++17 `compute_fast_fingerprint()` digests on completed downloads.
  - Extended `find_existing_duplicate()` to detect renamed/moved files in `output_dir` using byte-size prefiltering + `file_fingerprint` matching (`source="fingerprint"`).
- **Standalone C++17 Test Suite & Universal macOS Native Build (`ud_native_tests.cpp`, `CMakeLists.txt`, `build_native.py`, `release.yml`)**:
  - Added `native/ud_native_tests.cpp` + CTest target and `scripts/build_native.py --test` verification across Linux & Windows CI.
  - Added `scripts/build_native.py --arch universal` (`lipo` arm64 + x86_64) for macOS standalone `downloader` packages.
- **CI Hardening (`check_extractor_health.py`, `ci.yml`)**:
  - Added YouTube CI datacenter `HTTP Error 403` / `Video unavailable` detection backed by live oEmbed verification so AWS IP soft-blocks are accurately reported without false failures.
  - Updated `test-dotnet-windows` E2E test payload in `ci.yml` to use a valid signed Windows binary stub and piped output.

---

## [6.7.0] - 2027-01-02

### NativeAOT Installer & Source-Generated Windows COM Shortcuts

Universal Media Downloader v6.7.0 enables ahead-of-time NativeAOT compilation (`PublishAot=true`) for the cross-platform `UniversalDownloader.Setup` wizard on Windows and Linux with source-generated COM shortcut creation and automated E2E verification across both OSes.

### Added & Improved

- **Source-Generated Windows COM (`WindowsIntegration.cs`)**:
  - Replaced legacy runtime `[ComImport]` (`ShellLink`, `IShellLinkW`, `IPersistFile`) with .NET 9 source-generated `[GeneratedComInterface]`, `StrategyBasedComWrappers`, and `[LibraryImport("ole32.dll")] CoCreateInstance`, fixing shortcut creation when `BuiltInComInteropSupport` is disabled.
- **NativeAOT Setup Publishing (`UniversalDownloader.Setup.csproj`, `release.yml`, `build_and_publish.py`)**:
  - Enabled `<IsAotCompatible>true</IsAotCompatible>` and `<AllowUnsafeBlocks>true</AllowUnsafeBlocks>` in `UniversalDownloader.Setup.csproj`.
  - Switched Windows & Linux Setup builds (both offline installer and slim online setup) in `release.yml` to `-p:PublishAot=true -p:StripSymbols=true` for zero-JIT startup, with automatic trimmed single-file fallback in `build_and_publish.py`.
- **Multi-OS CI Setup E2E Verification (`ci.yml`, `UniversalDownloader.Avalonia.Tests`)**:
  - Added Linux and Windows NativeAOT `--silent` install/uninstall E2E checks in `ci.yml` (`test-dotnet` and `test-dotnet-windows`) plus automated `.lnk` shortcut creation verification in `UniversalDownloader.Avalonia.Tests`.

---

## [6.6.0] - 2027-01-01

### .NET Trimming & NativeAOT Readiness + C++17 `ud_native` Accelerator

Universal Media Downloader v6.6.0 eliminates all remaining reflection-based serialization and XAML binding paths across the .NET 9 desktop core, UI, and installer while adding an optional C++17 native acceleration shared library (`ud_native`) shared by both C# and Python.

### Added & Improved

- **Full `.NET 9` Trimming & NativeAOT Readiness (`UniversalDownloader.Core`, `Avalonia`, `Setup`)**:
  - Converted all remaining reflection `JsonSerializer` calls (`LanFileShareServer`, `HuggingFaceClient`, `PlatformUtils`, `RulesStore`, `SponsorBlockClient`, and `MainWindow`) to source-generated `DownloaderJsonContext`, and replaced `Marshal.SizeOf(typeof(...))` with generic `Marshal.SizeOf<T>()`.
  - Enabled `<IsAotCompatible>true</IsAotCompatible>`, `<JsonSerializerIsReflectionEnabledByDefault>false</JsonSerializerIsReflectionEnabledByDefault>`, `<AvaloniaUseCompiledBindingsByDefault>true</AvaloniaUseCompiledBindingsByDefault>`, `<EnableTrimAnalyzer>true</EnableTrimAnalyzer>`, and `<EnableAotAnalyzer>true</EnableAotAnalyzer>` with zero analyzer warnings.
  - Enabled `<PublishTrimmed>true</PublishTrimmed>` (`TrimMode=partial`) for `UniversalDownloader.Avalonia` releases across Windows, Linux, and macOS.
- **C++17 Native Acceleration Library (`native/ud_native.cpp`, `NativeAccelerator.cs`, `native_accel.py`)**:
  - Added a cross-platform C++17 shared library (`ud_native.dll` / `libud_native.so` / `libud_native.dylib`) built via `scripts/build_native.py` and bundled into CI and release packages.
  - Implemented `std::memchr`-accelerated JPEG SOI/EOI scanning (`EmbeddedClipPlayer.ExtractCompleteJpegFrames`), Slice-by-8 IEEE 802.3 CRC-32, zero-allocation ASCII challenge detection (`AntiHtmlGuard`), and >4 GB-safe fast media fingerprinting (`integrity.compute_fast_fingerprint`), with bit-identical C# and Python fallbacks when absent.

---

## [6.5.0] - 2026-12-29

### Automated WinGet & Homebrew CI Sync, F-Droid Build Recipe & Store Documentation

Universal Media Downloader v6.5.0 automates package manager publishing on every release (`publish-homebrew-tap` and `publish-winget` jobs), adds reproducible F-Droid / IzzyOnDroid build recipe metadata (`com.universaldownloader.app.yml`), and documents signing and store-publishing secrets.

### Added

- **F-Droid / IzzyOnDroid Recipe Generator (`scripts/generate_package_manifests.py`, `packaging/fdroid/com.universaldownloader.app.yml`)**:
  - Extended `generate_package_manifests.py` to generate F-Droid metadata aligned with `android/app/build.gradle.kts` (`versionName`, `versionCode`, `subdir: android/app`, `Tags` autoupdate).
- **Post-Release Package Manager Jobs (`.github/workflows/release.yml`, `packaging/README.md`)**:
  - Added `publish-homebrew-tap` (updates `Casks/universal-downloader.rb` when `HOMEBREW_TAP_TOKEN` is configured) and `publish-winget` (runs `wingetcreate update --submit` when `WINGET_GITHUB_TOKEN` is configured), skipping cleanly when secrets are unset.
  - Added `packaging/README.md` summarizing signing, keystore, WinGet, Homebrew, and F-Droid configuration.

---

## [6.4.0] - 2026-12-29

### Unified Engine & Runtime Repair (`--repair-runtime` / FFmpeg + Deno + EJS Verification)

Universal Media Downloader v6.4.0 introduces an end-to-end backend runtime inspection and self-repair pipeline (`--repair-runtime` / `--update-tools`) wired directly into the Desktop **Update Engine** button so FFmpeg, Deno JS runtime, `yt-dlp`, and bundled `yt_dlp_ejs` challenge scripts stay healthy together.

### Added & Improved

- **CLI Runtime Self-Repair (`ffmpeg_manager.py`, `cli.py`)**:
  - Added `repair_runtime_environment()` and `--repair-runtime` / `--update-tools` CLI flags to verify/bootstrap FFmpeg, FFprobe, Deno JS runtime, `yt-dlp`, and `yt_dlp_ejs` availability with structured `--json` telemetry.
- **Trim-Safe IPC & UI Integration (`FormatInfoModel.cs`, `DownloaderJsonContext.cs`, `DownloaderClient.cs`, `MainWindow.axaml.cs`, `Localization.cs`)**:
  - Added `RuntimeRepairResult` (source-generated via `DownloaderJsonContext`) and `DownloaderClient.RepairRuntimeAsync()`.
  - Upgraded `MainWindow.UpdateEngineButton_Click` (with EN/AR localization keys) to automatically run `RepairRuntimeAsync()` after updating `yt-dlp` and log component status (`yt-dlp`, `EJS`, `FFmpeg`, `JSRuntime`) to the user.

---

## [6.3.1] - 2026-12-29

### macOS `.dmg` Packaging Fix & Full v6.3.0 Desktop Release Rollout

Universal Media Downloader v6.3.1 fixes the macOS `hdiutil create` disk-allocation failure (`No space left on device`) in the release pipeline and publishes all v6.3.0 desktop responsiveness fixes (independent log scroll, full-width/height tray restore, non-blocking startup & history thumbnails, and clean generic-extractor logging).

### Fixed

- **macOS `.dmg` Disk Image Build (`release.yml`)**:
  - Replaced `hdiutil create -srcfolder` auto-sizing with explicit writable HFS+ sizing (stage size + 128 MB headroom), dedicated `-mountpoint`, `ditto` staging, and `UDZO` conversion, while cleaning PyInstaller intermediates between architectures.

---

## [6.3.0] - 2026-12-28

### Smooth Desktop Scrolling, Fullscreen/Tray Window Restore, Instant Startup & Clean Generic Logging

Universal Media Downloader v6.3.0 eliminates Download tab scroll hijacking, restores full-width/height maximized dimensions cleanly from the system tray and on reopen, removes the startup/history-load UI freeze, and silences harmless generic-extractor warnings.

### Fixed & Improved

- **Independent Log Auto-Scrolling (`MainWindow.axaml`, `MainWindow.axaml.cs`, `MainWindow.SearchAndLogs.cs`)**:
  - Replaced `ListBox.ScrollIntoView(...)` on `QuickLogListBox` and `MainLogListBox` with `ScrollListBoxToEndLocally()` (`innerSv.ScrollToEnd()`) and handled `RequestBringIntoViewEvent` on `DownloadTabScrollViewer` so scrolling up on the Download tab never snaps back to the bottom when logs arrive.
- **Full-Size Tray & Window Reopen Restore (`MainWindow.axaml.cs`, `App.axaml.cs`)**:
  - Fixed `ForceForeground()` (`SW_RESTORE` on Win32 was un-maximizing maximized windows back to `940x740`), now using `SW_SHOWMAXIMIZED` when restoring a maximized window.
  - Preserved `_savedWindowState` across minimize, tray hide (`Closing`), `Opened`, Drop Zone restore, `RestoreAndActivateWindow()`, and `App.ShowWindow()`.
- **Instant Startup & Freeze-Free History Loading (`DownloaderClient.cs`, `HistoryThumbnailConverter.cs`, `MainWindow.History.cs`)**:
  - Moved embedded backend SHA-256 verification/extraction and process launch PATH sanitization off the UI thread via `Task.Run`, staggered startup `LoadHistoryAsync()` / `LoadSubscriptionsAsync()` sequentially, and pre-decoded local history thumbnails off the UI thread via `HistoryThumbnailConverter.PrewarmThumbnails()` (with an 8 MB file guard).
- **Generic Extractor Warning Cleanup (`extractor.py`, `engine.py`, `logging_utils.py`)**:
  - Filtered noisy `[generic] Falling back on generic information extractor` and `Untested major version` messages to debug logs, suppressed the `! Unknown domain...` console warning in `--json-stream` GUI mode, and added update/cookie guidance only when generic extraction actually fails.

---

## [6.2.0] - 2026-12-27

### YouTube EJS Solver & 403/Format Recovery, Bilingual EN/AR Setup, Slim Installers, Signing & CI Verification

Universal Media Downloader v6.2.0 resolves YouTube `Signature solving failed` / `HTTP 403` / `Requested format is not available` failures, upgrades the custom Setup wizard with EN/AR + RTL localization, Linux `pkexec` elevation, Browser Native Messaging registration, macOS `.dmg` bundles, trimmed Slim Online Setup installers, Linux/macOS binary deduplication (~75 MB saved per archive), Windows Authenticode CI hooks, WinGet/Homebrew/F-Droid packaging, and automated Ubuntu Setup + `.deb` CI verification.

### Fixed & Added

- **YouTube EJS Solver & Format Recovery (`downloader.spec`, `ffmpeg_manager.py`, `extractor.py`, `engine.py`)**:
  - Bundled `yt_dlp_ejs` (datas, binaries, hidden imports) in PyInstaller builds so standalone binaries ship YouTube EJS challenge solver JS scripts (`core.min.js`, `lib.min.js`).
  - Enabled `remote_components=['ejs:github']`, added automatic on-demand Deno JS runtime bootstrapping (`ensure_js_runtime()`), added `js_runtimes` propagation across YouTube fallback `player_client` rotation, and added relaxed format-selector recovery with `>= 4` retry tiers on recoverable YouTube 403/EJS/format errors.
- **Custom Setup UX & Cross-Platform Parity (`UniversalDownloader.Setup`, `.github/workflows/release.yml`)**:
  - Added `SetupLocalization.cs` (EN/AR dictionaries, `CultureInfo.CurrentUICulture` auto-detection, `--lang`, header toggle, and RTL `FlowDirection` preserving LTR file paths/logs).
  - Added Linux `pkexec` elevation (`UnixIntegration.RelaunchLinuxElevated`) preserving X11/Wayland session env vars when installing/uninstalling for All Users (`/opt/universal-downloader`).
  - Added optional Browser Native Messaging host registration (`com.universaldownloader.coapp` for Chrome, Edge, and Firefox) with clean uninstall removal.
  - Added ad-hoc signed drag-to-Applications `.app` bundles inside macOS `arm64`/`x64` `.dmg` disk images.
- **Installer & Archive Size Reduction**:
  - Removed duplicate loose `dist/downloader` binaries from Linux and macOS archives (`UniversalDownloader` already embeds and extracts `downloader` cleanly), enabled Linux PyInstaller ELF `strip=True`, enabled `PublishTrimmed=true` (`TrimMode=partial`) + single-file compression on `UniversalDownloader.Setup` (~22.6 MB standalone), and added Slim Online Setup releases.
- **Signing, Packaging & Multi-OS CI Verification**:
  - Integrated `scripts/sign_windows_binary.ps1` into `release.yml`, added `scripts/generate_package_manifests.py` (WinGet v1.9.0 YAML + Homebrew Cask from `SHA256SUMS.txt`), generated EN/AR F-Droid phone screenshots under `fastlane/metadata/android/`, and added automated Ubuntu Setup `--silent` + `desktop-file-validate` + `.deb` install/purge verification and a Windows CI test job in `ci.yml`.

---

## [6.1.1] - 2026-12-27

### Hotfix: Setup Path Switching, Space-Free Install Paths & Responsive Async Extraction

Universal Media Downloader v6.1.1 fixes the Windows Setup wizard issues where toggling **All Users** did not update the destination path, removes spaces from default install folder names, and moves Setup extraction onto a background thread with automatic continuation after UAC elevation.

### Fixed & Improved

- **Space-Free Default Install Directories (`SetupPaths.cs`)**:
  - Updated default install paths to `Universal-Media-Downloader` (Windows) and `Universal-Media-Downloader.app` (macOS) while preserving detection of legacy spaced installations.
- **Dynamic Scope-to-Path Switching (`SetupMainWindow.axaml.cs`)**:
  - Fixed `Current User` / `All Users` radio-button handling so toggling scope updates `InstallDirTextBox` between `%LocalAppData%\Programs\Universal-Media-Downloader` and `%ProgramFiles%\Universal-Media-Downloader` (while preserving custom user-typed paths).
- **Non-Blocking Async Setup & Seamless UAC Continuation (`SetupEngine.cs`, `SetupModels.cs`, `WindowsIntegration.cs`, `SetupMainWindow.axaml.cs`)**:
  - Moved `SetupEngine.InstallAsync()` onto `Task.Run()` with direct streaming LZMA2 `.7z` extraction and STA COM shortcut creation, eliminating `"Not Responding"` UI freezes.
  - Added `--auto-install` so elevated UAC relaunches immediately begin installing without requiring a second click.

---

## [6.1.0] - 2026-12-27

### LZMA2 Setup Optimization, Cross-Platform Self-Updates, Linux `.deb`, macOS Signing & Fastlane AR

Universal Media Downloader v6.1.0 shrinks the cross-platform Setup installers with LZMA2 compression, extends automated Setup self-updates to Linux and macOS, adds Debian `.deb` packaging and macOS `.icns`/ad-hoc signing, adds bilingual Fastlane metadata, and upgrades CI workflows to Node 24-native actions.

### Added & Improved

- **LZMA2 Setup Payloads & Windows Manifest (`UniversalDownloader.Setup`, `build_and_publish.py`)**:
  - Embedded `setup_payload.7z` (LZMA2) inside `UniversalDownloader-Setup` alongside `.zip` compatibility and added `app.manifest` (`asInvoker`, Windows 10/11 compatibility, PerMonitorV2 DPI).
- **Cross-Platform Setup Auto-Updates (`UpdateChecker.cs`, `MainWindow.axaml.cs`)**:
  - Added `UpdateChecker.IsSetupInstalled()` (detects `install-manifest.json` in binary directory or macOS `.app` bundle root) and `TryLaunchSelfUpdate()` so Linux and macOS Setup installs extract and run `UniversalDownloader-Setup --silent --launch` automatically.
- **Linux `.deb`, macOS `.icns` + `codesign`, & CI Fixes (`.github/workflows/`, `UnixIntegration.cs`, `generate_release_notes.py`)**:
  - Fixed Linux/macOS Setup `.7z` archive output paths in `release.yml`, added `UniversalDownloader-v6.1.0-linux-x64.deb` packaging, added macOS `.icns` icon generation + ad-hoc `codesign`, and upgraded workflows to Node 24-native GitHub Actions (`checkout@v5`, `setup-python@v6`, `setup-dotnet@v5`, `setup-java@v5`, `upload-artifact@v5`, `download-artifact@v5`, `setup-gradle@v5`).
- **Fastlane Localization & Automation (`fastlane/`, `scripts/bump_version.py`)**:
  - Added Arabic Fastlane store listing (`title.txt`, `short_description.txt`, `full_description.txt`), launcher icons, and automatic EN/AR changelog generation (`<version_code>.txt`) in `bump_version.py`.

---

## [6.0.0] - 2026-12-26

### Cross-Platform Custom Avalonia Setup Wizard & Installer Architecture

Universal Media Downloader v6.0.0 introduces a custom-designed, cross-platform **Avalonia Setup Wizard** (`UniversalDownloader.Setup`) for Windows, Linux, and macOS—replacing stock MSI dialogs with a cohesive dark-themed installer supporting per-user and system-wide installs, upgrades, repairs, silent CLI automation, and clean uninstallation.

### Added & Improved

- **Custom Cross-Platform Avalonia Setup Application (`src/UniversalDownloader.Setup`)**:
  - Multi-step dark-themed Avalonia wizard (`Welcome`, `Options`, `Uninstall Confirmation`, `Progress`, `Finish/Error`) with `InstallScope` selection (`Current User` without admin prompts vs `All Users` system-wide with automatic UAC elevation on Windows), custom install folder browser, shortcut/protocol toggles, and live install log.
  - Supports embedded offline payload bundles (`setup_payload.zip`), adjacent local `.zip`/`.7z`/executable packages, and GitHub Releases online fallback, plus `--silent`, `--uninstall`, `--modify`/`--repair`, `--install-dir`, and `--remove-data` CLI flags.
- **Native OS Integration & Clean Uninstallation (`SetupEngine`, `WindowsIntegration`, `UnixIntegration`)**:
  - **Windows**: Native COM `IShellLinkW` Start Menu & Desktop shortcuts, `HKCU`/`HKLM` Add/Remove Programs registration (`UninstallString`, `ModifyPath`, `EstimatedSize`), `udloader://` and `downloader://` protocol handlers, and self-deleting uninstall cleanup.
  - **Linux**: `.desktop` launcher entry with `MimeType` protocol bindings and Uninstall action, application icon installation, CLI launcher script (`universal-downloader`), and `chmod +x` permissions.
  - **macOS**: `.app` bundle layout (`Contents/MacOS`, `Contents/Info.plist` with `CFBundleURLTypes` for `udloader` & `downloader`, `Contents/Resources`) and optional Desktop alias.
  - Tracks installed artifacts in `install-manifest.json` so uninstalls remove only installer-created files while preserving user downloads, settings, and history by default.
- **Auto-Updater & CI Release Pipeline (`UpdateChecker.cs`, `.github/workflows/release.yml`, `build_and_publish.py`, `generate_release_notes.py`)**:
  - Updated `UpdateChecker` to recognize and launch `UniversalDownloader-Setup-x64.exe` (`--silent --launch` / `--silent --all-users --launch`) alongside `.msi` and portable binaries.
  - Updated GitHub Actions and `build_and_publish.py` to build and package Setup installers for `win-x64`, `linux-x64`, `osx-arm64`, and `osx-x64`.

---

## [5.9.1] - 2026-12-25

### Hotfix: Desktop Startup Crash & Fatal Crash Error Dialogs

Universal Media Downloader v5.9.1 resolves an immediate startup crash in the v5.9.0 single-file Desktop executable and ensures any fatal startup or runtime crash writes a local crash report and displays a visible native error dialog instead of closing silently.

### Fixed & Improved

- **Fixed Avalonia Startup `PlatformNotSupportedException` (`Program.cs`)**:
  - Deferred `Dispatcher.UIThread.UnhandledException` attachment into `BuildAvaloniaApp().AfterSetup(...)` so Avalonia initializes its real platform dispatcher (`Win32DispatcherImpl` / X11 / macOS) before `Dispatcher.UIThread` is accessed, preventing `NullDispatcherImpl` from crashing `Dispatcher.MainLoop()`.
- **Visible Fatal Error Dialogs & Local Crash Logs (`Program.cs`, `CrashReporter.cs`, `PlatformUtils.cs`)**:
  - Wrapped `StartWithClassicDesktopLifetime` in top-level exception handling and updated `AppDomain.CurrentDomain.UnhandledException` (`IsTerminating`) to invoke a deduplicated fatal crash handler.
  - Added `CrashReporter.WriteLocalCrashLog()` (`%LocalApplicationData%\UniversalDownloader\logs\crash_*.log` and `crash_latest.log`), `CrashReporter.FormatFatalErrorMessage()`, synchronous telemetry flush (`CrashReporter.RecordCrashSync()`), and cross-platform native `PlatformUtils.ShowFatalErrorDialog()` (`MessageBoxW` on Windows, `osascript` on macOS, `zenity`/`kdialog`/`xmessage` on Linux).

---

## [5.9.0] - 2026-12-22

### Avalonia Layout & Crash Fixes, Resilient YouTube Inspection, Android Crash Telemetry & Analytics Policy GUI

Universal Media Downloader v5.9.0 eliminates the Avalonia `Invalid Arrange rectangle.` unobserved-task exception, adds real stack-trace and device-ID correlation across Desktop and Android crash reports, upgrades YouTube stream inspection & daily CI health monitoring, and turns the maintainer analytics dashboard into a full database & remote version-policy manager.

### Added & Improved

- **Desktop Crash & Layout Stability (`CrashReporter.cs`, `Program.cs`, `DualRingSpinner.cs`, `ClipRangeSlider.cs`, `BandwidthGraphControl.cs`, `MainWindow`)**:
  - Replaced hardcoded zero-UUID crash attribution with persistent `PlatformUtils.GetOrCreateInstallId()` and added `CrashReporter.ExtractCrashDetails()` to flatten `AggregateException` inner exceptions and sanitize stack traces.
  - Observed `TaskScheduler.UnobservedTaskException`, hooked `Dispatcher.UIThread.UnhandledException`, deferred `DualRingSpinner` geometry updates on `BoundsProperty` to `DispatcherPriority.Render`, and added `double.IsFinite()` guards across `ClipRangeSlider`, `BandwidthGraphControl`, `ProgressBar`, and `Slider` bindings.
  - Populated `yt_dlp_version` in Desktop telemetry heartbeats via `PlatformUtils.DetectBundledYtDlpVersion()`.
- **Resilient YouTube Stream Inspection & CI Health Monitoring (`extractor.py`, `engine.py`, `check_extractor_health.py`, `requirements.txt`, `extractor_health.yml`)**:
  - Captured real `yt-dlp` errors in `YTDLPLogger.last_error` so `YTDLPExtractor.extract_info()` surfaces root causes instead of generic metadata errors.
  - Updated `DownloadEngine.inspect()` to auto-detect `Platform.YOUTUBE` and rotate `player_client` profiles on retryable inspection failures.
  - Switched `yt-dlp` dependency to `yt-dlp[default]>=2026.8.19` (`yt-dlp-ejs`), enabled Deno in the daily health workflow, and added CI datacenter bot-gate verification via YouTube oEmbed.
- **Android Uncaught Crash Reporting (`UniversalDownloaderApp.kt`, `DownloaderRepository.kt`)**:
  - Added `DownloaderRepository.recordCrashBlocking()` and wired `UniversalDownloaderApp.setupCrashHandler()` to report uncaught Android crashes with real `install_id` and stack traces.
- **Full Maintainer Analytics & Remote Policy Editor (`scripts/view_analytics.py`)**:
  - Removed hardcoded GUI crash caps (`crash_limit=None`), added `extractor_stats` to device queries, joined `device_installs` onto crash reports, and added `--all-crashes` and `--full-devices` CLI flags.
  - Added an interactive **Version Policy** tab (with live impact preview, Neon `app_version_policy` persistence, and optional `version_policy.json` sync), crash/device cross-tab filtering, friend-tag editing, stack-trace management, and runtime Neon connection switching.

---

## [5.8.0] - 2026-12-19

### Playback, Queue Workflows & Modular Refactorings

Universal Media Downloader v5.8.0 refined clip playback and queue workflows across Desktop and Android, introduced deduplicated batch queue imports on Android, and modularized Win32/Desktop helpers.

### Added & Improved

- **Downloader Playback & Queue Workflows (`DownloaderClient.cs`, `MainWindow`, `DownloaderRepository.kt`, `MainViewModel.kt`)**:
  - Improved clip player synchronization, history/queue refresh behavior, and repository download handling across Desktop and Android.
- **Android Deduplicated Batch Queuing (`MainViewModel.kt`)**:
  - Added `addBatchToQueue(rawUrls)` to parse multi-line URL pastes, normalize deep links (`udloader://` and `youtu.be`), validate hosts, and deduplicate against queued URLs.
- **Desktop & Core Modularization (`MainWindow.SearchAndLogs.cs`, `MainWindow.AiStudio.cs`, `DownloaderClient.cs`, `utils/fs.py`)**:
  - Extracted Search/Logs and AI Studio handlers into partial classes, parsed Search/Sniff JSON payloads via source-generated `DownloaderJsonContext`, and unified 64-bit Win32 `WinDLL` prototypes in `universal_downloader/utils/fs.py`.

---

## [5.7.0] - 2026-12-15

### Resilient HTTP Range Resumption, Modular Desktop Architecture, Portrait Sizing & Expanded Cross-Platform Tests

Universal Media Downloader v5.7.0 strengthens download reliability, modularizes desktop queue and history handlers, aligns vertical/portrait video size estimates on Android, expands unit/UI test suites across all four runtimes, and tightens CI checks.

### Added & Improved

- **Resilient Direct Fallback `.part` Staging & HTTP `Range` Resume (`engine.py`)**:
  - Updated `_download_direct_fallback()` to stage streams inside `.mp4.part` temporary files before atomic promotion, send `Range: bytes=<offset>-` headers on partial files (`206 Partial Content` append vs `200` reset, `416` stale `.part` reset), and retry transient socket/timeout drops automatically up to the configured retry limit.
- **Core AOT JSON & Testable Portable Sync (`DownloaderJsonContext.cs`, `BackupSyncService.cs`)**:
  - Registered `SearchResultModel`, `List<SearchResultModel>`, `SniffedMediaModel`, and `List<SniffedMediaModel>` in source-generated `DownloaderJsonContext`.
  - Parameterized optional `settingsPath` and `rulesPath` overrides in `BackupSyncService.ExportPortableBundle()` and `ImportPortableBundle()` so portable ZIP backups can be tested and routed in complete isolation.
- **Desktop Partial-Class Modularization (`MainWindow.Queue.cs`, `MainWindow.History.cs`, `MainWindow.axaml.cs`)**:
  - Extracted queue management (single/batch queuing, smart scheduler, parallel semaphore execution, item move/remove/clear, URL refresh) into `MainWindow.Queue.cs` and history/subscription workflows into `MainWindow.History.cs`.
- **Android Portrait Size Estimation Parity (`Models.kt`)**:
  - Unified `StreamFormat.effectiveHeight` (`minOf(width, height)` for vertical Reels/TikTok/Shorts) across `MediaMetadata.getSupportedQualities()` and `estimateSize()` so portrait streams match exact stream sizes and accurate bitrate fallback tiers.
- **Comprehensive Test & CI Upgrades (`ci.yml`, `pytest`, `Core.Tests`, `Avalonia.Tests`, Android JUnit / Robolectric)**:
  - Enabled `pytest-cov` reporting and `./gradlew testDebugUnitTest --no-daemon` wrapper alignment in `.github/workflows/ci.yml`.
  - Added `test_core_models_and_protocol.py`, loopback proxy-bypass + backup/player/JSON coverage in `UniversalDownloader.Core.Tests`, graph/slider/theme/queue/lifecycle headless tests in `UniversalDownloader.Avalonia.Tests`, EN/AR reflection + portrait size tests in `ModelsUnitTest.kt`, and Robolectric `MainViewModelTest.kt`.

---

## [5.6.1] - 2026-12-15

### Windows Post-Download Crash Fix (`-1073741819`) & Real-Time Speed / Bandwidth Graph Fixes

Universal Media Downloader v5.6.1 resolves a 64-bit Windows `STATUS_ACCESS_VIOLATION` crash when Auto-Verify Checksum inspects the clipboard after downloading, and fixes frozen status labels, `"Calculating..."` speed readouts, and empty bandwidth charts on direct HTTP downloads.

### Fixed

- **Windows 64-Bit Clipboard Crash (`-1073741819` / `0xC0000005`) (`integrity.py`, `native_host.py`, `ffmpeg_manager.py`)**:
  - Declared explicit 64-bit `WinDLL` `argtypes`/`restype` (`wintypes.HANDLE`, `wintypes.HGLOBAL`, `wintypes.LPVOID`, `wintypes.BOOL`) for `OpenClipboard`, `GetClipboardData`, `GlobalLock`, and `GlobalUnlock` inside `_read_windows_clipboard_unicode_text()` with `try`/`finally` unlock & close guards, preventing 64-bit clipboard pointer truncation when `--auto-checksum` runs post-download.
  - Added matching 64-bit Win32 `WinDLL` prototypes for named-pipe IPC (`CreateFileW`/`WriteFile`/`CloseHandle`) and error-mode suppression (`SetErrorMode`/`SetThreadErrorMode`).
- **Stuck `"Extracting media streams..."`, `"Calculating..."` & `"Awaiting bandwidth data..."` (`progress.py`, `engine.py`, `DownloadProgressEvent.cs`, `BandwidthGraphControl.cs`, `MainWindow.axaml.cs`)**:
  - Emitted the `"downloading"` stage transition and `"finished"` post-process event in `_download_direct_fallback()` (TikTok/direct HTTP streams), computed smoothed EMA throughput & ETA in `ProgressRenderer` whenever `speed`/`eta` are omitted, and dispatched the initial progress packet immediately without delay.
  - Updated `MainWindow.OnProgressChanged` to transition `StatusLabel` to `"Downloading media (...%)"`, calculate fallback C# speed when absent, update `LiveBandwidthGraph` at `DispatcherPriority.Normal`, show `"Done"`/`"00:00"` instead of `"Calculating..."` at 100%, and draw bandwidth curves immediately from sample `#1`.

---

## [5.6.0] - 2026-12-08

### Media3 ExoPlayer on Android, Playback Speed Controls, Cross-Platform Linux/macOS Audio & Scrub Frame Cache

Universal Media Downloader v5.6.0 delivers a major cross-platform media playback upgrade: Android moves from `VideoView` to hardware-accelerated **Media3 ExoPlayer** with `MergingMediaSource` paired HD A/V playback, Desktop & Android both gain **`0.5x–2.0x` playback speed**, auto-fading **viewport HUD toast badges**, **double-click fullscreen**, **auto-hiding fullscreen controls**, an instant **`0.5s`-bucket LRU scrubbing frame cache**, synchronized **Linux & macOS PCM audio**, modularized player architecture, and zero-warning test suites.

### Added & Improved

- **Android Media3 ExoPlayer & Paired HD A/V (`MainScreen.kt`, `MainViewModel.kt`, `build.gradle.kts`)**:
  - Upgraded the inline & fullscreen Android clip player from `VideoView` to `androidx.media3:media3-exoplayer` (`1.5.1`) with `MergingMediaSource`, pairing video-only HD DASH tracks (`1080p`/`720p`) with Opus/AAC audio streams via `selectClipPreviewStreams()`.
  - Shared a single `ExoPlayer` instance across inline and fullscreen `PlayerView`s for instant, zero-rebuffer fullscreen transitions, live `STATE_BUFFERING` dual-ring spinner hooks, speed pills (`0.5x–2.0x`), `[` / `]` shortcuts, and HUD toast feedback.
- **Playback Speed (`0.5x–2.0x`), HUD Toasts & Fullscreen Cinema UX (`EmbeddedClipPlayer`, `MainWindow.axaml`, `MainWindow.Fullscreen.cs`)**:
  - Added speed scaling (`setpts=PTS/speed`, chained `atempo`, speed-scaled clip trim durations & master timeline clock reporting) alongside inline/fullscreen speed pills (`ClipSpeedButton`, `FullscreenSpeedButton`) and `[` / `]` keyboard shortcuts.
  - Added auto-fading frosted HUD toast badges (`ClipViewportToastBadge`, `FullscreenToastBadge`), smooth double-click viewport fullscreen toggle, and 2.5s inactivity auto-hide for fullscreen top/bottom bars while playing.
- **Bounded LRU Scrub Frame Cache (`EmbeddedClipPlayer`)**:
  - Cached up to 48 extracted preview JPEG frames keyed by source URL/path + `0.5s` timestamp bucket (`BuildScrubCacheKey`, `TryGetCachedFrame`, `CacheFrame`, `ClearFrameCache`), making repeat timeline scrubs and `±5s` seeks instantaneous without respawning FFmpeg.
- **Cross-Platform Linux & macOS PCM Audio Clock Backend (`IPcmAudioPlayer`, `UnixPcmAudioPlayer`)**:
  - Extracted `IPcmAudioPlayer` & `PcmAudioPlayerFactory` and implemented `UnixPcmAudioPlayer` streaming 44.1 kHz stereo `s16le` PCM to PipeWire (`pw-cat`), PulseAudio (`paplay`), ALSA (`aplay`), or `ffplay` with real-time software sample volume scaling and synchronized playback timing across Linux & macOS.
- **Code Modularization & Clean Test Coverage (`MainWindow.ClipPlayer.cs`, `MainWindow.Fullscreen.cs`, `Core.Tests`, `Avalonia.Tests`, `ModelsUnitTest.kt`)**:
  - Extracted inline clip/mini-player and fullscreen/keyboard shortcut logic from `MainWindow.axaml.cs` (6,900 -> 4,770 lines) into focused `partial class MainWindow` modules.
  - Eliminated all compiler warnings (`0 Warning(s)`) in `Avalonia.Tests` and added unit test coverage across `Core.Tests`, `Avalonia.Tests`, and Android `ModelsUnitTest`.

---

## [5.5.0] - 2026-12-08

### Embedded YouTube-Style Player, Smooth Multi-Quality Switching, Keyboard Controls & Fullscreen Cinema Mode

Universal Media Downloader v5.5.0 introduces a zero-window hardware-audio-synced embedded video player directly above the timeline slider (Desktop & Android), smooth live quality switching, comprehensive keyboard shortcuts, Fullscreen Cinema Mode across all players, custom Dual Counter-Rotating Ring loading spinners, instant History clearing, and automatic Neon version-policy synchronization on release.

### Added & Improved

- **Embedded Inline Video Player & Hardware-Audio Sync (`EmbeddedClipPlayer`, `WaveOutPcmPlayer`, `MainWindow`, `MainScreen.kt`)**:
  - Replaced external popup playback with a dedicated inline YouTube-style player stage right above the clip range slider, featuring live frame scrubbing (`GrabFrameAsync`) and zero-desync `WaveOutPcmPlayer` master-clocked BGRA frame playback on Windows + inline `VideoView` with seek/scrub spinners on Android.
  - Added `16`-frame FIFO buffering, frame-drop catch-up when video trails audio (`>65 ms`), and multi-threaded FFmpeg decoding (`-threads 0`) so video never freezes while audio continues playing.

- **Fullscreen Cinema Mode, Rich Transport Bar & Keyboard Controls (Desktop & Android)**:
  - Added in-app `ClipFullscreenOverlay` (plus Android Fullscreen `Dialog`), `Mute`/`Volume`, `-5s`/`-10s`/`+5s`/`+10s`, `Loop`, `Set Start (In)` / `Set End (Out)` across Clip Player, History Mini-Player, and Streams Mini-Player, plus global `Hand` hover cursors on clickable controls.
  - Added full keyboard shortcuts across Desktop (`Left`/`Right` ±5s, `J`/`L` ±10s, `Space`/`K` Play/Pause, `Up`/`Down` ±5% Volume, `M` Mute, `F`/`Esc` Fullscreen, `R` Loop, `I`/`O` In/Out, `Home`/`End` Start/End) via `RoutingStrategies.Tunnel` without hijacking `TextBox` typing, plus hardware keyboard `.onPreviewKeyEvent` support on Android.

- **Smooth Multi-Quality Preview Switching & Dual Counter-Rotating Ring Spinners (`DualRingSpinner`)**:
  - Added live preview quality selectors (`Auto (Smooth)`, `1080p`, `720p`, `480p`, `360p`, and inspected heights) with dynamic A/B `WriteableBitmap` canvas resizing (`640x360` up to `1280x720`) and automatic `7s` Frame-0 startup fallback so higher qualities never stall on throttled streams or `.mhtml` storyboards.
  - Upgraded loading indicators across Desktop (`DualRingSpinner.cs`) and Android (`DualRingSpinner` Compose `Canvas`) to Dual Counter-Rotating Rings inside dark frosted badges with instant scrub/seek visibility.

- **Developer & Maintainer Workflow (`build_and_publish.py`, `release.yml`, `worker.py`)**:
  - Added `--exe-only` flag to `build_and_publish.py` to build and launch only the standalone Windows `.exe` directly without running tests or building other platform artifacts.
  - Added automatic Neon `app_version_policy` synchronization on tag releases and in the VPS telemetry worker.

### Fixed

- **Fullscreen Lag, `Space` Triggering Fullscreen & Native/UI Crashes**:
  - Isolated `MainWorkspaceRoot` visibility during fullscreen, enabled fast `LowQuality` bilinear bitmap scaling (`RenderOptions.BitmapInterpolationMode="LowQuality"`), deferred replaced bitmap disposal (`DispatcherPriority.Background`), hardened `WaveOutPcmPlayer.Dispose()` (`WAVERR_STILLPLAYING` wait + `waveOutClose` before `Marshal.FreeHGlobal`), and fixed `Space` accidentally re-activating focused Fullscreen/Exit buttons.
- **Clear All History Button**:
  - Fixed `HistoryClearButton` so clearing history updates the UI immediately with reliable persistence and fallback handling.

---

## [5.4.0] - 2026-12-06

### Interactive Clip Player Slider, Accurate Quality Sizing, Profile Action Gating & Rich Tooltips

Universal Media Downloader v5.4.0 upgrades Desktop (Avalonia), Android (Jetpack Compose), Python CLI, and maintainer tooling with a visual timeline Clip Player & dual-thumb Range Slider, accurate `Best Available (Max)` combined video+audio file size calculation, smart social profile button visibility, non-truncating update banners, comprehensive inline `(i)` documentation tooltips, and an interactive Maintainer Analytics GUI.

### Added & Improved

- **Interactive Player Range Slider for Clip Downloads (Desktop & Android)**:
  - **Desktop (`ClipRangeSlider`, `MiniMediaPlayer`)**: Added a dedicated `"Download Specific Clip (Instead of Full Video)"` toggle and `ClipPlayerCard` with a custom dual-handle timeline range slider, live yellow playback scrub needle, `Preview Clip` / `Pause` / `Stop`, `Set Start = Now` / `Set End = Now`, `Whole Video` reset, proportional clip download size estimation, and two-way sync with `Start Time` / `End Time`.
  - **Android (`MainScreen.kt`, `MainViewModel.kt`)**: Added an inline `VideoView` stream preview player paired with a Material 3 dual-thumb `RangeSlider`, playhead seek `Slider`, `Play Clip`, `Set In`, `Set Out`, and `Whole Video` controls.

- **Comprehensive `(i)` Info Icons & Rich Explanations (Desktop & Android)**:
  - **Desktop (`MainWindow.axaml`)**: Added inline `InfoCircleIcon` (`i`) icons with detailed tooltips across Top Header & Toolbar, URL actions (`Paste`, `Search`, `Sniff Page`, `Inspect Streams`), Playlist toolbar, Download Options & Save/Cookie controls, Advanced options (Organization, Live Cap, Clean Filenames, Aria2c, Peak/Off-Peak schedule, utilities), Action Bar & Progress card, Queue, History, Subscriptions, all 4 AI Studio cards (Whisper, Stems/Karaoke, Shrink Studio, Lossless Clip Trimmer), Console Logs, and Privacy controls.
  - **Android (`InfoLabel.kt`, `MainScreen.kt`)**: Extracted reusable clickable `InfoIconButton` dialogs and added touch-friendly info buttons beside URL Paste/Search/Inspect, Sniff Page, Local Converters, and Download/Queue/Stop action buttons.

- **Maintainer Analytics GUI & Unified Version Bumper (`scripts/view_analytics.py`, `scripts/bump_version.py`)**:
  - Added an interactive Tkinter analytics viewer UI in `scripts/view_analytics.py` with centered cell text, column grid borders, and explicit `GitHub Actions` CI surface/device/friend-tag identification.
  - Extended `scripts/bump_version.py` so bumping updates `version_policy.json`, `universal_downloader/version_policy.py`, `AppUpdateChecker.kt`, and `scripts/neon_schema.sql` `latest_version` fields alongside all Desktop, Android, Python, and Browser Extension version numbers.

### Fixed

- **`Best Available (Max)` Estimated Size Showing Audio-Only Size (CLI, Desktop, Android)**:
  - Fixed `cli.py` (`_estimate_best_video_filesize`), `FormatInfoModel` / `MediaMetadataModel.EstimateSingleItemBytes`, and Android `MediaMetadata.estimateSize(QualityOption.BEST)` to compute the highest-resolution video stream + best audio stream (`filesize`, `filesize_approx`, and `duration * tbr` fallback) and never report audio-only stream sizes when video formats exist.
- **Update Banner `"available"` Truncation & Social Profile Button Visibility**:
  - Replaced Desktop `UpdateBanner`'s unbounded horizontal `StackPanel` with a constrained two-column `Grid` and `TextWrapping="Wrap"` (and allowed 2-line wrapping on Android) so `"available"` never clips mid-word to `"avail"`.
  - Restricted `Profile Pic` and `Cover Image` action buttons across Desktop and Android to social media profile/page URLs (`facebook.com/profile.php`, `/people/`, `/pages/`, `fb.com`, Instagram, X, Threads, TikTok, Bluesky, Reddit, Snapchat) so video/reel URLs keep a clean action bar.

---

## [5.3.0] - 2026-12-06

### Rich Device Diagnostics, Extractor Health Telemetry, GeoIP Analytics & Maintainer Dashboard

Universal Media Downloader v5.3.0 upgrades end-to-end diagnostics and maintainer analytics across CLI, Desktop (Avalonia), Android, and the Neon/VPS backend with zero-PII hardware probes, anonymous extractor reliability counters, feature adoption insights, transient VPS GeoIP resolution, and daily version-policy traffic metrics.

### Added & Improved

- **Maintainer Analytics & Database Inspector (`scripts/view_analytics.py`)**:
  - Added a standalone maintainer CLI script querying Neon PostgreSQL directly over HTTPS (`/sql`) alongside GitHub Releases stats, with `--all`, `--limit`, `--device`, `--device-type`, `--version`, `--friend`, `--search`, `--crashes`, `--full-ids`, `--full-traces`, `--json`, and `--export-csv` options.
  - Displays retention cohorts, crash rate per 1,000 runs, extractor success/failure rates, feature adoption percentages, coarse GeoIP countries, and full device inventory.

- **Rich Privacy-Safe Hardware & Environment Telemetry (CLI, Desktop C#, Android)**:
  - Replaced Desktop C# `"PC"` model and `"Connected"` placeholders in `PlatformUtils.cs` with real Windows/Linux OEM manufacturer & model detection, Windows `DisplayVersion` OS strings, and active `Wi-Fi` / `Ethernet` interface detection.
  - Added CPU/SoC brand, GPU model, distribution surface (`CLI`, `CLI-Frozen`, `Desktop MSI`, `Desktop Portable`, `Android APK`), app language, theme preset, AC/Battery power source, free disk space bucket, bundled `yt-dlp` / `FFmpeg` versions, and safe `settings_flags` across `universal_downloader/telemetry.py`, `PlatformUtils.cs`, and `DownloaderRepository.kt`.

- **Anonymous Aggregate Extractor & Feature Usage Tracking (Zero URLs / Zero Filenames)**:
  - Added local cumulative counters (`downloads_ok`, `downloads_failed`, per-extractor family stats such as `youtube`/`tiktok`/`facebook`, and `feature_flags`) wired into CLI (`cli.py`), Desktop (`MainWindow.axaml.cs`), and Android (`MainViewModel.kt`, `PreferencesStore.kt`), synced via the `record_extractor_stat` RPC.

- **Neon Schema Views, VPS GeoIP & Version-Policy Traffic (`scripts/neon_schema.sql`, `worker.py`)**:
  - Extended `device_installs` and backward-compatible `record_device_heartbeat(...)` (preserving 13-arg legacy clients) plus views `v_geo_country_stats`, `v_retention_cohorts`, `v_crash_rate_by_version`, `v_extractor_health`, `v_feature_adoption`, and `v_policy_traffic`.
  - Upgraded `deploy/vps_telemetry_worker/worker.py` with allowlisted `record_extractor_stat`, in-memory `GeoIPResolver` (`CF-IPCountry` / `X-Geo-Country` headers or optional MaxMind MMDB with `ANONYMIZE_LOGS=1` and zero IP storage), and batched daily `GET /version-policy` traffic counters (`record_policy_check`).
  - Routed CLI (`version_policy.py`), Desktop (`UpdateChecker.cs`), and Android (`AppUpdateChecker.kt`) version-policy checks through `/version-policy` first with automatic GitHub `version_policy.json` fallback, and aligned baseline supported version defaults to `5.2.0`.

- **Automated Test Coverage**:
  - Added unit tests in `tests/test_view_analytics.py`, expanded `tests/test_neon_setup.py`, `tests/test_vps_worker.py`, `tests/test_telemetry.py`, `tests/test_version_policy.py`, `tests/UniversalDownloader.Core.Tests`, and `ModelsUnitTest.kt`.

---

## [5.2.1] - 2026-12-06

### Isolated VPS Telemetry Gateway, Automated Neon Postgres Setup, CI & Release Hardening

Universal Media Downloader v5.2.1 introduces an isolated HTTPS telemetry and remote version-policy gateway backed by Neon PostgreSQL, automated database provisioning, portable Linux CI and extractor health monitor fixes, unified versioned release packaging with integrity verification, and Python/Android deprecation cleanups.

### Added & Improved

- **Isolated VPS Telemetry & Version-Policy Gateway (`deploy/vps_telemetry_worker/`)**:
  - Added a systemd-managed Python telemetry worker (`worker.py`, `universal-downloader-telemetry.service`, `install_vps.sh`) paired with a dedicated Docker Nginx TLS gateway (`ud_telemetry_gateway` in `docker-compose.yml` + `nginx-8443.conf` on HTTPS `:8443`) serving `/sql`, `/health`, and `/version-policy` with strict RPC SQL allowlisting, per-IP rate limiting, and zero database credentials shipped in client binaries.
  - Added a single shared `"telemetry_url"` configuration in `app_config.json` (`https://telemetry.anthony-gaius.me:8443/sql`) wired across Python (`universal_downloader/telemetry.py`), Desktop (`UpdateChecker.cs`, `PlatformUtils.cs`, `CrashReporter.cs`), and Android (`android/app/build.gradle.kts`, `DownloaderRepository.kt`).

- **Automated Neon PostgreSQL Provisioning & Direct DSN Support**:
  - Added `scripts/setup_neon_db.py` to create and migrate Neon PostgreSQL tables (`scripts/neon_schema.sql`), views, and version policies automatically via HTTPS `/sql` using `Neon-Connection-String` authentication.
  - Added native `postgresql://` DSN header authentication across Python, C#, and Kotlin telemetry clients and updated `docs/TELEMETRY_SETUP.md`.

- **Unified Release Assets & Integrity Verification (`.github/workflows/release.yml`, `build_and_publish.py`)**:
  - Standardized versioned archive names (`v5.2.1`+) across Windows, Linux, macOS, and Android workflows without duplicate unversioned release uploads, and added automated `7z t` archive testing and `SHA256SUMS.txt` checksum generation.

- **Automated Test Coverage**:
  - Added unit tests for Neon setup (`tests/test_neon_setup.py`), VPS telemetry worker endpoints/allowlist (`tests/test_vps_worker.py`), and shared `telemetry_url` defaults (`tests/test_telemetry.py`, `tests/UniversalDownloader.Core.Tests/Program.cs`).

### Fixed

- **Neon `BIGINT` Analytics Formatting**:
  - Fixed `python downloader.py --analytics` crash/formatting errors when Neon's `/sql` JSON API returns `COUNT(*)` values as strings (`_safe_int` and `_safe_float` normalization in `universal_downloader/telemetry.py`).
- **Linux CI `pytest` & Daily Extractor Health Monitor**:
  - Made `tests/test_ffmpeg_manager.py` and `tests/test_paths_and_permissions.py` portable on Linux CI runners.
  - Fixed `PYTHONPATH` setup and Internet Archive / auth-gated soft checks in `.github/workflows/extractor_health.yml` and `scripts/check_extractor_health.py`.
- **Python & Android Deprecation Cleanups**:
  - Replaced deprecated `locale.getdefaultlocale()` usage in `universal_downloader/telemetry.py`.
  - Removed redundant `ACTION_MEDIA_SCANNER_SCAN_FILE` broadcast from `DownloaderRepository.kt` and deprecated `databaseEnabled` configuration from `WebViewCookieLoginDialog.kt`.

---

## [5.2.0] - 2026-12-05

### 50%+ Smaller Release Bundles, IPv4 Resilience, Stream Preview, Vector SVG UI & Localization Polish

Universal Media Downloader v5.2.0 slashes release package sizes across Desktop and Android by over **50%** while fixing Windows CLI quoting, UTF-8 console encoding, YouTube/Facebook metadata loading, built-in stream preview issues, Arabic theme dropdown refreshes, and vector SVG icons across all interfaces.

### Added & Improved

- **Major Release Size Optimization (Windows, Linux, macOS & Android)**:
  - Trimmed unused heavy/dev transitive packages from `downloader.spec` (`dist/downloader.exe` halved to ~26 MB), gated Windows-only vs. POSIX embedded binaries cleanly in `UniversalDownloader.Avalonia.csproj`, and switched `.NET` single-file publish to raw inner layout for maximum outer `.7z` LZMA2 compression (**Linux/macOS ~28.5–30.9 MB**, **Windows Portable 54.7 MB**).
  - Enabled R8 code shrinking (`isMinifyEnabled`) and resource shrinking (`isShrinkResources`) on Android, replaced ML Kit with lightweight offline ZXing Core (`CameraX` + `QRCodeReader`), and restricted universal native payloads to `arm64-v8a` and `armeabi-v7a` (**Android Universal `.7z` ~94.4 MB**, **ARM64 ~53.5 MB**).
  - Resized and compressed bundled `author.jpg` / `author_img.jpg` (`512×512` progressive JPEG, `-96.5%`) and `app-icon.png` (`256×256` RGBA PNG, `-92.4%`) across all targets.

- **Automatic IPv4 Failover & Fast YouTube / Facebook Metadata**:
  - Added fast IPv4 retry (`source_address="0.0.0.0"` in `extractor.py`, `CurlOpt.IPRESOLVE = 1` in `profile.py`, and IPv4-preferred `SocketsHttpHandler` in `DownloaderClient.cs`) so ISP IPv6 resets (`ConnectionResetError 10054`) fail over in seconds instead of timing out.
  - Added YouTube oEmbed fallback (`FetchYouTubeMetadataDirectAsync` & `_fallback_youtube_oembed`) when full extraction is interrupted.
  - Routed Facebook profile URLs through `profile.py` and filtered out non-image `lookaside.fbsbx.com` crawler HTML redirects so profile avatars, cover photos, and Profile ID/Lock badges load reliably.

- **Stream Preview & Image Lightbox Polish (`MiniMediaPlayer`)**:
  - Updated `MiniMediaPlayer` to validate runnable `ffplay` binaries, detect video streams cleanly on extensionless CDN URLs (`googlevideo.com` AV1/VP9 tracks without erroneously passing `-nodisp`), pass `-reconnect` & `-user_agent` via `ArgumentList`, track live elapsed playback time/exit state, open image stream previews inside `ImageViewerWindow`, and fall back to the OS external player if `Play()` cannot start.

- **Desktop UX, Vector SVG Icons & Automated UI Test Suites**:
  - Configured Desktop (`UniversalDownloader.Avalonia`) to start maximized (`WindowState="Maximized"`).
  - Replaced all remaining text/emoji UI icons across Avalonia (`MainWindow`, `ChangeLogWindow`), the Local Wi-Fi Share web page (`LanFileShareServer`), and Android Jetpack Compose (`ChangeLogDialog`) with crisp vector SVG/Material icons.
  - Retired the legacy WPF project (`UniversalDownloader.App`) to streamline Windows builds around the cross-platform Avalonia UI.
  - Added an **Avalonia Headless UI test suite** (`tests/UniversalDownloader.Avalonia.Tests`) and **Android Robolectric + Compose UI tests** (`MainScreenUiTest`) covering dialog construction, localization parity, theme switcher refresh, and vector icon compliance.

### Fixed

- **Arabic/English `ThemeComboBox` Live Localization Refresh**:
  - Refreshed `ThemeComboBox.SelectedIndex` cleanly inside `ApplyLanguage()` (`_isRefreshingThemeCombo` guard) so toggling EN <-> AR immediately updates the displayed theme name (e.g., `Nord Frost` -> `نورد الجليدي`) without resetting the active theme.
- **Windows CLI Path Escaping & Piped UTF-8 Encoding**:
  - Switched `DownloaderClient.RunProcessAsync` to `ProcessStartInfo.ArgumentList` with immediate stdin EOF closure (`RedirectStandardInput = true`), normalized trailing backslashes in `BrowseDirButton_Click` and `GetEffectiveOutputDirectory()`, and guarded `cli.py` against entering `interactive_mode()` on `--json` or non-TTY `stdin`.
  - Forced UTF-8 `stdout`/`stderr` streams (`reconfigure(encoding="utf-8", errors="replace")` + `PYTHONIOENCODING=utf-8` / `PYTHONUTF8=1`) so Unicode symbols and Arabic/non-ASCII titles never trigger `'charmap'` encoding errors.
- **Global Footer Loading Animation Race**:
  - Fixed `BeginGlobalActivity` and `EndGlobalActivity` in Desktop `MainWindow.axaml.cs` to read live `Volatile.Read(ref _activeTaskCount)` on the UI thread and removed duplicate cancellation decrements.
- **Release Builder Lock Recovery**:
  - Hardened `build_and_publish.py` (`_prepare_backend_output_path`) to clear orphaned `dist/downloader.exe` locks and tar staging folders prior to building.

---

## [5.1.0] - 2026-12-03

### 🎛️ Shrink & Clip Studio, Visual Playlist Picker, Cloud Sync UI, Android Camera QR & Karaoke Stems

Universal Media Downloader v5.1.0 brings major new workflows across Desktop and Android:

### Added

- **Android Built-In Camera QR Scanner for Wi-Fi Transfer**:
  - Upgraded Android's **Receive from PC (Wi-Fi)** dialog with a live CameraX QR scanner (`QrScannerDialog.kt`) so scanning Desktop's QR code starts local transfer immediately without pasting URLs.
- **Visual Playlist & Channel Video Picker (Desktop & Android)**:
  - Inspect playlists and creator channels in a selectable checklist with thumbnails, durations, per-item & total estimated sizes, Select All/None, and selective multi-item queueing.
- **Media Shrink & Clip Studio UI (Desktop & Android)**:
  - Surfaced **Shrink for Discord (< 10 MB)**, **Compress for WhatsApp (< 16 MB)**, **Twitter/X**, **High Quality Small**, custom MB sizing, and lossless/frame-accurate video trimming (`--shrink-file`, `--trim-file`) across Desktop AI Studio and Android UI.
- **Android Offline Karaoke & Vocal Stem Separator**:
  - Brought zero-dependency bundled FFmpeg vocal isolation and karaoke instrumental separation directly to Android (`MainScreen.kt` / `DownloaderRepository.kt`).
- **Cloud Backup & Cross-Machine Sync UI (Desktop)**:
  - Added `BackupSyncWindow` in Desktop Settings to mirror downloads and export/import Settings, Rules, and History across Local Folders, OneDrive, Google Drive, S3, WebDAV, and portable encrypted/zipped bundles.

---

## [5.0.0] - 2026-12-03

### 🌟 Major Release: AI Media Studio, Visual Auto-Rules, PC↔Android Wi-Fi QR Transfer, History Thumbnails & Zero-Dependency `.7z` Auto-Updates

Universal Media Downloader v5.0.0 transforms the suite into an all-in-one media workstation across Desktop and Android — adding an integrated **AI Media Studio** (Whisper auto-subtitles & vocal/instrumental stem separation), a visual **Smart Auto-Rules Builder**, 1-click **PC-to-Android Wi-Fi QR Transfer**, cached **Desktop History thumbnails & Image Viewer lightbox**, and **zero-dependency native `.7z` auto-update extraction**.

### Added

- **Zero-Dependency Native `.7z` Auto-Update Extraction (Desktop & Android)**:
  - Bundled `SharpCompress 0.50.12` in `UniversalDownloader.Core` with `UpdateChecker.TryExtract7zArchive()` (including path-traversal protection and 7-Zip CLI fallback) so Windows, Linux, and macOS auto-extract ultra-compressed `.7z` releases without requiring 7-Zip installed.
  - Bundled `org.apache.commons:commons-compress:1.27.1` + `org.tukaani:xz:1.10` on Android so `AppUpdateChecker.downloadApk()` transparently extracts `.apk` installers from `.7z` release archives with live progress.

- **Desktop History Thumbnails & Built-in Image Viewer Lightbox**:
  - Added cached, lock-free `HistoryThumbnailConverter` (`Bitmap.DecodeToWidth(88)`) displaying crisp 44×44 rounded thumbnails and media-type icon fallbacks in `HistoryListBox`.
  - Added `ImageViewerWindow.axaml/.cs` dark-themed lightbox with 100% Zoom / Fit Window toggle, pixel dimensions, file size, Open in Default App, Show in Folder, Copy Path, Escape-to-close, and EN/AR localization.

- **1-Click PC-to-Android Wi-Fi QR Transfer**:
  - Added zero-admin-privilege `LanFileShareServer.cs` (`TcpListener`) with LAN IP detection, mobile HTML preview landing page, `/info` JSON metadata, HTTP `206 Partial Content` Range streaming, live transfer counter, and `QRCoder` PNG generation.
  - Added `ShareQrWindow.axaml/.cs` and a **Send (QR)** button on every Desktop History row, paired with Android's **Receive from PC (Wi-Fi)** flow (`DownloaderRepository.receiveFromPcLan`) saving files directly to `Downloads/UniversalDownloader` and History.

- **Visual Auto-Rules Builder UI (Smart Routing on Desktop & Android)**:
  - Added `enabled` rule toggles and `quality` actions in `universal_downloader/rules.py` and shared `~/.universal_downloader/rules.json` persistence in `RulesStore.cs`.
  - Added `RulesWindow.axaml/.cs` on Desktop and `SmartRulesStore.kt` + Material 3 dialog on Android to visually create, toggle, delete, and reset automatic routing rules by platform, keywords, and duration.

- **Desktop AI Media Studio Tab (Whisper Subtitles & Vocal/Stem Isolation)**:
  - Added `--transcribe-file`, `--stems-file`, and `--stems-mode` CLI flags in `universal_downloader/cli.py` and `TranscribeLocalFileAsync()` / `SeparateStemsLocalFileAsync()` in `DownloaderClient.cs`.
  - Added the **AI Studio** tab in Avalonia Desktop with dedicated cards for **Whisper AI Auto-Subtitles & Transcripts** (model, language, SRT/VTT/TXT/Summary) and **AI Vocal & Instrumental Stem Separator (Karaoke Studio)** using Demucs AI with automatic zero-dependency FFmpeg fallback.

- **Automatic Version Syncing in `scripts/bump_version.py`**:
  - Extended `scripts/bump_version.py` to automatically synchronize Desktop (`ChangeLogWindow.axaml`, `ChangeLogWindow.axaml.cs`) and Android (`AppStrings.kt`) What's New version strings whenever bumping or syncing versions.

---

## [4.9.0] - 2026-12-01

### 🚀 Instant Desktop Startup, Cover Image Downloads, Full Android Feature Parity & Ultra `.7z` Releases

Universal Media Downloader v4.9.0 is a major cross-platform milestone delivering blazing-fast Desktop launch times, public cover/banner image downloading (Facebook, Snapchat, X, YouTube), SQLite history tracking with image previews for profile & cover pictures, a post-update What's New dialog on both Desktop and Android, complete Desktop feature parity on Android, and ultra-compressed LZMA2 `.7z` release packaging.

### Added

- **Cover & Banner Image Downloader (Desktop, CLI & Android)**:
  - Added Facebook cover photo extraction (`cover_photo`, `coverPhoto`, `profileCoverPhoto`) and Snapchat profile/spotlight detection with Next.js SSR (`__NEXT_DATA__`) cover and avatar parsing across Python (`universal_downloader/profile.py`, `utils/net.py`) and Android (`DownloaderRepository.kt`).
  - Added `--cover <URL|platform:username>` CLI flag and `ProfilePhotoResolver.resolve_cover()` saving downloaded cover images into `cover_images/`.
  - Added dedicated **Cover Image** action buttons with bilingual English & Arabic localization in Avalonia Desktop (`MainWindow.axaml`) and Android Jetpack Compose (`MainScreen.kt`).

- **Profile & Cover Picture Download History**:
  - Recorded profile pictures (`--profile`), cover photos (`--cover`), and direct discovered images (`--profile-image-url`) into the SQLite download history database (`record_download`) so all downloaded images appear in the History tab.
  - Synchronized Desktop `GetHistoryAsync` and `ClearHistoryAsync` with the active custom output directory and triggered automatic History refresh after image downloads.
  - Enhanced Android `HistoryRowCard` with inline rounded image thumbnail previews and picture icons for downloaded `.jpg`, `.png`, `.webp`, and `.gif` files.

- **Post-Update "What's New" ChangeLog Dialog (Desktop & Android)**:
  - Added an automatic **What's New / ChangeLog** dialog shown after upgrading to a new version (`ChangeLogWindow.axaml` on Desktop and Material 3 dialog in `MainScreen.kt` on Android), also accessible anytime from the toolbar/menu in English and Arabic.

- **Full Desktop Feature Parity on Android**:
  - **Dynamic Estimated Download Size Badge**: Real-time estimated download size calculation (`MediaMetadata.estimateSize()`) updating dynamically on resolution, codec, and audio-only changes.
  - **Expired URL Refresher**: Added `UrlRefresher.kt` and dialog in Android UI to probe and replace expired CDN download links without restarting from scratch.
  - **Checksum Validator & Clipboard Detection**: Added SHA-256/MD5/SHA-1/SHA-512 verification with automatic clipboard hash detection on Android.
  - **Audio Loudness Normalization**: Added EBU R128 loudness normalization toggle (`--normalize-audio`) in Android options.
  - **Audio Format & Video Container Selection**: Added selectable audio formats (MP3, M4A, Opus, FLAC, WAV) and video containers (MP4, MKV, WebM) on Android.
  - **Download Speed Limiter & Bandwidth Throttling**: Added configurable download rate limiting on Android.
  - **Wi-Fi Only, Battery Saver & Metadata Retention Controls**: Added Wi-Fi only mode, pause-on-battery-saver, clean filenames, live-from-start, and metadata file retention (`.info.json`) toggles with full persistence in `PreferencesStore.kt`.

- **Ultra `.7z` LZMA2 Release Packaging**:
  - Upgraded `build_and_publish.py` and `.github/workflows/release.yml` to package all release artifacts (Windows portable `.exe`, Windows `.msi` installer, Linux x64, macOS ARM64/x64, Android ARM64/Universal APKs, and Browser Extension) into maximum-compression `.7z` archives (`-t7z -m0=lzma2 -mx=9 -mfb=64 -md=64m -ms=on -mmt=on`) with automatic `py7zr` fallback and an optional `--include-raw` flag.
  - Updated Desktop `UpdateChecker.cs` (with automatic 7-Zip extraction when installed) and Android `AppUpdateChecker.kt` to detect and support `.7z` release assets.

### Performance

- **Dramatically Faster Desktop Startup**:
  - Eliminated synchronous SHA-256 hashing of ~70 MB embedded binaries (`ffmpeg.exe`, `ffprobe.exe`, `downloader.exe`) in `DownloaderClient` via a fast-path byte length check.
  - Added concurrent in-memory caching for `IsBinaryRunnable` and `SanitizePathForMediaExecutables` in `PlatformUtils.cs`, eliminating repeated `ffmpeg -version` probes on startup and process launch.
  - Offloaded embedded binary extraction, companion DLL healing, initial history loading, and version policy checks to non-blocking background tasks so the Desktop window opens almost instantaneously.

---

## [4.8.3] - 2026-11-30

### 🛑 Update Cancellation Control, Safe Cleanup & Android Release Build Fix

Universal Media Downloader v4.8.3 introduces user-controlled download cancellation and automatic partial file cleanup for both application installer and core engine updates, alongside critical Kotlin build fixes for Android release packaging.

### Added

- **Update Download Cancellation & Abort Controls**:
  - Added dedicated "Stop Download" (`CancelUpdateButton`) and "Stop Update" (`CancelEngineUpdateButton`) buttons styled with alert red backgrounds (`#DC2626`) in Avalonia Desktop UI.
  - Added an indeterminate progress bar (`UpdateBannerProgress`) within the application update notification banner providing continuous visual feedback while downloading installer packages.
  - Integrated `CancellationTokenSource` lifecycle management in `MainWindow` for instant user-triggered aborts of active HTTP download streams.
  - Implemented automatic disk cleanup of partial installer packages (`destPath`) and temporary engine archives (`tempPath`) upon `OperationCanceledException` to prevent orphaned partial files on disk.
  - Added bilingual English and Arabic localization strings (`DownloadUpdate`, `StopDownload`, `StopUpdate`, `UpdateStopped`) across desktop update prompts.

### Fixed

- **Android Release Kotlin Compilation**:
  - Resolved `Conflicting declarations: local val pendingUrl: String` compiler error in `MainViewModel.kt` during `:app:compileReleaseKotlin`.
  - Restored clean single-scope URL state extraction for pending downloads, ensuring reliable `:app:assembleRelease` release APK generation.

---

## [4.8.2] - 2026-11-30

### 🎯 Dynamic Stream Footprint & Resilient YouTube Extraction Release

Universal Media Downloader v4.8.2 addresses dynamic real-time estimated size recalculation across video quality resolutions, sound (audio only), and codecs, and solves intermittent YouTube stream extraction interrupts, HTTP 403 Forbidden errors, and connection read timeouts on GoogleVideo CDN streams.

### Fixed

- **Dynamic Estimated Download Size on Quality, Sound & Codec Selection**:
  - Fixed `UpdateEstimatedDownloadSize()` in Avalonia UI to dynamically recalculate and display the accurate download footprint whenever the user changes the video quality resolution (4K, 2K, 1080p, 720p, 480p, 360p), selects Sound / Audio Only (MP3), or changes the target codec (AV1/VP9/H.264), rather than remaining stuck on the initial inspection stream filesize.
  - Implemented exact format stream matching when streams have been inspected, combining video and best audio stream footprints.
  - Added duration-bitrate and scaled ratio calculations across single media items and full playlist collections with codec factor adjustments (AV1 30% reduction, VP9 15% reduction).
  - Ensured format resets clear previously inspected streams so estimates are always fresh and responsive to new URL inputs.

- **YouTube Stream Extraction, Safe Client Rotation & Connection Resiliency**:
  - Eliminated deprecated and broken player clients (`tv_simply`, `tv_downgraded`, `tv`, `android_vr`) that triggered GVS PO token requirements and `HTTP Error 403: Forbidden` or `Only images are available for download` failures during retry rotation.
  - Configured resilient modern client rotation strategies using `web_creator`, `mweb`, `android`, `ios`, and `web`.
  - Prevented GoogleVideo CDN `Read timed out` failures by introducing 10MB chunking (`http_chunk_size`), increased `socket_timeout`, and automatic fragment/socket retries (`retries: 10`, `fragment_retries: 10`).
  - Enhanced Windows JS runtime discovery (Node.js, Deno, Bun) for yt-dlp `n` challenge solving and ensured Node.js PATH registration in subprocess environment.
  - Handled benign `webm doesn't support embedding a thumbnail, mkv will be used` notification at debug level to prevent unnecessary warning alerts during automatic container remuxing.

---

## [4.8.1] - 2026-11-30

### 🛡️ Critical Engine Reliability & OEM Compatibility Release

Universal Media Downloader v4.8.1 resolves critical dynamic library faults and modal system error popups on Windows OEM systems (such as Lenovo LOQ 15IAX9, Lenovo Legion, and other pre-configured laptops). It enforces complete process isolation, pre-flight executable viability validation, active PATH sanitization, and fallback multi-mirror static engine distribution.

### Fixed

- **Windows Missing FFmpeg DLL Error Dialog Suppression & Static Engine Isolation**:
  - Implemented Win32 `SetErrorMode` (`SEM_FAILCRITICALERRORS | SEM_NOGPFAULTERRORBOX | SEM_NOOPENFILEERRORBOX`) in Python (`ffmpeg_manager.py`, `downloader.py`, `universal_downloader/__init__.py`) and C# (`PlatformUtils.cs`, `DownloaderClient.cs`, `Program.cs`) to permanently suppress modal Windows error popups (`The code execution cannot proceed because avdevice-62.dll / avfilter-11.dll / avcodec-62.dll / avformat-62.dll was not found`).
  - Added binary viability pre-flight checking (`is_binary_runnable` / `IsBinaryRunnable`) running `-version` with error suppression to detect and reject broken dynamically linked binaries.
  - Implemented automatic PATH hygiene (`sanitize_system_path_for_ffmpeg` / `SanitizePathForMediaExecutables`) that scrubs directories containing broken third-party OEM media executables (e.g. from Lenovo Vantage / Lenovo LOQ 15IAX9 laptop utilities) from the active process environment.
  - Inverted binary discovery priority so verified local cached static binaries (`AppData/Local/UniversalDownloader/bin`) take precedence over unreliable system PATH binaries.
  - Added multi-mirror fallback downloads (Gyan.dev release-essentials and BtbN static builds) and automatic companion DLL healing across known donor directories (`dist/`, base directory, OBS, Lenovo).
  - Staged companion dynamic libraries in release workflow and copied alongside desktop binaries.

---

## [4.8.0] - 2026-11-30

### ⚡ Power Features Release: Desktop Drop Zone, BitTorrent Engine, Speed Scheduler, Checksum Verification & URL Refresher

Universal Media Downloader v4.8.0 introduces five major productivity and network capabilities: a desktop floating Drop Zone widget for 1-click link ingestion, native BitTorrent and magnet link routing through aria2, peak vs. off-peak bandwidth scheduling, automatic checksum verification from clipboard and remote sidecars, and an expired URL refresher to resume broken CDN downloads with a fresh address.

### Added

- **Desktop Floating Drop Zone Widget**:
  - Acrylic glass floating desktop widget (`DropZoneWindow.axaml` and `DropZoneWindow.axaml.cs`) with drag-and-drop link ingestion, smooth position dragging, and auto-minimize.
  - Integrated toggle button in MainWindow toolbar with bilingual English/Arabic localization.
  - Intercepts external URLs dropped anywhere on the target window and queues downloads instantly.

- **BitTorrent & Magnet Link Ingestion via aria2**:
  - Native support for BitTorrent `.torrent` files and `magnet:?` URIs (`universal_downloader.torrent` and `TorrentHelper.cs`).
  - Direct routing through aria2 multi-connection P2P engine with automatic target detection for `Platform.TORRENT` and `ContentType.TORRENT`.
  - Automatic detection of magnet URIs in Avalonia URL box with swarm metadata and BTIH hash display.
  - Bilingual English/Arabic UI watermarks and tooltips for torrent and magnet tasks.

- **Peak vs. Off-Peak Speed Scheduler & Bandwidth Limiter**:
  - Configurable speed scheduler (`SpeedScheduleRule.cs` and `universal_downloader.speed_schedule`) supporting daytime and overnight peak windows.
  - Dynamic rate calculation with separate peak and off-peak bandwidth limits (e.g. `2M` daytime, `10M` overnight).
  - Added `--speed-schedule`, `--peak-window`, `--peak-rate`, and `--offpeak-rate` CLI arguments and UI checkbox in Avalonia MainWindow with bilingual localization.

- **Automatic Checksum Verification from Clipboard & Remote Sidecars**:
  - Checksum validator supporting SHA-256, MD5, SHA-1, and SHA-512 (`ChecksumValidator.cs` and `universal_downloader.integrity`).
  - Auto-detection of file hashes copied to clipboard (`--auto-checksum`) and automatic fetching of remote `.sha256` / `.md5` sidecar files.
  - Added `--checksum <HASH>` and `--auto-checksum` flags, UI verification checkbox, and streaming file hash verification.

- **Expired URL Refresher & Download Address Swapper**:
  - Address swapper (`UrlRefresher.cs` and `universal_downloader.url_refresher`) to resume interrupted or expired CDN downloads with a fresh address without losing downloaded chunks.
  - Verifies HTTP Range support and matching content size before swapping download target.
  - Added `--refresh-url <URL>` CLI flag and `RefreshUrlWindow.axaml` dialog for replacing expired links in failed queue items.

---

## [4.7.0] - 2026-11-28

### 🎛️ Media Optimization, Sound Engine, Full-Width Unicode & System Trash Integration

Universal Media Downloader v4.7.0 introduces full-fidelity Unicode filename sanitization without destructive underscores, cross-platform acoustic notifications and sound effects, OS Recycle Bin trash integration with history auto-purge, adaptive host concurrency limits and rate-limit backoff, lossless stream-copy remuxing with local ZIP archiving, media shrinking for Discord and WhatsApp, video section clipping with collision-safe filenames, anti-HTML challenge protection, and configurable metadata sidecar cleanup.

### Added

- **Option to Keep or Delete Download Metadata Files**:
  - User preference `--keep-metadata` vs `--delete-metadata` to clean up `.json` and `.info.json` sidecar files after media processing.
  - Persisted in `UserSettings` and added UI checkbox in Avalonia MainWindow with bilingual English/Arabic localization.

- **Cross-Platform Acoustic Notifications & Sound Effects Engine**:
  - Audio event playback (`SoundManager.cs` and `universal_downloader.sound`) for download completed, failed, and queue finished.
  - Win32 `MessageBeep` P/Invoke on Windows, `afplay` on macOS, and `paplay`/`pw-cat`/`aplay` on Linux.

- **Alt/Shift Bypass Modifier for Browser Extension**:
  - Track Alt and Shift modifier keys on link and media clicks in `content.js` to skip extension capture and allow native browser downloading.

- **OS Recycle Bin Trash Integration & History Missing-File Purge**:
  - Safe deletion to system Recycle Bin / Trash (`PlatformUtils.SendToTrash` and `universal_downloader.fs.send_to_trash`) via Win32 `SHFileOperation`, `osascript` on macOS, and `gio trash` on Linux.
  - Automatic detection and removal of externally deleted or moved files in history (`purge_missing_files`).

- **Adaptive Host Concurrency Limits & Rate-Limit Backoff**:
  - Domain-level rate limit registry (`HostLimits.cs` and `universal_downloader.host_limits`) tracking learned concurrency limits and HTTP 429/503 backoffs with TTL expiration.

- **Unicode Windows Filename Sanitizer with Full-Width Characters**:
  - Sanitizer replacing Windows-forbidden characters (`"`, `:`, `?`, `*`, `|`, `<`, `>`, `/`, `\`) with visual full-width Unicode characters (`＂`, `：`, `？`, `＊`, `｜`, `＜`, `＞`, `⧸`, `⧹`).
  - Preserves exact human readability without destructive underscore replacement, and protects Windows reserved device names (`CON`, `PRN`, `AUX`, `NUL`, `COM1-9`, `LPT1-9`).

- **Lossless Stream-Copy Remux Detection & Local ZIP Bundler**:
  - Codec compatibility matrix (`probe_codecs` and `can_stream_copy`) detecting lossless container remuxing without re-encoding.
  - Local multi-file and folder archiver (`pack_to_zip` and `ZipBundler.cs`) with `--bundle-zip` and `--zip-output` options.

- **Media Shrink & Target-Size Fitting for Discord and WhatsApp**:
  - Automatic video compressor (`MediaShrinker.cs` and `universal_downloader.shrink`) with bitrate budgeting (0.95 safety factor).
  - Presets for Discord (10MB / 25MB), WhatsApp (16MB), and Email (20MB) with dynamic resolution downscaling and feasibility verdicts.

- **Video Section Time Clipping & Smart Suffix Naming**:
  - Time range parser (`VideoSection.cs` and `universal_downloader.section`) supporting clock formats (`1:23`, `01:02:03`, `83s`).
  - Automatically appends section suffix (`1m23s-2m45s`) to destination filenames to prevent full-video overwrite.

- **Anti-HTML Paywall Guard & False-200 Challenge Detector**:
  - Intercepts HTTP `text/html` and Cloudflare challenge responses during binary file downloads (`AntiHtmlGuard.cs` and `universal_downloader.integrity`).
  - Immediately aborts corrupted false-200 downloads before saving HTML error pages to media files.

---

## [4.6.0] - 2026-11-24

### 🚀 Major Feature Release: Performance Engine, Remote ZIP Peek, AI Models, In-Page Video Pill & Power Automation

Universal Media Downloader v4.6.0 introduces a massive suite of performance optimizations, media enhancements, and desktop automation tools inspired by modern high-performance download architecture. This release brings zero-lag Windows NTFS sparse file allocation, privacy-preserving SponsorBlock integration, remote ZIP inspection and partial extraction via HTTP Range requests, batch URL bracket pattern expansion, queue scheduler power actions, post-download antivirus scanning, an in-page floating video download pill with Shadow DOM isolation, Hugging Face AI model and GGUF quantization downloading, and a polite recursive site grabber crawler.

### Added

- **Windows NTFS Sparse File Allocation (`FSCTL_SET_SPARSE`)**:
  - Instantaneous multi-gigabyte disk pre-allocation via Win32 `DeviceIoControl` and `FSCTL_SET_SPARSE` in `PlatformUtils.cs` and `universal_downloader.utils.fs`.
  - Completely eliminates NTFS zero-filling disk freezes, disk thrashing, and UI stalls on out-of-order segmented writes.
  - Automatically clears the sparse attribute upon download completion.

- **Privacy-Preserving SponsorBlock Integration & Chapter Marking**:
  - Direct integration with `https://sponsor.ajay.app` via 4-character SHA-256 hash prefix queries (`SponsorBlockClient.cs` and `universal_downloader.sponsorblock`), ensuring zero video tracking.
  - Added `--sponsorblock-mark` support alongside `--sponsorblock-remove` in CLI, engine, and `DownloadOptions.cs` to embed sponsor segments as chapters instead of cutting them out.
  - Full category mapping for sponsors, intro animations, outros/endcards, self-promotion, and interaction reminders.

- **Remote ZIP Peek & Partial Archive Extraction**:
  - Inspect remote ZIP and ZIP64 Central Directory structures via HTTP Range requests without downloading the archive (`RemoteZipReader.cs` and `universal_downloader.zip_peek`).
  - View full folder tree, compressed/uncompressed file sizes, and CRC-32 checksums.
  - Extract and download single stored or deflated files directly from remote ZIP streams.

- **Batch URL Bracket Pattern Expansion**:
  - Ingest URL patterns with numeric ranges (e.g. `file_[001-050].mp4`) preserving leading zeros and alphabetic ranges (`vol_[a-e].pdf`) via `BatchPatternExpander.cs` and `universal_downloader.batch.expand_url_pattern`.
  - Multi-bracket Cartesian product expansion (e.g. `s[1-2]e[01-03].mkv`) with safety bounds protection.

- **Queue Scheduler Power Actions**:
  - Configurable post-download actions: **Lock Computer**, **Sleep**, **Hibernate**, and **Shut Down** upon queue completion (`PlatformUtils.cs` and `universal_downloader.smart_scheduler`).
  - Cross-platform support for Windows, macOS, and Linux.
  - Persisted in `UserSettings` with source-generated JSON serialization.

- **Automatic Post-Download Antivirus Scan Hook**:
  - Automatic detection and invocation of Windows Defender (`MpCmdRun.exe -Scan -ScanType 3 -File "<path>" -DisableRemediation`) in `PlatformUtils.cs` and `universal_downloader.antivirus`.
  - ClamAV (`clamscan`) support on Linux/macOS and custom external scanner commands with `{file}` expansion.

- **In-Page Floating Video Download Pill in Browser Extension**:
  - Shadow DOM isolated hover pill in `browser/extension/content.js` over HTML5 `<video>` elements (YouTube, TikTok, Reddit, Instagram, Twitter/X, Facebook, LinkedIn).
  - Clean glass UI with 1-click actions: **Download Video (MP4)**, **Extract Audio (MP3)**, and **Open in App**.
  - Social media feed permalink resolver extracts true post URLs instead of generic feed URLs.
  - Alt-key bypass suppresses pill when interacting with native video controls.

- **Hugging Face AI Model Explorer & GGUF Quantization Downloader**:
  - Model repository resolver (`HuggingFaceClient.cs` and `universal_downloader.huggingface`) supporting `owner/repo-name`, `huggingface.co`, and `hf-mirror.com` URLs.
  - Automatic extraction of GGUF quantizations (`Q4_K_M`, `Q5_K_M`, `Q8_0`, `FP16`) and safetensors weights.
  - Resolves direct download endpoints and exposes metadata (downloads, likes, pipeline tag).

- **Site Grabber / Polite Recursive Web Crawler**:
  - Recursive asset discovery crawler (`SiteGrabber.cs` and `universal_downloader.grabber`).
  - Discovers downloadable files (`.pdf`, `.zip`, `.mp4`, `.iso`, etc.) and embedded media elements (`<img>`, `<video>`, `<audio>`, `<source>`).
  - Configurable depth and scope bounds: `SameHost`, `SameDomain`, `SubPath`, and `Any`.

### Verification

- **223 Python unit and integration tests passing** (`pytest tests/`).
- **33 C# Core unit tests passing** (`dotnet test tests/UniversalDownloader.Core.Tests`).
- Full cross-platform compilation clean with 0 errors and 0 warnings across .NET 9 Avalonia Desktop.

---

## [4.5.0] - 2026-11-24

### 🛠️ Engine Stability, FFprobe Auto-Healing, TikTok/Facebook Metadata & Download Size Estimation

Universal Media Downloader v4.5.0 focuses on runtime reliability, automated binary dependency healing, metadata enrichment, and download size transparency.

### Added & Fixed

- **FFprobe Binary Healing & Windows DLL Dependency Fix**:
  - Resolved system popup error (`avdevice-62.dll was not found`) on Windows by implementing automatic health checks and standalone dependency healing in `ffmpeg_manager.py` and `DownloaderClient.cs`.
  - Verifies dynamic library loading before running probe operations, automatically restoring required DLLs if corrupted or mismatched.

- **yt-dlp JavaScript Runtime Auto-Detection**:
  - Resolved `No supported JavaScript runtime could be found` warning on YouTube extraction.
  - Implemented automatic discovery and binding of Node.js, Deno, Bun, and QuickJS runtimes in `extractor.py`, passing `--js-runtimes` automatically.

- **High-Fidelity TikTok & Facebook Metadata & Thumbnail Extraction**:
  - Integrated TikWM API fallback and fast OpenGraph scraping in `DownloaderClient.cs`.
  - Resolves direct uncompressed CDN thumbnails and full video titles for TikTok and Facebook without UI freezing or blocking.

- **Estimated Download Size Card & Total Playlist Size Badge**:
  - Added "Est. Download Size" card beside "Fragments" in the Avalonia download dashboard.
  - Displays dynamic approximate total playlist size badge (`PlaylistSizeBadge`) when resolving multi-item playlists.

- **Extension URI Scheme Protocol Alignment**:
  - Aligned fallback URI protocol in `browser/extension/background.js` and `popup.js` to `downloader://` matching system registry protocol.

---

## [4.4.0] - 2026-11-24

### 🌐 Deep Browser Integration, Rate Limiting, Android Share Sheet & Dual Protocol Handlers

Universal Media Downloader v4.4.0 brings advanced bandwidth controls, full browser companion IPC forwarding with cookie extraction, Android share sheet capture, and dual custom URI protocols.

### Added & Changed

- **Bandwidth Rate Limiter & Download Scheduler**:
  - Live download speed limiter (`--limit-rate 5M`, `LimitRate`) in `DownloadOptions.cs` and `extractor.py`.
  - Configurable fragment bandwidth capping.

- **Dual Custom URI Protocol Registration (`downloader://` & `udloader://`)**:
  - Registered both `downloader://` and `udloader://` URI schemes in Windows Registry (`HKCU\Software\Classes`) and Linux XDG desktop entry.
  - Single-instance IPC dispatch: clicking web links or desktop shortcuts automatically passes URLs to running instances.

- **Android System Share Sheet & Deep Link Handler**:
  - Enhanced Android system share sheet receiver to capture URLs shared from YouTube, TikTok, Instagram, and Twitter apps.
  - Automatic `MediaStore` audio/video library re-indexing upon download completion for immediate gallery visibility.

- **Native Messaging Host Cookie Forwarding**:
  - Extension extracts active tab session cookies and forwards them via Native Messaging to bypass bot/login restrictions on TikTok, Facebook, and Instagram.
  - Added Windows Named Pipe IPC forwarding (`\\.\pipe\UniversalDownloader_IPC`) from native host to running desktop app.

- **Windows MSI Installer Builder Enhancements**:
  - Updated WiX Toolset installer scripts (`Package.wxs`) with dual URL protocol associations, file associations, and automated packaging.

---

## [4.3.0] - 2026-11-24

### 🎨 Windows 11 System Tray, Notification IPC, Dynamic Transcoding & UI Polishing

Universal Media Downloader v4.3.0 enhances Windows 11 desktop integration with tray minimization, notification click actions, hardware transcoding, and UI stability fixes.

### Added & Fixed

- **Windows 11 System Tray Minimization & Background Link Detection**:
  - Minimized application to Windows notification tray on close, preserving background clipboard monitoring.
  - Click notification to restore app and automatically paste and load captured media links.

- **Built-In Media Preview Player in History & Streams Tabs**:
  - Integrated media previewer with seek slider, volume control, timecode readout, and play/pause toggle.

- **Dynamic Extractor Engine Auto-Updater & GPU Acceleration**:
  - Auto-updates `yt-dlp` in background without user intervention.
  - Added hardware-accelerated GPU transcoding support (Nvidia NVENC, Intel QSV, AMD AMF).

- **UI Overflow & ComboBox Fixes**:
  - Fixed `Items collection must be empty before using ItemsSource` ComboBox exception.
  - Eliminated CS8602 compiler warnings and null reference exceptions across metadata cards.
  - Full RTL layout optimization preventing text clipping in Arabic locale.

---

## [4.2.0] - 2026-11-22

### ⚡ TikTok Native Impersonation, Preflight Quality Gates & Release Automation

Universal Media Downloader v4.2.0 optimizes social media video extraction, build verification, and asynchronous thumbnail loading.

### Added & Fixed

- **TikTok Native Impersonation & Stream Extraction**:
  - Optimized native client impersonation to bypass bot detection on TikTok and Instagram Reels.
  - Added stdout/stderr process buffer flushing preventing subprocess deadlocks on large extraction outputs.

- **Build & Publish Automation (`build_and_publish.ps1`)**:
  - Added preflight quality gates, stale artifact cleaning, asset synchronization, and root executable mirroring.

- **Decoupled Thumbnail Loading with Transcode Proxy**:
  - Decoupled image fetching from UI thread to prevent UI freezing on high-latency thumbnail URLs.
  - Cleaned up Web Login layout and card borders.

---

## [4.1.0] - 2026-11-20

### ⚡ Feature Release: Automation, Custom Themes, Built-In Media Player & AI Stems

Universal Media Downloader v4.1.0 brings a huge expansion in workflow automation, user interface personalization, and audio processing capabilities. This release introduces a floating Quick Download HUD, an integrated in-app media player, real-time download bandwidth visualization, 6 custom UI themes, an if-this-then-that smart routing rules engine, device and social media presets, bilingual dual subtitles, AI vocal/karaoke extraction, podcast RSS feed export, and automatic NAS/cloud backups.

### Added

- **Floating Quick-Download HUD (`Ctrl + Shift + D` / Quick Modal)**:
  - Floating, always-on-top quick action modal (`QuickDownloadWindow.axaml`) with clipboard media URL auto-detection.
  - 1-click download actions for Best Video, High-Quality Audio MP3, device/social presets, and direct queueing.
  - Global desktop shortcut `Ctrl + Shift + D` and header trigger button.
  - Interactive CLI `--quick` / `--hud` prompt mode with automatic clipboard inspection.

- **Integrated In-App Mini Media Player / Previewer**:
  - Zero-dependency native media engine (`MiniMediaPlayer.cs` via Win32 MCI / `winmm.dll` with POSIX fallback).
  - Sleek in-app playback card embedded in the Desktop History tab with play/pause toggle, stop, position seek slider, volume control, and external player launcher.
  - Real-time timecode display (`MM:SS / MM:SS`).

- **Live Download Speed & Bandwidth History Graph / Visualizer**:
  - Custom high-performance vector polyline visualizer control (`BandwidthGraphControl.cs`) rendered in real time.
  - Displays dynamic gradient area fill, peak transfer speed tracking, current speed badge, and background guidelines directly inside the progress card.

- **Custom UI Themes & Accent Palettes**:
  - 6 custom theme presets: **Default Dark**, **AMOLED True Black**, **Nord Frost**, **Cyberpunk Neon**, **Catppuccin Mocha**, and **Emerald Matrix**.
  - Persistent theme selection via header dropdown (`ThemeComboBox`), saving preferences to `UserSettings`.
  - Dynamic visual tree surface updating for cards, dialogs, and borders.

- **Smart Routing & Automation Rules Engine**:
  - Conditional if-this-then-that rules engine (`universal_downloader/rules.py`).
  - Evaluates media platform, title keywords, uploader, or duration to automatically route downloads to specific subdirectories, formats, presets, or trigger Whisper transcription and chapter splitting.
  - CLI management flags: `--rules [PATH]` (custom JSON file), `--rules-list` (display configured rules), and `--no-rules` (bypass rules).

- **One-Click Device & Social Media Optimization Presets**:
  - Target optimization profiles: `discord` (<25MB), `discord_10mb` (<10MB), `whatsapp` (<16MB), `car_audio` (MP3 320k normalized), and `tv_theater` (4K/Surround).
  - Dynamic dual-pass target-size bitrate scaling engine (`universal_downloader/presets.py`) ensuring videos fit exact platform upload limits.
  - CLI options: `--preset <name>` and `--preset-list`.

- **Bilingual & Dual Subtitle Generator & Merger**:
  - Subtitle parser and cue alignment engine (`universal_downloader/subtitles.py`).
  - Synchronizes two subtitle streams into a single bilingual SRT file with stacked or side-by-side formatting.
  - CLI options: `--dual-subs` and `--merge-subs FILE1,FILE2`.

- **Podcast RSS Feed Generator for Subscriptions**:
  - Exports standard RSS 2.0 podcast XML feeds with iTunes tags, RFC 822 publication dates, channel artwork, and enclosure media streams (`universal_downloader/feed.py`).
  - Directly importable into AntennaPod, Pocket Casts, Apple Podcasts, and VLC.
  - CLI flags: `--export-rss [URL_OR_ID]` and `--rss-base-url URL`.

- **AI Vocal & Instrumental Stems Separation / Karaoke Extractor**:
  - Dual-mode audio stem separator (`universal_downloader/stems.py`): Demucs deep learning AI model integration and zero-dependency FFmpeg center-channel phase inversion fallback.
  - Extracts clean instrumental accompaniment for karaoke or isolated vocal tracks.
  - CLI flags: `--karaoke` / `--instrumental` and `--isolate-vocals`.

- **Automatic NAS & Cloud Backup Integration**:
  - Post-download synchronization engine (`universal_downloader/backup.py`).
  - Supports authenticated WebDAV HTTP PUT uploads (Nextcloud, ownCloud, Synology, TrueNAS) and local / SMB network shares (`\\server\share`).
  - CLI options: `--backup-target <URI_OR_PATH>`, `--backup-user <USER>`, and `--backup-pass <PASS>`.

- **Interactive Queue Item Priority Reordering**:
  - Added `▲` Move Up and `▼` Move Down buttons on queue items in Desktop Avalonia and Android Compose.
  - Allows reordering pending downloads with animated collection updates.

### Verification

- **204 Python unit and integration tests passing** (`pytest tests/`).
- **22 C# Core unit tests passing** (`dotnet test tests/UniversalDownloader.Core.Tests`).
- Full cross-platform compilation clean with 0 errors across .NET 9 Avalonia Desktop.

## [4.0.0] - 2026-11-20

### 🚀 Major Release: The All-in-One Media Archiving & Automation Suite

Universal Media Downloader v4.0.0 represents our most comprehensive release ever, bringing 15 major capabilities, full cross-platform feature parity across Desktop (Avalonia .NET 9), Android (Jetpack Compose), and CLI, local AI capabilities, and distribution enhancements.

### Added

- **Channel & Playlist Subscriptions (Desktop, Android, CLI)**:
  - Automatically follow and archive new uploads from YouTube channels, creators, and public playlists.
  - Desktop Avalonia UI: Dedicated Subscriptions tab with URL entry, audio/video presets, maximum download limits, sync progress bar, and card grid.
  - Android Jetpack Compose: Subscriptions screen with swipe-to-refresh, background sync, and direct uncompressed media playback.
  - Background CLI sync engine: `python downloader.py --subscriptions-sync --subscriptions-limit 5`.

- **Smart Scheduling, Wi-Fi Constraints & Battery Saver**:
  - Wall-clock download queue scheduling (`--schedule HH:MM`, e.g. `02:00` for off-peak downloads).
  - Battery Saver protection: Pauses or prevents starting heavy downloads when laptop or phone is running on battery power (`--pause-on-battery`).
  - Network constraints: Download only when connected to unmetered Wi-Fi connections (`--only-wifi`).

- **Desktop System Tray & Clipboard Monitoring**:
  - Avalonia desktop system tray icon with background minimize, active status tooltip, and one-click restore.
  - Background clipboard watcher on Desktop: Automatically detects copied media URLs and queues them without opening the app window.

- **aria2c Multi-Connection Acceleration**:
  - Integrated external downloader engine (`--aria2`, `--aria2-connections 16`) for up to 10x faster concurrent downloads on segmented streams.
  - Bundled automated downloader checking and configuration across CLI and Desktop.

- **Manifest V3 Browser Companion Extension (`browser/extension/`)**:
  - Chrome, Edge, and Brave extension featuring 1-click downloads, context-menu actions, and real-time page media stream sniffer (.m3u8, .mpd, HTML5 `<video>` / `<audio>`).
  - Communicates directly with the desktop app via Native Messaging host (`universal_downloader.native_host`).
  - Packaged as a clean zip archive (`UniversalDownloader-v4.0.0-browser-extension.zip`) attached to GitHub Releases.

- **Local AI Transcription with OpenAI Whisper (`--whisper`)**:
  - 100% offline, private speech-to-text transcription using local Whisper models (`tiny`, `base`, `small`, `medium`).
  - Generates synchronized subtitle files (.srt, .vtt) and plain text transcripts (.txt) without sending any audio to external cloud servers.

- **Video-to-GIF Maker, Clip Extractor & Frame Grabber**:
  - Create high-framerate, high-quality animated GIFs with dual-pass FFmpeg palette generation (`--to-gif --gif-fps 15 --gif-width 480`).
  - Extract exact video clips with millisecond precision without re-encoding (`--make-clip 00:01:00-00:01:30`).
  - High-resolution frame grabber saving uncompressed PNG snapshots (`--grab-frame 00:00:45`).

- **Music Tagging & Artwork via MusicBrainz & Cover Art Archive**:
  - Automatic acoustic fingerprinting and metadata lookup (`--tag-music`).
  - Enriches downloaded MP3/M4A/FLAC tracks with verified artist, album title, release year, track number, and high-resolution album artwork.

- **Send to Phone over LAN via QR Code (LocalShare)**:
  - LocalSend-style direct transfer from Desktop to Android or iOS over home Wi-Fi (`--local-share`).
  - Spawns a lightweight local HTTP streaming server with zero cloud relay, displaying an ASCII/graphical QR code in terminal and desktop app for one-click download on mobile.

- **Intelligent Duplicate Detection (`--skip-duplicates`)**:
  - Checks target directories before network requests, matching exact filenames, normalized titles, and video platform IDs to eliminate redundant bandwidth consumption.

- **Anonymous Crash Diagnostics into Neon Database**:
  - Opt-in error telemetry capturing sanitized exception stack traces directly into Neon PostgreSQL serverless database.
  - Automatically redacts usernames, local home directories, IP addresses, and URLs from crash reports.

- **Automated Daily Extractor Health CI Workflow (`.github/workflows/extractor-health.yml`)**:
  - Automated GitHub Actions scheduled workflow running daily test downloads across YouTube, TikTok, Reddit, and Vimeo to detect upstream website changes immediately.

- **Windows Authenticode Code Signing Automation**:
  - Automated PowerShell script (`scripts/sign_windows_binary.ps1`) supporting SignPath.io, Azure Trusted Signing, and PFX certificates.
  - Comprehensive guide in `docs/WINDOWS_CODE_SIGNING.md` on eliminating Windows Defender SmartScreen "Unknown Publisher" warnings.

- **Android Distribution via Obtainium & IzzyOnDroid**:
  - Direct repository update integration via Obtainium deep-link (`obtainium://add/https://github.com/Antony-Gh/Universal-Donwloader`).
  - Standard Fastlane metadata structure in `fastlane/metadata/android/` for IzzyOnDroid and F-Droid package managers.

- **In-App Privacy Transparency Dashboard & GDPR Data Controls**:
  - Dedicated Privacy tab in Avalonia Desktop app with clear privacy guarantees, anonymous device ID reset button, and one-click GDPR remote data wipe.
  - Hidden technical payload inspector by default (`IsVisible=false`, toggleable via `app_config.json` and user settings) to keep the interface friendly.

- **Dedicated Credits & Creator Tab**:
  - Added dedicated Credits & Creator tab honoring **Anthony Gaius** (`@Antony-Gh`) as Creator, Architect & Lead Developer.
  - Interactive profile links, repository shortcuts, issue tracker, email support (`knkmam05@gmail.com`), and open-source acknowledgments (yt-dlp, FFmpeg, Avalonia UI, Jetpack Compose, aria2c, Whisper).
  - CLI `--credits` / `--about` terminal card and JSON output support.

### Changed & Fixed

- **Desktop UI Overhaul (Queue & Subscriptions Tabs)**:
  - Converted Queue and Subscriptions control rows into dedicated responsive toolbar cards utilizing `WrapPanel`.
  - Widened `NumericUpDown` controls from 80px/85px to 105px with `FormatString="0"`, centered text alignment, and generous spacing to completely eliminate text and up/down arrow overlap.
  - Full Arabic (`عربي`) RTL layout compatibility preventing text clipping across all tabs.

### Verification

- **183 Python unit and integration tests passing** (`pytest tests/`).
- **17 C# Core unit tests passing** (`dotnet test tests/UniversalDownloader.Core.Tests`).
- Full cross-platform compilation clean with 0 errors across .NET 9 Avalonia and Android Release Kotlin.

## [3.6.0] - 2026-11-19

### Added

- **Remote Version Lifecycle & Deprecation Enforcement**:
  - Remote kill-switch and deprecation gate disabling client builds prior to **v3.6.0** (like Windows ending support for Win7).
  - Remotely configurable via Neon PostgreSQL `app_version_policy` table and `get_version_policy()` stored procedure with offline `version_policy.json` raw fallback.
  - Granular policy control: `min_supported_version`, `latest_version`, `blocked_versions` blacklist, `sunset_message`, `download_url`, and `enforcement_mode` (`block`, `warn`, `allow`).
  - Terminal CLI (`universal_downloader.version_policy`): Renders ASCII End-of-Life warning and safely halts execution before extractor initialization.
  - Maintainer / Debug bypass support via `--force-deprecated` CLI flag and configuration option.
  - Avalonia Desktop (.NET Core): Real-time policy checking with non-blocking async query, top-bar red End-of-Life banner, and download button disablement.
  - Android Jetpack Compose: `AppUpdateChecker.checkVersionPolicy()`, persistent UI state, and red End-of-Life banner with one-click direct upgrade button.

### Verification

- 142 Python unit and integration tests passing (`pytest tests/test_version_policy.py`).
- `.NET Core` (`UniversalDownloader.Core`), Avalonia Desktop (`UniversalDownloader.Avalonia`), and Android Release Kotlin (`compileReleaseKotlin`) all build cleanly with 0 errors.

## [3.4.0] - 2026-11-19

### Added

- **Anonymous Device & Platform Telemetry**:
  - Automatic hardware form-factor detection across **Desktop PC** vs. **Laptop** vs. **Android** vs. **macOS** vs. **Linux** (using Win32 `GetSystemPowerStatus`, Linux sysfs battery nodes, and Android build properties).
  - Cryptographically secure anonymous persistent installation UUIDv4 (`install_id`) stored locally in user configuration directory with zero personal identifiers.
  - Zero PII / Zero Activity Tracking: No IP addresses, usernames, downloaded URLs, media titles, or files are ever collected.
  - Full opt-out support via `--no-telemetry`, `UD_NO_TELEMETRY=1`, `DO_NOT_TRACK=1`, or settings configuration.
- **Neon Serverless PostgreSQL Integration (`scripts/neon_schema.sql`)**:
  - Complete DDL schema and `record_device_heartbeat` stored function for atomic upserts over Neon's SQL-over-HTTPS endpoint (`POST /sql`).
  - Aggregated analytics views (`v_device_stats`, `v_device_breakdown`, `v_version_breakdown`) providing active device counts (last 7 days / 30 days) and form factor distributions.
  - Step-by-step 1-minute setup guide in `docs/TELEMETRY_SETUP.md`.
- **Maintainer Analytics CLI (`--analytics`, `--release-stats`)**:
  - Live GitHub Releases API download counters broken down by asset type (Windows Executables/MSI, Android APKs, Source archives).
  - Real-time Neon database device breakdown dashboard in console or structured `--json` / `--json-stream` output.
- **Desktop Avalonia & .NET Core Telemetry Integration**:
  - Added `PlatformUtils.DetectDeviceType()`, `GetOrCreateInstallId()`, and `SendTelemetryHeartbeatAsync()` to `UniversalDownloader.Core`.
  - Dispatches non-blocking async heartbeat on Avalonia app launch.
- **Android Jetpack Compose App Telemetry**:
  - Persistent `install_id` via `PreferencesStore` and non-blocking heartbeat dispatch on Android launch via `DownloaderRepository.sendDeviceHeartbeat()`.

- **Friend & Contributor Referral Identification**:
  - Automatically identify specific friends/beta-testers via executable filename pattern (e.g. `UniversalDownloader_ahmed.exe` -> `friend_tag = "ahmed"`), CLI flags (`--friend <name>`, `--ref <tag>`), environment variable (`UD_FRIEND_TAG`), or `config.json`.
  - Added `v_friend_installs` view and dedicated **Identified Friends & Beta Testers** section in maintainer `--analytics` CLI dashboard.
- **Extended Hardware & Regional Demographics**:
  - Automatic detection of system locale/language, system timezone, CPU cores, CPU architecture (`x86_64`, `arm64`), total physical RAM in GB, primary screen resolution, and network connection status with zero elevated permissions.

### Verification

- 134 Python unit and integration tests passing (`pytest`).
- `.NET Core` (`UniversalDownloader.Core`), Avalonia Desktop (`UniversalDownloader.Avalonia`), and Android Release Kotlin (`compileReleaseKotlin`) all build cleanly with 0 errors.

## [3.3.0] - 2026-11-19

### Added

- **YouTube Canonical URL Parsing**: Strict 11-character video ID extraction across `youtu.be`, `embed`, `live`, `shorts`, and `watch` URLs while stripping tracking params (`si`, `feature`, `fbclid`) and preserving playlist `list=` context.
- **YouTube Text Search (`--search`) & Live Autosuggest (`--suggest`)**: Search by song/artist name directly from CLI, Avalonia Desktop UI, and Android Jetpack Compose UI with debounced live autosuggestions.
- **Staged Progress Lifecycle**: Granular progress stages (`preparing`, `checking`, `extracting`, `downloading`, `converting`, `completed`) across Python JSON stream, `.NET Core`, and Android UI.
- **Deep-Link Format Shortcuts**: Support `#ID/mp3`, `#ID/mp4`, `url#mp3`, and `url#audio` hashes to automatically select audio/video mode.
- **Smart Subfolder Routing & Filename Sanitization (`--organize`, `--clean-filenames`)**: Organize downloads by `none`, `platform`, `uploader`, or `date` and strip clickbait tags (`[Official Video]`, `(Lyrics)`, `4K`) and emojis.
- **Browser Native Messaging Host (CoApp) & Userscript**: Standard Chrome/Edge/Firefox stdio Native Messaging host (`--native-host`, `--register-native-host`) plus `browser/universal_downloader.user.js` for 1-click Video/MP3 downloads.
- **Generic Webpage Media Sniffer (`--sniff`)**: Parse arbitrary HTML pages for `<video>`, `<audio>`, `<source>`, OpenGraph, Twitter cards, JSON-LD `contentUrl`, and inline HLS (`.m3u8`) / DASH (`.mpd`) streams.
- **Direct Local Media Converter (`--convert`, `--convert-audio`, `--convert-video`)**: Convert local files or losslessly remux containers directly via bundled FFmpeg.
- **Live Stream Recording Duration Cap (`--record-duration`, `--live-from-start`)**: Record live broadcasts with clean FFmpeg `-t` cutoff and container finalization.
- **MIT License**: Added root `LICENSE` file and updated package metadata.

### Verification

- 109 Python unit/integration tests passing (`pytest`).
- `.NET Core` (`UniversalDownloader.Core`), Avalonia Desktop (`UniversalDownloader.Avalonia`), and Android Release Kotlin (`compileReleaseKotlin`) all build cleanly with 0 errors.
