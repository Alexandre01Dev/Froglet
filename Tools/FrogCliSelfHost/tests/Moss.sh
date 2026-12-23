#!/usr/bin/env bash
# Compares `frog check` of the frog written in Froglet (MOSS ported to Froglet, Tools/FletSelfHost/Moss) with the C#
# frog built with LilyFrame's MOSS compiler, step P3.10 of Tools/FrogletEvals/DESIGN-AI-FIRST.md:
#
# - every .moss file of the repository and the broken styles below (oops-*): the same diagnostics, code, line, column
#   and message, in the same order (less the follow-on errors the Froglet frog hides after a hinted FLET1202);
# - screens: a correct one (exit 0), an unknown style name, an unknown property, a wrong value, a wrong variant, a
#   wrong option, a missing .moss file: the same diagnostics and exit code;
# - apart, the hint lines of the Froglet frog (`= help:`), which the C# frog does not print: the nearest accepted forms;
# - a .fletx screen checks (exit 0), and `--format agent` says a style mistake in one line;
# - a page with a theme (`tokens @dark`, `@dark { }` blocks) builds, with the C#'s rules under the theme in its CSS.
#
#   Tools/FrogCliSelfHost/tests/Moss.sh <C# frog with MOSS> <work folder>
#
# <C# frog with MOSS>: Tools/FrogCli/bin/Debug/net10.0/frog built with
#   dotnet build Tools/FrogCli -c Debug -p:LilyFrameRoot=<LilyFrame checkout>
# (without MOSS it answers FLET1280 and every comparison fails). <work folder>: a new or empty folder. The C# frog
# checks the cases four at a time; the frog written in Froglet runs hosted on the C# frog's IL tier, as in
# FirstUse.sh. Takes four to eight minutes. One `ok` or `FAIL` line per check, then `N of M checks pass`; exit 0 when
# every check passes.
set -u
csfrog=$(cd "$(dirname "${1:?usage: Moss.sh <C# frog with MOSS> <work folder>}")" && pwd)/$(basename "$1")
work=${2:?usage: Moss.sh <C# frog with MOSS> <work folder>}
root=$(cd "$(dirname "$0")/../../.." && pwd)
mkdir -p "$work"
work=$(cd "$work" && pwd)
if [ -n "$(ls -A "$work" 2>/dev/null)" ]; then
    echo "Moss.sh: $work is not empty" >&2
    exit 2
fi

# ── the CLI's sources, assembled as Tools/FrogCliSelfHost/assemble.ps1 does (as FirstUse.sh) ──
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

# ── the cases: a folder each, main.flet (or a screen) beside app.moss ──
cases=$work/cases
names=()
add_moss_case() { # <name> <.moss file>
    mkdir -p "$cases/$1"
    cp "$2" "$cases/$1/app.moss"
    printf 'include "app.moss" as s;\nprint("x");\n' > "$cases/$1/main.flet"
    names+=("$1")
}
i=0
while IFS= read -r m; do
    i=$((i + 1))
    add_moss_case "repo-$i-$(basename "$(dirname "$m")")" "$root/$m"
done < <(cd "$root" && git ls-files '*.moss')

mkdir -p "$work/oops"
cat > "$work/oops/tokens.moss" <<'MOSS'
tokens {
  color.brand: #3366ff;
  space.m: 12px;
  space.m: 14px;
  size-a: 1px;
  size.a: 2px;
}
tokens @dark {
  color.brnd: #000;
  color.brand: #111;
  color.brand: #222;
}
tokens @blue { x: 1px; }
style card {
  padding: space.m;
  colr: red;
  color: color.brand;
  color: blue;
  margin: 5 apples;
  @wide { padding: 4px; }
  @huge { padding: 4px; }
  @windows11 { padding: 4px; }
  :hover { opacity: 2; }
}
style card { padding: 1px; }
style item extends crad { padding: 1px; }
style a extends b { }
style b extends a { }
MOSS
cat > "$work/oops/variants.moss" <<'MOSS'
style item {
  padding: 4px;
  variant selected { background: #eee; }
  variant selected { background: #ddd; }
  variant padding { color: red; }
  variant size: small | default medium | default large | small {
    small { padding: 2px; }
    huge { padding: 9px; }
    small { padding: 3px; }
  }
  when selected and size.tiny { color: red; }
  when size { color: red; }
  when selected.on { color: red; }
  when selected and selected { color: red; }
  when nope { color: red; }
  when selected { color: red; }
  when selected { color: blue; }
  when in pane:hovr { color: red; }
  when in panel { color: red; }
}
style child extends item {
  variant selected { color: red; }
  ::befor { color: red; }
  ::before { ::after { color: red; } }
}
MOSS
cat > "$work/oops/page.moss" <<'MOSS'
breakpoints { small: 0px; big: 600px; mid: 300px; ios: 9px; small: 1px; }
style x {
  animation: spinn 1s;
  @mid { color: red; }
  @big { color: red; }
  transition: colour 1s;
  font-weight: heavy;
  border-radius: 4px 4px 4px 4px 4px;
  width: -3px;
}
page {
  Button { color: red; }
  ::scrolbar { color: red; }
  ::scrollbar { :hover { color: red; } :first-child { color: blue; } }
  div { when selected { color: red; } when in x { color: red; } }
}
MOSS
cat > "$work/oops/keyframes.moss" <<'MOSS'
tokens { color.fg: #111; }
tokens @dark { color.fg: #eee; }
@keyframes spin { from { opacity: 0; } 120% { opacity: 1; } to { colr: red; } }
@keyframes spin { from { opacity: 0; } }
@keyframes none { 200% { opacity: 1; } }
style x {
  animation: spinn 1s;
  color: color.fg;
  @wide { color: color.fg; }
  @windows { background: color.fg; }
  @ios { color: color.fg; }
  ::before { :hover { color: red; } }
  ::-webkit-scrollbar-thumb { :hover { color: red; } }
  :first-child { color: red; }
  [data-x="y"] { color: red; }
  color: rgb(1, 2);
  padding: calc(4px + 2s);
  margin: var(--x);
}
MOSS
for m in "$work"/oops/*.moss; do add_moss_case "oops-$(basename "$m" .moss)" "$m"; done

style=$root/Examples/Froglet/fletx/styles/app.moss
screen_case() { # <name> <main.flet text> [no-moss]
    mkdir -p "$cases/$1"
    [ "${3:-}" = no-moss ] || cp "$style" "$cases/$1/app.moss"
    printf '%s\n' "$2" > "$cases/$1/main.flet"
    names+=("$1")
}
screen_case screen-correct 'include std.ui;
include "app.moss" as s;

print(className(s.card));
print(className(s.item(selected: true, size: ItemSize.large)));
print(tokens().colorText);'
sed -i 's/tokens()/s.tokens()/' "$cases/screen-correct/main.flet"
screen_case screen-style-name 'include std.ui;
include "app.moss" as s;

print(className(s.crad));'
screen_case screen-variant 'include std.ui;
include "app.moss" as s;

print(className(s.item(active: true)));'
screen_case screen-option 'include std.ui;
include "app.moss" as s;

print(className(s.item(size: ItemSize.huge)));'
screen_case screen-missing-moss 'include std.ui;
include "app.moss" as s;

print(className(s.card));' no-moss
screen_case screen-property 'include std.ui;
include "app.moss" as s;

print(className(s.card));'
printf 'style card {\n    text-shadow: 1px 1px #000\n    padding: 4px\n}\n' > "$cases/screen-property/app.moss"
screen_case screen-value 'include std.ui;
include "app.moss" as s;

print(className(s.card));'
printf 'style card {\n    font-weight: heavy\n    padding: 4 apples\n}\n' > "$cases/screen-value/app.moss"
mkdir -p "$cases/screen-fletx"
cp "$root"/Examples/Froglet/fletx/styles/app.fletx "$root"/Examples/Froglet/fletx/styles/app.moss "$cases/screen-fletx/"

# A theme in a page's CSS: a style and a page rule read tokens that `tokens @dark` restates, and theme blocks are
# written on `html` and in a style. Both frogs build the page; under the theme they write the same rules, class names
# aside (the C# one class per declaration, the Froglet frog one per style).
theme=$work/themecss
mkdir -p "$theme"
cat > "$theme/app.moss" <<'MOSS'
tokens {
    ink: #111111
    paper: #ffffff
    line: #cccccc
}

tokens @dark {
    ink: #eeeeee
    paper: #000000
}

page {
    html {
        color-scheme: light
        @dark { color-scheme: dark }
    }
    body {
        background: paper
        color: ink
        user-select: none
    }
}

style card {
    app-region: drag
    padding: 4px
    color: ink
    border: 1px solid line
    :hover { background: paper }
}

style note {
    color: ink
    @dark { color: #ff0000 }
}
MOSS
printf '%s\n' 'include std.dom;' 'include "app.moss" as s;' '' 'export fun start() {' '    document.body.append(App());' '}' '' \
    'export fun App(): Node {' '    return <div class={s.card}><p class={s.note}>Themed</p></div>;' '}' > "$theme/app.fletx"
printf '%s\n' '<!DOCTYPE html>' '<html lang="en">' '<head>' '<meta charset="utf-8">' '<title>Themes</title>' \
    '<link rel="stylesheet" href="app.css">' '</head>' '<body>' '<script type="application/froglet" src="app.fletx"></script>' \
    '</body>' '</html>' > "$theme/app.html"
(cd "$theme" && timeout 300 "$csfrog" build --target web . -o "$work/themecss-cs" > "$work/themecss-cs.log" 2>&1)

# ── the C# frog, four cases at a time: its output in cs.log, its exit code in cs.exit ──
printf '%s\n' "${names[@]}" | xargs -P 4 -I{} sh -c 'cd "$1/{}" && timeout 300 "$2" check main.flet > cs.log 2>&1; echo $? > cs.exit' _ "$cases" "$csfrog"

# ── the frog written in Froglet: one hosted program, each check between "=== <name>" and "exit <code>" ──
boot=$src/moss_boot.flet
{
    echo 'import Cli.Commands.{runCli};'
    for n in "${names[@]}"; do
        echo "print(\"=== $n\"); print(\"exit \${runCli([\"check\", \"$cases/$n/main.flet\"])}\");"
    done
    echo "print(\"=== screen-fletx\"); print(\"exit \${runCli([\"check\", \"$cases/screen-fletx/app.fletx\"])}\");"
    echo "print(\"=== agent-style-name\"); print(\"exit \${runCli([\"check\", \"--format\", \"agent\", \"$cases/screen-style-name/main.flet\"])}\");"
    echo "print(\"=== themecss\"); print(\"exit \${runCli([\"build\", \"--target\", \"web\", \"$theme\", \"-o\", \"$work/themecss-fl\"])}\");"
} > "$boot"
(cd "$src" && FROG_CWD="$work" timeout 660 "$csfrog" run --il moss_boot.flet > "$work/run.log" 2>&1)
echo "hosted run exited $? (log: $work/run.log)"

section() { awk -v s="=== $1" '$0 == s {f = 1; next} /^=== / {f = 0} f' "$work/run.log"; }
# The errors of a `frog check` output, one line each: CODE file:line:col message (the file's name only).
errors() {
    awk '/^error [A-Z]+[0-9]+: /{sub(/^error /, ""); c = $0; next}
         c != "" && /^ *--> /{n = split($2, a, ":"); f = a[1]; sub(/.*\//, "", f);
             print substr(c, 1, index(c, ":") - 1) " " f ":" a[n-1] ":" a[n] " " substr(c, index(c, ":") + 2); c = ""}'
}
total=0
failed=0
check() { # <name> <condition as a command…>
    local name=$1; shift
    total=$((total + 1))
    if "$@" >/dev/null 2>&1; then echo "ok   $name"; else echo "FAIL $name"; failed=$((failed + 1)); fi
}
# The C#'s errors without those the Froglet frog hides on purpose: a FLET1213/FLET1218 on the line of a FLET1202 that
# got a hint is a follow-on of it (`ItemSize.huge`: 'huge'), Hints.flet withoutFollowOns.
expected_errors() { # <case>
    awk 'FNR == NR {shown[$0] = 1; split($2, a, ":"); if ($1 == "FLET1202") hinted[a[1] ":" a[2]] = 1; next}
         {split($2, a, ":"); if (($1 == "FLET1213" || $1 == "FLET1218") && (a[1] ":" a[2]) in hinted && !($0 in shown)) next; print}' \
        "$cases/$1/fl.txt" "$cases/$1/cs.txt"
}
same_errors() { # <case>: the same errors, in the same order
    errors < "$cases/$1/cs.log" > "$cases/$1/cs.txt"
    section "$1" | errors > "$cases/$1/fl.txt"
    expected_errors "$1" > "$cases/$1/cs-shown.txt"
    cmp -s "$cases/$1/cs-shown.txt" "$cases/$1/fl.txt" || { diff "$cases/$1/cs-shown.txt" "$cases/$1/fl.txt" | head -5 >&2; return 1; }
}
same_exit() { [ "$(cat "$cases/$1/cs.exit")" = "$(section "$1" | sed -n 's/^exit //p' | tail -1)" ]; }
has() { section "$1" | grep -qF -- "$2"; }
lacks() { ! section "$1" | grep -qF -- "$2"; }
for n in "${names[@]}"; do
    count=$(errors < "$cases/$n/cs.log" | wc -l)
    check "$n: same diagnostics as the C# frog ($count)" same_errors "$n"
    check "$n: same exit code" same_exit "$n"
done
check "screen-correct: exits 0" has screen-correct "exit 0"
check "screen-style-name: the C# reports FLET1213 on crad" grep -q "FLET1213" "$cases/screen-style-name/cs.txt"
check "screen-missing-moss: FLET1302" grep -q "^FLET1302 main.flet:2:1" "$cases/screen-missing-moss/cs.txt"
check "screen-property: LF1101 at app.moss:2:5" grep -q "^LF1101 app.moss:2:5" "$cases/screen-property/cs.txt"
check "screen-value: LF1102 and LF1105" sh -c "grep -q '^LF1102 ' '$cases/screen-value/cs.txt' && grep -q '^LF1105 ' '$cases/screen-value/cs.txt'"
check "hint: an unknown style names the nearest styles" has screen-style-name '= help: app.moss has no style `crad`; the nearest: `s.card`, `s.item`, `s.tokens`.'
check "hint: an unknown variant names the parameters with their types" has screen-variant '= help: `s.item` takes `size: ItemSize`, `selected: Bool`.'
check "hint: an unknown option names the options" has screen-option '= help: `ItemSize` has no option `huge`; the nearest: `ItemSize.large`, `ItemSize.small`, `ItemSize.medium`.'
check "hint: an unknown property without a near one names five properties" sh -c "section() { awk -v s='=== screen-property' '\$0 == s {f = 1; next} /^=== / {f = 0} f' '$work/run.log'; }; section | grep -q '= help: the nearest properties: \`[a-z-]*\`, \`[a-z-]*\`, \`[a-z-]*\`, \`[a-z-]*\`, \`[a-z-]*\`.'"
check "screen-fletx: a .fletx screen with its style checks" has screen-fletx "exit 0"
check "agent format: the style mistake in one line, with its hint" has agent-style-name 'main.flet:4:19 FLET1213 Undefined native property '"'"'crad'"'"'. app.moss has no style `crad`; the nearest: `s.card`'
check "agent format: the one name at edit distance 1 as a write line (to check)" has agent-style-name '  write: print(className(s.card));'
check "agent format: no FLET1202 on the alias, which exists" lacks agent-style-name "FLET1202 Undefined name 's'"
# Each declaration under a theme, one per line: the media query if any, the selector with its classes as .X, the
# declaration. The scope weighs an attribute in the C#'s rules and nothing in this frog's (Moss/MossCss.flet says why).
themed_rules() { # <css file>
    tr '}' '\n' < "$1" | sed -E 's/^@layer [^{]*\{//; s/^@media ([^{]*)\{/\1 /; s/\.(lf|moss)-[A-Za-z0-9_-]+/.X/g' |
        sed -E 's/:where\(:root\)(\[data-theme=[a-z]+\]|:not\(\[data-theme\]\))/:where(:root\1)/g' | grep 'data-theme' |
        awk -F'{' '{n = split($2, d, ";"); for (i = 1; i <= n; i++) if (d[i] != "") print $1 " {" d[i] "}"}' | sort -u
}
same_themed() {
    themed_rules "$work/themecss-cs/app.css" > "$work/themecss-cs.txt"
    themed_rules "$work/themecss-fl/app.css" > "$work/themecss-fl.txt"
    [ -s "$work/themecss-cs.txt" ] && cmp -s "$work/themecss-cs.txt" "$work/themecss-fl.txt" ||
        { diff "$work/themecss-cs.txt" "$work/themecss-fl.txt" | head -5 >&2; return 1; }
}
check "themecss: the page builds" has themecss "exit 0"
check "themecss: the same rules under the theme as the C# frog, class names aside" same_themed
check "themecss: a theme block on html is on the root itself" grep -qF 'html:where(:root[data-theme=dark]){color-scheme:dark;}' "$work/themecss-fl/app.css"
check "themecss: user-select and app-region with their -webkit- twins, as the C# writes them" sh -c "grep -qF -- '-webkit-user-select:none;user-select:none;' '$work/themecss-fl/app.css' && grep -qF -- '-webkit-app-region:drag;app-region:drag;' '$work/themecss-fl/app.css'"
check "themecss: a theme block the style writes wins over its themed token" sh -c "grep -c 'color:#ff0000' '$work/themecss-fl/app.css' | grep -qx 2"
echo "$((total - failed)) of $total checks pass"
[ "$failed" -eq 0 ]
