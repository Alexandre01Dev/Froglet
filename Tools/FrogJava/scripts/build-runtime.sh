#!/usr/bin/env bash
# Builds froglet-runtime.jar: the Java runtime (dev.froglet.*) and, when given, the native FletVm of this machine
# under dev/froglet/native/<os>-<arch>/. Needs a JDK 22+ (javac, jar) and nothing else.
#
#   scripts/build-runtime.sh <output folder> [<folder with fletvm_embed.dll|.so|.dylib and the libraries it needs>]
#
# The native folder is what scripts/build-native.sh writes. To ship several platforms, build the native folder on each
# platform and pass FROGLET_NATIVE_EXTRA=<folder holding <os>-<arch>/ subfolders, each with its files.txt>.
set -euo pipefail
here="$(cd "$(dirname "$0")/.." && pwd)"
out="${1:?usage: build-runtime.sh <output folder> [native folder]}"
native="${2:-}"
mkdir -p "$out"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
sources=()
while IFS= read -r file; do sources+=("$file"); done < <(find "$here/runtime/src/main/java" -name '*.java')
javac --release 22 -Xlint:all -d "$work/classes" "${sources[@]}"

platform() {
    local os arch
    case "$(uname -s)" in
        MINGW*|MSYS*|CYGWIN*|Windows*) os=windows ;;
        Darwin) os=macos ;;
        *) os=linux ;;
    esac
    case "$(uname -m)" in
        x86_64|amd64) arch=x86_64 ;;
        arm64|aarch64) arch=aarch64 ;;
        *) arch="$(uname -m)" ;;
    esac
    echo "$os-$arch"
}

if [ -n "$native" ]; then
    target="$work/classes/dev/froglet/native/$(platform)"
    mkdir -p "$target"
    # The libraries the embedding library imports come first in files.txt: the runtime loads them before it.
    : > "$target/files.txt"
    for file in "$native"/*; do
        case "$file" in
            *fletvm_embed.dll|*libfletvm_embed.so|*libfletvm_embed.dylib) ;;
            *.dll|*.so|*.dylib) cp "$file" "$target/"; basename "$file" >> "$target/files.txt" ;;
        esac
    done
    found=0
    for file in "$native"/fletvm_embed.dll "$native"/libfletvm_embed.so "$native"/libfletvm_embed.dylib; do
        if [ -f "$file" ]; then cp "$file" "$target/"; basename "$file" >> "$target/files.txt"; found=1; fi
    done
    if [ "$found" = 0 ]; then
        echo "no fletvm_embed library in $native" >&2
        exit 1
    fi
fi
if [ -n "${FROGLET_NATIVE_EXTRA:-}" ]; then
    mkdir -p "$work/classes/dev/froglet/native"
    cp -r "$FROGLET_NATIVE_EXTRA"/. "$work/classes/dev/froglet/native/"
fi

cat > "$work/manifest.txt" <<MANIFEST
Automatic-Module-Name: dev.froglet.runtime
Enable-Native-Access: ALL-UNNAMED
MANIFEST
jar --create --file "$out/froglet-runtime.jar" --manifest "$work/manifest.txt" -C "$work/classes" .
echo "$out/froglet-runtime.jar"
