#!/usr/bin/env bash
# Checks the depth tasks of Tools/FrogletEvals/depth/tasks with three scripted agents. No model is called.
#
#   check_depth_tasks.sh [--frog "<command>"] [--repo <dir>] [<task id>...]
#
# For each task (all of them by default) it runs the depth driver three times:
#   - with the reference agent: the tests must pass and the run must be confined;
#   - with an agent that lays wrong/ over the project: the tests must run and fail, not fail to compile;
#   - with an agent that changes nothing: the tests must fail, or the task asks for no work.
# It prints "ok <id>: ..." or "FAIL <id>: <what>" and exits with the number of tasks that failed.
# --frog defaults to "frog"; --repo is the folder the driver watches for confinement (default: the driver's own).
set -u

frog="frog"
repo=""
names=()
while [ $# -gt 0 ]; do
    case "$1" in
        --frog) [ $# -ge 2 ] || { echo "check_depth_tasks.sh: --frog needs a command" >&2; exit 64; }; frog="$2"; shift 2 ;;
        --repo) [ $# -ge 2 ] || { echo "check_depth_tasks.sh: --repo needs a folder" >&2; exit 64; }; repo="$2"; shift 2 ;;
        -h|--help) sed -n '2,11p' "$0" | sed 's/^# \{0,1\}//'; exit 0 ;;
        -*) echo "check_depth_tasks.sh: unknown option '$1'" >&2; exit 64 ;;
        *) names+=("$1"); shift ;;
    esac
done

here=$(cd "$(dirname "$0")" && pwd -P)
driver="$here/depth_run.sh"
tasks="$here/../depth/tasks"
if [ ${#names[@]} -eq 0 ]; then
    for folder in "$tasks"/*/; do names+=("$(basename "$folder")"); done
fi

tmp=$(mktemp -d /tmp/check-depth-tasks.XXXXXX)
trap 'rm -rf "$tmp"' EXIT
field() { python3 -I -c 'import json,sys; print(json.dumps(json.load(open(sys.argv[1]))[sys.argv[2]]))' "$1" "$2" 2>/dev/null; }

cat > "$tmp/wrong-agent.sh" <<'SH'
#!/usr/bin/env bash
cp -R "$DEPTH_TASK_DIR/wrong/." "$1/"
echo "round 1: laid wrong/" >> "$3"
echo "tokens_in=0 tokens_out=0 rounds=1"
SH
cat > "$tmp/idle-agent.sh" <<'SH'
#!/usr/bin/env bash
echo "round 1: changed nothing" >> "$3"
echo "tokens_in=0 tokens_out=0 rounds=1"
SH

run() {  # run <name> <task id> <agent>  -> sets code, out
    out="$tmp/$2-$1"
    if [ -n "$repo" ]; then
        bash "$driver" "$tasks/$2" --agent "$3" --out "$out" --frog "$frog" --repo "$repo" > "$out.log" 2>&1
    else
        bash "$driver" "$tasks/$2" --agent "$3" --out "$out" --frog "$frog" > "$out.log" 2>&1
    fi
    code=$?
}

failures=0
for name in "${names[@]}"; do
    [ -f "$tasks/$name/task.json" ] || { echo "FAIL $name: no task.json"; failures=$((failures + 1)); continue; }
    problems=""

    run reference "$name" "$here/depth_agents/reference.sh"
    if [ "$code" != 0 ] || [ "$(field "$out/result.json" passed)" != true ]; then
        problems="$problems the reference does not pass (exit $code);"
    elif [ "$(field "$out/result.json" confined)" != true ]; then
        problems="$problems the reference run is not confined;"
    fi

    run wrong "$name" "$tmp/wrong-agent.sh"
    if [ "$code" != 1 ] || [ "$(field "$out/result.json" passed)" != false ]; then
        problems="$problems the wrong solution does not fail (exit $code);"
    elif grep -q "does not compile" "$out/test.log" 2>/dev/null; then
        problems="$problems the wrong solution does not compile;"
    fi
    wrong_line=$(grep -E "failed|passed" "$out/test.log" 2>/dev/null | tail -n 1 | sed 's/^ *//')

    run idle "$name" "$tmp/idle-agent.sh"
    if [ "$code" = 0 ]; then
        problems="$problems the starting project already passes the tests;"
    fi

    if [ -z "$problems" ]; then
        echo "ok $name: reference passes, wrong fails (${wrong_line:-tests failed}), start alone fails"
    else
        echo "FAIL $name:$problems"
        failures=$((failures + 1))
    fi
done
exit "$failures"
