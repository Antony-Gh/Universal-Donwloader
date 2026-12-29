# Package Managers, F-Droid & Release Signing Setup

Universal Media Downloader automatically generates verified package manifests (`UniversalDownloader-v<ver>-package-manifests.7z`) during every GitHub Release.

## Optional GitHub Repository Secrets

Configure these secrets in **Settings → Secrets and variables → Actions** to activate fully automated signing and package-manager publishing:

| Secret Name | Purpose |
| :--- | :--- |
| `WINDOWS_CERT_PFX_BASE64` | Base64-encoded PKCS#12 (`.pfx`) Authenticode certificate for signing `UniversalDownloader.exe` & Setup binaries. |
| `WINDOWS_CERT_PASSWORD` | Password for the `.pfx` signing certificate. |
| `ANDROID_KEYSTORE_BASE64` | Base64-encoded `.jks` keystore for production Android APK signing. |
| `ANDROID_KEYSTORE_PASSWORD` / `ANDROID_KEY_ALIAS` / `ANDROID_KEY_PASSWORD` | Keystore credentials used by `android/app/build.gradle.kts`. |
| `WINGET_GITHUB_TOKEN` | GitHub PAT (`public_repo`) used by `wingetcreate` in `release.yml` to submit WinGet manifest PRs to `microsoft/winget-pkgs`. |
| `HOMEBREW_TAP_TOKEN` | GitHub PAT (`repo`) used to push updated `Casks/universal-downloader.rb` commits into your Homebrew tap (`Antony-Gh/homebrew-tap` or `vars.HOMEBREW_TAP_REPO`). |

## Distribution Directories

- **WinGet**: `packaging/winget/manifests/a/Antony-Gh/UniversalDownloader/<version>/`
- **Homebrew Cask**: `packaging/homebrew/Casks/universal-downloader.rb`
- **F-Droid / IzzyOnDroid**: `packaging/fdroid/com.universaldownloader.app.yml` + `fastlane/metadata/android/{en-US,ar}/`
