#!/usr/bin/env bash
# Checks the lookups and starting projects of the frog written in Froglet: frog example, frog doc, frog brief,
# frog new --template, their MCP tools frog_example and frog_doc, and the one line said when the AI folder is missing.
# The CLI runs hosted on the C# frog's IL tier, as in FirstUse.sh: the script assembles the CLI's sources into the
# work folder and calls Cli.Commands.runCli from one program per run (two runs: the folder found through FROG_AI_HOME,
# then no FROG_AI_HOME and no ~/.frog/ai).
#
#   Tools/FrogCliSelfHost/tests/Lookup.sh <C# frog> <ai folder> <work folder>
#
# <C# frog>: Tools/FrogCli/bin/Debug/net10.0/frog (dotnet build Tools/FrogCli -c Debug). <ai folder>: the folder an
# install puts at ~/.frog/ai (installer/ai/assemble.sh of branch feat/evals). <work folder>: a new or empty folder; it
# keeps the assembled sources, the projects, run.log and missing.log. Takes about three minutes.
# Exit 0 when every check passes.
set -u
usage="usage: Lookup.sh <C# frog> <ai folder> <work folder>"
csfrog=$(cd "$(dirname "${1:?$usage}")" && pwd)/$(basename "$1")
ai=$(cd "${2:?$usage}" && pwd) || exit 2
work=${3:?$usage}
root=$(cd "$(dirname "$0")/../../.." && pwd)
mkdir -p "$work"
work=$(cd "$work" && pwd)
if [ -n "$(ls -A "$work" 2>/dev/null)" ]; then
    echo "Lookup.sh: $work is not empty" >&2
    exit 2
fi
if [ ! -f "$ai/pack/by-keyword.md" ]; then
    echo "Lookup.sh: $ai has no pack/by-keyword.md: give the assembled AI folder" >&2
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
# Hosted, the CLI reads FROG_CWD, FROG_AI_HOME and the whole disk: capabilities the native frog does not ask for.
sed -i 's/^    capability process .*/&\n    capability env CC, CCMEL_CWD, FROG_CWD, FROGLET_CC, FROG_REPO_ROOT, FROG_AI_HOME, HOME, INCLUDE, PWD, USERPROFILE, WINDIR\n    capability fs "\/"/' "$src/project.pad"

# The first run finds the folder through FROG_AI_HOME; the second has no FROG_AI_HOME and a home without .frog/ai.
mkdir -p "$work/empty-home" "$work/projects"
p=$work/projects

# ── one program per run: each call prints "=== <name>", then the CLI's output, then "exit <code>" ──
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
write_boot "$src/lookup_boot.flet" \
    "help|\"help\"" \
    "example-word|\"example\", \"split\"" \
    "example-id|\"example\", \"text-split\"" \
    "example-case|\"example\", \"SPLIT\"" \
    "example-prefix|\"example\", \"sor\"" \
    "example-words|\"example\", \"split\", \"once\"" \
    "example-unknown|\"example\", \"zzsplitt\"" \
    "doc-type|\"doc\", \"List\"" \
    "doc-package|\"doc\", \"std.math\"" \
    "doc-short-package|\"doc\", \"math\"" \
    "doc-all|\"doc\", \"math\", \"--all\"" \
    "doc-long|\"doc\", \"std.dom\"" \
    "doc-member|\"doc\", \"List.sort\"" \
    "doc-package-member|\"doc\", \"math.sqrt\"" \
    "doc-no-member|\"doc\", \"List.nope\"" \
    "doc-unknown|\"doc\", \"Lst\"" \
    "doc-code|\"doc\", \"FLET1217\"" \
    "brief|\"brief\"" \
    "brief-lines|\"brief\", \"--lines\"" \
    "template-list|\"new\", \"--template\"" \
    "template-list-named|\"new\", \"$p/unused\", \"--template\"" \
    "template|\"new\", \"$p/fromstarter\", \"--template\", \"modules\"" \
    "template-area|\"new\", \"$p/counter\", \"--template\", \"interface/counter\"" \
    "template-again|\"new\", \"$p/fromstarter\", \"--template\", \"modules\"" \
    "template-unknown|\"new\", \"$p/bad\", \"--template\", \"nope\"" \
    "mcp|\"mcp\""
