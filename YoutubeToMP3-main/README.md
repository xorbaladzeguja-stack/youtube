# YouTube Downloader — Android (.NET MAUI)

Android port of the original **YoutubeToMP3** Windows Forms app (kept untouched in [`legacy-windows/`](legacy-windows)).

```
src/YouTubeDownloader/   .NET 8 MAUI Android app
  Models/                enums, MediaInfo, HistoryRecord, formatting helpers
  Services/              URL validation, metadata, download queue, MediaCodec transcoder,
                         MediaStore storage, MediaPlayer, foreground service, history/settings
  ViewModels/            CommunityToolkit.Mvvm view models
  Views/                 Home · Downloads · History · Settings (bottom tab bar)
legacy-windows/          original WinForms project (unchanged)
.github/workflows/       CI that builds a signed APK
```

## What it does

| Screen | Features |
|---|---|
| **Home** | URL field, clipboard paste, validation, *Analyze* (title, duration, size, thumbnail), MP3/OGG/AAC selector, bitrate picker, animated Download button, queue with **real** progress (bytes/Content-Length), size, cancel |
| **Downloads** | Saved files with format + size; play/pause (Android `MediaPlayer`), open in another app, share, delete |
| **History** | Every job with date and Completed/Failed/Cancelled status (+ error reason) |
| **Settings** | System/Light/Dark theme, default format, default location (Music or Downloads), About, Clear history |

Robustness: resumable downloads (HTTP `Range`), automatic retry with back-off on network drops, cancel at any stage,
foreground service + notification so downloads continue in the background, no storage permission needed (MediaStore, Android 10+).

## ⚠️ Important differences from the desktop app

| Original | Android version | Why |
|---|---|---|
| `YoutubeExplode` downloaded any YouTube video | **YouTube links are analyzed (title/thumbnail via YouTube's public oEmbed) but not downloaded.** Direct links to audio/video files you have rights to are downloaded. | YouTube's Terms of Service forbid saving its content outside YouTube's own features, and an app cannot verify that a video is licensed for download. Use YouTube Premium/offline instead. |
| `MediaToolkit` + `ffmpeg.exe` | Android `MediaExtractor`/`MediaCodec`/`MediaMuxer` | `ffmpeg.exe` is Windows-only. |
| `.aac` (ADTS) output | AAC in an **`.m4a`** container | Android's muxer can't write raw ADTS. Same codec (AAC-LC). |
| `.ogg` | `.ogg` (Opus) | Needs Android 10+ (minSdk is 29). |
| MP3 encoding via ffmpeg/LAME | **MP3 = lossless copy if the source is already MP3; otherwise an error asks you to choose AAC/OGG** | Android has no MP3 *encoder*. To add real MP3 encoding, integrate an FFmpeg/LAME binding behind `AudioTranscoder.ConvertAsync` (the only place that needs changing). |
| `SaveFileDialog` | MediaStore → `Music/YouTube Downloader` or `Download/YouTube Downloader` | Scoped storage. |
| URL list box (multi download) | Download queue | Same idea, with progress per item. |
| Dark-mode menu item | Theme setting | |
| "Check for update" (PackJC GitHub releases) | Removed | Those releases are Windows binaries, not APKs. |
| Unused packages (NAudio, TagLibSharp, Concentus, Newtonsoft.Json) | Dropped | Were referenced but never used. |

## Build the APK

### Option A – GitHub Actions (no local setup)
Push the repo to GitHub → **Actions → Build Android APK → Run workflow** → download the `YouTubeDownloader-apk` artifact.

### Option B – locally
Requirements: .NET 8 SDK, JDK 17 (Android SDK is installed by the workload/first build; accept the licenses).

```bash
dotnet workload install maui-android

# one-time: create a signing key
keytool -genkey -v -keystore ytdl.keystore -alias ytdl -keyalg RSA -keysize 2048 -validity 10000

dotnet publish src/YouTubeDownloader/YouTubeDownloader.csproj -f net8.0-android -c Release \
  -p:AndroidKeyStore=true -p:AndroidSigningKeyStore=ytdl.keystore \
  -p:AndroidSigningKeyAlias=ytdl -p:AndroidSigningKeyPass=YOUR_PASS -p:AndroidSigningStorePass=YOUR_PASS \
  -p:AcceptAndroidSDKLicenses=True
```
The APK is in `src/YouTubeDownloader/bin/Release/net8.0-android/publish/*-Signed.apk`. Copy it to your phone and install it
(allow "install unknown apps"), or `adb install <file>.apk`.

Quick debug run on a connected device/emulator: `dotnet build -t:Run -f net8.0-android src/YouTubeDownloader`
(or open the folder in Visual Studio 2022 / VS Code with the .NET MAUI extension).

## Testing it with a real file
Paste any direct `https://…/file.mp3|m4a|ogg|wav|mp4` URL you may legally download (your own server, Internet Archive, a CC-licensed podcast),
tap **Analyze**, tick the rights checkbox, choose **AAC** or **OGG**, **Download**.
