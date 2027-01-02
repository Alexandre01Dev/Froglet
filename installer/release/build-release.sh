#!/usr/bin/env bash
# Package the native binaries built on this host. No upload or cross-compilation.
set -euo pipefail
root=$(cd "$(dirname "$0")/../.." && pwd)
: "${FROG:?Set FROG to the full path of a native frog}" "${FLETVM:?Set FLETVM to the full path of fletvm}"
out=${1:?usage: build-release.sh NEW_DIRECTORY [--froglight RID=FILE] [--froglight-lib RID=FILE] [--project-window RID=DIR] [--vsix FILE]}
shift
[[ "$FROG" = /* && "$FLETVM" = /* && -x "$FROG" && -x "$FLETVM" ]]
[[ $("$FROG" --version) = *"native Froglet"* ]] || { echo 'Expected a native compiler.' >&2; exit 64; }
exe=
case "$(uname -s)-$(uname -m)" in
    Darwin-arm64) rid=osx-arm64 ;;
    Darwin-x86_64) rid=osx-x64 ;;
    Linux-x86_64) rid=linux-x64 ;;
    Linux-aarch64|Linux-arm64) rid=linux-arm64 ;;
    MINGW*-x86_64|MSYS*-x86_64|CYGWIN*-x86_64) rid=win-x64; exe=.exe ;;
    *) echo 'Unsupported release host.' >&2; exit 64 ;;
esac
light=""; window=""; vsix=""; extra=()
while (( $# )); do
    [[ $# -ge 2 ]] || exit 64
    if [[ "$1" != --vsix && "${2%%=*}" != "$rid" ]]; then echo "Expected $rid=PATH" >&2; exit 64; fi
    case "$1" in
        --froglight) light=${2#*=} ;;
        --froglight-lib) extra+=("${2#*=}") ;;
        --project-window) window=${2#*=} ;;
        --vsix) vsix=$2 ;;
        *) echo "Unsupported option $1" >&2; exit 64 ;;
    esac
    shift 2
done
mkdir -- "$out"
out=$(cd "$out" && pwd)
stage=$(mktemp -d)
trap 'rm -rf "$stage"' EXIT
cp "$FROG" "$stage/frog$exe"
cp "$FLETVM" "$stage/fletvm$exe"
case "$rid" in
    osx-*) libs=(libfletvm_jit.dylib libfletvm_tier.dylib) ;;
    linux-*) libs=(libfletvm_jit.so libfletvm_tier.so) ;;
    win-*) libs=(fletvm_jit.dll fletvm_tier.dll) ;;
esac
for lib in "${libs[@]}"; do cp "$(dirname "$FLETVM")/$lib" "$stage/"; done
cp "$root"/LICENSE* "$stage/"
sh "$root/installer/runtime/assemble.sh" "$root" "$stage/runtime" "$FROG" > "$out/runtime.txt"
sh "$root/installer/ai/assemble.sh" "$root" "$stage/ai" > "$out/ai.txt"
# Keep the offline catalogue and dialogue workbench beside the installed bin/.
mkdir -p "$stage/languages"
cp -R "$root/Bundled" "$stage/Bundled"
cp -R "$root/Editors/Languages/dialogue" "$stage/languages/dialogue"
export COPYFILE_DISABLE=1
if [ -n "$exe" ]; then
    name=frog-$rid.zip
    (cd "$stage" && python3 -I -m zipfile -c "$out/$name" frog.exe fletvm.exe "${libs[@]}" runtime ai Bundled languages LICENSE*)
else
    name=frog-$rid.tar.gz
    tar -C "$stage" -czf "$out/$name" frog fletvm "${libs[@]}" runtime ai Bundled languages LICENSE LICENSE-MIT LICENSE-APACHE LICENSE-MPL
fi
if [ -n "$light" ]; then
    folder="$stage/light"
    mkdir "$folder"
    cp "$light" "$folder/froglight$exe"
    chmod +x "$folder/froglight$exe"
    if (( ${#extra[@]} )); then
        for lib in "${extra[@]}"; do
            [[ ! -e "$folder/$(basename "$lib")" ]] || exit 64
            cp "$lib" "$folder/"
        done
    fi
    if [ -n "$window" ]; then cp -R "$window" "$folder/project-window"; fi
    if [ -n "$exe" ]; then
        (cd "$folder" && python3 -I -m zipfile -c "$out/froglight-$rid.zip" .)
    else
        tar -C "$folder" -czf "$out/froglight-$rid.tar.gz" .
    fi
elif [ -n "$window" ] || (( ${#extra[@]} )); then
    echo '--froglight is required for its libraries or project window.' >&2; exit 64
fi
version=$("$FROG" --version | awk 'NR==1 {print $2}')
if [ -n "$vsix" ]; then cp "$vsix" "$out/froglet-language-$version.vsix"; fi
python3 -I - "$out" "$version" "$(git -C "$root" rev-parse HEAD)" <<'MANIFEST'
from pathlib import Path
import json, hashlib, sys
folder = Path(sys.argv[1])
release = dict(version=sys.argv[2], tag="frog-v"+sys.argv[2], commit=sys.argv[3], files={})
for file in sorted(folder.iterdir()):
    if file.name.endswith((".tar.gz", ".zip", ".vsix")):
        release["files"][file.name] = hashlib.sha256(file.read_bytes()).hexdigest()
manifest = folder/"release.json"
manifest.write_text(json.dumps(release, indent=2)+"\n")
for name in [*release["files"], manifest.name]:
    digest = hashlib.sha256((folder/name).read_bytes()).hexdigest()
    (folder/(name+".sha256")).write_text(f"{digest}  {name}\n")
MANIFEST
cat "$out/$name.sha256"
