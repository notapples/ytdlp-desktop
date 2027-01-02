# Changelog

## 0.7.17

- Paste a previously downloaded link to see a warning. Skip repeats or download them again, including in a batch.
- Clear completed keeps your download history. Use Settings → Clear download history to forget links without deleting files.
- Restoring from the taskbar keeps the window layout in place and reduces flicker.

## 0.7.16

- Open Settings → Tool paths to install a missing tool or update an installed one right beside its path.
- For external tools, you can switch to an app-managed copy while keeping your original file. Disabled tools stay disabled.
- VLC and gallery-dl open their official download pages. FFmpeg and FFprobe can be updated separately.

## 0.7.15

- After an update, What’s new opens once to show what changed. Close it to start downloading.
- Open Settings → Update history to revisit release notes at any time. Pick a version to see its changes, even when you’re offline.
- You can also open Update history from the Check for updates window.

## 0.7.14

- Refresh queue progress only when new output arrives and reduce unnecessary repainting.
- Click Failed ⓘ to see the reason and activity log. Added explanations for common download errors.
- Disable tools or delete app-installed standalone executables under Settings → Tool paths. External installations are preserved.

## 0.7.13

- Show update progress, download speed and remaining time. Retry interrupted downloads twice.
- Reuse unchanged executable blocks on future updates with matching patches. Verify the patch and rebuilt executable before installation.

## 0.7.12

- Preview Spotify artist tracks and copy or export unique track links.
- Automatic format selects MP3 for Spotify and MP4 for YouTube in the same batch.

## 0.7.11

- Smoothed out the way the main window appears when the app starts.

## 0.7.10

- Press Enter in the link box to start downloading. Use Shift+Enter to add a new line.

## 0.7.9

- Added optional one-click setup for **spotDL** and **Streamlink** in **Settings → Set up tools**. Both start unchecked, downloads are SHA-256 verified, and no separate Python installation is needed.
- Improved the GitHub README with clearer setup guidance and FAQs.

## 0.7.8

- Added **Clip…** for yt-dlp video and audio downloads. Select the first minute or enter a custom range. Queued clips retain their times on retry.

## 0.7.7

- Fixed incorrect failure reports from yt-dlp and restored automatic tagging and renaming for YouTube audio.

## 0.7.6

- Download up to five queued items at once by default. Choose a limit from 1 to 10 in Settings.

## 0.7.5

- Fixed playlist handling and spotDL commands. YouTube audio can use title-only filenames and MP3 tags.

## 0.7.4

- Added cached MediaInfo previews and optional aria2 acceleration for direct downloads.

## 0.7.3

- Added optional SponsorBlock chapter markers and segment removal for YouTube video and audio.

## 0.7.2

- Fixed overlapping labels in Settings.

## 0.7.1

- Improved Settings contrast and layout. You can now delete saved tags.

## 0.7.0

- Added optional tool downloads during setup and made download controls resize with the window.

## 0.6.2

- Refreshed the Windows interface with a darker palette, rounded cards and controls, and a clearer download form.
- Added the engine name and colored status labels to the queue, with separate controls for the queue and the selected item.

## 0.6.1

- Added automatic same-video YouTube Music metadata lookup and a song picker for reuploads in **Review music tags**.
- Added support for saving and embedding YouTube Music artwork when available.

## 0.6.0

- Added Streamlink as an optional engine for livestream playback in VLC and local recording.
- Added Streamlink and VLC to Tool paths, with automatic Windows pipx discovery and a Streamlink version check.
