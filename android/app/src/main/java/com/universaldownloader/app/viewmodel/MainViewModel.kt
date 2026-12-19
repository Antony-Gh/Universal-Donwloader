package com.universaldownloader.app.viewmodel

import android.app.Application
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import com.universaldownloader.app.UniversalDownloaderApp
import com.universaldownloader.app.data.SmartRoutingRule
import com.universaldownloader.app.data.SmartRulesStore
import com.universaldownloader.app.engine.AppUpdateChecker
import com.universaldownloader.app.engine.AppUpdateInfo
import com.universaldownloader.app.engine.VersionPolicyResult
import com.universaldownloader.app.engine.DownloaderRepository
import com.universaldownloader.app.engine.SearchResultItem
import com.universaldownloader.app.model.CodecOption
import com.universaldownloader.app.model.DownloadOptions
import com.universaldownloader.app.model.EngineStatus
import com.universaldownloader.app.model.HistoryEntry
import com.universaldownloader.app.model.LogEntry
import com.universaldownloader.app.model.MediaMetadata
import com.universaldownloader.app.model.OrganizeMode
import com.universaldownloader.app.model.QualityOption
import com.universaldownloader.app.model.QueueItem
import com.universaldownloader.app.model.QueueItemStatus
import com.universaldownloader.app.model.SniffedMediaItem
import com.universaldownloader.app.model.StreamFormat
import com.universaldownloader.app.model.SubscriptionEntry
import com.universaldownloader.app.service.DownloadForegroundService
import com.universaldownloader.app.ui.i18n.AppLanguage
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.util.Locale
import java.util.UUID

data class MainUiState(
    val engineStatus: EngineStatus = EngineStatus.INITIALIZING,
    val engineStatusMessage: String = "Initializing Python, yt-dlp & FFmpeg engine...",
    val urlInput: String = "",
    val options: DownloadOptions = DownloadOptions(),
    val isFetchingMetadata: Boolean = false,
    val metadata: MediaMetadata? = null,
    val preliminaryPlatform: String = "",
    val suggestions: List<String> = emptyList(),
    val searchResults: List<SearchResultItem> = emptyList(),
    val isSearchingYoutube: Boolean = false,
    val sniffedMedia: List<SniffedMediaItem> = emptyList(),
    val isSniffingPage: Boolean = false,
    val isConvertingLocal: Boolean = false,
    val isInspectingStreams: Boolean = false,
    val isDownloadingProfilePic: Boolean = false,
    val isDownloadingCoverImage: Boolean = false,
    val streams: List<StreamFormat> = emptyList(),
    val streamsHeader: String = "Enter or paste a media URL to inspect available streams.",
    val isDownloading: Boolean = false,
    val isIndeterminateProgress: Boolean = false,
    val downloadProgress: Float = 0f,
    val downloadStatusText: String = "",
    val downloadEtaText: String = "",
    val logs: List<LogEntry> = emptyList(),
    val logFilter: String = "",
    val history: List<HistoryEntry> = emptyList(),
    val historySearch: String = "",
    val isLoadingHistory: Boolean = false,
    val isCheckingAppUpdate: Boolean = false,
    val isDownloadingAppUpdate: Boolean = false,
    val appUpdateDownloadProgress: Float = 0f,
    val readyToInstallApkPath: String? = null,
    val appUpdateInfo: AppUpdateInfo? = null,
    val versionPolicy: VersionPolicyResult? = null,
    val isUpdateBannerDismissed: Boolean = false,
    val detectedClipboardUrl: String? = null,
    val queue: List<QueueItem> = emptyList(),
    val isQueueRunning: Boolean = false,
    val subscriptions: List<SubscriptionEntry> = emptyList(),
    val isSyncingSubscriptions: Boolean = false,
    val isSubscriptionsDialogOpen: Boolean = false,
    val language: AppLanguage = AppLanguage.EN,
    val globalStatus: String = "Initializing engine...",
    val selectedTab: Int = 0,
    val showChangeLogDialog: Boolean = false,
    val isRefreshingUrlDialogOpen: Boolean = false,
    val refreshUrlTargetId: String? = null,
    val refreshUrlCurrentAddress: String = "",
    val isProbingRefreshUrl: Boolean = false,
    val refreshUrlStatusMessage: String? = null,
    val isLanReceiveDialogOpen: Boolean = false,
    val isReceivingFromPc: Boolean = false,
    val lanReceiveProgress: Float = 0f,
    val lanReceiveStatusMessage: String? = null,
    val smartRules: List<SmartRoutingRule> = emptyList(),
    val isSmartRulesDialogOpen: Boolean = false,
    val isPlaylistPickerOpen: Boolean = false,
    val isLoadingPlaylistEntries: Boolean = false,
    val playlistPickerTitle: String = "",
    val playlistEntries: List<com.universaldownloader.app.model.PlaylistEntry> = emptyList(),
    val playlistPickerError: String? = null,
    val isShrinkTrimDialogOpen: Boolean = false,
    val isKaraokeDialogOpen: Boolean = false,
    val isRunningMediaTool: Boolean = false,
    val mediaToolStatusMessage: String? = null,
    val isClipMode: Boolean = false,
    val isLoadingClipPreview: Boolean = false,
    val selectedClipPreviewQuality: String = "Auto",
) {
    val isAnyTaskRunning: Boolean
        get() = engineStatus == EngineStatus.INITIALIZING ||
            engineStatus == EngineStatus.UPDATING ||
            isFetchingMetadata ||
            isInspectingStreams ||
            isDownloadingProfilePic ||
            isDownloadingCoverImage ||
            isDownloading ||
            isQueueRunning ||
            isLoadingHistory ||
            isCheckingAppUpdate
}

class MainViewModel(application: Application) : AndroidViewModel(application) {

    private val app = application as UniversalDownloaderApp
    private val repo = app.repository
    private val historyStore = app.historyStore
    private val prefsStore = app.preferencesStore
    private val subStore = app.subscriptionStore
    private val smartRulesStore = SmartRulesStore(app)
    private val updateChecker = AppUpdateChecker()

    private val _uiState = MutableStateFlow(
        MainUiState(
            options = prefsStore.loadOptions(),
            language = if (prefsStore.loadLanguageCode() == "ar") AppLanguage.AR else AppLanguage.EN,
            smartRules = smartRulesStore.loadRules(),
        )
    )
    val uiState: StateFlow<MainUiState> = _uiState.asStateFlow()

    private var metadataJob: Job? = null
    private var suggestJob: Job? = null
    private var searchJob: Job? = null
    private var downloadJob: Job? = null
    private var activeProcessId: String? = null
    private var lastFetchedUrl: String? = null
    private var dismissedClipboardUrl: String? = null
    private var autoUpdateAttemptedForDownload: Boolean = false

    private val supportedClipboardHosts = listOf(
        "youtube.com", "youtu.be", "instagram.com", "tiktok.com", "facebook.com", "fb.watch",
        "twitter.com", "x.com", "soundcloud.com", "vimeo.com", "reddit.com", "redd.it",
        "twitch.tv", "threads.net", "pinterest.com", "pin.it", "dailymotion.com",
    )

    init {
        initializeEngine()
        loadHistory()
        loadSubscriptions()
        checkForAppUpdate(silent = true)
        val lastSeen = prefsStore.getLastSeenVersion()
        val currentVer = com.universaldownloader.app.BuildConfig.VERSION_NAME
        if (lastSeen.isBlank() || lastSeen != currentVer) {
            _uiState.update { it.copy(showChangeLogDialog = true) }
        }
        viewModelScope.launch(Dispatchers.IO) {
            val store = (getApplication<Application>() as UniversalDownloaderApp).preferencesStore
            if (store.isTelemetryEnabled()) {
                val installId = store.getOrCreateInstallId()
                val friendTag = store.getFriendTag()
                repo.sendDeviceHeartbeat(installId, friendTag, store)
            }
        }
    }

    fun dismissChangeLogDialog() {
        prefsStore.setLastSeenVersion(com.universaldownloader.app.BuildConfig.VERSION_NAME)
        _uiState.update { it.copy(showChangeLogDialog = false) }
    }

    fun openChangeLogDialog() {
        _uiState.update { it.copy(showChangeLogDialog = true) }
    }

    fun openRefreshUrlDialog(targetId: String? = null, currentUrl: String = "") {
        _uiState.update {
            it.copy(
                isRefreshingUrlDialogOpen = true,
                refreshUrlTargetId = targetId,
                refreshUrlCurrentAddress = currentUrl.ifBlank { it.urlInput },
                refreshUrlStatusMessage = null,
                isProbingRefreshUrl = false,
            )
        }
    }

    fun closeRefreshUrlDialog() {
        _uiState.update { it.copy(isRefreshingUrlDialogOpen = false, refreshUrlStatusMessage = null) }
    }

    fun probeAndApplyRefreshUrl(newUrl: String, onComplete: ((Boolean) -> Unit)? = null) {
        val targetId = _uiState.value.refreshUrlTargetId
        val cleanUrl = newUrl.trim()
        if (cleanUrl.isBlank()) {
            _uiState.update { it.copy(refreshUrlStatusMessage = "Please enter a valid URL.") }
            onComplete?.invoke(false)
            return
        }

        _uiState.update {
            it.copy(
                isProbingRefreshUrl = true,
                refreshUrlStatusMessage = "Probing address and verifying HTTP Range support...",
            )
        }
        appendLog("[Info] Checking refreshed download address and Range support.")
        viewModelScope.launch {
            val probe = com.universaldownloader.app.engine.UrlRefresher.probeNewUrl(cleanUrl)
            if (probe.isValid) {
                if (targetId != null) {
                    val newQueue = _uiState.value.queue.map { item ->
                        if (item.id == targetId) item.copy(url = cleanUrl) else item
                    }
                    _uiState.update { it.copy(queue = newQueue) }
                } else {
                    _uiState.update { it.copy(urlInput = cleanUrl) }
                }
                appendLog("[Success] Refreshed download address passed validation and was applied.")
                _uiState.update {
                    it.copy(
                        isProbingRefreshUrl = false,
                        isRefreshingUrlDialogOpen = false,
                        refreshUrlStatusMessage = null,
                    )
                }
                onComplete?.invoke(true)
            } else {
                val err = probe.errorMessage ?: "Failed to validate server response."
                appendLog("[Warning] Refreshed download address rejected: $err")
                _uiState.update {
                    it.copy(
                        isProbingRefreshUrl = false,
                        refreshUrlStatusMessage = err,
                    )
                }
                onComplete?.invoke(false)
            }
        }
    }

