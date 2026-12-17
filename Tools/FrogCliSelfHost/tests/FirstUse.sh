#!/usr/bin/env bash
# Checks what a newcomer meets at the first use of the frog written in Froglet: the steps build, screen-build-file
# (now a page: the build writes it), agent-instructions, agent-mcp-entry, ai-skills-content and mcp-check-fletx of
# first_use.sh (branch feat/evals, Tools/FrogletEvals/scripts/first_use.sh).
# The CLI runs hosted on the C# frog's IL tier, as the self-hosted frog cannot yet compile itself in time: the script
# assembles the CLI's sources (as assemble.ps1 does) into the work folder and calls Cli.Commands.runCli from one
# program, the MCP requests coming on its standard input.
#
#   Tools/FrogCliSelfHost/tests/FirstUse.sh <C# frog> <work folder>
#
# <C# frog>: Tools/FrogCli/bin/Debug/net10.0/frog (dotnet build Tools/FrogCli -c Debug). <work folder>: a new or
# empty folder; it keeps the assembled sources, the projects and run.log. Takes two to four minutes.
# Exit 0 when every check passes.
set -u
csfrog=$(cd "$(dirname "${1:?usage: FirstUse.sh <C# frog> <work folder>}")" && pwd)/$(basename "$1")
work=${2:?usage: FirstUse.sh <C# frog> <work folder>}
root=$(cd "$(dirname "$0")/../../.." && pwd)
mkdir -p "$work"
work=$(cd "$work" && pwd)
if [ -n "$(ls -A "$work" 2>/dev/null)" ]; then
    echo "FirstUse.sh: $work is not empty" >&2
    exit 2
fi

# ── the CLI's sources, assembled as Tools/FrogCliSelfHost/assemble.ps1 does ──
src=$work/src
mkdir -p "$src/Ccmel" "$src/Llvm/Bytecode" "$src/Llvm/Ir"
for d in "$root"/Tools/FletSelfHost/*/; do
    case $(basename "$d") in build|bin|obj) ;; *) cp -R "$d" "$src/" ;; esac
done
cp "$root"/Tools/FletSelfHost/CompileDriver.flet "$root"/Tools/FletSelfHost/Driver.flet "$src/"
cp "$root"/Tools/Ccmel/src/Ccmel/ByteSink.flet "$root"/Tools/Ccmel/src/Ccmel/BytecodeWriter.flet "$src/Ccmel/"
cp "$root"/Tools/Ccmel/src/Host/Numbers.flet "$src/Host/"
for f in Bytecode/ByteSource.flet Bytecode/Module.flet Bytecode/OpCode.flet Ir/FullEmitter.flet; do
    sed -e 's/import Bytecode\./import Llvm.Bytecode./g' -e 's/import Ir\./import Llvm.Ir./g' \
        "$root/Tools/FletLlvm/$f" > "$src/Llvm/$f"
done
cp -R "$root"/Tools/FrogCliSelfHost/src/* "$src/"
rm -f "$src/Bench.flet"
# Hosted, the CLI reads FROG_CWD and the whole disk: the capabilities the native frog does not ask for.
sed -i 's/^    capability process .*/&\n    capability env CC, CCMEL_CWD, FROG_CWD, FROGLET_CC, FROG_REPO_ROOT, HOME, INCLUDE, PWD, USERPROFILE, WINDIR\n    capability fs "\/"/' "$src/project.pad"

# ── the newcomer's folders ──
p=$work/projects
mkdir -p "$p/hello" "$p/screen/site" "$work/home"
cat > "$p/screen/site/app.fletx" <<'EOF'
include std.dom;
include "app.moss" as s;

export fun App(): Node {
    return <div class={s.card}>
        <span class={s.item}>Plain</span>
    </div>;
}
EOF
cat > "$p/screen/site/app.moss" <<'EOF'
tokens {
    color.text: #1b2130
}

style card {
    padding: 12px
}

style item {
    color: color.text
}
EOF
cat > "$p/screen/plain.fletx" <<'EOF'
include std.dom;

export fun App(): Node {
    return <div>Plain</div>;
}
EOF
mkdir -p "$p/screen/broken"
cat > "$p/screen/broken/app.fletx" <<'EOF'
include std.dom;

export fun App(): Node {
    return <div>{missing}</div>;
}
EOF

# ── one program: each call prints "=== <name>", then the CLI's output, then "exit <code>" ──
calls=(
    "new|\"new\", \"$p/hello\""
    "build|\"build\""
    "check-plain|\"check\", \"$p/screen/plain.fletx\""
    "check-moss|\"check\", \"$p/screen/site/app.fletx\""
    "build-file|\"build\", \"--target\", \"web\", \"$p/screen/site/app.fletx\", \"-o\", \"$p/screen/web-file\""
    "build-folder|\"build\", \"--target\", \"web\", \"$p/screen/site\", \"-o\", \"$p/screen/web\""
    "build-broken|\"build\", \"--target\", \"web\", \"$p/screen/broken\", \"-o\", \"$p/screen/web-broken\""
    "ai-skills|\"ai\", \"skills\""
    "new-ui|\"new\", \"$p/windowed\", \"--ui\""
    "doctor|\"doctor\""
    "mcp|\"mcp\""
)
boot=$src/first_use_boot.flet
{
    echo 'import Cli.Commands.{runCli};'
    for c in "${calls[@]}"; do
        echo "print(\"=== ${c%%|*}\");"
        echo "print(\"exit \${runCli([${c#*|}])}\");"
    done
} > "$boot"
{
    echo '{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"first-use","version":"0"}}}'
    echo '{"jsonrpc":"2.0","method":"notifications/initialized"}'
    echo '{"jsonrpc":"2.0","id":2,"method":"tools/list"}'
    echo '{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"frog_check","arguments":{"path":"'"$p"'/screen/site/app.fletx"}}}'
    echo '{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"frog_check","arguments":{"path":"'"$p"'/screen/plain.fletx"}}}'
    echo '{"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"frog_check","arguments":{"path":"'"$p"'/hello"}}}'
    echo '{"jsonrpc":"2.0","id":6,"method":"tools/call","params":{"name":"frog_explain","arguments":{"code":"FLET1101"}}}'
} > "$work/mcp-in.jsonl"
(cd "$src" && FROG_CWD="$p/hello" FROG_REPO_ROOT="$root" USERPROFILE="$work/home" \
    timeout 660 "$csfrog" run --il first_use_boot.flet < "$work/mcp-in.jsonl" > "$work/run.log" 2>&1)
echo "hosted run exited $? (log: $work/run.log)"

# The output of one call, without the C# compiler's warnings about the CLI's own sources.
section() {
    awk -v s="=== $1" '$0 == s {f = 1; next} /^=== / {f = 0} f' "$work/run.log" |
        awk '/^warning FLET[0-9]+: /{skip=1; next} skip && (/^ *-->/ || /^ *[0-9]* *\|/ || /^$/){next} {skip=0; print}'
}
total=0
failed=0
check() { # <name> <condition as a command…>
    local name=$1; shift
    total=$((total + 1))
    if "$@" >/dev/null 2>&1; then echo "ok   $name"; else echo "FAIL $name"; failed=$((failed + 1)); fi
}
has() { section "$1" | grep -qF -- "$2"; }
lacks() { ! section "$1" | grep -qF -- "$2"; }
exits() { section "$1" | grep -qx "exit $2"; }
mcp() { section mcp | grep "\"id\":$1," | grep -qF -- "$2"; }
skill=$p/hello/.agents/skills/froglet/SKILL.md

check "new: writes AGENTS.md naming Froglet and ~/.frog/ai" grep -q '~/.frog/ai/text/froglet-rules.md' "$p/hello/AGENTS.md"
check "new: AGENTS.md names .fletx and .moss" grep -q '`.fletx` screens' "$p/hello/AGENTS.md"
check "new: AGENTS.md is short (under 60 lines)" test "$(wc -l < "$p/hello/AGENTS.md")" -lt 60
check "new: writes .mcp.json with the froglet stdio entry" grep -qF '"froglet": { "type": "stdio", "command": "frog", "args": ["mcp"] }' "$p/hello/.mcp.json"
check "new: exits 0" exits new 0
check "build: a bare frog build in the new project exits 0" exits build 0
check "build: it built the project's native program" test -x "$p/hello/build/hello"
check "check: frog check takes a .fletx file" exits check-plain 0
check "check: a .fletx including a .moss checks (MOSS in Froglet)" exits check-moss 0
check "screen-build-file: frog build --target web app.fletx exits 0" exits build-file 0
check "screen-build-file: it says where the page is" has build-file "Built the screens for the web: $p/screen/web-file"
check "screen-build-file: the page, its module, its runtime and its CSS are there" test -f "$p/screen/web-file/app.html" -a -f "$p/screen/web-file/app.js" -a -f "$p/screen/web-file/froglet-vm.js" -a -f "$p/screen/web-file/app.css"
check "screen-build-folder: frog build --target web <folder> exits 0" exits build-folder 0
check "screen-build-folder: the page and its files are in -o" test -f "$p/screen/web/app.html" -a -f "$p/screen/web/app.js" -a -f "$p/screen/web/froglet-vm.js" -a -f "$p/screen/web/app.css"
check "screen-build-broken: a screen with a compile error exits 1" exits build-broken 1
check "screen-build-broken: no half result on disk" test ! -e "$p/screen/web-broken"
check "ai skills: exits 0" exits ai-skills 0
check "ai-skills-content: the skill names .fletx" grep -qi 'fletx' "$skill"
check "ai-skills-content: the skill names MOSS" grep -qi 'moss' "$skill"
check "ai-skills-content: the skill names the path of the text and examples" grep -qiE '(\.frog|share|/docs?/|https?://)[^ ]*(book|guide|spec|examples?|docs?)' "$skill"
check "ai-skills-content: an entry agents load (AGENTS.md)" test -f "$p/hello/AGENTS.md"
check "new --ui: writes ui/app.fletx and ui/app.moss" test -f "$p/windowed/ui/app.fletx" -a -f "$p/windowed/ui/app.moss"
check "doctor: says in one line what MOSS does here" has doctor "moss:      checks"
check "mcp: initialize answers" mcp 1 '"protocolVersion":"2025-06-18"'
check "mcp: tools/list names frog_check" mcp 2 '"name":"frog_check"'
check "mcp-check-fletx: frog_check takes the screen (isError false)" mcp 3 '"isError":false'
check "mcp-check-fletx: and the screen with its style is ok" mcp 3 '\"ok\":true'
check "mcp-check-fletx: a .fletx without a style checks ok" mcp 4 '\"ok\":true'
check "mcp: frog_check of the project folder is ok" mcp 5 '\"ok\":true'
check "mcp: frog_explain answers" mcp 6 '"isError":false'
check "mcp: the notification got no answer" test "$(section mcp | grep -c '"jsonrpc"')" -eq 6
echo "$((total - failed)) of $total checks pass"
[ "$failed" -eq 0 ]
