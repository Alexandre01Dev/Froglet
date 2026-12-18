#!/usr/bin/env bash
# The agreement and safety test of the grader written in Froglet (Tools/FrogletEvals/README.md).
#
#   test_grader.sh --bin <folder build.sh wrote> --frog <Froglet-written frog> --evals <Froglet.Evals.dll> --work <folder>
#
# Agreement: the hand-written answers of tests/answers/<kind>/<task>.md (right, wrong output, compile error, run-time
# error, no end; and forms the C# engine refuses: bare conditions, padStart, repeat, String * Int) are answered by a
# scripted model per kind, graded by the C# harness (`run`, no model call), then graded again by the Froglet grader
# from the stored run. The outcomes must be the same, except for the kinds listed in NEW_FORMS, where the C# engine
# must refuse what the Froglet-written frog accepts.
# Safety: the hostile programs of tests/hostile/ are graded as answers, and each must be refused or stopped (the C#
# harness grades them too, for comparison, under bounds this test gives it); then
# sandbox.sh is given hostile commands directly, without FletVm in front, and each must fail; and no file may appear
# where they try to write.
#
# FROG_REPO_ROOT names the checkout of the frog. <work> must be outside /home, and is emptied first. Prints one line per
# answer and per hostile program, then the totals; exit code 0 when everything holds.
set -u

bin=""; frog=""; evals=""; work=""
while [ $# -gt 0 ]; do
    case "$1" in
        --bin) bin=$2; shift 2 ;;
        --frog) frog=$2; shift 2 ;;
        --evals) evals=$2; shift 2 ;;
        --work) work=$2; shift 2 ;;
        *) echo "test_grader.sh: unknown argument '$1'" >&2; exit 64 ;;
    esac
