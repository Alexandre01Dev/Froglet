#!/usr/bin/env bash
# The server of std.http in native programs (Tools/FletLlvm/runtime/fletllvm-http.h): what it answers, byte for byte, to
# requests that are right, wrong, in pieces or too slow; what the program prints; how Ctrl+C and SIGTERM end it; the port
# `--port` imposes; what `capability net` grants; and the servers that the documentation shows. The answers expected
# (http_server/*.txt) are the C# frog's: `HttpServer.sh <the C# frog> <work folder> write` writes them. Needs python3.
#
#   Tools/FrogCliSelfHost/tests/HttpServer.sh <frog> <work folder>
set -u
usage="usage: HttpServer.sh <frog> <work folder> [write]"
frog=${1:?$usage}
work=${2:?$usage}
write=${3:-}
root=$(cd "$(dirname "$0")/../../.." && pwd)
here="$root/Tools/FrogCliSelfHost/tests/http_server"
mkdir -p "$work/home" "$work/own"
work=$(cd "$work" && pwd -P)
export HOME="$work/home" USERPROFILE="$work/home" FROG_REPO_ROOT="$root"
failed=0

# check <name>: what is in $work/<name>.txt is what the C# frog answered.
check() {
    if [ "$write" = write ]; then
        cp "$work/$1.txt" "$here/$1.txt"
        echo "wrote $1"
    elif cmp -s "$here/$1.txt" "$work/$1.txt"; then
        echo "ok   $1"
    else
        echo "FAIL $1"
        diff -a "$here/$1.txt" "$work/$1.txt" | head -40
        failed=1
    fi
}

ask() { python3 -I "$here/requests.py" "$@"; }

# The byte-for-byte server transcripts include stderr. Select the same
# diagnostic policy as the original fixtures; GraphWarnings checks both
# policies and the default independently, including cached commands.
server_run=("$frog" run)
if [ "$write" != write ]; then
    server_run+=(--gc-warning off)
fi

cp "$here/messages.flet" "$here/server.flet" "$work/own/"
printf 'project own {\n    include std\n    capability net\n}\n' > "$work/own/project.pad"
# A text helper alone must not pull the poll loop and the listening sockets
# into a release binary. Check the same marker in a real server as a control.
if [ "$write" != write ] && [ "$(uname -s)" = Darwin ]; then
    printf 'print(17);\n' > "$work/own/number.flet"
    printf 'include http;\nprint(escapeHtml("a&b"));\n' > "$work/own/escape.flet"
    for kind in number escape server; do
        bin="$work/check-$kind"
        if ! "$frog" build --native --release --clang "$work/own/$kind.flet" -o "$bin"; then
            echo "FAIL could not build $kind"
            failed=1
            continue
        fi
        if ! nm -u "$bin" > "$bin.imports"; then
            echo "FAIL could not inspect imports of $kind"
            failed=1
            continue
        fi
        LC_ALL=C grep -aqF 'Serving until Ctrl+C.' "$bin"
        marker=$?
        # Apple nm -u can print a bare name or one preceded by whitespace.
        LC_ALL=C grep -Eq '(^|[[:space:]])_listen$' "$bin.imports"
        listen=$?
        absent=1
        [ "$kind" != server ] || absent=0
        if [ "$marker" != "$absent" ] || [ "$listen" != "$absent" ]; then
            echo "FAIL $kind: expected grep status $absent, got marker=$marker _listen=$listen"
            failed=1
        fi
        if [ "$kind" != server ]; then
            expected=17
            [ "$kind" = number ] || expected='a&amp;b'
            if ! actual=$("$bin") || [ "$actual" != "$expected" ]; then
                echo "FAIL $kind: expected '$expected', got '$actual'"
                failed=1
            fi
        fi
    done
