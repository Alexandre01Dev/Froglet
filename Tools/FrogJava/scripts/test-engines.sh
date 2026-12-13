#!/usr/bin/env bash
# Parity of the two engines of Docs/froglet/java.md: builds sample/scalar.flet's Java classes once for the embedded
# engine (FletVm through FFM) and once for the jvm engine (Tools/FletJvm's class file), compiles the same
# sample/java/scalar/Main.java against each, runs both (the jvm one under -Xverify:all) and checks that each prints
# sample/expected-scalar.txt. Needs frog (FROG_REPO picks the checkout), clang, and a JDK 22+.
#
#   scripts/test-engines.sh [work folder]     FROGLET_EMBED_NATIVE reuses a built fletvm_embed folder
set -euo pipefail
here="$(cd "$(dirname "$0")/.." && pwd)"
work="${1:-$(mktemp -d)}"
mkdir -p "$work"
case "$(uname -s)" in MINGW*|MSYS*|CYGWIN*) sep=';'; winpath() { cygpath -w "$1"; } ;; *) sep=':'; winpath() { echo "$1"; } ;; esac

native="${FROGLET_EMBED_NATIVE:-}"
if [ -z "$native" ]; then
    native="$work/native"
    bash "$here/scripts/build-native.sh" "$native" > "$work/native.log" 2>&1 || { tail -30 "$work/native.log"; exit 1; }
fi
bash "$here/scripts/build-runtime.sh" "$work/runtime" "$native" > "$work/runtime.log" 2>&1 || { tail -30 "$work/runtime.log"; exit 1; }
runtime="$work/runtime/froglet-runtime.jar"

tr -d '\r' < "$here/sample/expected-scalar.txt" > "$work/expected.lf"
status=0
for engine in embedded jvm; do
    out="$work/$engine"
    rm -rf "$out"
    frog build --java "$here/sample/scalar.flet" --java-package com.acme.scalar --class Scalar --engine "$engine" -o "$out" \
        > "$work/$engine.log" 2>&1 || { cat "$work/$engine.log"; exit 1; }
    sources=()
    while IFS= read -r file; do sources+=("$file"); done < <(find "$out/src" -name '*.java')
    mkdir -p "$out/bin"
    # The jvm engine's wrapper calls <Class>$Impl, which FletJvm wrote under classes/.
    compile="$(winpath "$runtime")"
    [ "$engine" = jvm ] && compile="$compile$sep$(winpath "$out/classes")"
    javac --release 22 -Xlint:all,-restricted -Werror -cp "$compile" -d "$out/bin" \
        "${sources[@]}" "$here/sample/java/scalar/Main.java"
    classpath="$(winpath "$out/bin")$sep$(winpath "$runtime")"
    flags=()
    if [ "$engine" = embedded ]; then
        cp -r "$out/resources/." "$out/bin/"
        flags=(--enable-native-access=ALL-UNNAMED "-Dfroglet.cache=$(winpath "$work/cache")")
    else
        classpath="$classpath$sep$(winpath "$out/classes")"
        flags=(-Xverify:all)
    fi
    java "${flags[@]}" -cp "$classpath" scalar.Main > "$out/output.txt" 2> "$out/stderr.txt" \
        || { cat "$out/output.txt" "$out/stderr.txt"; exit 1; }
    tr -d '\r' < "$out/output.txt" > "$out/output.lf"
    if [ "${FROGLET_TEST_ACCEPT:-}" = 1 ] && [ "$engine" = embedded ]; then
        cp "$out/output.lf" "$here/sample/expected-scalar.txt"
        cp "$out/output.lf" "$work/expected.lf"
    fi
    if diff -u "$work/expected.lf" "$out/output.lf"; then
        echo "frogjava: engine $engine prints the $(wc -l < "$out/output.lf") expected lines"
    else
        echo "frogjava: engine $engine differs from sample/expected-scalar.txt (stderr: $out/stderr.txt)" >&2
        status=1
    fi
done
exit $status
