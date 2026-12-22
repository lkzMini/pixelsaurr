#!/usr/bin/env bash
# Downloads the pinned LGPL "shared" FFmpeg build that ships with the app: the libraries for the preview and the
# executable for exporting (docs/DECISIONS.md D-002 and D-044). Verifies the SHA-256 and unpacks what is needed into
# third_party/ffmpeg/linux-x64 (git-ignored; never committed).
# Usage: tools/fetch-ffmpeg.sh [--force]
set -euo pipefail

RELEASE_TAG="autobuild-2026-11-30-12-45"
ARCHIVE="ffmpeg-n8.1.3-1018-g945159fc5b-linux64-lgpl-shared-8.1.tar.xz"
SHA256="179ac9ed630bb93420b17fd21a4c790cf32e10e6a171ea40decff096d103f727"
URL="https://github.com/BtbN/FFmpeg-Builds/releases/download/${RELEASE_TAG}/${ARCHIVE}"
SONAMES=(libavcodec.so.62 libavdevice.so.62 libavfilter.so.11 libavformat.so.62 libavutil.so.60 libswresample.so.6 libswscale.so.9)
VERSION="$ARCHIVE with executable"

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
dest="$root/third_party/ffmpeg/linux-x64"

if [[ "${1:-}" != "--force" && -f "$dest/VERSION" && "$(cat "$dest/VERSION")" == "$VERSION" ]]; then
    echo "FFmpeg already present: $ARCHIVE"
    exit 0
fi

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

echo "Downloading $ARCHIVE"
curl --fail --location --silent --show-error -o "$work/$ARCHIVE" "$URL"

actual="$(sha256sum "$work/$ARCHIVE" | cut -d' ' -f1)"
if [[ "$actual" != "$SHA256" ]]; then
    echo "Checksum mismatch for $ARCHIVE" >&2
    echo "  expected $SHA256" >&2
    echo "  actual   $actual" >&2
    exit 1
fi

tar -xf "$work/$ARCHIVE" -C "$work"
src="$work/${ARCHIVE%.tar.xz}"

rm -rf "$dest"
mkdir -p "$dest"
for name in "${SONAMES[@]}"; do
    cp -L "$src/lib/$name" "$dest/$name"
done
cp "$src/bin/ffmpeg" "$dest/ffmpeg"
chmod +x "$dest/ffmpeg"
cp "$src/LICENSE.txt" "$dest/LICENSE.txt"
printf '%s' "$VERSION" > "$dest/VERSION"
echo "Installed FFmpeg in $dest"
