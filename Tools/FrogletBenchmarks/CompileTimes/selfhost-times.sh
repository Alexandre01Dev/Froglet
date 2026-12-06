#!/usr/bin/env bash
# The self-hosted compiler (Tools/FletSelfHost) against the C# one, phase by phase (lex, parse, compile), on the corpora
# of the parity tests: the repository's .flet files and the string literals of Tests/Froglet.Tests. The C# compiler
# runs in process (FrogletBenchmarks selfhost-phases); the port runs under `frog run`, timing itself with now()
# (Bench.flet), one process per corpus for all the phases. Both sides read their inputs once, then run WARMUPS + RUNS
# rounds over all of them; the summary gives the median of the RUNS rounds.
#
#   Tools/FrogletBenchmarks/CompileTimes/selfhost-times.sh          # at most 5 minutes, builds included
#   Tools/FrogletBenchmarks/CompileTimes/selfhost-times.sh --full   # whole corpora, 2 + 5 rounds, every tier: long
#
# By default: a fixed sample of each corpus (SAMPLE_REPO=40 files, SAMPLE_LITERALS=300 literals, drawn with SEED=1),
# one warm-up and 3 timed rounds, the virtual machine only, and a hard limit of BUDGET=300 seconds for the whole script:
# when it runs out, the script stops the step under way and summarizes what it has, marked partial. The IL and native
# tiers refuse the port (GAPS.md, Bugs found) and are recorded as refused without being run, unless TIERS names them.
#
# Environment: OUT (results folder, default ~/build/selfhost-times), FROG (a published frog, default
# $OUT/frog-publish/frog[.exe], published here when missing), BENCH (FrogletBenchmarks, built here when unset), PHASES
# (lex parse compile), TIERS (vm; --full: vm il native), CORPORA (repo literals), WARMUPS (1; --full: 2), RUNS (3;
# --full: 5), SAMPLE_REPO, SAMPLE_LITERALS, SEED, BUDGET (seconds, 0 for none; --full: 0).
# The compile phase only takes the files the port compiles whole: Bench.flet leaves out a file it reports a FLETSH
# diagnostic for (GAPS.md), and the C# side times the files it kept.
set -euo pipefail

started_at=$(date +%s)
full=0
[ "${1:-}" = "--full" ] && full=1
root=$(git -C "$(dirname "$0")" rev-parse --show-toplevel)
cd "$root"
OUT=${OUT:-$HOME/build/selfhost-times}
PHASES=${PHASES:-"lex parse compile"}
CORPORA=${CORPORA:-"repo literals"}
SEED=${SEED:-1}
if [ "$full" = 1 ]; then
    TIERS=${TIERS:-"vm il native"}; WARMUPS=${WARMUPS:-2}; RUNS=${RUNS:-5}; BUDGET=${BUDGET:-0}
    SAMPLE_REPO=${SAMPLE_REPO:-0}; SAMPLE_LITERALS=${SAMPLE_LITERALS:-0}
else
    TIERS=${TIERS:-"vm"}; WARMUPS=${WARMUPS:-1}; RUNS=${RUNS:-3}; BUDGET=${BUDGET:-300}
    SAMPLE_REPO=${SAMPLE_REPO:-40}; SAMPLE_LITERALS=${SAMPLE_LITERALS:-300}
fi
# Known refusals, recorded for a tier that is not run (GAPS.md, Bugs found).
declare -A REFUSED=([il]="FLETIL1305: incompatible IL stacks at an if expression joining T and null, before fix/il-nullable-if-join 0e3d15f (not run)"
                    [native]="FLETC1510: indexing into a List<UInt8>? narrowed by a null test, in Host/Files.flet's readAllText (not run)")
mkdir -p "$OUT"
exe=""
case "$(uname -s)" in MINGW*|MSYS*|CYGWIN*) exe=".exe" ;; esac

# The budget: the seconds left, less a reserve for the summary. `limited cmd...` runs a command under what is left and
# fails with 124 when the budget runs out.
partial=""
left() {
    if [ "$BUDGET" -le 0 ]; then echo 999999; return; fi
    echo $(( BUDGET - 15 - ($(date +%s) - started_at) ))
}
limited() {
    local seconds
    seconds=$(left)
    if [ "$seconds" -le 0 ]; then return 124; fi
    timeout --kill-after=5 "$seconds" "$@"
}
out_of_time() {
    partial="the ${BUDGET}-second budget ran out during: $1"
    echo "out of time during: $1" >&2
}