    fun checkForAppUpdate(silent: Boolean = false) {
        if (_uiState.value.isCheckingAppUpdate) return
        viewModelScope.launch {
            _uiState.update {
                it.copy(
                    isCheckingAppUpdate = true,
                    globalStatus = if (silent) it.globalStatus else "Checking GitHub Releases for app updates...",
                )
            }
            if (!silent) appendLog("[Info] Checking for app updates.")
            val policy = updateChecker.checkVersionPolicy()
            if (!policy.isSupported) {
                appendLog("[Critical] App version v${com.universaldownloader.app.BuildConfig.VERSION_NAME} is deprecated (minimum required: v${policy.minSupportedVersion}). Please update.")
            }

            val result = updateChecker.checkForUpdates()
            result.fold(
                onSuccess = { info ->
                    if (info.isUpdateAvailable) {
                        appendLog("[Info] App update available: v${info.latestVersion} (current: v${info.currentVersion})")
                    } else if (!silent) {
                        appendLog("[Success] App is up to date (v${info.currentVersion}).")
                    }
                    _uiState.update {
                        it.copy(
                            isCheckingAppUpdate = false,
                            appUpdateInfo = info,
                            versionPolicy = policy,
                            isUpdateBannerDismissed = if (info.isUpdateAvailable) false else it.isUpdateBannerDismissed,
                            globalStatus = when {
                                !policy.isSupported -> "Version deprecated: min v${policy.minSupportedVersion} required"
                                info.isUpdateAvailable -> "App update available: v${info.latestVersion}"
                                !silent -> "App is up to date (v${info.currentVersion})"
                                else -> it.globalStatus
                            },
                        )
                    }
                },
                onFailure = { err ->
                    appendLog("[Warning] App update check failed: ${err.message ?: err.javaClass.simpleName}")
                    _uiState.update {
                        it.copy(
                            isCheckingAppUpdate = false,
                            versionPolicy = policy,
                            globalStatus = if (!policy.isSupported) "Version deprecated: min v${policy.minSupportedVersion} required" else if (silent) it.globalStatus else "Update check failed",
                        )
                    }
                },
            )
        }
    }

    fun dismissUpdateBanner() {
        _uiState.update { it.copy(isUpdateBannerDismissed = true) }
    }

    fun downloadUpdateApk() {
        val info = _uiState.value.appUpdateInfo ?: return
        if (_uiState.value.isDownloadingAppUpdate) return
        viewModelScope.launch {
            _uiState.update {
                it.copy(
                    isDownloadingAppUpdate = true,
                    appUpdateDownloadProgress = 0f,
                    readyToInstallApkPath = null,
                    globalStatus = "Downloading app update v${info.latestVersion}...",
                )
            }
            appendLog("[Info] Downloading app update APK v${info.latestVersion}.")
            val dest = java.io.File(app.cacheDir, info.assetName ?: "UniversalDownloader-update.apk")
            val result = updateChecker.downloadApk(
                downloadUrl = info.downloadUrl,
                destFile = dest,
                expectedBytes = info.assetSizeBytes,
                onProgress = { pct ->
                    _uiState.update {
                        it.copy(
                            appUpdateDownloadProgress = pct,
                            globalStatus = String.format(Locale.US, "Downloading update v%s: %.0f%%", info.latestVersion, pct),
                        )
                    }
                },
            )
            result.fold(
                onSuccess = { apkFile ->
                    appendLog("[Success] Downloaded update APK: ${apkFile.name}")
                    _uiState.update {
                        it.copy(
                            isDownloadingAppUpdate = false,
                            appUpdateDownloadProgress = 100f,
                            readyToInstallApkPath = apkFile.absolutePath,
                            globalStatus = "Update v${info.latestVersion} ready to install!",
                        )
                    }
                },
                onFailure = { err ->
                    appendLog("[Error] APK download failed: ${err.message ?: err.javaClass.simpleName}")
                    _uiState.update {
                        it.copy(
                            isDownloadingAppUpdate = false,
                            globalStatus = "Update download failed",
                        )
                    }
                },
            )
        }
    }

    fun consumeReadyApkPath() {
        _uiState.update { it.copy(readyToInstallApkPath = null) }
    }

    fun onClipboardTextDetected(rawText: String) {
        val candidate = repo.normalizeUrl(rawText)
        if (candidate.isBlank() || (!candidate.startsWith("http://") && !candidate.startsWith("https://"))) {
            return
        }
        val lower = candidate.lowercase(Locale.US)
        if (supportedClipboardHosts.none { lower.contains(it) }) return
        if (candidate == _uiState.value.urlInput.trim() || candidate == dismissedClipboardUrl) return

        _uiState.update { it.copy(detectedClipboardUrl = candidate) }
    }

    fun acceptClipboardUrl() {
        val url = _uiState.value.detectedClipboardUrl ?: return
        _uiState.update { it.copy(detectedClipboardUrl = null) }
        onUrlChanged(url, immediate = true)
    }

    fun dismissClipboardUrl() {
        dismissedClipboardUrl = _uiState.value.detectedClipboardUrl
        _uiState.update { it.copy(detectedClipboardUrl = null) }
    }

    private fun initializeEngine() {
        viewModelScope.launch {
            appendLog("Bootstrapping embedded Python 3, yt-dlp & FFmpeg runtime...")
            val result = repo.initEngine()
            result.fold(
                onSuccess = {
                    val currentVer = repo.getEngineVersion()
                    val verSuffix = if (!currentVer.isNullOrBlank()) " v$currentVer" else ""
                    _uiState.update {
                        it.copy(
                            engineStatus = EngineStatus.READY,
                            engineStatusMessage = "Engine ready (yt-dlp$verSuffix + FFmpeg)",
                            globalStatus = "Ready",
                        )
                    }
                    appendLog("[Success] Embedded yt-dlp$verSuffix & FFmpeg runtime ready.")

                    // If a URL was queued via cold-boot Share Intent while engine was initializing, trigger metadata fetch now
                    val pendingUrl = _uiState.value.urlInput
                    if (pendingUrl.isNotBlank() && repo.isValidUrl(pendingUrl) && _uiState.value.metadata == null) {
                        triggerMetadataFetch(pendingUrl, immediate = true)
                    }

                    // Auto-update check: if bundled version is from 2025 or missing, silently update in background
                    if (currentVer == null || currentVer.startsWith("2025")) {
                        viewModelScope.launch(Dispatchers.IO) {
                            appendLog("Checking for yt-dlp engine updates in background...")
                            repo.updateEngine().fold(
                                onSuccess = { msg ->
                                    appendLog("[Engine] $msg")
                                    val newVer = repo.getEngineVersion()
                                    val newVerSuffix = if (!newVer.isNullOrBlank()) " v$newVer" else ""
                                    _uiState.update {
                                        it.copy(
                                            engineStatusMessage = "Engine ready (yt-dlp$newVerSuffix + FFmpeg)",
                                        )
                                    }
                                },
                                onFailure = { err ->
                                    appendLog("[Warning] Background engine update failed: ${err.message ?: err.javaClass.simpleName}")
                                }
                            )
                        }
                    }
                },
                onFailure = { err ->
                    val msg = err.message ?: "Unknown engine initialization failure"
                    _uiState.update {
                        it.copy(
                            engineStatus = EngineStatus.ERROR,
                            engineStatusMessage = "Engine init failed: $msg",
                            globalStatus = "Engine error: $msg",
                        )
                    }
                    appendLog("[Error] Failed to initialize engine: $msg")
                },
            )
        }
    }

    fun updateYtDlpEngine() {
        if (_uiState.value.engineStatus == EngineStatus.UPDATING || _uiState.value.isDownloading) return
        viewModelScope.launch {
            _uiState.update {
                it.copy(
                    engineStatus = EngineStatus.UPDATING,
                    globalStatus = "Updating yt-dlp engine...",
                )
            }
            appendLog("Checking for yt-dlp engine updates...")
            val result = repo.updateEngine()
            result.fold(
                onSuccess = { message ->
                    appendLog("[Success] $message")
                    val newVer = repo.getEngineVersion()
                    val newVerSuffix = if (!newVer.isNullOrBlank()) " v$newVer" else ""
                    _uiState.update {
                        it.copy(
                            engineStatus = EngineStatus.READY,
                            engineStatusMessage = "Engine ready (yt-dlp$newVerSuffix + FFmpeg)",
                            globalStatus = message,
                        )
                    }
                },
                onFailure = { err ->
                    val msg = err.message ?: "Update failed"
                    appendLog("[Error] Engine update failed: $msg")
                    _uiState.update {
                        it.copy(
                            engineStatus = EngineStatus.READY,
                            globalStatus = "Update failed: $msg",
                        )
                    }
                },
            )
        }
    }

    fun selectTab(index: Int) {
        _uiState.update { it.copy(selectedTab = index) }
    }

    fun toggleLanguage() {
        _uiState.update { state ->
            val next = if (state.language == AppLanguage.AR) AppLanguage.EN else AppLanguage.AR
            prefsStore.saveLanguageCode(next.code)
            state.copy(language = next)
        }
    }

    fun onUrlChanged(newValue: String, immediate: Boolean = false) {
        val (cleanedUrl, formatHint) = DownloaderRepository.extractFormatHint(newValue)
        if (formatHint != null) {
            when (formatHint) {
                "mp3", "audio", "m4a", "flac", "opus", "wav", "aac" -> {
                    updateQuality(QualityOption.AUDIO_MP3)
                }
                "mp4", "video" -> {
                    if (_uiState.value.options.quality == QualityOption.AUDIO_MP3) {
                        updateQuality(QualityOption.BEST)
                    }
                }
            }
        }
        val targetInput = if (cleanedUrl.isNotEmpty() && cleanedUrl != newValue) cleanedUrl else newValue
        _uiState.update { it.copy(urlInput = targetInput) }
        triggerMetadataFetch(targetInput, immediate)
        triggerSuggestionsFetch(targetInput)
    }

    private fun triggerSuggestionsFetch(rawInput: String) {
        suggestJob?.cancel()
        val trimmed = rawInput.trim()
        if (repo.isValidUrl(trimmed) || trimmed.length !in 2..64 || trimmed.contains("://") || trimmed.startsWith("www.", ignoreCase = true)) {
            if (_uiState.value.suggestions.isNotEmpty()) {
                _uiState.update { it.copy(suggestions = emptyList()) }
            }
            return
        }
        suggestJob = viewModelScope.launch {
            delay(350)
            val list = repo.fetchSuggestions(trimmed, onLog = ::appendLog)
            _uiState.update { it.copy(suggestions = list) }
        }
    }

    fun searchYoutube(queryOverride: String? = null) {
        val query = (queryOverride ?: _uiState.value.urlInput).trim()
        if (query.length < 2) return
        searchJob?.cancel()
        suggestJob?.cancel()
        _uiState.update {
            it.copy(
                urlInput = query,
                suggestions = emptyList(),
                isSearchingYoutube = true,
                globalStatus = "Searching YouTube for \"$query\"...",
            )
        }
        searchJob = viewModelScope.launch {
            appendLog("[Info] YouTube search started.")
            val result = repo.searchYoutube(query, limit = 10, onLog = ::appendLog)
            result.onSuccess { items ->
                appendLog("[Success] YouTube search returned ${items.size} result(s).")
                _uiState.update {
                    it.copy(
                        isSearchingYoutube = false,
                        searchResults = items,
                        globalStatus = if (items.isNotEmpty()) "Found ${items.size} YouTube results" else "No YouTube results found",
                    )
                }
            }.onFailure { err ->
                appendLog("[Error] YouTube search failed: ${err.message ?: err.javaClass.simpleName}")
                _uiState.update {
                    it.copy(
                        isSearchingYoutube = false,
                        globalStatus = "Search failed: ${err.message ?: "unknown error"}",
                    )
                }
            }
        }
    }

