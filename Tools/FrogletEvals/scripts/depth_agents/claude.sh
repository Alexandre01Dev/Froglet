#!/usr/bin/env bash
# claude.sh: starts a real tool-using agent (Claude Code, non-interactive) for depth_run.sh.
# IT CALLS A MODEL. Rule R5 of DESIGN-AI-FIRST.md: a run needs the author's yes with its size named. It refuses to
# start without --yes-call-a-model, so that no one starts it by passing the script name alone.
#
#   claude.sh --yes-call-a-model [--model <id>] [--effort <level>] <scratch dir> <statement file> <transcript file>
#
# depth_run.sh passes only the last three arguments, so the flags are given by a two-line wrapper that is the
# --agent of the run (see depth/README.md). Defaults: claude-haiku-5-5 at low effort.
# depth_run.sh gives it a fresh HOME: the login comes from ANTHROPIC_API_KEY or CLAUDE_CODE_OAUTH_TOKEN, the only
# credentials depth_run.sh passes on.
# The transcript is Claude Code's stream-json; the last line printed is tokens_in=… tokens_out=… rounds=….
set -eu

yes=0 model="claude-haiku-5-5" effort="low"
while [ $# -gt 0 ]; do
    case "$1" in
        --yes-call-a-model) yes=1; shift ;;
        --model) model="$2"; shift 2 ;;
        --effort) effort="$2"; shift 2 ;;
        --) shift; break ;;
        -*) echo "claude.sh: unknown option $1" >&2; exit 2 ;;
        *) break ;;
    esac
done
if [ "$yes" != 1 ]; then
    echo "claude.sh: refusing to start: this calls a model; pass --yes-call-a-model once the author said yes" >&2
    exit 2
fi
[ $# -eq 3 ] || { echo "usage: claude.sh --yes-call-a-model [--model <id>] [--effort <level>] <scratch> <statement> <transcript>" >&2; exit 2; }
scratch=$1 statement=$2 transcript=$3
command -v claude >/dev/null || { echo "claude.sh: claude is not on PATH" >&2; exit 2; }
command -v python3 >/dev/null || { echo "claude.sh: python3 is needed" >&2; exit 2; }

# The agent must not learn where the task, its tests or its reference are.
unset DEPTH_TASK_DIR

prompt="$(cat "$statement")

Work only in the current folder, a Froglet project. The command frog is on PATH: frog check, frog run and frog test."

cd "$scratch"
# No user, project or local settings, no MCP server, no saved session: the empty setting of rule R3's guard.
# --tools names the only tools the agent has; without it every built-in tool stays offered (web, schedules,
# sub-agents), as the first run of 2026-12-17 showed.
claude --print "$prompt" \
    --model "$model" --effort "$effort" \
    --output-format stream-json --verbose \
    --setting-sources "" --strict-mcp-config --no-session-persistence \
    --permission-mode acceptEdits \
    --tools "Bash,Read,Write,Edit,Glob,Grep" \
    --allowedTools "Bash Read Write Edit Glob Grep" \
    > "$transcript" 2> "$transcript.stderr" || true
cat "$transcript.stderr" >&2 2>/dev/null; rm -f "$transcript.stderr"

# Tokens and rounds from the final result message; rounds fall back to the assistant messages counted.
python3 -I - "$transcript" "$model" "$effort" <<'PY'
import json, sys
path, model, effort = sys.argv[1:]
tokens_in = tokens_out = rounds = assistant = 0
version = None
with open(path, encoding="utf-8", errors="replace") as f:
    for line in f:
        try:
            m = json.loads(line)
        except ValueError:
            continue
        if m.get("type") == "system" and m.get("subtype") == "init":
            version = m.get("claude_code_version") or m.get("version")
        if m.get("type") == "assistant":
            assistant += 1
        if m.get("type") == "result":
            u = m.get("usage") or {}
            tokens_in = (u.get("input_tokens", 0) + u.get("cache_creation_input_tokens", 0)
                         + u.get("cache_read_input_tokens", 0))
            tokens_out = u.get("output_tokens", 0)
            rounds = m.get("num_turns") or 0
print(f"model={model} effort={effort} claude_code={version}")
print(f"tokens_in={tokens_in} tokens_out={tokens_out} rounds={rounds or assistant}")
PY
