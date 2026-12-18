#!/usr/bin/env bash
# Checks what `frog ai skills` writes for an agent, in the frog written in Froglet: the skill with one sheet per
# structure of the language (Cli/SkillSheets.flet), each sheet generated from the AI folder and frog fix's tables; that
# every code block of every sheet passes `frog check`; that every syntax kind of the compiler has a sheet and every
# sheet a kind (the completeness check: it fails when a kind is added to Syntax/SyntaxKind.flet, or a MOSS node to
# Moss/MossSyntax.flet, until a sheet covers it); that every rule line of the AI folder's text/froglet-rules.md is in a
# sheet word for word (the rule-line check: it fails, naming the line, when a line is in no sheet); that the async
# section's lines on workers, actors, channels and streams are in the actors sheet, not the async one; that SKILL.md
# carries the rules text itself, tags removed, before the index of the sheets (the rules-in-skill check: it fails,
# naming a line, when a rule line is not in SKILL.md); the same bytes on a second run; a sheet the user edited is kept;
# the --user form; a missing AI folder; the accepted skills of a project's tool and of a dependency, exported as the C#
# frog's `frog ai export` exports them (Cli/ToolSkills.flet); and the MCP entry of a native tool, written only once
# its consent is recorded. Prints the sizes of SKILL.md and of every sheet.
# The CLI runs hosted on the C# frog's IL tier, as in Lookup.sh: three runs (with the AI folder, a second one after
# edits made between them, and one with no AI folder), each under a HOME of the work folder, never the real one.
#
#   Tools/FrogCliSelfHost/tests/Skills.sh <C# frog> <ai folder> <work folder>
#
# <C# frog>: Tools/FrogCli/bin/Debug/net10.0/frog. <ai folder>: the folder an install puts at ~/.frog/ai
# (installer/ai/assemble.sh of branch feat/evals). <work folder>: a new or empty folder. Takes about six minutes.
# Exit 0 when every check passes.
set -u
usage="usage: Skills.sh <C# frog> <ai folder> <work folder>"
csfrog=$(cd "$(dirname "${1:?$usage}")" && pwd)/$(basename "$1")
ai=$(cd "${2:?$usage}" && pwd) || exit 2
work=${3:?$usage}
root=$(cd "$(dirname "$0")/../../.." && pwd)
mkdir -p "$work"
work=$(cd "$work" && pwd)
if [ -n "$(ls -A "$work" 2>/dev/null)" ]; then
    echo "Skills.sh: $work is not empty" >&2
    exit 2
fi
if [ ! -f "$ai/text/froglet-rules.md" ]; then
    echo "Skills.sh: $ai has no text/froglet-rules.md: give the assembled AI folder" >&2
    exit 2
fi

# ── the CLI's sources, assembled as Tools/FrogCliSelfHost/assemble.ps1 does ──
src=$work/src
mkdir -p "$src/Ccmel" "$src/Llvm/Bytecode" "$src/Llvm/Ir"
for d in "$root"/Tools/FletSelfHost/*/; do
    case $(basename "$d") in build|bin|obj|tests) ;; *) cp -R "$d" "$src/" ;; esac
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
sed -i 's/^    capability process .*/&\n    capability env CC, CCMEL_CWD, FROG_CWD, FROGLET_CC, FROG_REPO_ROOT, FROG_AI_HOME, HOME, INCLUDE, PWD, USERPROFILE, WINDIR, FROG_RUNTIME_GC_THRESHOLD\n    capability fs "\/"/' "$src/project.pad"

p=$work/projects
home=$work/home
mkdir -p "$p" "$home" "$work/empty-home"
for d in plain edited missing; do
    mkdir -p "$p/$d"
    printf 'project %s {\n    include std\n}\n' "$d" > "$p/$d/project.pad"
done

