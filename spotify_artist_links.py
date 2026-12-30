"""Export Spotify track links with Python 3.9+ and spotDL v4.

Run: py spotify_artist_links.py
Paste an open.spotify.com artist link when prompted. Install spotDL from
yt-dlp Desktop's Settings > Set up tools or put spotdl on PATH.
Output goes to the current directory. Each Spotify track ID appears once.
Coverage depends on spotDL and Spotify. Different editions can have different IDs.
"""
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile


def export(url):
    match = re.fullmatch(
        r"https://open\.spotify\.com/(?:intl-[a-zA-Z-]+/)?artist/([A-Za-z0-9]{22})/?(?:[?#].*)?",
        url.strip(),
    )
    if not match:
        raise ValueError("Expected a Spotify artist page link.")
    artist = match[1]
    executable = None
    if os.getenv("LOCALAPPDATA"):
        folder = Path(os.environ["LOCALAPPDATA"]) / "YtDlpDesktop" / "tools"
        executable = next(folder.rglob("spotdl.exe"), None)
    executable = executable or shutil.which("spotdl")
    if not executable:
        raise ValueError("Install spotDL in Settings > Set up tools first.")

    with tempfile.TemporaryDirectory() as directory:
        metadata = Path(directory) / "artist.spotdl"
        subprocess.run(
            [str(executable), "save", f"https://open.spotify.com/artist/{artist}",
             "--save-file", str(metadata)], check=True
        )
        songs = json.loads(metadata.read_text(encoding="utf-8"))
    if not isinstance(songs, list) or not songs:
        raise ValueError("No track list returned. Check spotDL output.")
    links = {}
    for song in songs:
        url = song.get("url") if isinstance(song, dict) else None
        track = re.fullmatch(
            r"https://open\.spotify\.com/track/([A-Za-z0-9]{22})/?(?:[?#].*)?",
            str(url),
        )
        if not track:
            raise ValueError("Unexpected track metadata. No list written.")
        links[f"https://open.spotify.com/track/{track[1]}"] = None

    with tempfile.NamedTemporaryFile(
        mode="w", encoding="utf-8", dir=Path.cwd(), prefix=f"spotify-{artist}-",
        suffix=".txt", delete=False
    ) as output:
        output.write("\n".join(links) + "\n")
    print(f"Saved {len(links)} unique links to {output.name}")


if __name__ == "__main__":
    try:
        export(sys.argv[1] if len(sys.argv) > 1 else input("Spotify artist link: "))
    except (ValueError, OSError, subprocess.CalledProcessError, EOFError) as error:
        sys.exit(f"Export failed: {error}")