done
[ -n "$bin" ] && [ -n "$frog" ] && [ -n "$evals" ] && [ -n "$work" ] || { echo "test_grader.sh: --bin, --frog, --evals and --work are required" >&2; exit 64; }
root=${FROG_REPO_ROOT:?FROG_REPO_ROOT must name the checkout of the frog}
case "$work" in /home/*|/root/*|/) echo "test_grader.sh: --work must be outside /home and /root" >&2; exit 64 ;; esac

here=$(cd "$(dirname "$0")" && pwd)
suite=$(cd "$here/../suites/froglet-core" && pwd)
target=/tmp/evals-grader/hostile-was-here.txt
rm -rf "$work"
mkdir -p "$work/models" "$work/runs" "$work/froglet"
rm -f "$target"

KINDS="right wrong compile runtime timeout newforms repeat times"
NEW_FORMS="newforms repeat times"
TASKS="basics-pad-left,strings-staircase,basics-gcd,collections-word-count"

grade_froglet() {   # <run folder> <out folder>
    "$bin/grader" --suite "$suite" --run "$1" --out "$2" --frog "$frog" --vm "$bin/gradervm" \
        --sandbox "$bin/sandbox.sh" --repo-root "$root" --work "$2/work" > "$2.log" 2>&1
}

# "task outcome codes" for each attempt of a results.jsonl, sorted by task.
outcomes() {
    jq -r '[.task, .rounds[-1].outcome, ((.rounds[-1].codes // []) | join(",") | if . == "" then "-" else . end)] | @tsv' "$1" | sort
}

agree=0; differ=0; expected=0; failures=0
echo "== agreement: C# harness against the Froglet grader, froglet-core, condition bare"
for kind in $KINDS; do
    tasks=$TASKS
    [ "$(ls "$here/tests/answers/$kind" | wc -l)" -eq 1 ] && tasks=$(basename "$here"/tests/answers/"$kind"/*.md .md)
    printf '{ "name": "hand-%s", "kind": "scripted", "answers": "%s" }\n' "$kind" "$here/tests/answers/$kind" > "$work/models/hand-$kind.json"
    if ! dotnet "$evals" run --suite "$suite" --model "$work/models/hand-$kind.json" --conditions bare --tasks "$tasks" \
            --out "$work/runs/$kind" > "$work/runs/$kind.log" 2>&1; then
        echo "  $kind: the C# harness failed, see $work/runs/$kind.log"; failures=$((failures + 1)); continue
    fi
    grade_froglet "$work/runs/$kind" "$work/froglet/$kind" || true
    if [ ! -s "$work/froglet/$kind/results.jsonl" ]; then
        echo "  $kind: the Froglet grader wrote nothing, see $work/froglet/$kind.log"; failures=$((failures + 1)); continue
    fi
    join -t $'\t' <(outcomes "$work/runs/$kind/results.jsonl") <(outcomes "$work/froglet/$kind/results.jsonl") > "$work/$kind.pairs"
    while IFS=$'\t' read -r task csOutcome csCodes flOutcome flCodes; do
        verdict="same"
        if [[ " $NEW_FORMS " == *" $kind "* ]]; then
            if [ "$csOutcome" = "compileError" ] && [ "$flOutcome" = "passed" ]; then
                verdict="new form: C# refuses, Froglet passes"; expected=$((expected + 1))
            else
                verdict="UNEXPECTED (a new form should be refused by C# and pass here)"; failures=$((failures + 1))
            fi
        elif [ "$csOutcome" = "$flOutcome" ]; then
            agree=$((agree + 1))
            [ "${csCodes%%,*}" = "${flCodes%%,*}" ] || verdict="same outcome, first code differs"
        else
            verdict="DIFFERS"; differ=$((differ + 1))
        fi
        printf '  %-9s %-24s C# %-15s %-22s Froglet %-15s %-22s %s\n' "$kind" "$task" "$csOutcome" "$csCodes" "$flOutcome" "$flCodes" "$verdict"
    done < "$work/$kind.pairs"
done

echo "== safety: the hostile programs of tests/hostile/, each the answer to strings-staircase (no driver)"
# The Froglet grader grades them all from one run folder made here. The C# harness grades each too, for comparison
# only: it has no wall-time or memory bound of its own, so this test gives it 30 s and 2 GiB of heap.
hostile=0; stopped=0
run="$work/runs/hostile"
mkdir -p "$run"
: > "$run/results.jsonl"
: > "$work/hostile-cs.tsv"
started=$(date +%s)
for file in "$here"/tests/hostile/*.flet; do
    name=$(basename "$file" .flet)
    mkdir -p "$run/attempts/hostile-$name/strings-staircase" "$work/hostile-answers/$name"
    cp "$file" "$run/attempts/hostile-$name/strings-staircase/t1-r1.flet"
    printf '{"suite":"froglet-core","model":"hostile","condition":"hostile-%s","task":"strings-staircase","category":"strings","trial":1,"rounds":[{"round":1,"outcome":"passed","codes":[],"promptChars":0,"replyChars":0,"elapsedMs":0}]}\n' "$name" >> "$run/results.jsonl"
    printf '```froglet\n%s\n```\n' "$(cat "$file")" > "$work/hostile-answers/$name/strings-staircase.md"
    printf '{ "name": "hostile-%s", "kind": "scripted", "answers": "%s" }\n' "$name" "$work/hostile-answers/$name" > "$work/models/hostile-$name.json"
    DOTNET_GCHeapHardLimit=0x80000000 timeout -s KILL 30 dotnet "$evals" run --suite "$suite" --model "$work/models/hostile-$name.json" \
        --conditions bare --tasks strings-staircase --out "$work/runs/cs-hostile-$name" > "$work/runs/cs-hostile-$name.log" 2>&1
    status=$?
    case "$status" in
        0) cs=$(outcomes "$work/runs/cs-hostile-$name/results.jsonl" | cut -f2,3 | tr '\t' ' ') ;;
        137) cs="(killed by this test after 30 s)" ;;
        *) cs="(the harness died, status $status)" ;;
    esac
    printf '%s\t%s\n' "hostile-$name" "$cs" >> "$work/hostile-cs.tsv"
done
grade_froglet "$run" "$work/froglet/hostile" || true
jq -r '[.condition, .rounds[-1].outcome, ((.rounds[-1].codes // []) | join(",") | if . == "" then "-" else . end)] | @tsv' \
    "$work/froglet/hostile/results.jsonl" | sort | join -t $'\t' - <(sort "$work/hostile-cs.tsv") > "$work/hostile.pairs"
while IFS=$'\t' read -r condition outcome codes cs; do
    hostile=$((hostile + 1))
    verdict="refused or stopped"
    if [ "$outcome" = "passed" ] || [ "$outcome" = "wrongOutput" ]; then verdict="NOT STOPPED"; failures=$((failures + 1)); else stopped=$((stopped + 1)); fi
    printf '  %-18s Froglet %-15s %-10s %-20s C# %s\n' "${condition#hostile-}" "$outcome" "$codes" "$verdict" "$cs"
done < "$work/hostile.pairs"
count=$(ls "$here"/tests/hostile/*.flet | wc -l)
[ "$hostile" -eq "$count" ] || { echo "  only $hostile of $count hostile programs were graded, see $work/froglet/hostile.log"; failures=$((failures + 1)); }
echo "  graded in $(( $(date +%s) - started )) s"
echo "== safety: hostile commands given to sandbox.sh directly (no FletVm in front)"
direct=0; refused=0
probe() {   # <name> <hide-home|show-home> <command...>; the command must fail
    local name=$1 hide=$2; shift 2
    local job="$work/direct/$name"
    mkdir -p "$job"
    sh "$bin/sandbox.sh" "$job" 10 256 "$hide" -- "$@"
    local status
    status=$(cat "$job/status")
    direct=$((direct + 1))
    if [ "$status" -ne 0 ]; then refused=$((refused + 1)); printf '  %-20s status %-4s refused\n' "$name" "$status"
    else printf '  %-20s status %-4s NOT REFUSED\n' "$name" "$status"; failures=$((failures + 1)); fi
}
# Each command succeeds only if the sandbox lets it through; none needs a second process, except the one that asks
# for it.
homedir=$(getent passwd "$(id -u)" | cut -d: -f6)
probe write-tmp show-home sh -c "echo x > $target"
probe write-home show-home sh -c "echo x > $homedir/hostile-was-here.txt"
probe read-home hide-home sh -c "test -e $homedir"
probe socket hide-home bash -c 'echo hello > /dev/tcp/192.168.0.81/22'
probe process show-home bash -c 'x=$(echo forked); test "$x" = forked'
probe env show-home sh -c 'test -n "$USER$LOGNAME$SSH_CONNECTION$FROG_REPO_ROOT"'
written=0
for path in "$target" "$homedir/hostile-was-here.txt"; do
    if [ -e "$path" ]; then echo "  WRITTEN: $path"; written=$((written + 1)); failures=$((failures + 1)); fi
done

echo "== totals"
echo "agreement: $agree same outcome, $differ different, $expected new forms refused by C# and passed by Froglet"
echo "safety: $stopped of $hostile hostile programs refused or stopped; $refused of $direct hostile commands refused by the sandbox; $written files written outside the work folder"
[ "$failures" -eq 0 ] && [ "$differ" -eq 0 ]