# ── the fixtures: a native tool that ships a skill and declares an MCP server, a dependency that ships a skill ──
fixture_package() { # <folder> <name> <capabilities line> <skill> <description>
    mkdir -p "$1/ai-skills"
    printf 'project %s {\n    version = "1.0.0"\n    froglet = "0.1"\n    license = "MIT"\n    description = "A fixture package"\n%s    commands {\n        lint = main\n    }\n}\n' \
        "$2" "$3" > "$1/project.pad"
    printf 'export fun main(): Int {\n    return 0;\n}\n' > "$1/${2#*.}.flet"
    printf -- '---\nname: %s\ndescription: %s\napplies-to: **/*.flet\n---\n\n# Using %s\n\nRun `frog x lint check` before committing.\n\n```frog\nfrog x lint check\n```\n' \
        "$4" "$5" "$2" > "$1/ai-skills/$4.md"
}
lock_of_tool() { # <format> <extra lines of the package entry>
    printf '{\n  "formatVersion": %s,\n  "requires": {\n    "fixture.lint": "^1.0"\n  },\n  "packages": {\n    "fixture.lint": {\n' "$1"
    printf '      "version": "1.0.0",\n      "integrity": "sha256:2222222222222222222222222222222222222222222222222222222222222222",\n'
    printf '      "froglet": "0.1",\n      "capabilities": [\n        "ffi"\n      ],\n      "dependencies": {}%s\n    }\n  }\n}\n' "$2"
}
make_tool_project() { # <folder>
    local t=$1/.frog/tools/fixture.lint
    local pk=$t/.frog/packages/fixture.lint
    mkdir -p "$1" "$t/commands"
    printf 'project tooled {\n    include std\n    tools {\n        fixture.lint = "^1.0"\n    }\n}\n' > "$1/project.pad"
    fixture_package "$pk" fixture.lint $'    capabilities ffi\n' usage "Check the style of a project with the lint command of fixture.lint."
    printf '{\n  "server": "lint",\n  "command": "lint",\n  "args": ["mcp"],\n  "use": [\n    "`lint impact <symbol>` before changing a declaration",\n    "`lint find \\"<words>\\"` before writing a new function"\n  ]\n}\n' > "$pk/ai-mcp.json"
    lock_of_tool 1 "" > "$t/frog.lock"
    echo '{}' > "$t/tool.json"
    local sha
    sha=$(sha256sum "$pk/ai-skills/usage.md" | cut -c1-64)
    { printf '{\n  "formatVersion": 2,\n  "requires": {},\n  "packages": {},\n  "tools": {\n    "fixture.lint": '
      lock_of_tool 2 ",
      \"aiSkills\": {
        \"usage\": \"sha256:$sha\"
      }" | sed '1!s/^/    /'
      printf '  }\n}\n'; } > "$1/frog.lock"
}
make_dep_project() { # <folder>
    local pk=$1/.frog/packages/fixture.json
    mkdir -p "$1"
    printf 'project dep {\n    include std\n    dependencies {\n        fixture.json = "^1.0"\n    }\n}\n' > "$1/project.pad"
    fixture_package "$pk" fixture.json "" recipes "Use the fixture package fixture.json the way its publisher intends."
    local sha
    sha=$(sha256sum "$pk/ai-skills/recipes.md" | cut -c1-64)
    printf '{\n  "formatVersion": 2,\n  "requires": {\n    "fixture.json": "^1.0"\n  },\n  "packages": {\n    "fixture.json": {\n      "version": "1.0.0",\n      "integrity": "sha256:1111111111111111111111111111111111111111111111111111111111111111",\n      "froglet": "0.1",\n      "dependencies": {},\n      "aiSkills": {\n        "recipes": "sha256:%s"\n      }\n    }\n  }\n}\n' "$sha" > "$1/frog.lock"
}
make_tool_project "$p/tooled"
make_tool_project "$p/tooled-consent"
make_tool_project "$p/tooled-cs"
make_dep_project "$p/dep"

