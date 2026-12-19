#!/usr/bin/env bash
# The F1 proof of DESIGN-ZERO-CONFIG.md: from nothing installed to a built LilyFrame site whose agent files work,
# offline and with nothing published. It packs the npm packages (installer/npm/pack.mjs), serves them from a local
# registry on 127.0.0.1 (local-registry.mjs), and runs every step under `env -i` with a throw-away HOME whose
# .npmrc names that registry: the real ~/.npmrc, ~/.claude and ~/.frog are never read nor written.
#
#   installer/npm/test/first-use.sh <native frog for linux-x64> <work folder>
#
# Every step runs with standard input from /dev/null, as in an agent's tool runner (npm then assumes --yes).
# The steps a person (or an agent) types are marked STEP and counted: that count is F1's manual steps. Each check
# prints `ok <name>` or `FAIL <name>: <why>`; the last line is `first-use.sh: N of M checks pass, K manual steps`.
# Exit 0 when every check passes. PORT (default 48731) is the registry's port.
set -u
usage="usage: first-use.sh <native frog for linux-x64> <work folder>"
frog=$(cd "$(dirname "${1:?$usage}")" && pwd)/$(basename "$1")
work=${2:?$usage}
root=$(cd "$(dirname "$0")/../../.." && pwd)
port=${PORT:-48731}
mkdir -p "$work"
work=$(cd "$work" && pwd)
if [ -n "$(ls -A "$work" 2>/dev/null)" ]; then
    echo "first-use.sh: $work is not empty" >&2
    exit 2
fi
node_bin=$(dirname "$(command -v node)")
home="$work/home"
projects="$work/my projects"
mkdir -p "$home" "$projects"
pass=0
total=0
steps=0
ok() { total=$((total + 1)); pass=$((pass + 1)); echo "ok $1"; }
bad() { total=$((total + 1)); echo "FAIL $1: $2"; }
check() { # check <name> <why> <command...>
    local name=$1 why=$2
    shift 2
    if "$@" >/dev/null 2>&1; then ok "$name"; else bad "$name" "$why"; fi
}
# run <folder> <command...>: what a new account runs, nothing inherited but HOME, PATH (node and the system), LANG.
run() {
    local dir=$1
    shift
    (cd "$dir" && env -i HOME="$home" USERPROFILE="$home" PATH="$node_bin:/usr/local/bin:/usr/bin:/bin" \
        LANG=C.UTF-8 TERM=dumb "$@" < /dev/null)
}
# runin: the same, standard input kept (a hook reads its JSON there).
runin() {
    local dir=$1
    shift
    (cd "$dir" && env -i HOME="$home" USERPROFILE="$home" PATH="$node_bin:/usr/local/bin:/usr/bin:/bin" \
        LANG=C.UTF-8 TERM=dumb "$@")
}

# 0. The packages, packed from this checkout, and the registry that serves them.
node "$root/installer/npm/pack.mjs" --frog "linux-x64=$frog" --version 0.1.0 --out "$work/tgz" > "$work/pack.log" 2>&1
check pack "npm pack failed: $(tail -3 "$work/pack.log" | tr '\n' ' ')" test -f "$work/tgz/create-lilyframe-0.1.0.tgz"
node "$root/installer/npm/test/local-registry.mjs" "$work/tgz" "$port" > "$work/registry.log" 2> "$work/registry-requests.log" &
registry=$!
trap 'kill $registry 2>/dev/null' EXIT
for _ in $(seq 1 50); do grep -q "registry ready" "$work/registry.log" 2>/dev/null && break; sleep 0.1; done
check registry "the local registry did not start: $(cat "$work/registry.log")" grep -q "registry ready" "$work/registry.log"
printf 'registry=http://127.0.0.1:%s/\nupdate-notifier=false\nfund=false\naudit=false\n' "$port" > "$home/.npmrc"

# 1. Nothing installed.
check nothing-installed "frog is already on PATH" bash -c "! (cd '$projects' && env -i PATH='$node_bin:/usr/local/bin:/usr/bin:/bin' sh -c 'command -v frog')"

