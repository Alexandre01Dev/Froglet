#!/usr/bin/env bash
# Builds runnable jars of the Java examples (README.md), one per engine, each holding the Froglet runtime, the
# generated classes and the example's Main, so that `java -jar <jar>` runs it:
#
#   scalar-embedded.jar   Tools/FrogJava/sample/scalar.flet on FletVm, embedded through FFM (native library inside)
#   scalar-jvm.jar        the same library compiled to JVM class files by Tools/FletJvm
#   classes-embedded.jar  Tools/FrogJava/sample/classes.flet (exported classes) on FletVm
#   classes-jvm.jar       the same classes compiled to JVM class files by Tools/FletJvm
#   greet-embedded.jar    targets/greet.flet on FletVm: its native variants (@target(native), when target native)
#   greet-jvm.jar         targets/greet.flet as class files: its jvm variants
#   program-jvm.jar       program/main.flet, a Froglet program that is the Java program (frog build --target jvm)
#   program-embedded.jar  the same program run by FletVm inside the jar (--target jvm --engine embedded)
#
# Needs a JDK 22+, clang (FletVm's native library, about a minute; FROGLET_EMBED_NATIVE reuses a build) and the
# .NET SDK. Builds and uses the frog of this checkout.
#
#   bash Examples/FrogletJava/build-jars.sh <output folder>
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
repo="$(cd "$here/../.." && pwd)"
out="${1:?usage: build-jars.sh <output folder>}"
mkdir -p "$out"
out="$(cd "$out" && pwd)"
case "$(uname -s)" in MINGW*|MSYS*|CYGWIN*) sep=';'; winpath() { cygpath -w "$1"; } ;; *) sep=':'; winpath() { echo "$1"; } ;; esac

dll="$repo/Tools/FrogCli/bin/Release/net10.0/frog.dll"
echo "== building frog (quick when it is up to date)"
dotnet build "$repo/Tools/FrogCli/FrogCli.csproj" -c Release -m:4 -p:SkipNativeEngineBuild=true -v q --nologo \
    > "$out/frog-build.log" || { tail -30 "$out/frog-build.log"; exit 1; }
frog() { dotnet "$dll" "$@"; }
# The FrogJava scripts call frog by name: the same one.
mkdir -p "$out/work/bin"
printf '#!/usr/bin/env bash\nexec dotnet "%s" "$@"\n' "$dll" > "$out/work/bin/frog"
chmod +x "$out/work/bin/frog"
export PATH="$out/work/bin:$PATH"
frogjava="$repo/Tools/FrogJava"

native="${FROGLET_EMBED_NATIVE:-}"
if [ -z "$native" ]; then
    native="$out/work/native"
    if [ ! -f "$native/files.txt" ] && ! ls "$native"/*fletvm_embed* > /dev/null 2>&1; then
        echo "== building FletVm's native library (clang, about a minute)"
        bash "$frogjava/scripts/build-native.sh" "$native" > "$out/native.log" 2>&1 || { tail -30 "$out/native.log"; exit 1; }
    fi
fi
echo "== building froglet-runtime.jar"
bash "$frogjava/scripts/build-runtime.sh" "$out/work/runtime" "$native" > "$out/runtime.log" 2>&1 || { tail -30 "$out/runtime.log"; exit 1; }
runtime="$out/work/runtime/froglet-runtime.jar"

# jar <name> <source .flet> <package> <class> <engine> <main class> <Main.java>
jar_of() {
    local name="$1" source="$2" package="$3" class="$4" engine="$5" main="$6" java="$7"
    local work="$out/work/$name" classpath
    echo "== $name.jar"
    rm -rf "$work"
    mkdir -p "$work/bin"
    (cd "$(dirname "$source")" && frog build --java "$(basename "$source")" --java-package "$package" --class "$class" \
        --engine "$engine" -o "$work/build") > "$work/build.log" 2>&1 || { cat "$work/build.log"; exit 1; }
    classpath="$(winpath "$runtime")"
    [ "$engine" = jvm ] && classpath="$classpath$sep$(winpath "$work/build/classes")"
    local sources=()
    while IFS= read -r file; do sources+=("$file"); done < <(find "$work/build/src" -name '*.java')
    javac --release 22 -cp "$classpath" -d "$work/bin" "${sources[@]}" "$java"
    # Everything in one jar: the runtime (with its native library), the generated classes and the module's code.
    (cd "$work/bin" && jar --extract --file "$(winpath "$runtime")")
    rm -rf "$work/bin/META-INF"
    if [ "$engine" = jvm ]; then
        cp -r "$work/build/classes/." "$work/bin/"
    else
        cp -r "$work/build/resources/." "$work/bin/"
    fi
    printf 'Enable-Native-Access: ALL-UNNAMED\n' > "$work/manifest.txt"
    rm -f "$out/$name.jar"
    jar --create --file "$(winpath "$out/$name.jar")" --main-class "$main" --manifest "$(winpath "$work/manifest.txt")" \
        -C "$(winpath "$work/bin")" .
}

jar_of scalar-embedded "$frogjava/sample/scalar.flet" com.acme.scalar Scalar embedded scalar.Main "$frogjava/sample/java/scalar/Main.java"
jar_of scalar-jvm "$frogjava/sample/scalar.flet" com.acme.scalar Scalar jvm scalar.Main "$frogjava/sample/java/scalar/Main.java"
jar_of classes-embedded "$frogjava/sample/classes.flet" com.acme.classes Classes embedded classes.Main "$frogjava/sample/java/classes/Main.java"
jar_of classes-jvm "$frogjava/sample/classes.flet" com.acme.classes Classes jvm classes.Main "$frogjava/sample/java/classes/Main.java"
jar_of greet-embedded "$here/targets/greet.flet" com.acme.greet Greet embedded greet.Main "$here/targets/java/greet/Main.java"
jar_of greet-jvm "$here/targets/greet.flet" com.acme.greet Greet jvm greet.Main "$here/targets/java/greet/Main.java"

# A Froglet program as the Java program: no Java written, frog writes the whole jar.
echo "== program-jvm.jar"
(cd "$here/program" && frog build --target jvm main.flet -o "$(winpath "$out/program-jvm.jar")") > "$out/program-jvm.log" 2>&1 \
    || { cat "$out/program-jvm.log"; exit 1; }
echo "== program-embedded.jar"
(cd "$here/program" && frog build --target jvm --engine embedded --embed-native "$(winpath "$native")" main.flet \
    -o "$(winpath "$out/program-embedded.jar")") > "$out/program-embedded.log" 2>&1 || { cat "$out/program-embedded.log"; exit 1; }

echo "== done: run one with java -jar $(winpath "$out")$( [ "$sep" = ';' ] && echo '\' || echo /)scalar-jvm.jar"
ls -1 "$out"/*.jar
