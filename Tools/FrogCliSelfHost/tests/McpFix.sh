#!/usr/bin/env bash
# Checks the MCP tool frog_fix of the frog written in Froglet (Tools/FrogCliSelfHost/src/Cli/Mcp.flet, `frog mcp`):
# tools/list names it; without apply it previews the certain repair and writes nothing (the contract of the C#
# server's frog_fix, Docs/froglet/security.md); apply: true writes the file, which then compiles; bytecode: true
# repairs for the bytecode backend (FletVm); a file that compiles is left as it is; a path that does not exist is an
# error. JSON-RPC lines are sent to `frog mcp` on its standard input.
#
#   Tools/FrogCliSelfHost/tests/McpFix.sh <native frog> <work folder>
#
# <native frog>: a frog built from Tools/FrogCliSelfHost (selfcompile.sh's frog-next). One `FAIL` line per failing
# check, then `N of M checks passed`; exit 0 when all do.
set -u
frog=${1:?usage: McpFix.sh <native frog> <work folder>}
work=${2:?usage: McpFix.sh <native frog> <work folder>}
root=$(cd "$(dirname "$0")/../../.." && pwd)
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
mkdir -p "$work/home" "$work/p"
work=$(cd "$work" && pwd)
export FROG_REPO_ROOT=$root HOME=$work/home
p=$work/p
cat > "$p/project.pad" <<'PAD'
project mcpfix {
    include std
    startup = "join.flet"
}
PAD
cat > "$p/join.flet" <<'FLET'
fun label(items: List<Int>): String {
    var count = 0;
    for (item in items) {
        count += item;
    }
    return "count: " + count;
}
print(label([1, 2]));
FLET
cp "$p/join.flet" "$p/dry.flet"
cat > "$p/index.flet" <<'FLET'
fun initial(name: String): String {
    return name[0];
}
print(initial("frog"));
FLET
cat > "$p/clean.flet" <<'FLET'
print("frog");
FLET
cp "$p/dry.flet" "$work/dry.before"
cp "$p/clean.flet" "$work/clean.before"
# Git Bash converts command arguments, but not absolute paths in JSON input.
request_path=$p
case "$(uname -s)" in MINGW*|MSYS*|CYGWIN*) request_path=$(cygpath -m "$p") ;; esac

{
    echo '{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"mcp-fix","version":"0"}}}'
    echo '{"jsonrpc":"2.0","method":"notifications/initialized"}'
    echo '{"jsonrpc":"2.0","id":2,"method":"tools/list"}'
    echo '{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"frog_fix","arguments":{"path":"'"$request_path"'/dry.flet"}}}'
    echo '{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"frog_fix","arguments":{"path":"'"$request_path"'/join.flet","apply":true}}}'
    echo '{"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"frog_fix","arguments":{"path":"'"$request_path"'/index.flet","bytecode":true,"apply":true}}}'
    echo '{"jsonrpc":"2.0","id":6,"method":"tools/call","params":{"name":"frog_fix","arguments":{"path":"'"$request_path"'/clean.flet","apply":true}}}'
    echo '{"jsonrpc":"2.0","id":7,"method":"tools/call","params":{"name":"frog_fix","arguments":{"path":"'"$request_path"'/missing.flet"}}}'
} > "$work/mcp-in.jsonl"
(cd "$p" && timeout 300 "$frog" mcp < "$work/mcp-in.jsonl" > "$work/mcp-out.jsonl" 2> "$work/mcp-err.log")
echo "frog mcp exited $?"
passed=0; total=0
check() { # check <description> <command...>
    local name=$1; shift
    total=$((total + 1))
    if "$@"; then passed=$((passed + 1)); echo "ok   $name"; else echo "FAIL $name"; fi
}
answer() { grep "\"id\":$1," "$work/mcp-out.jsonl"; }
has() { answer "$1" | grep -qF -- "$2"; }
compiles() { "$frog" check --no-fix "$@" > /dev/null 2>&1; }
check "tools/list names frog_fix" has 2 '"name":"frog_fix"'
check "preview: one certain repair reported" has 3 '\"certain\":1'
check "preview: the repair's new line is shown" has 3 'count: ${count}'
check "preview: says nothing was written" has 3 '\"written\":false'
check "preview: nothing written" cmp -s "$p/dry.flet" "$work/dry.before"
check "apply: one repair written" has 4 '\"certain\":1,'
check "apply: the file holds the repair" grep -qF 'return "count: ${count}";' "$p/join.flet"
check "apply: the file now compiles" compiles "$p/join.flet"
check "bytecode: the String index is repaired" grep -qF 'return name.substring(0, 1);' "$p/index.flet"
check "bytecode: and compiles for FletVm" compiles --bytecode "$p/index.flet"
check "clean: ok and nothing applied" has 6 '\"certain\":0'
check "clean: left byte for byte" cmp -s "$p/clean.flet" "$work/clean.before"
check "missing path: an error" has 7 '"isError":true'
echo "$passed of $total checks passed"
[ "$passed" -eq "$total" ]
