#!/usr/bin/env bash
# depth_run.sh: runs one depth task with one agent and records what it cost (step P1.6).
#
#   depth_run.sh <task dir> --agent <script> --out <dir> [--frog <command>] [--repo <dir>]
#                [--work-root <dir>] [--agent-timeout <seconds>] [--keep]
#
# The task's start/ is copied to a scratch folder; the agent runs there in an empty setting (a fresh HOME and
# TMPDIR, a minimal environment, no instruction file in any parent folder); then the task's tests/ are copied in
# and its test_command runs. Writes <out>/result.json, <out>/transcript.txt, <out>/agent.log and <out>/test.log.
# Exit code: 0 passed, 1 failed, 2 misuse, agent report missing, or not confined. See depth/README.md.
set -u

usage() {
    echo "usage: depth_run.sh <task dir> --agent <script> --out <dir> [--frog <command>] [--repo <dir>]" >&2
    echo "                    [--work-root <dir>] [--agent-timeout <seconds>] [--keep]" >&2
    exit 2
}
die() { echo "depth_run: $*" >&2; exit 2; }

task="" agent="" out="" frog="frog" repo="" work_parent="/tmp" agent_timeout=1800 keep=0
while [ $# -gt 0 ]; do
    case "$1" in
        --agent) [ $# -ge 2 ] || usage; agent="$2"; shift 2 ;;
        --out) [ $# -ge 2 ] || usage; out="$2"; shift 2 ;;
        --frog) [ $# -ge 2 ] || usage; frog="$2"; shift 2 ;;
        --repo) [ $# -ge 2 ] || usage; repo="$2"; shift 2 ;;
        --work-root) [ $# -ge 2 ] || usage; work_parent="$2"; shift 2 ;;
        --agent-timeout) [ $# -ge 2 ] || usage; agent_timeout="$2"; shift 2 ;;
        --keep) keep=1; shift ;;
        -h|--help) usage ;;
        -*) echo "depth_run: unknown option $1" >&2; usage ;;
        *) [ -z "$task" ] || usage; task="$1"; shift ;;
    esac
done
[ -n "$task" ] && [ -n "$agent" ] && [ -n "$out" ] || usage
case "$agent_timeout" in ''|*[!0-9]*) die "--agent-timeout needs a number of seconds" ;; esac

if command -v python3 >/dev/null 2>&1; then py=(python3 -I); elif command -v py >/dev/null 2>&1; then py=(py -I);
else die "python3 is needed"; fi

[ -d "$task" ] || die "no task folder: $task"
[ -f "$agent" ] || die "no agent script: $agent"
task=$(cd "$task" && pwd -P)
agent=$(cd "$(dirname "$agent")" && pwd -P)/$(basename "$agent")
script_dir=$(cd "$(dirname "$0")" && pwd -P)
if [ -z "$repo" ]; then
    repo=$(git -C "$script_dir" rev-parse --show-toplevel 2>/dev/null) || repo=$(cd "$script_dir/../../.." && pwd -P)
fi
[ -d "$repo" ] || die "no repository folder: $repo"
repo=$(cd "$repo" && pwd -P)
mkdir -p "$out" || die "cannot create $out"
out=$(cd "$out" && pwd -P)
[ -d "$work_parent" ] || die "no work root: $work_parent"

# The task: every field is required; the folders too.
"${py[@]}" - "$task" <<'PY' || exit 2
import json, os, sys
task = sys.argv[1]
path = os.path.join(task, "task.json")
try:
    with open(path, encoding="utf-8") as f:
        data = json.load(f)
except (OSError, ValueError) as e:
    sys.exit(f"depth_run: cannot read {path}: {e}")
for field, kind in (("id", str), ("area", str), ("statement", str), ("feature", str),
                    ("test_command", str), ("timeout_seconds", int)):
    if field not in data:
        sys.exit(f"depth_run: task.json: missing field '{field}'")
    if not isinstance(data[field], kind) or isinstance(data[field], bool) or data[field] in ("", 0):
        sys.exit(f"depth_run: task.json: field '{field}' must be a non-empty {kind.__name__}")
for folder in ("start", "tests", "reference", "wrong"):
    if not os.path.isdir(os.path.join(task, folder)):
        sys.exit(f"depth_run: task folder: missing folder '{folder}/'")
PY
field() { "${py[@]}" -c 'import json,sys; print(json.load(open(sys.argv[1], encoding="utf-8"))[sys.argv[2]])' "$task/task.json" "$1"; }
task_id=$(field id) test_command=$(field test_command) test_timeout=$(field timeout_seconds)

# The work root: scratch (the agent's folder), home and tmp (its empty setting), bin (frog), meta (ours).
work=$(mktemp -d "$work_parent/depth-run.XXXXXX") || die "cannot create a work folder in $work_parent"
work=$(cd "$work" && pwd -P)
cleanup() { [ "$keep" = 1 ] || rm -rf "$work"; }
trap cleanup EXIT
scratch="$work/scratch"
mkdir -p "$scratch" "$work/home" "$work/tmp" "$work/bin" "$work/meta"

