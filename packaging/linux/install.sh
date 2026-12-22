#!/usr/bin/env bash
# Puts Pixelsaurr in the applications menu of the current user. Does not need administrator rights.
# Usage: ./install.sh              install, or update
#        ./install.sh --uninstall  remove it (settings and projects stay)
set -euo pipefail
here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

data="${XDG_DATA_HOME:-$HOME/.local/share}"
app="$HOME/.local/opt/pixelsaurr"
command="$HOME/.local/bin/pixelsaurr"
entry="$data/applications/pixelsaurr.desktop"
icons="$data/icons/hicolor"

remove() {
    rm -rf "$app"
    rm -f "$command" "$entry" "$icons/scalable/apps/pixelsaurr.svg" "$icons/256x256/apps/pixelsaurr.png"
}

refresh() {
    command -v update-desktop-database >/dev/null && update-desktop-database "$data/applications" || true
    command -v gtk-update-icon-cache >/dev/null && gtk-update-icon-cache -qtf "$icons" || true
}

if [[ "${1:-}" == "--uninstall" ]]; then
    remove
    refresh
    echo "Pixelsaurr was removed."
    exit 0
fi

if [[ ! -f "$here/app/pixelsaurr" ]]; then
    echo "The folder \"app\" is not next to this file: extract the whole package first." >&2
    exit 1
fi

remove
mkdir -p "$app" "$(dirname "$command")" "$(dirname "$entry")" "$icons/scalable/apps" "$icons/256x256/apps"
cp -R "$here/app/." "$app/"
chmod +x "$app/pixelsaurr" "$app/ffmpeg/ffmpeg"
ln -s "$app/pixelsaurr" "$command"
cp "$here/pixelsaurr.svg" "$icons/scalable/apps/pixelsaurr.svg"
cp "$here/pixelsaurr.png" "$icons/256x256/apps/pixelsaurr.png"
sed "s|^Exec=.*|Exec=\"$app/pixelsaurr\" %F|" "$here/pixelsaurr.desktop" > "$entry"
refresh

"$app/pixelsaurr" --check || echo "Something is missing (see above). Pixelsaurr may still work without it." >&2
echo "Installed. Pixelsaurr is in the applications menu."
if [[ -d "$HOME/.local/opt/lienzo" ]]; then
    echo "Lienzo, its old name, is still installed. Your settings and recordings are copied the first time Pixelsaurr opens."
    echo "To remove the old program: run ./install.sh --uninstall in the folder of its package."
fi
