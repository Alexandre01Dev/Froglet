#!/usr/bin/env bash
# Runs this example the three ways README.md shows: frog run (the native target), then the same library from Java
# on the jvm engine (FletJvm class files) and on the embedded engine (FletVm through FFM). Needs frog, a JDK 22+ and,
# for the embedded engine, clang (Tools/FrogJava/scripts/build-native.sh; FROGLET_EMBED_NATIVE reuses a build).
#
#   bash run.sh [work folder]
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
frogjava="$here/../../../Tools/FrogJava"
work="${1:-$(mktemp -d)}"
mkdir -p "$work"
case "$(uname -s)" in MINGW*|MSYS*|CYGWIN*) sep=';'; winpath() { cygpath -w "$1"; } ;; *) sep=':'; winpath() { echo "$1"; } ;; esac
cd "$here"

echo "== frog run main.flet (native target)"
frog run main.flet

native="${FROGLET_EMBED_NATIVE:-}"
if [ -z "$native" ]; then
    native="$work/native"
    bash "$frogjava/scripts/build-native.sh" "$native" > "$work/native.log" 2>&1 || { tail -30 "$work/native.log"; exit 1; }
fi
bash "$frogjava/scripts/build-runtime.sh" "$work/runtime" "$native" > "$work/runtime.log" 2>&1
runtime="$(winpath "$work/runtime/froglet-runtime.jar")"

for engine in jvm embedded; do
    echo "== Java, engine $engine"
    out="$work/$engine"
    rm -rf "$out"
    frog build --java greet.flet --java-package com.acme.greet --class Greet --engine "$engine" -o "$out" > "$work/$engine.log"
    classes="$runtime"
    [ "$engine" = jvm ] && classes="$classes$sep$(winpath "$out/classes")"
    javac --release 22 -cp "$classes" -d "$out/bin" $(find "$out/src" -name '*.java') java/greet/Main.java
    if [ "$engine" = jvm ]; then
        java -Xverify:all -cp "$(winpath "$out/bin")$sep$classes" greet.Main
    else
        cp -r "$out/resources/." "$out/bin/"
        java --enable-native-access=ALL-UNNAMED -cp "$(winpath "$out/bin")$sep$classes" greet.Main
    fi
done
