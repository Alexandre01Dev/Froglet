#!/usr/bin/env bash
# Checks what a newcomer meets at the first use of the frog written in Froglet: the steps build, screen-build-file
# (now a page: the build writes it), agent-instructions, agent-mcp-entry, ai-skills-content and mcp-check-fletx of
# first_use.sh (branch feat/evals, Tools/FrogletEvals/scripts/first_use.sh); and what makes the first use automatic
# for Claude Code: CLAUDE.md importing AGENTS.md (an existing one left as it is), the skill in .claude/skills too, the
# skill of `frog ai skills --user` (written under a throw-away HOME, never the real one), the line of `frog help` for an
# agent, `frog brief` from a folder with no project, and the `frog brief` line after a failed compilation that no
# AGENTS.md nor CLAUDE.md is above.
# The CLI runs hosted on the C# frog's IL tier, as the self-hosted frog cannot yet compile itself in time: the script
# assembles the CLI's sources (as assemble.ps1 does) into the work folder and calls Cli.Commands.runCli from one
# program per run, the MCP requests coming on the first one's standard input. The second run starts in a folder with
# no project. HOME and USERPROFILE of both runs are folders of the work folder.
#
#   Tools/FrogCliSelfHost/tests/FirstUse.sh <C# frog> <work folder>
#
# <C# frog>: Tools/FrogCli/bin/Debug/net10.0/frog (dotnet build Tools/FrogCli -c Debug). <work folder>: a new or
# empty folder; it keeps the assembled sources, the projects, run.log and noproject.log. Takes three to five minutes.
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
sed -i 's/^    capability process .*/&\n    capability env CC, CCMEL_CWD, FROG_CWD, FROGLET_CC, FROG_REPO_ROOT, HOME, INCLUDE, PWD, USERPROFILE, WINDIR, FROG_RUNTIME_GC_THRESHOLD\n    capability fs "\/"/' "$src/project.pad"

# ── the newcomer's folders ──
p=$work/projects
mkdir -p "$p/hello" "$p/screen/site" "$work/home" "$p/kept" "$p/kept2" "$p/told" "$p/loose" "$p/empty" "$work/home2/.frog/ai/text"
# Folders that already hold a CLAUDE.md of their own: it must stay byte for byte.
printf '# Mine\n\nUse tabs.\n' > "$p/kept/CLAUDE.md"
printf '# Mine\n\nUse tabs.\n' > "$p/kept2/CLAUDE.md"
printf '# Mine\n\nUse tabs.\n' > "$work/CLAUDE.orig"
# A file that does not compile, under an AGENTS.md and under nothing.
printf '# Told\n' > "$p/told/AGENTS.md"
printf 'var n: Int = "frog";\n' > "$p/told/bad.flet"
printf 'var n: Int = "frog";\n' > "$p/loose/bad.flet"
# The AI folder of the second run, only the page frog brief prints.
printf '# Froglet rules (fixture)\n\nWrite only the forms the examples show.\n' > "$work/home2/.frog/ai/text/froglet-rules.md"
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
    "new-kept|\"new\", \"$p/kept\""
    "ai-skills-kept|\"ai\", \"skills\", \"$p/kept2\""
    "check-told|\"check\", \"$p/told/bad.flet\""
    "check-loose|\"check\", \"$p/loose/bad.flet\""
    "mcp|\"mcp\""
)
# The second run, from a folder with no project.
calls2=(
    "help|\"help\""
    "brief|\"brief\""
    "ai-skills-user|\"ai\", \"skills\", \"--user\""
)
write_boot() { # <file> <call>...
    local file=$1; shift
    {
        echo 'import Cli.Commands.{runCli};'
        for c in "$@"; do
            echo "print(\"=== ${c%%|*}\");"
            echo "print(\"exit \${runCli([${c#*|}])}\");"
        done
    } > "$file"
}
write_boot "$src/first_use_boot.flet" "${calls[@]}"
write_boot "$src/noproject_boot.flet" "${calls2[@]}"
{
    echo '{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"first-use","version":"0"}}}'
    echo '{"jsonrpc":"2.0","method":"notifications/initialized"}'
    echo '{"jsonrpc":"2.0","id":2,"method":"tools/list"}'
    echo '{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"frog_check","arguments":{"path":"'"$p"'/screen/site/app.fletx"}}}'
    echo '{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"frog_check","arguments":{"path":"'"$p"'/screen/plain.fletx"}}}'
    echo '{"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"frog_check","arguments":{"path":"'"$p"'/hello"}}}'
    echo '{"jsonrpc":"2.0","id":6,"method":"tools/call","params":{"name":"frog_explain","arguments":{"code":"FLET1101"}}}'
} > "$work/mcp-in.jsonl"
(cd "$src" && FROG_CWD="$p/hello" FROG_REPO_ROOT="$root" USERPROFILE="$work/home" HOME="$work/home" \
    timeout 660 "$csfrog" run --il first_use_boot.flet < "$work/mcp-in.jsonl" > "$work/run.log" 2>&1)
