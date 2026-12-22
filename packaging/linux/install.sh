#!/usr/bin/env bash
# Puts Lienzo in the applications menu of the current user. Does not need administrator rights.
# Usage: ./install.sh              install, or update
#        ./install.sh --uninstall  remove it (settings and projects stay)
set -euo pipefail
here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

data="${XDG_DATA_HOME:-$HOME/.local/share}"
app="$HOME/.local/opt/lienzo"
command="$HOME/.local/bin/lienzo"
entry="$data/applications/lienzo.desktop"
icons="$data/icons/hicolor"

remove() {
    rm -rf "$app"
    rm -f "$command" "$entry" "$icons/scalable/apps/lienzo.svg" "$icons/256x256/apps/lienzo.png"
}

refresh() {
    command -v update-desktop-database >/dev/null && update-desktop-database "$data/applications" || true
    command -v gtk-update-icon-cache >/dev/null && gtk-update-icon-cache -qtf "$icons" || true
}

if [[ "${1:-}" == "--uninstall" ]]; then
    remove
    refresh
    echo "Lienzo was removed."
    exit 0
fi

if [[ ! -f "$here/app/lienzo" ]]; then
    echo "The folder \"app\" is not next to this file: extract the whole package first." >&2
    exit 1
fi

remove
mkdir -p "$app" "$(dirname "$command")" "$(dirname "$entry")" "$icons/scalable/apps" "$icons/256x256/apps"
cp -R "$here/app/." "$app/"
chmod +x "$app/lienzo" "$app/ffmpeg/ffmpeg"
ln -s "$app/lienzo" "$command"
cp "$here/lienzo.svg" "$icons/scalable/apps/lienzo.svg"
cp "$here/lienzo.png" "$icons/256x256/apps/lienzo.png"
sed "s|^Exec=.*|Exec=\"$app/lienzo\" %F|" "$here/lienzo.desktop" > "$entry"
refresh

"$app/lienzo" --check || echo "Something is missing (see above). Lienzo may still work without it." >&2
echo "Installed. Lienzo is in the applications menu."
