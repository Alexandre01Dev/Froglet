#!/usr/bin/env bash
# Checks `include "app.css" as css;` in the frog written in Froglet (Tools/FletSelfHost/Css): a CSS file, left as a
# browser reads it, gives one style per class, a yes/no variant per class that only appears beside it, a choice per
# `[data-name="value"]` of a class; a wrong class, variant or option is one diagnostic at the wrong name, naming the
# CSS file and the nearest names, in the human format, `--format agent` and `--format agent-line`.
#
#   Tools/FrogCliSelfHost/tests/Css.sh <C# frog> <work folder>
#
# <C# frog>: Tools/FrogCli/bin/Debug/net10.0/frog (any build: it only runs the frog written in Froglet, hosted on its IL
# tier, as Moss.sh and FirstUse.sh do). <work folder>: a new or empty folder; it keeps the assembled sources, the cases
# and run.log. Takes two to four minutes. One `ok` or `FAIL` line per check, then `N of M checks pass`; exit 0 when
# every check passes.
set -u
csfrog=$(cd "$(dirname "${1:?usage: Css.sh <C# frog> <work folder>}")" && pwd)/$(basename "$1")
work=${2:?usage: Css.sh <C# frog> <work folder>}
root=$(cd "$(dirname "$0")/../../.." && pwd)
mkdir -p "$work"
work=$(cd "$work" && pwd)
if [ -n "$(ls -A "$work" 2>/dev/null)" ]; then
    echo "Css.sh: $work is not empty" >&2
    exit 2
fi

# ── the CLI's sources, assembled as Tools/FrogCliSelfHost/assemble.ps1 does (as Moss.sh) ──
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
sed -i 's/^    capability process .*/&\n    capability env CC, CCMEL_CWD, FROG_CWD, FROGLET_CC, FROG_REPO_ROOT, HOME, INCLUDE, PWD, USERPROFILE, WINDIR, FROG_RUNTIME_GC_THRESHOLD\n    capability fs "\/"/' "$src/project.pad"

# ── the cases: a folder each ──
cases=$work/cases
mkdir -p "$cases"
example=$root/Examples/Froglet/include_css
mk() { mkdir -p "$cases/$1"; }

# The example of the brief: a .fletx screen right and wrong, and a .flet program printing the style values.
mk example
cp "$example/app.css" "$example/good.fletx" "$example/wrong.fletx" "$cases/example/"
mk values
cp "$example/app.css" "$cases/values/"
cat > "$cases/values/main.flet" <<'EOF'
include std.ui;
include "app.css" as css;

print("card=" + className(css.card));
print("badge=" + className(css.badge));
print("strong=" + className(css.badge(strong: true)));
print("both=" + className(css.badge(strong: true, tone: BadgeTone.amber)));
EOF
# camelCase: a class and a data- value that are not Froglet names.
mk names
cat > "$cases/names/app.css" <<'EOF'
.card-title { font-weight: 700; }
.card-title[data-text-size="extra-large"] { font-size: 2em; }
.card-title[data-text-size='small'] { font-size: 0.8em; }
.card-title.is-active { color: blue; }
EOF
cat > "$cases/names/main.flet" <<'EOF'
include std.ui;
include "app.css" as css;

print("title=" + className(css.cardTitle(isActive: true, textSize: CardTitleTextSize.extraLarge)));
EOF
# Two classes that give the same member; a class that gives a keyword; a variant and a choice with one name.
mk clash
printf '.card-title { color: red; }\n.box { }\n.cardTitle { color: blue; }\n' > "$cases/clash/app.css"
printf 'include std.ui;\ninclude "app.css" as css;\n\nprint(className(css.box));\n' > "$cases/clash/main.flet"
mk keyword
printf '.box { }\n.return { color: red; }\n' > "$cases/keyword/app.css"
cp "$cases/clash/main.flet" "$cases/keyword/"
mk parameter-clash
printf '.box { }\n.box.tone { }\n.box[data-tone="a"] { }\n' > "$cases/parameter-clash/app.css"
cp "$cases/clash/main.flet" "$cases/parameter-clash/"
# Files that do not parse: a block never closed, a } that closes nothing, a comment never closed.
mk unclosed
printf '.box { color: red; }\n@media (min-width: 600px) {\n  .card { color: blue; }\n' > "$cases/unclosed/app.css"
cp "$cases/clash/main.flet" "$cases/unclosed/"
mk stray
printf '.box { color: red; }\n  }\n' > "$cases/stray/app.css"
cp "$cases/clash/main.flet" "$cases/stray/"
mk comment
printf '.box { color: red; }\n/* never closed\n.card { }\n' > "$cases/comment/app.css"
cp "$cases/clash/main.flet" "$cases/comment/"
# An empty file; a file with only at-rules.
mk empty
: > "$cases/empty/app.css"
printf 'include std.ui;\ninclude "app.css" as css;\n\nprint("empty");\n' > "$cases/empty/main.flet"
printf 'include std.ui;\ninclude "app.css" as css;\n\nprint(className(css.card));\n' > "$cases/empty/use.flet"
mk at-rules
cat > "$cases/at-rules/app.css" <<'EOF'
@charset "utf-8";
@import url("theme.css") screen;
@font-face { font-family: "Frog"; src: url(frog.woff2) format("woff2"); }
@keyframes spin { from { transform: rotate(0deg); } to { transform: rotate(360deg); } }
@page :first { margin: 1in; }
@layer base, theme;
EOF
cp "$cases/empty/main.flet" "$cases/at-rules/"
cp "$cases/empty/use.flet" "$cases/at-rules/"
# Classes inside @media, @supports, @layer and @container count; inside @keyframes or @font-face there are none.
mk groups
cat > "$cases/groups/app.css" <<'EOF'
@media (min-width: 600px) { .wide { width: 100%; } }
@supports (display: grid) { @media screen { .grid { display: grid; } } }
@layer theme { .themed { color: red; } }
@container card (min-width: 300px) { .roomy { padding: 2em; } }
@keyframes pulse { 0% { opacity: 0; } 100% { opacity: 1; } }
@font-face { font-family: "x"; }
EOF
printf 'include std.ui;\ninclude "app.css" as css;\n\nprint(className(css.wide) + " " + className(css.grid) + " " + className(css.themed) + " " + className(css.roomy));\n' > "$cases/groups/main.flet"
# Comments, strings, escapes, selector lists, combinators, pseudo-classes, pseudo-elements, :not(), nesting.
mk selectors
cat > "$cases/selectors/app.css" <<'EOF'
/* a comment with .ghost { } inside */
.list > .row + .row ~ .cell, .list .note::before { content: "} .fake {"; }
.row:hover:not(.hidden) { color: red; }
.row:is(.only-in-is, .also) { color: red; }
a.link[href^="http"], .md\:flex, .w-1\/2 { color: blue; }
.panel { color: red;
  &.open { color: green; }
  &[data-side="left"] { left: 0; }
  & .title { font-weight: 700; }
  .footer { margin: 0; }
  @media (min-width: 600px) { &.large { width: 100%; } }
}
.esc\61pe { color: red; }
EOF
cat > "$cases/selectors/main.flet" <<'EOF'
include std.ui;
include "app.css" as css;

print(className(css.list) + "|" + className(css.row) + "|" + className(css.cell) + "|" + className(css.note) + "|" + className(css.link));
print(className(css.panel(open: true, wide: true, side: PanelSide.left)) + "|" + className(css.title) + "|" + className(css.footer) + "|" + className(css.escape));
EOF
printf 'include std.ui;\ninclude "app.css" as css;\n\nprint(className(css.hidden));\n' > "$cases/selectors/not.flet"
printf 'include std.ui;\ninclude "app.css" as css;\n\nprint(className(css.ghost));\n' > "$cases/selectors/ghost.flet"
# A class that is also alone stays a style of its own, not a variant.
mk alone
printf '.chip { }\n.bold { font-weight: 700; }\n.chip.bold { }\n' > "$cases/alone/app.css"
printf 'include std.ui;\ninclude "app.css" as css;\n\nprint(className(css.bold));\n' > "$cases/alone/main.flet"
printf 'include std.ui;\ninclude "app.css" as css;\n\nprint(className(css.chip(bold: true)));\n' > "$cases/alone/variant.flet"
# CRLF line ends, a BOM, a class used 1,000 times.
mk crlf
printf '.box { color: red; }\r\n.card {\r\n  color: blue;\r\n}\r\n.card.big { }\r\n' > "$cases/crlf/app.css"
printf 'include std.ui;\r\ninclude "app.css" as css;\r\n\r\nprint(className(css.card(big: true)));\r\nprint(className(css.crad));\r\n' > "$cases/crlf/main.flet"
mk crlf-unclosed
printf '.box { color: red; }\r\n\r\n.card {\r\n  color: blue;\r\n' > "$cases/crlf-unclosed/app.css"
cp "$cases/clash/main.flet" "$cases/crlf-unclosed/"
mk bom
printf '\xef\xbb\xbf.tile { color: red; }\n.tile[data-tone="ok"] { }\n' > "$cases/bom/app.css"
printf 'include std.ui;\ninclude "app.css" as css;\n\nprint(className(css.tile(tone: TileTone.ok)));\n' > "$cases/bom/main.flet"
mk thousand
for i in $(seq 1 1000); do printf '.item:nth-child(%d) { order: %d; }\n' "$i" "$i"; done > "$cases/thousand/app.css"
printf '.item.last { }\n' >> "$cases/thousand/app.css"
printf 'include std.ui;\ninclude "app.css" as css;\n\nprint(className(css.item(last: true)));\n' > "$cases/thousand/main.flet"
# The same file under two aliases; two files that define one class.
mk two-files
printf '.card { color: red; }\n.badge { }\n' > "$cases/two-files/a.css"
printf '.panel { }\n.card { color: blue; }\n' > "$cases/two-files/b.css"
printf 'include std.ui;\ninclude "a.css" as a;\ninclude "b.css" as b;\n\nprint(className(a.card));\n' > "$cases/two-files/main.flet"
# One program reads the styles of the files above (each under its own name, the example's under two aliases) and
# prints their values: built by the frog written in Froglet, run below.
mk runner
cp "$example/app.css" "$cases/runner/app.css"
for n in names groups selectors alone bom thousand; do cp "$cases/$n/app.css" "$cases/runner/$n.css"; done
cat > "$cases/runner/main.flet" <<'EOF'
include std.ui;
include "app.css" as css;
include "app.css" as again;
include "names.css" as names;
include "groups.css" as groups;
include "selectors.css" as sel;
include "alone.css" as alone;
include "bom.css" as bom;
include "thousand.css" as many;

print("card=" + className(css.card));
print("badge=" + className(css.badge));
print("strong=" + className(css.badge(strong: true)));
print("both=" + className(css.badge(strong: true, tone: BadgeTone.amber)));
print("again=" + className(again.card) + "|" + className(again.badge(tone: BadgeTone.green)));
print("title=" + className(names.cardTitle(isActive: true, textSize: CardTitleTextSize.extraLarge)));
print("groups=" + className(groups.wide) + " " + className(groups.grid) + " " + className(groups.themed) + " " + className(groups.roomy));
print("selectors=" + className(sel.list) + "|" + className(sel.row) + "|" + className(sel.cell) + "|" + className(sel.note) + "|" + className(sel.link));
print("nested=" + className(sel.panel(open: true, large: true, side: PanelSide.left)) + "|" + className(sel.title) + "|" + className(sel.footer) + "|" + className(sel.escape));
print("alone=" + className(alone.bold));
print("bom=" + className(bom.tile(tone: TileTone.ok)));
print("many=" + className(many.item(last: true)));
EOF
# The same values, read from the modules the frog written in Froglet generates for those files (written to vm/ by
# the hosted program below) and run by the C# frog's VM: `frog run` of the Froglet frog builds a native program,
# which this test does not need. Each program includes one generated module without an alias.
mkdir -p "$cases/vm"
vm_program() { # <name> <print lines>
    printf 'include std.ui;\ninclude "%s_css.flet";\n\n%s\n' "$1" "$2" > "$cases/vm/$1.flet"
}
vm_program app 'print("card=" + className(card()));
print("badge=" + className(badge()));
print("strong=" + className(badge(strong: true)));
print("both=" + className(badge(strong: true, tone: BadgeTone.amber)));
print("again=" + className(badge(tone: BadgeTone.green)));'
vm_program names 'print("title=" + className(cardTitle(isActive: true, textSize: CardTitleTextSize.extraLarge)));'
vm_program groups 'print("groups=" + className(wide()) + " " + className(grid()) + " " + className(themed()) + " " + className(roomy()));'
vm_program selectors 'print("selectors=" + className(list()) + "|" + className(row()) + "|" + className(cell()) + "|" + className(note()) + "|" + className(link()));
print("nested=" + className(panel(open: true, large: true, side: PanelSide.left)) + "|" + className(title()) + "|" + className(footer()) + "|" + className(escape()));'
vm_program alone 'print("alone=" + className(bold()));'
vm_program bom 'print("bom=" + className(tile(tone: TileTone.ok)));'
vm_program thousand 'print("many=" + className(item(last: true)));'
# A wrong class read in a call; a variant on a style with none; an option through the alias.
mk more-wrong
cp "$example/app.css" "$cases/more-wrong/"
cat > "$cases/more-wrong/main.flet" <<'EOF'
include std.ui;
include "app.css" as css;

print(className(css.card(strong: true)));
print(className(css.badge(tone: css.BadgeTone.amberr)));
print(className(css.zzz));
EOF

# ── the frog written in Froglet: one hosted program, each step between "=== <name>" and "exit <code>" ──
boot=$src/css_boot.flet
steps=()
step() { # <name> <runCli arguments, as Froglet string literals separated by commas>
    steps+=("print(\"=== $1\"); print(\"exit \${runCli([$2])}\");")
}
c=$cases
step good "\"check\", \"$c/example/good.fletx\""
step wrong "\"check\", \"$c/example/wrong.fletx\""
step wrong-agent "\"check\", \"--format\", \"agent\", \"$c/example/wrong.fletx\""
step wrong-agent-line "\"check\", \"--format\", \"agent-line\", \"$c/example/wrong.fletx\""
step wrong-fix "\"fix\", \"--dry-run\", \"$c/example/wrong.fletx\""
step runner-check "\"check\", \"$c/runner/main.flet\""
step clash "\"check\", \"$c/clash/main.flet\""
step clash-agent "\"check\", \"--format\", \"agent\", \"$c/clash/main.flet\""
step keyword "\"check\", \"$c/keyword/main.flet\""
step parameter-clash "\"check\", \"$c/parameter-clash/main.flet\""
step unclosed "\"check\", \"$c/unclosed/main.flet\""
step unclosed-agent-line "\"check\", \"--format\", \"agent-line\", \"$c/unclosed/main.flet\""
step stray "\"check\", \"$c/stray/main.flet\""
step comment "\"check\", \"$c/comment/main.flet\""
step empty "\"check\", \"$c/empty/main.flet\""
step empty-use "\"check\", \"$c/empty/use.flet\""
step at-rules "\"check\", \"$c/at-rules/main.flet\""
step at-rules-use "\"check\", \"$c/at-rules/use.flet\""
step selectors-not "\"check\", \"$c/selectors/not.flet\""
step selectors-ghost "\"check\", \"$c/selectors/ghost.flet\""
step alone-variant "\"check\", \"$c/alone/variant.flet\""
step crlf "\"check\", \"$c/crlf/main.flet\""
step crlf-unclosed "\"check\", \"$c/crlf-unclosed/main.flet\""
step two-files "\"check\", \"$c/two-files/main.flet\""
step more-wrong "\"check\", \"$c/more-wrong/main.flet\""
step more-wrong-agent "\"check\", \"--format\", \"agent\", \"$c/more-wrong/main.flet\""
step build-web "\"build\", \"--target\", \"web\", \"$c/example/good.fletx\""
for code in FLET1340 FLET1341 FLET1342 FLET1343 FLET1344 FLET1345; do
    step "explain-$code" "\"explain\", \"$code\""
done
{
    echo 'import Cli.Commands.{runCli};'
    echo 'import CompileDriver.{compileSource, CompiledSource};'
    echo 'import Hosting.FletHost.{FletHost};'
    echo 'import Cli.DefaultHostSurface.{defaultHostSurfaceText};'
    echo 'import Text.SourceText.{SourceText};'
    echo 'import Diagnostics.Diagnostic.{Diagnostic};'
    echo 'import Host.Files.{readAllText, writeAllText, FileText};'
    echo 'import Css.CssModule.{cssStyleClasses, cssStyleAttributes, cssApplyStyleSource, cssLoadModule, CssModuleResult};'
    echo ''
    echo '// The compiler with the CSS flag off: the host of the C# surface, MOSS on or off.'
    echo 'fun flagOff(path: String, moss: Bool) {'
    echo '    FletHost host = FletHost.parse(defaultHostSurfaceText());'
    echo '    host.mossProvider = moss;'
    echo '    FileText text = readAllText(path) as FileText;'
    echo '    CompiledSource compiled = compileSource(SourceText.fromCodes(text.text, text.codes, path), host);'
    echo '    for (d in compiled.diagnostics) {'
    echo '        print("${d.code} ${d.message}");'
    echo '    }'
    echo '}'
    echo ''
    echo '// The module the frog written in Froglet makes of a CSS file, written out for the C# frog to run.'
    echo 'fun writeModule(css: String, out: String) {'
    echo '    FileText text = readAllText(css) as FileText;'
    echo '    CssModuleResult result = cssLoadModule(SourceText.fromCodes(text.text, text.codes, css));'
    echo '    writeAllText(out, result.source ?? "// no module");'
    echo '}'
    for n in app names groups selectors alone bom thousand; do
        echo "writeModule(\"$c/runner/$n.css\", \"$c/vm/${n}_css.flet\");"
    done
    for s in "${steps[@]}"; do echo "$s"; done
    echo "print(\"=== flag-off-moss\"); flagOff(\"$c/values/main.flet\", true);"
    echo "print(\"=== flag-off\"); flagOff(\"$c/values/main.flet\", false);"
    echo 'print("=== reader");'
    echo 'print("classes " + cssStyleClasses("badge strong data-tone=green").join(","));'
    echo 'for (pair in cssStyleAttributes("badge strong data-tone=green data-size=big")) { print("attribute " + pair[0] + "=" + pair[1]); }'
    echo "writeAllText(\"$c/apply.flet\", \"include std.dom;\\ninclude std.ui;\\n\\n\" + cssApplyStyleSource(\"applyCssStyle\"));"
    echo "print(\"=== apply\"); print(\"exit \${runCli([\"check\", \"$c/apply.flet\"])}\");"
} > "$boot"
(cd "$src" && FROG_CWD="$work" timeout 660 "$csfrog" run --il css_boot.flet > "$work/run.log" 2>&1)
echo "hosted run exited $? (log: $work/run.log)"
# The programs over the generated modules, run by the C# frog: what they print goes in run.log under "=== vm".
{
    echo "=== vm"
    for n in app names groups selectors alone bom thousand; do
        (cd "$cases/vm" && timeout 60 "$csfrog" run "$n.flet" 2>&1)
        echo "exit $?"
    done
} >> "$work/run.log"

section() { awk -v s="=== $1" '$0 == s {f = 1; next} /^=== / {f = 0} f' "$work/run.log"; }
total=0
failed=0
check() { # <name> <condition as a command…>
    local name=$1; shift
    total=$((total + 1))
    if "$@" >/dev/null 2>&1; then echo "ok   $name"; else echo "FAIL $name"; failed=$((failed + 1)); fi
}
has() { section "$1" | grep -qF -- "$2"; }
hasnt() { ! section "$1" | grep -qF -- "$2"; }
exits() { [ "$(section "$1" | sed -n 's/^exit //p' | tail -1)" = "$2" ]; }
count() { [ "$(section "$1" | grep -c -- "$2")" = "$3" ]; }

# The example: the screen checks, the wrong screen says each mistake once, in each format.
check "good.fletx (.fletx) checks" exits good 0
check "wrong.fletx fails" exits wrong 1
check "human: three errors, one per mistake" has wrong "error: Compilation failed: 3 error(s)"
check "human: unknown class at the wrong name" has wrong "wrong.fletx:5:28"
check "human: unknown class names the CSS file and the nearest classes" has wrong '= help: the nearest classes of app.css: `css.card` (.card), `css.badge` (.badge).'
check "human: unknown class message" has wrong 'error FLET1343: `css.crad`: app.css has no class that gives the member `crad`.'
check "human: write line for the one class at distance 1" has wrong '= write: return <div class={css.card}>'
check "human: unknown variant" has wrong 'error FLET1344: `css.badge` has no parameter `bold`'
check "human: unknown variant lists what the style takes" has wrong '= help: `css.badge` takes `tone: BadgeTone` ([data-tone]), `strong: Bool` (.strong).'
check "human: unknown option" has wrong 'error FLET1345: `BadgeTone` has no option `gren`'
check "human: unknown option lists the options" has wrong '= help: the nearest options: `BadgeTone.green`, `BadgeTone.amber`.'
check "human: write line for the option" has wrong '= write: <span class={css.badge(tone: BadgeTone.green)}>Ready</span>'
check "human: no follow-on (css undefined)" hasnt wrong "Undefined name 'css'"
check "human: no follow-on (BadgeTone undefined)" hasnt wrong "Undefined name 'BadgeTone'"
check "human: no follow-on (attribute type, FLET1922)" hasnt wrong "FLET1922"
check "agent: one line per mistake" count wrong-agent ' FLET134[345] ' 3
check "agent: nothing else" count wrong-agent ' FLET[0-9]* ' 3
check "agent: unknown class in one line, with its hint" has wrong-agent 'wrong.fletx:5:28 FLET1343 `css.crad`: app.css has no class that gives the member `crad`. the nearest classes of app.css: `css.card` (.card), `css.badge` (.badge).'
check "agent: write line" has wrong-agent '  write: return <div class={css.card}>'
check "agent: unknown variant in one line" has wrong-agent 'wrong.fletx:6:32 FLET1344 '
check "agent: unknown option in one line" has wrong-agent 'wrong.fletx:7:48 FLET1345 '
check "agent-line: three diagnostics" count wrong-agent-line ' FLET134[345] ' 3
check "agent-line: the hints stand in for the line" hasnt wrong-agent-line '  line: '
check "fix --dry-run: the class repair is to check, not applied" has wrong-fix ':5 FLET1343, not applied:'
check "fix --dry-run: wrong.fletx is unchanged" cmp -s "$cases/example/wrong.fletx" "$example/wrong.fletx"
# The values: class names as written, the choice as a data- attribute.
check ".flet program reading eight CSS files checks" exits runner-check 0
check "value of a style" has vm "card=card"
check "value without arguments" has vm "badge=badge"
check "value of a variant" has vm "strong=badge strong"
check "value of a variant and a choice" has vm "both=badge strong data-tone=amber"
check "one file under two aliases checks" has runner-check "OK main.flet"
check "the C# frog ran every generated module" count vm "^exit 0" 7
check "camelCase class, variant, choice and value" has vm "title=card-title data-text-size=extra-large is-active"
check "classes in @media, @supports, @layer, @container count" has vm "groups=wide grid themed roomy"
check "lists, combinators, pseudo-elements, attributes" has vm "selectors=list|row|cell|note|link"
check "nesting with &: variant, choice, descendants, @media inside, escapes" has vm "nested=panel open data-side=left large|title|footer|escape"
check "a class also alone stays a style" has vm "alone=bold"
check "BOM: the first class is read" has vm "bom=tile data-tone=ok"
check "a class used 1,000 times" has vm "many=item last"
# Names that clash, keywords, files that do not parse.
check "two classes, one member: one diagnostic naming both" has clash "error FLET1341: The class '.card-title' and the class '.cardTitle' of app.css both give the name 'cardTitle' in Froglet: rename one."
check "the clash is at the second class, in the CSS file" has clash "app.css:3:2"
check "the clash once" count clash-agent ' FLET1341 ' 1
check "a class that gives a keyword" has keyword "error FLET1341: The class '.return' of app.css would be 'return' in Froglet, a keyword: rename it."
check "a variant and a choice that give one parameter" has parameter-clash "error FLET1341: The variant '.tone' of the class '.box' and the choice '[data-tone]' of the class '.box' in app.css both give the parameter 'tone' of 'box': rename one."
check "a block never closed: one diagnostic at its line and column" has unclosed "app.css:2:27"
check "a block never closed: the message" has unclosed "error FLET1340: app.css does not parse as CSS: this \`{\` is never closed"
check "a block never closed: only that one" has unclosed "error: Compilation failed: 1 error(s)"
check "agent-line: the parse error in one line" has unclosed-agent-line 'app.css:2:27 FLET1340 '
check "a } that closes no block, at its line and column" has stray "app.css:2:3"
check "a comment never closed" has comment "app.css:2:1"
check "empty CSS file checks" exits empty 0
check "empty CSS file: a member is an error that says the file has no class" has empty-use "= help: app.css has no class."
check "only at-rules: checks" exits at-rules 0
check "only at-rules: no member" has at-rules-use "FLET1343"
check "a class only in :not() is not a member" has selectors-not "FLET1343"
check "a class inside a comment is not a member" has selectors-ghost "FLET1343"
check "a class also alone is not a variant" has alone-variant "FLET1344"
check "CRLF: the variant works and the line of a mistake is right" has crlf "main.flet:5:21"
check "CRLF: one error" has crlf "error: Compilation failed: 1 error(s)"
check "CRLF: the column of a parse error" has crlf-unclosed "app.css:3:7"
check "two files define one class: said once, naming both" has two-files "error FLET1342: The class '.card' is in both a.css and b.css"
check "two files define one class: at the class in the second file" has two-files "b.css:2:2"
check "two files: one error only" has two-files "error: Compilation failed: 1 error(s)"
check "a style with no variant takes no argument" has more-wrong '= help: `css.card` takes no argument: app.css gives .card no variant and no choice.'
check "an option through the alias" has more-wrong 'error FLET1345: `css.BadgeTone` has no option `amberr`'
check "no write line when no class is at distance 1" has more-wrong-agent 'FLET1343 `css.zzz`'
check "three mistakes, three errors" count more-wrong-agent ' FLET134[345] ' 3
check "build --target web of the screen writes its page (feat/page-writer)" has build-web "Built the screens for the web"
for code in FLET1340 FLET1341 FLET1342 FLET1343 FLET1344 FLET1345; do
    check "frog explain $code" has "explain-$code" "$code: "
done
check "flag off, MOSS on: FLET1280 as before" has flag-off-moss "FLET1280 No source module provider handles '.css' files (claimed extensions: .moss)."
check "flag off, no provider: FLET1280 as before" has flag-off "FLET1280 No source module provider handles '.css' files (no extension is claimed by this host)."
check "reader: the classes of a style value" has reader "classes badge,strong"
check "reader: the data- attributes of a style value" has reader "attribute data-size=big"
check "the function that puts a style on an element checks" exits apply 0
echo "$((total - failed)) of $total checks pass"
[ "$failed" -eq 0 ]
