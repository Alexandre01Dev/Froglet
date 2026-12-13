#!/usr/bin/env bash
# A Froglet program as the Java program, on both engines (Docs/froglet/java.md, "A program on the JVM"):
# frog build --target jvm writes a jar of FletJvm class files, --engine embedded a jar holding FletVm; each must print
# what frog run prints, and a failure must print the program's output, then `error CODE: message`, and exit with 2.
#
#   scripts/test-program.sh <work folder> [--embed-native <dir>]
#
# Needs frog on the PATH, a JDK 22+ and, without --embed-native, clang (FletVm's embedding library, once).
set -euo pipefail
work="${1:?usage: test-program.sh <work folder> [--embed-native <dir>]}"
shift
mkdir -p "$work"
cd "$work"
case "$(uname -s)" in MINGW*|MSYS*|CYGWIN*) path() { cygpath -w "$1"; } ;; *) path() { echo "$1"; } ;; esac

cat > hello.flet <<'FLET'
fun fib(n: Int): Int {
    if (n < 2) { return n; }
    return fib(n - 1) + fib(n - 2);
}
var engine = when target {
    jvm => "class files"
    _ => "FletVm"
};
print("Hello from ${engine}");
print("fib(25) = ${fib(25)}");
FLET
cat > boom.flet <<'FLET'
print("before");
List<Int> xs = [1, 2];
print("${xs[5]}");
FLET

failures=0
expect() { # name, expected text, actual text
    if [ "$2" = "$3" ]; then
        echo "ok   $1"
    else
        echo "FAIL $1"; echo "  expected: $(printf '%s' "$2" | tr '\n' '|')"; echo "  actual:   $(printf '%s' "$3" | tr '\n' '|')"
        failures=$((failures + 1))
    fi
}

frog build --target jvm hello.flet -o "$(path "$work/hello-jvm.jar")" > build.log 2>&1 || { cat build.log; exit 1; }
frog build --target jvm --engine embedded "$@" hello.flet -o "$(path "$work/hello-embedded.jar")" > build.log 2>&1 || { cat build.log; exit 1; }
frog build --target jvm --engine embedded "$@" boom.flet -o "$(path "$work/boom-embedded.jar")" > build.log 2>&1 || { cat build.log; exit 1; }

expect "jvm engine" "$(printf 'Hello from class files\nfib(25) = 75025')" "$(java -jar "$(path "$work/hello-jvm.jar")" | tr -d '\r')"
expect "embedded engine" "$(printf 'Hello from FletVm\nfib(25) = 75025')" "$(java -jar "$(path "$work/hello-embedded.jar")" | tr -d '\r')"
expect "embedded = frog run" "$(frog run hello.flet | tr -d '\r')" "$(java -jar "$(path "$work/hello-embedded.jar")" | tr -d '\r')"
set +e
said="$(java -jar "$(path "$work/boom-embedded.jar")" 2>&1 | tr -d '\r')"
set -e
status=$(java -jar "$(path "$work/boom-embedded.jar")" > /dev/null 2>&1; echo $?)
expect "embedded failure" "$(printf 'before\nerror FLET2501: List index must be an Int within bounds.')" "$said"
expect "embedded failure status" "2" "$status"
expect "frog run --target jvm --engine embedded" "$(printf 'Hello from FletVm\nfib(25) = 75025')" \
    "$(frog run --target jvm --engine embedded "$@" hello.flet | tr -d '\r')"

if [ "$failures" -ne 0 ]; then
    echo "test-program: $failures failed"
    exit 1
fi
echo "test-program: all passed"
