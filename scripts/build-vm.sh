#!/usr/bin/env bash
# Build the VM with companion libraries next to it, without pinning a build directory in its externs.
set -euo pipefail
root=$(cd "$(dirname "$0")/.." && pwd)
dest=${1:?usage: build-vm.sh NEW_DIRECTORY}
: "${FROG:?Set FROG to the full path of a native frog}"
[[ "$FROG" = /* && $("$FROG" --version) = *"native Froglet"* ]]
mkdir -- "$dest"
dest=$(cd "$dest" && pwd)
src=$(mktemp -d)
trap 'rm -rf "$src"' EXIT
cp -R "$root/Tools/FletVm/." "$src/"
awk '/^    native fletvm_(jit|tier) \{/ { print "    native " $2; block=1; next }
     block && /^    }/ { block=0; next } !block' "$root/Tools/FletVm/project.pad" > "$src/project.pad"
exe=""
for name in fletvm_jit fletvm_tier; do
    case "$(uname -s)" in
        Darwin) flags=(-fPIC -dynamiclib -install_name "@rpath/lib$name.dylib" -o "$dest/lib$name.dylib") ;;
        Linux) flags=(-fPIC -shared -o "$dest/lib$name.so" -lm -ldl -pthread) ;;
        MINGW*|MSYS*|CYGWIN*) exe=.exe; flags=(-shared -o "$dest/$name.dll") ;;
        *) exit 64 ;;
    esac
    "${CC:-clang}" -std=c11 -O2 "$src/Host/native/$name.c" "${flags[@]}"
done
FROG_REPO_ROOT="$root" "$FROG" build --native --release -o "$dest/fletvm$exe" "$src/main.flet"