write_boot "$src/missing_boot.flet" \
    "example|\"example\", \"split\"" \
    "doc|\"doc\", \"List\"" \
    "brief|\"brief\"" \
    "template|\"new\", \"--template\""
{
    echo '{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"lookup","version":"0"}}}'
    echo '{"jsonrpc":"2.0","id":2,"method":"tools/list"}'
    echo '{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"frog_example","arguments":{"query":"split"}}}'
    echo '{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"frog_doc","arguments":{"name":"List.sort"}}}'
    echo '{"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"frog_doc","arguments":{"name":"Lst"}}}'
} > "$work/mcp-in.jsonl"
(cd "$src" && FROG_AI_HOME="$ai" FROG_CWD="$p" FROG_REPO_ROOT="$root" USERPROFILE="$work/empty-home" HOME="$work/empty-home" \
    timeout 600 "$csfrog" run --il lookup_boot.flet < "$work/mcp-in.jsonl" > "$work/run.log" 2>&1)
echo "hosted run exited $? (log: $work/run.log)"
(cd "$src" && env -u FROG_AI_HOME FROG_CWD="$p" FROG_REPO_ROOT="$root" USERPROFILE="$work/empty-home" \
    HOME="$work/empty-home" timeout 600 "$csfrog" run --il missing_boot.flet < /dev/null > "$work/missing.log" 2>&1)
echo "hosted run without the folder exited $? (log: $work/missing.log)"

# The output of one call, without the C# compiler's warnings about the CLI's own sources.
section_of() { # <log> <name>
    awk -v s="=== $2" '$0 == s {f = 1; next} /^=== / {f = 0} f' "$1" |
        awk '/^warning FLET[0-9]+: /{skip=1; next} skip && (/^ *-->/ || /^ *[0-9]* *\|/ || /^ *\|/ || /^$/){next} {skip=0; print}'
}
section() { section_of "$work/run.log" "$1" | sed '$d'; }   # without the "exit <code>" line
total=0
failed=0
check() { # <name> <condition as a command…>
    local name=$1; shift
    total=$((total + 1))
    if "$@" >/dev/null 2>&1; then echo "ok   $name"; else echo "FAIL $name"; failed=$((failed + 1)); fi
}
has() { section "$1" | grep -qF -- "$2"; }
lacks() { ! section "$1" | grep -qF -- "$2"; }
exits() { section_of "$work/run.log" "$1" | tail -n 1 | grep -qx "exit $2"; }
lines_under() { test "$(section "$1" | wc -l)" -lt "$2"; }
mcp() { section mcp | grep "\"id\":$1," | grep -qF -- "$2"; }
missing_one_line() { # <name>: exit 1 and one line naming the folder it looked in and the installer
    local out
    out=$(section_of "$work/missing.log" "$1")
    [ "$(printf '%s\n' "$out" | tail -n 1)" = "exit 1" ] &&
        [ "$(printf '%s\n' "$out" | sed '$d' | grep -c .)" -eq 1 ] &&
        printf '%s\n' "$out" | grep -qF "$work/empty-home/.frog/ai" &&
        printf '%s\n' "$out" | grep -qF "installer"
}
same_tree() { diff -r -x AGENTS.md -x CLAUDE.md -x .mcp.json -x .claude "$1" "$2"; }

help_lists() { has help "example <word|id>" && has help "doc <Type|package|T.member>" && has help "brief [--lines]" && has help "--template <s>"; }
rules=$ai/text/froglet-rules.md
starter=$ai/starters/several-files/modules
brief_is_rules() { section brief | diff - "$rules"; }

