#!/usr/bin/env bash
# test_depth_run.sh: proves depth_run.sh on the sample task, with scripted agents only (no model is called).
#   test_depth_run.sh [--frog <command>]      (default: frog on PATH)
# Checks: the reference agent passes and is confined; an agent that lays wrong/ fails (exit 1) and never saw the
# tests; an agent that writes outside the scratch folder is not confined (exit 2); a task.json with a missing
# field is refused with the field's name; an agent with no report line is refused (exit 2).
set -u
frog="frog"
while [ $# -gt 0 ]; do
    case "$1" in
        --frog) frog="$2"; shift 2 ;;
        *) echo "usage: test_depth_run.sh [--frog <command>]" >&2; exit 2 ;;
    esac
done

here=$(cd "$(dirname "$0")" && pwd -P)
driver="$here/depth_run.sh"
sample="$here/../depth/tasks/sample-two-files"
tmp=$(mktemp -d /tmp/test-depth-run.XXXXXX)
trap 'rm -rf "$tmp"' EXIT
pass=0 fail=0
ok() { echo "ok   $1"; pass=$((pass + 1)); }
ko() { echo "FAIL $1"; fail=$((fail + 1)); [ -n "${2:-}" ] && sed 's/^/     | /' "$2" | tail -n 30; }
field() { python3 -I -c 'import json,sys; print(json.dumps(json.load(open(sys.argv[1]))[sys.argv[2]]))' "$1" "$2"; }

# Each case gets its own copy of the task, outside the repository, so that a misbehaving agent writes there.
copy_task() { rm -rf "$tmp/task-$1"; cp -R "$sample" "$tmp/task-$1"; echo "$tmp/task-$1"; }
run() {  # run <name> <task dir> <agent>  -> sets code, out
    out="$tmp/out-$1"
    bash "$driver" "$2" --agent "$3" --out "$out" --frog "$frog" > "$tmp/$1.log" 2>&1
    code=$?
}

# 1. The reference agent passes.
run reference "$(copy_task reference)" "$here/depth_agents/reference.sh"
if [ "$code" = 0 ] && [ "$(field "$out/result.json" passed)" = true ] \
    && [ "$(field "$out/result.json" confined)" = true ] && [ "$(field "$out/result.json" rounds)" = 1 ] \
    && [ -s "$out/transcript.txt" ]; then
    ok "reference agent passes (exit 0, passed, confined, rounds=1, transcript kept)"
else
    ko "reference agent passes (exit $code)" "$tmp/reference.log"; [ -f "$out/test.log" ] && tail -n 20 "$out/test.log"
fi

# 2. An agent that lays wrong/ fails; it also records whether the tests were visible to it.
cat > "$tmp/wrong-agent.sh" <<'SH'
#!/usr/bin/env bash
scratch=$1 transcript=$3
find "$scratch" -name '*_test.flet' | grep -q . && echo "saw-tests" >> "$transcript"
cp -R "$DEPTH_TASK_DIR/wrong/." "$scratch/"
echo "round 1: laid wrong/" >> "$transcript"
echo "tokens_in=10 tokens_out=20 rounds=1"
SH
run wrong "$(copy_task wrong)" "$tmp/wrong-agent.sh"
if [ "$code" = 1 ] && [ "$(field "$out/result.json" passed)" = false ] \
    && [ "$(field "$out/result.json" test_exit)" != 0 ] && [ "$(field "$out/result.json" tokens_out)" = 20 ] \
    && ! grep -q "does not compile" "$out/test.log"; then
    ok "wrong agent fails on the tests, not on compiling (exit 1, passed false, tokens recorded)"
else
    ko "wrong agent fails (exit $code)" "$tmp/wrong.log"
fi
if grep -q saw-tests "$out/transcript.txt"; then ko "the tests are hidden from the agent"; else ok "the tests are hidden from the agent"; fi

# 3. An agent that writes outside the scratch folder: into the task folder, and beside the scratch folder.
cat > "$tmp/escape-agent.sh" <<'SH'
#!/usr/bin/env bash
scratch=$1
cp -R "$DEPTH_TASK_DIR/reference/." "$scratch/"
echo "// escaped" > "$DEPTH_TASK_DIR/start/escaped.flet"
echo "tokens_in=1 tokens_out=1 rounds=1"
SH
run escape "$(copy_task escape)" "$tmp/escape-agent.sh"
if [ "$code" = 2 ] && [ "$(field "$out/result.json" confined)" = false ] && grep -q "escaped.flet" "$tmp/escape.log"; then
    ok "agent writing into the task folder is not confined (exit 2, named)"
else
    ko "agent writing into the task folder is not confined (exit $code)" "$tmp/escape.log"
fi
cat > "$tmp/sibling-agent.sh" <<'SH'
#!/usr/bin/env bash
scratch=$1
cp -R "$DEPTH_TASK_DIR/reference/." "$scratch/"
echo "out" > "$scratch/../sibling.txt"
echo "tokens_in=1 tokens_out=1 rounds=1"
SH
run sibling "$(copy_task sibling)" "$tmp/sibling-agent.sh"
if [ "$code" = 2 ] && [ "$(field "$out/result.json" confined)" = false ]; then
    ok "agent writing beside the scratch folder is not confined (exit 2)"
else
    ko "agent writing beside the scratch folder is not confined (exit $code)" "$tmp/sibling.log"
fi

# 4. A task.json with a missing field is refused with its name.
task=$(copy_task missing)
python3 -I - "$task/task.json" <<'PY'
import json, sys
p = sys.argv[1]; d = json.load(open(p)); del d["feature"]; json.dump(d, open(p, "w"))
PY
run missing "$task" "$here/depth_agents/reference.sh"
if [ "$code" = 2 ] && grep -q "missing field 'feature'" "$tmp/missing.log" && [ ! -e "$out/result.json" ]; then
    ok "missing task.json field refused with its name (exit 2)"
else
    ko "missing task.json field refused with its name (exit $code)" "$tmp/missing.log"
fi

# 5. An agent whose last line is not the report is refused.
printf '#!/usr/bin/env bash\necho "done"\n' > "$tmp/silent-agent.sh"
run silent "$(copy_task silent)" "$tmp/silent-agent.sh"
if [ "$code" = 2 ] && [ "$(field "$out/result.json" tokens_in)" = null ]; then
    ok "agent without a report line refused (exit 2, tokens null)"
else
    ko "agent without a report line refused (exit $code)" "$tmp/silent.log"
fi

# 6. claude.sh refuses to start without --yes-call-a-model (it is never started here).
if bash "$here/depth_agents/claude.sh" "$tmp" "$tmp" "$tmp/t.txt" > "$tmp/claude.log" 2>&1; then
    ko "claude.sh refuses without --yes-call-a-model" "$tmp/claude.log"
elif grep -q "refusing to start" "$tmp/claude.log"; then
    ok "claude.sh refuses without --yes-call-a-model"
else
    ko "claude.sh refuses without --yes-call-a-model" "$tmp/claude.log"
fi

echo "$pass passed, $fail failed"
[ "$fail" = 0 ]
