package com.universaldownloader.app

import com.universaldownloader.app.model.QualityOption
import com.universaldownloader.app.ui.i18n.AppLanguage
import com.universaldownloader.app.viewmodel.MainViewModel
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [34])
class MainViewModelTest {

    @Test
    fun mainViewModel_queueLifecycleLanguageToggleAndFormatHintWorkCleanly() {
        val app = RuntimeEnvironment.getApplication() as UniversalDownloaderApp
        val vm = MainViewModel(app)

        // Initial tab & changelog open/dismiss transitions
        vm.selectTab(2)
        assertEquals(2, vm.uiState.value.selectedTab)

        vm.openChangeLogDialog()
        assertTrue(vm.uiState.value.showChangeLogDialog)
        vm.dismissChangeLogDialog()
        assertFalse(vm.uiState.value.showChangeLogDialog)

        // Language toggle switches EN <-> AR cleanly
        val startLang = vm.uiState.value.language
        vm.toggleLanguage()
        val toggledLang = if (startLang == AppLanguage.EN) AppLanguage.AR else AppLanguage.EN
        assertEquals(toggledLang, vm.uiState.value.language)
        vm.toggleLanguage()
        assertEquals(startLang, vm.uiState.value.language)

        // Deep-link format hint configures Audio quality and strips #mp3 fragment
        vm.onUrlChanged("https://www.youtube.com/watch?v=dQw4w9WgXcQ#mp3", immediate = false)
        assertEquals("https://www.youtube.com/watch?v=dQw4w9WgXcQ", vm.uiState.value.urlInput)
        assertEquals(QualityOption.AUDIO_MP3, vm.uiState.value.options.quality)

        // Queue operations: add two URLs, reorder up/down, and remove item
        vm.addToQueue()
        vm.onUrlChanged("https://vimeo.com/123456", immediate = false)
        vm.addToQueue()

        val initialQueue = vm.uiState.value.queue
        assertEquals(2, initialQueue.size)
        val firstId = initialQueue[0].id
        val secondId = initialQueue[1].id

        vm.moveQueueItemUp(secondId)
        assertEquals(listOf(secondId, firstId), vm.uiState.value.queue.map { it.id })

        vm.moveQueueItemDown(secondId)
        assertEquals(listOf(firstId, secondId), vm.uiState.value.queue.map { it.id })

        vm.removeQueueItem(firstId)
        assertEquals(listOf(secondId), vm.uiState.value.queue.map { it.id })

        // Batch queue import skips invalid lines & duplicates while keeping order
        val addedCount = vm.addBatchToQueue(
            """
            not a url
            https://vimeo.com/123456
            udloader://https://youtu.be/abc12345678
            https://youtu.be/abc12345678
            https://www.tiktok.com/@creator/video/9988776655
            """.trimIndent(),
        )
        assertEquals(2, addedCount)
        assertEquals(
            listOf(
                "https://vimeo.com/123456",
                "https://www.youtube.com/watch?v=abc12345678",
                "https://www.tiktok.com/@creator/video/9988776655",
            ),
            vm.uiState.value.queue.map { it.url },
        )
        assertEquals(0, vm.addBatchToQueue("   \ninvalid"))

        // Refresh URL dialog validation & open/close transitions
        vm.openRefreshUrlDialog(currentUrl = "https://vimeo.com/123456")
        assertTrue(vm.uiState.value.isRefreshingUrlDialogOpen)
        vm.probeAndApplyRefreshUrl("   ")
        assertEquals("Please enter a valid URL.", vm.uiState.value.refreshUrlStatusMessage)
        vm.closeRefreshUrlDialog()
        assertFalse(vm.uiState.value.isRefreshingUrlDialogOpen)
    }
}
