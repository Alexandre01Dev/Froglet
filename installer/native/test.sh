#!/usr/bin/env bash
# The install must stop before extracting or executing an unverified download.
set -euo pipefail
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
mkdir -p "$tmp/bin" "$tmp/home/.frog/bin"
printf 'existing installation\n' >"$tmp/home/.frog/bin/frog"
cat >"$tmp/bin/curl" <<'FAKE'
#!/bin/sh
set -eu
while [ "$#" -gt 0 ]; do
    case "$1" in
        */native-*.txt) manifest=yes ;;
        -o) shift; out=$1 ;;
    esac
    shift
done
if [ "${manifest:-}" = yes ]; then
    printf '%040d %064d\n' 0 0 >"$out"
else
    printf 'corrupted\n' >"$out"
fi
FAKE
# Keep the checksum fixture on a supported platform even when invoked from Git Bash.
case "$(uname -s)" in
    MINGW*|MSYS*|CYGWIN*)
        cat >"$tmp/bin/uname" <<'STUB'
#!/bin/sh
if [ "$1" = -s ]; then echo Linux; else echo x86_64; fi
STUB
        chmod +x "$tmp/bin/uname" ;;
esac
chmod +x "$tmp/bin/curl"
if HOME="$tmp/home" PATH="$tmp/bin:$PATH" sh installer/native/install.sh >"$tmp/log" 2>&1; then
    exit 1
fi
grep -Fq 'Archive checksum mismatch' "$tmp/log"
grep -Fxq 'existing installation' "$tmp/home/.frog/bin/frog"
test ! -e "$tmp/home/.frog/native/bin/frog"
echo 'Corrupted archive rejected and existing launcher preserved.'
