#!/usr/bin/env bash
# The self-hosted compiler (Tools/FletSelfHost) against the C# one, phase by phase, on the corpora of the parity tests:
# the repository's .flet files and the string literals of Tests/Froglet.Tests. The C# compiler runs in process
# (FrogletBenchmarks selfhost-phases); the port runs under `frog run` on the virtual machine, the IL tier and the
# native tier (Froglet -> C -> the C compiler), timing itself with now() (Bench.flet). Both sides read their inputs
# once, then run WARMUPS + RUNS rounds over all of them; the summary gives the median of the RUNS rounds.
#
#   Tools/FrogletBenchmarks/CompileTimes/selfhost-times.sh
#   PHASES="lex parse" TIERS="vm il" RUNS=5 Tools/FrogletBenchmarks/CompileTimes/selfhost-times.sh   # narrower
#
# Environment: OUT (results folder, default ~/build/selfhost-times), FROG (a published frog, default
# $OUT/frog-publish/frog[.exe], published here when missing), BENCH (FrogletBenchmarks, built here when missing),
# PHASES (lex parse compile), TIERS (vm il native), CORPORA (repo literals), WARMUPS (2), RUNS (5).
# The compile phase only takes the files the port compiles whole: a file it skips (a FLETSH diagnostic, GAPS.md) is
# left out on both sides, chosen by one compile pass of the port on the virtual machine.
set -euo pipefail

root=$(git -C "$(dirname "$0")" rev-parse --show-toplevel)
cd "$root"
OUT=${OUT:-$HOME/build/selfhost-times}
PHASES=${PHASES:-"lex parse compile"}
TIERS=${TIERS:-"vm il native"}
CORPORA=${CORPORA:-"repo literals"}
WARMUPS=${WARMUPS:-2}
RUNS=${RUNS:-5}
mkdir -p "$OUT"
exe=""
case "$(uname -s)" in MINGW*|MSYS*|CYGWIN*) exe=".exe" ;; esac

if [ -z "${BENCH:-}" ]; then
    BENCH="$OUT/bench/FrogletBenchmarks$exe"
    dotnet build -c Release Tools/FrogletBenchmarks/FrogletBenchmarks.csproj -o "$OUT/bench" -nodeReuse:false -m:2 -v:q -nologo
fi
if [ -z "${FROG:-}" ]; then
    FROG="$OUT/frog-publish/frog$exe"
    if [ ! -x "$FROG" ]; then
        rid=linux-x64
        [ -n "$exe" ] && rid=win-x64
        dotnet publish Tools/FrogCli/FrogCli.csproj -c Release -r "$rid" -p:SkipNativeEngineBuild=true \
            -o "$OUT/frog-publish" -nodeReuse:false -m:2 -v:q -nologo
    fi
fi
dotnet build-server shutdown > /dev/null 2>&1 || true

# The machine's load: the 1, 5 and 15-minute load averages on Linux, the CPU busy percentage on Windows.
load() {
    # Git Bash has a /proc/loadavg too, always zero: ask Windows there.
    if [ -z "$exe" ] && [ -r /proc/loadavg ]; then
        echo "load average $(cut -d' ' -f1-3 /proc/loadavg) on $(nproc) cores"
    else
        echo "CPU $(powershell.exe -NoProfile -Command '(Get-CimInstance Win32_Processor | Measure-Object LoadPercentage -Average).Average' | tr -d '\r')% busy"
    fi
}

results="$OUT/results.jsonl"
: > "$results"
# Where and what: the machine, the commit, the tools.
"$BENCH" selfhost-phases --describe --commit "$(git rev-parse --short=8 HEAD)" --frog "$("$FROG" --version 2>&1 | head -1)" \
    --warmups "$WARMUPS" --runs "$RUNS" --load-at-start "$(load)" >> "$results"

surface="$OUT/host-surface.txt"
"$BENCH" selfhost-phases --write-surface "$surface"

# The corpora, one path per line.
lists="$OUT/lists"
rm -rf "$lists"
mkdir -p "$lists"
for corpus in $CORPORA; do
    case "$corpus" in
        repo) git ls-files '*.flet' | sed "s|^|$root/|" > "$lists/repo-all.txt" ;;
        literals) "$BENCH" selfhost-phases --write-literals "$lists/literals" > "$lists/literals-all.txt" ;;
        *) echo "unknown corpus $corpus" >&2; exit 2 ;;
    esac
done