# The C# frog's export, the reference: the tool's skill in a copy, the dependency's in the project our frog then reads.
(cd "$p/tooled-cs" && HOME=$work/empty-home USERPROFILE=$work/empty-home timeout 170 "$csfrog" ai export --to agents,claude) > "$work/cs-tool.log" 2>&1
(cd "$p/dep" && HOME=$work/empty-home USERPROFILE=$work/empty-home timeout 170 "$csfrog" ai export --to agents,claude) > "$work/cs-dep.log" 2>&1
cp "$p/dep/.frog/ai-export.json" "$work/cs-dep-record.json" 2>/dev/null
cp "$p/dep/.agents/skills/frogpkg-fixture-json/SKILL.md" "$work/cs-dep-skill.md" 2>/dev/null

# ── one program per run: each call prints "=== <name>", then the CLI's output, then "exit <code>" ──
write_boot() { # <file> <call>...
    local file=$1; shift
    {
        echo 'import Cli.Commands.{runCli};'
        echo 'import Cli.SkillSheets.{sheetKindLines, sheetTable, SheetSpec};'
        for c in "$@"; do
            echo "print(\"=== ${c%%|*}\");"
            echo "print(\"exit \${runCli([${c#*|}])}\");"
        done
        echo 'print("=== kinds");'
        echo 'for (line in sheetKindLines()) { print(line); }'
        echo 'for (s in sheetTable()) { print("sheet ${s.name} ${s.kinds.length}"); }'
        echo 'print("exit 0");'
    } > "$file"
}
run_boot() { # <boot> <log> [FROG_AI_HOME]
    if [ -n "${3:-}" ]; then
        (cd "$src" && FROG_AI_HOME="$3" FROG_CWD="$p" FROG_REPO_ROOT="$root" USERPROFILE="$home" HOME="$home" \
            timeout 600 "$csfrog" run --il "$1" < /dev/null > "$2" 2>&1)
    else
        (cd "$src" && env -u FROG_AI_HOME FROG_CWD="$p" FROG_REPO_ROOT="$root" USERPROFILE="$work/empty-home" \
            HOME="$work/empty-home" timeout 600 "$csfrog" run --il "$1" < /dev/null > "$2" 2>&1)
    fi
    echo "hosted run $(basename "$1") exited $? (log: $2)"
}
write_boot "$src/first_boot.flet" \
    "plain|\"ai\", \"skills\", \"$p/plain\"" \
    "edited|\"ai\", \"skills\", \"$p/edited\"" \
    "user|\"ai\", \"skills\", \"--user\"" \
    "tooled|\"ai\", \"skills\", \"$p/tooled\"" \
    "dep|\"ai\", \"skills\", \"$p/dep\""
run_boot first_boot.flet "$work/first.log" "$ai"

# Between the runs: what the first wrote, a sheet edited by hand, the native tool accepted, the code blocks cut out.
snapshot() { (cd "$1" && find . -type f -print0 | sort -z | xargs -0 sha256sum); }
snapshot "$p/plain" > "$work/plain-1.sha"
cp "$p/edited/.agents/skills/froglet/sheets/classes.md" "$work/classes-generated.md" 2>/dev/null
printf '\nMy own note about classes.\n' >> "$p/edited/.agents/skills/froglet/sheets/classes.md"
cp "$p/edited/.agents/skills/froglet/sheets/classes.md" "$work/classes-edited.md"
mkdir -p "$home/.frog/tools"
printf '{\n  "formatVersion": 1,\n  "tools": {\n    "fixture.lint": [\n      "sha256:3333333333333333333333333333333333333333333333333333333333333333"\n    ]\n  }\n}\n' > "$home/.frog/tools/native-consent.json"

