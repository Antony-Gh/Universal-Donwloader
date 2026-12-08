package com.universaldownloader.app.ui.screens

import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.content.Intent
import android.net.Uri
import android.webkit.MimeTypeMap
import android.widget.Toast
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.media3.common.MediaItem
import androidx.media3.common.PlaybackException
import androidx.media3.common.Player
import androidx.media3.common.util.UnstableApi
import androidx.media3.datasource.DefaultHttpDataSource
import androidx.media3.exoplayer.ExoPlayer
import androidx.media3.exoplayer.source.DefaultMediaSourceFactory
import androidx.media3.exoplayer.source.MediaSource
import androidx.media3.exoplayer.source.MergingMediaSource
import androidx.media3.ui.AspectRatioFrameLayout
import androidx.media3.ui.PlayerView
import androidx.activity.result.contract.ActivityResultContracts
import com.universaldownloader.app.BuildConfig
import com.universaldownloader.app.R
import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.focusable
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.input.key.Key
import androidx.compose.ui.input.key.KeyEventType
import androidx.compose.ui.input.key.key
import androidx.compose.ui.input.key.onPreviewKeyEvent
import androidx.compose.ui.input.key.type
import androidx.compose.ui.res.painterResource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.selection.SelectionContainer
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.PlaylistAddCheck
import androidx.compose.material.icons.automirrored.filled.VolumeOff
import androidx.compose.material.icons.automirrored.filled.VolumeUp
import androidx.compose.material.icons.filled.Bolt
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.ContentCopy
import androidx.compose.material.icons.filled.ContentCut
import androidx.compose.material.icons.filled.ContentPaste
import androidx.compose.material.icons.filled.DeleteOutline
import androidx.compose.material.icons.filled.Download
import androidx.compose.material.icons.filled.Forward5
import androidx.compose.material.icons.filled.Fullscreen
import androidx.compose.material.icons.filled.FullscreenExit
import androidx.compose.material.icons.filled.History
import androidx.compose.material.icons.filled.Image
import androidx.compose.material.icons.filled.KeyboardArrowDown
import androidx.compose.material.icons.filled.KeyboardArrowUp
import androidx.compose.material.icons.filled.Layers
import androidx.compose.material.icons.filled.Mic
import androidx.compose.material.icons.filled.Pause
import androidx.compose.material.icons.filled.Person
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.QrCodeScanner
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.Repeat
import androidx.compose.material.icons.filled.Replay5
import androidx.compose.material.icons.filled.Search
import androidx.compose.material.icons.filled.Share
import androidx.compose.material.icons.filled.Stop
import androidx.compose.material.icons.filled.SystemUpdate
import androidx.compose.material.icons.filled.Terminal
import androidx.compose.material.icons.filled.Visibility
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.Checkbox
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.ExposedDropdownMenuBox
import androidx.compose.material3.ExposedDropdownMenuDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MenuAnchorType
import androidx.compose.material3.NavigationBar
import androidx.compose.material3.NavigationBarItem
import androidx.compose.material3.NavigationBarItemDefaults
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.OutlinedTextFieldDefaults
import androidx.compose.material3.RangeSlider
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Slider
import androidx.compose.material3.SliderDefaults
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TopAppBar
import androidx.compose.material3.TopAppBarDefaults
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalLayoutDirection
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.LayoutDirection
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.core.content.FileProvider
import kotlinx.coroutines.delay
import coil.compose.SubcomposeAsyncImage
import com.universaldownloader.app.model.CodecOption
import com.universaldownloader.app.model.EngineStatus
import com.universaldownloader.app.model.HistoryEntry
import com.universaldownloader.app.model.LogEntry
import com.universaldownloader.app.model.LogSeverity
import com.universaldownloader.app.model.OrganizeMode
import com.universaldownloader.app.model.QualityOption
import com.universaldownloader.app.model.QueueItemStatus
import com.universaldownloader.app.model.StreamFormat
import com.universaldownloader.app.ui.components.InfoIconButton
import com.universaldownloader.app.ui.components.InfoLabel
import com.universaldownloader.app.ui.components.QrScannerDialog
import com.universaldownloader.app.ui.components.WebViewCookieLoginDialog
import com.universaldownloader.app.ui.i18n.AppLanguage
import com.universaldownloader.app.ui.i18n.LocalAppStrings
import com.universaldownloader.app.ui.i18n.stringsFor
import com.universaldownloader.app.ui.theme.AccentBlue
import com.universaldownloader.app.ui.theme.AccentIndigo
import com.universaldownloader.app.ui.theme.AccentMint
import com.universaldownloader.app.ui.theme.AccentSky
import com.universaldownloader.app.ui.theme.BgDark
import com.universaldownloader.app.ui.theme.BorderSubtle
import com.universaldownloader.app.ui.theme.ErrorRed
import com.universaldownloader.app.ui.theme.SuccessGreen
import com.universaldownloader.app.ui.theme.SurfaceCard
import com.universaldownloader.app.ui.theme.SurfaceCardAlt
import com.universaldownloader.app.ui.theme.TerminalBg
import com.universaldownloader.app.ui.theme.TextMuted
import com.universaldownloader.app.ui.theme.TextPrimary
import com.universaldownloader.app.ui.theme.TextSecondary
import com.universaldownloader.app.ui.theme.WarningAmber
import com.universaldownloader.app.viewmodel.MainUiState
import com.universaldownloader.app.viewmodel.MainViewModel
import java.io.File
import java.util.Locale

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun MainScreen(viewModel: MainViewModel) {
    val state by viewModel.uiState.collectAsState()
    val context = LocalContext.current
    var showUpdateMenu by remember { mutableStateOf(false) }
    var showUpdateDialog by remember { mutableStateOf(false) }
    var showCreditsDialog by remember { mutableStateOf(false) }

    // Automatically launch native Android APK installer when in-app APK download completes
    LaunchedEffect(state.readyToInstallApkPath) {
        val apkPath = state.readyToInstallApkPath
        if (!apkPath.isNullOrBlank()) {
            viewModel.consumeReadyApkPath()
            installDownloadedApk(context, apkPath)
        }
    }

    val strings = stringsFor(state.language)
    val layoutDir = if (state.language == AppLanguage.AR) LayoutDirection.Rtl else LayoutDirection.Ltr

    CompositionLocalProvider(
        LocalAppStrings provides strings,
        LocalLayoutDirection provides layoutDir,
    ) {
    Scaffold(
        containerColor = BgDark,
        topBar = {
            Column {
                TopAppBar(
                    colors = TopAppBarDefaults.topAppBarColors(
                        containerColor = BgDark,
                        titleContentColor = TextPrimary,
                    ),
                    title = {
                        Column {
                            Text(
                                text = strings.appTitle,
                                fontSize = 18.sp,
                                fontWeight = FontWeight.Bold,
                                color = TextPrimary,
                            )
                            Text(
                                text = when (state.engineStatus) {
                                    EngineStatus.INITIALIZING -> "Bootstrapping engine..."
                                    EngineStatus.UPDATING -> "Updating yt-dlp..."
                                    EngineStatus.READY -> "v${BuildConfig.VERSION_NAME} • yt-dlp + FFmpeg Ready"
                                    EngineStatus.ERROR -> "Engine error"
                                },
                                fontSize = 11.sp,
                                color = when (state.engineStatus) {
                                    EngineStatus.READY -> SuccessGreen
                                    EngineStatus.ERROR -> ErrorRed
                                    else -> AccentSky
                                },
                            )
                        }
                    },
                    actions = {
                        IconButton(
                            onClick = { viewModel.toggleSubscriptionsDialog(true) },
                            modifier = Modifier.size(36.dp),
                        ) {
                            Icon(
                                imageVector = Icons.Default.Layers,
                                contentDescription = "Subscriptions",
                                tint = AccentSky,
                                modifier = Modifier.size(20.dp),
                            )
                        }

                        TextButton(
                            onClick = { viewModel.toggleLanguage() },
                            contentPadding = PaddingValues(horizontal = 8.dp, vertical = 2.dp),
                        ) {
                            Text(
                                text = strings.langToggleLabel,
                                color = AccentSky,
                                fontWeight = FontWeight.Bold,
                                fontSize = 13.sp,
                            )
                        }
                        Box {
                            IconButton(
                                onClick = { showUpdateMenu = true },
                                enabled = !state.isDownloading,
                            ) {
                                if (state.engineStatus == EngineStatus.UPDATING ||
                                    state.engineStatus == EngineStatus.INITIALIZING ||
                                    state.isCheckingAppUpdate
                                ) {
                                    CircularProgressIndicator(
                                        modifier = Modifier.size(18.dp),
                                        strokeWidth = 2.dp,
                                        color = AccentSky,
                                    )
                                } else {
                                    Icon(
                                        imageVector = Icons.Default.SystemUpdate,
                                        contentDescription = "Updates",
                                        tint = if (state.appUpdateInfo?.isUpdateAvailable == true) AccentIndigo else AccentSky,
                                    )
                                }
                            }

                            DropdownMenu(
                                expanded = showUpdateMenu,
                                onDismissRequest = { showUpdateMenu = false },
                            ) {
                                DropdownMenuItem(
                                    text = { Text(strings.checkAppUpdate) },
                                    onClick = {
                                        showUpdateMenu = false
                                        viewModel.checkForAppUpdate(silent = false)
                                    },
                                )
                                DropdownMenuItem(
                                    text = { Text(strings.updateYtDlpEngine) },
                                    enabled = state.engineStatus == EngineStatus.READY,
                                    onClick = {
                                        showUpdateMenu = false
                                        viewModel.updateYtDlpEngine()
                                    },
                                )
                                DropdownMenuItem(
                                    text = { Text(strings.aboutCredits) },
                                    onClick = {
                                        showUpdateMenu = false
                                        showCreditsDialog = true
                                    },
                                )
                                DropdownMenuItem(
                                    text = { Text(strings.whatsNew) },
                                    onClick = {
                                        showUpdateMenu = false
                                        viewModel.openChangeLogDialog()
                                    },
                                )
                                DropdownMenuItem(
                                    text = { Text(strings.refreshUrl) },
                                    onClick = {
                                        showUpdateMenu = false
                                        viewModel.openRefreshUrlDialog()
                                    },
                                )
                                DropdownMenuItem(
                                    text = { Text(strings.receiveFromPc) },
                                    onClick = {
                                        showUpdateMenu = false
                                        viewModel.openLanReceiveDialog()
                                    },
                                )
                                DropdownMenuItem(
                                    text = { Text(strings.smartAutoRules) },
                                    onClick = {
                                        showUpdateMenu = false
                                        viewModel.openSmartRulesDialog()
                                    },
                                )
                                DropdownMenuItem(
                                    text = { Text(strings.pickPlaylistVideos) },
                                    onClick = {
                                        showUpdateMenu = false
                                        viewModel.openPlaylistPicker()
                                    },
                                )
                                DropdownMenuItem(
                                    text = { Text(strings.shrinkTrimStudio) },
                                    onClick = {
                                        showUpdateMenu = false
                                        viewModel.openShrinkTrimDialog()
                                    },
                                )
                                DropdownMenuItem(
                                    text = { Text(strings.karaokeStudio) },
                                    onClick = {
                                        showUpdateMenu = false
                                        viewModel.openKaraokeDialog()
                                    },
                                )
                            }
                        }
                    },
                )

                // End of Life / Deprecated Version Banner
                val policy = state.versionPolicy
                if (policy != null && !policy.isSupported) {
                    Surface(
                        color = Color(0xFF450A0A),
                        border = BorderStroke(1.dp, Color(0xFFEF4444)),
                        modifier = Modifier
                            .fillMaxWidth()
                            .padding(horizontal = 12.dp, vertical = 4.dp)
                            .clip(RoundedCornerShape(10.dp)),
                    ) {
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(horizontal = 10.dp, vertical = 8.dp),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(8.dp),
                        ) {
                            Box(
                                modifier = Modifier
                                    .clip(RoundedCornerShape(4.dp))
                                    .background(Color(0xFFEF4444))
                                    .padding(horizontal = 6.dp, vertical = 2.dp),
                            ) {
                                Text(
                                    if (policy.isBlockedVersion) "WITHDRAWN" else "END OF LIFE",
                                    color = Color.White,
                                    fontSize = 9.sp,
                                    fontWeight = FontWeight.Bold,
                                )
                            }
                            Text(
                                text = if (policy.isBlockedVersion) {
                                    "v${com.universaldownloader.app.BuildConfig.VERSION_NAME} has been withdrawn. Please update."
                                } else {
                                    "v${com.universaldownloader.app.BuildConfig.VERSION_NAME} deprecated (min v${policy.minSupportedVersion} required)"
                                },
                                color = Color.White,
                                fontSize = 12.sp,
                                fontWeight = FontWeight.SemiBold,
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis,
                                modifier = Modifier.weight(1f),
                            )
                            TextButton(
                                onClick = {
                                    try {
                                        val intent = android.content.Intent(android.content.Intent.ACTION_VIEW, android.net.Uri.parse(policy.downloadUrl))
                                        context.startActivity(intent)
                                    } catch (_: Exception) {}
                                },
                                contentPadding = PaddingValues(horizontal = 8.dp, vertical = 2.dp),
                            ) {
                                Text(strings.upgrade, color = Color(0xFFFCA5A5), fontWeight = FontWeight.Bold, fontSize = 12.sp)
                            }
                        }
                    }
                }

                // App Update Available Banner
                val update = state.appUpdateInfo
                if (update != null && update.isUpdateAvailable && !state.isUpdateBannerDismissed) {
                    Surface(
                        color = Color(0xFF1E1B4B),
                        border = BorderStroke(1.dp, AccentIndigo),
                        modifier = Modifier
                            .fillMaxWidth()
                            .padding(horizontal = 12.dp, vertical = 4.dp)
                            .clip(RoundedCornerShape(10.dp)),
                    ) {
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(horizontal = 10.dp, vertical = 8.dp),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(8.dp),
                        ) {
                            Box(
                                modifier = Modifier
                                    .clip(RoundedCornerShape(4.dp))
                                    .background(AccentIndigo)
                                    .padding(horizontal = 6.dp, vertical = 2.dp),
                            ) {
                                Text("UPDATE", color = Color.White, fontSize = 9.sp, fontWeight = FontWeight.Bold)
                            }
                            Text(
                                text = "v${update.latestVersion} available (current v${update.currentVersion})",
                                color = TextPrimary,
                                fontSize = 12.sp,
                                lineHeight = 16.sp,
                                fontWeight = FontWeight.SemiBold,
                                maxLines = 2,
                                overflow = TextOverflow.Ellipsis,
                                modifier = Modifier.weight(1f),
                            )
                            TextButton(
                                onClick = { showUpdateDialog = true },
                                contentPadding = PaddingValues(horizontal = 8.dp, vertical = 2.dp),
                            ) {
                                Text(strings.update, color = AccentSky, fontWeight = FontWeight.Bold, fontSize = 12.sp)
                            }
                            IconButton(
                                onClick = { viewModel.dismissUpdateBanner() },
                                modifier = Modifier.size(24.dp),
                            ) {
                                Icon(Icons.Default.Close, contentDescription = "Dismiss", tint = TextSecondary, modifier = Modifier.size(15.dp))
                            }
                        }
                    }
                }
            }
        },
        bottomBar = {
            Column {
                // Global Status Bar with Active Task Spinner
                Surface(
                    color = SurfaceCardAlt,
                    border = BorderStroke(0.5.dp, BorderSubtle),
                    modifier = Modifier.fillMaxWidth(),
                ) {
                    Row(
                        modifier = Modifier
                            .fillMaxWidth()
                            .padding(horizontal = 14.dp, vertical = 6.dp),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        if (state.isAnyTaskRunning) {
                            CircularProgressIndicator(
                                modifier = Modifier.size(13.dp),
                                strokeWidth = 2.dp,
                                color = AccentSky,
                            )
                        }
                        Text(
                            text = state.globalStatus,
                            fontSize = 11.sp,
                            color = TextSecondary,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                            modifier = Modifier.weight(1f),
                        )
                    }
                }

                NavigationBar(containerColor = SurfaceCardAlt) {
                    val navItems = listOf(
                        Triple(strings.tabDownload, Icons.Default.Download, 0),
                        Triple(strings.tabStreams, Icons.Default.Layers, 1),
                        Triple(strings.tabHistory, Icons.Default.History, 2),
                        Triple(strings.tabLogs, Icons.Default.Terminal, 3),
                    )
                    navItems.forEach { (label, icon, idx) ->
                        NavigationBarItem(
                            selected = state.selectedTab == idx,
                            onClick = { viewModel.selectTab(idx) },
                            icon = { Icon(icon, contentDescription = label) },
                            label = { Text(label, fontSize = 11.sp) },
                            colors = NavigationBarItemDefaults.colors(
                                selectedIconColor = AccentIndigo,
                                selectedTextColor = AccentIndigo,
                                unselectedIconColor = TextSecondary,
                                unselectedTextColor = TextSecondary,
                                indicatorColor = AccentIndigo.copy(alpha = 0.16f),
                            ),
                        )
                    }
                }
            }
        },
    ) { innerPadding ->
        Box(
            modifier = Modifier
                .fillMaxSize()
                .padding(innerPadding),
        ) {
            when (state.selectedTab) {
                0 -> DownloadTab(state = state, viewModel = viewModel, context = context)
                1 -> StreamsTab(state = state, viewModel = viewModel)
                2 -> HistoryTab(state = state, viewModel = viewModel, context = context)
                3 -> LogsTab(state = state, viewModel = viewModel, context = context)
            }
        }
    }

    val updateInfo = state.appUpdateInfo
    if (showUpdateDialog && updateInfo != null) {
        AlertDialog(
            onDismissRequest = { showUpdateDialog = false },
            containerColor = SurfaceCard,
            shape = RoundedCornerShape(14.dp),
            title = {
                Text(
                    text = "Update Available — v${updateInfo.latestVersion}",
                    color = TextPrimary,
                    fontWeight = FontWeight.Bold,
                    fontSize = 17.sp,
                )
            },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    Text(
                        text = "Installed: v${updateInfo.currentVersion}  →  Latest: v${updateInfo.latestVersion}",
                        color = AccentSky,
                        fontWeight = FontWeight.SemiBold,
                        fontSize = 13.sp,
                    )
                    if (!updateInfo.assetName.isNullOrBlank()) {
                        val sizeMb = if (updateInfo.assetSizeBytes > 0L) {
                            String.format(Locale.US, " (%.1f MB)", updateInfo.assetSizeBytes / (1024.0 * 1024.0))
                        } else {
                            ""
                        }
                        Text(
                            text = "Package: ${updateInfo.assetName}$sizeMb",
                            color = TextSecondary,
                            fontSize = 12.sp,
                        )
                    }
                    if (updateInfo.releaseNotes.isNotBlank()) {
                        Text(
                            text = updateInfo.releaseNotes.take(600),
                            color = TextSecondary,
                            fontSize = 12.sp,
                            lineHeight = 17.sp,
                        )
                    }
                }
            },
            confirmButton = {
                Button(
                    onClick = {
                        if (!updateInfo.assetName.isNullOrBlank() && updateInfo.downloadUrl.endsWith(".apk", ignoreCase = true)) {
                            viewModel.downloadUpdateApk()
                        } else {
                            showUpdateDialog = false
                            openExternalUrl(context, updateInfo.downloadUrl)
                        }
                    },
                    enabled = !state.isDownloadingAppUpdate,
                    colors = ButtonDefaults.buttonColors(containerColor = AccentIndigo),
                ) {
                    if (state.isDownloadingAppUpdate) {
                        Text(
                            String.format(Locale.US, "Downloading %.0f%%", state.appUpdateDownloadProgress),
                            color = Color.White,
                            fontWeight = FontWeight.Bold,
                        )
                    } else {
                        Text("Download & Install APK", color = Color.White, fontWeight = FontWeight.Bold)
                    }
                }
            },
            dismissButton = {
                TextButton(
                    onClick = {
                        showUpdateDialog = false
                        openExternalUrl(context, updateInfo.releaseUrl)
                    },
                ) {
                    Text(strings.releasePage, color = AccentSky)
                }
            },
        )
    }

    if (showCreditsDialog) {
        AlertDialog(
            onDismissRequest = { showCreditsDialog = false },
            containerColor = SurfaceCard,
            shape = RoundedCornerShape(14.dp),
            title = {
                Text(strings.aboutCredits, color = TextPrimary, fontWeight = FontWeight.Bold)
            },
            text = {
                Column(
                    verticalArrangement = Arrangement.spacedBy(10.dp),
                    horizontalAlignment = Alignment.CenterHorizontally,
                    modifier = Modifier.fillMaxWidth()
                ) {
                    Box(
                        modifier = Modifier
                            .size(76.dp)
                            .clip(CircleShape)
                            .border(2.dp, AccentSky, CircleShape)
                    ) {
                        Image(
                            painter = painterResource(id = R.drawable.author_img),
                            contentDescription = "Anthony Gaius",
                            contentScale = ContentScale.Crop,
                            modifier = Modifier.fillMaxSize()
                        )
                    }
                    Column(
                        verticalArrangement = Arrangement.spacedBy(6.dp),
                        modifier = Modifier.fillMaxWidth()
                    ) {
                        Text(
                            text = "Anthony Gaius (@Antony-Gh)",
                            fontWeight = FontWeight.Bold,
                            color = AccentSky,
                            fontSize = 16.sp,
                        )
                        Text(
                            text = strings.aboutCreatorRole,
                            fontWeight = FontWeight.SemiBold,
                            color = SuccessGreen,
                            fontSize = 12.sp,
                        )
                        Text(
                            text = strings.aboutStatement,
                            color = TextSecondary,
                            fontSize = 13.sp,
                            lineHeight = 18.sp,
                        )
                    }
                }
            },
            confirmButton = {
                Button(
                    onClick = {
                        showCreditsDialog = false
                        openExternalUrl(context, "https://github.com/Antony-Gh/Universal-Donwloader")
                    },
                    colors = ButtonDefaults.buttonColors(containerColor = AccentIndigo),
                ) {
                    Text(strings.githubRepo, color = Color.White)
                }
            },
            dismissButton = {
                TextButton(onClick = { showCreditsDialog = false }) {
                    Text(strings.close, color = TextSecondary)
                }
            },
        )
    }

    if (state.showChangeLogDialog) {
        ChangeLogDialog(
            language = state.language,
            onDismiss = { viewModel.dismissChangeLogDialog() },
            onViewOnline = {
                openExternalUrl(context, "https://github.com/Antony-Gh/Universal-Donwloader/blob/master/CHANGELOG.md")
            },
        )
    }

    if (state.isLanReceiveDialogOpen) {
        var lanUrlInput by remember { mutableStateOf("") }
        var showQrScanner by remember { mutableStateOf(false) }

        if (showQrScanner) {
            QrScannerDialog(
                title = strings.scanQrCode,
                subtitle = strings.scanQrSubtitle,
                cancelLabel = strings.close,
                grantPermissionLabel = strings.grantCameraPermission,
                onQrCodeScanned = { scannedUrl ->
                    showQrScanner = false
                    lanUrlInput = scannedUrl
                    viewModel.receiveFromPcLan(scannedUrl)
                },
                onDismiss = { showQrScanner = false },
            )
        }

        AlertDialog(
            onDismissRequest = { viewModel.dismissLanReceiveDialog() },
            containerColor = SurfaceCard,
            shape = RoundedCornerShape(16.dp),
            title = {
                Text(strings.receiveFromPc, color = TextPrimary, fontWeight = FontWeight.Bold, fontSize = 17.sp)
            },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(10.dp), modifier = Modifier.fillMaxWidth()) {
                    Text(strings.receiveFromPcDesc, color = TextSecondary, fontSize = 12.sp)
                    OutlinedButton(
                        onClick = { showQrScanner = true },
                        enabled = !state.isReceivingFromPc,
                        modifier = Modifier.fillMaxWidth(),
                        shape = RoundedCornerShape(10.dp),
                        border = BorderStroke(1.dp, AccentSky),
                    ) {
                        Icon(Icons.Default.QrCodeScanner, contentDescription = null, tint = AccentSky, modifier = Modifier.size(18.dp))
                        Spacer(Modifier.width(8.dp))
                        Text(strings.scanQrCode, color = AccentSky, fontWeight = FontWeight.Bold, fontSize = 13.sp)
                    }
                    OutlinedTextField(
                        value = lanUrlInput,
                        onValueChange = { lanUrlInput = it },
                        placeholder = { Text("http://192.168.1.15:54321", color = TextMuted, fontSize = 12.sp) },
                        singleLine = true,
                        enabled = !state.isReceivingFromPc,
                        modifier = Modifier.fillMaxWidth(),
                        trailingIcon = {
                            IconButton(onClick = {
                                val cm = context.getSystemService(Context.CLIPBOARD_SERVICE) as? ClipboardManager
                                val clip = cm?.primaryClip?.getItemAt(0)?.coerceToText(context)?.toString()?.trim()
                                if (!clip.isNullOrBlank()) lanUrlInput = clip
                            }) {
                                Icon(Icons.Default.ContentPaste, contentDescription = null, tint = AccentSky)
                            }
                        },
                        colors = OutlinedTextFieldDefaults.colors(
                            focusedBorderColor = AccentIndigo,
                            unfocusedBorderColor = BorderSubtle,
                            focusedTextColor = TextPrimary,
                            unfocusedTextColor = TextPrimary,
                        ),
                    )
                    if (state.isReceivingFromPc) {
                        LinearProgressIndicator(
                            progress = { (state.lanReceiveProgress / 100f).coerceIn(0f, 1f) },
                            modifier = Modifier.fillMaxWidth(),
                            color = SuccessGreen,
                        )
                    }
                    state.lanReceiveStatusMessage?.let { statusMsg ->
                        Text(
                            text = statusMsg,
                            color = if (statusMsg.startsWith("Saved:")) SuccessGreen else AccentSky,
                            fontSize = 11.sp,
                        )
                    }
                }
            },
            confirmButton = {
                Button(
                    onClick = { viewModel.receiveFromPcLan(lanUrlInput) },
                    enabled = lanUrlInput.isNotBlank() && !state.isReceivingFromPc,
                    colors = ButtonDefaults.buttonColors(containerColor = AccentIndigo),
                ) {
                    Text(if (state.isReceivingFromPc) "${state.lanReceiveProgress.toInt()}%" else strings.download, color = Color.White, fontWeight = FontWeight.Bold)
                }
            },
            dismissButton = {
                TextButton(
                    onClick = { viewModel.dismissLanReceiveDialog() },
                    enabled = !state.isReceivingFromPc,
                ) {
                    Text(strings.close, color = TextSecondary)
                }
            },
        )
    }

    if (state.isSmartRulesDialogOpen) {
        var newRuleName by remember { mutableStateOf("") }
        var newPlatforms by remember { mutableStateOf("") }
        var newKeywords by remember { mutableStateOf("") }
        var newAudioOnly by remember { mutableStateOf(false) }
        var newQuality by remember { mutableStateOf("") }

        AlertDialog(
            onDismissRequest = { viewModel.dismissSmartRulesDialog() },
            containerColor = SurfaceCard,
            shape = RoundedCornerShape(16.dp),
            title = {
                Text(strings.smartAutoRules, color = TextPrimary, fontWeight = FontWeight.Bold, fontSize = 17.sp)
            },
            text = {
                Column(
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                    modifier = Modifier
                        .fillMaxWidth()
                        .heightIn(max = 420.dp)
                        .verticalScroll(rememberScrollState()),
                ) {
                    Text(strings.smartAutoRulesDesc, color = TextSecondary, fontSize = 12.sp)

                    state.smartRules.forEach { rule ->
                        Surface(
                            color = SurfaceCardAlt,
                            shape = RoundedCornerShape(8.dp),
                            border = BorderStroke(1.dp, BorderSubtle),
                            modifier = Modifier.fillMaxWidth(),
                        ) {
                            Row(
                                modifier = Modifier.padding(10.dp),
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.spacedBy(8.dp),
                            ) {
                                Switch(
                                    checked = rule.enabled,
                                    onCheckedChange = { viewModel.toggleSmartRule(rule.id) },
                                )
                                Column(modifier = Modifier.weight(1f)) {
                                    Text(rule.name, color = TextPrimary, fontWeight = FontWeight.SemiBold, fontSize = 12.sp)
                                    Text(rule.conditionSummary, color = TextSecondary, fontSize = 10.sp)
                                    Text(rule.actionSummary, color = SuccessGreen, fontSize = 10.sp)
                                }
                                IconButton(onClick = { viewModel.deleteSmartRule(rule.id) }) {
                                    Icon(Icons.Default.DeleteOutline, contentDescription = null, tint = ErrorRed)
                                }
                            }
                        }
                    }

                    Text(
                        if (state.language == AppLanguage.AR) "+ إضافة قاعدة جديدة" else "+ Add New Rule",
                        color = AccentSky,
                        fontWeight = FontWeight.Bold,
                        fontSize = 12.sp,
                    )

                    OutlinedTextField(
                        value = newRuleName,
                        onValueChange = { newRuleName = it },
                        placeholder = { Text(if (state.language == AppLanguage.AR) "اسم القاعدة" else "Rule name (e.g. Music -> MP3)", color = TextMuted, fontSize = 12.sp) },
                        singleLine = true,
                        modifier = Modifier.fillMaxWidth(),
                    )
                    OutlinedTextField(
                        value = newPlatforms,
                        onValueChange = { newPlatforms = it },
                        placeholder = { Text(if (state.language == AppLanguage.AR) "المنصات (مثل youtube, soundcloud)" else "Platforms (e.g. youtube, soundcloud)", color = TextMuted, fontSize = 12.sp) },
                        singleLine = true,
                        modifier = Modifier.fillMaxWidth(),
                    )
                    OutlinedTextField(
                        value = newKeywords,
                        onValueChange = { newKeywords = it },
                        placeholder = { Text(if (state.language == AppLanguage.AR) "كلمات العنوان (مثل podcast, mix)" else "Keywords (e.g. podcast, music)", color = TextMuted, fontSize = 12.sp) },
                        singleLine = true,
                        modifier = Modifier.fillMaxWidth(),
                    )
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.SpaceBetween,
                    ) {
                        Text(if (state.language == AppLanguage.AR) "صوت فقط (MP3)" else "Audio Only (MP3)", color = TextPrimary, fontSize = 12.sp)
                        Switch(checked = newAudioOnly, onCheckedChange = { newAudioOnly = it })
                    }
                    if (!newAudioOnly) {
                        OutlinedTextField(
                            value = newQuality,
                            onValueChange = { newQuality = it },
                            placeholder = { Text(if (state.language == AppLanguage.AR) "الدقة المستهدفة (مثل 720p, 1080p)" else "Target Quality (e.g. 720p, 1080p)", color = TextMuted, fontSize = 12.sp) },
                            singleLine = true,
                            modifier = Modifier.fillMaxWidth(),
                        )
                    }
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        OutlinedButton(
                            onClick = { viewModel.resetSmartRulesDefaults() },
                            modifier = Modifier.weight(1f),
                        ) {
                            Text(if (state.language == AppLanguage.AR) "افتراضي" else "Defaults", fontSize = 11.sp, color = TextSecondary)
                        }
                        Button(
                            onClick = {
                                viewModel.addSmartRule(
                                    name = newRuleName,
                                    platformsCsv = newPlatforms,
                                    keywordsCsv = newKeywords,
                                    audioOnly = newAudioOnly,
                                    qualityValue = if (newAudioOnly) null else newQuality.trim().ifBlank { null },
                                    audioFormatValue = if (newAudioOnly) "mp3" else null,
                                )
                                newRuleName = ""
                                newPlatforms = ""
                                newKeywords = ""
                                newAudioOnly = false
                                newQuality = ""
                            },
                            enabled = newRuleName.isNotBlank(),
                            modifier = Modifier.weight(1f),
                            colors = ButtonDefaults.buttonColors(containerColor = SuccessGreen),
                        ) {
                            Text(if (state.language == AppLanguage.AR) "+ إضافة" else "+ Add Rule", fontSize = 11.sp, color = Color.White, fontWeight = FontWeight.Bold)
                        }
                    }
                }
            },
            confirmButton = {
                Button(
                    onClick = { viewModel.dismissSmartRulesDialog() },
                    colors = ButtonDefaults.buttonColors(containerColor = AccentIndigo),
                ) {
                    Text(strings.close, color = Color.White, fontWeight = FontWeight.Bold)
                }
            },
        )
    }

    if (state.isPlaylistPickerOpen) {
        var filterQuery by remember { mutableStateOf("") }
        val filteredEntries = remember(state.playlistEntries, filterQuery) {
            val q = filterQuery.trim()
            if (q.isEmpty()) state.playlistEntries
            else state.playlistEntries.filter {
                it.title.contains(q, ignoreCase = true) || it.uploader.contains(q, ignoreCase = true)
            }
        }
        val selectedEntries = remember(state.playlistEntries) { state.playlistEntries.filter { it.isSelected } }
        val totalSelectedMb = remember(selectedEntries) { selectedEntries.sumOf { it.estimatedBytes } / (1024.0 * 1024.0) }
        val sizeSummary = if (totalSelectedMb >= 1024.0) {
            String.format(java.util.Locale.US, "~%.2f GB", totalSelectedMb / 1024.0)
        } else if (totalSelectedMb > 0.0) {
            String.format(java.util.Locale.US, "~%.1f MB", totalSelectedMb)
        } else ""

        AlertDialog(
            onDismissRequest = { viewModel.dismissPlaylistPicker() },
            containerColor = SurfaceCard,
            shape = RoundedCornerShape(16.dp),
            title = {
                Column {
                    Text(
                        state.playlistPickerTitle.ifBlank { strings.pickPlaylistVideos },
                        color = TextPrimary,
                        fontWeight = FontWeight.Bold,
                        fontSize = 16.sp,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                    )
                    if (state.playlistEntries.isNotEmpty()) {
                        Text(
                            "${selectedEntries.size}/${state.playlistEntries.size} selected" + if (sizeSummary.isNotBlank()) " • $sizeSummary" else "",
                            color = SuccessGreen,
                            fontSize = 11.sp,
                            fontWeight = FontWeight.SemiBold,
                        )
                    }
                }
            },
            text = {
                Column(
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                    modifier = Modifier.fillMaxWidth().heightIn(max = 420.dp),
                ) {
                    if (state.isLoadingPlaylistEntries) {
                        Row(
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(10.dp),
                            modifier = Modifier.padding(vertical = 18.dp),
                        ) {
                            CircularProgressIndicator(modifier = Modifier.size(20.dp), strokeWidth = 2.dp, color = AccentSky)
                            Text("Scanning playlist / channel videos...", color = TextSecondary, fontSize = 12.sp)
                        }
                    } else if (state.playlistPickerError != null) {
                        Text(state.playlistPickerError.orEmpty(), color = ErrorRed, fontSize = 12.sp)
                    } else {
                        OutlinedTextField(
                            value = filterQuery,
                            onValueChange = { filterQuery = it },
                            placeholder = { Text("Filter videos...", color = TextMuted, fontSize = 12.sp) },
                            singleLine = true,
                            modifier = Modifier.fillMaxWidth(),
                        )
                        Row(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.fillMaxWidth()) {
                            OutlinedButton(
                                onClick = { viewModel.setAllPlaylistEntriesSelected(true) },
                                modifier = Modifier.weight(1f),
                                contentPadding = PaddingValues(vertical = 4.dp),
                            ) { Text("Select All", fontSize = 11.sp, color = AccentSky) }
                            OutlinedButton(
                                onClick = { viewModel.setAllPlaylistEntriesSelected(false) },
                                modifier = Modifier.weight(1f),
                                contentPadding = PaddingValues(vertical = 4.dp),
                            ) { Text("Clear", fontSize = 11.sp, color = TextSecondary) }
                        }

                        LazyColumn(
                            verticalArrangement = Arrangement.spacedBy(6.dp),
                            modifier = Modifier.fillMaxWidth().weight(1f, fill = false),
                        ) {
                            items(filteredEntries, key = { it.index }) { entry ->
                                Surface(
                                    color = SurfaceCardAlt,
                                    shape = RoundedCornerShape(8.dp),
                                    border = BorderStroke(1.dp, if (entry.isSelected) AccentIndigo else BorderSubtle),
                                    modifier = Modifier
                                        .fillMaxWidth()
                                        .clickable { viewModel.togglePlaylistEntrySelection(entry.index) },
                                ) {
                                    Row(
                                        modifier = Modifier.padding(8.dp),
                                        verticalAlignment = Alignment.CenterVertically,
                                        horizontalArrangement = Arrangement.spacedBy(8.dp),
                                    ) {
                                        Checkbox(
                                            checked = entry.isSelected,
                                            onCheckedChange = { viewModel.togglePlaylistEntrySelection(entry.index) },
                                        )
                                        if (!entry.thumbnailUrl.isNullOrBlank()) {
                                            SubcomposeAsyncImage(
                                                model = entry.thumbnailUrl,
                                                contentDescription = entry.title,
                                                contentScale = ContentScale.Crop,
                                                modifier = Modifier
                                                    .size(width = 56.dp, height = 36.dp)
                                                    .clip(RoundedCornerShape(6.dp)),
                                            )
                                        }
                                        Column(modifier = Modifier.weight(1f)) {
                                            Text(
                                                "#${entry.index} ${entry.title}",
                                                color = TextPrimary,
                                                fontSize = 12.sp,
                                                fontWeight = FontWeight.Medium,
                                                maxLines = 2,
                                                overflow = TextOverflow.Ellipsis,
                                            )
                                            val metaParts = listOfNotNull(
                                                entry.durationFormatted.takeIf { it.isNotBlank() },
                                                entry.estimatedSizeFormatted.takeIf { it.isNotBlank() },
                                            ).joinToString(" • ")
                                            if (metaParts.isNotBlank()) {
                                                Text(metaParts, color = TextSecondary, fontSize = 10.sp)
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            },
            confirmButton = {
                Button(
                    onClick = { viewModel.queueSelectedPlaylistEntries() },
                    enabled = selectedEntries.isNotEmpty() && !state.isLoadingPlaylistEntries,
                    colors = ButtonDefaults.buttonColors(containerColor = SuccessGreen),
                ) {
                    Text("${strings.queueSelected} (${selectedEntries.size})", color = Color.White, fontWeight = FontWeight.Bold, fontSize = 12.sp)
                }
            },
            dismissButton = {
                TextButton(onClick = { viewModel.dismissPlaylistPicker() }) {
                    Text(strings.close, color = TextSecondary)
                }
            },
        )
    }

    if (state.isShrinkTrimDialogOpen) {
        var selectedUri by remember { mutableStateOf<Uri?>(null) }
        var selectedFileName by remember { mutableStateOf("") }
        var trimStart by remember { mutableStateOf("00:00:00") }
        var trimEnd by remember { mutableStateOf("") }
        var losslessTrim by remember { mutableStateOf(true) }

        val pickMediaLauncher = rememberLauncherForActivityResult(
            contract = ActivityResultContracts.OpenDocument(),
        ) { uri ->
            if (uri != null) {
                selectedUri = uri
                selectedFileName = uri.lastPathSegment?.substringAfterLast('/') ?: "selected_media.mp4"
            }
        }

        AlertDialog(
            onDismissRequest = { viewModel.dismissShrinkTrimDialog() },
            containerColor = SurfaceCard,
            shape = RoundedCornerShape(16.dp),
            title = {
                Text(strings.shrinkTrimStudio, color = TextPrimary, fontWeight = FontWeight.Bold, fontSize = 17.sp)
            },
            text = {
                Column(
                    verticalArrangement = Arrangement.spacedBy(10.dp),
                    modifier = Modifier
                        .fillMaxWidth()
                        .heightIn(max = 440.dp)
                        .verticalScroll(rememberScrollState()),
                ) {
                    OutlinedButton(
                        onClick = { pickMediaLauncher.launch(arrayOf("video/*", "audio/*")) },
                        enabled = !state.isRunningMediaTool,
                        modifier = Modifier.fillMaxWidth(),
                        border = BorderStroke(1.dp, AccentSky),
                    ) {
                        Text(
                            if (selectedFileName.isBlank()) "Select Local Video / Audio" else selectedFileName,
                            color = AccentSky,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                            fontSize = 12.sp,
                        )
                    }

                    Text("1-Click Compress Presets", color = AccentSky, fontWeight = FontWeight.Bold, fontSize = 12.sp)
                    Row(horizontalArrangement = Arrangement.spacedBy(6.dp), modifier = Modifier.fillMaxWidth()) {
                        Button(
                            onClick = { selectedUri?.let { viewModel.shrinkLocalVideo(it, selectedFileName, 10.0) } },
                            enabled = selectedUri != null && !state.isRunningMediaTool,
                            modifier = Modifier.weight(1f),
                            contentPadding = PaddingValues(horizontal = 6.dp, vertical = 6.dp),
                            colors = ButtonDefaults.buttonColors(containerColor = AccentIndigo),
                        ) { Text("Discord\n<10 MB", fontSize = 11.sp, color = Color.White, fontWeight = FontWeight.Bold) }
                        Button(
                            onClick = { selectedUri?.let { viewModel.shrinkLocalVideo(it, selectedFileName, 16.0) } },
                            enabled = selectedUri != null && !state.isRunningMediaTool,
                            modifier = Modifier.weight(1f),
                            contentPadding = PaddingValues(horizontal = 6.dp, vertical = 6.dp),
                            colors = ButtonDefaults.buttonColors(containerColor = SuccessGreen),
                        ) { Text("WhatsApp\n<16 MB", fontSize = 11.sp, color = Color.White, fontWeight = FontWeight.Bold) }
                        Button(
                            onClick = { selectedUri?.let { viewModel.shrinkLocalVideo(it, selectedFileName, 25.0) } },
                            enabled = selectedUri != null && !state.isRunningMediaTool,
                            modifier = Modifier.weight(1f),
                            contentPadding = PaddingValues(horizontal = 6.dp, vertical = 6.dp),
                            colors = ButtonDefaults.buttonColors(containerColor = Color(0xFFEA580C)),
                        ) { Text("Nitro\n<25 MB", fontSize = 11.sp, color = Color.White, fontWeight = FontWeight.Bold) }
                    }

                    Text("Lossless Clip Trimmer", color = AccentSky, fontWeight = FontWeight.Bold, fontSize = 12.sp)
                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.fillMaxWidth()) {
                        OutlinedTextField(
                            value = trimStart,
                            onValueChange = { trimStart = it },
                            label = { Text("Start", fontSize = 11.sp) },
                            singleLine = true,
                            modifier = Modifier.weight(1f),
                        )
                        OutlinedTextField(
                            value = trimEnd,
                            onValueChange = { trimEnd = it },
                            label = { Text("End", fontSize = 11.sp) },
                            placeholder = { Text("00:01:30", fontSize = 11.sp) },
                            singleLine = true,
                            modifier = Modifier.weight(1f),
                        )
                    }
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.SpaceBetween,
                    ) {
                        Text("Lossless Stream Copy (Instant)", color = TextPrimary, fontSize = 12.sp)
                        Switch(checked = losslessTrim, onCheckedChange = { losslessTrim = it })
                    }
                    Button(
                        onClick = { selectedUri?.let { viewModel.trimLocalMedia(it, selectedFileName, trimStart, trimEnd, losslessTrim) } },
                        enabled = selectedUri != null && !state.isRunningMediaTool,
                        modifier = Modifier.fillMaxWidth(),
                        colors = ButtonDefaults.buttonColors(containerColor = AccentBlue),
                    ) {
                        Text("Trim Clip", color = Color.White, fontWeight = FontWeight.Bold, fontSize = 12.sp)
                    }

                    if (state.isRunningMediaTool) {
                        LinearProgressIndicator(modifier = Modifier.fillMaxWidth(), color = AccentSky)
                    }
                    state.mediaToolStatusMessage?.let { msg ->
                        Text(
                            msg,
                            color = if (msg.startsWith("Saved:")) SuccessGreen else AccentSky,
                            fontSize = 11.sp,
                        )
                    }
                }
            },
            confirmButton = {
                TextButton(
                    onClick = { viewModel.dismissShrinkTrimDialog() },
                    enabled = !state.isRunningMediaTool,
                ) {
                    Text(strings.close, color = TextSecondary)
                }
            },
        )
    }

    if (state.isKaraokeDialogOpen) {
        var selectedUri by remember { mutableStateOf<Uri?>(null) }
        var selectedFileName by remember { mutableStateOf("") }

        val pickAudioLauncher = rememberLauncherForActivityResult(
            contract = ActivityResultContracts.OpenDocument(),
        ) { uri ->
            if (uri != null) {
                selectedUri = uri
                selectedFileName = uri.lastPathSegment?.substringAfterLast('/') ?: "selected_track.mp3"
            }
        }

        AlertDialog(
            onDismissRequest = { viewModel.dismissKaraokeDialog() },
            containerColor = SurfaceCard,
            shape = RoundedCornerShape(16.dp),
            title = {
                Text(strings.karaokeStudio, color = TextPrimary, fontWeight = FontWeight.Bold, fontSize = 17.sp)
            },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(10.dp), modifier = Modifier.fillMaxWidth()) {
                    Text(strings.karaokeStudioDesc, color = TextSecondary, fontSize = 12.sp)

                    OutlinedButton(
                        onClick = { pickAudioLauncher.launch(arrayOf("audio/*", "video/*")) },
                        enabled = !state.isRunningMediaTool,
                        modifier = Modifier.fillMaxWidth(),
                        border = BorderStroke(1.dp, AccentSky),
                    ) {
                        Text(
                            if (selectedFileName.isBlank()) "Select Audio / Video Track" else selectedFileName,
                            color = AccentSky,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                            fontSize = 12.sp,
                        )
                    }

                    Button(
                        onClick = { selectedUri?.let { viewModel.separateKaraokeStems(it, selectedFileName, "both") } },
                        enabled = selectedUri != null && !state.isRunningMediaTool,
                        modifier = Modifier.fillMaxWidth(),
                        colors = ButtonDefaults.buttonColors(containerColor = SuccessGreen),
                    ) {
                        Text("Both (Vocals + Instrumental)", color = Color.White, fontWeight = FontWeight.Bold, fontSize = 12.sp)
                    }

                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.fillMaxWidth()) {
                        OutlinedButton(
                            onClick = { selectedUri?.let { viewModel.separateKaraokeStems(it, selectedFileName, "karaoke") } },
                            enabled = selectedUri != null && !state.isRunningMediaTool,
                            modifier = Modifier.weight(1f),
                        ) {
                            Text("Karaoke Only", color = AccentSky, fontSize = 11.sp, fontWeight = FontWeight.SemiBold)
                        }
                        OutlinedButton(
                            onClick = { selectedUri?.let { viewModel.separateKaraokeStems(it, selectedFileName, "vocals") } },
                            enabled = selectedUri != null && !state.isRunningMediaTool,
                            modifier = Modifier.weight(1f),
                        ) {
                            Text("Vocals Only", color = TextPrimary, fontSize = 11.sp, fontWeight = FontWeight.SemiBold)
                        }
                    }

                    if (state.isRunningMediaTool) {
                        LinearProgressIndicator(modifier = Modifier.fillMaxWidth(), color = SuccessGreen)
                    }
                    state.mediaToolStatusMessage?.let { msg ->
                        Text(
                            msg,
                            color = if (msg.startsWith("Saved")) SuccessGreen else AccentSky,
                            fontSize = 11.sp,
                        )
                    }
                }
            },
            confirmButton = {
                TextButton(
                    onClick = { viewModel.dismissKaraokeDialog() },
                    enabled = !state.isRunningMediaTool,
                ) {
                    Text(strings.close, color = TextSecondary)
                }
            },
        )
    }

    if (state.isRefreshingUrlDialogOpen) {
        var inputUrl by remember(state.refreshUrlCurrentAddress) { mutableStateOf("") }

        AlertDialog(
            onDismissRequest = { viewModel.closeRefreshUrlDialog() },
            containerColor = SurfaceCard,
            shape = RoundedCornerShape(14.dp),
            title = {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    Icon(Icons.Default.Refresh, contentDescription = null, tint = AccentSky, modifier = Modifier.size(20.dp))
                    Text(
                        text = strings.refreshUrl,
                        color = TextPrimary,
                        fontSize = 16.sp,
                        fontWeight = FontWeight.Bold,
                    )
                }
            },
            text = {
                Column(
                    modifier = Modifier.fillMaxWidth(),
                    verticalArrangement = Arrangement.spacedBy(10.dp),
                ) {
                    Text(
                        text = strings.refreshUrlDesc,
                        color = TextSecondary,
                        fontSize = 12.sp,
                        lineHeight = 16.sp,
                    )

                    if (state.refreshUrlCurrentAddress.isNotBlank()) {
                        Column(
                            modifier = Modifier
                                .fillMaxWidth()
                                .clip(RoundedCornerShape(8.dp))
                                .background(SurfaceCardAlt)
                                .padding(8.dp),
                            verticalArrangement = Arrangement.spacedBy(4.dp),
                        ) {
                            Text("Current Address:", color = TextMuted, fontSize = 10.sp, fontWeight = FontWeight.Bold)
                            SelectionContainer {
                                Text(
                                    text = state.refreshUrlCurrentAddress,
                                    color = TextSecondary,
                                    fontSize = 11.sp,
                                    maxLines = 2,
                                    overflow = TextOverflow.Ellipsis,
                                )
                            }
                        }
                    }

                    OutlinedTextField(
                        value = inputUrl,
                        onValueChange = { inputUrl = it },
                        modifier = Modifier.fillMaxWidth(),
                        placeholder = { Text("https://...", fontSize = 12.sp, color = TextMuted) },
                        singleLine = true,
                        colors = OutlinedTextFieldDefaults.colors(
                            focusedBorderColor = AccentSky,
                            unfocusedBorderColor = BorderSubtle,
                            focusedTextColor = TextPrimary,
                            unfocusedTextColor = TextPrimary,
                        ),
                        trailingIcon = {
                            IconButton(
                                onClick = {
                                    val clipboard = context.getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
                                    val clip = clipboard.primaryClip?.getItemAt(0)?.coerceToText(context)?.toString()?.trim()
                                    if (!clip.isNullOrBlank()) {
                                        inputUrl = clip
                                    }
                                }
                            ) {
                                Icon(Icons.Default.ContentPaste, contentDescription = "Paste", tint = AccentSky, modifier = Modifier.size(18.dp))
                            }
                        }
                    )

                    if (state.isProbingRefreshUrl) {
                        Row(
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(8.dp),
                        ) {
                            CircularProgressIndicator(modifier = Modifier.size(14.dp), strokeWidth = 2.dp, color = AccentSky)
                            Text("Probing URL and checking range support...", color = AccentSky, fontSize = 11.sp)
                        }
                    }

                    state.refreshUrlStatusMessage?.let { status ->
                        Text(
                            text = status,
                            color = if (status.startsWith("Probing")) AccentSky else ErrorRed,
                            fontSize = 11.sp,
                            fontWeight = FontWeight.Medium,
                        )
                    }
                }
            },
            confirmButton = {
                Button(
                    onClick = { viewModel.probeAndApplyRefreshUrl(inputUrl) },
                    enabled = inputUrl.isNotBlank() && !state.isProbingRefreshUrl,
                    colors = ButtonDefaults.buttonColors(containerColor = AccentIndigo),
                ) {
                    Text(strings.validateAndApply, color = Color.White, fontWeight = FontWeight.Bold)
                }
            },
            dismissButton = {
                TextButton(
                    onClick = { viewModel.closeRefreshUrlDialog() },
                ) {
                    Text(strings.close, color = TextSecondary)
                }
            },
        )
    }

    if (state.isSubscriptionsDialogOpen) {
        var newSubUrl by remember { mutableStateOf("") }
        var isAudioOnly by remember { mutableStateOf(false) }

        AlertDialog(
            onDismissRequest = { viewModel.toggleSubscriptionsDialog(false) },
            containerColor = SurfaceCard,
            shape = RoundedCornerShape(14.dp),
            title = {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text(
                        text = strings.subscriptionsTitle,
                        color = TextPrimary,
                        fontWeight = FontWeight.Bold,
                        fontSize = 17.sp,
                    )
                    IconButton(
                        onClick = { viewModel.syncSubscriptions() },
                        enabled = !state.isSyncingSubscriptions,
                    ) {
                        if (state.isSyncingSubscriptions) {
                            CircularProgressIndicator(
                                modifier = Modifier.size(18.dp),
                                strokeWidth = 2.dp,
                                color = AccentSky,
                            )
                        } else {
                            Icon(
                                Icons.Default.Refresh,
                                contentDescription = strings.syncAll,
                                tint = AccentSky,
                                modifier = Modifier.size(20.dp),
                            )
                        }
                    }
                }
            },
            text = {
                Column(
                    modifier = Modifier.fillMaxWidth(),
                    verticalArrangement = Arrangement.spacedBy(10.dp),
                ) {
                    OutlinedTextField(
                        value = newSubUrl,
                        onValueChange = { newSubUrl = it },
                        modifier = Modifier.fillMaxWidth(),
                        placeholder = { Text(strings.channelOrPlaylistPlaceholder, fontSize = 12.sp, color = TextMuted) },
                        singleLine = true,
                        colors = OutlinedTextFieldDefaults.colors(
                            focusedBorderColor = AccentSky,
                            unfocusedBorderColor = BorderSubtle,
                            focusedTextColor = TextPrimary,
                            unfocusedTextColor = TextPrimary,
                        ),
                    )

                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Row(
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(6.dp),
                        ) {
                            Switch(
                                checked = isAudioOnly,
                                onCheckedChange = { isAudioOnly = it },
                                colors = SwitchDefaults.colors(
                                    checkedThumbColor = Color.White,
                                    checkedTrackColor = AccentSky,
                                ),
                            )
                            Text(strings.audioMp3, color = TextSecondary, fontSize = 12.sp)
                        }

                        Button(
                            onClick = {
                                if (newSubUrl.isNotBlank()) {
                                    viewModel.addSubscription(newSubUrl, audioOnly = isAudioOnly)
                                    newSubUrl = ""
                                }
                            },
                            colors = ButtonDefaults.buttonColors(containerColor = AccentSky),
                            shape = RoundedCornerShape(8.dp),
                            contentPadding = PaddingValues(horizontal = 12.dp, vertical = 4.dp),
                        ) {
                            Text(strings.subscribe, color = Color.White, fontSize = 12.sp, fontWeight = FontWeight.Bold)
                        }
                    }

                    Box(modifier = Modifier.fillMaxWidth().height(0.5.dp).background(BorderSubtle))

                    if (state.subscriptions.isEmpty()) {
                        Text(
                            text = strings.noSubscriptionsYet,
                            color = TextMuted,
                            fontSize = 12.sp,
                            modifier = Modifier.padding(vertical = 12.dp),
                        )
                    } else {
                        LazyColumn(
                            modifier = Modifier
                                .fillMaxWidth()
                                .heightIn(max = 240.dp),
                            verticalArrangement = Arrangement.spacedBy(8.dp),
                        ) {
                            items(state.subscriptions, key = { it.id }) { sub ->
                                Surface(
                                    color = SurfaceCardAlt,
                                    shape = RoundedCornerShape(8.dp),
                                    border = BorderStroke(0.5.dp, BorderSubtle),
                                    modifier = Modifier.fillMaxWidth(),
                                ) {
                                    Row(
                                        modifier = Modifier
                                            .fillMaxWidth()
                                            .padding(horizontal = 10.dp, vertical = 8.dp),
                                        horizontalArrangement = Arrangement.SpaceBetween,
                                        verticalAlignment = Alignment.CenterVertically,
                                    ) {
                                        Column(modifier = Modifier.weight(1f)) {
                                            Text(
                                                text = sub.displayTitle,
                                                color = TextPrimary,
                                                fontWeight = FontWeight.SemiBold,
                                                fontSize = 13.sp,
                                                maxLines = 1,
                                                overflow = TextOverflow.Ellipsis,
                                            )
                                            Text(
                                                text = "${sub.preferenceSummary} • ${sub.lastSyncedSummary}",
                                                color = TextSecondary,
                                                fontSize = 11.sp,
                                            )
                                        }
                                        IconButton(
                                            onClick = { viewModel.removeSubscription(sub.id) },
                                            modifier = Modifier.size(24.dp),
                                        ) {
                                            Icon(
                                                Icons.Default.DeleteOutline,
                                                contentDescription = "Unsubscribe",
                                                tint = Color(0xFFEF4444),
                                                modifier = Modifier.size(16.dp),
                                            )
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            },
            confirmButton = {
                TextButton(onClick = { viewModel.toggleSubscriptionsDialog(false) }) {
                    Text(strings.close, color = AccentSky, fontWeight = FontWeight.Bold)
                }
            },
        )
    }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun DownloadTab(
    state: MainUiState,
    viewModel: MainViewModel,
    context: Context,
) {
    val strings = LocalAppStrings.current
    val scrollState = rememberScrollState()

    val isProfileMode = remember(state.urlInput, state.metadata) {
        viewModel.isProfileUrl(state.urlInput) || state.metadata?.isProfileMode == true
    }
    val isValidUrl = remember(state.urlInput) {
        viewModel.isValidUrl(state.urlInput)
    }
    val showVideoOptions = isValidUrl && !isProfileMode && state.metadata != null && !state.metadata.isProfileMode

    Column(
        modifier = Modifier
            .fillMaxSize()
            .verticalScroll(scrollState)
            .padding(14.dp),
        verticalArrangement = Arrangement.spacedBy(14.dp),
    ) {
        // 1. URL Input Card
        Card(
            colors = CardDefaults.cardColors(containerColor = SurfaceCard),
            shape = RoundedCornerShape(12.dp),
        ) {
            Column(
                modifier = Modifier.padding(14.dp),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                InfoLabel(
                    title = strings.mediaUrl,
                    explanation = "Paste any video, audio, reel, or playlist URL from 1,000+ supported sites (YouTube, Instagram, TikTok, Facebook, X/Twitter, SoundCloud, Vimeo, Reddit, Twitch, etc.). You can also Share directly from other apps!",
                    color = TextPrimary,
                    fontWeight = FontWeight.SemiBold,
                    fontSize = 14.sp,
                )

                OutlinedTextField(
                    value = state.urlInput,
                    onValueChange = { viewModel.onUrlChanged(it) },
                    placeholder = { Text(strings.urlPlaceholder, color = TextMuted, fontSize = 13.sp) },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                    trailingIcon = {
                        if (state.urlInput.isNotEmpty()) {
                            IconButton(onClick = { viewModel.onUrlChanged("") }) {
                                Icon(Icons.Default.Close, contentDescription = "Clear", tint = TextSecondary)
                            }
                        }
                    },
                    colors = OutlinedTextFieldDefaults.colors(
                        focusedBorderColor = AccentIndigo,
                        unfocusedBorderColor = BorderSubtle,
                        focusedTextColor = TextPrimary,
                        unfocusedTextColor = TextPrimary,
                    ),
                )

                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    OutlinedButton(
                        onClick = {
                            val clipboard = context.getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
                            val text = clipboard.primaryClip?.getItemAt(0)?.coerceToText(context)?.toString()?.trim()
                            if (!text.isNullOrBlank()) {
                                viewModel.onUrlChanged(text, immediate = true)
                            }
                        },
                        modifier = Modifier.weight(1f),
                        border = BorderStroke(1.dp, BorderSubtle),
                    ) {
                        Icon(Icons.Default.ContentPaste, contentDescription = null, modifier = Modifier.size(16.dp), tint = TextSecondary)
                        Spacer(Modifier.width(6.dp))
                        Text(strings.paste, color = TextPrimary, fontSize = 13.sp)
                    }

                    val isSearchQueryMode = !isValidUrl && state.urlInput.trim().length >= 2
                    Button(
                        onClick = {
                            if (isSearchQueryMode) {
                                viewModel.searchYoutube()
                            } else {
                                viewModel.inspectStreams()
                            }
                        },
                        enabled = state.urlInput.isNotBlank() && state.engineStatus == EngineStatus.READY && !state.isInspectingStreams && !state.isSearchingYoutube && !state.isDownloading,
                        modifier = Modifier.weight(1.3f),
                        colors = ButtonDefaults.buttonColors(
                            containerColor = if (isSearchQueryMode) Color(0xFF1D4ED8) else Color(0xFF374151),
                        ),
                    ) {
                        if (state.isInspectingStreams || state.isSearchingYoutube) {
                            CircularProgressIndicator(
                                modifier = Modifier.size(15.dp),
                                strokeWidth = 2.dp,
                                color = AccentSky,
                            )
                            Spacer(Modifier.width(6.dp))
                            Text(
                                if (state.isSearchingYoutube) "Searching..." else strings.inspecting,
                                fontSize = 13.sp,
                                color = Color.White,
                            )
                        } else {
                            Icon(Icons.Default.Search, contentDescription = null, modifier = Modifier.size(16.dp), tint = AccentSky)
                            Spacer(Modifier.width(6.dp))
                            Text(
                                if (isSearchQueryMode) "Search YouTube" else strings.inspectStreams,
                                fontSize = 13.sp,
                                color = Color.White,
                            )
                        }
                    }
                    InfoIconButton(
                        title = "Paste, Search & Inspect",
                        explanation = "• Paste: Loads a copied URL or magnet link from your clipboard.\n• Search YouTube (for text): Searches YouTube directly inside the app.\n• Inspect Streams (for URLs): Reveals every video resolution, audio stream, codec, and profile image without downloading.",
                    )
                }

                // Live Autosuggest Chips for text search queries
                if (state.suggestions.isNotEmpty()) {
                    LazyRow(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.spacedBy(6.dp),
                    ) {
                        items(state.suggestions) { suggestion ->
                            Surface(
                                color = Color(0xFF1E293B),
                                border = BorderStroke(1.dp, Color(0xFF334155)),
                                shape = RoundedCornerShape(16.dp),
                                modifier = Modifier.clickable { viewModel.searchYoutube(suggestion) },
                            ) {
                                Text(
                                    text = suggestion,
                                    color = Color(0xFFE2E8F0),
                                    fontSize = 12.sp,
                                    modifier = Modifier.padding(horizontal = 10.dp, vertical = 6.dp),
                                )
                            }
                        }
                    }
                }

                // YouTube Search Results Card
                if (state.searchResults.isNotEmpty()) {
                    Surface(
                        color = Color(0xFF141824),
                        border = BorderStroke(1.dp, AccentIndigo),
                        shape = RoundedCornerShape(10.dp),
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Column(
                            modifier = Modifier.padding(10.dp),
                            verticalArrangement = Arrangement.spacedBy(8.dp),
                        ) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Text(
                                    "YouTube Results (${state.searchResults.size})",
                                    color = TextPrimary,
                                    fontWeight = FontWeight.SemiBold,
                                    fontSize = 13.sp,
                                )
                                IconButton(
                                    onClick = { viewModel.dismissSearchResults() },
                                    modifier = Modifier.size(24.dp),
                                ) {
                                    Icon(Icons.Default.Close, contentDescription = "Close", tint = TextSecondary, modifier = Modifier.size(16.dp))
                                }
                            }
                            state.searchResults.take(6).forEach { item ->
                                Surface(
                                    color = Color(0xFF1E2433),
                                    shape = RoundedCornerShape(8.dp),
                                    modifier = Modifier
                                        .fillMaxWidth()
                                        .clickable { viewModel.selectSearchResult(item) },
                                ) {
                                    Row(
                                        modifier = Modifier.padding(horizontal = 10.dp, vertical = 8.dp),
                                        verticalAlignment = Alignment.CenterVertically,
                                    ) {
                                        Column(modifier = Modifier.weight(1f)) {
                                            Text(
                                                text = item.title,
                                                color = TextPrimary,
                                                fontSize = 12.sp,
                                                fontWeight = FontWeight.Medium,
                                                maxLines = 1,
                                                overflow = TextOverflow.Ellipsis,
                                            )
                                            val meta = listOfNotNull(
                                                item.uploader.takeIf { it.isNotBlank() },
                                                item.durationString,
                                            ).joinToString(" • ")
                                            if (meta.isNotBlank()) {
                                                Text(
                                                    text = meta,
                                                    color = TextSecondary,
                                                    fontSize = 11.sp,
                                                    maxLines = 1,
                                                    overflow = TextOverflow.Ellipsis,
                                                )
                                            }
                                        }
                                        Spacer(Modifier.width(8.dp))
                                        Text(strings.select, color = AccentSky, fontSize = 12.sp, fontWeight = FontWeight.SemiBold)
                                    }
                                }
                            }
                        }
                    }
                }

                // Sniff Page Media Button & Discovered Streams Card
                if (isValidUrl) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        OutlinedButton(
                            onClick = { viewModel.sniffPage() },
                            enabled = !state.isSniffingPage && !state.isDownloading,
                            modifier = Modifier.weight(1f),
                            border = BorderStroke(1.dp, Color(0xFF0F766E)),
                        ) {
                            if (state.isSniffingPage) {
                                CircularProgressIndicator(modifier = Modifier.size(14.dp), strokeWidth = 2.dp, color = AccentSky)
                                Spacer(Modifier.width(6.dp))
                                Text(strings.sniffingPageMedia, color = TextPrimary, fontSize = 12.sp)
                            } else {
                                Text(strings.sniffEmbeddedMedia, color = AccentSky, fontSize = 12.sp)
                            }
                        }
                        InfoIconButton(
                            title = "Sniff Embedded Media",
                            explanation = "Scans any webpage's HTML source for embedded MP4/WebM files, HLS (.m3u8), and DASH (.mpd) streams that may not have a standard player button.",
                        )
                    }
                }

                if (state.sniffedMedia.isNotEmpty()) {
                    Surface(
                        color = Color(0xFF111C1D),
                        border = BorderStroke(1.dp, Color(0xFF14B8A6)),
                        shape = RoundedCornerShape(10.dp),
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Column(
                            modifier = Modifier.padding(10.dp),
                            verticalArrangement = Arrangement.spacedBy(6.dp),
                        ) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Text(
                                    "Discovered Page Media (${state.sniffedMedia.size})",
                                    color = Color(0xFFCCFBF1),
                                    fontWeight = FontWeight.SemiBold,
                                    fontSize = 13.sp,
                                )
                                IconButton(
                                    onClick = { viewModel.dismissSniffedMedia() },
                                    modifier = Modifier.size(24.dp),
                                ) {
                                    Icon(Icons.Default.Close, contentDescription = "Close", tint = TextSecondary, modifier = Modifier.size(16.dp))
                                }
                            }
                            state.sniffedMedia.take(6).forEach { item ->
                                Surface(
                                    color = Color(0xFF1A2829),
                                    shape = RoundedCornerShape(8.dp),
                                    modifier = Modifier
                                        .fillMaxWidth()
                                        .clickable { viewModel.selectSniffedMedia(item) },
                                ) {
                                    Row(
                                        modifier = Modifier.padding(horizontal = 10.dp, vertical = 7.dp),
                                        verticalAlignment = Alignment.CenterVertically,
                                    ) {
                                        Text(
                                            text = "[${item.mediaType}]",
                                            color = Color(0xFF2DD4BF),
                                            fontSize = 11.sp,
                                            fontWeight = FontWeight.Bold,
                                        )
                                        Spacer(Modifier.width(6.dp))
                                        Text(
                                            text = item.url,
                                            color = TextPrimary,
                                            fontSize = 11.sp,
                                            maxLines = 1,
                                            overflow = TextOverflow.Ellipsis,
                                            modifier = Modifier.weight(1f),
                                        )
                                        Spacer(Modifier.width(6.dp))
                                        Text(strings.load, color = AccentSky, fontSize = 12.sp, fontWeight = FontWeight.SemiBold)
                                    }
                                }
                            }
                        }
                    }
                }

                // Smart Clipboard Suggestion Banner
                val clipUrl = state.detectedClipboardUrl
                if (!clipUrl.isNullOrBlank()) {
                    Surface(
                        color = Color(0xFF162032),
                        border = BorderStroke(1.dp, AccentSky),
                        shape = RoundedCornerShape(8.dp),
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(horizontal = 10.dp, vertical = 6.dp),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(8.dp),
                        ) {
                            Text(
                                text = "Copied link: $clipUrl",
                                color = Color(0xFFBAE6FD),
                                fontSize = 11.sp,
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis,
                                modifier = Modifier.weight(1f),
                            )
                            TextButton(
                                onClick = { viewModel.acceptClipboardUrl() },
                                contentPadding = PaddingValues(horizontal = 8.dp, vertical = 2.dp),
                            ) {
                                Text(strings.load, color = AccentSky, fontWeight = FontWeight.Bold, fontSize = 12.sp)
                            }
                            IconButton(
                                onClick = { viewModel.dismissClipboardUrl() },
                                modifier = Modifier.size(22.dp),
                            ) {
                                Icon(Icons.Default.Close, contentDescription = "Dismiss", tint = TextSecondary, modifier = Modifier.size(14.dp))
                            }
                        }
                    }
                }
            }
        }

        // 2. Metadata & Thumbnail Preview Card
        if (state.isFetchingMetadata || state.metadata != null) {
            Card(
                colors = CardDefaults.cardColors(containerColor = SurfaceCardAlt),
                border = BorderStroke(1.dp, AccentBlue),
                shape = RoundedCornerShape(12.dp),
            ) {
                Column(modifier = Modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.spacedBy(12.dp),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        // Thumbnail box with spinner & duration badge
                        Box(
                            modifier = Modifier
                                .width(128.dp)
                                .height(74.dp)
                                .clip(RoundedCornerShape(8.dp))
                                .background(TerminalBg),
                            contentAlignment = Alignment.Center,
                        ) {
                            val thumb = state.metadata?.thumbnailUrl
                            if (!thumb.isNullOrBlank()) {
                                SubcomposeAsyncImage(
                                    model = thumb,
                                    contentDescription = "Video thumbnail",
                                    contentScale = ContentScale.Crop,
                                    modifier = Modifier.fillMaxSize(),
                                    loading = {
                                        Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
                                            CircularProgressIndicator(
                                                modifier = Modifier.size(22.dp),
                                                strokeWidth = 2.dp,
                                                color = AccentSky,
                                            )
                                        }
                                    },
                                )
                            } else if (state.isFetchingMetadata) {
                                CircularProgressIndicator(
                                    modifier = Modifier.size(22.dp),
                                    strokeWidth = 2.dp,
                                    color = AccentSky,
                                )
                            }

                            val dur = state.metadata?.durationFormatted.orEmpty()
                            if (dur.isNotEmpty()) {
                                Box(
                                    modifier = Modifier
                                        .align(Alignment.BottomEnd)
                                        .padding(4.dp)
                                        .clip(RoundedCornerShape(4.dp))
                                        .background(Color(0xDD000000))
                                        .padding(horizontal = 5.dp, vertical = 2.dp),
                                ) {
                                    Text(dur, color = Color.White, fontSize = 10.sp, fontWeight = FontWeight.Bold)
                                }
                            }
                        }

                        // Metadata text
                        Column(
                            modifier = Modifier.weight(1f),
                            verticalArrangement = Arrangement.spacedBy(4.dp),
                        ) {
                            Row(
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.spacedBy(6.dp),
                            ) {
                                Box(
                                    modifier = Modifier
                                        .clip(RoundedCornerShape(4.dp))
                                        .background(AccentBlue)
                                        .padding(horizontal = 6.dp, vertical = 2.dp),
                                ) {
                                    Text(
                                        text = state.metadata?.platform ?: state.preliminaryPlatform.ifEmpty { "MEDIA" },
                                        color = Color.White,
                                        fontSize = 9.sp,
                                        fontWeight = FontWeight.Bold,
                                    )
                                }
                                if (state.isFetchingMetadata) {
                                    Text(strings.loadingDetails, color = TextSecondary, fontSize = 11.sp)
                                }
                            }

                            Text(
                                text = state.metadata?.title ?: "Fetching media details...",
                                color = TextPrimary,
                                fontWeight = FontWeight.Bold,
                                fontSize = 14.sp,
                                maxLines = 2,
                                overflow = TextOverflow.Ellipsis,
                            )

                            Row(
                                horizontalArrangement = Arrangement.spacedBy(10.dp),
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                val uploader = state.metadata?.uploader.orEmpty()
                                if (uploader.isNotEmpty()) {
                                    Row(
                                        verticalAlignment = Alignment.CenterVertically,
                                        horizontalArrangement = Arrangement.spacedBy(3.dp),
                                    ) {
                                        Icon(Icons.Default.Person, contentDescription = null, modifier = Modifier.size(12.dp), tint = TextSecondary)
                                        Text(
                                            uploader,
                                            color = TextSecondary,
                                            fontSize = 11.sp,
                                            maxLines = 1,
                                            overflow = TextOverflow.Ellipsis,
                                        )
                                    }
                                }
                                val views = state.metadata?.viewCountFormatted.orEmpty()
                                if (views.isNotEmpty()) {
                                    Row(
                                        verticalAlignment = Alignment.CenterVertically,
                                        horizontalArrangement = Arrangement.spacedBy(3.dp),
                                    ) {
                                        Icon(Icons.Default.Visibility, contentDescription = null, modifier = Modifier.size(12.dp), tint = TextMuted)
                                        Text(views, color = TextMuted, fontSize = 11.sp)
                                    }
                                }
                                val estSize = state.metadata?.estimateSize(state.options.quality, state.options.codec)
                                if (!estSize.isNullOrBlank()) {
                                    Row(
                                        verticalAlignment = Alignment.CenterVertically,
                                        horizontalArrangement = Arrangement.spacedBy(3.dp),
                                    ) {
                                        Icon(Icons.Default.Download, contentDescription = null, modifier = Modifier.size(12.dp), tint = AccentSky)
                                        Text(
                                            text = "${strings.estimatedSize}: $estSize",
                                            color = AccentSky,
                                            fontSize = 11.sp,
                                            fontWeight = FontWeight.SemiBold,
                                        )
                                    }
                                }
                            }
                        }
                    }

                    if (state.isFetchingMetadata) {
                        LinearProgressIndicator(
                            modifier = Modifier
                                .fillMaxWidth()
                                .height(3.dp)
                                .clip(RoundedCornerShape(2.dp)),
                            color = AccentSky,
                            trackColor = BorderSubtle,
                        )
                    }
                }
            }
        }

        // 2.5 Cookies & Account Login Card
        var showWebLoginDialog by remember { mutableStateOf(false) }
        val cookiesPickerLauncher = rememberLauncherForActivityResult(
            contract = ActivityResultContracts.OpenDocument(),
        ) { uri ->
            if (uri != null) {
                viewModel.importCookiesFromUri(uri)
            }
        }
        val hasCookies = !state.options.cookiesFilePath.isNullOrBlank()

        Card(
            colors = CardDefaults.cardColors(containerColor = SurfaceCard),
            shape = RoundedCornerShape(12.dp),
        ) {
            Column(
                modifier = Modifier.padding(14.dp),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Column(modifier = Modifier.weight(1f)) {
                        InfoLabel(
                            title = strings.cookiesTitle,
                            explanation = "Sign in directly via the built-in WebView (Instagram, YouTube, TikTok, X, Facebook) or import a Netscape cookies.txt file to unlock login-gated Reels, private stories, and age-restricted videos.",
                            color = TextPrimary,
                            fontSize = 13.sp,
                        )
                        Text(
                            text = if (hasCookies) "Active: session cookies saved" else "Not configured (anonymous)",
                            color = if (hasCookies) SuccessGreen else TextMuted,
                            fontSize = 11.sp,
                        )
                    }
                    if (hasCookies) {
                        IconButton(
                            onClick = { viewModel.clearCookiesFile() },
                            modifier = Modifier.size(30.dp),
                        ) {
                            Icon(Icons.Default.Close, contentDescription = "Clear Cookies", tint = ErrorRed, modifier = Modifier.size(16.dp))
                        }
                    }
                }

                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    Button(
                        onClick = { showWebLoginDialog = true },
                        modifier = Modifier.weight(1f),
                        contentPadding = PaddingValues(horizontal = 10.dp, vertical = 6.dp),
                        colors = ButtonDefaults.buttonColors(containerColor = AccentIndigo),
                    ) {
                        Text(strings.webLogin, fontSize = 12.sp, color = Color.White, fontWeight = FontWeight.SemiBold)
                    }
                    OutlinedButton(
                        onClick = { cookiesPickerLauncher.launch(arrayOf("text/plain", "*/*")) },
                        modifier = Modifier.weight(1f),
                        contentPadding = PaddingValues(horizontal = 10.dp, vertical = 6.dp),
                        border = BorderStroke(1.dp, BorderSubtle),
                    ) {
                        Text(if (hasCookies) strings.replaceFile else strings.importCookies, fontSize = 12.sp, color = AccentSky)
                    }
                }
            }
        }

        if (showWebLoginDialog) {
            WebViewCookieLoginDialog(
                onDismiss = { showWebLoginDialog = false },
                onCookiesSaved = { lines, siteLabel ->
                    showWebLoginDialog = false
                    viewModel.saveWebViewCookies(lines, siteLabel)
                },
            )
        }

        // 3. Download Options Card (Shown only for valid video links after metadata is fetched)
        if (showVideoOptions) {
            Card(
                colors = CardDefaults.cardColors(containerColor = SurfaceCard),
                shape = RoundedCornerShape(12.dp),
            ) {
                Column(
                    modifier = Modifier.padding(14.dp),
                    verticalArrangement = Arrangement.spacedBy(12.dp),
                ) {
                    Text(strings.downloadOptions, fontWeight = FontWeight.SemiBold, fontSize = 14.sp, color = TextPrimary)

                    val supportedQualities = remember(state.metadata) {
                        state.metadata?.getSupportedQualities() ?: QualityOption.entries
                    }
                    val supportedCodecs = remember(state.metadata) {
                        state.metadata?.getSupportedCodecs() ?: CodecOption.entries
                    }

                    // Quality Dropdown
                    var qualityExpanded by remember { mutableStateOf(false) }
                    Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                        InfoLabel(
                            title = strings.quality,
                            explanation = "Select the target video resolution from the available streams for this video, or Audio Only (MP3). 'Best Available' automatically downloads the highest resolution available.",
                        )
                        ExposedDropdownMenuBox(
                            expanded = qualityExpanded,
                            onExpandedChange = { qualityExpanded = !qualityExpanded },
                        ) {
                            OutlinedTextField(
                                value = state.options.quality.label,
                                onValueChange = {},
                                readOnly = true,
                                trailingIcon = { ExposedDropdownMenuDefaults.TrailingIcon(expanded = qualityExpanded) },
                                modifier = Modifier
                                    .menuAnchor(MenuAnchorType.PrimaryNotEditable)
                                    .fillMaxWidth(),
                                colors = OutlinedTextFieldDefaults.colors(
                                    focusedBorderColor = AccentIndigo,
                                    unfocusedBorderColor = BorderSubtle,
                                    focusedTextColor = TextPrimary,
                                    unfocusedTextColor = TextPrimary,
                                ),
                            )
                            ExposedDropdownMenu(
                                expanded = qualityExpanded,
                                onDismissRequest = { qualityExpanded = false },
                            ) {
                                supportedQualities.forEach { q ->
                                    DropdownMenuItem(
                                        text = { Text(q.label) },
                                        onClick = {
                                            viewModel.updateQuality(q)
                                            qualityExpanded = false
                                        },
                                    )
                                }
                            }
                        }
                    }

                    if (state.options.quality == QualityOption.AUDIO_MP3) {
                        // Audio Format Dropdown
                        var audioFmtExpanded by remember { mutableStateOf(false) }
                        Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                            InfoLabel(
                                title = strings.audioFormat,
                                explanation = "Choose target audio container/encoding:\n• MP3: Universal compatibility (320kbps).\n• M4A: High quality AAC (Apple devices).\n• FLAC: Pure lossless compression.\n• WAV: Raw uncompressed PCM.\n• OPUS: Ultra-efficient modern audio.",
                            )
                            ExposedDropdownMenuBox(
                                expanded = audioFmtExpanded,
                                onExpandedChange = { audioFmtExpanded = !audioFmtExpanded },
                            ) {
                                OutlinedTextField(
                                    value = state.options.audioFormat.label,
                                    onValueChange = {},
                                    readOnly = true,
                                    trailingIcon = { ExposedDropdownMenuDefaults.TrailingIcon(expanded = audioFmtExpanded) },
                                    modifier = Modifier
                                        .menuAnchor(MenuAnchorType.PrimaryNotEditable)
                                        .fillMaxWidth(),
                                    colors = OutlinedTextFieldDefaults.colors(
                                        focusedBorderColor = AccentIndigo,
                                        unfocusedBorderColor = BorderSubtle,
                                        focusedTextColor = TextPrimary,
                                        unfocusedTextColor = TextPrimary,
                                    ),
                                )
                                ExposedDropdownMenu(
                                    expanded = audioFmtExpanded,
                                    onDismissRequest = { audioFmtExpanded = false },
                                ) {
                                    com.universaldownloader.app.model.AudioFormatOption.entries.forEach { af ->
                                        DropdownMenuItem(
                                            text = { Text(af.label) },
                                            onClick = {
                                                viewModel.updateAudioFormat(af)
                                                audioFmtExpanded = false
                                            },
                                        )
                                    }
                                }
                            }
                        }
                    } else {
                        // Codec Dropdown
                        var codecExpanded by remember { mutableStateOf(false) }
                        Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                            InfoLabel(
                                title = "Codec Preference",
                                explanation = "Video compression codec available for this video:\n• Auto: Platform default stream.\n• H.264 / AVC1: Maximum compatibility on all phones, TVs, and players.\n• VP9: High efficiency for 2K/4K.\n• AV1: Next-gen ultra compression.",
                            )
                            ExposedDropdownMenuBox(
                                expanded = codecExpanded,
                                onExpandedChange = { codecExpanded = !codecExpanded },
                            ) {
                                OutlinedTextField(
                                    value = state.options.codec.label,
                                    onValueChange = {},
                                    readOnly = true,
                                    trailingIcon = { ExposedDropdownMenuDefaults.TrailingIcon(expanded = codecExpanded) },
                                    modifier = Modifier
                                        .menuAnchor(MenuAnchorType.PrimaryNotEditable)
                                        .fillMaxWidth(),
                                    colors = OutlinedTextFieldDefaults.colors(
                                        focusedBorderColor = AccentIndigo,
                                        unfocusedBorderColor = BorderSubtle,
                                        focusedTextColor = TextPrimary,
                                        unfocusedTextColor = TextPrimary,
                                    ),
                                )
                                ExposedDropdownMenu(
                                    expanded = codecExpanded,
                                    onDismissRequest = { codecExpanded = false },
                                ) {
                                    supportedCodecs.forEach { c ->
                                        DropdownMenuItem(
                                            text = { Text(c.label) },
                                            onClick = {
                                                viewModel.updateCodec(c)
                                                codecExpanded = false
                                            },
                                        )
                                    }
                                }
                            }
                        }

                        // Video Container Dropdown
                        var containerExpanded by remember { mutableStateOf(false) }
                        Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                            InfoLabel(
                                title = strings.videoContainer,
                                explanation = "Output container format:\n• MP4: Universal playback everywhere.\n• MKV: Matroska flexible container supporting all audio/subtitle tracks.\n• WEBM: Open web container.",
                            )
                            ExposedDropdownMenuBox(
                                expanded = containerExpanded,
                                onExpandedChange = { containerExpanded = !containerExpanded },
                            ) {
                                OutlinedTextField(
                                    value = state.options.videoContainer.label,
                                    onValueChange = {},
                                    readOnly = true,
                                    trailingIcon = { ExposedDropdownMenuDefaults.TrailingIcon(expanded = containerExpanded) },
                                    modifier = Modifier
                                        .menuAnchor(MenuAnchorType.PrimaryNotEditable)
                                        .fillMaxWidth(),
                                    colors = OutlinedTextFieldDefaults.colors(
                                        focusedBorderColor = AccentIndigo,
                                        unfocusedBorderColor = BorderSubtle,
                                        focusedTextColor = TextPrimary,
                                        unfocusedTextColor = TextPrimary,
                                    ),
                                )
                                ExposedDropdownMenu(
                                    expanded = containerExpanded,
                                    onDismissRequest = { containerExpanded = false },
                                ) {
                                    com.universaldownloader.app.model.VideoContainerOption.entries.forEach { vc ->
                                        DropdownMenuItem(
                                            text = { Text(vc.label) },
                                            onClick = {
                                                viewModel.updateVideoContainer(vc)
                                                containerExpanded = false
                                            },
                                        )
                                    }
                                }
                            }
                        }
                    }

                // Concurrent Fragments Slider
                Column {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        InfoLabel(
                            title = "Fragments",
                            explanation = "Number of concurrent stream chunks downloaded in parallel for DASH/HLS streams (1 to 16). Higher values accelerate downloads on fast Wi-Fi/5G connections.",
                        )
                        Text(
                            text = "${state.options.concurrentFragments}x",
                            color = AccentSky,
                            fontWeight = FontWeight.Bold,
                            fontSize = 13.sp,
                        )
                    }
                    Slider(
                        value = state.options.concurrentFragments.toFloat(),
                        onValueChange = { viewModel.updateFragments(it.toInt()) },
                        valueRange = 1f..16f,
                        steps = 14,
                        colors = SliderDefaults.colors(
                            thumbColor = AccentIndigo,
                            activeTrackColor = AccentIndigo,
                        ),
                    )
                }

                // Download Speed Limit Dropdown
                var speedExpanded by remember { mutableStateOf(false) }
                val speedOptions = listOf(
                    "" to strings.unlimited,
                    "500K" to "500 KB/s",
                    "1M" to "1 MB/s",
                    "2M" to "2 MB/s",
                    "5M" to "5 MB/s",
                    "10M" to "10 MB/s",
                    "20M" to "20 MB/s",
                )
                val currentSpeedLabel = speedOptions.firstOrNull { it.first == state.options.speedLimit }?.second ?: strings.unlimited

                ExposedDropdownMenuBox(
                    expanded = speedExpanded,
                    onExpandedChange = { speedExpanded = !speedExpanded },
                ) {
                    OutlinedTextField(
                        value = currentSpeedLabel,
                        onValueChange = {},
                        readOnly = true,
                        label = { Text(strings.speedLimit) },
                        trailingIcon = { ExposedDropdownMenuDefaults.TrailingIcon(expanded = speedExpanded) },
                        modifier = Modifier
                            .menuAnchor(MenuAnchorType.PrimaryNotEditable)
                            .fillMaxWidth(),
                        colors = OutlinedTextFieldDefaults.colors(
                            focusedBorderColor = AccentIndigo,
                            unfocusedBorderColor = BorderSubtle,
                            focusedTextColor = TextPrimary,
                            unfocusedTextColor = TextPrimary,
                        ),
                    )
                    ExposedDropdownMenu(
                        expanded = speedExpanded,
                        onDismissRequest = { speedExpanded = false },
                    ) {
                        speedOptions.forEach { (value, label) ->
                            DropdownMenuItem(
                                text = { Text(label) },
                                onClick = {
                                    viewModel.updateSpeedLimit(value)
                                    speedExpanded = false
                                },
                            )
                        }
                    }
                }

                // Toggles with Info Icons
                OptionSwitchRow(
                    title = strings.embedMetadata,
                    explanation = "Embeds title, artist/uploader, date, description, and chapters directly into the media file's tags (ID3 / MP4 atoms).",
                    checked = state.options.embedMetadata,
                    onCheckedChange = viewModel::updateEmbedMetadata,
                )
                OptionSwitchRow(
                    title = strings.keepMetadataFile,
                    explanation = "Keep the raw JSON metadata file (.info.json) saved alongside the media file instead of deleting it after download completes.",
                    checked = state.options.keepMetadataFile,
                    onCheckedChange = viewModel::updateKeepMetadataFile,
                )
                OptionSwitchRow(
                    title = strings.embedCoverArt,
                    explanation = "Embeds the high-resolution source thumbnail directly into the downloaded video or MP3 as album artwork.",
                    checked = state.options.embedThumbnail,
                    onCheckedChange = viewModel::updateEmbedThumbnail,
                )
                OptionSwitchRow(
                    title = strings.embedSubtitles,
                    explanation = "Embeds available subtitle tracks directly into video files using FFmpeg without burning them into the picture.",
                    checked = state.options.embedSubs,
                    onCheckedChange = viewModel::updateEmbedSubs,
                )
                OptionSwitchRow(
                    title = strings.saveThumbnailFile,
                    explanation = "Saves the original thumbnail image alongside the downloaded video/audio inside Downloads/UniversalDownloader.",
                    checked = state.options.writeThumbnail,
                    onCheckedChange = viewModel::updateWriteThumbnail,
                )
                OptionSwitchRow(
                    title = strings.normalizeAudio,
                    explanation = "Normalizes audio loudness to -14 LUFS (EBU R128 broadcast standard) via FFmpeg loudnorm filter to prevent jarring volume jumps.",
                    checked = state.options.normalizeAudio,
                    onCheckedChange = viewModel::updateNormalizeAudio,
                )

                OptionSwitchRow(
                    title = "Download Specific Clip (Player Slider)",
                    explanation = "Enable Clip Mode to preview the video inline and drag Start & End handles on a player timeline slider instead of downloading the full video.",
                    checked = state.isClipMode,
                    onCheckedChange = viewModel::setClipMode,
                )

                if (state.isClipMode) {
                    val clipCtx = LocalContext.current
                    val totalDurSec = (state.metadata?.durationSeconds ?: 0L).coerceAtLeast(1L)
                    val totalDurF = totalDurSec.toFloat()
                    val parsedStart = MainViewModel.parseClipClockSeconds(state.options.startTime) ?: 0L
                    val parsedEnd = MainViewModel.parseClipClockSeconds(state.options.endTime) ?: totalDurSec
                    val safeStartSec = parsedStart.coerceIn(0L, totalDurSec)
                    val safeEndSec = parsedEnd.coerceIn(safeStartSec, totalDurSec)

                    val previewStreams = remember(state.metadata, state.streams, state.selectedClipPreviewQuality) {
                        viewModel.getBestClipPreviewStreams()
                    }
                    val previewUrl = previewStreams.videoUrl
                    val previewAudioUrl = previewStreams.audioUrl
                    val qualityOptions = remember(state.metadata, state.streams) {
                        viewModel.getAvailableClipPreviewQualities()
                    }
                    val speedOptions = remember { listOf(0.5f, 0.75f, 1.0f, 1.25f, 1.5f, 2.0f) }
                    var qualityMenuOpen by remember { mutableStateOf(false) }
                    var fsQualityMenuOpen by remember { mutableStateOf(false) }
                    var isClipPlaying by remember { mutableStateOf(false) }
                    var isClipFrameBusy by remember { mutableStateOf(false) }
                    var isClipMuted by remember { mutableStateOf(false) }
                    var isClipLoop by remember { mutableStateOf(false) }
                    var playbackSpeed by remember { mutableStateOf(1.0f) }
                    var clipHudToast by remember { mutableStateOf<String?>(null) }
                    var toastSeq by remember { mutableStateOf(0) }
                    var isClipFullscreen by remember { mutableStateOf(false) }
                    var playheadSec by remember(state.urlInput, state.metadata?.title) { mutableStateOf(safeStartSec) }

                    val showClipToast: (String) -> Unit = { msg ->
                        clipHudToast = msg
                        toastSeq++
                    }

                    LaunchedEffect(toastSeq) {
                        if (clipHudToast != null) {
                            delay(1300L)
                            clipHudToast = null
                        }
                    }

                    val exoPlayer = remember {
                        ExoPlayer.Builder(clipCtx).build().apply {
                            volume = 1f
                        }
                    }

                    DisposableEffect(exoPlayer) {
                        val listener = object : Player.Listener {
                            override fun onPlaybackStateChanged(playbackState: Int) {
                                isClipFrameBusy = playbackState == Player.STATE_BUFFERING
                                if (playbackState == Player.STATE_ENDED) {
                                    if (isClipLoop) {
                                        exoPlayer.seekTo((safeStartSec * 1000L).coerceAtLeast(0L))
                                        exoPlayer.playWhenReady = true
                                    } else {
                                        exoPlayer.pause()
                                        exoPlayer.seekTo((safeStartSec * 1000L).coerceAtLeast(0L))
                                        isClipPlaying = false
                                        playheadSec = safeStartSec
                                    }
                                }
                            }

                            override fun onIsPlayingChanged(isPlaying: Boolean) {
                                isClipPlaying = isPlaying
                            }

                            override fun onPlayerError(error: PlaybackException) {
                                isClipFrameBusy = false
                                isClipPlaying = false
                            }
                        }
                        exoPlayer.addListener(listener)
                        onDispose {
                            exoPlayer.removeListener(listener)
                            exoPlayer.release()
                        }
                    }

                    LaunchedEffect(previewUrl, previewAudioUrl) {
                        if (!previewUrl.isNullOrBlank()) {
                            isClipFrameBusy = true
                            val resumeMs = (playheadSec * 1000L).coerceIn(0L, totalDurSec * 1000L)
                            val source = createMediaSourceForClipPreview(clipCtx, previewUrl, previewAudioUrl)
                            exoPlayer.setMediaSource(source)
                            exoPlayer.setPlaybackSpeed(playbackSpeed)
                            exoPlayer.seekTo(resumeMs)
                            exoPlayer.prepare()
                            exoPlayer.playWhenReady = isClipPlaying
                        } else {
                            exoPlayer.stop()
                            exoPlayer.clearMediaItems()
                            isClipFrameBusy = false
                            isClipPlaying = false
                        }
                    }

                    val applyClipMute: (Boolean) -> Unit = { muted ->
                        isClipMuted = muted
                        exoPlayer.volume = if (muted) 0f else 1f
                        showClipToast(if (muted) "Muted" else "Unmuted")
                    }

                    val applyPlaybackSpeed: (Float) -> Unit = { nextSpeed ->
                        val clamped = nextSpeed.coerceIn(0.5f, 2.0f)
                        playbackSpeed = clamped
                        exoPlayer.setPlaybackSpeed(clamped)
                        showClipToast("Speed ${formatClipSpeedLabel(clamped)}")
                    }

                    val seekPreviewTo: (Long) -> Unit = { targetSec ->
                        val clampedSec = targetSec.coerceIn(0L, totalDurSec)
                        playheadSec = clampedSec
                        if (!previewUrl.isNullOrBlank()) {
                            exoPlayer.seekTo(clampedSec * 1000L)
                        }
                    }

                    LaunchedEffect(isClipPlaying, isClipLoop, safeEndSec) {
                        while (isClipPlaying) {
                            val curSec = (exoPlayer.currentPosition / 1000L).coerceIn(0L, totalDurSec)
                            playheadSec = curSec
                            if (curSec >= safeEndSec && safeEndSec > safeStartSec) {
                                if (isClipLoop) {
                                    exoPlayer.seekTo(safeStartSec * 1000L)
                                    playheadSec = safeStartSec
                                } else {
                                    exoPlayer.pause()
                                    exoPlayer.seekTo(safeStartSec * 1000L)
                                    isClipPlaying = false
                                    playheadSec = safeStartSec
                                }
                            }
                            delay(100L)
                        }
                    }

                    val toggleClipPlayback: () -> Unit = {
                        if (!previewUrl.isNullOrBlank()) {
                            if (exoPlayer.isPlaying || isClipPlaying) {
                                exoPlayer.pause()
                                isClipPlaying = false
                            } else {
                                if (playheadSec < safeStartSec || playheadSec >= safeEndSec) {
                                    exoPlayer.seekTo(safeStartSec * 1000L)
                                    playheadSec = safeStartSec
                                }
                                exoPlayer.playWhenReady = true
                                exoPlayer.play()
                                isClipPlaying = true
                            }
                        } else if (!state.isLoadingClipPreview) {
                            viewModel.ensureClipPreviewReady()
                        }
                    }

                    Surface(
                        color = SurfaceCardAlt,
                        border = BorderStroke(1.5.dp, AccentIndigo),
                        shape = RoundedCornerShape(10.dp),
                        modifier = Modifier
                            .fillMaxWidth()
                            .focusable()
                            .onPreviewKeyEvent { ev ->
                                if (ev.type != KeyEventType.KeyDown) return@onPreviewKeyEvent false
                                when (ev.key) {
                                    Key.DirectionLeft -> {
                                        seekPreviewTo((playheadSec - 5L).coerceIn(safeStartSec, safeEndSec))
                                        showClipToast("-5s")
                                        true
                                    }
                                    Key.DirectionRight -> {
                                        seekPreviewTo((playheadSec + 5L).coerceIn(safeStartSec, safeEndSec))
                                        showClipToast("+5s")
                                        true
                                    }
                                    Key.J -> {
                                        seekPreviewTo((playheadSec - 10L).coerceIn(safeStartSec, safeEndSec))
                                        showClipToast("-10s")
                                        true
                                    }
                                    Key.L -> {
                                        seekPreviewTo((playheadSec + 10L).coerceIn(safeStartSec, safeEndSec))
                                        showClipToast("+10s")
                                        true
                                    }
                                    Key.Spacebar, Key.K -> {
                                        toggleClipPlayback()
                                        true
                                    }
                                    Key.M -> {
                                        applyClipMute(!isClipMuted)
                                        true
                                    }
                                    Key.R -> {
                                        isClipLoop = !isClipLoop
                                        showClipToast(if (isClipLoop) "Loop: ON" else "Loop: OFF")
                                        true
                                    }
                                    Key.LeftBracket -> {
                                        val idx = speedOptions.indexOfFirst { kotlin.math.abs(it - playbackSpeed) < 0.05f }.let { if (it < 0) 2 else it }
                                        applyPlaybackSpeed(speedOptions[(idx - 1).coerceAtLeast(0)])
                                        true
                                    }
                                    Key.RightBracket -> {
                                        val idx = speedOptions.indexOfFirst { kotlin.math.abs(it - playbackSpeed) < 0.05f }.let { if (it < 0) 2 else it }
                                        applyPlaybackSpeed(speedOptions[(idx + 1).coerceAtMost(speedOptions.lastIndex)])
                                        true
                                    }
                                    Key.F -> {
                                        if (!previewUrl.isNullOrBlank()) {
                                            isClipFullscreen = !isClipFullscreen
                                            true
                                        } else {
                                            false
                                        }
                                    }
                                    else -> false
                                }
                            },
                    ) {
                        Column(
                            modifier = Modifier.padding(12.dp),
                            verticalArrangement = Arrangement.spacedBy(8.dp),
                        ) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.SpaceBetween,
                            ) {
                                InfoLabel(
                                    title = "CLIP PLAYER (${MainViewModel.formatClipClock(safeStartSec)} → ${MainViewModel.formatClipClock(safeEndSec)})",
                                    explanation = "Media3 ExoPlayer inline stage with paired HD A/V playback. Drag thumbs or scrub, or use shortcuts (←/→ ±5s, J/L ±10s, Space/K Play, [/] Speed, M Mute, F Fullscreen, R Loop).",
                                )
                                Row(
                                    verticalAlignment = Alignment.CenterVertically,
                                    horizontalArrangement = Arrangement.spacedBy(4.dp),
                                ) {
                                    Box {
                                        OutlinedButton(
                                            onClick = { qualityMenuOpen = true },
                                            border = BorderStroke(1.dp, BorderSubtle),
                                            contentPadding = PaddingValues(horizontal = 8.dp, vertical = 2.dp),
                                            modifier = Modifier.height(28.dp),
                                        ) {
                                            Text(
                                                text = state.selectedClipPreviewQuality,
                                                color = AccentSky,
                                                fontSize = 11.sp,
                                                fontWeight = FontWeight.SemiBold,
                                            )
                                            Icon(
                                                imageVector = Icons.Default.KeyboardArrowDown,
                                                contentDescription = "Preview Quality",
                                                tint = AccentSky,
                                                modifier = Modifier.size(14.dp),
                                            )
                                        }
                                        DropdownMenu(
                                            expanded = qualityMenuOpen,
                                            onDismissRequest = { qualityMenuOpen = false },
                                        ) {
                                            qualityOptions.forEach { q ->
                                                DropdownMenuItem(
                                                    text = { Text(q, fontSize = 12.sp) },
                                                    onClick = {
                                                        qualityMenuOpen = false
                                                        viewModel.setClipPreviewQuality(q)
                                                        showClipToast("Quality: $q")
                                                    },
                                                )
                                            }
                                        }
                                    }
                                    TextButton(
                                        onClick = {
                                            isClipPlaying = false
                                            try { exoPlayer.pause() } catch (_: Exception) {}
                                            viewModel.resetClipRange()
                                        },
                                        contentPadding = PaddingValues(horizontal = 8.dp, vertical = 2.dp),
                                    ) {
                                        Text("Whole Video", color = AccentSky, fontSize = 11.sp, fontWeight = FontWeight.SemiBold)
                                    }
                                }
                            }

                            // Dedicated Inline Player Viewport Directly Above the Slider (Media3 ExoPlayer)
                            Box(
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .height(205.dp)
                                    .clip(RoundedCornerShape(8.dp))
                                    .background(Color(0xFF090A0F))
                                    .clickable { toggleClipPlayback() },
                            ) {
                                if (!previewUrl.isNullOrBlank()) {
                                    AndroidView(
                                        factory = { ctx ->
                                            createConfiguredClipPlayerView(ctx).apply {
                                                player = if (!isClipFullscreen) exoPlayer else null
                                            }
                                        },
                                        update = { pv ->
                                            val desired = if (!isClipFullscreen) exoPlayer else null
                                            if (pv.player !== desired) {
                                                pv.player = desired
                                            }
                                        },
                                        onRelease = { pv ->
                                            pv.player = null
                                        },
                                        modifier = Modifier.fillMaxSize(),
                                    )
                                } else {
                                    val thumb = state.metadata?.thumbnailUrl
                                    if (!thumb.isNullOrBlank()) {
                                        SubcomposeAsyncImage(
                                            model = thumb,
                                            contentDescription = "Clip preview thumbnail",
                                            contentScale = ContentScale.Crop,
                                            modifier = Modifier.fillMaxSize(),
                                        )
                                    }
                                }

                                // Live Top-Left Slider Time HUD Badge
                                Surface(
                                    color = Color(0xCC0F172A),
                                    border = BorderStroke(1.dp, AccentIndigo),
                                    shape = RoundedCornerShape(6.dp),
                                    modifier = Modifier
                                        .align(Alignment.TopStart)
                                        .padding(8.dp),
                                ) {
                                    Text(
                                        text = "${MainViewModel.formatClipClock(playheadSec)} / ${MainViewModel.formatClipClock(totalDurSec)}",
                                        color = Color.White,
                                        fontSize = 11.sp,
                                        fontWeight = FontWeight.Bold,
                                        modifier = Modifier.padding(horizontal = 8.dp, vertical = 4.dp),
                                    )
                                }

                                if (clipHudToast != null && !isClipFullscreen) {
                                    Surface(
                                        color = Color(0xE60F172A),
                                        border = BorderStroke(1.dp, AccentSky),
                                        shape = RoundedCornerShape(14.dp),
                                        modifier = Modifier
                                            .align(Alignment.TopCenter)
                                            .padding(8.dp),
                                    ) {
                                        Text(
                                            text = clipHudToast.orEmpty(),
                                            color = Color.White,
                                            fontSize = 11.sp,
                                            fontWeight = FontWeight.SemiBold,
                                            modifier = Modifier.padding(horizontal = 10.dp, vertical = 4.dp),
                                        )
                                    }
                                }

                                if (state.isLoadingClipPreview || isClipFrameBusy) {
                                    Surface(
                                        color = Color(0xD90B1020),
                                        shape = CircleShape,
                                        border = BorderStroke(1.5.dp, Color(0x6638BDF8)),
                                        modifier = Modifier
                                            .align(Alignment.Center)
                                            .size(60.dp),
                                    ) {
                                        Box(contentAlignment = Alignment.Center) {
                                            DualRingSpinner(modifier = Modifier.size(34.dp))
                                        }
                                    }
                                    Surface(
                                        color = Color(0xD90F172A),
                                        border = BorderStroke(1.dp, Color(0x6638BDF8)),
                                        shape = RoundedCornerShape(16.dp),
                                        modifier = Modifier
                                            .align(Alignment.TopEnd)
                                            .padding(8.dp),
                                    ) {
                                        Row(
                                            modifier = Modifier.padding(horizontal = 10.dp, vertical = 4.dp),
                                            verticalAlignment = Alignment.CenterVertically,
                                            horizontalArrangement = Arrangement.spacedBy(6.dp),
                                        ) {
                                            DualRingSpinner(modifier = Modifier.size(14.dp))
                                            Text(
                                                if (state.isLoadingClipPreview) "Loading stream..." else "Buffering...",
                                                color = Color(0xFFE0F2FE),
                                                fontSize = 10.sp,
                                                fontWeight = FontWeight.SemiBold,
                                            )
                                        }
                                    }
                                }

                                if (!isClipPlaying && !previewUrl.isNullOrBlank() && !isClipFrameBusy && !state.isLoadingClipPreview) {
                                    Surface(
                                        color = Color(0xCC4F46E5),
                                        shape = CircleShape,
                                        border = BorderStroke(1.5.dp, Color(0xFFC7D2FE)),
                                        modifier = Modifier
                                            .align(Alignment.Center)
                                            .size(48.dp)
                                            .clickable { toggleClipPlayback() },
                                    ) {
                                        Box(contentAlignment = Alignment.Center) {
                                            Icon(
                                                imageVector = Icons.Default.PlayArrow,
                                                contentDescription = "Play Clip",
                                                tint = Color.White,
                                                modifier = Modifier.size(24.dp),
                                            )
                                        }
                                    }
                                }

                                // Bottom-Right Inline Mute + Fullscreen Overlay Controls
                                Row(
                                    modifier = Modifier
                                        .align(Alignment.BottomEnd)
                                        .padding(8.dp),
                                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                                ) {
                                    Surface(
                                        color = Color(0xCC0F172A),
                                        shape = RoundedCornerShape(6.dp),
                                        modifier = Modifier
                                            .size(32.dp)
                                            .clickable { applyClipMute(!isClipMuted) },
                                    ) {
                                        Box(contentAlignment = Alignment.Center) {
                                            Icon(
                                                imageVector = if (isClipMuted) Icons.AutoMirrored.Filled.VolumeOff else Icons.AutoMirrored.Filled.VolumeUp,
                                                contentDescription = "Mute / Unmute",
                                                tint = if (isClipMuted) ErrorRed else Color.White,
                                                modifier = Modifier.size(18.dp),
                                            )
                                        }
                                    }
                                    Surface(
                                        color = Color(0xCC0F172A),
                                        border = BorderStroke(1.dp, AccentIndigo),
                                        shape = RoundedCornerShape(6.dp),
                                        modifier = Modifier
                                            .size(32.dp)
                                            .clickable(enabled = !previewUrl.isNullOrBlank()) {
                                                isClipFullscreen = true
                                            },
                                    ) {
                                        Box(contentAlignment = Alignment.Center) {
                                            Icon(
                                                imageVector = Icons.Default.Fullscreen,
                                                contentDescription = "Fullscreen Player",
                                                tint = AccentSky,
                                                modifier = Modifier.size(18.dp),
                                            )
                                        }
                                    }
                                }
                            }

                            if ((state.metadata?.durationSeconds ?: 0L) > 0L) {
                                if (!previewUrl.isNullOrBlank()) {
                                    Slider(
                                        value = playheadSec.toFloat().coerceIn(0f, totalDurF),
                                        onValueChange = { posF ->
                                            seekPreviewTo(posF.toLong())
                                        },
                                        valueRange = 0f..totalDurF,
                                        colors = SliderDefaults.colors(
                                            thumbColor = Color(0xFFFACC15),
                                            activeTrackColor = Color(0xFFFACC15),
                                            inactiveTrackColor = BorderSubtle,
                                        ),
                                    )
                                }

                                RangeSlider(
                                    value = safeStartSec.toFloat()..safeEndSec.toFloat(),
                                    onValueChange = { range ->
                                        val s = range.start.toLong()
                                        val e = range.endInclusive.toLong().coerceAtLeast(s)
                                        val movedSec = if (kotlin.math.abs(s - safeStartSec) >= kotlin.math.abs(e - safeEndSec)) s else e
                                        seekPreviewTo(movedSec)
                                        viewModel.updateClipRange(s, e)
                                    },
                                    valueRange = 0f..totalDurF,
                                    colors = SliderDefaults.colors(
                                        thumbColor = AccentSky,
                                        activeTrackColor = AccentIndigo,
                                        inactiveTrackColor = BorderSubtle,
                                    ),
                                )

                                Row(
                                    modifier = Modifier.fillMaxWidth(),
                                    horizontalArrangement = Arrangement.SpaceBetween,
                                ) {
                                    Text("Start: ${MainViewModel.formatClipClock(safeStartSec)}", color = TextSecondary, fontSize = 11.sp)
                                    Text(
                                        text = "Clip: ${(safeEndSec - safeStartSec).coerceAtLeast(0L)}s",
                                        color = AccentSky,
                                        fontSize = 11.sp,
                                        fontWeight = FontWeight.SemiBold,
                                    )
                                    Text("End: ${MainViewModel.formatClipClock(safeEndSec)}", color = TextSecondary, fontSize = 11.sp)
                                }
                            } else {
                                Text(
                                    text = "Fetch a video URL to unlock timeline range sliders, or type Start/End times below.",
                                    color = TextMuted,
                                    fontSize = 11.sp,
                                )
                            }

                            @OptIn(ExperimentalLayoutApi::class)
                            FlowRow(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.spacedBy(6.dp),
                                verticalArrangement = Arrangement.spacedBy(6.dp),
                            ) {
                                Button(
                                    onClick = toggleClipPlayback,
                                    enabled = !previewUrl.isNullOrBlank(),
                                    colors = ButtonDefaults.buttonColors(containerColor = AccentIndigo),
                                    contentPadding = PaddingValues(horizontal = 10.dp, vertical = 6.dp),
                                ) {
                                    Icon(
                                        imageVector = if (isClipPlaying) Icons.Default.Pause else Icons.Default.PlayArrow,
                                        contentDescription = if (isClipPlaying) "Pause" else "Play Clip",
                                        modifier = Modifier.size(16.dp),
                                    )
                                    Spacer(Modifier.width(4.dp))
                                    Text(if (isClipPlaying) "Pause" else "Play Clip", fontSize = 11.sp)
                                }

                                IconButton(
                                    onClick = {
                                        seekPreviewTo((playheadSec - 5L).coerceIn(safeStartSec, safeEndSec))
                                        showClipToast("-5s")
                                    },
                                    enabled = !previewUrl.isNullOrBlank(),
                                    modifier = Modifier.size(34.dp),
                                ) {
                                    Icon(Icons.Default.Replay5, contentDescription = "-5s", tint = TextPrimary, modifier = Modifier.size(18.dp))
                                }

                                IconButton(
                                    onClick = {
                                        isClipPlaying = false
                                        try { exoPlayer.pause() } catch (_: Exception) {}
                                        seekPreviewTo(safeStartSec)
                                    },
                                    modifier = Modifier.size(34.dp),
                                ) {
                                    Icon(Icons.Default.Stop, contentDescription = "Stop", tint = TextSecondary, modifier = Modifier.size(18.dp))
                                }

                                IconButton(
                                    onClick = {
                                        seekPreviewTo((playheadSec + 5L).coerceIn(safeStartSec, safeEndSec))
                                        showClipToast("+5s")
                                    },
                                    enabled = !previewUrl.isNullOrBlank(),
                                    modifier = Modifier.size(34.dp),
                                ) {
                                    Icon(Icons.Default.Forward5, contentDescription = "+5s", tint = TextPrimary, modifier = Modifier.size(18.dp))
                                }

                                IconButton(
                                    onClick = {
                                        isClipLoop = !isClipLoop
                                        showClipToast(if (isClipLoop) "Loop: ON" else "Loop: OFF")
                                    },
                                    modifier = Modifier.size(34.dp),
                                ) {
                                    Icon(
                                        Icons.Default.Repeat,
                                        contentDescription = "Loop Clip",
                                        tint = if (isClipLoop) AccentIndigo else TextSecondary,
                                        modifier = Modifier.size(18.dp),
                                    )
                                }

                                OutlinedButton(
                                    onClick = {
                                        val idx = speedOptions.indexOfFirst { kotlin.math.abs(it - playbackSpeed) < 0.05f }.let { if (it < 0) 2 else it }
                                        applyPlaybackSpeed(speedOptions[(idx + 1) % speedOptions.size])
                                    },
                                    border = BorderStroke(1.dp, if (kotlin.math.abs(playbackSpeed - 1.0f) > 0.05f) AccentIndigo else BorderSubtle),
                                    contentPadding = PaddingValues(horizontal = 8.dp, vertical = 6.dp),
                                ) {
                                    Text(
                                        text = formatClipSpeedLabel(playbackSpeed),
                                        fontSize = 11.sp,
                                        fontWeight = FontWeight.SemiBold,
                                        color = if (kotlin.math.abs(playbackSpeed - 1.0f) > 0.05f) AccentSky else TextPrimary,
                                    )
                                }

                                IconButton(
                                    onClick = { applyClipMute(!isClipMuted) },
                                    modifier = Modifier.size(34.dp),
                                ) {
                                    Icon(
                                        if (isClipMuted) Icons.AutoMirrored.Filled.VolumeOff else Icons.AutoMirrored.Filled.VolumeUp,
                                        contentDescription = "Mute",
                                        tint = if (isClipMuted) ErrorRed else TextPrimary,
                                        modifier = Modifier.size(18.dp),
                                    )
                                }

                                OutlinedButton(
                                    onClick = {
                                        viewModel.updateClipRange(playheadSec.coerceAtMost(safeEndSec), safeEndSec)
                                        showClipToast("In Set")
                                    },
                                    border = BorderStroke(1.dp, BorderSubtle),
                                    contentPadding = PaddingValues(horizontal = 8.dp, vertical = 6.dp),
                                ) {
                                    Text("Set In", fontSize = 11.sp, color = AccentSky)
                                }

                                OutlinedButton(
                                    onClick = {
                                        viewModel.updateClipRange(safeStartSec, playheadSec.coerceAtLeast(safeStartSec))
                                        showClipToast("Out Set")
                                    },
                                    border = BorderStroke(1.dp, BorderSubtle),
                                    contentPadding = PaddingValues(horizontal = 8.dp, vertical = 6.dp),
                                ) {
                                    Text("Set Out", fontSize = 11.sp, color = AccentSky)
                                }

                                OutlinedButton(
                                    onClick = {
                                        isClipFullscreen = true
                                    },
                                    enabled = !previewUrl.isNullOrBlank(),
                                    border = BorderStroke(1.dp, AccentIndigo),
                                    contentPadding = PaddingValues(horizontal = 8.dp, vertical = 6.dp),
                                ) {
                                    Icon(Icons.Default.Fullscreen, contentDescription = "Fullscreen", tint = AccentSky, modifier = Modifier.size(15.dp))
                                    Spacer(Modifier.width(4.dp))
                                    Text("Fullscreen", fontSize = 11.sp, color = AccentSky)
                                }
                            }
                        }
                    }

                    if (isClipFullscreen && !previewUrl.isNullOrBlank()) {
                        Dialog(
                            onDismissRequest = {
                                isClipFullscreen = false
                            },
                            properties = DialogProperties(usePlatformDefaultWidth = false),
                        ) {
                            Surface(
                                modifier = Modifier
                                    .fillMaxSize()
                                    .focusable()
                                    .onPreviewKeyEvent { ev ->
                                        if (ev.type != KeyEventType.KeyDown) return@onPreviewKeyEvent false
                                        when (ev.key) {
                                            Key.Escape, Key.F -> {
                                                isClipFullscreen = false
                                                true
                                            }
                                            Key.Spacebar, Key.K -> {
                                                toggleClipPlayback()
                                                true
                                            }
                                            Key.DirectionLeft -> {
                                                seekPreviewTo((playheadSec - 5L).coerceIn(safeStartSec, safeEndSec))
                                                showClipToast("-5s")
                                                true
                                            }
                                            Key.DirectionRight -> {
                                                seekPreviewTo((playheadSec + 5L).coerceIn(safeStartSec, safeEndSec))
                                                showClipToast("+5s")
                                                true
                                            }
                                            Key.J -> {
                                                seekPreviewTo((playheadSec - 10L).coerceIn(safeStartSec, safeEndSec))
                                                showClipToast("-10s")
                                                true
                                            }
                                            Key.L -> {
                                                seekPreviewTo((playheadSec + 10L).coerceIn(safeStartSec, safeEndSec))
                                                showClipToast("+10s")
                                                true
                                            }
                                            Key.M -> {
                                                applyClipMute(!isClipMuted)
                                                true
                                            }
                                            Key.R -> {
                                                isClipLoop = !isClipLoop
                                                showClipToast(if (isClipLoop) "Loop: ON" else "Loop: OFF")
                                                true
                                            }
                                            Key.LeftBracket -> {
                                                val idx = speedOptions.indexOfFirst { kotlin.math.abs(it - playbackSpeed) < 0.05f }.let { if (it < 0) 2 else it }
                                                applyPlaybackSpeed(speedOptions[(idx - 1).coerceAtLeast(0)])
                                                true
                                            }
                                            Key.RightBracket -> {
                                                val idx = speedOptions.indexOfFirst { kotlin.math.abs(it - playbackSpeed) < 0.05f }.let { if (it < 0) 2 else it }
                                                applyPlaybackSpeed(speedOptions[(idx + 1).coerceAtMost(speedOptions.lastIndex)])
                                                true
                                            }
                                            else -> false
                                        }
                                    },
                                color = Color.Black,
                            ) {
                                Box(modifier = Modifier.fillMaxSize()) {
                                    AndroidView(
                                        factory = { ctx ->
                                            createConfiguredClipPlayerView(ctx).apply {
                                                player = exoPlayer
                                            }
                                        },
                                        update = { pv ->
                                            if (pv.player !== exoPlayer) {
                                                pv.player = exoPlayer
                                            }
                                        },
                                        onRelease = { pv ->
                                            pv.player = null
                                        },
                                        modifier = Modifier
                                            .fillMaxSize()
                                            .clickable { toggleClipPlayback() },
                                    )

                                    if (clipHudToast != null) {
                                        Surface(
                                            color = Color(0xE60F172A),
                                            border = BorderStroke(1.dp, AccentSky),
                                            shape = RoundedCornerShape(16.dp),
                                            modifier = Modifier
                                                .align(Alignment.TopCenter)
                                                .padding(top = 54.dp),
                                        ) {
                                            Text(
                                                text = clipHudToast.orEmpty(),
                                                color = Color.White,
                                                fontSize = 13.sp,
                                                fontWeight = FontWeight.SemiBold,
                                                modifier = Modifier.padding(horizontal = 14.dp, vertical = 6.dp),
                                            )
                                        }
                                    }

                                    if (isClipFrameBusy) {
                                        Surface(
                                            color = Color(0xD90B1020),
                                            shape = CircleShape,
                                            border = BorderStroke(1.5.dp, Color(0x6638BDF8)),
                                            modifier = Modifier
                                                .align(Alignment.Center)
                                                .size(72.dp),
                                        ) {
                                            Box(contentAlignment = Alignment.Center) {
                                                DualRingSpinner(modifier = Modifier.size(42.dp))
                                            }
                                        }
                                    }

                                    // Top Bar
                                    Row(
                                        modifier = Modifier
                                            .fillMaxWidth()
                                            .align(Alignment.TopCenter)
                                            .background(Color(0xAA000000))
                                            .padding(horizontal = 16.dp, vertical = 10.dp),
                                        horizontalArrangement = Arrangement.SpaceBetween,
                                        verticalAlignment = Alignment.CenterVertically,
                                    ) {
                                        Text(
                                            text = "${MainViewModel.formatClipClock(playheadSec)} / ${MainViewModel.formatClipClock(totalDurSec)}",
                                            color = Color.White,
                                            fontWeight = FontWeight.Bold,
                                            fontSize = 13.sp,
                                        )
                                        Row(
                                            verticalAlignment = Alignment.CenterVertically,
                                            horizontalArrangement = Arrangement.spacedBy(8.dp),
                                        ) {
                                            Box {
                                                OutlinedButton(
                                                    onClick = { fsQualityMenuOpen = true },
                                                    border = BorderStroke(1.dp, AccentSky),
                                                    contentPadding = PaddingValues(horizontal = 10.dp, vertical = 2.dp),
                                                    modifier = Modifier.height(30.dp),
                                                ) {
                                                    Text(
                                                        text = state.selectedClipPreviewQuality,
                                                        color = Color.White,
                                                        fontSize = 11.sp,
                                                        fontWeight = FontWeight.SemiBold,
                                                    )
                                                    Icon(
                                                        imageVector = Icons.Default.KeyboardArrowDown,
                                                        contentDescription = "Quality",
                                                        tint = Color.White,
                                                        modifier = Modifier.size(14.dp),
                                                    )
                                                }
                                                DropdownMenu(
                                                    expanded = fsQualityMenuOpen,
                                                    onDismissRequest = { fsQualityMenuOpen = false },
                                                ) {
                                                    qualityOptions.forEach { q ->
                                                        DropdownMenuItem(
                                                            text = { Text(q, fontSize = 12.sp) },
                                                            onClick = {
                                                                fsQualityMenuOpen = false
                                                                viewModel.setClipPreviewQuality(q)
                                                                showClipToast("Quality: $q")
                                                            },
                                                        )
                                                    }
                                                }
                                            }
                                            IconButton(onClick = { isClipFullscreen = false }) {
                                                Icon(Icons.Default.FullscreenExit, contentDescription = "Exit Fullscreen", tint = Color.White)
                                            }
                                        }
                                    }

                                    // Bottom Controls
                                    Column(
                                        modifier = Modifier
                                            .fillMaxWidth()
                                            .align(Alignment.BottomCenter)
                                            .background(Color(0xCC090A0F))
                                            .padding(horizontal = 16.dp, vertical = 10.dp),
                                    ) {
                                        Slider(
                                            value = playheadSec.toFloat().coerceIn(0f, totalDurF),
                                            onValueChange = { posF ->
                                                seekPreviewTo(posF.toLong())
                                            },
                                            valueRange = 0f..totalDurF,
                                            colors = SliderDefaults.colors(
                                                thumbColor = Color(0xFFFACC15),
                                                activeTrackColor = Color(0xFFFACC15),
                                            ),
                                        )
                                        Row(
                                            modifier = Modifier.fillMaxWidth(),
                                            horizontalArrangement = Arrangement.SpaceEvenly,
                                            verticalAlignment = Alignment.CenterVertically,
                                        ) {
                                            IconButton(onClick = {
                                                seekPreviewTo((playheadSec - 5L).coerceIn(safeStartSec, safeEndSec))
                                                showClipToast("-5s")
                                            }) {
                                                Icon(Icons.Default.Replay5, contentDescription = "-5s", tint = Color.White)
                                            }
                                            IconButton(onClick = toggleClipPlayback) {
                                                Icon(
                                                    if (isClipPlaying) Icons.Default.Pause else Icons.Default.PlayArrow,
                                                    contentDescription = "Play/Pause",
                                                    tint = Color.White,
                                                )
                                            }
                                            IconButton(onClick = {
                                                seekPreviewTo((playheadSec + 5L).coerceIn(safeStartSec, safeEndSec))
                                                showClipToast("+5s")
                                            }) {
                                                Icon(Icons.Default.Forward5, contentDescription = "+5s", tint = Color.White)
                                            }
                                            IconButton(onClick = {
                                                isClipLoop = !isClipLoop
                                                showClipToast(if (isClipLoop) "Loop: ON" else "Loop: OFF")
                                            }) {
                                                Icon(Icons.Default.Repeat, contentDescription = "Loop", tint = if (isClipLoop) AccentIndigo else Color.White)
                                            }
                                            OutlinedButton(
                                                onClick = {
                                                    val idx = speedOptions.indexOfFirst { kotlin.math.abs(it - playbackSpeed) < 0.05f }.let { if (it < 0) 2 else it }
                                                    applyPlaybackSpeed(speedOptions[(idx + 1) % speedOptions.size])
                                                },
                                                border = BorderStroke(1.dp, if (kotlin.math.abs(playbackSpeed - 1.0f) > 0.05f) AccentIndigo else AccentSky),
                                                contentPadding = PaddingValues(horizontal = 8.dp, vertical = 2.dp),
                                                modifier = Modifier.height(30.dp),
                                            ) {
                                                Text(formatClipSpeedLabel(playbackSpeed), fontSize = 11.sp, color = Color.White, fontWeight = FontWeight.SemiBold)
                                            }
                                            IconButton(onClick = { applyClipMute(!isClipMuted) }) {
                                                Icon(if (isClipMuted) Icons.AutoMirrored.Filled.VolumeOff else Icons.AutoMirrored.Filled.VolumeUp, contentDescription = "Mute", tint = if (isClipMuted) ErrorRed else Color.White)
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                }

                // Collapsible Clip Trimmer, Playlist Picker & SponsorBlock Section
                var showAdvanced by remember { mutableStateOf(false) }
                OutlinedButton(
                    onClick = { showAdvanced = !showAdvanced },
                    modifier = Modifier.fillMaxWidth(),
                    border = BorderStroke(1.dp, BorderSubtle),
                ) {
                    Text(
                        text = if (showAdvanced) strings.hideAdvanced else strings.showAdvanced,
                        color = AccentSky,
                        fontSize = 12.sp,
                        fontWeight = FontWeight.SemiBold,
                    )
                }

                if (showAdvanced) {
                    Column(
                        modifier = Modifier
                            .fillMaxWidth()
                            .clip(RoundedCornerShape(8.dp))
                            .background(SurfaceCardAlt)
                            .border(1.dp, BorderSubtle, RoundedCornerShape(8.dp))
                            .padding(10.dp),
                        verticalArrangement = Arrangement.spacedBy(10.dp),
                    ) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.spacedBy(8.dp),
                        ) {
                            Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                                InfoLabel(
                                    title = "Start Time",
                                    explanation = "Optional clip start timestamp (e.g. 00:00:30 or 30). Downloads starting from this timestamp.",
                                )
                                OutlinedTextField(
                                    value = state.options.startTime,
                                    onValueChange = viewModel::updateStartTime,
                                    placeholder = { Text("00:00:30", color = TextMuted, fontSize = 12.sp) },
                                    singleLine = true,
                                    modifier = Modifier.fillMaxWidth(),
                                )
                            }
                            Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                                InfoLabel(
                                    title = "End Time",
                                    explanation = "Optional clip end timestamp (e.g. 00:02:15 or 135). Precisely trims the video at this point via FFmpeg.",
                                )
                                OutlinedTextField(
                                    value = state.options.endTime,
                                    onValueChange = viewModel::updateEndTime,
                                    placeholder = { Text("00:02:15", color = TextMuted, fontSize = 12.sp) },
                                    singleLine = true,
                                    modifier = Modifier.fillMaxWidth(),
                                )
                            }
                        }

                        Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                            InfoLabel(
                                title = "Playlist Items",
                                explanation = "Select specific playlist items by index or range (e.g. 1,3,5-8). Leave blank to download the full item/playlist.",
                            )
                            OutlinedTextField(
                                value = state.options.playlistItems,
                                onValueChange = viewModel::updatePlaylistItems,
                                placeholder = { Text("e.g. 1,2,5-8", color = TextMuted, fontSize = 12.sp) },
                                singleLine = true,
                                modifier = Modifier.fillMaxWidth(),
                            )
                        }

                        OptionSwitchRow(
                            title = "SponsorBlock Skip",
                            explanation = "Automatically removes sponsored segments, intros, outros, and self-promotions from YouTube videos.",
                            checked = state.options.sponsorBlockEnabled,
                            onCheckedChange = viewModel::updateSponsorBlock,
                        )

                        Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                            InfoLabel(
                                title = "Subfolder Organization",
                                explanation = "Automatically sorts downloaded media into subfolders by Platform, Platform/Uploader, Platform/Date (YYYY-MM), or Flat.",
                            )
                            LazyRow(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.spacedBy(6.dp),
                            ) {
                                items(OrganizeMode.entries) { mode ->
                                    val selected = state.options.organizeMode == mode
                                    Surface(
                                        color = if (selected) AccentIndigo else Color(0xFF1E293B),
                                        border = BorderStroke(1.dp, if (selected) AccentIndigo else BorderSubtle),
                                        shape = RoundedCornerShape(16.dp),
                                        modifier = Modifier.clickable { viewModel.updateOrganizeMode(mode) },
                                    ) {
                                        Text(
                                            text = mode.label,
                                            color = Color.White,
                                            fontSize = 11.sp,
                                            fontWeight = if (selected) FontWeight.Bold else FontWeight.Normal,
                                            modifier = Modifier.padding(horizontal = 10.dp, vertical = 6.dp),
                                        )
                                    }
                                }
                            }
                        }

                        OptionSwitchRow(
                            title = "Clean Clickbait Filenames",
                            explanation = "Strips clickbait brackets ([Official Video], (Lyrics), 4K, 1080p) and emojis from saved filenames.",
                            checked = state.options.cleanFilenames,
                            onCheckedChange = viewModel::updateCleanFilenames,
                        )

                        Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                            InfoLabel(
                                title = "Live Stream Recording Cap",
                                explanation = "Optional maximum duration when recording a live stream (e.g. 00:10:00, 300, or 5m). Cleanly finalizes the container with FFmpeg.",
                            )
                            OutlinedTextField(
                                value = state.options.recordDuration,
                                onValueChange = viewModel::updateRecordDuration,
                                placeholder = { Text("e.g. 00:10:00 or 5m", color = TextMuted, fontSize = 12.sp) },
                                singleLine = true,
                                modifier = Modifier.fillMaxWidth(),
                            )
                        }

                        OptionSwitchRow(
                            title = "Live From Start",
                            explanation = "When recording a live stream, start from the beginning of the broadcast if supported by the platform.",
                            checked = state.options.liveFromStart,
                            onCheckedChange = viewModel::updateLiveFromStart,
                        )

                        // Checksum Verification Section
                        Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                InfoLabel(
                                    title = strings.checksum,
                                    explanation = "Expected SHA-256, SHA-1, or MD5 hash. Universal Downloader verifies the downloaded file hash automatically upon completion.",
                                )
                                TextButton(
                                    onClick = {
                                        val clipboard = context.getSystemService(Context.CLIPBOARD_SERVICE) as? ClipboardManager
                                        val text = clipboard?.primaryClip?.getItemAt(0)?.text?.toString()
                                        val detected = com.universaldownloader.app.engine.ChecksumValidator.detectClipboardHash(text)
                                        if (detected != null) {
                                            viewModel.updateChecksum(detected.first)
                                            Toast.makeText(context, "Detected ${detected.second} hash", Toast.LENGTH_SHORT).show()
                                        } else if (!text.isNullOrBlank()) {
                                            viewModel.updateChecksum(text.trim())
                                        }
                                    },
                                    contentPadding = PaddingValues(horizontal = 6.dp, vertical = 2.dp),
                                ) {
                                    Text(strings.detectChecksum, color = AccentSky, fontSize = 11.sp, fontWeight = FontWeight.SemiBold)
                                }
                            }
                            OutlinedTextField(
                                value = state.options.checksum,
                                onValueChange = viewModel::updateChecksum,
                                placeholder = { Text("Paste SHA-256 / SHA-1 / MD5 hash...", color = TextMuted, fontSize = 11.sp) },
                                singleLine = true,
                                modifier = Modifier.fillMaxWidth(),
                            )
                        }

                        OptionSwitchRow(
                            title = strings.autoChecksum,
                            explanation = "Automatically inspect clipboard text for SHA-256/MD5 hashes and verify downloads against them.",
                            checked = state.options.autoChecksum,
                            onCheckedChange = viewModel::updateAutoChecksum,
                        )

                        OptionSwitchRow(
                            title = strings.pauseOnBattery,
                            explanation = strings.pauseOnBatteryDesc,
                            checked = state.options.pauseOnBattery,
                            onCheckedChange = viewModel::updatePauseOnBattery,
                        )

                        OptionSwitchRow(
                            title = strings.onlyWifi,
                            explanation = strings.onlyWifiDesc,
                            checked = state.options.onlyWifi,
                            onCheckedChange = viewModel::updateOnlyWifi,
                        )
                    }
                }
            }
        }
        }

        // 3b. Local File Converter (FFmpeg)
        val localMp3Picker = rememberLauncherForActivityResult(ActivityResultContracts.GetContent()) { uri ->
            if (uri != null) viewModel.convertLocalUri(uri, targetFormat = "mp3", remuxOnly = false)
        }
        val localMp4Picker = rememberLauncherForActivityResult(ActivityResultContracts.GetContent()) { uri ->
            if (uri != null) viewModel.convertLocalUri(uri, targetFormat = "mp4", remuxOnly = true)
        }
        Row(
            modifier = Modifier.fillMaxWidth(),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            OutlinedButton(
                onClick = { localMp3Picker.launch("video/*") },
                enabled = state.engineStatus == EngineStatus.READY && !state.isConvertingLocal && !state.isDownloading,
                modifier = Modifier.weight(1f),
                border = BorderStroke(1.dp, BorderSubtle),
            ) {
                Text(
                    if (state.isConvertingLocal) "Converting..." else "Local Video → MP3",
                    color = TextPrimary,
                    fontSize = 12.sp,
                )
            }
            OutlinedButton(
                onClick = { localMp4Picker.launch("video/*") },
                enabled = state.engineStatus == EngineStatus.READY && !state.isConvertingLocal && !state.isDownloading,
                modifier = Modifier.weight(1f),
                border = BorderStroke(1.dp, BorderSubtle),
            ) {
                Text(
                    if (state.isConvertingLocal) "Converting..." else "Remux Local → MP4",
                    color = TextPrimary,
                    fontSize = 12.sp,
                )
            }
            InfoIconButton(
                title = "Local Media Converters",
                explanation = "• Local Video → MP3: Extract high-quality 320kbps MP3 audio from any video already stored on your device.\n• Remux Local → MP4: Convert MKV/WebM files to universal MP4 containers with zero quality loss.",
            )
        }

        // 4. Action Buttons (Download / Queue / Cancel)
        Row(
            modifier = Modifier.fillMaxWidth(),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            Button(
                onClick = {
                    if (isProfileMode) {
                        viewModel.downloadProfilePicture()
                    } else {
                        viewModel.startDownload()
                    }
                },
                enabled = state.urlInput.isNotBlank() && state.engineStatus == EngineStatus.READY && !state.isDownloading && !state.isDownloadingProfilePic && !state.isDownloadingCoverImage && !state.isQueueRunning,
                modifier = Modifier
                    .weight(1f)
                    .height(50.dp),
                shape = RoundedCornerShape(10.dp),
                colors = ButtonDefaults.buttonColors(containerColor = AccentIndigo),
            ) {
                if (state.isDownloadingProfilePic) {
                    CircularProgressIndicator(
                        modifier = Modifier.size(16.dp),
                        strokeWidth = 2.dp,
                        color = Color.White,
                    )
                    Spacer(Modifier.width(6.dp))
                    Text(strings.downloadingPic, fontWeight = FontWeight.Bold, fontSize = 13.sp, color = Color.White)
                } else if (isProfileMode) {
                    Icon(Icons.Default.Person, contentDescription = null, tint = Color.White)
                    Spacer(Modifier.width(6.dp))
                    Text(strings.downloadProfilePic, fontWeight = FontWeight.Bold, fontSize = 13.sp, color = Color.White)
                } else {
                    Icon(Icons.Default.Download, contentDescription = null, tint = Color.White)
                    Spacer(Modifier.width(6.dp))
                    Text(strings.download, fontWeight = FontWeight.Bold, fontSize = 14.sp, color = Color.White)
                }
            }

            OutlinedButton(
                onClick = { viewModel.addToQueue() },
                enabled = state.urlInput.isNotBlank(),
                modifier = Modifier.height(50.dp),
                shape = RoundedCornerShape(10.dp),
                contentPadding = PaddingValues(horizontal = 10.dp),
                border = BorderStroke(1.dp, BorderSubtle),
            ) {
                Text(strings.addToQueue, fontWeight = FontWeight.SemiBold, fontSize = 12.sp, color = AccentSky)
            }

            if (state.isDownloading || state.isQueueRunning) {
                Button(
                    onClick = { viewModel.cancelDownload() },
                    modifier = Modifier.height(50.dp),
                    shape = RoundedCornerShape(10.dp),
                    colors = ButtonDefaults.buttonColors(containerColor = ErrorRed),
                ) {
                    Text(strings.stop, fontWeight = FontWeight.Bold, color = Color.White)
                }
            }

            InfoIconButton(
                title = "Download Actions",
                explanation = "• Download: Starts fetching immediately using your active quality, codec, subtitles, and clip settings.\n• Profile Pic / Cover Image (shown on social profile URLs): Downloads native HD profile photos.\n• + Add to Queue: Queues the URL for batch background downloading.\n• Stop: Aborts the active transfer.",
            )
        }

        // Quick Cover Image Action Row (only visible when URL is a social media profile/page; primary button handles Profile Pic)
        if (isProfileMode) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                OutlinedButton(
                    onClick = { viewModel.downloadCoverImage() },
                    enabled = state.urlInput.isNotBlank() && !state.isDownloadingCoverImage && !state.isDownloadingProfilePic,
                    modifier = Modifier
                        .weight(1f)
                        .height(42.dp),
                    shape = RoundedCornerShape(10.dp),
                    contentPadding = PaddingValues(horizontal = 10.dp),
                    border = BorderStroke(1.dp, BorderSubtle),
                ) {
                    if (state.isDownloadingCoverImage) {
                        CircularProgressIndicator(
                            modifier = Modifier.size(15.dp),
                            strokeWidth = 2.dp,
                            color = SuccessGreen,
                        )
                    } else {
                        Icon(Icons.Default.Image, contentDescription = null, modifier = Modifier.size(16.dp), tint = SuccessGreen)
                    }
                    Spacer(Modifier.width(6.dp))
                    Text(
                        if (state.isDownloadingCoverImage) strings.downloadingCover else strings.coverImage,
                        fontWeight = FontWeight.SemiBold,
                        fontSize = 12.sp,
                        color = TextPrimary,
                    )
                }
            }
        }

        // 4.5 Download Queue Card (visible when items are queued)
        if (state.queue.isNotEmpty()) {
            Card(
                colors = CardDefaults.cardColors(containerColor = SurfaceCard),
                shape = RoundedCornerShape(12.dp),
            ) {
                Column(
                    modifier = Modifier.padding(14.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Text(
                            text = "Download Queue (${state.queue.size})",
                            color = TextPrimary,
                            fontWeight = FontWeight.SemiBold,
                            fontSize = 14.sp,
                        )
                        Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                            Button(
                                onClick = { viewModel.runQueue() },
                                enabled = !state.isQueueRunning && !state.isDownloading && state.engineStatus == EngineStatus.READY,
                                contentPadding = PaddingValues(horizontal = 10.dp, vertical = 4.dp),
                                colors = ButtonDefaults.buttonColors(containerColor = AccentIndigo),
                            ) {
                                Text("Run Queue", fontSize = 11.sp, color = Color.White, fontWeight = FontWeight.Bold)
                            }
                            OutlinedButton(
                                onClick = { viewModel.clearCompletedQueue() },
                                contentPadding = PaddingValues(horizontal = 8.dp, vertical = 4.dp),
                                border = BorderStroke(1.dp, BorderSubtle),
                            ) {
                                Text("Clear", fontSize = 11.sp, color = TextSecondary)
                            }
                        }
                    }

                    state.queue.forEach { qItem ->
                        Column(
                            modifier = Modifier
                                .fillMaxWidth()
                                .clip(RoundedCornerShape(8.dp))
                                .background(SurfaceCardAlt)
                                .padding(8.dp),
                            verticalArrangement = Arrangement.spacedBy(4.dp),
                        ) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                verticalAlignment = Alignment.CenterVertically,
                                horizontalArrangement = Arrangement.spacedBy(6.dp),
                            ) {
                                Text(
                                    text = qItem.title,
                                    color = TextPrimary,
                                    fontSize = 12.sp,
                                    fontWeight = FontWeight.Medium,
                                    maxLines = 1,
                                    overflow = TextOverflow.Ellipsis,
                                    modifier = Modifier.weight(1f),
                                )
                                Text(
                                    text = qItem.status.name,
                                    color = when (qItem.status) {
                                        QueueItemStatus.COMPLETED -> SuccessGreen
                                        QueueItemStatus.FAILED -> ErrorRed
                                        QueueItemStatus.DOWNLOADING -> AccentSky
                                        else -> TextMuted
                                    },
                                    fontSize = 10.sp,
                                    fontWeight = FontWeight.Bold,
                                )
                                if (qItem.status != QueueItemStatus.DOWNLOADING) {
                                    Row(verticalAlignment = Alignment.CenterVertically) {
                                        IconButton(
                                            onClick = { viewModel.openRefreshUrlDialog(qItem.id, qItem.url) },
                                            modifier = Modifier.size(22.dp),
                                        ) {
                                            Icon(Icons.Default.Refresh, contentDescription = strings.refreshUrl, tint = AccentSky, modifier = Modifier.size(14.dp))
                                        }
                                        IconButton(
                                            onClick = { viewModel.moveQueueItemUp(qItem.id) },
                                            modifier = Modifier.size(22.dp),
                                        ) {
                                            Icon(Icons.Default.KeyboardArrowUp, contentDescription = strings.moveUp, tint = TextMuted, modifier = Modifier.size(14.dp))
                                        }
                                        IconButton(
                                            onClick = { viewModel.moveQueueItemDown(qItem.id) },
                                            modifier = Modifier.size(22.dp),
                                        ) {
                                            Icon(Icons.Default.KeyboardArrowDown, contentDescription = strings.moveDown, tint = TextMuted, modifier = Modifier.size(14.dp))
                                        }
                                        IconButton(
                                            onClick = { viewModel.removeQueueItem(qItem.id) },
                                            modifier = Modifier.size(22.dp),
                                        ) {
                                            Icon(Icons.Default.Close, contentDescription = strings.remove, tint = TextMuted, modifier = Modifier.size(13.dp))
                                        }
                                    }
                                }
                            }
                            LinearProgressIndicator(
                                progress = { (qItem.progress / 100f).coerceIn(0f, 1f) },
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .height(4.dp)
                                    .clip(RoundedCornerShape(2.dp)),
                                color = AccentIndigo,
                                trackColor = BorderSubtle,
                            )
                            Text(qItem.detail, color = TextSecondary, fontSize = 10.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                        }
                    }
                }
            }
        }

        // 5. Real-Time Progress Card
        if (state.isDownloading || state.downloadStatusText.isNotEmpty()) {
            Card(
                colors = CardDefaults.cardColors(containerColor = SurfaceCard),
                shape = RoundedCornerShape(12.dp),
            ) {
                Column(
                    modifier = Modifier.padding(14.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                    ) {
                        Text(
                            text = state.downloadStatusText.ifEmpty { "Ready" },
                            color = TextPrimary,
                            fontWeight = FontWeight.SemiBold,
                            fontSize = 13.sp,
                            modifier = Modifier.weight(1f),
                        )
                        Text(
                            text = String.format(Locale.US, "%.1f%%", state.downloadProgress),
                            color = AccentIndigo,
                            fontWeight = FontWeight.Bold,
                            fontSize = 13.sp,
                        )
                    }

                    if (state.isIndeterminateProgress) {
                        LinearProgressIndicator(
                            modifier = Modifier
                                .fillMaxWidth()
                                .height(7.dp)
                                .clip(RoundedCornerShape(4.dp)),
                            color = AccentIndigo,
                            trackColor = BorderSubtle,
                        )
                    } else {
                        LinearProgressIndicator(
                            progress = { (state.downloadProgress / 100f).coerceIn(0f, 1f) },
                            modifier = Modifier
                                .fillMaxWidth()
                                .height(7.dp)
                                .clip(RoundedCornerShape(4.dp)),
                            color = AccentIndigo,
                            trackColor = BorderSubtle,
                        )
                    }

                    if (state.downloadEtaText.isNotEmpty()) {
                        Text(state.downloadEtaText, color = TextSecondary, fontSize = 12.sp)
                    }

                    val showUpdateEngineBtn = (state.downloadStatusText.contains("Update yt-dlp", ignoreCase = true) ||
                        state.downloadStatusText.contains("extractor", ignoreCase = true) ||
                        state.downloadStatusText.contains("older than", ignoreCase = true)) && !state.isDownloading
                    if (showUpdateEngineBtn) {
                        Button(
                            onClick = { viewModel.updateYtDlpEngine() },
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(top = 4.dp),
                            colors = ButtonDefaults.buttonColors(containerColor = AccentIndigo),
                            shape = RoundedCornerShape(8.dp),
                        ) {
                            Icon(
                                imageVector = Icons.Default.Refresh,
                                contentDescription = null,
                                modifier = Modifier.size(16.dp),
                            )
                            Spacer(Modifier.width(6.dp))
                            Text(
                                text = strings.updateYtDlpEngine,
                                fontSize = 12.sp,
                                fontWeight = FontWeight.Bold,
                            )
                        }
                    }
                }
            }
        }

        // 6. Inline Live Terminal Preview
        Card(
            colors = CardDefaults.cardColors(containerColor = SurfaceCard),
            shape = RoundedCornerShape(12.dp),
        ) {
            Column(
                modifier = Modifier.padding(14.dp),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    InfoLabel(
                        title = strings.liveTerminal,
                        explanation = "Real-time output from the embedded yt-dlp and FFmpeg engine showing milestones, format selection, and diagnostics.",
                        color = TextPrimary,
                        fontWeight = FontWeight.SemiBold,
                        fontSize = 13.sp,
                    )
                    OutlinedButton(
                        onClick = {
                            val text = state.logs.takeLast(40).joinToString("\n") { it.formattedText }
                            copyToClipboard(context, "Downloader Logs", text)
                        },
                        contentPadding = PaddingValues(horizontal = 10.dp, vertical = 4.dp),
                        border = BorderStroke(1.dp, BorderSubtle),
                    ) {
                        Icon(Icons.Default.ContentCopy, contentDescription = null, modifier = Modifier.size(12.dp), tint = TextSecondary)
                        Spacer(Modifier.width(4.dp))
                        Text(strings.copy, fontSize = 11.sp, color = TextPrimary)
                    }
                }

                Box(
                    modifier = Modifier
                        .fillMaxWidth()
                        .height(130.dp)
                        .clip(RoundedCornerShape(8.dp))
                        .background(TerminalBg)
                        .border(1.dp, BorderSubtle, RoundedCornerShape(8.dp))
                        .padding(8.dp),
                ) {
                    val recent = state.logs.takeLast(30)
                    if (recent.isEmpty()) {
                        Text(
                            "Engine output will appear here...",
                            color = TextMuted,
                            fontFamily = FontFamily.Monospace,
                            fontSize = 11.sp,
                        )
                    } else {
                        SelectionContainer {
                            LazyColumn(verticalArrangement = Arrangement.spacedBy(3.dp)) {
                                items(recent, key = { it.id }) { entry ->
                                    Text(
                                        text = entry.formattedText,
                                        color = severityColor(entry.severity),
                                        fontFamily = FontFamily.Monospace,
                                        fontSize = 11.sp,
                                        lineHeight = 15.sp,
                                    )
                                }
                            }
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun OptionSwitchRow(
    title: String,
    explanation: String,
    checked: Boolean,
    onCheckedChange: (Boolean) -> Unit,
) {
    Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.SpaceBetween,
        verticalAlignment = Alignment.CenterVertically,
    ) {
        InfoLabel(
            title = title,
            explanation = explanation,
            color = TextPrimary,
            fontSize = 13.sp,
        )
        Switch(
            checked = checked,
            onCheckedChange = onCheckedChange,
            colors = SwitchDefaults.colors(
                checkedThumbColor = Color.White,
                checkedTrackColor = AccentIndigo,
            ),
        )
    }
}

@Composable
private fun StreamsTab(
    state: MainUiState,
    viewModel: MainViewModel,
) {
    Column(
        modifier = Modifier
            .fillMaxSize()
            .padding(14.dp),
        verticalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.CenterVertically,
        ) {
            InfoLabel(
                title = "Available Streams",
                explanation = "Lists every video and audio stream exposed by the platform so you can pick an exact resolution, frame rate, and codec to download.",
                color = TextPrimary,
                fontWeight = FontWeight.Bold,
                fontSize = 15.sp,
            )
            OutlinedButton(
                onClick = { viewModel.inspectStreams() },
                enabled = state.urlInput.isNotBlank() && !state.isInspectingStreams && state.engineStatus == EngineStatus.READY,
                border = BorderStroke(1.dp, BorderSubtle),
            ) {
                Icon(Icons.Default.Refresh, contentDescription = null, modifier = Modifier.size(14.dp), tint = AccentSky)
                Spacer(Modifier.width(4.dp))
                Text("Refresh", fontSize = 12.sp, color = TextPrimary)
            }
        }

        Text(state.streamsHeader, color = TextSecondary, fontSize = 12.sp)

        if (state.isInspectingStreams) {
            Card(
                colors = CardDefaults.cardColors(containerColor = SurfaceCardAlt),
                border = BorderStroke(1.dp, BorderSubtle),
                modifier = Modifier.fillMaxWidth(),
            ) {
                Column(
                    modifier = Modifier
                        .fillMaxWidth()
                        .padding(24.dp),
                    horizontalAlignment = Alignment.CenterHorizontally,
                    verticalArrangement = Arrangement.spacedBy(12.dp),
                ) {
                    CircularProgressIndicator(color = AccentSky, strokeWidth = 3.dp)
                    Text(
                        "Inspecting available video & audio streams...",
                        color = TextPrimary,
                        fontWeight = FontWeight.SemiBold,
                        fontSize = 13.sp,
                    )
                    LinearProgressIndicator(
                        modifier = Modifier
                            .fillMaxWidth(0.75f)
                            .height(4.dp)
                            .clip(RoundedCornerShape(2.dp)),
                        color = AccentIndigo,
                        trackColor = BorderSubtle,
                    )
                }
            }
        } else {
            LazyColumn(
                verticalArrangement = Arrangement.spacedBy(8.dp),
                modifier = Modifier.weight(1f),
            ) {
                items(state.streams, key = { "${it.formatId}_${it.extension}" }) { format ->
                    StreamRowCard(
                        format = format,
                        onDownloadClick = { viewModel.startDownload(explicitFormatId = format.formatId) },
                    )
                }
            }
        }
    }
}

@Composable
private fun StreamRowCard(
    format: StreamFormat,
    onDownloadClick: () -> Unit,
) {
    Card(
        colors = CardDefaults.cardColors(containerColor = SurfaceCard),
        shape = RoundedCornerShape(10.dp),
    ) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(12.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Column(
                modifier = Modifier.weight(1f),
                verticalArrangement = Arrangement.spacedBy(4.dp),
            ) {
                // Resolution + Extension pill grouped cleanly in a Row so they never overlap
                Row(
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    Text(
                        text = format.resolutionFormatted,
                        color = AccentMint,
                        fontWeight = FontWeight.Bold,
                        fontSize = 14.sp,
                    )
                    Box(
                        modifier = Modifier
                            .clip(RoundedCornerShape(4.dp))
                            .background(BorderSubtle)
                            .padding(horizontal = 6.dp, vertical = 2.dp),
                    ) {
                        Text(
                            text = format.extension.uppercase(Locale.US),
                            color = TextSecondary,
                            fontSize = 10.sp,
                            fontWeight = FontWeight.SemiBold,
                        )
                    }
                    Text(
                        text = format.filesizeFormatted,
                        color = TextSecondary,
                        fontSize = 12.sp,
                    )
                }
                Text(
                    text = format.codecSummary,
                    color = TextPrimary,
                    fontSize = 12.sp,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
                if (!format.formatNote.isNullOrBlank()) {
                    Text(
                        text = format.formatNote,
                        color = TextMuted,
                        fontSize = 11.sp,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                    )
                }
            }

            Button(
                onClick = onDownloadClick,
                contentPadding = PaddingValues(horizontal = 12.dp, vertical = 6.dp),
                shape = RoundedCornerShape(8.dp),
                colors = ButtonDefaults.buttonColors(containerColor = AccentIndigo),
            ) {
                Icon(Icons.Default.Bolt, contentDescription = null, modifier = Modifier.size(14.dp), tint = Color.White)
                Spacer(Modifier.width(4.dp))
                Text(LocalAppStrings.current.get, fontSize = 12.sp, fontWeight = FontWeight.Bold, color = Color.White)
            }
        }
    }
}

@Composable
private fun HistoryTab(
    state: MainUiState,
    viewModel: MainViewModel,
    context: Context,
) {
    Column(
        modifier = Modifier
            .fillMaxSize()
            .padding(14.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.spacedBy(8.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            OutlinedTextField(
                value = state.historySearch,
                onValueChange = { viewModel.onHistorySearchChanged(it) },
                placeholder = { Text("Search downloads...", color = TextMuted, fontSize = 13.sp) },
                singleLine = true,
                modifier = Modifier.weight(1f),
                colors = OutlinedTextFieldDefaults.colors(
                    focusedBorderColor = AccentIndigo,
                    unfocusedBorderColor = BorderSubtle,
                    focusedTextColor = TextPrimary,
                    unfocusedTextColor = TextPrimary,
                ),
            )
            IconButton(onClick = { viewModel.clearHistory() }) {
                Icon(Icons.Default.DeleteOutline, contentDescription = "Clear History", tint = ErrorRed)
            }
        }

        if (state.isLoadingHistory) {
            LinearProgressIndicator(
                modifier = Modifier
                    .fillMaxWidth()
                    .height(3.dp),
                color = AccentSky,
                trackColor = BorderSubtle,
            )
        }

        if (state.history.isEmpty() && !state.isLoadingHistory) {
            Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
                Text("No downloads yet.", color = TextMuted, fontSize = 14.sp)
            }
        } else {
            LazyColumn(
                verticalArrangement = Arrangement.spacedBy(8.dp),
                modifier = Modifier.weight(1f),
            ) {
                items(state.history, key = { it.id }) { item ->
                    HistoryRowCard(item = item, context = context)
                }
            }
        }
    }
}

@Composable
private fun HistoryRowCard(item: HistoryEntry, context: Context) {
    val isImageFile = remember(item.filePath) {
        val lower = item.filePath.lowercase()
        lower.endsWith(".jpg") || lower.endsWith(".jpeg") || lower.endsWith(".png") || lower.endsWith(".webp") || lower.endsWith(".gif")
    }
    val localImageFile = remember(item.filePath, isImageFile) {
        if (isImageFile && item.filePath.isNotBlank()) File(item.filePath).takeIf { it.exists() } else null
    }

    Card(
        colors = CardDefaults.cardColors(containerColor = SurfaceCard),
        shape = RoundedCornerShape(10.dp),
    ) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(12.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            if (localImageFile != null) {
                SubcomposeAsyncImage(
                    model = localImageFile,
                    contentDescription = item.title,
                    contentScale = ContentScale.Crop,
                    modifier = Modifier
                        .size(44.dp)
                        .clip(RoundedCornerShape(8.dp))
                        .border(1.dp, BorderSubtle, RoundedCornerShape(8.dp)),
                )
            }

            Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(3.dp)) {
                Text(
                    text = item.title,
                    color = TextPrimary,
                    fontWeight = FontWeight.SemiBold,
                    fontSize = 13.sp,
                    maxLines = 2,
                    overflow = TextOverflow.Ellipsis,
                )
                Text(
                    text = "${item.platform} • ${item.dateFormatted}",
                    color = TextSecondary,
                    fontSize = 11.sp,
                )
            }

            IconButton(onClick = { openMediaFile(context, item.filePath) }) {
                Icon(
                    if (isImageFile) Icons.Default.Image else Icons.Default.PlayArrow,
                    contentDescription = LocalAppStrings.current.open,
                    tint = if (isImageFile) SuccessGreen else AccentBlue,
                )
            }
            IconButton(onClick = { shareMediaFile(context, item.filePath) }) {
                Icon(Icons.Default.Share, contentDescription = LocalAppStrings.current.share, tint = TextSecondary)
            }
        }
    }
}

