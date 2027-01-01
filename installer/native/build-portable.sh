#!/usr/bin/env bash
# Run from the Froglet source root on macOS, with a matching assembled
# self-hosted CLI source tree and a verified native compiler. No upload.
set -euo pipefail
: "${FROG:?Set FROG to the verified Froglet compiler}"
: "${CLI_SRC:?Set CLI_SRC to the assembled self-hosted src directory}"
: "${OUT:?Set OUT to a new absolute directory}"
: "${ZIG:?Set ZIG to the Zig 0.15.2 binary}"
[[ "$OUT" = /* && ! -e "$OUT" ]] || { echo 'OUT must be a new absolute directory' >&2; exit 1; }
[[ "$(uname -s)" = Darwin && "$("$ZIG" version)" = 0.15.2 ]]
test -f "$CLI_SRC/main.flet"
"$FROG" --version | grep -F 'native Froglet, zero .NET'
mkdir -p "$OUT"/{bin,ir,home,tmp}
export OUT FROG_REPO_ROOT="$PWD" FROG_NO_CACHE=1 FROG_JOBS="${FROG_JOBS:-3}"
export HOME="$OUT/home" USERPROFILE="$OUT/home" FROG_HOME="$OUT/home/.frog" TMPDIR="$OUT/tmp/"
export ZIG_GLOBAL_CACHE_DIR="$OUT/zig-cache" ZIG_LOCAL_CACHE_DIR="$OUT/zig-local"
cat >"$OUT/bin/clang" <<'WRAPPER'
#!/bin/bash
set -eu
for f in "$@"; do case "$f" in */unit_*.ll|unit_*.ll) cp "$f" "$OUT/ir/${f##*/}";; esac; done
exec /usr/bin/clang -target x86_64-apple-macos12 -Wno-override-module "$@"
WRAPPER
chmod +x "$OUT/bin/clang"
export CC="$OUT/bin/clang" PATH="$OUT/bin:$PATH"
"$FROG" build --native --verbose --entry main -o "$OUT/frog-x64" "$CLI_SRC/main.flet"
codesign --force -s - "$OUT/frog-x64"
codesign --verify --strict "$OUT/frog-x64"
"$OUT/frog-x64" --version
test -s "$OUT/ir/unit_init.ll" && test -s "$OUT/ir/unit_top.ll" || exit 1
count=$(find "$OUT/ir" -name 'unit_*.ll' | wc -l)
flags=(-std=c11 -O2 -DFROGLET_STANDALONE=1 -DFROGLET_SHORT_CELLS=1 -DFROGLET_RT_WORKERS=1 -D_GNU_SOURCE -ffunction-sections -fdata-sections -IFroglet/Native)
for target in x86_64-windows-gnu aarch64-linux-gnu.2.28; do
    case "$target" in
      x86_64-windows-gnu) export triple=x86_64-w64-mingw32; name=frog.exe; extra=(-Wl,--stack,67108864 -lws2_32 -ladvapi32 -lshell32) ;;
      aarch64-linux-gnu.2.28) export triple=aarch64-linux-gnu; name=frog; extra=(-lm -ldl -lpthread) ;;
    esac
    export objdir="$OUT/$target"
    mkdir "$objdir"
    for rt in full froglet; do
        "$ZIG" cc -target "$target" "${flags[@]}" -fno-jump-tables -c "Tools/FletLlvm/runtime/fletllvm-$rt-rt.c" -o "$objdir/$rt.o"
    done
    find "$OUT/ir" -name 'unit_*.ll' -print0 | xargs -0 -P "$FROG_JOBS" -n 8 sh -ec '
        for src do
            f=${src##*/}
            /usr/bin/clang -target "$triple" -Wno-override-module -O1 -c "$src" -o "$objdir/${f%.ll}.o"
        done' worker
    test "$(find "$objdir" -name 'unit_*.o' | wc -l)" -eq "$count"
    "$ZIG" cc -target "$target" "$objdir"/*.o -Wl,--gc-sections -s "${extra[@]}" -o "$objdir/$name"
    file "$objdir/$name"
done
