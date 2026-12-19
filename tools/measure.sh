#!/usr/bin/env bash
# Measures time-to-window and idle memory (RSS/PSS) of a Lienzo build on Linux/X11.
# Usage: tools/measure.sh [path-to-lienzo-binary] [runs]
set -euo pipefail
cd "$(dirname "$0")/.."

binary="${1:-publish/linux-x64/lienzo}"
runs="${2:-3}"
idle_seconds=5

command -v wmctrl >/dev/null || { echo "wmctrl is required" >&2; exit 1; }
[ -x "$binary" ] || { echo "Binary not found: $binary (run ./build.sh publish)" >&2; exit 1; }

kb() { awk -v k="$1" '$1 == k":" { print $2 }' "/proc/$2/smaps_rollup"; }

for run in $(seq 1 "$runs"); do
  start=$(date +%s%N)
  "$binary" >/dev/null 2>&1 &
  pid=$!
  window=""
  for _ in $(seq 1 200); do
    window=$(wmctrl -lp | awk -v p="$pid" '$3 == p { print $1 }')
    [ -n "$window" ] && break
    sleep 0.02
  done
  elapsed_ms=$(( ($(date +%s%N) - start) / 1000000 ))
  sleep "$idle_seconds"
  rss=$(kb Rss "$pid"); pss=$(kb Pss "$pid"); anon=$(kb Anonymous "$pid")
  heavy=$(grep -oE '[^/]*(Magick|libav|libsw|openal|iris_dri|dri_gbm|libGL)[^/ ]*\.so[^/ ]*' "/proc/$pid/maps" | sort -u | tr '\n' ' ')
  printf 'run %d: window %4d ms | RSS %3d MB | PSS %3d MB | anon %3d MB | heavy libs: %s\n' \
    "$run" "$elapsed_ms" $((rss / 1024)) $((pss / 1024)) $((anon / 1024)) "${heavy:-none}"
  kill "$pid"; wait "$pid" 2>/dev/null || true
  sleep 1
done
