#!/usr/bin/env bash
# HttpEvents.sh <frog> <work folder>: what the server of std.http in native programs has beyond the C# frog's
# (Tools/FletLlvm/runtime/fletllvm-http.h): answers that stay open for events (response.events(), text/event-stream), with
# their bounds and their ends, and answers in bytes (response.bytes()). Needs python3, and 1,100 open files.
set -u
[ $# -eq 2 ] || { echo "usage: HttpEvents.sh <frog> <work folder>" >&2; exit 2; }
frog=$(cd "$(dirname "$1")" && pwd)/$(basename "$1")
mkdir -p "$2" && work=$(cd "$2" && pwd -P)
here=$(cd "$(dirname "$0")" && pwd)
export FROG_REPO_ROOT=${FROG_REPO_ROOT:-$(cd "$here/../../.." && pwd)} USERPROFILE=${USERPROFILE:-$work/home}
printf 'project events {\n    include std\n    capability net\n}\n' > "$work/project.pad"
cp "$here/http_events/server.flet" "$work/server.flet"
"$frog" build --native ${BUILD:---release} "$work/server.flet" -o "$work/server" > "$work/build.txt" 2>&1 || { cat "$work/build.txt"; exit 1; }
"$work/server" > "$work/server.txt" 2> "$work/server.err" &
server=$!
trap 'kill $server 2> /dev/null' EXIT
for _ in $(seq 1 200); do [ -s "$work/server.txt" ] && break; sleep 0.05; done
python3 -I "$here/http_events/requests.py" "$(head -1 "$work/server.txt")" $server
failed=$?
start=$SECONDS
wait $server
code=$?
if [ $code = 0 ] && [ $((SECONDS - start)) -le 4 ] && grep -q "Server stopped" "$work/server.err"; then echo "ok    and the program ends"
else echo "FAIL  the program ended with $code after $((SECONDS - start)) s"; cat "$work/server.err"; failed=1; fi
grep -E "^(GET|POST) .* failed" "$work/server.txt" | sort -u
[ $failed = 0 ]
