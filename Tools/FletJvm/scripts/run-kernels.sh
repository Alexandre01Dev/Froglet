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
# FLETJVM_RELEASE=8: FletJvm writes Java 8 class files (version 52); each kernel's class is checked to be one.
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
# dev.froglet.jvm.JvmHost: what a call of interop.jvm calls (the jar of frog build --target jvm holds it too).
if ! "$javac" -d "$work/rt" "$project/runtime/dev/froglet/FrogletException.java" "$project/runtime/FletJvmMain.java" \
    "$repo/Tools/FrogJava/runtime/src/main/java/dev/froglet/jvm/JvmHost.java" > "$work/javac.log" 2>&1; then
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
    # The class file's major version (bytes 6 and 7): 52 for Java 8, 61 for Java 17.
    major="$(od -An -tu1 -j6 -N2 "$work/out/$name/$class.class" | awk 'NF { print $1 * 256 + $2; exit }')"
    wanted=61
    [[ "${FLETJVM_RELEASE:-17}" == 8 ]] && wanted=52
    if [[ "$major" != "$wanted" ]]; then
        echo "FAIL $name: class file version $major, not $wanted"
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

# The ABI: a module compiled under a package's class name, called from Java through its public static methods.
abiOut="$work/out/abi"
abiLog="$work/abi.log"
if (cd "$project/kernels/abi" && "${frog[@]}" build --bytecode scoring.flet -o "$work/abi.fletbc" > "$abiLog" 2>&1) &&
    (cd "$project" && FLETJVM_FILE="$work/abi.fletbc" FLETJVM_OUT="$abiOut" FLETJVM_CLASS='com.acme.scoring.Scoring$Impl' \
        "${frog[@]}" run main.flet >> "$abiLog" 2>&1) &&
    "$javac" -cp "$(native "$work/rt")$sep$(native "$abiOut")" -d "$work/abi-check" \
        "$project/kernels/abi/ScoringCheck.java" >> "$abiLog" 2>&1 &&
    "$java" -Xverify:all -cp "$(native "$work/rt")$sep$(native "$abiOut")$sep$(native "$work/abi-check")" ScoringCheck \
        > "$work/abi.actual" 2>> "$abiLog" &&
    cmp -s <(tr -d '\r' < "$project/kernels/abi/ScoringCheck.expected") <(tr -d '\r' < "$work/abi.actual"); then
    echo "ok   abi: com.acme.scoring.Scoring\$Impl called from Java"
    pass=$((pass + 1))
else
    echo "FAIL abi: see $abiLog"
    diff <(tr -d '\r' < "$project/kernels/abi/ScoringCheck.expected") <(tr -d '\r' < "$work/abi.actual" 2> /dev/null) | head -n 10
    fail=$((fail + 1))
fi

# interop.jvm, which the virtual machine does not run: Examples/FrogletJava/params as a jar of frog build --target jvm
# (FletJvm compiles it, FLETJVM_RELEASE included), run with a system property and arguments.
params="$repo/Examples/FrogletJava/params"
paramsLog="$work/params.log"
release="${FLETJVM_RELEASE:-17}"
if (cd "$params" && "${frog[@]}" build --target jvm --java-release "$release" main.flet -o "$work/params.jar" \
        > "$paramsLog" 2>&1) &&
    "$java" -Xverify:all -Dapp.mode=prod -jar "$(native "$work/params.jar")" one two > "$work/params.actual" 2>> "$paramsLog" &&
    grep -q '^mode: prod' "$work/params.actual" && grep -q '^args: \[one, two\]' "$work/params.actual"; then
    echo "ok   interop.jvm: Examples/FrogletJava/params as a jar"
    pass=$((pass + 1))
else
    echo "FAIL interop.jvm: see $paramsLog"
    head -n 5 "$work/params.actual" 2> /dev/null
    fail=$((fail + 1))
fi

echo "$pass identical to the VM (kernels and the ABI check), $refusedPass refused as expected, $fail failed (work folder: $work)"
[[ $fail -eq 0 ]]
