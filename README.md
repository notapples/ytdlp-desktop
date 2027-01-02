<img align="right" src="assets/project-logo.png" width="88" alt="yt-dlp Desktop logo">

# yt-dlp Desktop

Download videos and playlists, extract audio or save a clip with this **yt-dlp GUI for Windows**. Paste one link or queue a batch without typing commands. The app flags previously downloaded links so you can skip repeats.

**[Download for Windows x64 (ZIP)](https://github.com/notapples/ytdlp-desktop/releases/latest/download/YtDlpDesktop-win-x64.zip)** · [Get started](#get-started) · [Formats](#what-it-can-do) · [Release notes](CHANGELOG.md)

## Get started

1. Get `YtDlpDesktop-win-x64.zip` from the [latest release](https://github.com/notapples/ytdlp-desktop/releases/latest). Extract it and run `YtDlpDesktop.exe` on **64-bit Windows 10 or 11**.
2. Open **Settings → Set up tools**. For video and audio, start with **yt-dlp** and **FFmpeg** (includes FFprobe). Select the missing tools and click **Download selected** or **Download missing tools**. Already have them? Choose **Settings → Tool paths** to locate them.
3. Paste **one link per line**. Choose a format, quality and save folder. **Automatic** picks MP4 for YouTube and MP3 for Spotify, even in a mixed batch.
4. Click **Download now**, or use **Add to queue** to prepare several batches and then **Start queue**. Select a finished item and click **Show files** to find it on disk.

Use the app for media you own or have permission to download.

## What it can do

| Task | Tool | Options |
| --- | --- | --- |
| Download videos and playlists | yt-dlp | MP4, WebM or MKV, up to 4K when available. Save captions, thumbnails and metadata or [cut a clip](#save-part-of-a-video). |
| Extract audio | yt-dlp + FFmpeg | MP3, M4A, Opus, FLAC or WAV. [Review tags and cover art](#music-tags) for supported formats. |
| Work with Spotify links | spotDL | Tracks, albums, artists and playlists. Choose an audio provider, format, bitrate and optional synced lyrics, or [export track links](#export-spotify-artist-links). |
| Save image galleries | gallery-dl | Select a file range and optionally save JSON metadata. |
| Watch or record livestreams | Streamlink | [Choose a stream quality](#livestreams), watch in VLC or record to disk. |

**Automatic** routes Spotify links to spotDL and other links to yt-dlp. Select **Images · gallery-dl** or **Live · Streamlink** explicitly for those tasks. Choose a specific source to save its format preferences.

[Queue and playlists](#queue-and-playlists) · [Download history](#previously-downloaded-links) · [SponsorBlock](#sponsorblock-for-youtube) · [Tool setup](#optional-media-tools) · [Build from source](#build-from-source)

## Queue and playlists

- **Choose playlist items.** Select yt-dlp and open **Settings → Download options**. Enable **Include the playlist when a link points to one**. Enter `5:` to start at item 5, or `1,3,5:8` for items 1, 3 and 5 through 8. A playlist URL can trigger a playlist download on its own.
- **Adjust concurrency.** While idle, choose **Settings → Simultaneous downloads**. Run 1–10 links at once, with 5 by default. Each playlist takes one slot.
- **Stop or retry.** **Stop queue** stops active jobs and keeps waiting links queued. Select a failed item to inspect **Activity** or choose **Retry**. Finish pending downloads before closing the app.

## Previously downloaded links

When you paste a matching link, **Already downloaded** appears under the input. Choose **Skip repeats** to keep only new links in a batch, **Download again** to include repeats or **Cancel** to leave the input and queue untouched.

History covers successful downloads across formats and clips, even if you move or delete a file. It excludes failed jobs, stopped jobs and live streams. Common YouTube watch, share, Shorts and Music links match by video ID. Playlists have separate IDs. Spotify links match by item type and ID. For other sites, reuse the original URL.

**Clear completed** removes queue rows. **Settings → Clear download history** forgets links without deleting files or saved tags. History stays on this PC as fingerprints in `%LOCALAPPDATA%\YtDlpDesktop\download-history.txt`. For downloads before v0.7.17, the app can recognize some tagged YouTube audio in the same save folder.

## Save part of a video

To save a 45-second clip, paste a link, click **Clip…**, enter `1:30` and `2:15`, then choose **Use clip** and click **Download now**. You can also enter seconds or `H:MM:SS`. The default range covers the first minute. Choose **Full length** to clear the selection.

The range applies to the next batch of yt-dlp video or audio links. Each queued item keeps its range. Clips require FFmpeg and FFprobe and skip SponsorBlock, subtitle files and aria2 acceleration. Some sources transfer more than the selected interval.

## Music tags

1. Choose **Video / audio · yt-dlp** and select MP3, M4A, Opus or FLAC. Paste a link, enable **Review tags** and click **Download now** or **Add to queue**.
2. Pick a recording and release from [MusicBrainz](https://musicbrainz.org/). Review the title, artist, album artist, album, track number, year and genre. Choose [Cover Art Archive](https://coverartarchive.org/) artwork, a local JPG or PNG, or the video thumbnail when available.
3. Choose **Use these tags** to continue or **Keep original tags** to retain your download settings. FFmpeg embeds tags and artwork without re-encoding the audio. If artwork is unavailable, the app still writes the tags. If tagging fails, it keeps the downloaded audio.

**Review one track per link.** A playlist-only URL downloads the first track when tag review is enabled. YouTube radio mixes use the linked video.

<details>
<summary>Find a YouTube Music match, reuse tags or edit an existing download</summary>

The editor checks YouTube Music for the same video ID. For a reupload, edit the title and artist or choose **Swap title and artist**, then **Look up on YouTube Music → Use match**. The original video remains the audio source.

**Save tags** stores fields and artwork choices on this PC. The latest save loads automatically for the same track, including other links to that YouTube video. **Load saved tags** lets you reuse an entry on another track.

Open **Saved tags → Edit entry → Save changes** to update a preset. **Delete…** removes the preset and leaves media and images intact. To retag an existing download, use the same YouTube link, save folder and audio format. The app keeps a local index to find renamed files.

</details>

## Export Spotify artist links

Install **spotDL** under **Settings → Set up tools**. Paste a full `https://open.spotify.com/artist/…` link and choose **Preview discography**. Check the tracks and albums, then choose **Copy all links** or **Export TXT**. Each track ID appears once, one URL per line. Preview requests metadata only.

The bundled installer needs no separate Python installation. Some editions and guest appearances may be missing. If you encounter a rate limit, try again later.

For audio downloads, spotDL uses Spotify metadata to find recordings through an audio provider. Matches can differ. Available formats include MP3, M4A, Opus, FLAC, WAV and Ogg Vorbis. A higher output bitrate can’t restore missing source quality.

## SponsorBlock for YouTube

Choose yt-dlp and open **Settings → Download options → SponsorBlock**. Set separate preferences for video and audio, then click **Apply → Save options**. Both start off. Changes apply to new jobs.

- **Mark chapters** keeps the full file. Try MP4 or MKV in a player that supports chapters.
- **Remove segments** cuts the selected categories from the downloaded copy. For music, try **Non-music sections**. Check community timestamps with chapter markers first if you’re unsure.

Both modes require FFmpeg and FFprobe. yt-dlp contacts [SponsorBlock](https://sponsor.ajay.app/) with a short video ID hash prefix and the selected categories. The service sees your IP. Unmatched videos stay full length. Each mode and category selection gets a separate filename suffix. Reviewed audio keeps its tag-based name.

## Livestreams

Select **Live · Streamlink**, paste a channel or direct stream URL and click **Find qualities**. Pick a quality and choose **Watch in VLC**, **Record now** or **Add to queue**.

**Stop queue** keeps the recorded portion. **Retry** creates a new recording and leaves the earlier file intact. Recording rows survive restarts, including stopped and failed attempts. Use **Show files** or **Activity** to inspect them.

VLC handles playback. FFmpeg handles separate audio and video streams and optional MP4 remuxing under **Settings → Download options**. If remuxing fails, the original recording remains available.

## Optional media tools

**Settings → Set up tools** installs missing tools. **Settings → Tool paths** lets you locate executables and check for updates. The app also checks its own folder and PATH. For Streamlink, it checks Windows pipx paths including `PIPX_BIN_DIR` and `PIPX_HOME`.

<details>
<summary>Tool downloads, MediaInfo reports and aria2 acceleration</summary>

Setup verifies SHA-256 digests or pinned hashes for supported downloads. Keep FFmpeg and FFprobe together and preserve the portable Streamlink folder. Install gallery-dl separately.

- **MediaInfo CLI** shows local file details on hover. Right-click a completed item for the report. Playlist rows show the last reported file. Folder-only results have no preview. The app caches up to 64 reports in memory and rechecks after a size, modification time or tool path change.
- **aria2** can speed up direct HTTP or HTTPS downloads. In yt-dlp’s **Download options → Download acceleration**, try four connections, then **Apply → Save options**. This starts off and affects new jobs only. HLS and DASH keep their usual downloaders. If a site rejects parallel requests, switch acceleration off and requeue the link.

Tool releases · [yt-dlp](https://github.com/yt-dlp/yt-dlp/releases) · [spotDL](https://github.com/spotDL/spotify-downloader/releases) · [gallery-dl](https://codeberg.org/mikf/gallery-dl/releases) · [Streamlink](https://github.com/streamlink/windows-builds/releases) · [FFmpeg and FFprobe](https://ffmpeg.org/download.html) · [Deno](https://github.com/denoland/deno/releases)

</details>

## Update the app

Choose **Check for updates → Install and restart** after finishing pending jobs. Optional startup checks show **Update available**. You decide when to install. Your settings and tool paths stay in place.

The updater verifies the package and executable version. It can rebuild the app from a smaller patch for the previous version or download the full ZIP if necessary. It retries interrupted transfers twice, including after 20 seconds without data. Each retry starts over. Leave room for the rebuilt executable.

**What’s new** opens once after an update. Revisit the offline notes under **Settings → Update history** or [read the changelog](CHANGELOG.md).

## Advanced options

**Settings → Run a tool directly (advanced)** accepts one argument per line. Keep a value with spaces on one line without surrounding quotes. **Show tool options** lists the selected version’s options. The app sends optional standard input once, then closes it. Commands run in the save folder and can change files.

## RAM and storage

Settings, tool paths, local history and installed tools live under `%LOCALAPPDATA%\YtDlpDesktop`. The `tools` subfolder holds app-managed executables. Downloads and lookups connect directly to each engine’s providers.

Check **Task Manager** for memory use. Tools such as yt-dlp and FFmpeg run separately during downloads and conversions. The [latest release](https://github.com/notapples/ytdlp-desktop/releases/latest) lists the ZIP size. Allow extra space for extraction, companion tools, temporary files and saved media.

## Frequently asked questions

**Which tools do I need for a video?** Start with yt-dlp. FFmpeg and FFprobe handle merging, audio extraction and [clips](#save-part-of-a-video). Add spotDL for Spotify or Streamlink for live recording only if you need them.

**Why is a format missing?** Available resolutions and audio quality depend on the source. Try **Best video** or a lower resolution and inspect **Activity** for details.

**Can I run this on macOS or Linux?** The desktop app currently supports Windows x64. [Request macOS support](https://github.com/notapples/ytdlp-desktop/issues/new?title=Request%20macOS%20support) or [request Linux support](https://github.com/notapples/ytdlp-desktop/issues/new?title=Request%20Linux%20support).

## Build from source

Install the .NET 10 SDK on Windows. Run from the repository root.

```powershell
dotnet run
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -o publish
```

The **Windows build** workflow creates a ZIP on pushes to the default branch. To publish a release from GitHub, select **Actions → Windows build → Run workflow**, then enter a new tag matching the project version. Pushing a version tag also publishes a release.

## License

yt-dlp Desktop uses the [MIT License](LICENSE). Each third-party tool has its own license.
