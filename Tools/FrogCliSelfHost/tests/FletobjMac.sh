#!/usr/bin/env bash
# On a Mac with Apple's processor, frog writes and links programs and libraries without clang (Tools/FletLlvm/runtime/fletobj.c,
# wantsClang in Cli/Allocator.flet, macLinks in Cli/NativeToolchain.flet). On small programs:
#   linked      fletobj writes every unit, links the program and signs it: codesign accepts it, and it prints what clang's prints
#   dev         --dev too
#   copied      the program copied elsewhere, the cache and the objects gone, still runs
#   workers     a program with threads, whose runtime has data of its own for each
#   native      a program that calls a C file of the project
#   refused     a fletobj that refuses every unit: clang compiles them, --verbose says why, the program is right
#   told        the same without --verbose: one line says what it does not know, and --quiet hides it
#   unlinked    a fletobj that does not link: Apple's linker does, --verbose says why, the program is right
#   release     --release: clang alone; --clang: clang alone; the same output
#   library     a shared library: what it exports, its name, its signature; loaded and called
#   older       the library says it runs from macOS 11 on
#
#   bash Tools/FrogCliSelfHost/tests/FletobjMac.sh <native frog> [work folder]
#
# Last line: "FletobjMac.sh: N of N cases". Elsewhere: nothing to test, "0 of 0". Under a minute.
set -u
usage="usage: FletobjMac.sh <native frog> [work folder]"
frog=${1:?$usage}
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
if [ "$(uname -s)-$(uname -m)" != Darwin-arm64 ]; then
    echo "FletobjMac.sh: 0 of 0 cases"
    exit 0
fi
work=${2:-$(mktemp -d /tmp/fletobjmac.XXXXXX)}
mkdir -p "$work/src" "$work/out" "$work/home"
work=$(cd "$work" && pwd)
export FROG_REPO_ROOT="$root" HOME="$work/home"
unset FROG_DEV_OPT MACOSX_DEPLOYMENT_TARGET LIBRARY_PATH
cd "$work/src" || exit 1
passed=0
total=0
case_() {
    # case_ <name> <command...>: the case holds when the command says 0
    name=$1
    shift
    total=$((total + 1))
    if "$@" > "$work/out/said" 2>&1; then passed=$((passed + 1)); echo "ok   $name"; else echo "FAIL $name"; head -5 "$work/out/said"; fi
}

cat > words.flet <<'FLET'
record Word { text: String, length: Int }
fun words(parts: List<String>): List<Word> {
    List<Word> found = [];
    for (part in parts) { found.add(Word(text: part, length: part.length)); }
    return found;
}
Int letters = 0;
for (word in words(["one", "two", "three", "four"])) { letters += word.length; }
try { print(1 / (letters - 15)); } catch (e: Error) { print(e.code); }
print("letters ${letters}", 0.1 + 0.2);
FLET
cat > threads.flet <<'FLET'
fun square(n: Int): Int { return n * n; }
fun main() {
    Int sum = 0;
    for (n in 1..5) {
        var worker = Worker.spawn(square, n);
        sum += worker.joinBlocking();
    }
    print(sum);
}
main();
FLET
mkdir -p calls
printf 'long long half(long long n);\n' > calls/halves.h
printf '#include "halves.h"\nlong long half(long long n) { return n / 2; }\n' > calls/halves.c
printf 'using interop.c;\nimport halves.{half};\nprint(half(42));\n' > calls/main.flet
printf 'export fun twice(n: Int): Int { return n * 2; }\nexport fun named(text: String): String { return "<${text}>"; }\n' > sums.flet

build() { "$frog" build --verbose -o "$work/out/$1" "${@:2}" > "$work/out/$1.log" 2>&1 < /dev/null; }
says() { grep -q "$2" "$work/out/$1.log" || { cat "$work/out/$1.log"; return 1; }; }
signed() { codesign -v --strict "$1"; }
prints() { [ "$("$work/out/$1" 2>&1)" = "$2" ] || { "$work/out/$1"; return 1; }; }
by_clang=$(build clang --clang words.flet && "$work/out/clang")

