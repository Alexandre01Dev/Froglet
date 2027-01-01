#!/usr/bin/env bash
# The checks of DESIGN-ZERO-CONFIG.md in the frog written in Froglet, with a native frog and a throw-away HOME:
# - `frog new` writes .claude/settings.json (the hook `frog fix --hook`, FROG_FORMAT=agent) beside AGENTS.md, CLAUDE.md
#   and .mcp.json; `--no-agent-files` writes none of them; an existing .claude/settings.json is kept;
# - `frog new <name> --template lilyframe` makes a site whose bare `frog build`, `frog check` and `frog run` work;
# - `frog fix --hook` with the JSON Claude Code sends: a Rust form is reported, a trap repaired, other files ignored,
#   a style checked through its screen, input that is not JSON refused;
# - `frog build` of a broken screen prints the agent format under FROG_FORMAT=agent, a `fix:` line, and changes nothing.
#
#   Tools/FrogCliSelfHost/tests/ZeroConfig.sh <native frog> <work folder>
#
# One `ok` or `FAIL` line per check, then `ZeroConfig.sh: N of M checks pass`. Exit 0 when every check passes.
set -u
usage="usage: ZeroConfig.sh <native frog> <work folder>"
frog=$(cd "$(dirname "${1:?$usage}")" && pwd)/$(basename "$1")
work=${2:?$usage}
root=$(cd "$(dirname "$0")/../../.." && pwd)
mkdir -p "$work"
work=$(cd "$work" && pwd)
if [ -n "$(ls -A "$work" 2>/dev/null)" ]; then
    echo "ZeroConfig.sh: $work is not empty" >&2
    exit 2
fi
home="$work/home"
mkdir -p "$home" "$work/p"
sh "$root/installer/ai/assemble.sh" "$root" "$work/ai" > /dev/null
pass=0
total=0
ok() { total=$((total + 1)); pass=$((pass + 1)); echo "ok $1"; }
bad() { total=$((total + 1)); echo "FAIL $1: $2"; }
check() {
    local name=$1 why=$2
    shift 2
    if "$@" >/dev/null 2>&1; then ok "$name"; else bad "$name" "$why"; fi
}
# f <folder> <args...>: frog under a new account's environment, the AI folder of this checkout.
f() {
    local dir=$1
    shift
    (cd "$dir" && env -i HOME="$home" USERPROFILE="$home" PATH=/usr/local/bin:/usr/bin:/bin LANG=C.UTF-8 \
        FROG_AI_HOME="$work/ai" ${FROG_FORMAT:+FROG_FORMAT=$FROG_FORMAT} "$frog" "$@")
}
json_field() { # json_field <file> <reason|context>
    node -e 'const t=require("fs").readFileSync(process.argv[1],"utf8").trim(); if(!t) process.exit(0); const j=JSON.parse(t); console.log(process.argv[2]==="reason" ? (j.reason||"") : ((j.hookSpecificOutput||{}).additionalContext||""))' "$1" "$2"
}
hook() { # hook <project> <file> <name>: frog fix --hook with the JSON of a Write of <file>
    node -e 'console.log(JSON.stringify({session_id:"t",transcript_path:"/dev/null",cwd:process.argv[1],hook_event_name:"PostToolUse",tool_name:"Write",tool_input:{file_path:process.argv[2],content:""},tool_response:{filePath:process.argv[2],success:true}}))' "$1" "$2" > "$work/$3.in"
    f "$1" fix --hook < "$work/$3.in" > "$work/$3.out" 2> "$work/$3.err"
    echo $? > "$work/$3.code"
}

# frog new and its agent files.
f "$work/p" new demo > "$work/new.log" 2>&1
check new-settings "frog new wrote no .claude/settings.json: $(cat "$work/new.log")" test -f "$work/p/demo/.claude/settings.json"
check new-settings-said "frog new did not say it wrote .claude/settings.json" grep -q "wrote .claude/settings.json" "$work/new.log"
check settings-hook "settings.json does not run frog fix --hook on Write|Edit" bash -c "grep -q '\"command\": \"frog fix --hook\"' '$work/p/demo/.claude/settings.json' && grep -q '\"matcher\": \"Write|Edit|MultiEdit\"' '$work/p/demo/.claude/settings.json'"
check settings-json "settings.json is not JSON" node -e 'JSON.parse(require("fs").readFileSync(process.argv[1],"utf8"))' "$work/p/demo/.claude/settings.json"
check settings-format "settings.json does not set FROG_FORMAT=agent" grep -q '"FROG_FORMAT": "agent"' "$work/p/demo/.claude/settings.json"
check new-template "frog new did not write the program, its module and its test: $(ls -A "$work/p/demo" | tr '\n' ' ')" test -f "$work/p/demo/main.flet" -a -f "$work/p/demo/greeting.flet" -a -f "$work/p/demo/greeting_test.flet"
check new-others "AGENTS.md, CLAUDE.md or .mcp.json missing" test -f "$work/p/demo/AGENTS.md" -a -f "$work/p/demo/CLAUDE.md" -a -f "$work/p/demo/.mcp.json"
check agents-hook-line "AGENTS.md does not name the hook" grep -q "frog fix --hook" "$work/p/demo/AGENTS.md"
f "$work/p" new bare --no-agent-files > "$work/bare.log" 2>&1
check no-agent-files "--no-agent-files wrote an agent file: $(ls -A "$work/p/bare" | tr '\n' ' ')" \
    bash -c "cd '$work/p/bare' && [ ! -e AGENTS.md ] && [ ! -e CLAUDE.md ] && [ ! -e .mcp.json ] && [ ! -e .claude ] && [ -f project.pad ] && [ -f greeting_test.flet ]"
