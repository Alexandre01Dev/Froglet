#!/usr/bin/env bash
# End-to-end check of Froglet's Java integration with the embedded engine (Docs/froglet/java.md): builds FletVm's
# embedding library (unless FROGLET_EMBED_NATIVE names one already built), the runtime jar, the sample library's
# Java classes (frog build --java), compiles sample/java/demo/Main.java against them, runs it on the JVM and compares
# its output with sample/expected.txt. Needs frog (FROG_REPO picks the checkout), clang, and a JDK 22+.
#
#   scripts/test.sh [work folder]        FROGLET_TEST_ACCEPT=1 rewrites expected.txt from this run
set -euo pipefail
here="$(cd "$(dirname "$0")/.." && pwd)"
repo="$(cd "$here/../.." && pwd)"
work="${1:-$(mktemp -d)}"
mkdir -p "$work"
case "$(uname -s)" in MINGW*|MSYS*|CYGWIN*) sep=';'; winpath() { cygpath -w "$1"; } ;; *) sep=':'; winpath() { echo "$1"; } ;; esac

native="${FROGLET_EMBED_NATIVE:-}"
if [ -z "$native" ]; then
    native="$work/native"
    bash "$here/scripts/build-native.sh" "$native" > "$work/native.log" 2>&1 || { tail -30 "$work/native.log"; exit 1; }
fi
bash "$here/scripts/build-runtime.sh" "$work/runtime" "$native" > "$work/runtime.log" 2>&1 || { tail -30 "$work/runtime.log"; exit 1; }

for version in v1 v2; do
    source="$here/sample/scoring.flet"
    [ "$version" = v2 ] && source="$here/sample/scoring-v2.flet"
    frog build --java "$source" --java-package com.acme.scoring --class Scoring -o "$work/$version" > "$work/$version.log" 2>&1 \
        || { cat "$work/$version.log"; exit 1; }
done
# The public surface must not change between the two versions but for what v2 dropped.
sources=()
while IFS= read -r file; do sources+=("$file"); done < <(find "$work/v1/src" -name '*.java')
rm -rf "$work/classes"
mkdir -p "$work/classes"
javac --release 22 -Xlint:all,-restricted -Werror -cp "$work/runtime/froglet-runtime.jar" -d "$work/classes" \
    "${sources[@]}" "$here/sample/java/demo/Main.java"
cp -r "$work/v1/resources/." "$work/classes/"

rm -rf "$work/watch"
mkdir -p "$work/watch"
java --enable-native-access=ALL-UNNAMED -Dfroglet.cache="$(winpath "$work/cache")" \
    -cp "$(winpath "$work/classes")$sep$(winpath "$work/runtime/froglet-runtime.jar")" demo.Main \
    "$work/v2/resources/com/acme/scoring/Scoring.fletbc" "$work/watch" > "$work/output.txt" 2> "$work/stderr.txt" \
    || { cat "$work/output.txt" "$work/stderr.txt"; exit 1; }
tr -d '\r' < "$work/output.txt" > "$work/output.lf"
if [ "${FROGLET_TEST_ACCEPT:-}" = 1 ]; then
    cp "$work/output.lf" "$here/sample/expected.txt"
fi
tr -d '\r' < "$here/sample/expected.txt" > "$work/expected.lf"
if diff -u "$work/expected.lf" "$work/output.lf"; then
    echo "frogjava: the sample's $(wc -l < "$work/output.lf") lines are as expected (work folder $work)"
else
    echo "frogjava: the output differs from sample/expected.txt (stderr: $work/stderr.txt)" >&2
    exit 1
fi
