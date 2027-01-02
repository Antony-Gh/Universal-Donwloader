cask "universal-downloader" do
  arch arm: "arm64", intel: "x64"

  version "6.11.0"
  sha256 arm:   "0000000000000000000000000000000000000000000000000000000000000000",
         intel: "0000000000000000000000000000000000000000000000000000000000000000"

  url "https://github.com/Antony-Gh/Universal-Donwloader/releases/download/v#{version}/UniversalDownloader-v#{version}-macos-#{arch}.dmg",
      verified: "github.com/Antony-Gh/Universal-Donwloader/"
  name "Universal Media Downloader"
  desc "Cross-platform video, audio, and playlist downloader backed by yt-dlp and FFmpeg"
  homepage "https://github.com/Antony-Gh/Universal-Donwloader"

  livecheck do
    url :url
    strategy :github_latest
  end

  depends_on macos: ">= :monterey"

  app "Universal Media Downloader.app"

  zap trash: [
    "~/.config/universal-downloader",
    "~/.universal_downloader",
    "~/Library/Application Support/UniversalDownloader",
  ]
end
