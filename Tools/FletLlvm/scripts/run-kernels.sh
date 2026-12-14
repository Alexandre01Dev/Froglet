#!/usr/bin/env bash
# Compiles each kernel to LLVM IR with FletLlvm, builds it with clang (or llc, then clang to link), runs it, and
# compares what it prints and how it ends with the virtual machine's run of the same source.
#
#   bash Tools/FletLlvm/scripts/run-kernels.sh [work folder]
#
# FROG: the command that runs frog (default: frog). CLANG: the C compiler (default: clang). LLC: when set, or when
# llc is on PATH, each .ll goes through `llc -O2` to an object first. FLETLLVM_ITERATIONS: the iteration count of the
# suite kernels (default 2000). On Windows, Visual C++'s headers and libraries are found through vswhere, as
# Froglet/Tiering/FletMsvcEnvironment.cs does for frog run --native.
set -uo pipefail
here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
project="$(cd "$here/.." && pwd)"
repo="$(cd "$project/../.." && pwd)"
work="${1:-$(mktemp -d)}"
mkdir -p "$work"
read -r -a frog <<< "${FROG:-frog}"
clang="${CLANG:-clang}"
llc="${LLC:-$(command -v llc || true)}"
iterations="${FLETLLVM_ITERATIONS:-2000}"

case "$(uname -s)" in
MINGW* | MSYS* | CYGWIN*)
    if [[ -z "${INCLUDE:-}" ]]; then
        vswhere="/c/Program Files (x86)/Microsoft Visual Studio/Installer/vswhere.exe"
        vs="$("$vswhere" -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath | tr -d '\r')"
        printf '@echo off\r\ncall "%s\\VC\\Auxiliary\\Build\\vcvars64.bat" >nul\r\nset\r\n' "$vs" > "$work/vcvars.cmd"
        eval "$(cmd //c "$(cygpath -w "$work/vcvars.cmd")" 2>/dev/null | tr -d '\r' | grep -E '^(INCLUDE|LIB|LIBPATH)=' |
            sed 's/^\([A-Z]*\)=\(.*\)$/export \1="\2"/')"
    fi
    exe=".exe"
    ;;
*)
    exe=""
    ;;
esac

# The scalar kernels of the benchmark suite, in the form its bench runs them (Tools/FletVm/bench/prepare.sh).
mkdir -p "$work/src"
cp "$project"/kernels/*.flet "$work/src/"
for name in calls control float; do
    { echo "Int iterationCount = $iterations;"; cat "$repo/Tools/FrogletBenchmarks/Suite/Kernels/$name.flet"; echo;
      echo 'print(checksum);'; } > "$work/src/suite-$name.flet"
done

pass=0
fail=0
for source in "$work"/src/*.flet; do
    name="$(basename "$source" .flet)"
    entry=()
    grep -q '^fun main()' "$source" && entry=(--entry main)
    (cd "$work/src" && "${frog[@]}" run "$name.flet" --vm "${entry[@]}" > "$work/$name.expected" 2> "$work/$name.expected.err")
    expectedStatus=$?
    (cd "$work/src" && "${frog[@]}" build --bytecode "$name.flet" -o "$work/$name.fletbc" > "$work/$name.build.log" 2>&1)
    (cd "$project" && FLETLLVM_FILE="$work/$name.fletbc" FLETLLVM_OUT="$work/$name.ll" \
        "${frog[@]}" run main.flet > "$work/$name.fletllvm.log" 2>&1)
    if [[ ! -s "$work/$name.ll" ]] || grep -q '#fletllvm-error' "$work/$name.fletllvm.log"; then
        echo "FAIL $name: FletLlvm refused it: $(grep -m1 '#fletllvm-error\|error' "$work/$name.fletllvm.log")"
        fail=$((fail + 1))
        continue
    fi
    # A fallback to checked arithmetic everywhere passes output parity but loses the optimisation.
    if [[ "$name" == "bounded-arithmetic" ]]; then
        for op in add sub mul; do
            if ! grep -q " = $op nsw i64 " "$work/$name.ll"; then
                echo "FAIL $name: no proven-safe $op in the emitted IR"
                fail=$((fail + 1))
            fi
        done
    fi
    input="$work/$name.ll"
    if [[ -n "$llc" ]]; then
        "$llc" -O2 -filetype=obj "$work/$name.ll" -o "$work/$name.o" 2> "$work/$name.clang.log" && input="$work/$name.o"
    fi
    if ! "$clang" -O2 -Wno-override-module "$input" "$project/runtime/fletllvm-rt.c" -o "$work/$name$exe" \
        >> "$work/$name.clang.log" 2>&1; then
        echo "FAIL $name: clang: $(head -n 3 "$work/$name.clang.log")"
        fail=$((fail + 1))
        continue
    fi
    "$work/$name$exe" > "$work/$name.actual" 2> "$work/$name.actual.err"
    actualStatus=$?
    # The virtual machine reports a failure as "error CODE: message"; the native program as "CODE: message".
    expectedCode="$(grep -o 'FLET[0-9]*' "$work/$name.expected.err" | head -n 1)"
    actualCode="$(grep -o 'FLET[0-9]*' "$work/$name.actual.err" | head -n 1)"
    expectedFailed=$(( expectedStatus != 0 ))
    actualFailed=$(( actualStatus != 0 ))
    if cmp -s <(tr -d '\r' < "$work/$name.expected") <(tr -d '\r' < "$work/$name.actual") &&
        [[ $expectedFailed -eq $actualFailed && "$expectedCode" == "$actualCode" ]]; then
        echo "ok   $name${actualCode:+ ($actualCode)}"
        pass=$((pass + 1))
    else
        echo "FAIL $name: output or failure differs from the VM (status $expectedStatus/$actualStatus, $expectedCode/$actualCode)"
        diff <(tr -d '\r' < "$work/$name.expected") <(tr -d '\r' < "$work/$name.actual") | head -n 10
        fail=$((fail + 1))
    fi
done
echo "$pass passed, $fail failed (work folder: $work)"
[[ $fail -eq 0 ]]
