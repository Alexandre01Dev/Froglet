#!/usr/bin/env bash
# Self-compiles the self-hosted frog (Tools/FrogCliSelfHost: FletSelfHost's compiler, CCMEL's bytecode writer,
# FletLlvm's IR emitter and the CLI) with itself, and times it: `frog build --native --entry main` of the assembled
# tree, which is what a user of the self-hosted frog runs to rebuild it.
#
#   Tools/FrogCliSelfHost/selfcompile.sh --bootstrap      # once: make $OUT/frog (C# frog on its VM, then itself)
#   Tools/FrogCliSelfHost/selfcompile.sh                  # one self-compilation, through the caches: an unchanged tree
#                                                         # gives the last program back (Cli/BuildCache.flet), and the
#                                                         # LLVM objects of unchanged units are reused
#   Tools/FrogCliSelfHost/selfcompile.sh --cold --runs 3  # three, each with every cache emptied first
#   Tools/FrogCliSelfHost/selfcompile.sh --fixed-point    # also: the new frog compiles the tree to the same bytecode
#   Tools/FrogCliSelfHost/selfcompile.sh --verify-release # release build, fixed point and native regression suites
#   Tools/FrogCliSelfHost/selfcompile.sh --dev            # the fast development build (`frog build --native --dev`):
#                                                         # what to run while working on the language
#
# OUT (default ~/build/frog-selfhost): src/ the assembled tree, home/ the object cache (USERPROFILE of the runs),
# frog the compiler that runs, frog-next what it builds (frog.exe, frog-next.exe on Windows). FROG overrides the
# compiler. CSFROG (default `frog`) is the C# frog --bootstrap uses. FROG_JOBS sets the number of parallel clang
# processes (default: as many as the processors and the free memory allow).
set -euo pipefail

here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../.." && pwd)
OUT=${OUT:-$HOME/build/frog-selfhost}
cold=0; runs=1; bootstrap=0; fixed=0; dev=""; verify=0
while [ $# -gt 0 ]; do
    case "$1" in
        --cold) cold=1 ;;
        --runs) runs=$2; shift ;;
        --bootstrap) bootstrap=1 ;;
        --fixed-point) fixed=1 ;;
        --verify-release) verify=1; fixed=1 ;;
        --dev) dev="--dev" ;;
        *) echo "unknown option $1" >&2; exit 2 ;;
    esac
    shift
done
if [ "$verify" = 1 ]; then
    if [ -n "$dev" ] || ! [[ $runs =~ ^[1-9][0-9]*$ ]]; then
        echo "--verify-release needs a release build and a positive number of runs" >&2
        exit 2
    fi
    # Do not let a previous build or inherited diagnostic flags stand in for the candidate.
    export FROG_NO_CACHE=1
    unset FROG_CHECK_KINDS FROG_CHECK_NATIVE_MODULE FROG_DEV_OPT
    # Each fault-injection test chooses the exact allocation to fail.
    unset FROGLET_MEMORY_QUOTA FROGLET_FAIL_ALLOC_AT FROGLET_FAIL_ALLOC_ONE_IN
fi
# Windows starts a program by its extension: the self-hosted frog writes <path>.exe there for an -o without one, and
# the programs built here are named so (a frog of before, without .exe, is still found).
exe=""
case "$(uname -s)" in MINGW* | MSYS* | CYGWIN*) exe=".exe" ;; esac
if [ -z "${FROG:-}" ]; then
    FROG="$OUT/frog$exe"
    [ -e "$FROG" ] || FROG="$OUT/frog"
