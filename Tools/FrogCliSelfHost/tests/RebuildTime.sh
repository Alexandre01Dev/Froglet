#!/usr/bin/env bash
# How long the self-hosted frog takes to rebuild itself after a small change: the daily loop of whoever works on the
# compiler. On a copy of the assembled tree (assemble.sh), with a private cache (a throw-away HOME and USERPROFILE under
# the work folder), a first full build, then six scenarios, each a change followed by a timed rebuild:
#   1   nothing changed
#   2   one message string changed in Cli/Commands.flet
#   3   one message string changed in Diagnostics/Hints.flet (a file of the checker that seven modules import)
#   4   one function body changed (not its signature) in Compilation/BytecodeCompiler.flet
#   5a  one exported signature changed in a small file with few importers (Cli/Json.flet, two importers)
#   5b  one exported signature changed in a file with many importers (Text/TextSpan.flet, 44 importers)
#   6   one file added (Cli/TenProbe.flet) and imported by Cli/Commands.flet
# The changes add up: scenario 4 rebuilds a tree that already has the changes of 2 and 3.
#
# After each rebuild: the executable runs (`--version`, `check` of a small file), and the bytecode the build compiled
# (module.fletbc, which a native build keeps beside its LLVM units) is byte-identical to what a build from scratch
# (FROG_NO_CACHE=1 frog build --bytecode, its own empty home) of the same sources gives. A frog that keeps no bytecode
# beside its native build is reported as "not compared".
#
#   bash Tools/FrogCliSelfHost/tests/RebuildTime.sh <native frog> <work folder>             # every step
#   bash Tools/FrogCliSelfHost/tests/RebuildTime.sh <native frog> <work folder> setup 1 2    # some steps
#   bash Tools/FrogCliSelfHost/tests/RebuildTime.sh <native frog> <work folder> report       # the table so far
#
# Steps can be run one call at a time (each under the machine's 12-minute limit): their results are kept in
# <work folder>/results. "setup" starts over (the tree assembled again, the cache emptied). Timing lines: wall clock of
# the build, the 1-minute load at its start and end, and the phase lines of --verbose. FROG_COMPARE=0 skips the
# comparison with a build from scratch (the table then says so). REBUILD_TREE=<assembled tree> copies that tree
# instead of assembling this repository (to time an older frog on its own sources).
set -u
usage="usage: RebuildTime.sh <native frog> <work folder> [setup|1|2|3|4|5a|5b|6|report ...]"
frog=${1:?$usage}
work=${2:?$usage}
shift 2
steps=("$@")
[ ${#steps[@]} -eq 0 ] && steps=(setup 1 2 3 4 5a 5b 6 report)
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
mkdir -p "$work"
work=$(cd "$work" && pwd)
src="$work/src"
results="$work/results"
logs="$work/logs"
mkdir -p "$logs" "$work/out"
export FROG_REPO_ROOT="$root"
# The machine is shared: four clang processes at a time unless told otherwise (FROG_JOBS, NativeToolchain.flet).
export FROG_JOBS="${FROG_JOBS:-4}"
# A native build hands its module to the LLVM back end in memory; this keeps its bytecode beside the units
# (module.fletbc), to compare with a build from scratch.
export FROG_KEEP_BYTECODE=1

load() { cut -d' ' -f1 /proc/loadavg 2>/dev/null || echo "?"; }
# The machine's disk pressure (avg10 of "some" in /proc/pressure/io): a time measured above 20 is not usable.
io() { sed -nE 's/^some avg10=([0-9.]+).*/\1/p' /proc/pressure/io 2>/dev/null || echo "?"; }
seconds_since() { awk -v a="$1" -v b="$(date +%s%N)" 'BEGIN { printf "%.2f", (b - a) / 1e9 }'; }

# Replaces `old` by `new` in one file of the tree; fails when `old` is not there exactly once.
edit() {
    local file="$src/$1" old="$2" new="$3"
    local count
    count=$(grep -cF -- "$old" "$file" || true)
    if [ "$count" != 1 ]; then
        echo "RebuildTime.sh: '$old' found $count times in $1, expected once" >&2
        return 1
    fi
    OLD="$old" NEW="$new" perl -0pi -e 's/\Q$ENV{OLD}\E/$ENV{NEW}/' "$file"
}

# Adds `line` after the one line of `file` that is exactly `anchor`.
insert_after() {
    local file="$src/$1" anchor="$2" line="$3"
    local count
    count=$(grep -cxF -- "$anchor" "$file" || true)
    if [ "$count" != 1 ]; then
        echo "RebuildTime.sh: anchor '$anchor' found $count times in $1, expected once" >&2
        return 1
    fi
    ANCHOR="$anchor" LINE="$line" perl -pi -e '$_ .="$ENV{LINE}\n" if $_ eq "$ENV{ANCHOR}\n"' "$file"
}

change() {
    case "$1" in
        1) ;;
        2) edit Cli/Commands.flet '"  -v, --version | -h, --help   Version / help"' '"  -v, --version | -h, --help   Version or help"' ;;
        3) edit Diagnostics/Hints.flet "Froglet writes Kotlin's 'suspend fun' as 'async fun'" "Froglet spells Kotlin's 'suspend fun' as 'async fun'" ;;
        4) insert_after Compilation/BytecodeCompiler.flet '    fun validateNonNullableReceiver(memberAccess: MemberAccessExpressionSyntax) {' '        Int rebuildProbe = memberAccess.span().start + 1;' ;;
        5a) edit Cli/Json.flet 'export fun jsonQuote(text: String): String {' 'export fun jsonQuote(text: String, rebuildProbe: Int = 0): String {' ;;
        5b) edit Text/TextSpan.flet 'static fun fromBounds(start: Int, end: Int): TextSpan {' 'static fun fromBounds(start: Int, end: Int, rebuildProbe: Int = 0): TextSpan {' ;;
        6)
            printf '%s\n' '/// A file the rebuild test adds (tests/RebuildTime.sh, scenario 6).' \
                'export fun rebuildProbe(): Int {' '    return 7;' '}' > "$src/Cli/TenProbe.flet"
            edit Cli/Commands.flet 'import Cli.BuildCache.{' 'import Cli.TenProbe.{rebuildProbe};
