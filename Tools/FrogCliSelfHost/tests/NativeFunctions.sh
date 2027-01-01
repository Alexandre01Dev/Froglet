#!/usr/bin/env bash
# NativeFunctions.sh <frog> <work folder>: what a native program may ask of its runtime. std.json and the members that
# were missing answer as the documents say. What the runtime does not have gives a warning when the program is built,
# with its name and its line (Cli/NativeNames.flet), and stops nothing that ran. The compiler's list of the runtime's
# functions is the runtime's own. Prints one line a check.
set -u
[ $# -eq 2 ] || { echo "usage: NativeFunctions.sh <frog> <work folder>" >&2; exit 2; }
frog=$(cd "$(dirname "$1")" && pwd)/$(basename "$1")
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
mkdir -p "$2" && work=$(cd "$2" && pwd)
[ -z "$(ls -A "$work")" ] || { echo "NativeFunctions.sh: $work is not empty" >&2; exit 2; }
export FROG_REPO_ROOT=$root HOME=$work
cp -R "$here"/native_functions/. "$work/"
cd "$work" || exit 1

# (What a build says of cycles is GraphWarnings.py's to test.)
run() { "$frog" run --gc-warning off "$@"; }
all=0 bad=0
pass() { all=$((all + 1)); echo "ok    $1"; }
fail() { all=$((all + 1)); bad=$((bad + 1)); echo "FAIL  $1"; }

for name in json texts workers trace memory collections references; do
    run "$name.flet" > "$name.out" 2>&1
    if diff "$name.txt" "$name.out" > "$name.diff"; then pass "$name.flet prints what it should"
    else fail "$name.flet prints what it should"; head -20 "$name.diff"; fi
done
"$frog" build --native json.flet -o json.bin > build.txt 2>&1 && ./json.bin > json.out 2>&1
if diff json.txt json.out > json.diff; then pass "and built, not only run"; else fail "and built, not only run"; head -5 build.txt json.diff; fi

# What the runtime lacks: a warning when the program is built, which goes on to run until it comes to it. A file that
# expects nothing gives no warning and prints `starts`, then what its first line says.
for file in missing/*.flet; do
    name=$(basename "$file" .flet)
    if grep -q '^// no warning: ' "$file"; then
        run "$file" > "$name.out" 2>&1
        if [ "$(cat "$name.out")" = "$(printf 'starts\n%s' "$(sed -n '1s,^// no warning: ,,p' "$file")")" ]; then pass "$name.flet: no warning, and it runs"
        else fail "$name.flet: no warning, and it runs"; head -8 "$name.out"; fi
        continue
    fi
    expected=$(sed -n '1s,^// expects: ,,p' "$file")
    place=${expected%% *} what=${expected#* }
    run "$file" > "$name.out" 2> "$name.err"
    if [ "$(grep -c '^warning FLETC1502: ' "$name.err")" = 1 ] && grep -q "has no $what: it stops" "$name.err" &&
            grep -q -- "$place\$" "$name.err" && [ "$(head -1 "$name.out")" = starts ]; then
        pass "$name.flet: a warning of $what at $place, and it runs"
    else
        fail "$name.flet: a warning of $what at $place, and it runs"; head -8 "$name.err" "$name.out"
    fi
done
if [ "$(sed -n 2p branch.out)" = "FLET3001 A native program has no std.webgl.lessMotion." ]; then
    pass "a program that comes to it can catch the failure, which names the function"
else fail "a program that comes to it can catch the failure, which names the function"; head -4 branch.out; fi
run unreached.flet > unreached.out 2>&1
if [ "$(cat unreached.out)" = "no page here" ]; then pass "what nothing calls gives no warning"
else fail "what nothing calls gives no warning"; head -8 unreached.out; fi
"$frog" build --lib library.flet -o lib > library.out 2>&1
if [ "$(grep -c "^warning FLETC1502" library.out)" = 1 ] && grep -q "library.flet:12:12" library.out && [ -s lib/library.h ]; then
    pass "frog build --lib warns of what an exported function calls, there only, and makes the library"
else fail "frog build --lib warns of what an exported function calls, there only, and makes the library"; head -12 library.out; fi

# The two lists: FLETLLVM_NATIVE_NAMES and nativemath's in the runtime, runtimeFunctions in the compiler.
runtime=$root/Tools/FletLlvm/runtime/fletllvm-full-rt.c
{ sed -n '/^#define FLETLLVM_NATIVE_NAMES(X)/,/[^\\]$/p' "$runtime" | grep -o '"[^"]*"' | tr -d '"'
  sed -n '/strncmp(name, "nativemath\.", 11)/,/^    }/p' "$runtime" | sed -n 's/.*strcmp(m, "\([^"]*\)").*/nativemath.\1/p'
} | sort -u > runtime.names
sed -n '/^fun runtimeFunctions/,/^}/p' "$root/Tools/FrogCliSelfHost/src/Cli/NativeNames.flet" | tr -d '\\' | awk '
    { while (match($0, /"[^"]*":?/)) {
          word = substr($0, RSTART, RLENGTH); $0 = substr($0, RSTART + RLENGTH)
          if (word ~ /:$/) { module = substr(word, 2, length(word) - 3) } else { print module "." substr(word, 2, length(word) - 2) }
      } }' | sort -u > compiler.names
if [ -s runtime.names ] && diff runtime.names compiler.names > names.diff; then
    pass "the compiler knows the $(wc -l < runtime.names | tr -d ' ') functions the runtime has"
else fail "the compiler knows the functions the runtime has"; head -20 names.diff; fi

echo "$((all - bad)) of $all checks passed"
[ "$bad" -eq 0 ]