linked() { build words words.flet && says words 'fletobj wrote 1 of 1' && says words 'linked by fletobj' && signed "$work/out/words" && prints words "$by_clang"; }
dev() { build dev --dev words.flet && says dev 'linked by fletobj' && prints dev "$by_clang"; }
copied() {
    cp "$work/out/words" "$work/out/moved" && mv "$HOME/.frog/cache/selfhost-rt" "$work/out/away" && prints moved "$by_clang"
    said=$?
    mv "$work/out/away" "$HOME/.frog/cache/selfhost-rt"
    return $said
}
workers() { build threads threads.flet && says threads 'linked by fletobj' && signed "$work/out/threads" && prints threads 30; }
native() { (cd calls && "$frog" build --verbose main.flet -o "$work/out/calls" > "$work/out/calls.log" 2>&1) && says calls 'fletobj wrote 1 of 1' && signed "$work/out/calls" && prints calls 21; }
# Another fletobj in the cache under the name of the one there: it does what the script $2 says, and hands the rest over.
with() {
    writer=$(ls "$HOME"/.frog/cache/selfhost-rt/fletobj-*[0-9a-f] | head -1)
    mv "$writer" "$writer.real"
    printf '#!/bin/sh\n%s\nexec "%s.real" "$@"\n' "$1" "$writer" > "$writer"
    chmod +x "$writer"
    "${@:2}"
    said=$?
    mv "$writer.real" "$writer"
    return $said
}
refuses='list=; report=; for a in "$@"; do case $before in -list) list=$a ;; -report) report=$a ;; esac; before=$a; done
if [ -n "$list" ]; then while read -r line; do echo "refused not today"; done < "$list" > "$report"; exit 0; fi'
unlinks='case " $* " in *" -link "*) echo "unlinked not today" > /dev/null; for a in "$@"; do [ "$before" = -report ] && echo "unlinked not today" > "$a"; before=$a; done; exit 1 ;; esac'
refused() { echo '// other' >> words.flet; with "$refuses" build refused words.flet && says refused 'not today' && prints refused "$by_clang"; }
plainly() { "$frog" build -o "$work/out/$1" "${@:2}" > "$work/out/$1.log" 2>&1 < /dev/null; }
told() {
    # (What is kept goes by what it holds, and a comment changes nothing of it: each has a line of its own to compile.)
    { cat words.flet; echo 'print("told");'; } > told.flet; { cat words.flet; echo 'print("hushed");'; } > hushed.flet
    with "$refuses" plainly told told.flet || return 1
    [ "$(grep -c 'built with clang, which is slower: not today is not known to the fast compiler yet' "$work/out/told.log")" = 1 ] || { cat "$work/out/told.log"; return 1; }
    with "$refuses" plainly hushed --quiet hushed.flet && ! grep clang "$work/out/hushed.log" && prints hushed "$by_clang"$'\n'hushed
}
unlinked() { echo '// another' >> words.flet; with "$unlinks" build unlinked words.flet && says unlinked 'Apple' && prints unlinked "$by_clang"; }
release() {
    build release --release words.flet && prints release "$by_clang" && ! grep 'fletobj wrote\|by fletobj' "$work/out/release.log" &&
        ! grep 'fletobj wrote\|by fletobj' "$work/out/clang.log"
}
library() {
    "$frog" build --lib --shared sums.flet -o "$work/out/lib" > "$work/out/lib.log" 2>&1 || { cat "$work/out/lib.log"; return 1; }
    made="$work/out/lib/libsums.dylib"
    signed "$made" && otool -D "$made" | grep -q '@rpath/libsums.dylib' || return 1
    shown=$(nm -gU "$made" | awk '{ print $3 }')
    echo "$shown"
    echo "$shown" | grep -q '^_sums_twice$' && [ "$(echo "$shown" | grep -vc '^_sums_\|^_froglet_')" = 0 ] || return 1
    printf '#include "sums.h"\n#include <stdio.h>\nint main(void) { int64_t r = 0; sums_runtime *own = 0; sums_runtime_shared(&own); sums_twice(own, 21, &r); printf("%%lld\\n", (long long)r); return 0; }\n' > "$work/out/host.c"
    clang -I "$work/out/lib" "$work/out/host.c" "$made" -Wl,-rpath,"$work/out/lib" -o "$work/out/host" && [ "$("$work/out/host")" = 42 ]
}
older() { otool -l "$work/out/lib/libsums.dylib" | grep -A4 LC_BUILD_VERSION | grep -q 'minos 11.0'; }

for name in linked dev copied workers native refused told unlinked release library older; do case_ "$name" "$name"; done
echo "FletobjMac.sh: $passed of $total cases"
[ "$passed" = "$total" ]
