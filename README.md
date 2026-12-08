# yt-dlp Desktop

A Windows app for downloading video or MP3 audio with [yt-dlp](https://github.com/yt-dlp/yt-dlp). Each copy runs on the computer that opens it. There is no hosted downloader or account to create.

## Start here

1. Open [Releases](../../releases) and download **YtDlpDesktop-win-x64.zip**.
2. Extract the ZIP, then double-click **YtDlpDesktop.exe**.
3. Click **Set up tools** once. The app downloads yt-dlp, FFmpeg, and Deno for your Windows account.
4. Paste a media link, select a format and save folder, then click **Download**.
5. Click **Open folder** to find the file.

The release is for 64-bit Windows 10 or 11. Use it for media you own or have permission to download.

- **Best available video** lets yt-dlp choose the highest-quality available video and audio. The file extension depends on the source.
- **Up to 1080p** and **Up to 720p** cap the video resolution. **MP3** extracts audio.
- **Download playlist when linked** controls what happens when a video link also includes a playlist. A playlist-only link can still download the playlist.
- **Cancel** stops the current job. yt-dlp may leave partial files in the destination so a retry can resume.
- **Update yt-dlp** refreshes the downloader. If a site stops working, update and retry. The activity log shows errors reported by yt-dlp.

The app saves its tools under `%LOCALAPPDATA%\YtDlpDesktop\tools` and verifies the publishers' SHA-256 checksums during setup. Setup connects to GitHub and [Gyan's FFmpeg builds](https://www.gyan.dev/ffmpeg/builds/). yt-dlp connects to the media provider to fetch the media. The app has no telemetry or server of its own.

## Build from source

Install the .NET 10 SDK on Windows. Run from the repository root:

```powershell
dotnet run
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -o publish
```

The **Windows build** workflow builds a ZIP on pushes to the default branch. To publish a release from GitHub, select **Actions → Windows build → Run workflow**, then enter a new version tag such as `v0.1.0`. Pushing a version tag also publishes a release.