@Composable
private fun LogsTab(
    state: MainUiState,
    viewModel: MainViewModel,
    context: Context,
) {
    val filteredLogs = remember(state.logs, state.logFilter) {
        val f = state.logFilter.trim()
        if (f.isEmpty()) state.logs else state.logs.filter { it.formattedText.contains(f, ignoreCase = true) }
    }
    val listState = rememberLazyListState()

    LaunchedEffect(filteredLogs.size) {
        if (filteredLogs.isNotEmpty()) {
            listState.animateScrollToItem(filteredLogs.lastIndex)
        }
    }

    Column(
        modifier = Modifier
            .fillMaxSize()
            .padding(14.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.spacedBy(8.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            OutlinedTextField(
                value = state.logFilter,
                onValueChange = { viewModel.onLogFilterChanged(it) },
                placeholder = { Text("Filter logs...", color = TextMuted, fontSize = 13.sp) },
                singleLine = true,
                modifier = Modifier.weight(1f),
                colors = OutlinedTextFieldDefaults.colors(
                    focusedBorderColor = AccentIndigo,
                    unfocusedBorderColor = BorderSubtle,
                    focusedTextColor = TextPrimary,
                    unfocusedTextColor = TextPrimary,
                ),
            )
            IconButton(
                onClick = {
                    val full = filteredLogs.joinToString("\n") { it.formattedText }
                    copyToClipboard(context, "Universal Downloader Logs", full)
                },
            ) {
                Icon(Icons.Default.ContentCopy, contentDescription = "Copy All", tint = AccentSky)
            }
            IconButton(onClick = { viewModel.clearLogs() }) {
                Icon(Icons.Default.DeleteOutline, contentDescription = "Clear Logs", tint = ErrorRed)
            }
        }

        Box(
            modifier = Modifier
                .fillMaxWidth()
                .weight(1f)
                .clip(RoundedCornerShape(10.dp))
                .background(TerminalBg)
                .border(1.dp, BorderSubtle, RoundedCornerShape(10.dp))
                .padding(10.dp),
        ) {
            SelectionContainer {
                LazyColumn(
                    state = listState,
                    verticalArrangement = Arrangement.spacedBy(4.dp),
                ) {
                    items(filteredLogs, key = { it.id }) { entry ->
                        Text(
                            text = entry.formattedText,
                            color = severityColor(entry.severity),
                            fontFamily = FontFamily.Monospace,
                            fontSize = 11.sp,
                            lineHeight = 16.sp,
                        )
                    }
                }
            }
        }

        Text(
            text = "Showing ${filteredLogs.size} of ${state.logs.size} log lines",
            color = TextMuted,
            fontSize = 11.sp,
        )
    }
}

private fun severityColor(severity: LogSeverity): Color = when (severity) {
    LogSeverity.ERROR -> ErrorRed
    LogSeverity.WARNING -> WarningAmber
    LogSeverity.SUCCESS -> SuccessGreen
    LogSeverity.DEBUG -> TextSecondary
    LogSeverity.INFO -> AccentSky
}

private fun copyToClipboard(context: Context, label: String, text: String) {
    if (text.isBlank()) return
    val clipboard = context.getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
    clipboard.setPrimaryClip(ClipData.newPlainText(label, text))
    Toast.makeText(context, "Copied to clipboard", Toast.LENGTH_SHORT).show()
}

private fun openMediaFile(context: Context, path: String) {
    val file = File(path)
    if (!file.exists()) {
        Toast.makeText(context, "File no longer exists on device", Toast.LENGTH_SHORT).show()
        return
    }
    try {
        val uri = FileProvider.getUriForFile(context, "${context.packageName}.fileprovider", file)
        val ext = file.extension.lowercase(Locale.US)
        val mime = MimeTypeMap.getSingleton().getMimeTypeFromExtension(ext) ?: "video/*"
        val intent = Intent(Intent.ACTION_VIEW).apply {
            setDataAndType(uri, mime)
            addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
        }
        context.startActivity(Intent.createChooser(intent, "Open with"))
    } catch (_: Exception) {
        Toast.makeText(context, "No compatible media player found", Toast.LENGTH_SHORT).show()
    }
}

private fun shareMediaFile(context: Context, path: String) {
    val file = File(path)
    if (!file.exists()) {
        Toast.makeText(context, "File no longer exists on device", Toast.LENGTH_SHORT).show()
        return
    }
    try {
        val uri = FileProvider.getUriForFile(context, "${context.packageName}.fileprovider", file)
        val ext = file.extension.lowercase(Locale.US)
        val mime = MimeTypeMap.getSingleton().getMimeTypeFromExtension(ext) ?: "*/*"
        val intent = Intent(Intent.ACTION_SEND).apply {
            type = mime
            putExtra(Intent.EXTRA_STREAM, uri)
            addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
        }
        context.startActivity(Intent.createChooser(intent, "Share media"))
    } catch (_: Exception) {
        Toast.makeText(context, "Unable to share file", Toast.LENGTH_SHORT).show()
    }
}

private fun openExternalUrl(context: Context, url: String) {
    try {
        val intent = Intent(Intent.ACTION_VIEW, Uri.parse(url))
        context.startActivity(intent)
    } catch (_: Exception) {
        Toast.makeText(context, "Unable to open browser", Toast.LENGTH_SHORT).show()
    }
}

private fun installDownloadedApk(context: Context, apkPath: String) {
    try {
        val file = File(apkPath)
        val uri = FileProvider.getUriForFile(context, "${context.packageName}.fileprovider", file)
        val intent = Intent(Intent.ACTION_VIEW).apply {
            setDataAndType(uri, "application/vnd.android.package-archive")
            addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_GRANT_READ_URI_PERMISSION)
        }
        context.startActivity(intent)
    } catch (_: Exception) {
        Toast.makeText(context, "Unable to launch APK installer", Toast.LENGTH_SHORT).show()
    }
}