# 2. The one command.
steps=$((steps + 1)); echo "STEP $steps: npm create lilyframe@latest my-site"
run "$projects" npm create lilyframe@latest my-site > "$work/create.log" 2>&1
code=$?
site="$projects/my-site"
check create "exit $code: $(tail -5 "$work/create.log" | tr '\n' ' ')" test "$code" -eq 0
check site-files "the project lacks a file" test -f "$site/project.pad" -a -f "$site/ui/app.fletx" -a -f "$site/ui/app.moss" -a -f "$site/package.json"
check site-key "project.pad has no site = \"ui\"" grep -q 'site *= *"ui"' "$site/project.pad"
check agent-files "AGENTS.md, CLAUDE.md, .mcp.json or .claude/settings.json missing" test -f "$site/AGENTS.md" -a -f "$site/CLAUDE.md" -a -f "$site/.mcp.json" -a -f "$site/.claude/settings.json"
check hook-entry "settings.json does not run npx --no frog fix --hook" grep -q '"npx --no frog fix --hook"' "$site/.claude/settings.json"
check format-env "settings.json does not set FROG_FORMAT" grep -q '"FROG_FORMAT": "agent"' "$site/.claude/settings.json"
check mcp-entry ".mcp.json does not start node_modules/froglet/bin/frog.js" grep -q 'node_modules/froglet/bin/frog.js' "$site/.mcp.json"
check project-frog "node_modules/froglet is not installed in the project" test -f "$site/node_modules/froglet/bin/frog.js"
check first-build "npm create did not build build/web/app.html" test -f "$site/build/web/app.html"
check nothing-outside "something was written in HOME besides npm's own files: $(cd "$home" && ls -A | tr '\n' ' ')" \
    bash -c "cd '$home' && [ ! -e .claude ] && [ ! -e .frog ] && [ ! -e .codex ] && [ ! -e .cursor ]"

# 3. The agent builds and checks.
rm -rf "$site/build"
steps=$((steps + 1)); echo "STEP $steps: cd my-site && npx frog build"
run "$site" npx frog build > "$work/build.log" 2>&1
code=$?
check build "exit $code: $(tail -3 "$work/build.log" | tr '\n' ' ')" test "$code" -eq 0
check build-page "build/web lacks app.html or app.css" test -f "$site/build/web/app.html" -a -f "$site/build/web/app.css"
run "$site" npx frog check > "$work/check.log" 2>&1
check check "frog check of the site failed: $(tail -3 "$work/check.log" | tr '\n' ' ')" grep -q "^OK " "$work/check.log"
run "$site" npm run --silent build > "$work/npm-build.log" 2>&1
check npm-run-build "npm run build failed: $(tail -3 "$work/npm-build.log" | tr '\n' ' ')" test $? -eq 0

