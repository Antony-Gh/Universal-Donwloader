package com.universaldownloader.app

import com.universaldownloader.app.ui.i18n.AppLanguage
import com.universaldownloader.app.ui.i18n.stringsFor
import com.universaldownloader.app.ui.screens.ChangeLogDialog
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.compose.ui.test.performScrollTo
import org.junit.Assert.assertEquals
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [34], qualifiers = "w412dp-h915dp-xxhdpi")
class MainScreenUiTest {

    @get:Rule
    val composeRule = createComposeRule()

    @Test
    fun changeLogDialog_rendersEnglishHighlightsWithoutEmojiIconsAndHandlesClicks() {
        var dismissedCount = 0
        var openedOnlineCount = 0
        val strings = stringsFor(AppLanguage.EN)

        composeRule.setContent {
            ChangeLogDialog(
                language = AppLanguage.EN,
                onDismiss = { dismissedCount++ },
                onViewOnline = { openedOnlineCount++ },
            )
        }

        composeRule.onNodeWithText(strings.whatsNewTitle).assertIsDisplayed()
        composeRule.onNodeWithText("Built-In Camera QR Scanner (Wi-Fi)").performScrollTo().assertIsDisplayed()
        composeRule.onNodeWithText("Visual Playlist & Channel Picker").performScrollTo().assertIsDisplayed()
        composeRule.onNodeWithText("Media Shrink & Clip Studio").performScrollTo().assertIsDisplayed()
        composeRule.onNodeWithText("Karaoke Stem Separator & Slimmer APK").performScrollTo().assertIsDisplayed()

        // Ensure text emojis were completely replaced by Material vector Icons
        listOf("📷", "📋", "✂️", "🎤").forEach { emoji ->
            composeRule.onNodeWithText(emoji).assertDoesNotExist()
        }

        composeRule.onNodeWithText(strings.gotIt).performClick()
        assertEquals(1, dismissedCount)

        composeRule.onNodeWithText(strings.viewFullChangelog).performClick()
        assertEquals(1, openedOnlineCount)
    }

    @Test
    fun changeLogDialog_rendersArabicLocalizedHighlights() {
        val strings = stringsFor(AppLanguage.AR)

        composeRule.setContent {
            ChangeLogDialog(
                language = AppLanguage.AR,
                onDismiss = {},
                onViewOnline = {},
            )
        }

        composeRule.onNodeWithText(strings.whatsNewTitle).assertIsDisplayed()
        composeRule.onNodeWithText("ماسح QR مدمج بكاميرا الهاتف لنقل Wi-Fi").performScrollTo().assertIsDisplayed()
        composeRule.onNodeWithText("منتقي قوائم التشغيل والقنوات المرئي").performScrollTo().assertIsDisplayed()
        composeRule.onNodeWithText("استوديو الضغط والقص (Discord / WhatsApp)").performScrollTo().assertIsDisplayed()
        composeRule.onNodeWithText("فصل الصوت والكاريوكي وحجم APK أصغر").performScrollTo().assertIsDisplayed()
        composeRule.onNodeWithText(strings.gotIt).assertIsDisplayed()
    }
}