private data class ChangeLogHighlight(
    val icon: androidx.compose.ui.graphics.vector.ImageVector,
    val tint: Color,
    val title: String,
    val description: String,
)

@Composable
internal fun ChangeLogDialog(
    language: AppLanguage,
    onDismiss: () -> Unit,
    onViewOnline: () -> Unit,
) {
    val strings = stringsFor(language)
    val layoutDir = if (language == AppLanguage.AR) LayoutDirection.Rtl else LayoutDirection.Ltr
    val highlights = listOf(
        ChangeLogHighlight(
            icon = Icons.Filled.QrCodeScanner,
            tint = Color(0xFF818CF8),
            title = if (language == AppLanguage.AR) "ماسح QR مدمج بكاميرا الهاتف لنقل Wi-Fi" else "Built-In Camera QR Scanner (Wi-Fi)",
            description = if (language == AppLanguage.AR) "امسح رمز QR من الحاسوب لبدء النقل فوراً بدون الحاجة للصق الرابط." else "Scan Desktop's QR code directly with the camera to start local Wi-Fi transfer immediately.",
        ),
        ChangeLogHighlight(
            icon = Icons.AutoMirrored.Filled.PlaylistAddCheck,
            tint = Color(0xFF38BDF8),
            title = if (language == AppLanguage.AR) "منتقي قوائم التشغيل والقنوات المرئي" else "Visual Playlist & Channel Picker",
            description = if (language == AppLanguage.AR) "عاين قائمة التشغيل بالصور المصغرة والحجم التقديري واختر الفيديوهات المطلوبة فقط." else "Preview playlist entries with thumbnails, durations, and estimated size to download only selected clips.",
        ),
        ChangeLogHighlight(
            icon = Icons.Filled.ContentCut,
            tint = Color(0xFFF472B6),
            title = if (language == AppLanguage.AR) "استوديو الضغط والقص (Discord / WhatsApp)" else "Media Shrink & Clip Studio",
            description = if (language == AppLanguage.AR) "اضغط الفيديو لـ Discord أو WhatsApp وقص المقاطع بدون فقدان جودة." else "1-tap Discord (< 10 MB) and WhatsApp compression presets plus lossless video/audio trimming.",
        ),
        ChangeLogHighlight(
            icon = Icons.Filled.Mic,
            tint = Color(0xFF4ADE80),
            title = if (language == AppLanguage.AR) "فصل الصوت والكاريوكي وحجم APK أصغر" else "Karaoke Stem Separator & Slimmer APK",
            description = if (language == AppLanguage.AR) "افصل الغناء والموسيقى محلياً بـ FFmpeg مع تقليص حجم التثبيت بأكثر من 50% عبر R8." else "Separate vocals and instrumentals offline with FFmpeg alongside 50%+ smaller R8-shrunk APK builds.",
        ),
    )

    CompositionLocalProvider(LocalLayoutDirection provides layoutDir) {
        AlertDialog(
            onDismissRequest = onDismiss,
            containerColor = SurfaceCard,
            shape = RoundedCornerShape(16.dp),
            title = {
                Text(strings.whatsNewTitle, color = TextPrimary, fontWeight = FontWeight.Bold, fontSize = 18.sp)
            },
            text = {
                Column(
                    verticalArrangement = Arrangement.spacedBy(10.dp),
                    modifier = Modifier
                        .fillMaxWidth()
                        .verticalScroll(rememberScrollState()),
                ) {
                    Text(
                        text = strings.whatsNewSubtitle,
                        color = TextSecondary,
                        fontSize = 12.sp,
                    )

                    Surface(
                        color = SurfaceCardAlt,
                        shape = RoundedCornerShape(8.dp),
                        border = BorderStroke(1.dp, BorderSubtle),
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Column(
                            modifier = Modifier.padding(12.dp),
                            verticalArrangement = Arrangement.spacedBy(8.dp),
                        ) {
                            highlights.forEach { item ->
                                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                                    Icon(
                                        imageVector = item.icon,
                                        contentDescription = null,
                                        tint = item.tint,
                                        modifier = Modifier.padding(top = 2.dp).size(16.dp),
                                    )
                                    Column {
                                        Text(
                                            item.title,
                                            fontWeight = FontWeight.Bold,
                                            fontSize = 12.sp,
                                            color = TextPrimary,
                                        )
                                        Text(
                                            item.description,
                                            fontSize = 11.sp,
                                            color = TextMuted,
                                        )
                                    }
                                }
                            }
                        }
                    }
                }
            },
            confirmButton = {
                Button(
                    onClick = onDismiss,
                    colors = ButtonDefaults.buttonColors(containerColor = AccentIndigo),
                ) {
                    Text(strings.gotIt, color = Color.White, fontWeight = FontWeight.Bold)
                }
            },
            dismissButton = {
                TextButton(onClick = onViewOnline) {
                    Text(strings.viewFullChangelog, color = AccentSky, fontSize = 11.sp)
                }
            },
        )
    }
}

