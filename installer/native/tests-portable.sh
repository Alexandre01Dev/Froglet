#!/usr/bin/env bash
# Check the real shell installer without a network or a real user profile.
set -euo pipefail
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
mkdir -p "$tmp/bin" "$tmp/home"
cat >"$tmp/bin/uname" <<'STUB'
#!/bin/sh
if [ "$1" = -s ]; then echo "$system"; else echo "$cpu"; fi
STUB
cat >"$tmp/bin/curl" <<'STUB'
#!/bin/sh
while [ "$#" -gt 0 ]; do
    case "$1" in
      */native-*.txt) printf '%s\n' "${1##*/}" >"$HOME/request"; exit 1 ;;
    esac
    shift
done
exit 2
STUB
chmod +x "$tmp/bin/"*
while read -r system cpu rid; do
    rm -f "$tmp/home/request"
    if env HOME="$tmp/home" system="$system" cpu="$cpu" PATH="$tmp/bin:$PATH" sh installer/native/install.sh 2>"$tmp/log"; then
        exit 1
    fi
    if [[ "$rid" = unsupported ]]; then
        test ! -f "$tmp/home/request"
        grep -Fq 'Unsupported system' "$tmp/log"
    else
        grep -Fxq "native-$rid.txt" "$tmp/home/request"
    fi
done <<'MATRIX'
Darwin arm64 osx-arm64
Darwin x86_64 osx-x64
Linux x86_64 linux-x64
Linux aarch64 linux-arm64
Linux arm64 linux-arm64
Linux i386 unsupported
FreeBSD x86_64 unsupported
MATRIX
echo "Platform routing passed."