    fun selectSearchResult(item: SearchResultItem) {
        _uiState.update { it.copy(searchResults = emptyList(), suggestions = emptyList()) }
        onUrlChanged(item.url, immediate = true)
    }

    fun dismissSearchResults() {
        _uiState.update { it.copy(searchResults = emptyList(), suggestions = emptyList()) }
    }

    fun onSharedTextReceived(sharedText: String) {
        val cleaned = repo.normalizeUrl(sharedText)
        if (cleaned.isNotBlank()) {
            _uiState.update { it.copy(urlInput = cleaned, selectedTab = 0) }
            if (_uiState.value.engineStatus == EngineStatus.READY) {
                triggerMetadataFetch(cleaned, immediate = true)
            }
        }
    }

    fun isValidUrl(url: String): Boolean = repo.isValidUrl(url)
    fun isProfileUrl(url: String): Boolean = repo.isProfileUrl(url)

    private fun triggerMetadataFetch(rawInput: String, immediate: Boolean) {
        metadataJob?.cancel()

        if (!repo.isValidUrl(rawInput)) {
            lastFetchedUrl = null
            _uiState.update {
                it.copy(
                    isFetchingMetadata = false,
                    metadata = null,
                    preliminaryPlatform = "",
                )
            }
            return
        }

        val cleaned = repo.normalizeUrl(rawInput)
        if (cleaned.isBlank() || (!cleaned.startsWith("http://") && !cleaned.startsWith("https://"))) {
            lastFetchedUrl = null
            _uiState.update {
                it.copy(
                    isFetchingMetadata = false,
                    metadata = null,
                    preliminaryPlatform = "",
                )
            }
            return
        }

        if (cleaned == lastFetchedUrl && _uiState.value.metadata != null) {
            return
        }

        if (_uiState.value.engineStatus != EngineStatus.READY) {
            return
        }

        metadataJob = viewModelScope.launch {
            if (!immediate) {
                delay(450)
            }
            lastFetchedUrl = cleaned
            val platform = repo.detectPlatformLabel(cleaned)
            _uiState.update {
                it.copy(
                    isFetchingMetadata = true,
                    preliminaryPlatform = platform,
                    metadata = null,
                    globalStatus = "Fetching media metadata & thumbnail...",
                )
            }

            appendLog("[Info] Fetching media metadata and available streams.")
            val result = repo.fetchMetadataAndFormats(cleaned, _uiState.value.options.cookiesFilePath, ::appendLog)
            result.fold(
                onSuccess = { meta ->
                    appendLog("[Success] Metadata loaded; found ${meta.formats.size} stream(s).")
                    val supportedQualities = meta.getSupportedQualities()
                    val supportedCodecs = meta.getSupportedCodecs()

                    val currentQuality = _uiState.value.options.quality
                    val adjustedQuality = if (supportedQualities.isNotEmpty() && currentQuality !in supportedQualities) {
                        QualityOption.BEST
                    } else {
                        currentQuality
                    }

                    val currentCodec = _uiState.value.options.codec
                    val adjustedCodec = if (supportedCodecs.isNotEmpty() && currentCodec !in supportedCodecs) {
                        CodecOption.AUTO
                    } else {
                        currentCodec
                    }

                    if (adjustedQuality != currentQuality || adjustedCodec != currentCodec) {
                        updateAndPersistOptions { it.copy(quality = adjustedQuality, codec = adjustedCodec) }
                    }

                    _uiState.update {
                        it.copy(
                            isFetchingMetadata = false,
                            metadata = meta,
                            streams = meta.formats,
                            streamsHeader = "Found ${meta.formats.size} streams for: ${meta.title}",
                            globalStatus = "Loaded: ${meta.title}",
                        )
                    }
                },
                onFailure = { err ->
                    appendLog("[Warning] Metadata preview failed: ${err.message ?: err.javaClass.simpleName}")
                    _uiState.update {
                        it.copy(
                            isFetchingMetadata = false,
                            globalStatus = "Ready to download",
                        )
                    }
                },
            )
        }
    }

    fun inspectStreams() {
        val cleaned = repo.normalizeUrl(_uiState.value.urlInput)
        if (cleaned.isBlank() || _uiState.value.engineStatus != EngineStatus.READY) return

        viewModelScope.launch {
            _uiState.update {
                it.copy(
                    selectedTab = 1,
                    isInspectingStreams = true,
                    streamsHeader = "Inspecting available video & audio streams...",
                    globalStatus = "Inspecting stream formats...",
                )
            }

            appendLog("[Info] Stream inspection started.")
            val result = repo.fetchMetadataAndFormats(cleaned, _uiState.value.options.cookiesFilePath, ::appendLog)
            result.fold(
                onSuccess = { meta ->
                    lastFetchedUrl = cleaned
                    appendLog("[Success] Stream inspection completed; found ${meta.formats.size} stream(s).")
                    _uiState.update {
                        it.copy(
                            isInspectingStreams = false,
                            metadata = meta,
                            streams = meta.formats,
                            streamsHeader = "Found ${meta.formats.size} streams for: ${meta.title}",
                            globalStatus = "Found ${meta.formats.size} streams available.",
                        )
                    }
                },
                onFailure = { err ->
                    val msg = err.message ?: "Inspection failed"
                    appendLog("[Error] Stream inspection failed: ${err.message ?: err.javaClass.simpleName}")
                    _uiState.update {
                        it.copy(
                            isInspectingStreams = false,
                            streamsHeader = "Inspection failed: $msg",
                            globalStatus = "Inspection failed",
                        )
                    }
                },
            )
        }
    }

    private fun updateAndPersistOptions(transform: (DownloadOptions) -> DownloadOptions) {
        _uiState.update { state ->
            val updated = transform(state.options)
            prefsStore.saveOptions(updated)
            state.copy(options = updated)
        }
    }

    fun updateQuality(quality: QualityOption) {
        updateAndPersistOptions { it.copy(quality = quality, explicitFormatId = null) }
    }

    fun updateCodec(codec: CodecOption) {
        updateAndPersistOptions { it.copy(codec = codec) }
    }

    fun updateFragments(count: Int) {
        updateAndPersistOptions { it.copy(concurrentFragments = count.coerceIn(1, 16)) }
    }

    fun updateEmbedMetadata(enabled: Boolean) {
        updateAndPersistOptions { it.copy(embedMetadata = enabled) }
    }

    fun updateKeepMetadataFile(enabled: Boolean) {
        updateAndPersistOptions { it.copy(keepMetadataFile = enabled) }
    }

    fun updateSpeedLimit(limit: String) {
        updateAndPersistOptions { it.copy(speedLimit = limit) }
    }

    fun updateNormalizeAudio(enabled: Boolean) {
        updateAndPersistOptions { it.copy(normalizeAudio = enabled) }
    }

    fun updateChecksum(checksum: String) {
        updateAndPersistOptions { it.copy(checksum = checksum) }
    }

    fun updateAutoChecksum(enabled: Boolean) {
        updateAndPersistOptions { it.copy(autoChecksum = enabled) }
    }

    fun updateAudioFormat(format: com.universaldownloader.app.model.AudioFormatOption) {
        updateAndPersistOptions { it.copy(audioFormat = format) }
    }

    fun updateVideoContainer(container: com.universaldownloader.app.model.VideoContainerOption) {
        updateAndPersistOptions { it.copy(videoContainer = container) }
    }

    fun updateEmbedThumbnail(enabled: Boolean) {
        updateAndPersistOptions { it.copy(embedThumbnail = enabled) }
    }

    fun updateEmbedSubs(enabled: Boolean) {
        updateAndPersistOptions { it.copy(embedSubs = enabled) }
    }

    fun updateWriteThumbnail(enabled: Boolean) {
        updateAndPersistOptions { it.copy(writeThumbnail = enabled) }
    }

    fun importCookiesFromUri(uri: android.net.Uri) {
        viewModelScope.launch(Dispatchers.IO) {
            try {
                val dest = java.io.File(app.filesDir, "cookies.txt")
                app.contentResolver.openInputStream(uri)?.use { input ->
                    dest.outputStream().use { output -> input.copyTo(output) }
                }
                updateAndPersistOptions { it.copy(cookiesFilePath = dest.absolutePath) }
                appendLog("[Success] Imported cookies.txt for authenticated downloads.")
            } catch (e: Exception) {
                appendLog("[Error] Failed to import cookies file: ${e.message}")
            }
        }
    }

    fun saveWebViewCookies(netscapeLines: List<String>, siteLabel: String) {
        if (netscapeLines.isEmpty()) {
            appendLog("[Warning] No cookies found for $siteLabel. Make sure you finished signing in first.")
            _uiState.update { it.copy(globalStatus = "No cookies captured for $siteLabel") }
            return
        }
        viewModelScope.launch(Dispatchers.IO) {
            try {
                val dest = java.io.File(app.filesDir, "cookies.txt")
                // Preserve existing cookies from other domains while updating/adding new ones
                val existingLines = if (dest.exists()) {
                    dest.readLines().filter { it.isNotBlank() && !it.startsWith("#") }
                } else {
                    emptyList()
                }
                val merged = LinkedHashMap<String, String>()
                (existingLines + netscapeLines).forEach { line ->
                    val cols = line.split('\t')
                    if (cols.size >= 7) {
                        merged["${cols[0]}|${cols[5]}"] = line
                    }
                }
                val content = buildString {
                    appendLine("# Netscape HTTP Cookie File")
                    appendLine("# Generated by Universal Media Downloader WebView Login")
                    merged.values.forEach { appendLine(it) }
                }
                dest.writeText(content)
                updateAndPersistOptions { it.copy(cookiesFilePath = dest.absolutePath) }
                appendLog("[Success] Saved ${netscapeLines.size} cookies for $siteLabel (${merged.size} total).")
                _uiState.update { it.copy(globalStatus = "Saved $siteLabel login cookies!") }
            } catch (e: Exception) {
                appendLog("[Error] Failed to save WebView cookies: ${e.message}")
            }
        }
    }

    fun clearCookiesFile() {
        viewModelScope.launch(Dispatchers.IO) {
            try {
                java.io.File(app.filesDir, "cookies.txt").delete()
            } catch (_: Exception) {
            }
            updateAndPersistOptions { it.copy(cookiesFilePath = null) }
            appendLog("Cleared cookies.txt authentication file.")
        }
    }