@androidx.annotation.OptIn(UnstableApi::class)
private fun createMediaSourceForClipPreview(
    context: Context,
    videoUrl: String,
    audioUrl: String?,
): MediaSource {
    val httpFactory = DefaultHttpDataSource.Factory()
        .setUserAgent("Mozilla/5.0 (Linux; Android 14) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/134.0.0.0 Mobile Safari/537.36")
        .setAllowCrossProtocolRedirects(true)
        .setConnectTimeoutMs(10_000)
        .setReadTimeoutMs(12_000)
    val factory = DefaultMediaSourceFactory(context).setDataSourceFactory(httpFactory)
    val videoSource = factory.createMediaSource(MediaItem.fromUri(videoUrl))
    return if (!audioUrl.isNullOrBlank() && audioUrl != videoUrl) {
        val audioSource = factory.createMediaSource(MediaItem.fromUri(audioUrl))
        MergingMediaSource(videoSource, audioSource)
    } else {
        videoSource
    }
}

@androidx.annotation.OptIn(UnstableApi::class)
private fun createConfiguredClipPlayerView(context: Context): PlayerView {
    return PlayerView(context).apply {
        useController = false
        resizeMode = AspectRatioFrameLayout.RESIZE_MODE_FIT
        setShutterBackgroundColor(android.graphics.Color.rgb(9, 10, 15))
    }
}

