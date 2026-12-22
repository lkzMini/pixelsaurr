#!/usr/bin/env bash
# Measures time-to-window and idle memory (RSS/PSS) of a Pixelsaurr build on an isolated display
# with the real GPU (gamescope headless + Xwayland), never on the user's session.
# Usage: tools/measure.sh [path-to-pixelsaurr-binary] [runs] [file-to-open]
#   With a file, the memory is read after the file was opened (e.g. the "24 MP photo" row).
#   BREAKDOWN=1 adds where the memory goes (managed heap, display tiles, GPU cache, driver mappings).
set -euo pipefail
cd "$(dirname "$0")/.."

binary="$(realpath "${1:-publish/linux-x64/pixelsaurr}")"
runs="${2:-3}"
file="${3:-}"
idle_seconds=5
[ -n "$file" ] && { file="$(realpath "$file")"; idle_seconds=8; }

for tool in gamescope xdotool dbus-run-session; do
  command -v "$tool" >/dev/null || { echo "$tool is required" >&2; exit 1; }
done
[ -x "$binary" ] || { echo "Binary not found: $binary (run ./build.sh publish)" >&2; exit 1; }

root="$(mktemp -d "${TMPDIR:-/tmp}/pixelsaurr-measure.XXXXXX")"
mkdir -p "$root/home" "$root/runtime"
chmod 700 "$root/runtime"
export HOME="$root/home" XDG_CONFIG_HOME="$root/config" XDG_STATE_HOME="$root/state" XDG_CACHE_HOME="$root/cache"
export XDG_RUNTIME_DIR="$root/runtime"
unset WAYLAND_DISPLAY

setsid dbus-run-session -- gamescope --backend headless -W 1366 -H 768 -- \
  sh -c 'echo "$DISPLAY" > "$0/display"; exec sleep infinity' "$root" >/dev/null 2>&1 &
server=$!
cleanup() { kill -- "-$server" 2>/dev/null || true; rm -rf "$root"; }
trap cleanup EXIT
for _ in $(seq 100); do [ -s "$root/display" ] && break; sleep 0.1; done
export DISPLAY="$(cat "$root/display")"

kb() { awk -v k="$1" '$1 == k":" { print $2 }' "/proc/$2/smaps_rollup"; }

for run in $(seq 1 "$runs"); do
  start=$(date +%s%N)
  probe="$root/probe-$run.log"
  if [ -n "$file" ]; then PIXELSAURR_MEMORY_PROBE="${BREAKDOWN:-0}" "$binary" "$file" >/dev/null 2>"$probe" & else PIXELSAURR_MEMORY_PROBE="${BREAKDOWN:-0}" "$binary" >/dev/null 2>"$probe" & fi
  pid=$!
  for _ in $(seq 1 500); do
    xdotool search --onlyvisible --pid "$pid" >/dev/null 2>&1 && break
    sleep 0.01
  done
  elapsed_ms=$(( ($(date +%s%N) - start) / 1000000 ))
  sleep "$idle_seconds"
  rss=$(kb Rss "$pid"); pss=$(kb Pss "$pid"); anon=$(kb Anonymous "$pid")
  heavy=$(grep -oE '[^/]*(Magick|libav|libsw|openal|iris_dri|dri_gbm|libgallium|libGL)[^/ ]*\.so[^/ ]*' "/proc/$pid/maps" | sort -u | tr '\n' ' ')
  printf 'run %d: window %4d ms | RSS %3d MB | PSS %3d MB | anon %3d MB | libs: %s\n' \
    "$run" "$elapsed_ms" $((rss / 1024)) $((pss / 1024)) $((anon / 1024)) "${heavy:-none}"
  if [ "${BREAKDOWN:-0}" = 1 ]; then
    gpu=$(awk '/^[0-9a-f]+-[0-9a-f]+ / { gpu = ($6 ~ /dri|drm|i915|memfd/) } /^Pss:/ && gpu { s += $2 } END { print int(s / 1024) }' "/proc/$pid/smaps")
    echo "        GPU/driver mappings PSS ${gpu} MB | $(grep '\[memory\]' "$probe" | tail -1)"
  fi
  kill "$pid"; wait "$pid" 2>/dev/null || true
  sleep 1
done
