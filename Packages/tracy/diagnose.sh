#!/usr/bin/env bash
# Explicit adapter for frog diagnose. The profiler, application and compiler have separate lifetimes.
set -euo pipefail
frog=$1 source_path=$2 out=$3 seconds=$4 depth=$5
capture=${FROG_TRACY_CAPTURE:?Set FROG_TRACY_CAPTURE to the absolute path to tracy-capture 0.14.1}
[[ "$capture" = /* && -x "$capture" ]] || { echo "Invalid FROG_TRACY_CAPTURE." >&2; exit 64; }
converter=${FROG_TRACY_EXPORT:-}
if [[ -n "$converter" && ( "$converter" != /* || ! -x "$converter" || ! -f "$converter" ) ]]; then
    echo "Invalid FROG_TRACY_EXPORT." >&2
    exit 64
fi
limit=$(command -v timeout || command -v gtimeout || true)
[[ -n "$limit" ]] || { echo "Install GNU timeout first." >&2; exit 1; }
mkdir -p "$(dirname "$out")"
mkdir "$out"
"$frog" build --dev --native "$source_path" -o "$out/program"
# No default viewer or broadcast port. The client itself listens only on loopback.
port=$(( 30000 + RANDOM % 16000 ))
TRACY_PORT="$port" FROG_TRACE_DEPTH="$depth" "$limit" -k 2 "$((seconds + 15))" "$out/program" --wait >"$out/program.log" 2>&1 &
child=$!
trap 'kill "$child" 2>/dev/null || true' EXIT
sleep 0.5
if ! kill -0 "$child" 2>/dev/null; then
    echo "The application exited before capture. Import tracy and call waitForViewer in the profiling entry point." >&2
    exit 1
fi
"$limit" -k 2 "$((seconds + 12))" "$capture" -a 127.0.0.1 -p "$port" -o "$out/capture.tracy" -s "$seconds" > "$out/capture.log" 2>&1
rc=0
wait "$child" || rc=$?
trap - EXIT
if [ "$rc" -ne 0 ]; then cat "$out/program.log" >&2; exit "$rc"; fi
if [ ! -s "$out/capture.tracy" ] || ! grep -Eq 'Zones: [1-9]' "$out/capture.log"; then
    echo "The trace contains no zones. Record a measure and call finishCapture before exit." >&2
    exit 1
fi
if [[ -n "$converter" ]]; then
    "$limit" -k 2 45 "$converter" "$out/capture.tracy" "$out/trace.json"
    test -s "$out/trace.json"
    printf 'Saved %s\n' "$out/trace.json"
fi
printf 'Saved %s\n' "$out/capture.tracy"
