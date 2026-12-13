#!/usr/bin/env bash
# Parity of the two engines of Docs/froglet/java.md: builds each sample's Java classes once for the embedded engine
# (FletVm through FFM) and once for the jvm engine (Tools/FletJvm's class files), compiles the same Java program
# against each, runs both (the jvm one under -Xverify:all) and checks that each prints the sample's expected output:
#
#   sample/scalar.flet   sample/java/scalar/Main.java    sample/expected-scalar.txt   functions of Int, Float, Bool, String
#   sample/classes.flet  sample/java/classes/Main.java   sample/expected-classes.txt  exported classes
#
# Needs frog (FROG_REPO picks the checkout), clang, and a JDK 22+.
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

status=0
# sample <name> <package> <class>: sample/<name>.flet, sample/java/<name>/Main.java, sample/expected-<name>.txt.
sample() {
    local name="$1" package="$2" class="$3"
    local expected="$here/sample/expected-$name.txt"
    [ -f "$expected" ] || [ "${FROGLET_TEST_ACCEPT:-}" != 1 ] || : > "$expected"
    tr -d '\r' < "$expected" > "$work/expected-$name.lf"
    for engine in embedded jvm; do
        local out="$work/$name-$engine"
        rm -rf "$out"
        frog build --java "$here/sample/$name.flet" --java-package "$package" --class "$class" --engine "$engine" -o "$out" \
            > "$out.log" 2>&1 || { cat "$out.log"; exit 1; }
        local sources=()
        while IFS= read -r file; do sources+=("$file"); done < <(find "$out/src" -name '*.java')
        mkdir -p "$out/bin"
        # The jvm engine's wrappers call <Class>$Impl and <Class>$Impl$<Name>, which FletJvm wrote under classes/.
        local compile
        compile="$(winpath "$runtime")"
        [ "$engine" = jvm ] && compile="$compile$sep$(winpath "$out/classes")"
        javac --release 22 -Xlint:all,-restricted -Werror -cp "$compile" -d "$out/bin" \
            "${sources[@]}" "$here/sample/java/$name/Main.java"
        local classpath flags=()
        classpath="$(winpath "$out/bin")$sep$(winpath "$runtime")"
        if [ "$engine" = embedded ]; then
            cp -r "$out/resources/." "$out/bin/"
            flags=(--enable-native-access=ALL-UNNAMED "-Dfroglet.cache=$(winpath "$work/cache")")
        else
            classpath="$classpath$sep$(winpath "$out/classes")"
            flags=(-Xverify:all)
        fi
        java "${flags[@]}" -cp "$classpath" "$name.Main" > "$out/output.txt" 2> "$out/stderr.txt" \
            || { cat "$out/output.txt" "$out/stderr.txt"; exit 1; }
        tr -d '\r' < "$out/output.txt" > "$out/output.lf"
        if [ "${FROGLET_TEST_ACCEPT:-}" = 1 ] && [ "$engine" = embedded ]; then
            cp "$out/output.lf" "$expected"
            cp "$out/output.lf" "$work/expected-$name.lf"
        fi
        if diff -u "$work/expected-$name.lf" "$out/output.lf"; then
            echo "frogjava: $name on engine $engine prints the $(wc -l < "$out/output.lf") expected lines"
        else
            echo "frogjava: $name on engine $engine differs from sample/expected-$name.txt (stderr: $out/stderr.txt)" >&2
            status=1
        fi
    done
}

sample scalar com.acme.scalar Scalar
sample classes com.acme.classes Classes
exit $status
