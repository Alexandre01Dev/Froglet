#!/usr/bin/env bash
# Compiles each kernel to JVM class files with FletJvm, runs them on java with the bytecode verifier on every class
# (-Xverify:all), and compares what they print, byte for byte, and how they end (status, failure code) with the
# virtual machine's run of the same source. Then checks that each kernel of kernels/refused is refused with a
# FLETJVM code and no class written.
#
#   bash Tools/FletJvm/scripts/run-kernels.sh [work folder]
#
# FROG: the command that runs frog (default: the repository's Release build of Tools/FrogCli when there is one, else
# frog); it needs `frog build --bytecode`. JAVA, JAVAC: the JDK's tools (default: java, javac; JDK 17 or later).
# FLETJVM_ITERATIONS: the iteration count of the benchmark suite's kernels (default 2000).
set -uo pipefail
here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
project="$(cd "$here/.." && pwd)"
repo="$(cd "$project/../.." && pwd)"
work="${1:-$(mktemp -d)}"
mkdir -p "$work"
work="$(cd "$work" && pwd)"
built="$repo/Tools/FrogCli/bin/Release/net10.0/frog.dll"
if [[ -z "${FROG:-}" && -f "$built" ]]; then
    FROG="dotnet $built"
fi
read -r -a frog <<< "${FROG:-frog}"
java="${JAVA:-java}"
javac="${JAVAC:-javac}"
iterations="${FLETJVM_ITERATIONS:-2000}"
class='FrogletModule$Impl'

# java on Windows wants Windows paths and ';' between them.
if command -v cygpath > /dev/null; then
    native() { cygpath -w "$1"; }
    sep=';'
else
    native() { printf '%s' "$1"; }
    sep=':'
fi

rm -rf "$work/rt" "$work/out" "$work/src"
mkdir -p "$work/rt" "$work/out" "$work/src/refused"
if ! "$javac" -d "$work/rt" "$project/runtime/dev/froglet/FrogletException.java" "$project/runtime/FletJvmMain.java" \
    > "$work/javac.log" 2>&1; then
    echo "javac failed: $(head -n 5 "$work/javac.log")"
    exit 2
fi

cp "$project"/kernels/*.flet "$work/src/"
cp "$project"/kernels/refused/*.flet "$work/src/refused/"
# The scalar kernels of the benchmark suite, in the form its bench runs them (Tools/FletVm/bench/prepare.sh).
for name in calls control float; do
    { echo "Int iterationCount = $iterations;"; cat "$repo/Tools/FrogletBenchmarks/Suite/Kernels/$name.flet"; echo;
      echo 'print(checksum);'; } > "$work/src/suite-$name.flet"
done

fletjvm() {
    # $1: the .fletbc, $2: the output folder, $3: the log.
    (cd "$project" && FLETJVM_FILE="$1" FLETJVM_OUT="$2" "${frog[@]}" run main.flet > "$3" 2>&1)
}

pass=0
fail=0
for source in "$work"/src/*.flet; do
    name="$(basename "$source" .flet)"
    (cd "$work/src" && "${frog[@]}" run "$name.flet" > "$work/$name.expected" 2> "$work/$name.expected.err")
    expectedStatus=$?
    if ! (cd "$work/src" && "${frog[@]}" build --bytecode "$name.flet" -o "$work/$name.fletbc" \
        > "$work/$name.build.log" 2>&1); then
        echo "FAIL $name: frog build --bytecode: $(grep -m1 'error' "$work/$name.build.log")"
        fail=$((fail + 1))
        continue
    fi
    if ! fletjvm "$work/$name.fletbc" "$work/out/$name" "$work/$name.fletjvm.log" ||
        [[ ! -f "$work/out/$name/$class.class" ]]; then
        echo "FAIL $name: FletJvm refused it: $(grep -m1 'error' "$work/$name.fletjvm.log")"
        fail=$((fail + 1))
        continue
    fi
    "$java" -Xverify:all -cp "$(native "$work/rt")$sep$(native "$work/out/$name")" FletJvmMain "$class" \
        > "$work/$name.actual" 2> "$work/$name.actual.err"
    actualStatus=$?
    # The virtual machine reports a failure as "error CODE: message", and so does FletJvmMain.
    expectedCode="$(grep -o 'FLET[0-9]*' "$work/$name.expected.err" | head -n 1)"
    actualCode="$(grep -o 'FLET[0-9]*' "$work/$name.actual.err" | head -n 1)"
    if grep -q 'VerifyError\|ClassFormatError' "$work/$name.actual.err"; then
        echo "FAIL $name: the JVM rejected the class: $(grep -m1 'Error' "$work/$name.actual.err")"
        fail=$((fail + 1))
    elif cmp -s "$work/$name.expected" "$work/$name.actual" &&
        [[ $expectedStatus -eq $actualStatus && "$expectedCode" == "$actualCode" ]]; then
        echo "ok   $name${actualCode:+ ($actualCode)}"
        pass=$((pass + 1))
    else
        echo "FAIL $name: output or failure differs from the VM (status $expectedStatus/$actualStatus, code ${expectedCode:-none}/${actualCode:-none})"
        diff "$work/$name.expected" "$work/$name.actual" | head -n 10
        head -n 3 "$work/$name.actual.err"
        fail=$((fail + 1))
    fi
done

refusedPass=0
for source in "$work"/src/refused/*.flet; do
    name="$(basename "$source" .flet)"
    (cd "$work/src/refused" && "${frog[@]}" build --bytecode "$name.flet" -o "$work/refused-$name.fletbc" \
        > "$work/refused-$name.build.log" 2>&1)
    fletjvm "$work/refused-$name.fletbc" "$work/out/refused-$name" "$work/refused-$name.fletjvm.log"
    status=$?
    diagnostic="$(grep -m1 -o 'FLETJVM1[0-9]*: .*' "$work/refused-$name.fletjvm.log")"
    if [[ $status -ne 0 && -n "$diagnostic" && ! -e "$work/out/refused-$name/$class.class" ]]; then
        echo "ok   refused/$name: $diagnostic"
        refusedPass=$((refusedPass + 1))
    else
        echo "FAIL refused/$name: not refused with a FLETJVM1xxx code (status $status): $(head -n 2 "$work/refused-$name.fletjvm.log")"
        fail=$((fail + 1))
    fi
done

echo "$pass kernels identical to the VM, $refusedPass refused as expected, $fail failed (work folder: $work)"
[[ $fail -eq 0 ]]
