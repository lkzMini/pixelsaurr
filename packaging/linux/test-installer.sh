#!/usr/bin/env bash
# Installs, updates and removes a package in a home folder made for it, and checks that nothing of the user is lost.
# Usage: packaging/linux/test-installer.sh <extracted package>
set -euo pipefail
package="$(cd "$1" && pwd)"
HOME="$(mktemp -d)"
export HOME
export XDG_DATA_HOME="$HOME/.local/share" XDG_CONFIG_HOME="$HOME/.config" XDG_STATE_HOME="$HOME/.local/state" XDG_CACHE_HOME="$HOME/.cache"
trap 'rm -rf "$HOME"' EXIT
app="$HOME/.local/opt/pixelsaurr"

fail() { echo "FAILED: $1" >&2; exit 1; }
exists() { [[ -e "$1" ]] || fail "$1 should exist"; }
gone() { [[ ! -e "$1" && ! -L "$1" ]] || fail "$1 should not exist"; }

mine=("$XDG_CONFIG_HOME/pixelsaurr/settings.json" "$XDG_DATA_HOME/pixelsaurr/recordings/voice.wav" "$XDG_STATE_HOME/pixelsaurr/autosave/a.pixelsaurr"
    "$HOME/Documents/project.pixelsaurr" "$app/saved here.pixelsaurr" "$app/ffmpeg/also here.lienzo")
still_there() { for file in "${mine[@]}"; do [[ "$(cat "$file")" == "mine" ]] || fail "$file was changed"; done; }

echo "== Install"
(cd / && "$package/install.sh")
for file in "$app/pixelsaurr" "$app/uninstall.sh" "$HOME/.local/bin/pixelsaurr" "$XDG_DATA_HOME/applications/pixelsaurr.desktop" "$XDG_DATA_HOME/mime/packages/pixelsaurr.xml"; do exists "$file"; done
grep -qF "Exec=\"$app/pixelsaurr\" %F" "$XDG_DATA_HOME/applications/pixelsaurr.desktop" || fail "the menu entry does not open the program"
for file in "${mine[@]}"; do mkdir -p "$(dirname "$file")"; echo mine > "$file"; done

echo "== Update from a version that had one more file"
echo old > "$app/old.dll"
echo old.dll >> "$app/files.txt"
echo broken > "$app/SkiaSharp.dll"
"$package/install.sh"
gone "$app/old.dll"
cmp "$app/SkiaSharp.dll" "$package/app/SkiaSharp.dll" || fail "a file was not updated"
still_there

echo "== Remove"
"$app/uninstall.sh"
for file in "$app/pixelsaurr" "$app/files.txt" "$app/uninstall.sh" "$app/es" "$HOME/.local/bin/pixelsaurr" "$XDG_DATA_HOME/applications/pixelsaurr.desktop" "$XDG_DATA_HOME/mime/packages/pixelsaurr.xml"; do gone "$file"; done
still_there
[[ -z "$(find "$HOME/.local/opt" -name '.pixelsaurr-*')" ]] || fail "temporary files were left"

echo "== Remove when nothing of the user is in the folder"
rm "$app/saved here.pixelsaurr" "$app/ffmpeg/also here.lienzo"
rm -r "$app"
"$package/install.sh" > /dev/null
"$package/install.sh" --uninstall
gone "$app"
echo "The installer works."
