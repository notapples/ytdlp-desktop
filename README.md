<p align="center">
  <img src="assets/project-logo.png" width="128" alt="yt-dlp Desktop logo">
</p>

# yt-dlp Desktop

[![Download yt-dlp Desktop for Windows](https://img.shields.io/badge/Download-Windows%20x64-2ea44f?style=for-the-badge&logo=windows)](https://github.com/notapples/ytdlp-desktop/releases/latest/download/YtDlpDesktop-win-x64.zip)


yt-dlp Desktop is a **Windows GUI for yt-dlp**. Download videos and playlists, extract audio with cover art, or save only part of a video (set a start and end time) — all without typing commands. Paste one link per line, pick a format and download now or queue a batch.

[Download the app for Windows 10 or 11 (x64)](https://github.com/notapples/ytdlp-desktop/releases/latest) · [First-time setup](#get-started) · [Save part of a video](#save-part-of-a-video) · [FAQ](#frequently-asked-questions)

The same interface supports **spotDL** for Spotify links, **gallery-dl** for image galleries and **Streamlink** for recording livestreams. After downloading the app, you can optionally install its helper tools (FFmpeg, FFprobe and Deno) from **Settings → Set up tools**.

**Automatic format** selects MP3 for Spotify and MP4 for YouTube, even in a mixed batch. Select a specific source to save a different format preference.

### Smaller app updates

Starting with v0.7.13, the updater shows progress, speed and estimated time left. It retries interrupted transfers twice, including when no data arrives for 20 seconds. Each retry restarts the transfer.

Upgrading from an older updater requires one full ZIP. Future releases can include a patch for the previous version. The app reuses unchanged blocks locally and verifies the patch, reconstructed executable and version before restarting. Skipped versions, incompatible patches and large changes use the full ZIP. Keep enough free space for the rebuilt executable.

### Export Spotify artist links

Install **spotDL** in **Settings → Set up tools**. Paste one full `https://open.spotify.com/artist/…` link and click **Preview discography**. Review track names and albums, then choose **Copy all links** or **Export TXT**. Each Spotify track ID appears once, one URL per line. No separate Python installation is needed with the bundled installer.

Preview requests metadata through spotDL without downloading audio. Results depend on Spotify access and spotDL's catalog support. Guest appearances and some editions may be missing. If you see a rate limit, try again later.

> **Want a Mac or Linux version?** yt-dlp Desktop currently runs only on Windows. [Request macOS support](https://github.com/notapples/ytdlp-desktop/issues/new?title=Request%20macOS%20support&body=I%27d%20use%20yt-dlp%20Desktop%20on%20macOS.%0A%0AmacOS%20version%20%28optional%29%3A%20) or [request Linux support](https://github.com/notapples/ytdlp-desktop/issues/new?title=Request%20Linux%20support&body=I%27d%20use%20yt-dlp%20Desktop%20on%20Linux.%0A%0ADistribution%20and%20version%20%28optional%29%3A%20). If someone has already [requested your platform](https://github.com/notapples/ytdlp-desktop/issues), add a 👍 to their request.

## What it can do

- Video & audio from yt-dlp sites (MP4/WebM/MKV up to 4K; MP3/M4A/Opus/FLAC/WAV; playlists, captions, thumbnails, metadata)
- Spotify tracks/albums/playlists via spotDL with cover art and optional synced lyrics
- Image galleries via gallery-dl
- Livestreams via Streamlink — watch in VLC or record
- Queue with retries, download history, in-app updates with SHA-256 verification, and built-in updaters for the tools themselves.

## Get started

1. Download the app: get **YtDlpDesktop-win-x64.zip** from the [latest release](../../releases/latest), or use the green **Download** button at the top of this page.
2. Extract the ZIP and double-click **YtDlpDesktop.exe** on 64-bit Windows 10 or 11.
3. If prompted to set up helper tools (this is separate from downloading the app itself), select the missing tools you want and click **Download selected**, choose existing files, or click **Decline** to continue. Reopen **Settings → Set up tools** at any time. Setup verifies GitHub release SHA-256 digests for yt-dlp, Gyan’s FFmpeg essentials build (including FFprobe), and Deno before installing missing executables in `%LOCALAPPDATA%\YtDlpDesktop\tools`.
4. Paste one link per line. **Automatic** uses spotDL for Spotify links and yt-dlp for other links. Choose **Images · gallery-dl** to use gallery-dl. Choose format, quality, and save folder below the links.
5. Click **Download now** to start immediately, or **Add to queue** to prepare several batches before clicking **Start queue**. Open **Settings → Download options** for options for the selected engine.
6. **Settings → Simultaneous downloads** lets you run 1–10 links at a time (default 5). Change it while the queue is idle. Each playlist link occupies one slot. **Stop queue** stops all active jobs and leaves waiting links queued. Select a finished or failed row for **Show files**, **Activity**, or **Retry**.

**Settings → Tool paths** shows detected executables for yt-dlp, spotDL, gallery-dl, FFmpeg, FFprobe, and Deno. Browse to a missing executable, or keep it on PATH or beside the app.

## Previously downloaded links

When you paste a link, **Already downloaded** appears if it matches a successful download. Choose **Skip repeats** to keep only new links in a batch, or choose **Download again** to include repeats. **Cancel** leaves the input and queue unchanged. The warning applies across formats and clips, even if you moved or deleted the file.

The app recognizes common YouTube share, watch, Shorts and music links by video ID. Playlist links are tracked separately by playlist ID. Spotify share links use the Spotify item ID and type. For other sites, use the original URL. Failed or stopped jobs and live streams are excluded.

History stays on this PC in `%LOCALAPPDATA%\YtDlpDesktop\download-history.txt` as fingerprints. Versions before 0.7.17 only have partial coverage through the tagged YouTube audio index, which requires the same save folder. **Clear completed** removes queue rows. **Settings → Clear download history** forgets links and leaves files and tag settings intact.

## Save part of a video

Paste a video link and click **Clip…** beside **Add to queue**. Choose **Use clip** to keep just the first minute, or enter your own start and end times in seconds, M:SS, or H:MM:SS. Click **Download now** or **Add to queue**. Choose **Full length** to clear a selection.

The range applies to the next batch of yt-dlp video or audio downloads. Each queued item keeps its range. Clips require FFmpeg and FFprobe, skip SponsorBlock and subtitle files, and use FFmpeg instead of aria2c. Some sources cannot seek or may transfer more data than the selected interval.

## Update the app

After you update, **What’s new** opens once with the installed version’s changes. Pick an older version to see its notes. Reopen the list from **Settings → Update history** or **Check for updates → Update history**. The notes ship with the app and work offline. The app keeps the latest version you opened in your local app data folder.

Click **Check for updates** to look up the latest public GitHub release. If a newer Windows build is available, click **Install and restart**. The app checks the ZIP against the release's SHA-256 digest and verifies the version of the executable before replacing it. You can enable **Check for updates when the app opens** to get an **Update available** indicator on startup. Installation always starts from your click. Finish or remove pending downloads before restarting. The updater uses the existing application folder and your saved settings and tool paths.

Use the app for media you own or have permission to download.

| Engine | Download options |
| --- | --- |
| **yt-dlp** | Best available video, MP4, WebM, or MKV with resolution caps from 4K to 144p. Audio-only MP3, M4A, Opus, FLAC, or WAV. Playlist ranges, captions, thumbnail files, cover art in supported formats, and embedded metadata. |
| **spotDL** | Spotify track, album, artist, or playlist links. MP3, M4A, Opus, FLAC, WAV, or Ogg Vorbis. Audio provider, bitrate, cover art, metadata, and optional synced lyrics. |
| **gallery-dl** | Supported image gallery links with optional file ranges and separate JSON metadata. |
| **Streamlink** | Discover qualities, watch in VLC, or record a supported livestream. |

## Optional media tools

In **Settings → Set up tools**, select **MediaInfo CLI** or **aria2**. Both start unchecked. Setup verifies pinned SHA-256 hashes for the Windows x64 archives from MediaArea and aria2. You can also point **Tool paths** at the CLI executables.

- Hover over a completed queue item with a known local file to see the format, duration, size and available video and audio properties. Right-click it to open the full MediaInfo report. Scans run locally on demand. The app shares in-progress reads and caches up to 64 reports in memory until the file size, modification time or tool path changes, or the app closes. A playlist row shows the last reported file. Jobs that only report a folder have no file preview.
- With yt-dlp selected, choose **Settings → Download options → Download acceleration**. Try four connections for a slow direct download, then click **Apply** and **Save options**. The setting applies to new jobs. It defaults to Off. Direct HTTP and HTTPS downloads can use aria2. HLS, DASH and other engines keep their usual downloaders. If aria2 is missing, yt-dlp uses its normal downloader. If a site rejects parallel requests, switch acceleration off and queue the link again.

## SponsorBlock for YouTube

With yt-dlp selected, open **Settings → Download options → SponsorBlock**. Choose settings for video and audio-only downloads separately. Both start **Off**. Click **Apply**, then **Save options**. Changes apply to new queue entries.

- **Mark chapters** keeps the whole download. Try MP4 or MKV in a player that shows chapters. Some audio formats and players ignore chapters.
- **Remove segments** cuts the selected categories from the downloaded copy. For songs, try just **Non-music sections**. Community timestamps can be incomplete or inaccurate. Try marking chapters first if you want to check them.
- Enabled modes need FFmpeg and FFprobe. An enabled YouTube download uses yt-dlp’s built-in [SponsorBlock](https://sponsor.ajay.app/) lookup. No account or API key is required. The service sees the connection IP, a short hash prefix of the video ID and the requested categories. If nothing matches, the file stays full length.

Processed downloads use a separate filename suffix for each mode and category selection to avoid changing the original. Reviewed audio still uses your tag-based filename. These settings do not apply to spotDL, gallery-dl, Streamlink, direct commands or other sites.

## Livestreams

Choose **Live · Streamlink** under **Source** and paste a direct stream or channel URL. **Find qualities** lists the available streams for one link. Select a quality, then click **Watch in VLC** to play it directly or **Record now** to save it in your download folder. You can also add recording jobs to the queue.

Recording activity shows elapsed time, size, and transfer speed. **Stop queue** ends the live capture and keeps the recorded bytes. Under **Settings → Download options**, you can enable FFmpeg remuxing to MP4. If remuxing fails, the original recording remains available. Finished, stopped, and failed recordings appear in the queue after restarting. Select a recording and click **Show files** or **Activity**. **Retry** starts a new recording and keeps the earlier file.

Streamlink is optional. **Settings → Tool paths** shows its version and lets you choose an executable manually. Auto-discovery checks PATH, the app directory, and Windows pipx locations, including configured `PIPX_BIN_DIR` and `PIPX_HOME`. VLC is required for playback. FFmpeg is required for remuxing and streams with separate audio and video. Use **Settings → Run a tool directly (advanced) → Streamlink** to run Streamlink-specific CLI options.

For playlists, turn on **Include linked playlists** and enter `5:` to start at item 5 or `1,3,5:8` to select specific items. A playlist-only link can still download a playlist. Resolutions depend on the source. spotDL reads Spotify metadata and matches recordings from its audio providers. Selecting a higher bitrate or a lossless output cannot add quality that the source lacks.

## Music tags

Click **Saved tags** on the main screen, choose a saved entry, then click **Edit entry**. Change any field or the cover choice and click **Save changes** to update that entry for future use. To remove a saved entry, select it and click **Delete…**. Confirming removes only the saved settings for that track. Your audio files and images stay untouched.

Select an MP3, M4A, Opus, or FLAC audio format with yt-dlp and turn on **Review music tags**. Paste a link and click **Download now** or **Add to queue**. The app reads track details from the source, searches [MusicBrainz](https://musicbrainz.org/), and lets you choose the recording and release. Review the title, artist, album artist, album, track number, release year, and genre. You can type any of those values yourself, use the release's [Cover Art Archive](https://coverartarchive.org/) artwork, or choose a local JPG or PNG.

For a YouTube link, the editor also checks the same video ID on YouTube Music for catalog metadata. For a reupload, edit the title and artist if needed, then click **Look up on YouTube Music**. Pick a song and click **Use match** to review or edit its tags and artwork. The app still downloads audio from the original video link. Previously saved tags load first.

The editor reviews one track per link. With tags enabled, a playlist-only link downloads its first track. Click **Save tags** to add the current fields and artwork choice to your saved tags on this PC. On any link, choose an entry from the saved tags dropdown and click **Load saved tags** to reuse and edit it. Previously saved tags appear there too. Opening the same track still loads its most recent save automatically, including through a different link to the same YouTube video. Click **Use these tags** to continue downloading, or **Keep original tags** to use the download settings as they were. FFmpeg writes the tags and embedded artwork without re-encoding the audio. If cover art is unavailable, the tags are still written. If writing the tags fails, the downloaded audio is kept.

If an upload's title puts the song before the artist, choose **Swap title and artist**. YouTube video links in radio mixes are treated as single videos in the editor. The editor can use the video thumbnail when Cover Art Archive has no usable image. To tag audio already downloaded by the app, enter the same YouTube link and use the same folder and audio format again. After tagging, the file name uses the approved artist and title. The app remembers which video produced the file locally so it can find it again.

## Advanced options

Choose **Settings → Run a tool directly (advanced)** to run arguments from the installed version of yt-dlp, spotDL, or gallery-dl. **Show tool options** shows that version's options. Enter the operation, switches, values, and links one argument per line. A value containing spaces stays on one line without surrounding quotes. Optional standard input is sent once and closed. The engine runs in the selected save folder and can read or change files according to the arguments you give it.

**Check companion tools** reports FFmpeg, FFprobe, and Deno versions. FFmpeg and FFprobe support merging and audio extraction. Deno is available to the engines that use it. For yt-dlp, keep FFmpeg and FFprobe in the same folder when possible.

Tool paths and preferences are saved under `%LOCALAPPDATA%\YtDlpDesktop`. The queue stays in memory while the app is open. Downloads and lookups connect directly to the providers used by each engine.

Upstream downloads: [yt-dlp](https://github.com/yt-dlp/yt-dlp/releases), [spotDL](https://github.com/spotDL/spotify-downloader/releases), [gallery-dl](https://codeberg.org/mikf/gallery-dl/releases), [FFmpeg and FFprobe](https://ffmpeg.org/download.html), [Deno](https://github.com/denoland/deno/releases).

## RAM and storage

- **RAM:** The desktop app uses roughly **10–25 MB** based on a user estimate. Tools such as yt-dlp and FFmpeg use additional memory while downloading or converting media.
- **Storage:** The [v0.7.11 Windows x64 ZIP](https://github.com/notapples/ytdlp-desktop/releases/tag/v0.7.11) is **47.7 MB**. The extracted app takes more space. Allow extra room for companion tools, temporary files and saved media.

To check your copy’s size, right-click `YtDlpDesktop.exe` and select **Properties**. You can check the tools folder separately at `%LOCALAPPDATA%\YtDlpDesktop\tools`.

## Frequently asked questions

### How can I download only part of a video without the command line?

Choose **Clip…**, enter a start and end time such as `1:30` and `2:15`, then choose **Use clip**. [Saving part of a video](#save-part-of-a-video) needs FFmpeg and FFprobe. Some sites transfer more than the requested range.

### Can I save audio with the artist, album and cover art?

Choose an audio format such as MP3 and enable **Review music tags**. Check the suggested recording and select artwork or supply your own image. [Tag review](#music-tags) handles one track per link.

### Do I need spotDL or Streamlink for ordinary video downloads?

No. Use yt-dlp for supported videos and playlists. spotDL uses Spotify metadata to find a match on an audio provider, so the recording can differ. For livestreams, choose **Live · Streamlink** and **Find qualities**, then **Record now**. VLC is needed for playback.

### Where do the optional downloads go?

The source build checks pinned SHA-256 hashes before installing [spotDL](https://github.com/spotDL/spotify-downloader/releases) and [Streamlink for Windows](https://github.com/streamlink/windows-builds/releases) under `%LOCALAPPDATA%\YtDlpDesktop\tools`. Keep the portable Streamlink directory together. Setup skips detected tools. Install gallery-dl separately for image galleries.

## Build from source

Install the .NET 10 SDK on Windows. Run from the repository root.

```powershell
dotnet run
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -o publish
```

The **Windows build** workflow builds a ZIP on pushes to the default branch. To publish a release from GitHub, select **Actions → Windows build → Run workflow**, then enter a new version tag such as `v0.5.0`. Pushing a version tag also publishes a release.

## License

yt-dlp Desktop uses the [MIT License](./LICENSE). Each third-party tool has its own license.
  
