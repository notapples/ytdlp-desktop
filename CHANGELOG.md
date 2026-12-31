# Changelog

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

## 0.7.9

- Added optional one-click setup for **spotDL** and **Streamlink** in **Settings → Set up tools**. Both start unchecked, downloads are SHA-256 verified, and no separate Python installation is needed.
- Improved the GitHub README with clearer setup guidance and FAQs.

## 0.7.8

- Added **Clip…** for yt-dlp video and audio downloads. Select the first minute or enter a custom range. Queued clips retain their times on retry.

## 0.6.2

- Refreshed the Windows interface with a darker palette, rounded cards and controls, and a clearer download form.
- Added the engine name and colored status labels to the queue, with separate controls for the queue and the selected item.

## 0.6.1

- Added automatic same-video YouTube Music metadata lookup and a song picker for reuploads in **Review music tags**.
- Added support for saving and embedding YouTube Music artwork when available.

## 0.6.0

- Added Streamlink as an optional engine for livestream playback in VLC and local recording.
- Added Streamlink and VLC to Tool paths, with automatic Windows pipx discovery and a Streamlink version check.
