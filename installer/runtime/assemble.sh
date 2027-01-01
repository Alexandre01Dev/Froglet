#!/bin/sh
# Lays out the Froglet runtime of an install from a checkout: what the frog written in Froglet compiles, once, into the
# runtime objects it links every native program with (`frog run`, `frog test`, `frog build`).
#
#   sh installer/runtime/assemble.sh <checkout> <destination> [<frog>]
#
# <destination> is the `runtime` folder beside the install's `bin` folder (~/.frog/runtime for ~/.frog/bin/frog): the
# frog looks for it at <folder of frog>/../runtime when neither --runtime nor FROG_REPO_ROOT is given. It gets
#   native/  froglet-rt.c and every .h of Froglet/Native
#   llvm/    fletllvm-full-rt.c, fletllvm-froglet-rt.c and fletllvm-graph-world.c (the two allocator entry points),
#            fletllvm-inline.c (the short functions clang writes in a program's own code),
#            fletllvm-lib.c (frog build --lib), fletobj.c (what writes and links the programs of frog build on
#            Windows), every .h and .rs of Tools/FletLlvm/runtime, and bindings/, what frog build --lib --for writes
#            packages from
#   mimalloc/  ThirdParty/mimalloc's sources, for a build whose allocator it is
# (the files NativeToolchain.flet's runtimeSources keys the cached objects with, and fletobj.c). Files of an earlier
# layout in those folders are replaced; nothing else in <destination> is touched. Prints each file with its size.
#
# With <frog>, on Windows, that frog builds one small program so that <destination> also gets
#   prebuilt/  the two runtime objects and fletobj.exe, compiled by this machine's clang, each named after its sources:
#              an installed frog then needs no clang, but for --clang and frog build --lib. Any other name there is
#              ignored.
# On a Mac with Apple's processor the same, in each form that a program may be linked with, and the runtime of a page's
# library, --dev and not: the first build in a new home then compiles none of it (6 s). Elsewhere <frog> is left aside.
set -eu
usage="usage: assemble.sh <checkout> <destination> [<frog>]"
src=${1:?$usage}
dst=${2:?$usage}
frog=${3:-}
native="$src/Froglet/Native"
llvm="$src/Tools/FletLlvm/runtime"
for f in "$native/froglet-rt.c" "$llvm/fletllvm-full-rt.c" "$llvm/fletllvm-allocator.h" \
         "$llvm/fletllvm-froglet-rt.c" "$llvm/fletllvm-graph-world.c"; do
    [ -f "$f" ] || { echo "assemble.sh: $f not found: $src is not a Froglet checkout" >&2; exit 1; }
done
mkdir -p "$dst/native" "$dst/llvm/bindings"
rm -rf "$dst/mimalloc/include" "$dst/mimalloc/src"
mkdir -p "$dst/mimalloc"
rm -f "$dst"/native/*.c "$dst"/native/*.h "$dst"/llvm/*.c "$dst"/llvm/*.h "$dst"/llvm/*.rs "$dst"/llvm/bindings/*.template
cp "$native/froglet-rt.c" "$native"/*.h "$native/LICENSE" "$dst/native/"
cp "$llvm/fletllvm-full-rt.c" "$llvm/fletllvm-froglet-rt.c" "$llvm/fletllvm-graph-world.c" \
   "$llvm/fletllvm-inline.c" "$llvm/fletllvm-lib.c" "$llvm/fletobj.c" "$llvm/fletllvm-jvm.java" "$llvm/LICENSE" "$llvm"/*.h "$llvm"/*.rs "$dst/llvm/"
cp "$llvm"/bindings/*.template "$dst/llvm/bindings/"
cp -R "$src/ThirdParty/mimalloc/include" "$src/ThirdParty/mimalloc/src" "$src/ThirdParty/mimalloc/LICENSE" "$dst/mimalloc/"
case "$(uname -s)-$(uname -m)" in MINGW* | MSYS* | CYGWIN* | Darwin-arm64) ;; *) frog="" ;; esac
if [ -n "$frog" ]; then
    work=$(mktemp -d)
    trap 'rm -rf "$work"' EXIT
    rm -f "$dst"/prebuilt/*.o "$dst"/prebuilt/fletobj-*
    printf 'print("ready");\n' > "$work/ready.flet"
    windows() { if command -v cygpath > /dev/null 2>&1; then cygpath -m "$1"; else printf '%s\n' "$1"; fi; }
    env -u FROG_RUNTIME_GC_THRESHOLD -u FROG_DEV_OPT -u FROG_NO_CACHE \
        FROG_PREBUILT="$(windows "$dst")/prebuilt" HOME="$(windows "$work")" USERPROFILE="$(windows "$work")" \
        "$frog" build --native --dev --quiet --runtime "$(windows "$dst")" -o "$(windows "$work")/ready" "$(windows "$work")/ready.flet"
    if [ "$(uname -s)" = Darwin ]; then
        printf 'include std.dom;\nexport fun start() { document.title = "ready"; }\n' > "$work/page.flet"
        for dev in "" --dev; do
            env -u FROG_RUNTIME_GC_THRESHOLD -u FROG_DEV_OPT -u FROG_NO_CACHE FROG_PREBUILT="$dst/prebuilt" HOME="$work" USERPROFILE="$work" \
                "$frog" build --lib --shared $dev --quiet --runtime "$dst" -o "$work/page$dev" "$work/page.flet"
        done
    fi
fi
total=0
for f in "$dst"/native/* "$dst"/llvm/* "$dst"/llvm/bindings/* "$dst"/prebuilt/*; do
    [ -f "$f" ] || continue
    size=$(wc -c < "$f" | tr -d ' ')
    total=$((total + size))
    printf '%9d  %s\n' "$size" "${f#"$dst"/}"
done
size=$(find "$dst/mimalloc" -type f -exec cat {} + | wc -c | tr -d ' ')
total=$((total + size))
printf '%9d  mimalloc/\n' "$size"
printf '%9d  total in %s\n' "$total" "$dst"