    fun updateStartTime(value: String) {
        _uiState.update { cur ->
            val hasClip = value.isNotBlank() || cur.options.endTime.isNotBlank()
            cur.copy(
                options = cur.options.copy(startTime = value),
                isClipMode = hasClip || cur.isClipMode,
            )
        }
    }

    fun updateEndTime(value: String) {
        _uiState.update { cur ->
            val hasClip = cur.options.startTime.isNotBlank() || value.isNotBlank()
            cur.copy(
                options = cur.options.copy(endTime = value),
                isClipMode = hasClip || cur.isClipMode,
            )
        }
    }

    fun setClipMode(enabled: Boolean) {
        _uiState.update { cur ->
            if (!enabled) {
                cur.copy(
                    isClipMode = false,
                    isLoadingClipPreview = false,
                    options = cur.options.copy(startTime = "", endTime = ""),
                )
            } else {
                val dur = cur.metadata?.durationSeconds ?: 0L
                val initStart = cur.options.startTime.ifBlank { "00:00" }
                val initEnd = cur.options.endTime.ifBlank {
                    if (dur > 0L) formatClipClock(dur) else ""
                }
                cur.copy(
                    isClipMode = true,
                    options = cur.options.copy(startTime = initStart, endTime = initEnd),
                )
            }
        }
        if (enabled && getBestClipPreviewStreamUrl().isNullOrBlank()) {
            ensureClipPreviewReady()
        }
    }

    fun ensureClipPreviewReady() {
        val cleaned = repo.normalizeUrl(_uiState.value.urlInput)
        if (cleaned.isBlank() || _uiState.value.engineStatus != EngineStatus.READY || _uiState.value.isLoadingClipPreview) {
            return
        }
        if (!getBestClipPreviewStreamUrl().isNullOrBlank()) return

        viewModelScope.launch {
            _uiState.update { it.copy(isLoadingClipPreview = true) }
            appendLog("[Info] Loading streams for clip preview.")
            val result = repo.fetchMetadataAndFormats(cleaned, _uiState.value.options.cookiesFilePath, ::appendLog)
            result.fold(
                onSuccess = { meta ->
                    appendLog("[Success] Clip preview streams loaded: ${meta.formats.size} stream(s).")
                    _uiState.update { cur ->
                        val dur = meta.durationSeconds ?: cur.metadata?.durationSeconds ?: 0L
                        val updatedEnd = if (cur.isClipMode && cur.options.endTime.isBlank() && dur > 0L) {
                            formatClipClock(dur)
                        } else {
                            cur.options.endTime
                        }
                        cur.copy(
                            isLoadingClipPreview = false,
                            metadata = meta,
                            streams = meta.formats,
                            options = cur.options.copy(
                                startTime = if (cur.isClipMode && cur.options.startTime.isBlank()) "00:00" else cur.options.startTime,
                                endTime = updatedEnd,
                            ),
                        )
                    }
                },
                onFailure = { err ->
                    appendLog("[Warning] Clip preview streams unavailable: ${err.message ?: err.javaClass.simpleName}")
                    _uiState.update { it.copy(isLoadingClipPreview = false) }
                },
            )
        }
    }

    fun updateClipRange(startSeconds: Long, endSeconds: Long) {
        val totalDur = _uiState.value.metadata?.durationSeconds ?: 0L
        val safeStart = if (totalDur > 0L) startSeconds.coerceIn(0L, totalDur) else startSeconds.coerceAtLeast(0L)
        val safeEnd = if (totalDur > 0L) endSeconds.coerceIn(safeStart, totalDur) else endSeconds.coerceAtLeast(safeStart)
        _uiState.update { cur ->
            cur.copy(
                isClipMode = true,
                options = cur.options.copy(
                    startTime = formatClipClock(safeStart),
                    endTime = formatClipClock(safeEnd),
                ),
            )
        }
    }

    fun resetClipRange() {
        setClipMode(false)
    }

    fun setClipPreviewQuality(quality: String) {
        _uiState.update { it.copy(selectedClipPreviewQuality = quality.ifBlank { "Auto" }) }
    }

    fun getAvailableClipPreviewQualities(): List<String> {
        val fmts = _uiState.value.metadata?.formats.orEmpty() + _uiState.value.streams
        return availableClipPreviewQualities(fmts)
    }

    fun getBestClipPreviewStreamUrl(qualityOverride: String? = null): String? {
        val fmts = _uiState.value.metadata?.formats.orEmpty() + _uiState.value.streams
        val pref = (qualityOverride ?: _uiState.value.selectedClipPreviewQuality).trim()
        return selectBestClipPreviewStreamUrl(fmts, pref)
    }

    fun getBestClipPreviewStreams(qualityOverride: String? = null): ClipPreviewStreams {
        val fmts = _uiState.value.metadata?.formats.orEmpty() + _uiState.value.streams
        val pref = (qualityOverride ?: _uiState.value.selectedClipPreviewQuality).trim()
        return selectClipPreviewStreams(fmts, pref)
    }

    data class ClipPreviewStreams(
        val videoUrl: String?,
        val audioUrl: String?,
    )

    companion object {
        private fun codecSpeedRank(vcodec: String?): Int {
            val v = vcodec.orEmpty()
            return when {
                v.startsWith("avc", ignoreCase = true) || v.contains("h264", ignoreCase = true) -> 3
                v.startsWith("vp9", ignoreCase = true) || v.startsWith("vp09", ignoreCase = true) -> 2
                v.startsWith("av01", ignoreCase = true) -> 0
                else -> 1
            }
        }

        /**
         * Selects optimal preview video + optional paired audio stream URLs for ExoPlayer MergingMediaSource.
         * Supports Auto (instant progressive muxed playback) and target heights (720p/1080p HLS or DASH + Opus/AAC).
         */
        fun selectClipPreviewStreams(
            formats: List<com.universaldownloader.app.model.StreamFormat>,
            qualityPreference: String = "Auto",
        ): ClipPreviewStreams {
            val playable = formats.filter {
                !it.isImage &&
                    !it.directUrl.isNullOrBlank() &&
                    !it.extension.equals("mhtml", ignoreCase = true) &&
                    !it.vcodec.equals("images", ignoreCase = true)
            }
            if (playable.isEmpty()) return ClipPreviewStreams(null, null)

            val pref = qualityPreference.trim()
            val desiredHeight = pref.removeSuffix("p").removeSuffix("P").toIntOrNull()

            val chosenVideo = if (pref.isEmpty() || pref.startsWith("Auto", ignoreCase = true) || desiredHeight == null || desiredHeight <= 0) {
                playable
                    .filter { it.isVideo && !it.acodec.isNullOrBlank() && !it.acodec.equals("none", ignoreCase = true) && !isM3u8StreamUrl(it.directUrl) }
                    .sortedWith(
                        compareByDescending<com.universaldownloader.app.model.StreamFormat> {
                            val h = it.height ?: 0
                            when {
                                h in 360..720 -> 2
                                h <= 1080 -> 1
                                else -> 0
                            }
                        }.thenBy { kotlin.math.abs((it.height ?: 480) - 480) }
                    )
                    .firstOrNull()
                    ?: playable.firstOrNull { it.isVideo && !it.acodec.isNullOrBlank() && !it.acodec.equals("none", ignoreCase = true) }
                    ?: playable.firstOrNull { it.isVideo }
            } else {
                playable
                    .filter { it.isVideo }
                    .sortedWith(
                        compareByDescending<com.universaldownloader.app.model.StreamFormat> { (it.height ?: 0) <= desiredHeight }
                            .thenBy { kotlin.math.abs((it.height ?: desiredHeight) - desiredHeight) }
                            .thenByDescending {
                                val hasAudio = !it.acodec.isNullOrBlank() && !it.acodec.equals("none", ignoreCase = true)
                                when {
                                    hasAudio && !isM3u8StreamUrl(it.directUrl) -> 3
                                    isM3u8StreamUrl(it.directUrl) -> 2
                                    else -> 1
                                }
                            }
                            .thenByDescending { codecSpeedRank(it.vcodec) }
                    )
                    .firstOrNull()
            }

            if (chosenVideo == null) {
                val fallbackAudio = playable.firstOrNull { !it.acodec.isNullOrBlank() && !it.acodec.equals("none", ignoreCase = true) }
                return ClipPreviewStreams(fallbackAudio?.directUrl, null)
            }

            val videoHasAudio = !chosenVideo.acodec.isNullOrBlank() && !chosenVideo.acodec.equals("none", ignoreCase = true)
            if (videoHasAudio || isM3u8StreamUrl(chosenVideo.directUrl)) {
                return ClipPreviewStreams(chosenVideo.directUrl, null)
            }

            // Video-only DASH stream -> pair with fast Opus or AAC stereo audio track for MergingMediaSource
            val pairedAudio = playable
                .filter { !it.isVideo && !it.acodec.isNullOrBlank() && !it.acodec.equals("none", ignoreCase = true) }
                .sortedWith(
                    compareByDescending<com.universaldownloader.app.model.StreamFormat> { !isM3u8StreamUrl(it.directUrl) }
                        .thenByDescending {
                            val ac = it.acodec.orEmpty()
                            when {
                                ac.equals("opus", ignoreCase = true) -> 3
                                ac.startsWith("mp4a", ignoreCase = true) -> 2
                                else -> 1
                            }
                        }
                        .thenByDescending { (it.tbrKbps ?: 0.0) in 64.0..192.0 }
                )
                .firstOrNull()
                ?: playable.firstOrNull { !it.acodec.isNullOrBlank() && !it.acodec.equals("none", ignoreCase = true) && it.directUrl != chosenVideo.directUrl }

            return ClipPreviewStreams(chosenVideo.directUrl, pairedAudio?.directUrl)
        }
        private fun isM3u8StreamUrl(url: String?): Boolean {
            if (url.isNullOrBlank()) return false
            return url.contains(".m3u8", ignoreCase = true) ||
                url.contains("hls_playlist", ignoreCase = true) ||
                url.contains("manifest.googlevideo.com", ignoreCase = true)
        }

        fun availableClipPreviewQualities(formats: List<com.universaldownloader.app.model.StreamFormat>): List<String> {
            val heights = formats
                .filter {
                    !it.isImage &&
                        it.isVideo &&
                        !it.directUrl.isNullOrBlank() &&
                        !it.extension.equals("mhtml", ignoreCase = true) &&
                        !it.vcodec.equals("images", ignoreCase = true) &&
                        (it.height ?: 0) >= 240
                }
                .mapNotNull { it.height }
                .distinct()
                .sortedDescending()
                .map { "${it}p" }
            return if (heights.isNotEmpty()) {
                listOf("Auto") + heights
            } else {
                listOf("Auto", "1080p", "720p", "480p", "360p")
            }
        }

        fun selectBestClipPreviewStreamUrl(
            formats: List<com.universaldownloader.app.model.StreamFormat>,
            qualityPreference: String = "Auto",
        ): String? {
            val playable = formats.filter {
                !it.isImage &&
                    !it.directUrl.isNullOrBlank() &&
                    !it.extension.equals("mhtml", ignoreCase = true) &&
                    !it.vcodec.equals("images", ignoreCase = true)
            }
            val pref = qualityPreference.trim()
            val desiredHeight = pref.removeSuffix("p").removeSuffix("P").toIntOrNull()

            if (desiredHeight != null && desiredHeight > 0) {
                // Android VideoView plays muxed progressive or HLS m3u8 cleanly with audio intact
                val targetMuxedOrHls = playable
                    .filter {
                        it.isVideo &&
                            ((!it.acodec.isNullOrBlank() && !it.acodec.equals("none", ignoreCase = true)) || isM3u8StreamUrl(it.directUrl))
                    }
                    .sortedWith(
                        compareBy<com.universaldownloader.app.model.StreamFormat> {
                            kotlin.math.abs((it.height ?: desiredHeight) - desiredHeight)
                        }.thenByDescending {
                            if (!isM3u8StreamUrl(it.directUrl) && !it.acodec.isNullOrBlank() && !it.acodec.equals("none", ignoreCase = true)) 2 else 1
                        }
                    )
                    .firstOrNull()
                if (targetMuxedOrHls != null) return targetMuxedOrHls.directUrl

                val targetVideo = playable
                    .filter { it.isVideo }
                    .minByOrNull { kotlin.math.abs((it.height ?: desiredHeight) - desiredHeight) }
                if (targetVideo != null) return targetVideo.directUrl
            }

            val muxed = playable
                .filter { it.isVideo && !it.acodec.isNullOrBlank() && !it.acodec.equals("none", ignoreCase = true) }
                .sortedWith(
                    compareByDescending<com.universaldownloader.app.model.StreamFormat> {
                        if (!isM3u8StreamUrl(it.directUrl)) 2 else 1
                    }.thenByDescending {
                        val h = it.height ?: 0
                        when {
                            h in 360..720 -> 2
                            h <= 1080 -> 1
                            else -> 0
                        }
                    }.thenBy { kotlin.math.abs((it.height ?: 480) - 480) }
                )
                .firstOrNull()
            return (muxed ?: playable.firstOrNull { it.isVideo } ?: playable.firstOrNull())?.directUrl
        }

        fun formatClipClock(totalSeconds: Long): String {
            val clamped = totalSeconds.coerceAtLeast(0L)
            val h = clamped / 3600L
            val m = (clamped % 3600L) / 60L
            val s = clamped % 60L
            return if (h > 0L) {
                String.format(java.util.Locale.US, "%02d:%02d:%02d", h, m, s)
            } else {
                String.format(java.util.Locale.US, "%02d:%02d", m, s)
            }
        }

        fun parseClipClockSeconds(raw: String?): Long? {
            val clean = raw?.trim().orEmpty()
            if (clean.isEmpty()) return null
            val parts = clean.split(':')
            return try {
                when (parts.size) {
                    1 -> clean.toDouble().toLong().coerceAtLeast(0L)
                    2 -> (parts[0].toLong() * 60L + parts[1].toDouble().toLong()).coerceAtLeast(0L)
                    3 -> (parts[0].toLong() * 3600L + parts[1].toLong() * 60L + parts[2].toDouble().toLong()).coerceAtLeast(0L)
                    else -> null
                }
            } catch (_: NumberFormatException) {
                null
            }
        }
    }