# 4. The hook, as Claude Code runs it: the command of .claude/settings.json in sh, the hook's JSON on stdin.
hook_command=$(node -e 'const s=require(process.argv[1]); console.log(s.hooks.PostToolUse[0].hooks[0].command)' "$site/.claude/settings.json")
hook() { # hook <file written> <name of the answer file>
    local file=$1 name=$2
    node -e 'console.log(JSON.stringify({session_id:"f1",transcript_path:"/dev/null",cwd:process.argv[1],hook_event_name:"PostToolUse",tool_name:"Write",tool_input:{file_path:process.argv[2],content:""},tool_response:{filePath:process.argv[2],success:true}}))' "$site" "$file" > "$work/$name.in"
    runin "$site" sh -c "$hook_command" < "$work/$name.in" > "$work/$name.out" 2> "$work/$name.err"
    echo $? > "$work/$name.code"
}
answer() { # answer <name>: the hook's text (reason or additionalContext), or nothing
    node -e 'const t=require("fs").readFileSync(process.argv[1],"utf8").trim(); if(!t){process.exit(0)} const j=JSON.parse(t); console.log(j.reason||(j.hookSpecificOutput&&j.hookSpecificOutput.additionalContext)||"")' "$work/$1.out"
}
mkdir -p "$site/tools"
printf 'fn main() { println!("hi"); }\n' > "$site/tools/rust.flet"
hook "$site/tools/rust.flet" rust
check hook-rust-exit "exit $(cat "$work/rust.code"): $(cat "$work/rust.err")" test "$(cat "$work/rust.code")" -eq 0
check hook-rust-json "the answer is not the JSON Claude Code reads: $(head -c 300 "$work/rust.out")" node -e 'const j=JSON.parse(require("fs").readFileSync(process.argv[1],"utf8")); if(j.decision!=="block"||!j.reason) process.exit(1)' "$work/rust.out"
check hook-rust-reported "the Rust form is not reported with its hint" bash -c "node -e 'console.log(JSON.parse(require(\"fs\").readFileSync(process.argv[1],\"utf8\")).reason)' '$work/rust.out' | grep -q \"FLET1101.*fun main\""
printf 'fun main(): Int {\n    let total = 3;\n    var items = [1, 2];\n    print(items.size());\n    console.log("total ${total}");\n    return 0;\n}\n' > "$site/tools/trap.flet"
hook "$site/tools/trap.flet" trap
check hook-trap-exit "exit $(cat "$work/trap.code"): $(cat "$work/trap.err")" test "$(cat "$work/trap.code")" -eq 0
check hook-trap-repaired "the traps were not repaired in the file" bash -c "grep -q 'var total = 3;' '$site/tools/trap.flet' && grep -q 'items.length' '$site/tools/trap.flet' && ! grep -q console '$site/tools/trap.flet'"
check hook-trap-said "the answer does not list the repairs and say it compiles" bash -c "node -e 'const j=JSON.parse(require(\"fs\").readFileSync(process.argv[1],\"utf8\")); console.log(j.hookSpecificOutput.additionalContext)' '$work/trap.out' | grep -q 'fixed tools/trap.flet:2' && node -e 'const j=JSON.parse(require(\"fs\").readFileSync(process.argv[1],\"utf8\")); console.log(j.hookSpecificOutput.additionalContext)' '$work/trap.out' | grep -q 'compiles now'"
printf 'fn main() { println!("hi"); }\nfun twice(n: Int): Int {\n    let doubled = n * 2;\n    return doubled;\n}\n' > "$site/tools/both.flet"
hook "$site/tools/both.flet" both
check hook-both "a file with the Rust form and a trap is neither repaired nor reported: $(answer both | head -5 | tr '\n' ' ')" bash -c "node -e 'const j=JSON.parse(require(\"fs\").readFileSync(process.argv[1],\"utf8\")); console.log(j.reason||\"\")' '$work/both.out' | grep -q FLET1101"
hook "$site/README.md" readme
check hook-other-file "a README edit gave output or a failure: $(cat "$work/readme.out")" bash -c "[ ! -s '$work/readme.out' ] && [ \$(cat '$work/readme.code') -eq 0 ]"
hook "$site/ui/app.fletx" clean
check hook-clean-file "a screen that compiles gave output: $(cat "$work/clean.out")" bash -c "[ ! -s '$work/clean.out' ] && [ \$(cat '$work/clean.code') -eq 0 ]"
cp "$site/ui/app.moss" "$work/app.moss.bak"
sed -i '0,/font-size/s/font-size/font-siz/' "$site/ui/app.moss"
hook "$site/ui/app.moss" moss
check hook-moss "a style mistake is not reported: $(answer moss | head -4 | tr '\n' ' ')" bash -c "node -e 'console.log(JSON.parse(require(\"fs\").readFileSync(process.argv[1],\"utf8\")).reason||\"\")' '$work/moss.out' | grep -q 'app.moss:.*LF'"
cp "$work/app.moss.bak" "$site/ui/app.moss"
rm -rf "$site/tools"

# 5. frog build itself reports, in the agent format Claude Code's commands get, and changes nothing.
cp "$site/ui/app.fletx" "$work/app.fletx.bak"
sed -i 's/state clicks = 0;/state clicks = 0;\n    let label = "Hop";/' "$site/ui/app.fletx"
cp "$site/ui/app.fletx" "$work/app.fletx.broken"
run "$site" env FROG_FORMAT=agent npx frog build > "$work/broken-build.log" 2>&1
code=$?
check build-reports "a broken screen did not fail the build with a one-line diagnostic: $(head -3 "$work/broken-build.log" | tr '\n' ' ')" bash -c "[ $code -ne 0 ] && grep -q 'app.fletx:[0-9]*:[0-9]* FLET' '$work/broken-build.log'"
check build-write-line "no write: line" grep -q '^  write: ' "$work/broken-build.log"
check build-fix-line "no fix: line naming frog fix" grep -q '^fix: `frog fix ' "$work/broken-build.log"
check build-changes-nothing "frog build changed the screen" cmp -s "$site/ui/app.fletx" "$work/app.fletx.broken"
cp "$work/app.fletx.bak" "$site/ui/app.fletx"

# 6. The MCP server of .mcp.json answers frog_check.
mcp_args=$(node -e 'const m=require(process.argv[1]).mcpServers.froglet; console.log([m.command,...m.args].join("\n"))' "$site/.mcp.json" | sed "s#\${CLAUDE_PROJECT_DIR:-.}#$site#")
printf '%s\n' '{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"f1","version":"0"}}}' \
    '{"jsonrpc":"2.0","method":"notifications/initialized"}' '{"jsonrpc":"2.0","id":2,"method":"tools/list"}' > "$work/mcp.in"