f "$work/p" new kind --kind app > "$work/kind.log" 2>&1
check kind-no-agent-files "--kind wrote an agent file: $(ls -A "$work/p/kind" | tr '\n' ' ')" \
    bash -c "[ -f '$work/p/kind/greeting.flet' ] && [ ! -e '$work/p/kind/AGENTS.md' ] && [ ! -e '$work/p/kind/.claude' ]"
mkdir -p "$work/p/keep/.claude"
printf '{ "permissions": {} }\n' > "$work/p/keep/.claude/settings.json"
# (`frog new` refuses a folder that holds something: `frog init` is for those.)
f "$work/p/keep" init > "$work/keep.log" 2>&1
check settings-kept "an existing settings.json was changed or not said: $(grep settings "$work/keep.log")" \
    bash -c "grep -q 'kept .claude/settings.json: add' '$work/keep.log' && [ \"\$(cat '$work/p/keep/.claude/settings.json')\" = '{ \"permissions\": {} }' ]"

# The LilyFrame template: a site.
f "$work/p" new site --template lilyframe > "$work/site-new.log" 2>&1
site="$work/p/site"
check template "frog new --template lilyframe failed: $(head -3 "$work/site-new.log" | tr '\n' ' ')" test -f "$site/ui/app.fletx" -a -f "$site/ui/app.moss" -a -f "$site/.claude/settings.json"
check template-site-key "project.pad has no site key" grep -q 'site *= *"ui"' "$site/project.pad"
f "$site" build > "$work/site-build.log" 2>&1
check site-build "bare frog build of the site failed: $(tail -3 "$work/site-build.log" | tr '\n' ' ')" test -f "$site/build/web/app.html" -a -f "$site/build/web/app.css" -a -f "$site/build/web/app.js"
f "$site" check > "$work/site-check.log" 2>&1
check site-check "bare frog check of the site: $(tail -3 "$work/site-check.log" | tr '\n' ' ')" grep -q "^OK 1 screen of ui" "$work/site-check.log"
f "$site" run > "$work/site-run.log" 2>&1
check site-run "bare frog run of the site does not name the page: $(tail -2 "$work/site-run.log" | tr '\n' ' ')" grep -q "^Open .*build/web/app.html" "$work/site-run.log"
f "$work/p" new site2 --template lilyframe --no-agent-files > "$work/site2.log" 2>&1
check template-no-agent-files "--no-agent-files with --template wrote an agent file" \
    bash -c "[ -f '$work/p/site2/project.pad' ] && [ ! -e '$work/p/site2/AGENTS.md' ] && [ ! -e '$work/p/site2/.claude' ] && [ ! -e '$work/p/site2/.mcp.json' ]"

# change <file> <text> <by>: its first place (BSD sed has no -i without a suffix, and no 0,/x/).
change() {
    node -e 'const fs = require("fs"), [file, text, by] = process.argv.slice(1); fs.writeFileSync(file, fs.readFileSync(file, "utf8").replace(text, () => by));' "$@"
}

# The hook.
mkdir -p "$site/tools"
printf 'fn main() { println!("hi"); }\n' > "$site/tools/rust.flet"
hook "$site" "$site/tools/rust.flet" rust
check hook-rust "the Rust form is not reported in reason with decision block: $(head -c 300 "$work/rust.out")" \
    bash -c "[ \$(cat '$work/rust.code') -eq 0 ] && grep -q '\"decision\":\"block\"' '$work/rust.out' && json_reason=\$(node -e 'console.log(JSON.parse(require(\"fs\").readFileSync(process.argv[1],\"utf8\")).reason)' '$work/rust.out') && echo \"\$json_reason\" | grep -q 'tools/rust.flet:1:4 FLET1101'"
check hook-rust-untouched "the Rust file was changed" grep -qx 'fn main() { println!("hi"); }' "$site/tools/rust.flet"
printf 'fun main(): Int {\n    let total = 3;\n    var items = [1, 2];\n    print(items.size());\n    console.log("total");\n    return 0;\n}\n' > "$site/tools/trap.flet"
hook "$site" "$site/tools/trap.flet" trap
json_field "$work/trap.out" context > "$work/trap.txt"
check hook-trap "the traps were not repaired: $(cat "$site/tools/trap.flet" | tr '\n' ' ')" \
    bash -c "grep -q 'var total = 3;' '$site/tools/trap.flet' && grep -q 'items.length' '$site/tools/trap.flet' && grep -q 'print(\"total\")' '$site/tools/trap.flet'"