echo "hosted run exited $? (log: $work/run.log)"
touch "$work/before-noproject"
(cd "$src" && FROG_CWD="$p/empty" FROG_REPO_ROOT="$root" USERPROFILE="$work/home2" HOME="$work/home2" \
    timeout 660 "$csfrog" run --il noproject_boot.flet < /dev/null > "$work/noproject.log" 2>&1)
echo "hosted run with no project exited $? (log: $work/noproject.log)"

# The output of one call, without the C# compiler's warnings about the CLI's own sources.
section() {
    awk -v s="=== $1" '$0 == s {f = 1; next} /^=== / {f = 0} f' "${log:-$work/run.log}" |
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
cskill=$p/hello/.claude/skills/froglet/SKILL.md
uskill=$work/home2/.claude/skills/froglet/SKILL.md
# A skill Claude Code accepts: "---", "name: froglet", "description: " as one plain YAML scalar (no ": " nor " #"
# in it) naming what a person types, "---".
front_matter() {
    [ "$(sed -n 1p "$1")" = "---" ] && [ "$(sed -n 2p "$1")" = "name: froglet" ] && [ "$(sed -n 4p "$1")" = "---" ] || return 1
    local d
    d=$(sed -n 3p "$1")
    case $d in "description: "?*) ;; *) return 1;; esac
    d=${d#description: }
    case $d in *": "*|*" #"*|*"\`"*) return 1;; esac
    for w in Froglet frog .flet .fletx .moss project.pad; do printf '%s' "$d" | grep -qF -- "$w" || return 1; done
}
help_line="help: Froglet's rules in one page: frog brief"
last_before_exit() { [ "$(section "$1" | grep -v '^exit ' | grep . | tail -n 1)" = "$2" ]; }
said_once() { [ "$(section "$1" | grep -cxF -- "$2")" -eq 1 ]; }
real_home=$HOME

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
check "claude-md: frog new writes CLAUDE.md holding the line @AGENTS.md" grep -qx '@AGENTS.md' "$p/hello/CLAUDE.md"
check "claude-md: and one sentence saying why it is there" grep -q 'Claude Code' "$p/hello/CLAUDE.md"
check "claude-md: frog new says it wrote CLAUDE.md" has new "wrote CLAUDE.md"
check "claude-md: frog ai skills keeps the CLAUDE.md that imports AGENTS.md" has ai-skills "kept CLAUDE.md (it imports AGENTS.md)"
check "claude-md: an existing CLAUDE.md is the same byte for byte after frog new" cmp "$work/CLAUDE.orig" "$p/kept/CLAUDE.md"
check "claude-md: and frog new says the line to add" has new-kept "add the line @AGENTS.md"
check "claude-md: an existing CLAUDE.md is the same byte for byte after frog ai skills" cmp "$work/CLAUDE.orig" "$p/kept2/CLAUDE.md"
check "claude-md: and frog ai skills says the line to add" has ai-skills-kept "add the line @AGENTS.md"
check "claude-md: frog ai skills still writes AGENTS.md beside it" test -f "$p/kept2/AGENTS.md"
check "skill: frog ai skills writes .claude/skills/froglet/SKILL.md" test -f "$cskill"
check "skill: the same text as .agents/skills/froglet/SKILL.md" cmp "$skill" "$cskill"
check "skill: its front matter is valid for Claude Code (name, description in a person's words)" front_matter "$cskill"
check "skill: it says what to do in a folder with no project.pad" grep -qF 'frog new <name>' "$cskill"
check "brief-hint: a failed check under an AGENTS.md does not add the frog brief line" lacks check-told "$help_line"
check "brief-hint: a failed check under no AGENTS.md nor CLAUDE.md ends with it" last_before_exit check-loose "$help_line"
check "brief-hint: said once" said_once check-loose "$help_line"
check "brief-hint: a failed build of screens says it once too" said_once build-broken "$help_line"
check "brief-hint: a check that passes does not say it" lacks check-plain "$help_line"
log=$work/noproject.log
check "help: a line for an agent near the top" test "$(section help | head -n 4 | grep -c '^AI agent: run frog brief before writing Froglet')" -eq 1
check "help: names ai skills --user" has help "ai skills [folder] [--user]"
check "brief: from a folder with no project, the rules page" has brief "# Froglet rules (fixture)"
check "brief: exits 0" exits brief 0
check "ai skills --user: exits 0" exits ai-skills-user 0
check "ai skills --user: writes ~/.claude/skills/froglet/SKILL.md under the throw-away HOME" test -f "$uskill"
check "ai skills --user: the same skill as the project's" cmp "$skill" "$uskill"
check "ai skills --user: says the full path it wrote" has ai-skills-user "wrote $uskill"
check "ai skills --user: says how to remove it" has ai-skills-user "To remove it: rm -r '$work/home2/.claude/skills/froglet'"
check "ai skills --user: nothing else written in the home folder than the skill and its .frog-generated record" test "$(find "$work/home2" -type f -newer "$work/before-noproject" | wc -l)" -eq 2
check "ai skills --user: nothing written in the folder it ran from" test -z "$(ls -A "$p/empty")"
check "ai skills --user: the real ~/.claude/skills/froglet does not exist" test ! -e "$real_home/.claude/skills/froglet"
echo "$((total - failed)) of $total checks pass"
[ "$failed" -eq 0 ]