# Each block of each sheet becomes a file, checked with `--no-fix` (a block must compile as written, not once frog
# check has repaired it): a block under "### <file> (starter...)" keeps its file name, in one folder
# shared by the starters' files (app.fletx includes app.moss, counter_test.flet imports counter); the others are
# ex<n>.flet in a folder per sheet.
blocks=$work/blocks
mkdir -p "$blocks/starters"
printf 'project blocks {\n    include std\n    capability fs "saves"\n}\n' > "$blocks/starters/project.pad"
for sheet in "$p"/plain/.agents/skills/froglet/sheets/*.md; do
    name=$(basename "$sheet" .md)
    mkdir -p "$blocks/$name"
    printf 'project blocks {\n    include std\n}\n' > "$blocks/$name/project.pad"
    awk -v dir="$blocks/$name" -v shared="$blocks/starters" '
        /^### / { split(substr($0, 5), w, " "); file = (w[1] ~ /\.(flet|fletx|moss)$/) ? w[1] : ""; next }
        /^```(froglet|fletx|moss)$/ { n++; out = (file != "") ? shared "/" file : dir "/ex" n ".flet"; inb = 1; d = out; sub(/\/[^\/]*$/, "", d); system("mkdir -p \"" d "\""); printf "" > out; next }
        /^```$/ && inb { inb = 0; close(out); next }
        inb { print > out }
    ' "$sheet"
done
find "$blocks" \( -name '*.flet' -o -name '*.fletx' \) | sort > "$work/blocks.txt"
calls=("plain|\"ai\", \"skills\", \"$p/plain\"" "edited|\"ai\", \"skills\", \"$p/edited\""
    "consent|\"ai\", \"skills\", \"$p/tooled-consent\"" "consent-again|\"ai\", \"skills\", \"$p/tooled-consent\"")
i=0
while IFS= read -r f; do
    i=$((i + 1))
    calls+=("block-$i|\"check\", \"--no-fix\", \"$f\"")
done < "$work/blocks.txt"
write_boot "$src/second_boot.flet" "${calls[@]}"
run_boot second_boot.flet "$work/second.log" "$ai"
snapshot "$p/plain" > "$work/plain-2.sha"
write_boot "$src/missing_boot.flet" "missing|\"ai\", \"skills\", \"$p/missing\""
run_boot missing_boot.flet "$work/missing.log"

# The output of one call, without the C# compiler's warnings about the CLI's own sources.
section_of() { # <log> <name>
    awk -v s="=== $2" '$0 == s {f = 1; next} /^=== / {f = 0} f' "$1" |
        awk '/^warning FLET[0-9]+: /{skip=1; next} skip && (/^ *-->/ || /^ *[0-9]* *\|/ || /^ *\|/ || /^ *= /|| /^$/){next} {skip=0; print}'
}
total=0
failed=0
check() { # <name> <condition as a command…>
    local name=$1; shift
    total=$((total + 1))
    if "$@" >/dev/null 2>&1; then echo "ok   $name"; else echo "FAIL $name"; failed=$((failed + 1)); fi
}
has() { section_of "$work/$1.log" "$2" | grep -qF -- "$3"; }
lacks() { ! section_of "$work/$1.log" "$2" | grep -qF -- "$3"; }
exits() { section_of "$work/$1.log" "$2" | tail -n 1 | grep -qx "exit $3"; }

skill=$p/plain/.agents/skills/froglet/SKILL.md
sheets=$p/plain/.agents/skills/froglet/sheets
uskill=$home/.claude/skills/froglet

index_complete() { # every sheet has its line in SKILL.md, every line of the index names a sheet that is there
    local s
    for s in "$sheets"/*.md; do grep -qF "\`sheets/$(basename "$s")\`" "$skill" || return 1; done
    for s in $(grep -o '`sheets/[a-z-]*\.md`' "$skill" | tr -d '`'); do test -s "$p/plain/.agents/skills/froglet/$s" || return 1; done
}
sheets_shaped() { # each sheet: a title, rules or examples, and no more than 90 lines
    local s
    for s in "$sheets"/*.md; do
        head -1 "$s" | grep -q '^# ' || return 1
        grep -q '^## \(Rules\|Examples\)$' "$s" || return 1
        test "$(wc -l < "$s")" -le 90 || return 1
    done
}
every_sheet_has_example() { local s; for s in "$sheets"/*.md; do grep -q '^```\(froglet\|fletx\|moss\)$' "$s" || return 1; done; }
blocks_pass() {
    local n=0 ok=0 j
    n=$(wc -l < "$work/blocks.txt")
    for j in $(seq 1 "$n"); do
        if section_of "$work/second.log" "block-$j" | tail -n 1 | grep -qx "exit 0"; then ok=$((ok + 1)); else echo "  block $j: $(sed -n "${j}p" "$work/blocks.txt")" >&2; fi
    done
    echo "  $ok of $n code blocks pass frog check" >&2
    [ "$n" -gt 0 ] && [ "$ok" -eq "$n" ]
}
moss_checked() { grep -q 'include "app.moss"' "$blocks/starters/app.fletx" && test -s "$blocks/starters/app.moss"; }

# ── the completeness check: the compiler's syntax kinds against the table of Cli/SkillSheets.flet ──
syntax_kinds() { # <SyntaxKind.flet> <MossSyntax.flet>: every node kind (not a token nor a keyword), one per line
    awk '/export enum SyntaxKind/{f=1; next} f && /^}/{f=0} f' "$1" | sed 's,//.*,,' | tr ',' '\n' |
        sed 's/[[:space:]]//g' | grep -v '^$' | grep -v 'Token$' | grep -v 'Keyword$'
    grep -o 'class [A-Za-z]* extends Moss\(Item\|Member\)Node' "$2" | awk '{print $2}'
}
table_kinds() { section_of "$work/first.log" kinds | grep -P '^\w+\t' | cut -f1 | sort -u; }
complete() { # <file of syntax kinds>: fails when a kind has no sheet, a sheet has no kind, or the table names no kind
    local missing extra empty
    missing=$(comm -23 <(sort -u "$1") <(table_kinds))
    extra=$(comm -13 <(sort -u "$1") <(table_kinds))
    empty=$(section_of "$work/first.log" kinds | awk '$1 == "sheet" && $3 == 0 {print $2}')
    [ -n "$missing" ] && echo "  kinds with no sheet: $missing" >&2
    [ -n "$extra" ] && echo "  table kinds the compiler does not have: $extra" >&2
    [ -n "$empty" ] && echo "  sheets with no kind: $empty" >&2
    [ -z "$missing$extra$empty" ]
}
syntax_kinds "$root/Tools/FletSelfHost/Syntax/SyntaxKind.flet" "$root/Tools/FletSelfHost/Moss/MossSyntax.flet" > "$work/kinds.txt"
# The same check with one kind added to a copy of the enum, as tomorrow's compiler would: it must fail.
sed 's/ForeignImportDeclaration,/ForeignImportDeclaration, FrobnicateExpression,/' "$root/Tools/FletSelfHost/Syntax/SyntaxKind.flet" > "$work/SyntaxKind-plus.flet"
syntax_kinds "$work/SyntaxKind-plus.flet" "$root/Tools/FletSelfHost/Moss/MossSyntax.flet" > "$work/kinds-plus.txt"
incomplete_detected() { ! complete "$work/kinds-plus.txt"; }
sheet_files_match_table() { diff <(ls "$sheets" | sed 's/\.md$//' | sort) <(section_of "$work/first.log" kinds | awk '$1 == "sheet" {print $2}' | sort); }

# ── the rule-line check: every rule line of the AI folder's text is in at least one sheet, word for word ──
rule_lines() { # <froglet-rules.md>: each line starting with "- " under a "## " heading, without its <!-- ex: --> comment
    awk '/^## /{f = 1; next} f && /^- /' "$1" | sed 's/ <!--.*$//'
}
rules_placed() { # <froglet-rules.md> <report file>: fails when a rule line is in no sheet; the report names each one
    local line n=0 missing=0
    : > "$2"
    while IFS= read -r line; do
        n=$((n + 1))
        if ! cat "$sheets"/*.md | grep -qxF -- "$line"; then
            echo "rule line in no sheet: $line" >> "$2"
            missing=$((missing + 1))
        fi
    done < <(rule_lines "$1")
    echo "$((n - missing)) of $n rule lines are in a sheet" >> "$2"
    [ "$n" -gt 0 ] && [ "$missing" -eq 0 ]
}
# The same check on a copy of the rules text with one more rule line, as tomorrow's text would have: it must fail and
# name that line.
extra_rule='- `Frobnicate.all(xs)` runs every frob at once.'
awk -v extra="$extra_rule <!-- ex: async-frobnicate -->" '{print} /^## Async, pools and actors$/{print extra}' \
    "$ai/text/froglet-rules.md" > "$work/froglet-rules-plus.md"
missing_rule_detected() {
    ! rules_placed "$work/froglet-rules-plus.md" "$work/rules-plus.txt" &&
        grep -qxF -- "rule line in no sheet: $extra_rule" "$work/rules-plus.txt" &&
        test "$(grep -c '^rule line in no sheet: ' "$work/rules-plus.txt")" -eq 1
}
# The async section's lines citing a worker, actor, sync or stream example: in actors.md, never in async.md (the async
# sheet carrying them did worse on async tasks).
actor_lines() {
    awk '/^## /{f = ($0 == "## Async, pools and actors"); next} f && /^- / && /<!-- ex: std-(workers|actors|sync|streams)-/' \
        "$ai/text/froglet-rules.md" | sed 's/ <!--.*$//'
}
actor_lines_split() { # <report file>
    local line n=0 wrong=0
    : > "$1"
    while IFS= read -r line; do
        n=$((n + 1))
        grep -qxF -- "$line" "$sheets/actors.md" || { echo "not in actors.md: $line" >> "$1"; wrong=$((wrong + 1)); }
        if grep -qxF -- "$line" "$sheets/async.md"; then echo "in async.md: $line" >> "$1"; wrong=$((wrong + 1)); fi
    done < <(actor_lines)
    echo "$n lines of the async section cite a worker, actor, sync or stream example" >> "$1"
    [ "$n" -gt 0 ] && [ "$wrong" -eq 0 ]
}

# ── the rules-in-skill check: SKILL.md carries every rule line of the rules text, without its tags, before the index ──
rules_in_skill() { # <froglet-rules.md> <SKILL.md> <report file>: fails when a rule line is not a line of SKILL.md (the
    # report names each one), when SKILL.md holds an HTML comment, or when a rule line comes after the index
    local line at n=0 missing=0 last=0 index
    : > "$3"
    while IFS= read -r line; do
        n=$((n + 1))
        at=$(grep -nxF -- "$line" "$2" | head -n 1 | cut -d: -f1)
        if [ -z "$at" ]; then
            echo "rule line not in SKILL.md: $line" >> "$3"
            missing=$((missing + 1))
        elif [ "$at" -gt "$last" ]; then
            last=$at
        fi
    done < <(rule_lines "$1")
    echo "$((n - missing)) of $n rule lines are in SKILL.md" >> "$3"
    index=$(grep -n '^## Sheets' "$2" | head -n 1 | cut -d: -f1)
    if [ -n "$index" ] && [ "$last" -gt "$index" ]; then echo "a rule line comes after the index of the sheets" >> "$3"; return 1; fi
    if grep -qF -- '<!--' "$2"; then echo "SKILL.md holds an HTML comment" >> "$3"; return 1; fi
    [ "$n" -gt 0 ] && [ "$missing" -eq 0 ]
}

tool_skill=$p/tooled/.agents/skills/frogpkg-tool-fixture-lint/SKILL.md
nonceless() { sed -E 's/THIRD-PARTY SKILL [0-9a-f]{12}/THIRD-PARTY SKILL <nonce>/' "$1"; }
same_as_csharp() { # <ours> <C#'s>: the same bytes but the random nonce
    test -s "$2" && diff <(nonceless "$1") <(nonceless "$2");
}
lint_entry='"lint": { "type": "stdio", "command": "frog", "args": ["x", "lint", "mcp"] }'

check "sheets: frog ai skills exits 0" exits first plain 0
check "sheets: one sheet per structure, at least 18" test "$(ls "$sheets" | wc -l)" -ge 18
check "sheets: the same sheets in .claude/skills" diff -r "$sheets" "$p/plain/.claude/skills/froglet/sheets"
check "sheets: each has a title, rules or examples, at most 90 lines" sheets_shaped
check "sheets: each holds a code example" every_sheet_has_example
check "sheets: classes names init and the Kotlin mistake" grep -q 'class P(val x: Int)' "$sheets/classes.md"
check "sheets: errors names Result and catch" grep -q 'Err(' "$sheets/errors.md"
check "sheets: screens and styles are there" test -s "$sheets/screens.md" -a -s "$sheets/styles.md"
check "SKILL.md: an index line for every sheet, and every line names a sheet" index_complete
check "SKILL.md: still says frog check, frog fix, frog example" grep -q 'frog fix' "$skill"
check "SKILL.md: and frog example" grep -q 'frog example <word>' "$skill"
check "SKILL.md: the same in .claude/skills" cmp "$skill" "$p/plain/.claude/skills/froglet/SKILL.md"
check "SKILL.md: every rule line of froglet-rules.md, tags removed, before the index" rules_in_skill "$ai/text/froglet-rules.md" "$skill" "$work/rules-in-skill.txt"
grep -m 3 -v '^[0-9]* of [0-9]* rule lines' "$work/rules-in-skill.txt" | sed 's/^/  /'
grep '^[0-9]* of [0-9]* rule lines' "$work/rules-in-skill.txt" | sed 's/^/  /'
check "blocks: every code block of every sheet passes frog check" blocks_pass
check "blocks: the style block is checked through the screen that includes it" moss_checked
check "complete: every syntax kind has a sheet, every sheet a kind" complete "$work/kinds.txt"
check "complete: a kind added to SyntaxKind makes the check fail" incomplete_detected
check "complete: every sheet of the table is written" sheet_files_match_table
check "rule lines: every rule line of froglet-rules.md is in a sheet, word for word" rules_placed "$ai/text/froglet-rules.md" "$work/rules.txt"
sed 's/^/  /' "$work/rules.txt"
check "rule lines: a rule line added to a copy of the text makes the check fail, naming it" missing_rule_detected
sed 's/^/  /' "$work/rules-plus.txt"
check "rule lines: the async section's worker, actor, channel and stream lines are in actors, not in async" actor_lines_split "$work/actor-lines.txt"
sed 's/^/  /' "$work/actor-lines.txt"
check "again: a second run writes the same bytes" cmp "$work/plain-1.sha" "$work/plain-2.sha"
check "again: and says the skill and the sheets are up to date" has second plain "kept .agents/skills/froglet/sheets/ (20 sheets, up to date)"
check "edited: a sheet edited by hand is kept" cmp "$work/classes-edited.md" "$p/edited/.agents/skills/froglet/sheets/classes.md"
check "edited: and said, with what to do" has second edited "kept .agents/skills/froglet/sheets/classes.md: changed since frog wrote it"
check "edited: the other copy, not edited, is up to date" cmp "$work/classes-generated.md" "$p/edited/.claude/skills/froglet/sheets/classes.md"
check "user: --user writes the skill in ~/.claude/skills" test -s "$uskill/SKILL.md"
check "user: with its sheets" test "$(ls "$uskill/sheets" | wc -l)" -ge 18
check "user: says the full path" has first user "wrote $uskill/SKILL.md"
check "missing: exits 0" exits missing missing 0
check "missing: SKILL.md is still written" test -s "$p/missing/.agents/skills/froglet/SKILL.md"
check "missing: no sheet and no index" test ! -e "$p/missing/.agents/skills/froglet/sheets" -a -z "$(grep 'sheets/' "$p/missing/.agents/skills/froglet/SKILL.md")"
check "missing: one line says what is missing and how to get it" test "$(section_of "$work/missing.log" missing | grep -c 'note: no AI folder at .*installer')" -eq 1
check "missing: it names the folder it looked in" has missing missing "$work/empty-home/.frog/ai"
check "tool: the accepted skill of a declared tool is exported" test -s "$tool_skill"
check "tool: as the C# frog exports it, but the nonce" same_as_csharp "$tool_skill" "$p/tooled-cs/.agents/skills/frogpkg-tool-fixture-lint/SKILL.md"
check "tool: and in .claude/skills" same_as_csharp "$p/tooled/.claude/skills/frogpkg-tool-fixture-lint/SKILL.md" "$p/tooled-cs/.claude/skills/frogpkg-tool-fixture-lint/SKILL.md"
check "tool: AGENTS.md points at it between frog's markers" grep -qF -- '- fixture.lint: .agents/skills/frogpkg-tool-fixture-lint/SKILL.md' "$p/tooled/AGENTS.md"
check "no consent: no MCP entry for the native tool" bash -c "! grep -q '\"lint\"' '$p/tooled/.mcp.json'"
check "no consent: no AGENTS.md line for it" bash -c "! grep -q 'lint impact' '$p/tooled/AGENTS.md'"
check "no consent: says the one command to run" has first tooled 'run `frog x lint` once in a terminal'
check "no consent: grants nothing" test ! -e "$work/empty-home/.frog/tools/native-consent.json"
check "consent: the MCP entry is written" grep -qF -- "$lint_entry" "$p/tooled-consent/.mcp.json"
check "consent: froglet's entry stays" grep -qF -- '"froglet": { "type": "stdio", "command": "frog", "args": ["mcp"] }' "$p/tooled-consent/.mcp.json"
check "consent: AGENTS.md says when to call it (impact)" grep -qF -- '- `lint impact <symbol>` before changing a declaration' "$p/tooled-consent/AGENTS.md"
check "consent: and (find)" grep -qF -- '- `lint find "<words>"` before writing a new function' "$p/tooled-consent/AGENTS.md"
check "consent: a second run changes nothing" has second consent-again "kept .mcp.json (it registers froglet, lint)"
check "consent: and writes no skill again" lacks second consent-again "wrote .agents/skills/frogpkg"
check "dependency: after the C# frog's export, ours is up to date" has first dep "kept 2 exported skill files (up to date)"
check "dependency: the same skill file, byte for byte" cmp "$work/cs-dep-skill.md" "$p/dep/.agents/skills/frogpkg-fixture-json/SKILL.md"
check "dependency: the same record .frog/ai-export.json" cmp "$work/cs-dep-record.json" "$p/dep/.frog/ai-export.json"

echo "sizes (bytes lines):"
size_of() { printf '  %-28s %6s %4s\n' "$1" "$(wc -c < "$2")" "$(wc -l < "$2")"; }
size_of "SKILL.md" "$skill"
size_of "SKILL.md without the AI folder" "$p/missing/.agents/skills/froglet/SKILL.md"
for s in "$sheets"/*.md; do size_of "sheets/$(basename "$s")" "$s"; done
printf '  %-28s %6s %4s\n' "sheets, total" "$(cat "$sheets"/*.md | wc -c)" "$(cat "$sheets"/*.md | wc -l)"
echo "Skills.sh: $((total - failed)) of $total checks pass"
[ "$failed" -eq 0 ]