private fun formatClipSpeedLabel(speed: Float): String {
    val rounded = kotlin.math.round(speed * 100f) / 100f
    return if (kotlin.math.abs(rounded - kotlin.math.round(rounded)) < 0.01f) {
        "${rounded.toInt()}x"
    } else {
        "${rounded}x"
    }
}

@Composable
private fun DualRingSpinner(modifier: Modifier = Modifier) {
    val transition = rememberInfiniteTransition(label = "DualRingSpinner")
    val outerAngle by transition.animateFloat(
        initialValue = 0f,
        targetValue = 360f,
        animationSpec = infiniteRepeatable(
            animation = tween(durationMillis = 850, easing = LinearEasing),
            repeatMode = RepeatMode.Restart,
        ),
        label = "OuterRingClockwise",
    )
    val innerAngle by transition.animateFloat(
        initialValue = 360f,
        targetValue = 0f,
        animationSpec = infiniteRepeatable(
            animation = tween(durationMillis = 1100, easing = LinearEasing),
            repeatMode = RepeatMode.Restart,
        ),
        label = "InnerRingCounterClockwise",
    )

    Canvas(modifier = modifier) {
        val diameter = size.minDimension
        val outerStroke = (diameter * 0.125f).coerceIn(2f, 8f)
        val innerStroke = (diameter * 0.105f).coerceIn(1.5f, 6f)
        val inset = diameter * 0.24f

        drawCircle(
            color = Color(0x3338BDF8),
            radius = (diameter - outerStroke) / 2f,
            style = Stroke(width = outerStroke * 0.75f),
        )
        drawArc(
            color = Color(0xFF22D3EE),
            startAngle = outerAngle,
            sweepAngle = 245f,
            useCenter = false,
            topLeft = Offset(outerStroke / 2f, outerStroke / 2f),
            size = Size(diameter - outerStroke, diameter - outerStroke),
            style = Stroke(width = outerStroke, cap = StrokeCap.Round),
        )
        val innerDim = (diameter - inset * 2f).coerceAtLeast(4f)
        drawArc(
            color = Color(0xFF818CF8),
            startAngle = innerAngle + 35f,
            sweepAngle = 210f,
            useCenter = false,
            topLeft = Offset(inset, inset),
            size = Size(innerDim, innerDim),
            style = Stroke(width = innerStroke, cap = StrokeCap.Round),
        )
    }
}