check "help: lists example, doc, brief and new --template" help_lists
check "example <word>: one example, its title" has example-word "text-split: Split a string on a separator"
check "example <word>: its solution.flet" has example-word "parts.add(rest.substring(0, at))"
check "example <word>: its expected output" has example-word "[a, b, , c] 1"
check "example <word>: names the other keywords that start with it" has example-word "split once"
check "example <word>: short (under 40 lines)" lines_under example-word 40
check "example <word>: exits 0" exits example-word 0
check "example <id>: prints that example" has example-id "text-split: Split a string on a separator"
check "example: the word's case is ignored" has example-case "text-split: Split a string on a separator"
check "example <prefix>: one line per example, 10 at most" test "$(section example-prefix | grep -c '^- ')" -le 10
check "example <prefix>: names the keywords it matched" has example-prefix "keywords starting with 'sor'"
check "example <prefix>: says how to print one" has example-prefix "Print one: frog example <id>"
check "example <two words>: a keyword of two words" has example-words "text-key-value"
check "example <unknown>: the five nearest keywords" has example-unknown "Nearest: split,"
check "example <unknown>: exits 1" exits example-unknown 1
check "doc <Type>: its members" has doc-type "fun sort(compare?: Any): Void"
check "doc <package>: std.math, signatures only" has doc-package "- \`fun sqrt(x: Float): Float\`"
check "doc <package>: no descriptions without --all" lacks doc-package "correctly rounded"
check "doc <package>: says how to get the page" has doc-package "frog doc std.math --all"
check "doc <package>: math finds std.math" has doc-short-package "# std.math"
check "doc --all: the whole page" has doc-all "correctly rounded"
check "doc <long package>: under 60 lines" lines_under doc-long 61
check "doc <long package>: says how many members are not shown" has doc-long "more members not shown"
check "doc Type.member: that member's line only" test "$(section doc-member | grep -c .)" -eq 1
check "doc Type.member: the signature" has doc-member "List: \`fun sort(compare?: Any): Void\`"
check "doc package.member: math.sqrt" has doc-package-member "\`fun sqrt(x: Float): Float\`"
check "doc Type.<unknown member>: says so" has doc-no-member "List has no member 'nope'"
check "doc Type.<unknown member>: exits 1" exits doc-no-member 1
check "doc <unknown>: the five nearest" has doc-unknown "Nearest: List,"
check "doc <unknown>: exits 1" exits doc-unknown 1
check "doc FLETnnnn: the code's entry" has doc-code "## FLET1217"
check "brief: text/froglet-rules.md as it is" brief_is_rules
check "brief --lines: pack/AGENTS-lines.md" has brief-lines "## Froglet lookup"
check "new --template: lists the starters with their purpose" has template-list "  counter: a state, a click, MOSS styles"
check "new --template: and the areas' notes" has template-list "interface: They need"
check "new --template: exits 0" exits template-list 0
check "new <name> --template: lists them too" has template-list-named "  modules: several modules, a manifest"
check "new <name> --template <starter>: exits 0" exits template 0
check "new <name> --template <starter>: a copy of the starter" same_tree "$starter" "$p/fromstarter"
check "new <name> --template <starter>: writes AGENTS.md naming frog example" grep -q 'frog example split' "$p/fromstarter/AGENTS.md"
check "new <name> --template <starter>: AGENTS.md keeps the grep lines" grep -q 'grep -n -i -A 8' "$p/fromstarter/AGENTS.md"
check "new <name> --template <starter>: AGENTS.md is short (under 60 lines)" test "$(wc -l < "$p/fromstarter/AGENTS.md")" -lt 60
check "new <name> --template <starter>: writes CLAUDE.md importing AGENTS.md" grep -qx '@AGENTS.md' "$p/fromstarter/CLAUDE.md"
check "new <name> --template <starter>: writes .mcp.json" grep -qF '"froglet": { "type": "stdio", "command": "frog", "args": ["mcp"] }' "$p/fromstarter/.mcp.json"
check "new <name> --template <starter>: says how to run it" has template "Run: "
check "new --template <area>/<starter>: the area form" same_tree "$ai/starters/interface/counter" "$p/counter"
check "new --template into a folder that is not empty: refused" exits template-again 1
check "new --template <unknown>: says so and lists the starters" has template-unknown "Unknown starter 'nope'"
check "new --template <unknown>: exits 1" exits template-unknown 1
check "new --template <unknown>: writes nothing" test ! -e "$p/bad"
check "mcp: tools/list names frog_example" mcp 2 '"name":"frog_example"'
check "mcp: tools/list names frog_doc" mcp 2 '"name":"frog_doc"'
check "mcp: frog_example answers the text of frog example" mcp 3 'text-split: Split a string on a separator'
check "mcp: frog_doc answers one member" mcp 4 'List: `fun sort(compare?: Any): Void`'
check "mcp: frog_doc of an unknown name is an error" mcp 5 '"isError":true'
check "mcp: with the nearest names" mcp 5 'Nearest: List'
check "missing ~/.frog/ai: frog example says where it looked, exit 1" missing_one_line example
check "missing folder: frog doc, the same" missing_one_line doc
check "missing folder: frog brief, the same" missing_one_line brief
check "missing folder: frog new --template, the same" missing_one_line template
echo "$((total - failed)) of $total checks pass"
[ "$failed" -eq 0 ]