    fun updatePlaylistItems(value: String) {
        _uiState.update { it.copy(options = it.options.copy(playlistItems = value)) }
    }

    fun updateSponsorBlock(enabled: Boolean) {
        updateAndPersistOptions { it.copy(sponsorBlockEnabled = enabled) }
    }

    fun updateOrganizeMode(mode: OrganizeMode) {
        updateAndPersistOptions { it.copy(organizeMode = mode) }
    }

    fun updateCleanFilenames(enabled: Boolean) {
        updateAndPersistOptions { it.copy(cleanFilenames = enabled) }
    }

    fun updateRecordDuration(value: String) {
        _uiState.update { it.copy(options = it.options.copy(recordDuration = value)) }
    }

    fun updateLiveFromStart(enabled: Boolean) {
        updateAndPersistOptions { it.copy(liveFromStart = enabled) }
    }

    fun updatePauseOnBattery(enabled: Boolean) {
        updateAndPersistOptions { it.copy(pauseOnBattery = enabled) }
    }

    fun updateOnlyWifi(enabled: Boolean) {
        updateAndPersistOptions { it.copy(onlyWifi = enabled) }
    }

    fun sniffPage() {
        val rawUrl = _uiState.value.urlInput.trim()
        if (rawUrl.isEmpty() || _uiState.value.isSniffingPage) return
        _uiState.update {
            it.copy(
                isSniffingPage = true,
                globalStatus = "Sniffing embedded media streams on page...",
            )
        }
        appendLog("[Info] Page media scan started.")
        viewModelScope.launch {
            repo.sniffPageMedia(rawUrl).onSuccess { items ->
                appendLog("[Success] Page media scan found ${items.size} embedded stream(s).")
                _uiState.update {
                    it.copy(
                        isSniffingPage = false,
                        sniffedMedia = items,
                        globalStatus = if (items.isNotEmpty()) "Discovered ${items.size} embedded media stream(s)" else "No embedded streams found on page",
                    )
                }
            }.onFailure { err ->
                appendLog("[Error] Media sniff failed: ${err.message}")
                _uiState.update {
                    it.copy(
                        isSniffingPage = false,
                        globalStatus = "Media sniff failed: ${err.message ?: "unknown error"}",
                    )
                }
            }
        }
    }

    fun selectSniffedMedia(item: SniffedMediaItem) {
        _uiState.update { it.copy(sniffedMedia = emptyList()) }
        onUrlChanged(item.url, immediate = true)
    }

    fun dismissSniffedMedia() {
        _uiState.update { it.copy(sniffedMedia = emptyList()) }
    }

    fun convertLocalUri(uri: android.net.Uri, targetFormat: String, remuxOnly: Boolean = false) {
        if (_uiState.value.isConvertingLocal) return
        val displayName = uri.lastPathSegment?.substringAfterLast('/') ?: "local_media"
        _uiState.update {
            it.copy(
                isConvertingLocal = true,
                globalStatus = "Converting $displayName → ${targetFormat.uppercase(Locale.US)}...",
            )
        }
        viewModelScope.launch {
            repo.convertLocalMedia(uri, displayName, targetFormat, remuxOnly).onSuccess { outFile ->
                appendLog("[Success] Converted media saved: ${outFile.absolutePath}")
                _uiState.update {
                    it.copy(
                        isConvertingLocal = false,
                        globalStatus = "Saved converted file: ${outFile.name}",
                    )
                }
            }.onFailure { err ->
                appendLog("[Error] Local conversion failed: ${err.message}")
                _uiState.update {
                    it.copy(
                        isConvertingLocal = false,
                        globalStatus = "Conversion failed: ${err.message ?: "unknown error"}",
                    )
                }
            }
        }
    }