if [ -z "${BENCH:-}" ]; then
    BENCH="$OUT/bench/FrogletBenchmarks$exe"
    limited dotnet build -c Release Tools/FrogletBenchmarks/FrogletBenchmarks.csproj -o "$OUT/bench" -nodeReuse:false -m:2 -v:q -nologo \
        || { echo "the benchmark program did not build in time" >&2; exit 1; }
fi
if [ -z "${FROG:-}" ]; then
    FROG="$OUT/frog-publish/frog$exe"
    if [ ! -x "$FROG" ]; then
        rid=linux-x64
        [ -n "$exe" ] && rid=win-x64
        limited dotnet publish Tools/FrogCli/FrogCli.csproj -c Release -r "$rid" -p:SkipNativeEngineBuild=true \
            -o "$OUT/frog-publish" -nodeReuse:false -m:2 -v:q -nologo \
            || { echo "frog was not published in time" >&2; exit 1; }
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
mode="sample of $SAMPLE_REPO repository files and $SAMPLE_LITERALS literals, seed $SEED"
[ "$full" = 1 ] && mode="full corpora"
# Where and what: the machine, the commit, the tools, the sample.
commit=$(git rev-parse --short=8 HEAD)
# Uncommitted changes to tracked files are part of what is measured: say so.
[ -z "$(git status --porcelain --untracked-files=no)" ] || commit="$commit with uncommitted changes"
"$BENCH" selfhost-phases --describe --commit "$commit" --frog "$("$FROG" --version 2>&1 | head -1)" \
    --warmups "$WARMUPS" --runs "$RUNS" --corpus "$mode" ${FROG_COMMIT:+--frog-commit "$FROG_COMMIT"} --load-at-start "$(load)" >> "$results"

surface="$OUT/host-surface.txt"
"$BENCH" selfhost-phases --write-surface "$surface"

# The corpora, one path per line, then their samples.
lists="$OUT/lists"
rm -rf "$lists"
mkdir -p "$lists"
for corpus in $CORPORA; do
    case "$corpus" in
        repo) git ls-files '*.flet' | sed "s|^|$root/|" > "$lists/repo-all.txt"; size=$SAMPLE_REPO ;;
        literals) "$BENCH" selfhost-phases --write-literals "$lists/literals" > "$lists/literals-all.txt"; size=$SAMPLE_LITERALS ;;
        *) echo "unknown corpus $corpus" >&2; exit 2 ;;
    esac
    if [ "$size" -gt 0 ]; then
        "$BENCH" selfhost-phases --sample "$lists/$corpus-all.txt" "$lists/$corpus.txt" "$size" "$SEED"
    else
        cp "$lists/$corpus-all.txt" "$lists/$corpus.txt"
    fi
done

# A tier that refuses the port refuses it whatever the input: in --full, try each once on no input and record the
# refusal; by default, record the known refusal of a tier that is not run.
echo "#corpus probe" > "$lists/empty.txt"
tiers=""
refused_tiers=""
# In TIERS's order: the tiers that run, then the others' known refusals.
for tier in $TIERS vm il native; do
    case " $tiers $refused_tiers " in *" $tier "*) continue ;; esac
    case " $TIERS " in
        *" $tier "*)
            if [ "$full" = 0 ] || [ "$tier" = vm ]; then tiers="$tiers $tier"; continue; fi
            probe="$OUT/probe-$tier.log"
            FLETSH_MODE=bench FLETSH_PHASES=lex FLETSH_LIST="$lists/empty.txt" FLETSH_WARMUPS=0 FLETSH_RUNS=1 \
                "$FROG" run "--$tier" Tools/FletSelfHost/main.flet > "$probe" 2>&1 || true
            if grep -q '^{"corpus"' "$probe"; then
                tiers="$tiers $tier"
                continue
            fi
            # The tier's own refusal ([FLETIL1305] ..., FLETC1503: ...), its wrapped lines joined, up to the first
            # quoted name (the function it refused); not a warning's code.
            reason=$(tr '\n' ' ' < "$probe" | tr -s ' ' | grep -oE "(\[FLET(IL|C)[0-9]{4}\]|FLET(IL|C)[0-9]{4}:)[^']*'[^']*'" \
                | head -1 | tr -d '\\"' | cut -c1-200)
            reason=${reason:-see $probe}
            ;;
        *)
            [ -n "${REFUSED[$tier]:-}" ] || continue
            reason=${REFUSED[$tier]}
            ;;
    esac
    refused_tiers="$refused_tiers $tier"
    echo "the $tier tier refuses the port: $reason"
    printf '{"compiler":"froglet","tier":"%s","refused":"%s"}\n' "$tier" "$reason" >> "$results"