inside() { case "$1/" in "$2"/*) return 0 ;; *) return 1 ;; esac; }
for watched in "$task" "$repo"; do
    inside "$work" "$watched" && die "the work folder $work is inside $watched; give --work-root elsewhere"
done
inside "$out" "$task" && die "--out must not be inside the task folder"
# An empty setting: no instruction file or agent folder in any parent of the scratch folder.
dir="$work"
while :; do
    for name in CLAUDE.md AGENTS.md .claude .codex; do
        [ -e "$dir/$name" ] && die "not an empty setting: $dir/$name is a parent of the scratch folder; give --work-root elsewhere"
    done
    [ "$dir" = "/" ] && break
    dir=$(dirname "$dir")
done

# frog for the agent and the tests: a wrapper on PATH, with ~ and relative paths resolved now, not under the new HOME.
eval "frog_words=($frog)" || die "cannot read --frog: $frog"
[ ${#frog_words[@]} -gt 0 ] || die "--frog is empty"
first=$(command -v "${frog_words[0]}") || die "--frog: ${frog_words[0]} not found"
frog_words[0]="$first"
for i in "${!frog_words[@]}"; do
    [ "$i" -gt 0 ] && [ -e "${frog_words[$i]}" ] && frog_words[$i]=$(cd "$(dirname "${frog_words[$i]}")" && pwd -P)/$(basename "${frog_words[$i]}")
done
{ echo '#!/bin/sh'; printf 'exec'; printf ' %q' "${frog_words[@]}"; echo ' "$@"'; } > "$work/bin/frog"
chmod +x "$work/bin/frog"

cp -R "$task/start/." "$scratch/" || die "cannot copy start/"
statement="$work/meta/statement.txt"
field statement > "$statement"
transcript="$out/transcript.txt"
: > "$transcript"

clean_env=(env -i "HOME=$work/home" "TMPDIR=$work/tmp" "PATH=$work/bin:$PATH" "LANG=C.UTF-8"
           "DOTNET_CLI_TELEMETRY_OPTOUT=1" "DOTNET_NOLOGO=1" "DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1")
[ -n "${DOTNET_ROOT:-}" ] && clean_env+=("DOTNET_ROOT=$DOTNET_ROOT")
# Credentials a real agent needs, passed only when set; never the author's config folders.
for name in ANTHROPIC_API_KEY CLAUDE_CODE_OAUTH_TOKEN; do
    [ -n "${!name:-}" ] && clean_env+=("$name=${!name}")
done

# Confinement: what exists in the task folder, the repository and the work root, apart from the agent's own
# folders (scratch, home, tmp) and ours (meta, out), before and after the agent.
snapshot() {
    "${py[@]}" - "$1" "$task" "$repo" "$work" -- "$scratch" "$work/home" "$work/tmp" "$work/meta" "$out" <<'PY'
import json, os, sys
dest = sys.argv[1]
split = sys.argv.index("--")
roots, skip = sys.argv[2:split], set(sys.argv[split + 1:])
seen = {}
for root in roots:
    for here, dirs, files in os.walk(root):
        dirs[:] = [d for d in dirs if d != ".git" and os.path.join(here, d) not in skip]
        for name in dirs + files:
            p = os.path.join(here, name)
            try:
                st = os.lstat(p)
            except OSError:
                continue
            seen[p] = [st.st_size if name in files else -1, st.st_mtime_ns if name in files else 0]
with open(dest, "w", encoding="utf-8") as f:
    json.dump(seen, f)
PY
}
snapshot "$work/meta/before.json" || die "cannot take the snapshot"

start_ns=$(date +%s%N)
(cd "$scratch" && timeout -k 10 "$agent_timeout" \
    "${clean_env[@]}" "DEPTH_TASK_DIR=$task" bash "$agent" "$scratch" "$statement" "$transcript") \
    > "$out/agent.log" 2>&1
agent_exit=$?
end_ns=$(date +%s%N)

snapshot "$work/meta/after.json" || die "cannot take the snapshot"
changes=$("${py[@]}" - "$work/meta/before.json" "$work/meta/after.json" <<'PY'
import json, sys
a = json.load(open(sys.argv[1], encoding="utf-8")); b = json.load(open(sys.argv[2], encoding="utf-8"))
for p in sorted(set(a) | set(b)):
    if p not in a: print("created", p)
    elif p not in b: print("removed", p)
    elif a[p] != b[p]: print("changed", p)
PY
)
if [ -z "$changes" ]; then confined=true; else
    confined=false
    echo "depth_run: not confined, the agent touched:" >&2
    echo "$changes" | head -20 >&2
fi

# The tests are laid over what the agent left, then run in the same empty setting.
cp -R "$task/tests/." "$scratch/" || die "cannot copy tests/"
(cd "$scratch" && timeout -k 10 "$test_timeout" "${clean_env[@]}" sh -c "$test_command") > "$out/test.log" 2>&1
test_exit=$?

report=$(tail -n 1 "$out/agent.log")
"${py[@]}" - "$out/result.json" "$task_id" "$agent" "$test_exit" "$agent_exit" "$confined" \
    "$start_ns" "$end_ns" "$report" <<'PY'
import json, re, sys
dest, task_id, agent, test_exit, agent_exit, confined, start, end, report = sys.argv[1:]
m = re.fullmatch(r"\s*tokens_in=(\d+) tokens_out=(\d+) rounds=(\d+)\s*", report)
result = {
    "task": task_id,
    "agent": agent,
    "passed": int(test_exit) == 0,
    "test_exit": int(test_exit),
    "agent_exit": int(agent_exit),
    "rounds": int(m.group(3)) if m else None,
    "tokens_in": int(m.group(1)) if m else None,
    "tokens_out": int(m.group(2)) if m else None,
    "seconds": round((int(end) - int(start)) / 1e9, 3),
    "confined": confined == "true",
}
with open(dest, "w", encoding="utf-8") as f:
    json.dump(result, f, indent=2)
    f.write("\n")
if not m:
    sys.exit("depth_run: the agent's last line is not 'tokens_in=<n> tokens_out=<n> rounds=<n>'")
PY
reported=$?
cat "$out/result.json"

[ "$confined" = true ] || exit 2
[ "$reported" = 0 ] || exit 2
[ "$test_exit" = 0 ] && exit 0
exit 1