    fun startDownload(explicitFormatId: String? = null, isAutoRetry: Boolean = false) {
        if (!isAutoRetry) {
            autoUpdateAttemptedForDownload = false
        }
        val state = _uiState.value
        val matchedImage = explicitFormatId?.let { id ->
            state.streams.firstOrNull { it.formatId == id && it.isImage && !it.directUrl.isNullOrBlank() }
        }
        if (matchedImage != null) {
            downloadDirectStreamImage(matchedImage)
            return
        }

        val cleaned = repo.normalizeUrl(state.urlInput)
        if (cleaned.isBlank() || state.isDownloading || state.engineStatus != EngineStatus.READY) return

        val baseOptions = state.options.copy(explicitFormatId = explicitFormatId)
        val (effectiveOptions, appliedRuleNames) = if (explicitFormatId == null) {
            smartRulesStore.applyRules(
                rules = state.smartRules,
                platform = state.metadata?.platform ?: repo.detectPlatformLabel(cleaned),
                title = state.metadata?.title ?: cleaned,
                durationSec = state.metadata?.durationSeconds,
                baseOptions = baseOptions,
            )
        } else {
            baseOptions to emptyList()
        }
        if (appliedRuleNames.isNotEmpty()) {
            appendLog("[Rules] Applied Smart Auto-Rules: ${appliedRuleNames.joinToString(", ")}")
        }
        val processId = "dl_${UUID.randomUUID()}"
        activeProcessId = processId

        val displayTitle = state.metadata?.title ?: cleaned
        DownloadForegroundService.start(app, "Starting: $displayTitle")

        _uiState.update {
            it.copy(
                selectedTab = 0,
                isDownloading = true,
                isIndeterminateProgress = true,
                downloadProgress = 0f,
                downloadStatusText = if (isAutoRetry) "Retrying download with updated extractor..." else "Preparing download engine & options...",
                downloadEtaText = "ETA: --:--",
                globalStatus = "Starting download...",
            )
        }
        appendLog("[Info] Download started.")

        downloadJob = viewModelScope.launch {
            var lastNotifMs = 0L

            val result = repo.download(
                rawUrl = cleaned,
                options = effectiveOptions,
                processId = processId,
                onProgress = { percent, etaSeconds, line ->
                    val isPostProcessing = line.contains("[Merger]", ignoreCase = true) ||
                        line.contains("[ExtractAudio]", ignoreCase = true) ||
                        line.contains("[Metadata]", ignoreCase = true) ||
                        line.contains("[EmbedThumbnail]", ignoreCase = true)

                    val etaFormatted = if (etaSeconds > 0) {
                        String.format(Locale.US, "ETA: %d:%02d", etaSeconds / 60, etaSeconds % 60)
                    } else {
                        "ETA: --:--"
                    }

                    val isConverting = isPostProcessing || line.contains("[Fixup", ignoreCase = true) || (line.contains("Destination:", ignoreCase = true) && percent >= 100f)
                    val isExtracting = line.contains("Extracting URL", ignoreCase = true) || line.contains("[info] Extracting", ignoreCase = true) || line.contains("Downloading webpage", ignoreCase = true)

                    val statusLabel = when {
                        isConverting -> "Converting & remuxing with FFmpeg..."
                        percent > 0f -> String.format(Locale.US, "Downloading stream... %.1f%%", percent)
                        isExtracting -> "Extracting stream formats & media..."
                        else -> "Checking target & resolving stream..."
                    }

                    _uiState.update {
                        it.copy(
                            isIndeterminateProgress = isPostProcessing || percent <= 0f,
                            downloadProgress = percent,
                            downloadStatusText = statusLabel,
                            downloadEtaText = etaFormatted,
                            globalStatus = statusLabel,
                        )
                    }

                    val now = System.currentTimeMillis()
                    if (now - lastNotifMs >= 500L || percent >= 100f) {
                        lastNotifMs = now
                        DownloadForegroundService.updateProgress(
                            context = app,
                            title = "$statusLabel — $displayTitle",
                            progress = percent.toInt(),
                            indeterminate = isPostProcessing || percent <= 0f,
                        )
                    }
                },
                onLog = { logLine ->
                    appendLog(logLine)
                },
            )

            activeProcessId = null

            result.fold(
                onSuccess = { savedFile ->
                    appendLog("[Success] Download completed${savedFile?.let { ": ${it.name}" } ?: ""}.")
                    val finalTitle = _uiState.value.metadata?.title ?: savedFile?.nameWithoutExtension ?: cleaned
                    val platform = _uiState.value.metadata?.platform ?: repo.detectPlatformLabel(cleaned)
                    viewModelScope.launch(Dispatchers.IO) {
                        val installId = prefsStore.getOrCreateInstallId()
                        repo.reportDownloadOutcome(installId, platform, succeeded = true, prefsStore = prefsStore)
                    }
                    if (savedFile != null) {
                        withContext(Dispatchers.IO) {
                            historyStore.record(cleaned, finalTitle, platform, savedFile.absolutePath)
                        }
                        loadHistory()
                    }
                    DownloadForegroundService.stop(app, "Downloaded: $finalTitle")
                    _uiState.update {
                        it.copy(
                            isDownloading = false,
                            isIndeterminateProgress = false,
                            downloadProgress = 100f,
                            downloadStatusText = "Download finished!",
                            downloadEtaText = "Saved to Downloads/UniversalDownloader",
                            globalStatus = "Downloaded: $finalTitle",
                        )
                    }
                },
                onFailure = { err ->
                    val errMsg = err.message ?: "Download failed"
                    val isExtractorOutdated = errMsg.contains("Unable to extract", ignoreCase = true)
                        || errMsg.contains("yt-dlp-U", ignoreCase = true)
                        || errMsg.contains("older than", ignoreCase = true)
                        || errMsg.contains("impersonat", ignoreCase = true)

                    if (isExtractorOutdated && !autoUpdateAttemptedForDownload) {
                        autoUpdateAttemptedForDownload = true
                        appendLog("[Auto-Update] Platform extractor issue detected. Updating yt-dlp engine to latest release...")
                        _uiState.update {
                            it.copy(
                                downloadStatusText = "Updating yt-dlp engine & retrying...",
                                globalStatus = "Updating engine...",
                            )
                        }
                        viewModelScope.launch {
                            val updateRes = repo.updateEngine()
                            if (updateRes.isSuccess) {
                                appendLog("[Auto-Update] ${updateRes.getOrNull()} Retrying download...")
                                val newVer = repo.getEngineVersion()
                                val newVerSuffix = if (!newVer.isNullOrBlank()) " v$newVer" else ""
                                _uiState.update {
                                    it.copy(engineStatusMessage = "Engine ready (yt-dlp$newVerSuffix + FFmpeg)")
                                }
                                startDownload(explicitFormatId, isAutoRetry = true)
                            } else {
                                appendLog("[Auto-Update] Engine update attempt failed: ${updateRes.exceptionOrNull()?.message}")
                                DownloadForegroundService.stop(app, "Download failed")
                                _uiState.update {
                                    it.copy(
                                        isDownloading = false,
                                        isIndeterminateProgress = false,
                                        downloadStatusText = "Failed: $errMsg",
                                        globalStatus = "Download failed",
                                    )
                                }
                            }
                        }
                        return@launch
                    }

                    appendLog("[Error] $errMsg")
                    viewModelScope.launch(Dispatchers.IO) {
                        val installId = prefsStore.getOrCreateInstallId()
                        repo.reportDownloadOutcome(installId, repo.detectPlatformLabel(cleaned), succeeded = false, prefsStore = prefsStore)
                    }
                    DownloadForegroundService.stop(app, "Download failed")
                    _uiState.update {
                        it.copy(
                            isDownloading = false,
                            isIndeterminateProgress = false,
                            downloadStatusText = "Failed: $errMsg",
                            globalStatus = "Download failed",
                        )
                    }
                },
            )
        }
    }

    fun cancelDownload() {
        activeProcessId?.let { repo.cancelDownload(it) }
        downloadJob?.cancel()
        activeProcessId = null
        DownloadForegroundService.stop(app)
        appendLog("[Warning] Download canceled by user.")
        _uiState.update {
            it.copy(
                isDownloading = false,
                isQueueRunning = false,
                isIndeterminateProgress = false,
                downloadStatusText = "Download canceled.",
                globalStatus = "Download canceled",
            )
        }
    }

    private fun downloadDirectStreamImage(format: StreamFormat) {
        val imageUrl = format.directUrl ?: return
        val sourceUrl = _uiState.value.urlInput.trim()
        if (_uiState.value.isDownloadingProfilePic) return

        viewModelScope.launch {
            _uiState.update {
                it.copy(
                    selectedTab = 0,
                    isDownloadingProfilePic = true,
                    globalStatus = "Downloading ${format.resolutionFormatted} image...",
                )
            }
            val isCover = format.formatNote?.contains("Cover", ignoreCase = true) == true ||
                format.formatNote?.contains("Banner", ignoreCase = true) == true
            val result = repo.downloadDirectImage(
                imageUrl = imageUrl,
                sourceProfileUrl = sourceUrl,
                cookiesFilePath = _uiState.value.options.cookiesFilePath,
                enhanceHd = format.formatId.startsWith("img_hd_", ignoreCase = true),
                isCover = isCover,
                onLog = { line -> appendLog(line) },
            )
            result.fold(
                onSuccess = { savedFile ->
                    appendLog("[Success] Saved image: ${savedFile.name}")
                    withContext(Dispatchers.IO) {
                        historyStore.record(
                            url = sourceUrl,
                            title = "${format.formatNote ?: "Profile Picture"} (${format.resolutionFormatted})",
                            platform = repo.detectPlatformLabel(sourceUrl),
                            filePath = savedFile.absolutePath,
                        )
                    }
                    loadHistory()
                    _uiState.update {
                        it.copy(
                            isDownloadingProfilePic = false,
                            globalStatus = "Saved image: ${savedFile.name}",
                        )
                    }
                },
                onFailure = { err ->
                    val msg = err.message ?: "Image download failed"
                    appendLog("[Error] $msg")
                    _uiState.update {
                        it.copy(
                            isDownloadingProfilePic = false,
                            globalStatus = "Image failed: $msg",
                        )
                    }
                },
            )
        }
    }

    fun downloadProfilePicture() {
        val rawInput = _uiState.value.urlInput.trim()
        if (rawInput.isBlank() || _uiState.value.isDownloadingProfilePic) return

        viewModelScope.launch {
            _uiState.update {
                it.copy(
                    isDownloadingProfilePic = true,
                    globalStatus = "Resolving & downloading profile picture...",
                )
            }

            val result = repo.downloadProfilePicture(
                profileInput = rawInput,
                cookiesFilePath = _uiState.value.options.cookiesFilePath,
                onLog = { line -> appendLog(line) },
            )

            result.fold(
                onSuccess = { savedFile ->
                    appendLog("[Success] Profile picture saved: ${savedFile.name}")
                    val platform = repo.detectPlatformLabel(rawInput)
                    withContext(Dispatchers.IO) {
                        historyStore.record(
                            url = rawInput,
                            title = "Profile Picture: ${savedFile.name}",
                            platform = platform,
                            filePath = savedFile.absolutePath,
                        )
                    }
                    loadHistory()
                    _uiState.update {
                        it.copy(
                            isDownloadingProfilePic = false,
                            globalStatus = "Saved profile picture: ${savedFile.name}",
                        )
                    }
                },
                onFailure = { err ->
                    val msg = err.message ?: "Profile picture download failed"
                    appendLog("[Error] $msg")
                    _uiState.update {
                        it.copy(
                            isDownloadingProfilePic = false,
                            globalStatus = "Profile pic failed: $msg",
                        )
                    }
                },
            )
        }
    }

    fun downloadCoverImage() {
        val rawInput = _uiState.value.urlInput.trim()
        if (rawInput.isBlank() || _uiState.value.isDownloadingCoverImage) return

        viewModelScope.launch {
            _uiState.update {
                it.copy(
                    isDownloadingCoverImage = true,
                    globalStatus = "Resolving & downloading cover image...",
                )
            }

            val result = repo.downloadCoverImage(
                profileInput = rawInput,
                cookiesFilePath = _uiState.value.options.cookiesFilePath,
                onLog = { line -> appendLog(line) },
            )

            result.fold(
                onSuccess = { savedFile ->
                    appendLog("[Success] Cover image saved: ${savedFile.name}")
                    val platform = repo.detectPlatformLabel(rawInput)
                    withContext(Dispatchers.IO) {
                        historyStore.record(
                            url = rawInput,
                            title = "Cover Image: ${savedFile.name}",
                            platform = platform,
                            filePath = savedFile.absolutePath,
                        )
                    }
                    loadHistory()
                    _uiState.update {
                        it.copy(
                            isDownloadingCoverImage = false,
                            globalStatus = "Saved cover image: ${savedFile.name}",
                        )
                    }
                },
                onFailure = { err ->
                    val msg = err.message ?: "Cover image download failed"
                    appendLog("[Error] $msg")
                    _uiState.update {
                        it.copy(
                            isDownloadingCoverImage = false,
                            globalStatus = "Cover image failed: $msg",
                        )
                    }
                },
            )
        }
    }

    fun openLanReceiveDialog() {
        _uiState.update {
            it.copy(
                isLanReceiveDialogOpen = true,
                lanReceiveProgress = 0f,
                lanReceiveStatusMessage = null,
            )
        }
    }

    fun dismissLanReceiveDialog() {
        if (_uiState.value.isReceivingFromPc) return
        _uiState.update {
            it.copy(
                isLanReceiveDialogOpen = false,
                lanReceiveStatusMessage = null,
            )
        }
    }

    fun openSmartRulesDialog() {
        _uiState.update { it.copy(isSmartRulesDialogOpen = true) }
    }

    fun dismissSmartRulesDialog() {
        _uiState.update { it.copy(isSmartRulesDialogOpen = false) }
    }

    fun toggleSmartRule(ruleId: String) {
        val updated = _uiState.value.smartRules.map { r ->
            if (r.id == ruleId) r.copy(enabled = !r.enabled) else r
        }
        smartRulesStore.saveRules(updated)
        _uiState.update { it.copy(smartRules = updated) }
    }

    fun deleteSmartRule(ruleId: String) {
        val updated = _uiState.value.smartRules.filterNot { it.id == ruleId }
        smartRulesStore.saveRules(updated)
        _uiState.update { it.copy(smartRules = updated) }
    }