done

process=0
# Each process's rows: compiler, tier (and corpus, for C#: the port's rows carry their own), its number and its wall
# time (PROCESS, filled in afterwards).
tag() {
    if [ -n "${4:-}" ]; then
        sed -n "s/^{\"phase\"/{\"compiler\":\"$1\",\"tier\":\"$2\",\"process\":$3,\"processSeconds\":PROCESS,\"corpus\":\"$4\",\"phase\"/p"
    else
        sed -n "s/^{\"corpus\"/{\"compiler\":\"$1\",\"tier\":\"$2\",\"process\":$3,\"processSeconds\":PROCESS,\"corpus\"/p"
    fi
}
now() { date +%s.%N; }
since() { awk -v a="$1" -v b="$(now)" 'BEGIN { printf "%.3f", b - a }'; }

# The port first: one process a tier for every corpus and phase (compiling the port takes minutes on the IL tier),
# which also chooses the compile phase's files.
all="$lists/all.txt"
: > "$all"
for corpus in $CORPORA; do
    printf '#corpus %s
' "$corpus" >> "$all"
    cat "$lists/$corpus.txt" >> "$all"
    : > "$lists/$corpus-compile.txt"
done
for tier in $tiers; do
    [ -n "$partial" ] && break
    process=$((process + 1))
    log="$OUT/froglet-$tier.log"
    echo "$(date +%H:%M:%S) Froglet, $tier"
    started=$(now)
    status=0
    FLETSH_MODE=bench FLETSH_PHASES="$PHASES" FLETSH_LIST="$all" FLETSH_SURFACE="$surface"         FLETSH_WARMUPS="$WARMUPS" FLETSH_RUNS="$RUNS" limited "$FROG" run "--$tier" Tools/FletSelfHost/main.flet > "$log" 2>&1         || status=$?
    elapsed=$(since "$started")
    tag froglet "$tier" "$process" < "$log" | sed "s/PROCESS/$elapsed/" >> "$results"
    for corpus in $CORPORA; do
        [ -s "$lists/$corpus-compile.txt" ] || sed -n "s/^compile-file $corpus //p" "$log" > "$lists/$corpus-compile.txt"
    done
    if [ "$status" = 124 ] || [ "$status" = 137 ]; then
        out_of_time "Froglet on the $tier tier"
    elif ! grep -q '^{"corpus"' "$log"; then
        echo "  no timing from the $tier tier: see $log"
        printf '{"compiler":"froglet","tier":"%s","failed":true}
' "$tier" >> "$results"
    fi
done

# Then C#, corpus by corpus and phase by phase, on the same files.
for corpus in $CORPORA; do
    for phase in $PHASES; do
        [ -n "$partial" ] && break
        phase_list="$lists/$corpus.txt"
        if [ "$phase" = compile ]; then
            phase_list="$lists/$corpus-compile.txt"
            # Without the port's choice (no Froglet run, or it ran out of time), C# compiles every file of the sample.
            [ -s "$phase_list" ] || phase_list="$lists/$corpus.txt"
        fi
        process=$((process + 1))
        echo "$(date +%H:%M:%S) $corpus $phase: C#"
        started=$(now)
        status=0
        rows=$(limited "$BENCH" selfhost-phases --list "$phase_list" --phase "$phase" --warmups "$WARMUPS" --runs "$RUNS") || status=$?
        elapsed=$(since "$started")
        printf '%s
' "$rows" | tag csharp in-process "$process" "$corpus" | sed "s/PROCESS/$elapsed/" >> "$results"
        if [ "$status" = 124 ] || [ "$status" = 137 ]; then
            out_of_time "$corpus $phase, C#"
        fi
    done
done

if [ -n "$partial" ]; then
    printf '{"partial":"%s"}\n' "$partial" >> "$results"
fi
total=$(( $(date +%s) - started_at ))
"$BENCH" selfhost-phases --describe --load-at-end "$(load)" --wall-seconds "$total" >> "$results"
"$BENCH" selfhost-phases --summarize "$results" | tee "$OUT/summary.md"