import Cli.BuildCache.{' &&
            insert_after Cli/Commands.flet '    print("Usage: frog <command> [options] [file.flet] [-- program-args...]");' '    if (rebuildProbe() < 0) { print(""); }'
            ;;
        *) echo "RebuildTime.sh: unknown step $1" >&2; return 1 ;;
    esac
}

describe() {
    case "$1" in
        0) echo "first build (empty cache)" ;;
        1) echo "nothing changed" ;;
        2) echo "a message in Cli/Commands.flet" ;;
        3) echo "a message in Diagnostics/Hints.flet (checker, 7 importers)" ;;
        4) echo "a body in Compilation/BytecodeCompiler.flet" ;;
        5a) echo "a signature in Cli/Json.flet (2 importers)" ;;
        5b) echo "a signature in Text/TextSpan.flet (44 importers)" ;;
        6) echo "a file added and imported" ;;
    esac
}

# One timed build of the tree; then the checks. Appends one line to results:
#   <step> <seconds> <load start> <load end> <rc> <runs> <same>
build_and_check() {
    local step="$1" log="$logs/build-$1.log"
    local l0 l1 started secs rc io0 io1
    l0=$(load)
    io0=$(io)
    started=$(date +%s%N)
    USERPROFILE="$work/home" HOME="$work/home" "$frog" build --native --verbose --entry main -o "$work/out/frog-next" \
        "$src/main.flet" > "$log" 2>&1
    rc=$?
    secs=$(seconds_since "$started")
    l1=$(load)
    io1=$(io)
    echo "== $step: $(describe "$step"): $secs s, rc $rc, load $l0 -> $l1, io pressure $io0 -> $io1"
    grep -vE "^  bodies [0-9]+ of" "$log" | grep -E "^  |^    " | grep -vE "^        bodies of" | head -30
    local runs=no same="not compared"
    if [ "$rc" = 0 ]; then
        printf 'print("hello")\n' > "$work/hello.flet"
        if HOME="$work/home" USERPROFILE="$work/home" "$work/out/frog-next" --version > "$logs/version-$step.log" 2>&1 &&
            HOME="$work/home" USERPROFILE="$work/home" "$work/out/frog-next" check "$work/hello.flet" > "$logs/check-$step.log" 2>&1; then
            runs=yes
        fi
        local kept
        kept=$(ls -t "$work/home/.frog/cache/selfhost-rt"/work_*/module.fletbc 2>/dev/null | head -1)
        if [ "${FROG_COMPARE:-1}" = 0 ]; then
            same="not compared (FROG_COMPARE=0)"
        elif [ -n "$kept" ] && [ -f "$kept" ]; then
            rm -rf "$work/scratch-home"
            mkdir -p "$work/scratch-home"
            local s0
            s0=$(date +%s%N)
            FROG_NO_CACHE=1 USERPROFILE="$work/scratch-home" HOME="$work/scratch-home" "$frog" build --bytecode --entry main \
                -o "$work/out/scratch.fletbc" "$src/main.flet" > "$logs/scratch-$step.log" 2>&1
            if cmp -s "$kept" "$work/out/scratch.fletbc"; then
                same=yes
            else
                same=no
                cp "$kept" "$work/out/differs-$step.fletbc"
            fi
            echo "   compared with a build from scratch ($(seconds_since "$s0") s): $same"
        fi
    fi
    echo "   runs (--version, check): $runs"
    echo "$step|$secs|$l0|$l1|$rc|$runs|$same|$io0|$io1" >> "$results"
}

report() {
    [ -f "$results" ] || { echo "RebuildTime.sh: no results in $work"; return 1; }
    local total=0 equal=0
    echo "RebuildTime.sh: $frog"
    while IFS='|' read -r step secs l0 l1 rc runs same io0 io1; do
        printf '%-3s %-58s %8s s  load %5s -> %-5s  io %5s -> %-5s  rc %s  runs %-3s  bytecode = scratch: %s\n' \
            "$step" "$(describe "$step")" "$secs" "$l0" "$l1" "${io0:-?}" "${io1:-?}" "$rc" "$runs" "$same"
        if [ "$step" != 0 ]; then
            total=$((total + 1))
            [ "$same" = yes ] && [ "$rc" = 0 ] && [ "$runs" = yes ] && equal=$((equal + 1))
        fi
    done < "$results"
    echo "RebuildTime.sh: $equal of $total rebuilds equal a build from scratch"
}

status=0
for step in "${steps[@]}"; do
    case "$step" in
        setup)
            rm -rf "$work/home" "$work/scratch-home"
            rm -f "$results"
            mkdir -p "$work/home"
            if [ -n "${REBUILD_TREE:-}" ]; then
                rm -rf "$src"
                cp -R "$REBUILD_TREE" "$src" || exit 1
            else
                bash "$root/Tools/FrogCliSelfHost/assemble.sh" "$src" > /dev/null || exit 1
            fi
            build_and_check 0
            ;;
        report) report || status=1 ;;
        *)
            [ -d "$src" ] || { echo "RebuildTime.sh: run the step setup first" >&2; exit 1; }
            change "$step" || { status=1; break; }
            build_and_check "$step"
            ;;
    esac
done
exit $status