    fun addSmartRule(
        name: String,
        platformsCsv: String,
        keywordsCsv: String,
        audioOnly: Boolean,
        qualityValue: String?,
        audioFormatValue: String?,
    ) {
        val trimmedName = name.trim()
        if (trimmedName.isBlank()) return
        prefsStore.recordFeatureUsed("auto_rules")
        val plats = platformsCsv.split(',').map { it.trim() }.filter { it.isNotBlank() }
        val kws = keywordsCsv.split(',').map { it.trim() }.filter { it.isNotBlank() }
        val rule = SmartRoutingRule(
            name = trimmedName,
            enabled = true,
            platforms = plats,
            keywords = kws,
            audioOnly = audioOnly,
            qualityValue = qualityValue?.takeIf { it.isNotBlank() },
            audioFormatValue = audioFormatValue?.takeIf { it.isNotBlank() },
        )
        val updated = _uiState.value.smartRules + rule
        smartRulesStore.saveRules(updated)
        _uiState.update { it.copy(smartRules = updated) }
    }

    fun resetSmartRulesDefaults() {
        val defaults = smartRulesStore.getDefaultRules()
        smartRulesStore.saveRules(defaults)
        _uiState.update { it.copy(smartRules = defaults) }
    }

    fun openPlaylistPicker() {
        val rawUrl = _uiState.value.urlInput.trim()
        if (rawUrl.isBlank()) {
            _uiState.update { it.copy(globalStatus = "Enter a playlist or channel URL first.") }
            return
        }
        _uiState.update {
            it.copy(
                isPlaylistPickerOpen = true,
                isLoadingPlaylistEntries = true,
                playlistPickerTitle = "",
                playlistEntries = emptyList(),
                playlistPickerError = null,
            )
        }
        viewModelScope.launch {
            appendLog("[Info] Playlist inspection started.")
            val result = repo.fetchPlaylistEntries(rawUrl, _uiState.value.options.cookiesFilePath, ::appendLog)
            result.fold(
                onSuccess = { (title, entries) ->
                    appendLog("[Success] Playlist inspection found ${entries.size} item(s).")
                    _uiState.update {
                        it.copy(
                            isLoadingPlaylistEntries = false,
                            playlistPickerTitle = title,
                            playlistEntries = entries,
                        )
                    }
                },
                onFailure = { err ->
                    appendLog("[Error] Playlist inspection failed: ${err.message ?: err.javaClass.simpleName}")
                    _uiState.update {
                        it.copy(
                            isLoadingPlaylistEntries = false,
                            playlistPickerError = err.message ?: "Failed to load playlist entries.",
                        )
                    }
                },
            )
        }
    }

    fun dismissPlaylistPicker() {
        _uiState.update { it.copy(isPlaylistPickerOpen = false, playlistPickerError = null) }
    }

    fun togglePlaylistEntrySelection(index: Int) {
        _uiState.update { st ->
            st.copy(
                playlistEntries = st.playlistEntries.map { e ->
                    if (e.index == index) e.copy(isSelected = !e.isSelected) else e
                }
            )
        }
    }

    fun setAllPlaylistEntriesSelected(selected: Boolean) {
        _uiState.update { st ->
            st.copy(playlistEntries = st.playlistEntries.map { it.copy(isSelected = selected) })
        }
    }

    fun queueSelectedPlaylistEntries() {
        val st = _uiState.value
        val selected = st.playlistEntries.filter { it.isSelected }
        if (selected.isEmpty()) return
        prefsStore.recordFeatureUsed("playlist_picker")
        val newItems = selected.map { entry ->
            QueueItem(
                id = UUID.randomUUID().toString(),
                url = entry.url,
                title = entry.title,
                options = st.options,
                status = QueueItemStatus.QUEUED,
                detail = "Queued from playlist (#${entry.index})",
            )
        }
        _uiState.update {
            it.copy(
                queue = it.queue + newItems,
                isPlaylistPickerOpen = false,
                selectedTab = 1,
                globalStatus = "Queued ${newItems.size} selected playlist video(s).",
            )
        }
        appendLog("[Playlist] Queued ${newItems.size} selected video(s) from '${st.playlistPickerTitle}'.")
    }

    fun openShrinkTrimDialog() {
        _uiState.update { it.copy(isShrinkTrimDialogOpen = true, mediaToolStatusMessage = null) }
    }

    fun dismissShrinkTrimDialog() {
        if (_uiState.value.isRunningMediaTool) return
        _uiState.update { it.copy(isShrinkTrimDialogOpen = false, mediaToolStatusMessage = null) }
    }

    fun shrinkLocalVideo(uri: android.net.Uri, displayName: String, targetMb: Double) {
        if (_uiState.value.isRunningMediaTool) return
        prefsStore.recordFeatureUsed("shrink_studio")
        viewModelScope.launch {
            _uiState.update {
                it.copy(
                    isRunningMediaTool = true,
                    mediaToolStatusMessage = "Compressing to < ${targetMb.toInt()} MB...",
                )
            }
            val result = repo.shrinkLocalVideo(uri, displayName, targetMb) { appendLog(it) }
            result.fold(
                onSuccess = { savedFile ->
                    withContext(Dispatchers.IO) {
                        historyStore.record(
                            url = "local://shrink/${savedFile.name}",
                            title = "Shrunk (${targetMb.toInt()} MB): ${savedFile.name}",
                            platform = "SHRINK STUDIO",
                            filePath = savedFile.absolutePath,
                        )
                    }
                    loadHistory()
                    _uiState.update {
                        it.copy(
                            isRunningMediaTool = false,
                            mediaToolStatusMessage = "Saved: ${savedFile.name} (${String.format(java.util.Locale.US, "%.1f MB", savedFile.length() / (1024.0 * 1024.0))})",
                            globalStatus = "Shrunk video saved: ${savedFile.name}",
                        )
                    }
                },
                onFailure = { err ->
                    val msg = err.message ?: "Video shrink failed"
                    appendLog("[Error] $msg")
                    _uiState.update { it.copy(isRunningMediaTool = false, mediaToolStatusMessage = msg) }
                },
            )
        }
    }

    fun trimLocalMedia(uri: android.net.Uri, displayName: String, startTime: String, endTime: String, lossless: Boolean) {
        if (_uiState.value.isRunningMediaTool) return
        prefsStore.recordFeatureUsed("shrink_studio")
        viewModelScope.launch {
            _uiState.update {
                it.copy(
                    isRunningMediaTool = true,
                    mediaToolStatusMessage = if (lossless) "Trimming clip (lossless)..." else "Trimming clip (re-encoding)...",
                )
            }
            val result = repo.trimLocalMedia(uri, displayName, startTime, endTime, lossless) { appendLog(it) }
            result.fold(
                onSuccess = { savedFile ->
                    withContext(Dispatchers.IO) {
                        historyStore.record(
                            url = "local://trim/${savedFile.name}",
                            title = "Trimmed Clip: ${savedFile.name}",
                            platform = "CLIP TRIMMER",
                            filePath = savedFile.absolutePath,
                        )
                    }
                    loadHistory()
                    _uiState.update {
                        it.copy(
                            isRunningMediaTool = false,
                            mediaToolStatusMessage = "Saved: ${savedFile.name}",
                            globalStatus = "Trimmed clip saved: ${savedFile.name}",
                        )
                    }
                },
                onFailure = { err ->
                    val msg = err.message ?: "Clip trim failed"
                    appendLog("[Error] $msg")
                    _uiState.update { it.copy(isRunningMediaTool = false, mediaToolStatusMessage = msg) }
                },
            )
        }
    }

    fun openKaraokeDialog() {
        _uiState.update { it.copy(isKaraokeDialogOpen = true, mediaToolStatusMessage = null) }
    }

    fun dismissKaraokeDialog() {
        if (_uiState.value.isRunningMediaTool) return
        _uiState.update { it.copy(isKaraokeDialogOpen = false, mediaToolStatusMessage = null) }
    }

    fun separateKaraokeStems(uri: android.net.Uri, displayName: String, mode: String) {
        if (_uiState.value.isRunningMediaTool) return
        prefsStore.recordFeatureUsed("karaoke")
        viewModelScope.launch {
            _uiState.update {
                it.copy(
                    isRunningMediaTool = true,
                    mediaToolStatusMessage = "Separating stems ($mode)...",
                )
            }
            val result = repo.separateStemsLocalFile(uri, displayName, mode) { appendLog(it) }
            result.fold(
                onSuccess = { stemsMap ->
                    withContext(Dispatchers.IO) {
                        stemsMap.forEach { (stemKey, file) ->
                            historyStore.record(
                                url = "local://stems/$stemKey/${file.name}",
                                title = "Stem (${stemKey.uppercase()}): ${file.name}",
                                platform = "KARAOKE STUDIO",
                                filePath = file.absolutePath,
                            )
                        }
                    }
                    loadHistory()
                    val names = stemsMap.values.joinToString(", ") { it.name }
                    _uiState.update {
                        it.copy(
                            isRunningMediaTool = false,
                            mediaToolStatusMessage = "Saved ${stemsMap.size} stem(s): $names",
                            globalStatus = "Saved ${stemsMap.size} stem track(s)",
                        )
                    }
                },
                onFailure = { err ->
                    val msg = err.message ?: "Stem separation failed"
                    appendLog("[Error] $msg")
                    _uiState.update { it.copy(isRunningMediaTool = false, mediaToolStatusMessage = msg) }
                },
            )
        }
    }

    fun receiveFromPcLan(rawUrl: String) {
        if (rawUrl.isBlank() || _uiState.value.isReceivingFromPc) return
        prefsStore.recordFeatureUsed("wifi_qr")
        viewModelScope.launch {
            _uiState.update {
                it.copy(
                    isReceivingFromPc = true,
                    lanReceiveProgress = 0f,
                    lanReceiveStatusMessage = "Connecting to PC...",
                )
            }
            val result = repo.receiveFromPcLan(
                rawUrl = rawUrl,
                onProgress = { pct ->
                    _uiState.update { it.copy(lanReceiveProgress = pct) }
                },
                onLog = { line -> appendLog(line) },
            )
            result.fold(
                onSuccess = { savedFile ->
                    withContext(Dispatchers.IO) {
                        historyStore.record(
                            url = rawUrl.trim(),
                            title = savedFile.name,
                            platform = "WI-FI TRANSFER",
                            filePath = savedFile.absolutePath,
                        )
                    }
                    loadHistory()
                    _uiState.update {
                        it.copy(
                            isReceivingFromPc = false,
                            lanReceiveProgress = 100f,
                            lanReceiveStatusMessage = "Saved: ${savedFile.name}",
                            globalStatus = "Received from PC: ${savedFile.name}",
                        )
                    }
                },
                onFailure = { err ->
                    val msg = err.message ?: "Wi-Fi transfer failed"
                    appendLog("[Error] $msg")
                    _uiState.update {
                        it.copy(
                            isReceivingFromPc = false,
                            lanReceiveStatusMessage = msg,
                        )
                    }
                },
            )
        }
    }