fi
mkdir -p "$OUT/home"
export USERPROFILE="$OUT/home" FROG_REPO_ROOT="$root"
# The frog is a compiler: a large live heap for a short run. Its own runtime object is built with a collector threshold
# of 4 000 000 candidates instead of the adaptive default (NativeToolchain's runtimeGcThreshold, internal to the
# toolchain): 15 to 25 % less time, about 230 MB more at its peak. FROGLET_GC_THRESHOLD at run time still wins.
export FROG_RUNTIME_GC_THRESHOLD="${FROG_RUNTIME_GC_THRESHOLD:-4000000}"
# The runtime objects cached in $OUT/home are built from Froglet/Native and Tools/FletLlvm/runtime. A frog from
# before the keyed runtime cache (NativeToolchain's scheduleRuntime) links whatever object is there, so they are
# dropped here whenever those sources changed since the last run: the first build after a runtime change is right
# even with such a frog.
rtcache="$OUT/home/.frog/cache/selfhost-rt"
rtsum=$(cat "$root"/Froglet/Native/*.[ch] "$root"/Tools/FletLlvm/runtime/*.[ch] | sha256sum | cut -c1-64)
if [ "$(cat "$rtcache/sources.sha256" 2>/dev/null)" != "$rtsum" ]; then
    rm -f "$rtcache"/froglet-rt-*.o "$rtcache"/froglet-rt-*.o.key "$rtcache"/fletllvm-full-rt-*.o "$rtcache"/fletllvm-full-rt-*.o.key
    mkdir -p "$rtcache"
    echo "$rtsum" > "$rtcache/sources.sha256"
fi
"$here/assemble.sh" "$OUT/src" > /dev/null
ms() { echo $(( ($(date +%s%N) - $1) / 1000000 )); }

if [ "$bootstrap" = 1 ]; then
    # The C# virtual machine gives a program its arguments in FROGLET_PROGRAM_ARGS, not in std.cli's args, and grants
    # the environment and files only when project.pad asks: a copy of the tree with an entry and a manifest for that.
    rm -rf "$OUT/src0"
    cp -R "$OUT/src" "$OUT/src0"
    cp "$here/bootstrap/stage0.flet" "$OUT/src0/stage0.flet"
    # On Windows "/" is the tree's drive only, and the compiles go through Windows PowerShell, looked for under WINDIR.
    powershell=""
    [ -z "$exe" ] || powershell="\\n    capability fs-read \"${WINDIR//\\//}/System32/WindowsPowerShell/v1.0\""
    sed -i 's|^    capability process .*|&\n    capability env "CC","CCMEL_CWD","FROG_CWD","FROGLET_CC","FROG_REPO_ROOT","HOME","INCLUDE","PWD","USERPROFILE","WINDIR","FROGLET_PROGRAM_ARGS","FROG_STEP_JOBS","FROG_RUNTIME_GC_THRESHOLD","FROGLET_EDITIONS_TEST"\n    capability fs "/"'"$powershell"'|' "$OUT/src0/project.pad"
    # The frozen C# frog has no std.cli.readText or writeText (the framing of frog lsp and frog debug, frog dew's output,
    # which stage 1 never runs): stand-ins, in this copy only. Stage 2 compiles the real tree.
    (cd "$OUT/src/Cli" && grep -l -E 'cli\.(readText|writeText)\(' -- *.flet || true) | while read -r name; do
        sed -e 's/cli\.readText(/stage0ReadText(/g' -e 's/cli\.writeText(/stage0WriteText(/g' "$OUT/src/Cli/$name" > "$OUT/src0/Cli/$name"
        printf '\nfun stage0ReadText(count: Int): String? { return null; }\nfun stage0WriteText(text: String) { print(text); }\n' >> "$OUT/src0/Cli/$name"
    done
    start=$(date +%s%N)
    # The C# virtual machine stops a child process after 30 s: stage 1 compiles its LLVM units four at a time, each
    # group its own process, instead of all of them and the link in one.
    FROG_STEP_JOBS=4 "${CSFROG:-frog}" run --vm "$OUT/src0/stage0.flet" -- build --native $dev --entry main -o "$OUT/frog-boot" "$OUT/src/main.flet"
    echo "stage 1 (the C# VM runs the CLI): $(ms "$start") ms"
    start=$(date +%s%N)
    "$OUT/frog-boot" build --native $dev --entry main -o "$OUT/frog$exe" "$OUT/src/main.flet"
    echo "stage 2 (stage 1 compiles the CLI): $(ms "$start") ms"
    FROG="$OUT/frog$exe"
fi

if [ ! -x "$FROG" ]; then
    echo "no self-hosted frog at $FROG: run with --bootstrap first, or set FROG" >&2
    exit 1
fi

for run in $(seq 1 "$runs"); do
    [ "$cold" = 1 ] && rm -rf "$OUT/home/.frog/cache/selfhost-rt"
    start=$(date +%s%N)
    "$FROG" build --native $dev --verbose --entry main -o "$OUT/frog-next$exe" "$OUT/src/main.flet"
    echo "self-compilation $run of $runs ($([ "$cold" = 1 ] && echo cold || echo warm)${dev:+, dev}): $(ms "$start") ms"
done

if [ "$fixed" = 1 ]; then
    # The bytecode is the compiler's output: the running frog and the frog it built must write the same bytes. Both
    # compile (FROG_NO_CACHE=1): two identical programs would otherwise share the build cache's answer.
    FROG_NO_CACHE=1 "$FROG" build --bytecode --entry main -o "$OUT/stage-a.fletbc" "$OUT/src/main.flet" > /dev/null
    FROG_NO_CACHE=1 "$OUT/frog-next$exe" build --bytecode --entry main -o "$OUT/stage-b.fletbc" "$OUT/src/main.flet" > /dev/null
    if cmp -s "$OUT/stage-a.fletbc" "$OUT/stage-b.fletbc"; then
        echo "fixed point: same bytecode ($(sha256sum < "$OUT/stage-a.fletbc" | cut -c1-16))"
    else
        echo "fixed point: the bytecode differs" >&2
        exit 1
    fi
fi

if [ "$verify" = 1 ]; then
    candidate=$(cd "$OUT" && pwd)/frog-next$exe
    work=$(mktemp -d "$OUT/release-check.XXXXXX")
    work=$(cd "$work" && pwd)
    echo "release checks: $candidate in $work"
    unset FROG_NO_CACHE FROG_RUNTIME_GC_THRESHOLD
    for suite in CountedCalls ListTransfers ListZeroFill PairedProducts RecordTransfers RecordLifetimes LentValues \
                 CheckedVectorAdds IntegerLoops DivisionGuards PowerRemainders ByteStreams ByteFiles ReverseBytes \
                 ScalarFieldBorrows IntegerScans RangeLists ListAppendRows SlicePeriods BoundedIndices CarryRanges \
                 ListExtrema SlotLookups CaughtPeriods StructCalls EnumReturns ScalarCallStatus BoundedRemainders \
                 Utf8Bytes ByteLookup LocalGraphs GraphRegions GraphCoverage RetainedTrees FieldStores MemoryHost NativeModule BodyChecks UnitCache BuildCache; do
        echo "release check: $suite"
        mkdir "$work/$suite"
        script="$here/tests/$suite.sh"
        case "$suite" in FieldStores|MemoryHost) script="$here/../FletVm/tests/$suite.sh";; esac
        HOME="$work/$suite" USERPROFILE="$work/$suite" TMPDIR="$work/$suite" \
            bash "$script" "$candidate" "$work/$suite"
    done
    echo "release checks passed"
fi