check hook-trap-answer "the answer does not list the repairs, say it rewrote the file, and that it compiles: $(head -3 "$work/trap.txt" | tr '\n' ' ')" \
    bash -c "grep -q '^fixed tools/trap.flet:2 FLET1214' '$work/trap.txt' && grep -q 'rewrote tools/trap.flet' '$work/trap.txt' && grep -q 'tools/trap.flet compiles now' '$work/trap.txt'"
cp "$site/tools/trap.flet" "$work/trap.after"
hook "$site" "$site/tools/trap.flet" trap2
check hook-clean "a file that compiles gave output: $(cat "$work/trap2.out")" bash -c "[ ! -s '$work/trap2.out' ] && [ \$(cat '$work/trap2.code') -eq 0 ] && cmp -s '$site/tools/trap.flet' '$work/trap.after'"
printf '{"cwd":"%s","hook_event_name":"PostToolUse","tool_name":"Edit","tool_input":{"file_path":"tools/rust.flet","old_string":"a","new_string":"b"}}\n' "$site" > "$work/rel.in"
f "$site/ui" fix --hook < "$work/rel.in" > "$work/rel.out" 2>&1
check hook-relative "a path relative to cwd was not found: $(head -c 200 "$work/rel.out")" grep -q 'FLET1101' "$work/rel.out"
hook "$site" "$site/README.md" readme
check hook-other "a README.md edit gave output or failed" bash -c "[ ! -s '$work/readme.out' ] && [ \$(cat '$work/readme.code') -eq 0 ]"
mkdir -p "$site/node_modules/x"
printf 'fn x() {}\n' > "$site/node_modules/x/a.flet"
hook "$site" "$site/node_modules/x/a.flet" nm
check hook-node-modules "a file under node_modules was acted on" bash -c "[ ! -s '$work/nm.out' ]"
cp "$site/ui/app.moss" "$work/app.moss"
change "$site/ui/app.moss" font-size font-siz
hook "$site" "$site/ui/app.moss" moss
check hook-moss "a style mistake is not reported through its screen: $(json_field "$work/moss.out" reason | head -3 | tr '\n' ' ')" \
    bash -c "node -e 'console.log(JSON.parse(require(\"fs\").readFileSync(process.argv[1],\"utf8\")).reason||\"\")' '$work/moss.out' | grep -q '^ui/app.moss:[0-9]*:[0-9]* LF'"
cp "$work/app.moss" "$site/ui/app.moss"
printf 'not json\n' | f "$site" fix --hook > "$work/nojson.out" 2>&1
code=$?
check hook-not-json "input that is not JSON was not refused in one line (exit $code)" bash -c "[ $code -eq 1 ] && grep -q 'not the JSON of a Claude Code hook' '$work/nojson.out'"
rm -rf "$site/tools" "$site/node_modules"

# frog build reports, never rewrites.
cp "$site/ui/app.fletx" "$work/app.fletx"
change "$site/ui/app.fletx" 'state clicks = 0;' 'state clicks = 0;
    let label = "Hop";'
cp "$site/ui/app.fletx" "$work/app.fletx.broken"
FROG_FORMAT=agent f "$site" build > "$work/broken-agent.log" 2>&1
code=$?
check build-agent-format "FROG_FORMAT=agent did not give one line per diagnostic (exit $code): $(head -2 "$work/broken-agent.log" | tr '\n' ' ')" \
    bash -c "[ $code -ne 0 ] && grep -q '^/.*ui/app.fletx:[0-9]*:[0-9]* FLET1214' '$work/broken-agent.log' && grep -q '^  write: ' '$work/broken-agent.log'"
check build-fix-line "no fix: line after a failed build" grep -q '^fix: `frog fix .*app.fletx` applies' "$work/broken-agent.log"
f "$site" build > "$work/broken-human.log" 2>&1
check build-human "the human format lost its write line or the fix line" bash -c "grep -q '= write: ' '$work/broken-human.log' && grep -q '^fix: ' '$work/broken-human.log'"
check build-no-rewrite "frog build changed the screen" cmp -s "$site/ui/app.fletx" "$work/app.fletx.broken"
f "$site" build --format human > "$work/broken-flag.log" 2>&1
check format-flag-wins "--format human did not win over FROG_FORMAT" bash -c "FROG_FORMAT=agent; grep -q '^error FLET1214' '$work/broken-flag.log'"
cp "$work/app.fletx" "$site/ui/app.fletx"

# Nothing outside the projects.
check home-untouched "HOME holds $(ls -A "$home" | tr '\n' ' ')" bash -c "[ -z \"\$(ls -A '$home')\" ] || [ \"\$(ls -A '$home')\" = '.frog' ]"
check no-user-claude "something was written to HOME/.claude" test ! -e "$home/.claude"

echo "ZeroConfig.sh: $pass of $total checks pass"
[ "$pass" -eq "$total" ]
