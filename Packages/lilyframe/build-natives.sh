#!/usr/bin/env bash
# Builds LilyFrame's native libraries for this platform and puts each in its package's native/<platform>/, where
# project.pad names it, for run-tests.sh and frog publish. The libraries are not committed.
#
#   LILYFRAME=/path/to/lilyframe Packages/lilyframe/build-natives.sh
#   CARGO_TARGET_DIR=/big/disk/target CARGO_BUILD_JOBS=6 LILYFRAME=… Packages/lilyframe/build-natives.sh
#   NO_BUILD=1 LILYFRAME=… Packages/lilyframe/build-natives.sh     # copy what an earlier build left
#
# lilyframe.cronet's real library (liblfnet, Chromium's //net) is not built here: no build of it exists. LilyFrame's
# stand-in (plain HTTP/1.1) is built instead and put in cronet/.native-test/<platform>/, which run-tests.sh uses and
# frog publish does not pack, so the stand-in is never published.
# On Windows, run build-natives.ps1 (the same steps, with MSVC's Rust toolchain); it also gathers the DLLs in
# Packages/lilyframe/.natives/win-x64/, a folder to copy as it is to the machine that publishes, where
#
#   FROM=/path/to/win-x64 RID=win-x64 Packages/lilyframe/build-natives.sh
#
# puts libraries built elsewhere in their packages (each package's native/<RID>/; lfnet, the stand-in, in
# cronet/.native-test/<RID>/), building nothing.
set -euo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

# package folder : cargo package : library file name stem
CRATES=(
    "jsbridge:lilyframe-jsbridge:lilyframe_jsbridge"
    "compiler:lilyframe-compiler:lilyframe_compiler"
    "ui:lilyframe-ui:lilyframe_ui"
    "webview:lilyframe-webview:lilyframe_webview"
    "host:lilyframe-host:lilyframe_host"
)

if [[ -n "${FROM:-}" ]]; then
    RID="${RID:?set RID (win-x64, linux-x64, osx-arm64) with FROM}"
    case "$RID" in
        win-*) PREFIX=""; SUFFIX=.dll ;;
        linux-*) PREFIX=lib; SUFFIX=.so ;;
        osx-*) PREFIX=lib; SUFFIX=.dylib ;;
        *) echo "unknown platform $RID" >&2; exit 64 ;;
    esac
    for entry in "${CRATES[@]}"; do
        IFS=: read -r folder crate stem <<< "$entry"
        file="$FROM/$PREFIX$stem$SUFFIX"
        [[ -f "$file" ]] || { echo "missing: $file" >&2; exit 1; }
        mkdir -p "$HERE/$folder/native/$RID"
        cp "$file" "$HERE/$folder/native/$RID/"
    done
    # Windows' web view loads Microsoft's WebView2Loader.dll from beside lilyframe_webview.dll: the package ships it.
    if [[ "$RID" == win-* ]]; then
        [[ -f "$FROM/WebView2Loader.dll" ]] || { echo "missing: $FROM/WebView2Loader.dll (build-natives.ps1 gathers it)" >&2; exit 1; }
        cp "$FROM/WebView2Loader.dll" "$HERE/webview/native/$RID/"
    fi
    if [[ -f "$FROM/${PREFIX}lfnet$SUFFIX" ]]; then
        mkdir -p "$HERE/cronet/.native-test/$RID"
        cp "$FROM/${PREFIX}lfnet$SUFFIX" "$HERE/cronet/.native-test/$RID/"
    fi
    for entry in "${CRATES[@]}"; do ls -l "$HERE/${entry%%:*}/native/$RID/"; done
    exit 0
fi

LILYFRAME="${LILYFRAME:?set LILYFRAME to a LilyFrame checkout}"
TARGET="${CARGO_TARGET_DIR:-$LILYFRAME/target}"
export CARGO_TARGET_DIR="$TARGET"
echo "== LilyFrame $(git -C "$LILYFRAME" rev-parse HEAD 2>/dev/null || echo '(not a git checkout)')"

case "$(uname -s)-$(uname -m)" in
    Linux-x86_64) RID=linux-x64; PREFIX=lib; SUFFIX=.so ;;
    Darwin-arm64) RID=osx-arm64; PREFIX=lib; SUFFIX=.dylib ;;
    *) echo "use build-natives.ps1 on Windows; no LilyFrame build for $(uname -s)-$(uname -m)" >&2; exit 64 ;;
esac

for entry in "${CRATES[@]}"; do
    IFS=: read -r folder crate stem <<< "$entry"
    if [[ "${NO_BUILD:-0}" != "1" ]]; then
        echo "== cargo build --release --lib ($crate)"
        (cd "$LILYFRAME/native/$crate" && cargo build --release --lib)
    fi
    built="$TARGET/release/$PREFIX$stem$SUFFIX"
    [[ -f "$built" ]] || { echo "not built: $built" >&2; exit 1; }
    mkdir -p "$HERE/$folder/native/$RID"
    cp "$built" "$HERE/$folder/native/$RID/"
    # The symbols a debugger wants stay in the build folder; the package carries the exported ones only.
    if command -v strip > /dev/null; then
        if [[ "$RID" == linux-* ]]; then
            strip --strip-unneeded "$HERE/$folder/native/$RID/$PREFIX$stem$SUFFIX"
        else
            strip -x "$HERE/$folder/native/$RID/$PREFIX$stem$SUFFIX"
        fi
    fi
done

if [[ "${NO_BUILD:-0}" != "1" ]]; then
    echo "== cargo build --release --example lfnet-stand-in (lilyframe-cronet's stand-in, for the tests only)"
    (cd "$LILYFRAME/native/lilyframe-cronet" && cargo build --release --example lfnet-stand-in)
fi
mkdir -p "$HERE/cronet/.native-test/$RID"
cp "$TARGET/release/examples/${PREFIX}lfnet_stand_in$SUFFIX" "$HERE/cronet/.native-test/$RID/${PREFIX}lfnet$SUFFIX"

echo "== native/$RID"
for folder in jsbridge compiler ui webview host; do
    ls -l "$HERE/$folder/native/$RID/"
done
ls -l "$HERE/cronet/.native-test/$RID/"