# The files the port compiles whole, for the compile phase.
case " $PHASES " in *" compile "*)
    for corpus in $CORPORA; do
        dumps="$lists/$corpus-dumps"
        mkdir -p "$dumps"
        awk -v d="$dumps" '{ printf "%s\t%s/%d.txt\n", $0, d, NR }' "$lists/$corpus-all.txt" > "$lists/$corpus-compile-pass.txt"
        FLETSH_MODE=compile FLETSH_LIST="$lists/$corpus-compile-pass.txt" FLETSH_SURFACE="$surface" \
            "$FROG" run --vm Tools/FletSelfHost/main.flet > "$lists/$corpus-compile-pass.log" 2>&1 || true
        awk -v d="$dumps" '{ f = d "/" NR ".txt"; skip = 1; while ((getline line < f) > 0) { skip = 0; if (line ~ /^diag FLETSH/) { skip = 1; break } } close(f); if (!skip) print $0 }' \
            "$lists/$corpus-all.txt" > "$lists/$corpus-compile.txt"
        echo "$corpus: $(wc -l < "$lists/$corpus-compile.txt") of $(wc -l < "$lists/$corpus-all.txt") files compiled whole by the port"
    done
;; esac

# A tier that refuses the port (GAPS.md, Bugs found) refuses it whatever the input: try each once, on no input, and
# record the refusal instead of compiling the port again for every phase.
: > "$lists/empty.txt"
tiers=""
for tier in $TIERS; do
    probe="$OUT/probe-$tier.log"
    FLETSH_MODE=bench FLETSH_PHASE=lex FLETSH_LIST="$lists/empty.txt" FLETSH_WARMUPS=0 FLETSH_RUNS=1 \
        "$FROG" run "--$tier" Tools/FletSelfHost/main.flet > "$probe" 2>&1 || true
    if grep -q '^{"phase"' "$probe"; then
        tiers="$tiers $tier"
    else
        # The tier's own refusal ([FLETIL1305] ..., FLETC1503: ...), its wrapped lines joined, up to the first quoted
        # name (the function it refused); not a warning's code.
        reason=$(tr '\n' ' ' < "$probe" | tr -s ' ' | grep -oE "(\[FLET(IL|C)[0-9]{4}\]|FLET(IL|C)[0-9]{4}:)[^']*'[^']*'" \
            | head -1 | tr -d '\\"' | cut -c1-200)
        echo "the $tier tier refuses the port: ${reason:-see $probe}"
        printf '{"compiler":"froglet","tier":"%s","refused":"%s"}\n' "$tier" "${reason:-see $probe}" >> "$results"
    fi
done

tag() { sed -n "s/^{\"phase\"/{\"compiler\":\"$1\",\"tier\":\"$2\",\"corpus\":\"$3\",\"processSeconds\":PROCESS,\"phase\"/p"; }

for corpus in $CORPORA; do
    for phase in $PHASES; do
        list="$lists/$corpus-all.txt"
        [ "$phase" = compile ] && list="$lists/$corpus-compile.txt"
        echo "$(date +%H:%M:%S) $corpus $phase: C#"
        started=$(date +%s.%N)
        rows=$("$BENCH" selfhost-phases --list "$list" --phase "$phase" --warmups "$WARMUPS" --runs "$RUNS" | tag csharp in-process "$corpus")
        elapsed=$(awk -v a="$started" -v b="$(date +%s.%N)" 'BEGIN { printf "%.3f", b - a }')
        printf '%s\n' "$rows" | sed "s/PROCESS/$elapsed/" >> "$results"
        for tier in $tiers; do
            echo "$(date +%H:%M:%S) $corpus $phase: Froglet, $tier"
            started=$(date +%s.%N)
            rows=$(FLETSH_MODE=bench FLETSH_PHASE="$phase" FLETSH_LIST="$list" FLETSH_SURFACE="$surface" \
                FLETSH_WARMUPS="$WARMUPS" FLETSH_RUNS="$RUNS" "$FROG" run "--$tier" Tools/FletSelfHost/main.flet 2>&1 \
                | tee "$OUT/$corpus-$phase-$tier.log" | tag froglet "$tier" "$corpus") || true
            elapsed=$(awk -v a="$started" -v b="$(date +%s.%N)" 'BEGIN { printf "%.3f", b - a }')
            if [ -z "$rows" ]; then
                echo "  no timing from the $tier tier: see $OUT/$corpus-$phase-$tier.log"
                printf '{"compiler":"froglet","tier":"%s","corpus":"%s","phase":"%s","failed":true,"processSeconds":%s}\n' \
                    "$tier" "$corpus" "$phase" "$elapsed" >> "$results"
                continue
            fi
            printf '%s\n' "$rows" | sed "s/PROCESS/$elapsed/" >> "$results"
        done
    done
done

"$BENCH" selfhost-phases --describe --load-at-end "$(load)" >> "$results"
"$BENCH" selfhost-phases --summarize "$results" | tee "$OUT/summary.md"
