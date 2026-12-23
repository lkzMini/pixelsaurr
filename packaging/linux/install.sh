#!/usr/bin/env bash
# Puts Pixelsaurr in the applications menu of the current user. Does not need administrator rights.
# Usage: ./install.sh              install, or update
#        ./install.sh --uninstall  remove it
# Only the files that came in the package are ever removed: projects, recordings and settings stay, also one saved in
# the folder of the program. A copy is left in that folder as uninstall.sh, to remove it without the package.
set -euo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
data="${XDG_DATA_HOME:-$HOME/.local/share}"
app="$HOME/.local/opt/pixelsaurr"
command="$HOME/.local/bin/pixelsaurr"
entry="$data/applications/pixelsaurr.desktop"
types="$data/mime/packages/pixelsaurr.xml"
icons="$data/icons/hicolor"

# Removes from the folder of the program what a list names, and the folders left empty.
remove_listed() {
    local file
    while IFS= read -r file; do
        case "/$file/" in
            // | //* | */../*) ;;
            *) rm -f -- "$app/$file" ;;
        esac
    done < "$1"
    find "$app" -mindepth 1 -type d -empty -delete
}

refresh() {
    if command -v update-mime-database >/dev/null && [[ -d "$data/mime" ]]; then update-mime-database "$data/mime" || true; fi
    if command -v update-desktop-database >/dev/null && [[ -d "$data/applications" ]]; then update-desktop-database "$data/applications" || true; fi
    if command -v gtk-update-icon-cache >/dev/null && [[ -d "$icons" ]]; then gtk-update-icon-cache -qtf "$icons" || true; fi
}

check_closed() {
    if command -v pgrep >/dev/null && pgrep -u "$(id -u)" -x pixelsaurr >/dev/null; then
        echo "Pixelsaurr is open. Save your work, close it and try again." >&2
        exit 1
    fi
}

uninstall() {
    check_closed
    if [[ -f "$app/files.txt" ]]; then
        cp "$app/files.txt" "$work/files.txt"
        remove_listed "$work/files.txt"
    fi
    if [[ -L "$command" && "$(readlink "$command")" == "$app/pixelsaurr" ]]; then rm -f "$command"; fi
    rm -f "$entry" "$types" "$icons/scalable/apps/pixelsaurr.svg" "$icons/256x256/apps/pixelsaurr.png"
    refresh
    echo "Pixelsaurr was removed. Your projects, recordings and settings are where they were."
    if [[ -d "$app" ]] && ! rmdir "$app" 2>/dev/null; then
        echo "These files did not come with the program, so they stay in $app:"
        (cd "$app" && find . -type f)
    fi
}

install_or_update() {
    if [[ ! -f "$here/app/pixelsaurr" || ! -f "$here/app/files.txt" ]]; then
        echo "The folder \"app\" is not next to this file: extract the whole package first." >&2
        exit 1
    fi
    check_closed

    # Everything is copied before touching the version that is installed: a full disk leaves it as it was.
    mkdir -p "$app" "$(dirname "$command")" "$(dirname "$entry")" "$(dirname "$types")" "$icons/scalable/apps" "$icons/256x256/apps"
    staged="$(mktemp -d "$(dirname "$app")/.pixelsaurr-XXXXXX")"
    cp -R "$here/app/." "$staged/"
    cp "$here/install.sh" "$staged/uninstall.sh"
    chmod +x "$staged/pixelsaurr" "$staged/ffmpeg/ffmpeg" "$staged/uninstall.sh"
    echo "uninstall.sh" >> "$staged/files.txt"

    if [[ -f "$app/files.txt" ]]; then
        cp "$app/files.txt" "$work/files.txt"
        remove_listed "$work/files.txt"
    fi
    remove_listed "$staged/files.txt"
    cp -Rl "$staged/." "$app/"

    ln -sfn "$app/pixelsaurr" "$command"
    cp "$here/pixelsaurr.svg" "$icons/scalable/apps/pixelsaurr.svg"
    cp "$here/pixelsaurr.png" "$icons/256x256/apps/pixelsaurr.png"
    cp "$here/pixelsaurr.xml" "$types"
    sed "s|^Exec=.*|Exec=\"$app/pixelsaurr\" %F|" "$here/pixelsaurr.desktop" > "$entry"
    refresh

    "$app/pixelsaurr" --check || echo "Something is missing (see above). Pixelsaurr may still work without it." >&2
    echo "Installed. Pixelsaurr is in the applications menu."
    echo "To remove it: $app/uninstall.sh"
    if [[ -d "$HOME/.local/opt/lienzo" ]]; then
        echo "Lienzo, its old name, is still installed. Your settings and recordings are copied the first time Pixelsaurr opens."
        echo "To remove the old program: run ./install.sh --uninstall in the folder of its package."
    fi
}

# In a function, so that the whole file has been read before it removes itself.
main() {
    work="$(mktemp -d)"
    staged=""
    trap 'rm -rf "$work" ${staged:+"$staged"}' EXIT
    case "$(basename "$0") ${1:-}" in
        uninstall.sh* | *" --uninstall") uninstall ;;
        *" ") install_or_update ;;
        *)
            echo "Usage: ./install.sh [--uninstall]" >&2
            exit 1
            ;;
    esac
    exit
}
main "$@"
