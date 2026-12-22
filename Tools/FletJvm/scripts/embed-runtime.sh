#!/usr/bin/env bash
# Compiles the Java runtime of the jvm target (Tools/FletJvm/runtime/dev/froglet, Java 8) and writes its classes in
# Tools/FletJvm/Jvm/RuntimeClasses.flet, which frog is built with: making a jar then needs no JDK. Run it after a change of
# the runtime's sources; `--check` only says whether the file was made from the sources as they are.
#
#   bash Tools/FletJvm/scripts/embed-runtime.sh [--check]
#
# JAVA_HOME names the JDK (11 to 26, whose javac still writes Java 8 classes); default: javac on PATH, then Homebrew's.
set -euo pipefail
here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
root=$(cd "$here/.." && pwd)
out="$root/Jvm/RuntimeClasses.flet"
sources=("$root"/runtime/dev/froglet/FrogletException.java "$root"/runtime/dev/froglet/rt/*.java)
if command -v sha256sum > /dev/null 2>&1; then sum="sha256sum"; else sum="shasum -a 256"; fi
stamp=$(cd "$root/runtime" && for file in "${sources[@]#"$root/runtime/"}"; do printf '%s ' "$file"; $sum < "$file"; done | $sum | cut -c1-64)
if [ "${1:-}" = "--check" ]; then
    grep -q "\"$stamp\"" "$out" && echo "the embedded runtime is the sources'" && exit 0
    echo "Tools/FletJvm/Jvm/RuntimeClasses.flet was not made from Tools/FletJvm/runtime as it is: run embed-runtime.sh" >&2
    exit 1
fi
jdk=${JAVA_HOME:-}
if [ -z "$jdk" ]; then
    for found in /opt/homebrew/opt/openjdk@25 /opt/homebrew/opt/openjdk@21 /opt/homebrew/opt/openjdk@17; do
        if [ -x "$found/bin/javac" ]; then jdk=$found; break; fi
    done
fi
bin=${jdk:+$jdk/bin/}
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
"${bin}javac" --release 8 -Xlint:all,-options,-serial -Werror -g:source,lines -d "$work" "${sources[@]}"
"${bin}java" "$here/EmbedRuntime.java" "$work" "$stamp" "$out"