(cd "$site" && mapfile -t argv <<< "$mcp_args" && env -i HOME="$home" PATH="$node_bin:/usr/bin:/bin" CLAUDE_PROJECT_DIR="$site" "${argv[@]}" < "$work/mcp.in" > "$work/mcp.out" 2>&1)
check mcp-tools "frog mcp of .mcp.json did not list frog_check: $(head -c 200 "$work/mcp.out")" grep -q '"frog_check"' "$work/mcp.out"

# 7. A binary that does not match its checksum is not run.
bin="$site/node_modules/froglet-linux-x64/bin/frog"
cp "$bin" "$work/frog.good"
printf 'x' >> "$bin"
run "$site" npx frog version > "$work/tamper.log" 2>&1
code=$?
check checksum "a changed binary ran (exit $code): $(head -2 "$work/tamper.log" | tr '\n' ' ')" bash -c "[ $code -ne 0 ] && grep -q 'does not match its checksum' '$work/tamper.log'"
cp "$work/frog.good" "$bin"

# 8. Without Node: installer/npm/install.sh lays the same tarballs out in ~/.frog (another throw-away HOME, a PATH
# with no node), then frog new --template lilyframe. Run as a person or an agent would: `sh install.sh`, here from
# the checkout (the published form is `curl -fsSL <site>/install.sh | sh`).
home2="$work/home-no-node"
mkdir -p "$home2" "$work/no-node"
cp /etc/skel/.bashrc /etc/skel/.profile "$home2/" 2>/dev/null
nn() { (cd "$1" && shift && env -i HOME="$home2" USERPROFILE="$home2" PATH=/usr/local/bin:/usr/bin:/bin LANG=C.UTF-8 TERM=dumb "$@" < /dev/null); }
steps2=1; echo "STEP (no Node) 1: curl -fsSL <site>/install.sh | sh"
nn "$work/no-node" env FROGLET_REGISTRY="http://127.0.0.1:$port" sh "$root/installer/npm/install.sh" > "$work/install-sh.log" 2>&1
code=$?
check install-sh "install.sh failed (exit $code): $(tail -3 "$work/install-sh.log" | tr '\n' ' ')" test "$code" -eq 0 -a -x "$home2/.frog/bin/frog" -a -d "$home2/.frog/ai/starters" -a -d "$home2/.frog/runtime/native"
check install-sh-path "a login shell (an agent's bash -lc) does not find frog" bash -c "cd '$work/no-node' && env -i HOME='$home2' PATH=/usr/bin:/bin bash -lc 'command -v frog' | grep -q '/.frog/bin/frog'"
steps2=$((steps2 + 1)); echo "STEP (no Node) 2: frog new my-site --template lilyframe && cd my-site && frog build"
nn "$work/no-node" bash -lc 'frog new my-site --template lilyframe && cd my-site && frog build' > "$work/no-node.log" 2>&1
code=$?
check no-node-site "frog new --template lilyframe then frog build failed (exit $code): $(tail -3 "$work/no-node.log" | tr '\n' ' ')" \
    test "$code" -eq 0 -a -f "$work/no-node/my-site/build/web/app.html" -a -f "$work/no-node/my-site/.claude/settings.json"
check no-node-hook "the hook of the installed frog does not repair a trap" bash -c "
    printf 'fun main(): Int {\n    let n = 2;\n    return n;\n}\n' > '$work/no-node/my-site/t.flet'
    node -e 'console.log(JSON.stringify({cwd:process.argv[1],hook_event_name:\"PostToolUse\",tool_name:\"Write\",tool_input:{file_path:process.argv[1]+\"/t.flet\"}}))' '$work/no-node/my-site' > '$work/nn-hook.in'
    cd '$work/no-node/my-site' && env -i HOME='$home2' PATH=/usr/bin:/bin bash -lc 'frog fix --hook' < '$work/nn-hook.in' | grep -q 'compiles now' && grep -q 'var n = 2;' t.flet"

echo "registry requests: $(grep -c . "$work/registry-requests.log"), none outside 127.0.0.1:$port"
echo "first-use.sh: $pass of $total checks pass, $steps manual steps with npm (the commands marked STEP), $steps2 without Node"
[ "$pass" -eq "$total" ]
