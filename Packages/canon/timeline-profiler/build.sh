#!/usr/bin/env bash
set -euo pipefail

here=$(cd "$(dirname "$0")" && pwd)
if [[ $# != 1 || -z "$1" ]]; then
    echo "Usage: bash build.sh <native-output-directory>" >&2
    exit 64
fi
case "$(uname -s)" in
    Darwin) flags=(-dynamiclib -install_name @rpath/libprofiler.dylib); name=libprofiler.dylib ;;
    Linux)  flags=(-shared -fPIC); name=libprofiler.so ;;
    MINGW*|MSYS*|CYGWIN*) flags=(-shared); name=profiler.dll ;;
    *) echo "Unsupported platform." >&2; exit 1 ;;
esac
mkdir -p "$1"
"${CC:-cc}" -std=c11 -O2 -Wall -Wextra "${flags[@]}" "$here/native/timeline.c" -o "$1/$name"
