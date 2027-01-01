#!/usr/bin/env bash
# Usage: CLibraryCompact.sh <Froglet-written frog> [scratch directory]
# Verify the actual clang commands, exports and cache behavior of build --lib on macOS and Linux.
set -Eeuo pipefail
trap 'echo "CLibraryCompact.sh, line $LINENO: not what was expected" >&2' ERR

frog=${1:?pass the Froglet-written frog}
root=$(cd "$(dirname "$0")/../../.." && pwd)
work=$(mktemp -d "${2:-${TMPDIR:-/tmp}}/frog-lib-opt.XXXXXX")
trap 'rm -rf "$work"' EXIT
export HOME="$work/home" USERPROFILE="$work/home" FROG_REPO_ROOT="$root"
export FROG_JOBS=4
unset FROG_NO_CACHE FROG_LIB_OPT
mkdir -p "$HOME"
export CC_LOG="$work/clang.log"
cat > "$work/record-cc" <<'CC'
#!/bin/sh
printf '%s\n' "$*" >> "$CC_LOG"
exec clang "$@"
CC
chmod +x "$work/record-cc"
printf 'export fun twice(x: Int): Int { return x * 2; }\n' > "$work/tiny.flet"
out="$work/lib"
cache="$HOME/.frog/cache/selfhost-rt"

build() {
    : > "$CC_LOG"
    "$frog" build --lib --shared "$work/tiny.flet" --cc "$work/record-cc" -o "$out" "$@"
    if [ "$(uname)" = Darwin ]; then
        nm -gUj "$out/libtiny.dylib" | grep '^_tiny_' | sort > "$work/exports"
    else
        nm -D --defined-only "$out/libtiny.so" | awk '{ print $NF }' | grep '^tiny_' | sort > "$work/exports"
    fi
    grep -Eq '^_?tiny_twice$' "$work/exports"
}
compiled() { grep -F -- "-O$1 " "$CC_LOG" | grep -F -- "/$2 " > /dev/null; }
cold() {
    compiled "$1" fletllvm-lib.c
    compiled "$1" tiny.ll
    compiled "$1" tiny_lib.c
    grep -Fq -- '-DFLETLLVM_NONEMPTY=1' "$CC_LOG"
    test -s "$cache/fletllvm-lib-$2-nonempty.o"
}
# What no function of the header reaches is left out on a Mac, in every profile; elsewhere the linker is not asked.
left_out() {
    if [ "$(uname)" = Darwin ]; then
        grep -Fq -- '-Wl,-dead_strip' "$CC_LOG"
    elif grep -Fq -- '-Wl,-dead_strip' "$CC_LOG"; then
        return 1
    fi
}

build
cold 2 rel
left_out
grep -F -- '/tiny.ll ' "$CC_LOG" | grep -Fq -- ' -mno-outline '
cp "$work/exports" "$work/default.exports"
cp "$out/tiny.h" "$work/default.h"

export FROG_LIB_OPT=z
build
cold z z
if grep -Fq -- '-mno-outline' "$CC_LOG"; then echo "the compact build keeps the outliner" >&2; exit 1; fi
cmp "$work/exports" "$work/default.exports"
cmp "$out/tiny.h" "$work/default.h"
left_out

# Both compact modes make the same objects, the C bridge's among them: nothing is compiled again, the library is linked.
build --dev
if grep -Eq '/(tiny\.ll|tiny_lib\.c|fletllvm-lib\.c) ' "$CC_LOG"; then echo "the compact --dev build compiles again what it has" >&2; exit 1; fi
left_out

# The old release runtime survives switching profiles. The IR must be recompiled with -O2.
unset FROG_LIB_OPT
build
compiled 2 tiny.ll
compiled 2 tiny_lib.c
if grep -Fq '/fletllvm-lib.c ' "$CC_LOG"; then exit 1; fi
left_out

# Unrecognized values are ignored, never passed through as compiler arguments.
export FROG_LIB_OPT=other
build --dev
cold 1 dev
left_out
echo 'Compact C library options, exports and cache OK.'