fi
"$frog" run "$work/own/messages.flet" > "$work/messages.txt" 2> "$work/messages.err" || cat "$work/messages.err"
check messages
for cases in ANSWERS REFUSED SLOW TERMINAL; do
    ask $cases "${server_run[@]}" "$work/own/server.flet" > "$work/$cases.txt" 2>&1
    check $cases
done

rm -rf "$work/grants" "$work/examples"
cp -R "$here/grants" "$work/grants"
{ "$frog" run "$work/grants/main.flet" && "$frog" run --port 0 "$work/grants/main.flet"; } > "$work/grants.txt" 2> "$work/grants.err" || cat "$work/grants.err"
check grants

mkdir -p "$work/examples/std" "$work/examples/notes"
cp -R "$root/Site/examples/std/http" "$work/examples/std/http"
cp -R "$root/Site/examples/notes/http" "$root/Site/examples/notes/http-server" "$root/Site/examples/notes/web-server" "$work/examples/notes/"
cp -R "$root/Examples/Froglet/web_server" "$work/examples/web_server"
# The note's server uses the modules of its core, and these two programs need the line that lets them listen.
cp "$work/examples/notes/web-server/core/"{primes,limits,answer}.flet "$work/examples/notes/web-server/server/"
for folder in notes/web-server/server web_server; do
    printf 'project shown {\n    include std\n    capability net\n}\n' > "$work/examples/$folder/project.pad"
done
for example in std/http/escape std/http/routes notes/web-server/core; do
    if [ "$("$frog" run "$work/examples/$example/main.flet" 2> "$work/example.err")" = "$(cat "$root/Site/examples/$example/expected.txt")" ]; then
        echo "ok   $example"
    else
        echo "FAIL $example"
        cat "$work/example.err"
        failed=1
    fi
done
"$frog" run "$work/examples/notes/http/route-not-slash-oops/main.flet" > "$work/oops.txt" 2>&1
code=$?
if [ $code = 2 ] && grep -q "FLET3002: A route path starts with '/'\." "$work/oops.txt"; then
    echo "ok   notes/http/route-not-slash-oops"
else
    echo "FAIL notes/http/route-not-slash-oops: ended $code"
    cat "$work/oops.txt"
    failed=1
fi
for example in std/http/server notes/http/headers notes/http/stop-on-request notes/http/vote-api notes/http-server/form notes/http-server/notes \
    notes/http-server/port notes/http-server/wrap notes/web-server/server web_server; do
    file="$work/examples/$example/main.flet"
    [ -f "$file" ] || file="$work/examples/$example/server.flet"
    echo "=== $example"
    ask "$example" "${server_run[@]}" --port 0 "$file"
done > "$work/examples.txt" 2>&1
check examples

# client-with-curl asks vote-api, by the port that one has here.
if command -v curl > /dev/null; then
    "$frog" run --port 0 "$work/examples/notes/http/vote-api/main.flet" > "$work/vote.txt" 2>&1 &
    server=$!
    for _ in $(seq 1 9000); do
        grep -q "listening on" "$work/vote.txt" || ! kill -0 $server 2> /dev/null || { sleep 0.1; continue; }
        break
    done
    port=$(sed -n 's/^listening on .*:\([0-9]*\)$/\1/p' "$work/vote.txt")
    client="$work/examples/notes/http/client-with-curl"
    sed "s/:8085/:$port/" "$root/Site/examples/notes/http/client-with-curl/main.flet" > "$client/main.flet"
    # What std.process.output says of a program that failed is not the server's: only its code is compared.
    code_only='s/^\(FLET3005\) .*/\1/'
    "$frog" run "$client/main.flet" 2> "$work/example.err" | sed "$code_only" > "$work/client.txt"
    if sed "$code_only" "$client/expected.txt" | diff - "$work/client.txt"; then
        echo "ok   notes/http/client-with-curl"
    else
        echo "FAIL notes/http/client-with-curl"
        cat "$work/example.err" "$work/vote.txt"
        failed=1
    fi
    kill -TERM $server 2> /dev/null
    wait $server
fi
exit $failed
