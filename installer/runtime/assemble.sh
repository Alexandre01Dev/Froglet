#!/bin/sh
# Lays out the Froglet runtime of an install from a checkout: what the frog written in Froglet compiles, once, into the
# runtime objects it links every native program with (`frog run`, `frog test`, `frog build`).
#
#   sh installer/runtime/assemble.sh <checkout> <destination>
#
# <destination> is the `runtime` folder beside the install's `bin` folder (~/.frog/runtime for ~/.frog/bin/frog): the
# frog looks for it at <folder of frog>/../runtime when neither --runtime nor FROG_REPO_ROOT is given. It gets
#   native/  froglet-rt.c and every .h of Froglet/Native
#   llvm/    fletllvm-full-rt.c, fletllvm-lib.c (frog build --lib) and every .h of Tools/FletLlvm/runtime
# (the files NativeToolchain.flet's runtimeSources keys the cached objects with). Files of an earlier layout in those
# two folders are replaced; nothing else in <destination> is touched. Prints each file with its size.
set -eu
usage="usage: assemble.sh <checkout> <destination>"
src=${1:?$usage}
dst=${2:?$usage}
native="$src/Froglet/Native"
llvm="$src/Tools/FletLlvm/runtime"
for f in "$native/froglet-rt.c" "$llvm/fletllvm-full-rt.c"; do
    [ -f "$f" ] || { echo "assemble.sh: $f not found: $src is not a Froglet checkout" >&2; exit 1; }
done
mkdir -p "$dst/native" "$dst/llvm"
rm -f "$dst"/native/*.c "$dst"/native/*.h "$dst"/llvm/*.c "$dst"/llvm/*.h
cp "$native/froglet-rt.c" "$native"/*.h "$dst/native/"
cp "$llvm/fletllvm-full-rt.c" "$llvm/fletllvm-lib.c" "$llvm"/*.h "$dst/llvm/"
total=0
for f in "$dst"/native/* "$dst"/llvm/*; do
    size=$(wc -c < "$f" | tr -d ' ')
    total=$((total + size))
    printf '%9d  %s\n' "$size" "${f#"$dst"/}"
done
printf '%9d  total in %s\n' "$total" "$dst"
