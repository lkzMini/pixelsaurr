#!/usr/bin/env bash
# Runs Pixelsaurr on its own X display, never on the user's session.
#
#   tools/run-isolated.sh start [--gpu] [--bin PATH] [-- app args]
#       Xvfb (software render, screenshots work) or, with --gpu, gamescope headless
#       (Xwayland on the real GPU, no window anywhere; screenshots are not available).
#   tools/run-isolated.sh xdo <xdotool args>     e.g. xdo mousemove 400 300 click 1 / xdo key ctrl+s
#   tools/run-isolated.sh type TEXT
#   tools/run-isolated.sh shot FILE.png
#   tools/run-isolated.sh env                    prints DISPLAY, HOME and the app PID
#   tools/run-isolated.sh stop
#   tools/run-isolated.sh gpu-check [--bin PATH] prints the backend the app really renders with
#
# HOME, XDG_* and XDG_RUNTIME_DIR point to a temporary folder ($PIXELSAURR_UI_DIR, default
# ${TMPDIR:-/tmp}/pixelsaurr-ui) and the app gets a private D-Bus session, so it cannot reach
# the user's settings, files, portals or keyring.
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "$0")/.." && pwd)"
STATE="${PIXELSAURR_UI_DIR:-${TMPDIR:-/tmp}/pixelsaurr-ui}"
BIN="$ROOT_DIR/src/Pixelsaurr.App/bin/Debug/net10.0/pixelsaurr"
SIZE="${PIXELSAURR_UI_SIZE:-1366x768}"

isolate_env() {
    mkdir -p "$STATE/home" "$STATE/config" "$STATE/state" "$STATE/cache" "$STATE/runtime"
    chmod 700 "$STATE/runtime"
    export HOME="$STATE/home" XDG_CONFIG_HOME="$STATE/config" XDG_STATE_HOME="$STATE/state"
    export XDG_CACHE_HOME="$STATE/cache" XDG_RUNTIME_DIR="$STATE/runtime" GTK_USE_PORTAL=0
    unset WAYLAND_DISPLAY DBUS_SESSION_BUS_ADDRESS SSH_AUTH_SOCK GNOME_KEYRING_CONTROL
}

free_display() {
    local n=90
    while [ -e "/tmp/.X11-unix/X$n" ] || [ -e "/tmp/.X$n-lock" ]; do n=$((n + 1)); done
    echo ":$n"
}

load_state() {
    [ -f "$STATE/session" ] || { echo "No isolated session running (tools/run-isolated.sh start)." >&2; exit 1; }
    # shellcheck disable=SC1091
    source "$STATE/session"
    export DISPLAY
}

parse_bin() {
    APP_ARGS=()
    GPU=0
    while [ $# -gt 0 ]; do
        case "$1" in
            --gpu) GPU=1 ;;
            --bin) BIN="$(realpath "$2")"; shift ;;
            --) shift; APP_ARGS=("$@"); break ;;
            *) APP_ARGS+=("$1") ;;
        esac
        shift
    done
    [ -x "$BIN" ] || { echo "Binary not found: $BIN (./build.sh build)" >&2; exit 1; }
}

cmd_start() {
    parse_bin "$@"
    [ -f "$STATE/session" ] && { echo "Already running; use stop first." >&2; exit 1; }
    isolate_env
    local log="$STATE/app.log"
    if [ "$GPU" = 1 ]; then
        command -v gamescope >/dev/null || { echo "gamescope is not installed." >&2; exit 1; }
        rm -f "$STATE/display"
        setsid dbus-run-session -- gamescope --backend headless -W "${SIZE%x*}" -H "${SIZE#*x}" -- \
            sh -c 'echo "$DISPLAY" > "$0/display"; exec "$@"' "$STATE" "$BIN" "${APP_ARGS[@]}" >"$log" 2>&1 &
        local pid=$!
        for _ in $(seq 50); do [ -s "$STATE/display" ] && break; sleep 0.2; done
        echo "DISPLAY=$(cat "$STATE/display")" > "$STATE/session"
        echo "SERVER_PID=$pid" >> "$STATE/session"
    else
        local display
        display="$(free_display)"
        setsid Xvfb "$display" -screen 0 "${SIZE}x24" -nolisten tcp >"$STATE/xvfb.log" 2>&1 &
        echo "DISPLAY=$display" > "$STATE/session"
        echo "SERVER_PID=$!" >> "$STATE/session"
        for _ in $(seq 50); do [ -e "/tmp/.X11-unix/X${display#:}" ] && break; sleep 0.1; done
        DISPLAY="$display" setsid dbus-run-session -- "$BIN" "${APP_ARGS[@]}" >"$log" 2>&1 &
        echo "APP_PID=$!" >> "$STATE/session"
    fi
    load_state
    echo "Isolated session on DISPLAY=$DISPLAY, files in $STATE"
}

cmd_stop() {
    load_state
    [ -n "${APP_PID:-}" ] && kill -- "-$APP_PID" 2>/dev/null || true
    sleep 0.5
    kill -- "-$SERVER_PID" 2>/dev/null || true
    rm -f "$STATE/session" "$STATE/display"
    echo "Stopped."
}

cmd_shot() {
    load_state
    ffmpeg -loglevel error -y -f x11grab -video_size "$SIZE" -i "$DISPLAY" -frames:v 1 "$1"
    echo "$1"
}

cmd_gpu_check() {
    parse_bin "$@"
    isolate_env
    if command -v gamescope >/dev/null; then
        printf 'GPU display (gamescope + Xwayland): '
        timeout 60 dbus-run-session -- gamescope --backend headless -W 800 -H 600 -- "$BIN" --render-info 2>/dev/null \
            | grep -E '^(GPU|Software)' || echo "no answer"
    fi
    printf 'Xvfb (no GPU, expected software): '
    local display
    display="$(free_display)"
    Xvfb "$display" -screen 0 800x600x24 -nolisten tcp >/dev/null 2>&1 &
    local xvfb=$!
    sleep 0.5
    DISPLAY="$display" timeout 60 dbus-run-session -- "$BIN" --render-info 2>/dev/null \
        | grep -E '^(GPU|Software)' || echo "no answer"
    kill "$xvfb"
}

case "${1:-}" in
    start) shift; cmd_start "$@" ;;
    stop) cmd_stop ;;
    xdo) shift; load_state; xdotool "$@" ;;
    type) shift; load_state; xdotool type --delay 30 -- "$*" ;;
    shot) shift; cmd_shot "$1" ;;
    env) load_state; cat "$STATE/session"; echo "HOME=$STATE/home" ;;
    gpu-check) shift; cmd_gpu_check "$@" ;;
    *) sed -n '2,17p' "$0"; exit 1 ;;
esac
