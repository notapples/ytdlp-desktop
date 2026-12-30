"""Build a YTD1 patch from two Windows release ZIPs. Only publish useful patches."""
import hashlib
import struct
import sys
import zipfile
from pathlib import Path

BLOCK = 65536
LIMIT = 256 * 1024 * 1024


def unpack(path):
    with zipfile.ZipFile(path) as archive:
        entry = archive.getinfo("YtDlpDesktop.exe")
        if not 0 < entry.file_size <= LIMIT:
            raise ValueError("Invalid executable size")
        return archive.read(entry)


def make_delta(old, new):
    # Little-endian size, expected output hash, then one source offset per
    # target block. -1 introduces literal bytes (short final block allowed).
    patch = bytearray(b"YTD1" + struct.pack("<i", len(new)) + hashlib.sha256(new).digest())
    shift = 0
    for pos in range(0, len(new), BLOCK):
        chunk = new[pos:pos + BLOCK]
        offset = pos + shift
        if offset < 0 or not old.startswith(chunk, offset):
            # Assembly size changes shift the bundled runtime within the EXE.
            offset = old.find(chunk, max(0, pos - 4194304), pos + 4194304 + BLOCK)
        patch.extend(struct.pack("<i", offset))
        if offset == -1:
            patch.extend(chunk)
        else:
            shift = offset - pos
    return patch


if __name__ == "__main__":
    previous, current, output = map(Path, sys.argv[1:])
    patch = make_delta(unpack(previous), unpack(current))
    if len(patch) < current.stat().st_size * 0.8:
        output.write_bytes(patch)
        print(f"Generated {output} ({len(patch):,} bytes)")
    else:
        print("Patch too large to be useful. Publishing full ZIP only.")