    fun addToQueue() {
        val state = _uiState.value
        val cleaned = repo.normalizeUrl(state.urlInput)
        if (cleaned.isBlank()) return
        val item = QueueItem(
            id = UUID.randomUUID().toString().take(8),
            url = cleaned,
            title = state.metadata?.title ?: cleaned,
            options = state.options.copy(explicitFormatId = null),
        )
        _uiState.update {
            it.copy(
                queue = it.queue + item,
                globalStatus = "Added to download queue (${it.queue.size + 1} items)",
            )
        }
        appendLog("Added to queue: ${item.title}")
    }

    /**
     * Parses newline-separated URLs, normalizes and validates each link, skips duplicates
     * already present in the queue, and appends new [QueueItem] entries in a single state update.
     */
    fun addBatchToQueue(rawUrls: String): Int {
        if (rawUrls.isBlank()) return 0

        val currentQueue = _uiState.value.queue
        val seenUrls = currentQueue.map { it.url }.toHashSet()
        val newItems = mutableListOf<QueueItem>()

        for (rawLine in rawUrls.lineSequence()) {
            val cleaned = repo.normalizeUrl(rawLine)
            if (cleaned.isBlank() || !repo.isValidUrl(cleaned)) continue
            if (!seenUrls.add(cleaned)) continue

            newItems.add(
                QueueItem(
                    id = UUID.randomUUID().toString().take(8),
                    url = cleaned,
                    title = cleaned,
                    options = _uiState.value.options.copy(explicitFormatId = null),
                ),
            )
        }

        if (newItems.isEmpty()) return 0

        _uiState.update { state ->
            val updated = state.queue + newItems
            state.copy(
                queue = updated,
                globalStatus = "Added ${newItems.size} URL(s) to queue (${updated.size} total)",
            )
        }
        appendLog("[Queue] Batch added ${newItems.size} URL(s) to queue.")
        return newItems.size
    }

    fun removeQueueItem(id: String) {
        _uiState.update { state ->
            state.copy(queue = state.queue.filterNot { it.id == id && it.status != QueueItemStatus.DOWNLOADING })
        }
    }

    fun moveQueueItemUp(id: String) {
        _uiState.update { state ->
            val idx = state.queue.indexOfFirst { it.id == id }
            if (idx > 0) {
                val newQueue = state.queue.toMutableList()
                val item = newQueue.removeAt(idx)
                newQueue.add(idx - 1, item)
                state.copy(queue = newQueue)
            } else state
        }
    }

    fun moveQueueItemDown(id: String) {
        _uiState.update { state ->
            val idx = state.queue.indexOfFirst { it.id == id }
            if (idx >= 0 && idx < state.queue.size - 1) {
                val newQueue = state.queue.toMutableList()
                val item = newQueue.removeAt(idx)
                newQueue.add(idx + 1, item)
                state.copy(queue = newQueue)
            } else state
        }
    }

    fun clearCompletedQueue() {
        _uiState.update { state ->
            state.copy(queue = state.queue.filter { it.status == QueueItemStatus.QUEUED || it.status == QueueItemStatus.DOWNLOADING })
        }
    }

    fun runQueue() {
        val state = _uiState.value
        if (state.isQueueRunning || state.isDownloading || state.engineStatus != EngineStatus.READY) return
        val pendingIds = state.queue
            .filter { it.status == QueueItemStatus.QUEUED || it.status == QueueItemStatus.FAILED || it.status == QueueItemStatus.CANCELED }
            .map { it.id }
        if (pendingIds.isEmpty()) return

        _uiState.update { it.copy(isQueueRunning = true, globalStatus = "Running queue (${pendingIds.size} items)...") }
        DownloadForegroundService.start(app, "Running download queue (${pendingIds.size} items)...")
        appendLog("[Info] Download queue started with ${pendingIds.size} item(s).")

        downloadJob = viewModelScope.launch {
            for ((index, itemId) in pendingIds.withIndex()) {
                val item = _uiState.value.queue.firstOrNull { it.id == itemId } ?: continue
                val procId = "q_${item.id}"
                activeProcessId = procId
                appendLog("[Info] Queue item ${index + 1}/${pendingIds.size} started.")

                updateQueueItem(itemId) {
                    it.copy(status = QueueItemStatus.DOWNLOADING, progress = 0f, detail = "Starting...")
                }

                val res = repo.download(
                    rawUrl = item.url,
                    options = item.options,
                    processId = procId,
                    onProgress = { pct, eta, _ ->
                        updateQueueItem(itemId) {
                            it.copy(
                                progress = pct,
                                detail = if (eta > 0) String.format(Locale.US, "%.1f%% • ETA %d:%02d", pct, eta / 60, eta % 60)
                                else String.format(Locale.US, "%.1f%%", pct),
                            )
                        }
                        DownloadForegroundService.updateProgress(
                            app,
                            "${item.title} (${pct.toInt()}%)",
                            pct.toInt(),
                            pct <= 0f,
                        )
                    },
                    onLog = { appendLog(it) },
                )

                res.fold(
                    onSuccess = { savedFile ->
                        appendLog("[Success] Queue item ${index + 1}/${pendingIds.size} completed.")
                        viewModelScope.launch(Dispatchers.IO) {
                            val installId = prefsStore.getOrCreateInstallId()
                            repo.reportDownloadOutcome(installId, item.url, succeeded = true, prefsStore = prefsStore)
                        }
                        if (savedFile != null) {
                            withContext(Dispatchers.IO) {
                                historyStore.record(item.url, item.title, repo.detectPlatformLabel(item.url), savedFile.absolutePath)
                            }
                            loadHistory()
                        }
                        updateQueueItem(itemId) {
                            it.copy(status = QueueItemStatus.COMPLETED, progress = 100f, detail = "Completed")
                        }
                    },
                    onFailure = { err ->
                        appendLog("[Error] Queue item ${index + 1}/${pendingIds.size} failed: ${err.message ?: err.javaClass.simpleName}")
                        viewModelScope.launch(Dispatchers.IO) {
                            val installId = prefsStore.getOrCreateInstallId()
                            repo.reportDownloadOutcome(installId, item.url, succeeded = false, prefsStore = prefsStore)
                        }
                        updateQueueItem(itemId) {
                            it.copy(status = QueueItemStatus.FAILED, detail = err.message ?: "Failed")
                        }
                    },
                )
            }

            activeProcessId = null
            DownloadForegroundService.stop(app, "Download queue finished")
            _uiState.update { it.copy(isQueueRunning = false, globalStatus = "Download queue finished.") }
            appendLog("[Success] Download queue finished.")
        }
    }

    private fun updateQueueItem(id: String, transform: (QueueItem) -> QueueItem) {
        _uiState.update { state ->
            state.copy(queue = state.queue.map { if (it.id == id) transform(it) else it })
        }
    }

    fun onLogFilterChanged(filter: String) {
        _uiState.update { it.copy(logFilter = filter) }
    }

    fun clearLogs() {
        _uiState.update { it.copy(logs = emptyList()) }
    }

    fun onHistorySearchChanged(query: String) {
        _uiState.update { it.copy(historySearch = query) }
        loadHistory(query)
    }

    fun loadHistory(search: String? = _uiState.value.historySearch) {
        viewModelScope.launch {
            _uiState.update { it.copy(isLoadingHistory = true) }
            try {
                val records = withContext(Dispatchers.IO) {
                    historyStore.query(search)
                }
                _uiState.update {
                    it.copy(
                        history = records,
                        isLoadingHistory = false,
                    )
                }
                appendLog("[Info] Loaded ${records.size} history record(s).")
            } catch (err: Exception) {
                _uiState.update { it.copy(isLoadingHistory = false) }
                appendLog("[Error] Loading download history failed: ${err.message ?: err.javaClass.simpleName}")
            }
        }
    }

    fun clearHistory() {
        viewModelScope.launch {
            _uiState.update { it.copy(isLoadingHistory = true) }
            appendLog("[Info] Clearing download history.")
            try {
                withContext(Dispatchers.IO) {
                    historyStore.clearAll()
                }
                _uiState.update {
                    it.copy(
                        history = emptyList(),
                        historySearch = "",
                        isLoadingHistory = false,
                    )
                }
                appendLog("[Success] Download history cleared.")
            } catch (err: Exception) {
                _uiState.update { it.copy(isLoadingHistory = false) }
                appendLog("[Error] Clearing download history failed: ${err.message ?: err.javaClass.simpleName}")
            }
        }
    }

    fun loadSubscriptions() {
        viewModelScope.launch {
            val list = withContext(Dispatchers.IO) { subStore.list() }
            _uiState.update { it.copy(subscriptions = list) }
        }
    }

    fun addSubscription(url: String, label: String = "", audioOnly: Boolean = false, quality: String = "best", maxDownloads: Int = 5) {
        if (url.isBlank()) return
        viewModelScope.launch {
            val added = withContext(Dispatchers.IO) {
                subStore.addOrUpdate(url, label, audioOnly, quality, maxDownloads)
            }
            loadSubscriptions()
            appendLog("[Subscriptions] Subscribed to ${added.displayTitle}")
        }
    }

    fun removeSubscription(id: Long) {
        viewModelScope.launch {
            withContext(Dispatchers.IO) { subStore.remove(id) }
            loadSubscriptions()
            appendLog("[Subscriptions] Unsubscribed #$id")
        }
    }

    fun syncSubscriptions() {
        if (_uiState.value.isSyncingSubscriptions) return
        viewModelScope.launch {
            val subs = withContext(Dispatchers.IO) { subStore.list() }
            if (subs.isEmpty()) {
                appendLog("[Subscriptions] No subscriptions configured.")
                return@launch
            }
            _uiState.update { it.copy(isSyncingSubscriptions = true, globalStatus = "Syncing subscriptions...") }
            appendLog("[Subscriptions] Starting sync for ${subs.size} subscriptions...")
            var synced = 0
            for (sub in subs) {
                try {
                    appendLog("[Subscriptions] Checking channel: ${sub.displayTitle}")
                    withContext(Dispatchers.IO) {
                        subStore.updateLastSynced(sub.id)
                    }
                    synced++
                } catch (e: Exception) {
                    appendLog("[Subscriptions] Failed sync for ${sub.displayTitle}: ${e.message}")
                }
            }
            loadSubscriptions()
            _uiState.update { it.copy(isSyncingSubscriptions = false, globalStatus = "Synced $synced/${subs.size} subscriptions.") }
            appendLog("[Subscriptions] Sync complete: $synced/${subs.size} channels updated.")
        }
    }

    fun toggleSubscriptionsDialog(open: Boolean) {
        _uiState.update { it.copy(isSubscriptionsDialogOpen = open) }
    }

    private fun appendLog(message: String) {
        if (message.isBlank()) return
        val entry = LogEntry.create(message)
        _uiState.update { current ->
            val updated = if (current.logs.size >= 2000) {
                current.logs.drop(200) + entry
            } else {
                current.logs + entry
            }
            current.copy(logs = updated)
        }
    }
}
