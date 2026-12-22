package com.universaldownloader.app

import android.app.Application
import android.app.NotificationChannel
import android.app.NotificationManager
import android.os.Build
import com.universaldownloader.app.data.HistoryStore
import com.universaldownloader.app.data.PreferencesStore
import com.universaldownloader.app.data.SubscriptionStore
import com.universaldownloader.app.engine.DownloaderRepository

class UniversalDownloaderApp : Application() {

    lateinit var repository: DownloaderRepository
        private set

    lateinit var historyStore: HistoryStore
        private set

    lateinit var preferencesStore: PreferencesStore
        private set

    lateinit var subscriptionStore: SubscriptionStore
        private set

    override fun onCreate() {
        super.onCreate()
        repository = DownloaderRepository(this)
        historyStore = HistoryStore(this)
        preferencesStore = PreferencesStore(this)
        subscriptionStore = SubscriptionStore(this)
        setupCrashHandler()
        createNotificationChannels()
    }

    private fun setupCrashHandler() {
        val defaultHandler = Thread.getDefaultUncaughtExceptionHandler()
        Thread.setDefaultUncaughtExceptionHandler { thread, throwable ->
            try {
                android.util.Log.e("UniversalDownloader", "Uncaught application crash", throwable)
                if (preferencesStore.isTelemetryEnabled()) {
                    val installId = preferencesStore.getOrCreateInstallId()
                    val t = Thread({
                        repository.recordCrashBlocking(installId, throwable, preferencesStore)
                    }, "UD-AndroidCrash")
                    t.isDaemon = true
                    t.start()
                    t.join(2500)
                }
            } catch (_: Exception) {}
            defaultHandler?.uncaughtException(thread, throwable)
        }
    }

    private fun createNotificationChannels() {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            val channel = NotificationChannel(
                CHANNEL_DOWNLOADS,
                getString(R.string.notification_channel_downloads),
                NotificationManager.IMPORTANCE_LOW,
            ).apply {
                description = getString(R.string.notification_channel_downloads_desc)
            }
            val manager = getSystemService(NotificationManager::class.java)
            manager.createNotificationChannel(channel)
        }
    }

    companion object {
        const val CHANNEL_DOWNLOADS = "downloads_channel"
    }
}
