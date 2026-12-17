#!/usr/bin/env bash
# Checks `include "page.html" as page;` in the frog written in Froglet (Tools/FletSelfHost/Html,
# HANDOVER-include-html.md):
#
# - a page (a doctype, <html> or <body>): one typed handle per id, `page.more.onClick(...)`, a wrong id is FLET1771 at
#   its name with the nearest ids (and a `write:` line when exactly one id is one edit away), no follow-on error;
#   colliding ids FLET1772 with both places, a file it cannot read FLET1770 with its place, a handle's value written
#   as a property FLET1775; CRLF, a byte order mark, an empty file, a page with no id, 1,000 ids, one file under two
#   aliases, the host flag off;
# - `frog build --target web` writes the page with its module script and its stylesheet, and a real browser (headless
#   Chromium from the Playwright cache) clicks the counter twice and reads `Clicked 2 times`;
# - one web runtime (HANDOVER-web-runtime-one.md): the program's page loads main.js, which imports froglet-vm.js, the
#   same file a screen's page loads; no source imports Cli/WebRuntime.flet; Cli/PageRuntime.flet is what
#   web/generate.sh writes; a program that mixes Int and Float shows in the browser the text the C# frog prints;
# - a fragment (one root element): a component for a .fletx screen, the same function and instruction counts as the
#   .fletx component it stands for, an unknown parameter FLET1773 with the nearest names, `frog build --target web`
#   of the screen still refused;
# - each message in the three formats (human, agent, agent-line), and `frog explain` for each code.
#
#   Tools/FrogCliSelfHost/tests/Html.sh <C# frog> <work folder>
#
# <C# frog>: Tools/FrogCli/bin/Debug/net10.0/frog (it runs the frog written in Froglet on its IL tier, as Moss.sh
# does). <work folder>: a new or empty folder. One `ok`, `FAIL` or `skip` line per check, then `N of M checks pass`
# (a skipped check is not counted); exit 0 when every counted check passes. Takes three to five minutes.
set -u
csfrog=$(cd "$(dirname "${1:?usage: Html.sh <C# frog> <work folder>}")" && pwd)/$(basename "$1")
work=${2:?usage: Html.sh <C# frog> <work folder>}
root=$(cd "$(dirname "$0")/../../.." && pwd)
mkdir -p "$work"
work=$(cd "$work" && pwd)
if [ -n "$(ls -A "$work" 2>/dev/null)" ]; then
    echo "Html.sh: $work is not empty" >&2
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
sed -i 's/^    capability process .*/&\n    capability env CC, CCMEL_CWD, FROG_CWD, FROGLET_CC, FROG_REPO_ROOT, HOME, INCLUDE, PWD, USERPROFILE, WINDIR\n    capability fs "\/"/' "$src/project.pad"

# ── the cases ──
c=$work/cases
mkdir -p "$c"
cp "$root"/Examples/Froglet/include_html/counter.html "$root"/Examples/Froglet/include_html/counter.css \
   "$root"/Examples/Froglet/include_html/main.flet "$root"/Examples/Froglet/include_html/wrong.flet \
   "$root"/Examples/Froglet/include_html/badge.html "$root"/Examples/Froglet/include_html/screen.fletx "$c/"
cat > "$c/twonear.html" <<'HTML'
<!doctype html>
<p id="more">1</p><p id="mare">2</p>
HTML
printf 'include std.dom;\ninclude "twonear.html" as page;\npage.mxre.setText("x");\n' > "$c/twonear.flet"
cat > "$c/ids.html" <<'HTML'
<!DOCTYPE html>
<html>
<body>
<h1 id="main-title">Hi</h1>
<input id="name" type=text disabled>
<textarea id="notes">a <b> c</textarea>
<select id="pick"><option>a<option>b</select>
<form id="sign-in"><a id="home" href="/">home</a><img id="pic" src="a.png" alt="a"><button id="go">Go</button></form>
<script>if (1 < 2) { document.title = "<p id='not-an-id'>"; }</script>
<style>p > a { color: red; }</style>
<!-- <p id="commented"> -->
<ul><li id="first">one<li id="second">two</ul>
</body>
</html>
HTML
cat > "$c/ids.flet" <<'F'
include std.dom;
include "ids.html" as page;
include "ids.html" as again;

page.mainTitle.setText("x");
page.name.onInput(fun(e: Event) { print(page.name.value()); });
page.name.onChange(fun(e: Event) { page.name.setChecked(!page.name.checked()); });
page.notes.setValue(page.pick.value());
page.signIn.onSubmit(fun(e: Event) { e.preventDefault(); });
again.home.setHref(page.home.href() + "b");
page.pic.setAlt(page.pic.src());
page.go.setDisabled(page.name.disabled());
page.mainTitle.addClass("big");
page.mainTitle.removeClass("small");
page.mainTitle.setHidden(page.mainTitle.hasClass("big") && !page.first.hidden());
page.second.setAttribute("data-n", page.second.attribute("data-n") ?? "0");
page.second.removeAttribute("title");
Element raw = page.second.element();
print(raw.tagName);
F
printf 'include std.dom;\ninclude "ids.html" as page;\npage.notAnId.setText("x");\n' > "$c/script-id.flet"
printf '<!doctype html>\n<p id="a">1</p>\n<p id="a">2</p>\n' > "$c/dup.html"
printf 'include std.dom;\ninclude "dup.html" as page;\npage.a.setText("x");\n' > "$c/dup.flet"
printf '<!doctype html>\n<p id="main-title">1</p>\n<p id="mainTitle">2</p>\n' > "$c/clash.html"
printf 'include std.dom;\ninclude "clash.html" as page;\npage.mainTitle.setText("x");\n' > "$c/clash.flet"
printf '<!doctype html>\n<p id="class">3</p>\n' > "$c/keyword.html"
printf 'include std.dom;\ninclude "keyword.html" as page;\nprint(1);\n' > "$c/keyword.flet"
printf '<!doctype html>\n<body>\n<p id="a" class="x>1</p>\n' > "$c/quote.html"
printf 'include std.dom;\ninclude "quote.html" as page;\npage.a.setText("x");\npage.b.setText("y");\n' > "$c/quote.flet"
printf '<!doctype html>\n<body>\n<div id="a"><span>1</div>\n' > "$c/nest.html"
printf 'include std.dom;\ninclude "nest.html" as page;\npage.a.setText("x");\n' > "$c/nest.flet"
printf '<!doctype html>\n<body>\n<div id="a">1\n' > "$c/unclosed.html"
printf 'include std.dom;\ninclude "unclosed.html" as page;\npage.a.setText("x");\n' > "$c/unclosed.flet"
printf '<!doctype html>\n<body>\n<p id="a"' > "$c/tag.html"
printf 'include std.dom;\ninclude "tag.html" as page;\nprint(1);\n' > "$c/tag.flet"
: > "$c/empty.html"
printf 'include std.dom;\ninclude "empty.html" as page;\nprint(1);\n' > "$c/empty.flet"
printf '<!doctype html>\r\n<body>\r\n<p id="first">1</p>\r\n<p id="second">2</p>\r\n<p id="first">3</p>\r\n</body>\r\n' > "$c/crlf-dup.html"
printf 'include std.dom;\ninclude "crlf-dup.html" as page;\nprint(1);\n' > "$c/crlf-dup.flet"
printf '<!doctype html>\r\n<body>\r\n<p id="first">1</p>\r\n<p id="second">2</p>\r\n</body>\r\n' > "$c/crlf.html"
printf 'include std.dom;\r\ninclude "crlf.html" as page;\r\npage.first.setText("a");\r\npage.secnd.setText("x");\r\n' > "$c/crlf.flet"
printf '\xef\xbb\xbf<!doctype html>\n<p id="one">1</p><p id="one">2</p>\n' > "$c/bom-dup.html"
printf 'include std.dom;\ninclude "bom-dup.html" as page;\nprint(1);\n' > "$c/bom-dup.flet"
printf '\xef\xbb\xbf<!doctype html>\n<p id="one">1</p>\n' > "$c/bom.html"
printf 'include std.dom;\ninclude "bom.html" as page;\npage.one.setText("y");\n' > "$c/bom.flet"
printf '<!doctype html><p>no ids</p>\n' > "$c/noid.html"
printf 'include std.dom;\ninclude "noid.html" as page;\npage.x.setText("y");\n' > "$c/noid.flet"
printf 'include std.dom;\ninclude "noid.html" as page;\nprint(1);\n' > "$c/noid-ok.flet"
{
    echo '<!doctype html>'
    echo '<body>'
    for i in $(seq 1 1000); do echo "<p id=\"item-$i\">$i</p>"; done
    echo '</body>'
} > "$c/many.html"
printf 'include std.dom;\ninclude "many.html" as page;\npage.item1.setText("a");\npage.item1000.setText("b");\n' > "$c/many.flet"
printf 'include std.dom;\ninclude "many.html" as page;\npage.item1001.setText("b");\n' > "$c/many-wrong.flet"
printf 'include std.dom;\ninclude "ids.html" as page;\npage.mainTitle.text = "x";\n' > "$c/setter.flet"
printf 'include std.dom;\ninclude "ids.html" as page;\nString t = page.mainTitle.text;\nprint(t);\n' > "$c/getter.flet"
printf 'include std.dom;\ninclude "ids.html";\nprint(1);\n' > "$c/no-alias.flet"
mkdir -p "$c/nobody"
printf '<!doctype html>\n<title>t</title>\n<button id="b">b</button>\n' > "$c/nobody/page.html"
printf 'include std.dom;\ninclude "page.html" as page;\npage.b.onClick(fun(e: Event) { page.b.setText("ok"); });\n' > "$c/nobody/main.flet"
# Int and Float on a page: the same function in a program with a page (mix.flet) and in a plain one (mix-cli.flet)
mkdir -p "$c/mix"
printf '<!doctype html>\n<html>\n<body>\n<button id="go">Go</button>\n<p id="out">-</p>\n</body>\n</html>\n' > "$c/mix/mix.html"
cat > "$c/mix/calc.txt" <<'F'
fun describe(): String {
    Float half = 5.0 / 2.0;
    Float whole = 4.0 / 2.0;
    Int q = 7 / 2;
    Float scaled = Float(q) * 1.5;
    Int back = Int(scaled);
    Float sum = whole + half;
    List<Float> xs = [1.0, 2.0, 3.5];
    Float total = 0.0;
    for (x in xs) { total += x; }
    return "${q} ${whole} ${half} ${scaled} ${back} ${sum} ${total} ${7 % 3} ${-7 / 2} ${whole == 2.0}";
}
F
{ printf 'include std.dom;\ninclude "mix.html" as page;\n\n'; cat "$c/mix/calc.txt"
  printf '\npage.go.onClick(fun(e: Event) { page.out.setText(describe()); });\n'; } > "$c/mix/mix.flet"
{ cat "$c/mix/calc.txt"; printf '\nprint(describe());\n'; } > "$c/mix/mix-cli.flet"
# fragments
cat > "$c/Badge.fletx" <<'F'
include std.dom;

export fun Badge(label: String = "Badge", tone: String = "plain"): Node {
    return <span class="badge" data-tone={tone}>{label}</span>;
}
F
# A screen whose state is a list of records: the record's type name holds U+001F in the module's constants.
printf 'include std.dom;\n\nrecord Row { id: String }\n\nexport fun App(): Node {\n    state rows: List<Row> = [Row(id: "a"), Row(id: "b")];\n    return <ul class="rows">{for (r in rows) key(r.id) <li>{r.id}</li>}</ul>;\n}\n' > "$c/rec.fletx"
# Folders that already hold a froglet-vm.js the build cannot read a usage line from: one with no such line, one whose
# line was written for another runtime. Both must get the whole runtime.
mkdir -p "$work/web-foreign" "$work/web-other"
printf '// a runtime written by something else\n' > "$work/web-foreign/froglet-vm.js"
printf '/*fvm 1-2 n=std.str m=add o=0*/\n// a runtime of another frog\n' > "$work/web-other/froglet-vm.js"
cat > "$c/screen-fletx.fletx" <<'F'
include std.dom;
import Badge.{Badge};

export fun App(): Node {
    return <div><Badge label="Ready" tone="green" /></div>;
}
F
sed 's/label="Ready"/labl="Ready"/' "$c/screen.fletx" > "$c/screen-wrong.fletx"
cat > "$c/box.html" <<'HTML'
<div class="box" data-size="m" id="inner"><h2><slot name="title">Title</slot></h2><slot></slot><p>{x} &amp; & a < b</p></div>
HTML
cat > "$c/box.fletx" <<'F'
include std.dom;
include "box.html" as Box;

export fun App(): Node {
    return <main><Box title="Hi"><p>inside</p></Box><Box size="l"/></main>;
}
F
printf '<span class="badge"><script>x()</script></span>\n' > "$c/script.html"
printf '<span>a</span><span>b</span>\n' > "$c/two.html"
printf '<span data-label="x"><slot name="label">y</slot></span>\n' > "$c/twice.html"
printf 'include std.dom;\ninclude "script.html" as Bad;\n\nexport fun App(): Node {\n    return <div><Bad/></div>;\n}\n' > "$c/frag-script.fletx"
printf 'include std.dom;\ninclude "two.html" as Two;\n\nexport fun App(): Node {\n    return <div><Two/></div>;\n}\n' > "$c/frag-two.fletx"
printf 'include std.dom;\ninclude "twice.html" as Twice;\n\nexport fun App(): Node {\n    return <div><Twice/></div>;\n}\n' > "$c/frag-twice.fletx"

# with an included CSS file (feat/include-css): a style value on a handle, a component's data- parameter against the
# CSS file's choices, a class of the page its stylesheet misses by one letter
mkdir -p "$c/styled"
cat > "$c/styled/app.css" <<'F'
.card { display: flex; }
.badge { padding: 2px 8px; }
.badge.strong { font-weight: 700; }
.badge[data-tone="green"] { color: green; }
.badge[data-tone="amber"] { color: orange; }
F
cat > "$c/styled/styled.html" <<'F'
<!doctype html>
<html><head><link rel="stylesheet" href="app.css"></head>
<body>
  <div class="card">
    <p id="line" class="crad zzz">Plain</p>
    <button id="go">Go</button>
  </div>
</body></html>
F
cat > "$c/styled/styled.flet" <<'F'
include std.dom;
include "styled.html" as page;
include "app.css" as css;

page.go.onClick(fun(e: Event) {
    page.line.addStyle(css.badge(strong: true, tone: BadgeTone.green));
    page.line.setText(if (page.line.hasClass("strong") && page.line.attribute("data-tone") == "green") "Styled" else "Plain");
});
F
printf '<span class="badge" data-tone="green"><slot name="label">Ready</slot></span>\n' > "$c/styled/tone-badge.html"
for t in gren amber; do
    printf 'include std.dom;\ninclude "app.css" as css;\ninclude "tone-badge.html" as Badge;\n\nexport fun Screen(): Node {\n    return <div><Badge label="Go" tone="%s" /></div>;\n}\n' "$t" > "$c/styled/tone-$t.fletx"
done

# ── the frog written in Froglet: one hosted program, each step between "=== <name>" and "exit <code>" ──
boot=$src/html_boot.flet
{
    echo 'import Cli.Commands.{runCli};'
    echo 'import CompileDriver.{compileSource, CompiledSource};'
    echo 'import Hosting.FletHost.{FletHost};'
    echo 'import Cli.DefaultHostSurface.{defaultHostSurfaceText};'
    echo 'import Host.Files.{readAllText, FileText};'
    echo 'import Text.SourceText.{SourceText};'
    echo 'import Diagnostics.Diagnostic.{Diagnostic};'
    echo 'fun flagOff(path: String, moss: Bool): Int {'
    echo '    FletHost host = FletHost.parse(defaultHostSurfaceText());'
    echo '    host.mossProvider = moss;'
    echo '    FileText ft = readAllText(path) as FileText;'
    echo '    CompiledSource compiled = compileSource(SourceText.fromCodes(ft.text, ft.codes, path), host);'
    echo '    for (d in compiled.diagnostics) { print("${d.code} ${d.message}"); }'
    echo '    return compiled.diagnostics.length;'
    echo '}'
    step() { # <name> <arguments of runCli, as Froglet strings>
        echo "print(\"=== $1\"); print(\"exit \${runCli([$2])}\");"
    }
    for n in main ids script-id dup clash keyword quote nest unclosed tag empty crlf-dup crlf bom-dup bom noid noid-ok \
             many many-wrong setter getter no-alias twonear; do
        step "$n" "\"check\", \"$c/$n.flet\""
    done
    for n in wrong crlf setter quote dup; do
        step "agent-$n" "\"check\", \"--format\", \"agent\", \"$c/$n.flet\""
        step "line-$n" "\"check\", \"--format\", \"agent-line\", \"$c/$n.flet\""
    done
    step wrong "\"check\", \"$c/wrong.flet\""
    for n in screen screen-fletx screen-wrong box frag-script frag-two frag-twice; do
        step "$n" "\"check\", \"$c/$n.fletx\""
    done
    for n in screen-wrong frag-two; do
        step "agent-$n" "\"check\", \"--format\", \"agent\", \"$c/$n.fletx\""
        step "line-$n" "\"check\", \"--format\", \"agent-line\", \"$c/$n.fletx\""
    done
    step build "\"build\", \"--target\", \"web\", \"$c/main.flet\", \"-o\", \"$work/web\""
    step build-nobody "\"build\", \"--target\", \"web\", \"$c/nobody/main.flet\", \"-o\", \"$work/web-nobody\""
    step build-screen "\"build\", \"--target\", \"web\", \"$c/screen.fletx\", \"-o\", \"$work/web-screen\""
    step build-screen-keep "\"build\", \"--target\", \"web\", \"$c/screen.fletx\", \"-o\", \"$work/web-screen-keep\", \"--keep-all\""
    step build-keep "\"build\", \"--target\", \"web\", \"$c/main.flet\", \"-o\", \"$work/web-keep\", \"--keep-all\""
    step build-rec "\"build\", \"--target\", \"web\", \"$c/rec.fletx\", \"-o\", \"$work/web-rec\""
    step build-rec-keep "\"build\", \"--target\", \"web\", \"$c/rec.fletx\", \"-o\", \"$work/web-rec-keep\", \"--keep-all\""
    step build-shared-a "\"build\", \"--target\", \"web\", \"$c/main.flet\", \"-o\", \"$work/web-shared\""
    step build-shared-b "\"build\", \"--target\", \"web\", \"$c/screen.fletx\", \"-o\", \"$work/web-shared\""
    step build-foreign "\"build\", \"--target\", \"web\", \"$c/screen.fletx\", \"-o\", \"$work/web-foreign\""
    step build-other "\"build\", \"--target\", \"web\", \"$c/screen.fletx\", \"-o\", \"$work/web-other\""
    step build-mix "\"build\", \"--target\", \"web\", \"$c/mix/mix.flet\", \"-o\", \"$work/web-mix\""
    step run "\"run\", \"$c/main.flet\""
    step styled "\"check\", \"--warnings\", \"$c/styled/styled.flet\""
    step agent-styled "\"check\", \"--warnings\", \"--format\", \"agent\", \"$c/styled/styled.flet\""
    step styled-quiet "\"check\", \"$c/styled/styled.flet\""
    step build-styled "\"build\", \"--target\", \"web\", \"$c/styled/styled.flet\", \"-o\", \"$work/web-styled\""
    step tone-gren "\"check\", \"$c/styled/tone-gren.fletx\""
    step agent-tone-gren "\"check\", \"--format\", \"agent\", \"$c/styled/tone-gren.fletx\""
    step tone-amber "\"check\", \"$c/styled/tone-amber.fletx\""
    for code in FLET1770 FLET1771 FLET1772 FLET1773 FLET1774 FLET1775 FLET1776 FLET1777 FLET1778; do
        step "explain-$code" "\"explain\", \"$code\""
    done
    echo "print(\"=== flag-off\"); print(\"exit \${flagOff(\"$c/main.flet\", true)}\");"
    echo "print(\"=== flag-off-no-moss\"); print(\"exit \${flagOff(\"$c/main.flet\", false)}\");"
} > "$boot"
(cd "$src" && FROG_CWD="$work" timeout 690 "$csfrog" run --il html_boot.flet > "$work/run.log" 2>&1)
echo "hosted run exited $? (log: $work/run.log)"

section() { awk -v s="=== $1" '$0 == s {f = 1; next} /^=== / {f = 0} f' "$work/run.log"; }
total=0
failed=0
skipped=0
check() { # <name> <condition as a command…>
    local name=$1; shift
    total=$((total + 1))
    if "$@" >/dev/null 2>&1; then echo "ok   $name"; else echo "FAIL $name"; failed=$((failed + 1)); fi
}
skip() { echo "skip $1"; skipped=$((skipped + 1)); }
has() { section "$1" | grep -qF -- "$2"; }
hasnt() { ! section "$1" | grep -qF -- "$2"; }
exits() { [ "$(section "$1" | sed -n 's/^exit //p' | tail -1)" = "$2" ]; }
errors() { section "$1" | grep -cE '^error [A-Z]+[0-9]+:|^/.*:[0-9]+:[0-9]+ [A-Z]+[0-9]+ '; }
one_error() { [ "$(errors "$1")" = 1 ]; }
# The same "(N functions, M instructions)" for two checks that pass.
same_ok() {
    local a b
    a=$(section "$1" | sed -n 's/^OK [^ ]* //p')
    b=$(section "$2" | sed -n 's/^OK [^ ]* //p')
    [ -n "$a" ] && [ "$a" = "$b" ]
}

# a page and its handles
check "page: the counter checks" exits main 0
check "page: every handle type and its members check (input, textarea, select, form, a, img, button, li)" exits ids 0
check "page: one file under two aliases" has ids "OK ids.flet"
check "page: an id inside <script> or a comment is not a member" has script-id "FLET1771"
check "wrong id: one diagnostic" one_error wrong
check "wrong id: FLET1771 at the wrong name" has wrong "--> $c/wrong.flet:5:6"
check "wrong id: the message names the HTML file and the nearest id" has wrong "The page 'counter.html' has no element with the id 'mroe' (2 id(s); nearest: more)."
check "wrong id: no follow-on saying page is undefined" sh -c "! awk -v s='=== wrong' '\$0 == s {f = 1; next} /^=== / {f = 0} f' '$work/run.log' | grep -qE 'FLET120[24]|FLET1213|FLET1218'"
check "wrong id, human: the line to check" has wrong "= write: page.more.onClick(fun(e: Event) {"
check "wrong id, agent: one line" has agent-wrong "$c/wrong.flet:5:6 FLET1771 The page 'counter.html' has no element with the id 'mroe'"
check "wrong id, agent: write line" has agent-wrong "  write: page.more.onClick(fun(e: Event) {"
check "wrong id, agent-line: write line" has line-wrong "  write: page.more.onClick(fun(e: Event) {"
check "wrong id: no write line when two ids are one edit away" sh -c "! awk -v s='=== twonear' '\$0 == s {f = 1; next} /^=== / {f = 0} f' '$work/run.log' | grep -q 'write:'"
check "wrong id: two nearest ids named" has twonear "nearest: more, mare"
check "same id twice: FLET1772 with both places" has dup "error FLET1772: The id 'a' is given twice in this page, at 2:8 and 3:8"
check "same id twice: at the second one" has dup "--> $c/dup.html:3:8"
check "same id twice, agent" has agent-dup "$c/dup.html:3:8 FLET1772 The id 'a' is given twice"
check "same id twice, agent-line" has line-dup "$c/dup.html:3:8 FLET1772 The id 'a' is given twice"
check "two ids, one member: FLET1772 with both places" has clash "The ids 'main-title' at 2:8 and 'mainTitle' at 3:8 both give the member 'mainTitle'"
check "a keyword id: FLET1772" has keyword "The id 'class' at 2:8 cannot be a member of the page ('class' is a keyword)"
check "a quoted value never closed: FLET1770 at its quote" has quote "--> $c/quote.html:3:17"
check "a quoted value never closed: one diagnostic, the uses of the alias quiet" one_error quote
check "a quoted value never closed, agent" has agent-quote "$c/quote.html:3:17 FLET1770 The value of the attribute 'class' is never closed"
check "a quoted value never closed, agent-line" has line-quote "$c/quote.html:3:17 FLET1770"
check "an element closed by another end tag: FLET1770 at it" has nest "--> $c/nest.html:3:13"
check "an element never closed: FLET1770 at it" has unclosed "error FLET1770: The element <div> opened here is never closed"
check "a tag never closed: FLET1770" has tag "error FLET1770: The tag <p> is never closed"
check "an empty file: one diagnostic" sh -c "awk -v s='=== empty' '\$0 == s {f = 1; next} /^=== / {f = 0} f' '$work/run.log' | grep -q 'FLET1774' && [ \$(awk -v s='=== empty' '\$0 == s {f = 1; next} /^=== / {f = 0} f' '$work/run.log' | grep -c '^error FLET') = 1 ]"
check "CRLF: the places in the HTML file" has crlf-dup "at 3:8 and 5:8"
check "CRLF: a wrong id with its write line" has crlf "= write: page.second.setText(\"x\");"
check "CRLF, agent" has agent-crlf "$c/crlf.flet:4:6 FLET1771"
check "CRLF, agent-line" has line-crlf "  write: page.second.setText(\"x\");"
check "byte order mark: the column of the first line is not moved" has bom-dup "at 2:8 and 2:25"
check "byte order mark: the page checks" exits bom 0
check "a page with no id: a wrong name says so" has noid "(it has no id)"
check "a page with no id: checks when unused" exits noid-ok 0
check "1,000 ids: checks" exits many 0
check "1,000 ids: a wrong one" has many-wrong "error FLET1771: The page 'many.html' has no element with the id 'item1001' (1000 id(s); nearest: item100, item101, item1000"
check "a property written: FLET1775 with the certain line" has setter "= write: page.mainTitle.setText(\"x\");"
check "a property written, agent" has agent-setter "$c/setter.flet:3:16 FLET1775"
check "a property written, agent-line" has line-setter "  write: page.mainTitle.setText(\"x\");"
check "a property read: FLET1775 with the call" has getter "= write: String t = page.mainTitle.text();"
check "an include of a page without an alias: FLET1281" has no-alias "FLET1281"
check "flag off: FLET1280, .moss the only claimed extension" has flag-off "FLET1280 No source module provider handles '.html' files (claimed extensions: .moss)."
check "flag off, no provider at all: as before" has flag-off-no-moss "FLET1280 No source module provider handles '.html' files (no extension is claimed by this host)."

# the web page
check "build: exits 0" exits build 0
check "build: the page" test -f "$work/web/counter.html"
check "build: the module" test -f "$work/web/main.js"
check "build: the stylesheet copied" cmp -s "$work/web/counter.css" "$c/counter.css"
check "build: one module script, before </body>" sh -c "[ \$(grep -c '<script type=\"module\" src=\"./main.js\"></script>' '$work/web/counter.html') = 1 ] && grep -B1 '^</body></html>' '$work/web/counter.html' | grep -q 'main.js'"
check "build: the page otherwise unchanged" sh -c "grep -v 'main.js' '$work/web/counter.html' | cmp -s - '$c/counter.html'"
check "build: no index.html beside the page" test ! -f "$work/web/index.html"
check "build: a page with no </body> gets the script at its end" sh -c "tail -1 '$work/web-nobody/page.html' | grep -q 'main.js'"
check "one runtime: the program's module imports froglet-vm.js" grep -qx 'import {run} from "./froglet-vm.js";' "$work/web/main.js"
check "one runtime: froglet-vm.js is written beside the program's page" test -s "$work/web/froglet-vm.js"
# Each build writes the runtime cut to what its pages use (Cli/PageShake.flet); --keep-all writes all of it.
check "one runtime: with --keep-all, the program's page and the screen's page load the same froglet-vm.js" cmp -s "$work/web-keep/froglet-vm.js" "$work/web-screen-keep/froglet-vm.js"
check "one runtime: with --keep-all, froglet-vm.js has no usage line" sh -c "! head -1 '$work/web-keep/froglet-vm.js' | grep -q '^/\*fvm '"
for w in web:main web-screen:screen; do
    check "cut, ${w%%:*}: froglet-vm.js starts with the line that says what it was cut for" sh -c "head -1 '$work/${w%%:*}/froglet-vm.js' | grep -q '^/\*fvm [0-9]*-[0-9]* n=.* m=.* o=[0-9,]*\*/\$'"
    check "cut, ${w%%:*}: froglet-vm.js is smaller than the whole runtime" sh -c "[ \$(wc -c < '$work/${w%%:*}/froglet-vm.js') -lt \$(wc -c < '$work/web-keep/froglet-vm.js') ]"
    check "cut, ${w%%:*}: ${w#*:}.js is smaller than with --keep-all" sh -c "[ \$(wc -c < '$work/${w%%:*}/${w#*:}.js') -lt \$(wc -c < '$work/${w%%:*}-keep/${w#*:}.js') ]"
done
# The module is JSON as well as JavaScript: a record's type name holds U+001F, written \u001f (PageWriter jsonText).
for w in web-rec web-rec-keep; do
    check "json, $w: the build exits 0" exits "build-${w#web-}" 0
    check "json, $w: the record's type name is written as an escape, no raw control character" sh -c "grep -qF '\\u001f' '$work/$w/rec.js' && ! tr -d '\\n' < '$work/$w/rec.js' | LC_ALL=C grep -q '[[:cntrl:]]'"
    check "json, $w: the module given to run() parses as JSON" python3 -c "import json,sys; t=open(sys.argv[1],encoding='utf-8').read(); json.loads(t[t.index('= run(')+6:t.rindex(');')])" "$work/$w/rec.js"
done
# One folder, two builds: the runtime the second writes holds what both pages use (the first's usage line is read).
check "shared folder: the first build exits 0" exits build-shared-a 0
check "shared folder: the second build exits 0" exits build-shared-b 0
check "shared folder: the runtime keeps the program's natives (the screen calls no addEventListener)" sh -c "head -1 '$work/web-shared/froglet-vm.js' | grep -q 'addEventListener' && ! head -1 '$work/web-screen/froglet-vm.js' | grep -q 'addEventListener'"
check "shared folder: the runtime is still smaller than the whole one" sh -c "[ \$(wc -c < '$work/web-shared/froglet-vm.js') -lt \$(wc -c < '$work/web-keep/froglet-vm.js') ]"
check "a folder whose froglet-vm.js has no usage line gets the whole runtime" cmp -s "$work/web-foreign/froglet-vm.js" "$work/web-keep/froglet-vm.js"
check "a folder whose froglet-vm.js was cut for another runtime gets the whole runtime" cmp -s "$work/web-other/froglet-vm.js" "$work/web-keep/froglet-vm.js"
check "one runtime: no .mjs module any more" sh -c "! ls '$work/web' | grep -q '\\.mjs\$'"
check "one runtime: no source imports Cli.WebRuntime" sh -c "! grep -rq 'import Cli.WebRuntime' '$src'"
check "one runtime: Cli/PageRuntime.flet is what web/generate.sh writes" bash "$root/Tools/FrogCliSelfHost/web/generate.sh" --check
check "Int and Float: the page of a program that mixes them builds" exits build-mix 0
check "run: FLET1776 names frog build --target web" has run "error FLET1776: 'main.flet' includes the page 'counter.html', whose elements exist in a browser only: build it with \`frog build --target web main.flet -o out\`"
check "run: exits 1" exits run 1
for code in FLET1770 FLET1771 FLET1772 FLET1773 FLET1774 FLET1775 FLET1776; do
    check "explain $code" has "explain-$code" "$code: "
done

# fragments
check "fragment: the screen checks" exits screen 0
check "fragment: the same functions and instructions as the .fletx component" same_ok screen screen-fletx
check "fragment: an unknown parameter is FLET1773 with the nearest names" has screen-wrong "error FLET1773: The component 'Badge' ('badge.html') has no parameter 'labl' (it takes label, tone; nearest: label)."
check "fragment: at the parameter" has screen-wrong "--> $c/screen-wrong.fletx:7:24"
check "fragment: one diagnostic" one_error screen-wrong
check "fragment, agent" has agent-screen-wrong "$c/screen-wrong.fletx:7:24 FLET1773"
check "fragment, agent-line" has line-screen-wrong "$c/screen-wrong.fletx:7:24 FLET1773"
check "fragment: children, slots, data- parameters, {x} as text, an id inside" exits box 0
check "fragment: <script> refused at its place" has frag-script "--> $c/script.html:1:21"
check "fragment: two roots refused" has frag-two "error FLET1774: This HTML file is neither a page"
check "fragment: two roots, agent" has agent-frag-two "$c/two.html:1:15 FLET1774"
check "fragment: two roots, agent-line" has line-frag-two "$c/two.html:1:15 FLET1774"
check "fragment: a slot and a data- attribute of one name: FLET1772 with both places" has frag-twice "The parameter 'label' is given twice, at 1:34 and 1:7"
check "fragment: frog build --target web of the screen exits 0 (feat/page-writer)" exits build-screen 0
check "fragment: and its page is written where -o says" test -f "$work/web-screen/screen.html"

check "css: a style value on a handle checks" has styled "OK styled.flet"
check "css: a class one letter from a defined one is FLET1778, a warning, at it" has styled "warning FLET1778: The class 'crad' is defined by none of the stylesheets this page links (app.css); they define 'card'."
check "css: FLET1778 at the class in the HTML file" has agent-styled "$c/styled/styled.html:5:25 FLET1778"
check "css: a class far from every defined one is not warned about" hasnt styled "'zzz'"
check "css: without --warnings, no warning" hasnt styled-quiet "FLET1778"
check "css: the build" exits build-styled 0
check "css: the stylesheet copied" test -f "$work/web-styled/app.css"
check "css: a component's data- value outside the CSS file's choices is FLET1777" has tone-gren "error FLET1777: The component 'Badge' ('tone-badge.html') sets data-tone on .badge, which 'app.css' styles for green, amber: 'gren' is none of them; nearest: green."
check "css: FLET1777 at the value" has tone-gren "--> $c/styled/tone-gren.fletx:6:40"
check "css: FLET1777, one diagnostic" one_error tone-gren
check "css: FLET1777, agent, with the line to check" has agent-tone-gren '  write: return <div><Badge label="Go" tone="green" /></div>;'
check "css: a value the CSS file styles checks" has tone-amber "OK tone-amber.fletx"

# a real browser: the counter clicked twice
browser="${CAPTURE_BROWSER:-}"
if [ -z "$browser" ]; then
    for candidate in "$HOME"/.cache/ms-playwright/chromium_headless_shell-*/chrome-headless-shell-linux64/chrome-headless-shell \
                     "$HOME"/.cache/ms-playwright/chromium-*/chrome-linux64/chrome; do
        if [ -x "$candidate" ]; then browser="$candidate"; break; fi
    done
fi
libs="${CAPTURE_BROWSER_LIBS:-}"
if [ -z "$libs" ] && [ -d "$HOME/opt/chromium-libs/usr/lib/$(uname -m)-linux-gnu" ]; then
    libs="$HOME/opt/chromium-libs/usr/lib/$(uname -m)-linux-gnu"
fi
if [ -z "$browser" ] || ! command -v python3 >/dev/null 2>&1 || [ ! -f "$work/web/counter.html" ]; then
    skip "browser: no headless Chromium (or python3, or no page built): the counter is not clicked"
    skip "browser: no exception"
    skip "browser, --keep-all: the counter clicked twice"
    skip "browser, screen (cut runtime): the badge reads Ready"
    skip "browser, screen: no exception"
    skip "browser, shared folder: the program's page (built first) clicked twice"
    skip "browser, shared folder: the screen's page (built second) reads Ready"
    skip "browser, records: the list shows its two rows"
    skip "browser: addStyle sets the class and the data- attribute of a CSS style value"
    skip "browser, styled: no exception"
    skip "browser, Int and Float: the page shows what the C# frog prints"
    skip "browser, Int and Float: no exception"
else
    cat > "$work/click.py" <<'PYTHON'
# click.py <browser> <web folder> <page> <element id> <clicks> <text id>: serves the folder on 127.0.0.1, opens the
# page in a headless Chromium over its DevTools pipe, clicks the element with the mouse, prints "text: <text of the
# other element>" (a <text id> that starts with "." is a class: the first element with it), then the page's console
# messages and exceptions.
import fcntl, functools, json, os, shutil, signal, subprocess, sys, tempfile, threading, time
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer

browser, web, page, button, clicks, text_id = sys.argv[1:7]
work = tempfile.mkdtemp(prefix="html-browser.")


class Files(SimpleHTTPRequestHandler):
    extensions_map = {**SimpleHTTPRequestHandler.extensions_map, ".mjs": "text/javascript", ".css": "text/css"}

    def log_message(self, *args):
        pass


def high(fd):
    moved = fcntl.fcntl(fd, fcntl.F_DUPFD_CLOEXEC, 10)
    os.close(fd)
    return moved


to_r, to_w = (high(fd) for fd in os.pipe())
from_r, from_w = (high(fd) for fd in os.pipe())


def child():
    os.dup2(to_r, 3)
    os.dup2(from_w, 4)


chrome = subprocess.Popen(
    [browser, "--headless", "--no-sandbox", "--disable-gpu", "--remote-debugging-pipe",
     "--user-data-dir=" + os.path.join(work, "profile"), "--no-first-run", "--disable-extensions", "about:blank"],
    stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, close_fds=False,
    start_new_session=True, preexec_fn=child)
os.close(to_r)
os.close(from_w)
server = ThreadingHTTPServer(("127.0.0.1", 0), functools.partial(Files, directory=web))
threading.Thread(target=server.serve_forever, daemon=True).start()
writer = os.fdopen(to_w, "wb")
reader = os.fdopen(from_r, "rb")
cond = threading.Condition()
replies, events, counter = {}, [], [0]


def read():
    buffer = b""
    while True:
        chunk = reader.read1(65536)
        if not chunk:
            return
        buffer += chunk
        while b"\0" in buffer:
            raw, _, buffer = buffer.partition(b"\0")
            message = json.loads(raw)
            with cond:
                (replies.__setitem__(message["id"], message) if "id" in message else events.append(message))
                cond.notify_all()


threading.Thread(target=read, daemon=True).start()


def send(method, params=None, session=None):
    counter[0] += 1
    number = counter[0]
    message = {"id": number, "method": method, "params": params or {}}
    if session:
        message["sessionId"] = session
    writer.write(json.dumps(message).encode() + b"\0")
    writer.flush()
    deadline = time.monotonic() + 20
    with cond:
        while number not in replies:
            if time.monotonic() > deadline:
                raise RuntimeError(method + ": no answer")
            cond.wait(1)
        reply = replies.pop(number)
    if "error" in reply:
        raise RuntimeError(method + ": " + reply["error"].get("message", ""))
    return reply.get("result", {})


def evaluate(session, expression):
    result = send("Runtime.evaluate", {"expression": expression, "returnByValue": True}, session)
    return result.get("result", {}).get("value")


code = 0
try:
    target = send("Target.createTarget", {"url": "about:blank"})["targetId"]
    session = send("Target.attachToTarget", {"targetId": target, "flatten": True})["sessionId"]
    send("Runtime.enable", None, session)
    send("Page.navigate", {"url": "http://127.0.0.1:%d/%s" % (server.server_address[1], page)}, session)
    deadline = time.monotonic() + 15
    while time.monotonic() < deadline and evaluate(session, "document.readyState") != "complete":
        time.sleep(0.1)
    time.sleep(0.5)
    for _ in range(int(clicks)):
        box = evaluate(session, "(() => { const r = document.getElementById(%s).getBoundingClientRect(); "
                                "return [r.x + r.width / 2, r.y + r.height / 2]; })()" % json.dumps(button))
        for kind in ("mouseMoved", "mousePressed", "mouseReleased"):
            send("Input.dispatchMouseEvent", {"type": kind, "x": box[0], "y": box[1], "button": "left", "clickCount": 1}, session)
        time.sleep(0.1)
    found = ("document.querySelector(%s)" if text_id.startswith(".") else "document.getElementById(%s)") % json.dumps(text_id)
    print("text: " + str(evaluate(session, found + ".textContent")))
except Exception as e:
    print("failed: " + str(e))
    code = 5
with cond:
    for event in events:
        if event.get("method") == "Runtime.consoleAPICalled":
            print("console: " + " ".join(str(a.get("value", a.get("description", ""))) for a in event["params"]["args"]))
        elif event.get("method") == "Runtime.exceptionThrown":
            details = event["params"]["exceptionDetails"]
            print("exception: " + str(details.get("exception", {}).get("description", details.get("text"))))
try:
    os.killpg(chrome.pid, signal.SIGKILL)
except OSError:
    pass
server.shutdown()
shutil.rmtree(work, ignore_errors=True)
sys.exit(code)
PYTHON
    LD_LIBRARY_PATH="${libs}${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}" timeout 120 python3 "$work/click.py" "$browser" \
        "$work/web" counter.html more 2 line > "$work/browser.log" 2>&1
    echo "browser: $(head -1 "$work/browser.log")"
    check "browser: two clicks on the counter, the paragraph says Clicked 2 times" grep -qx "text: Clicked 2 times" "$work/browser.log"
    check "browser: no exception" sh -c "! grep -q '^exception:' '$work/browser.log'"
    LD_LIBRARY_PATH="${libs}${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}" timeout 120 python3 "$work/click.py" "$browser" \
        "$work/web-keep" counter.html more 2 line > "$work/browser-keep.log" 2>&1
    check "browser, --keep-all: the counter clicked twice" sh -c "grep -qx 'text: Clicked 2 times' '$work/browser-keep.log' && ! grep -q '^exception:' '$work/browser-keep.log'"
    LD_LIBRARY_PATH="${libs}${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}" timeout 120 python3 "$work/click.py" "$browser" \
        "$work/web-screen" screen.html none 0 .badge > "$work/browser-screen.log" 2>&1
    echo "browser, screen: $(head -1 "$work/browser-screen.log")"
    check "browser, screen (cut runtime): the badge reads Ready" grep -qx "text: Ready" "$work/browser-screen.log"
    check "browser, screen: no exception" sh -c "! grep -q '^exception:' '$work/browser-screen.log'"
    LD_LIBRARY_PATH="${libs}${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}" timeout 120 python3 "$work/click.py" "$browser" \
        "$work/web-shared" counter.html more 2 line > "$work/browser-shared-a.log" 2>&1
    check "browser, shared folder: the program's page (built first) clicked twice" sh -c "grep -qx 'text: Clicked 2 times' '$work/browser-shared-a.log' && ! grep -q '^exception:' '$work/browser-shared-a.log'"
    LD_LIBRARY_PATH="${libs}${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}" timeout 120 python3 "$work/click.py" "$browser" \
        "$work/web-shared" screen.html none 0 .badge > "$work/browser-shared-b.log" 2>&1
    check "browser, shared folder: the screen's page (built second) reads Ready" sh -c "grep -qx 'text: Ready' '$work/browser-shared-b.log' && ! grep -q '^exception:' '$work/browser-shared-b.log'"
    LD_LIBRARY_PATH="${libs}${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}" timeout 120 python3 "$work/click.py" "$browser" \
        "$work/web-rec" rec.html none 0 .rows > "$work/browser-rec.log" 2>&1
    check "browser, records: the list shows its two rows" sh -c "grep -qx 'text: ab' '$work/browser-rec.log' && ! grep -q '^exception:' '$work/browser-rec.log'"
    LD_LIBRARY_PATH="${libs}${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}" timeout 120 python3 "$work/click.py" "$browser" \
        "$work/web-styled" styled.html go 1 line > "$work/browser-styled.log" 2>&1
    echo "browser, styled: $(head -1 "$work/browser-styled.log")"
    check "browser: addStyle sets the class and the data- attribute of a CSS style value" grep -qx "text: Styled" "$work/browser-styled.log"
    check "browser, styled: no exception" sh -c "! grep -q '^exception:' '$work/browser-styled.log'"
    # The C# frog runs the same function in a plain program; the old web runtime divided two whole Floats as Ints
    # (5.0 / 2.0 gave 2), froglet-vm.js keeps Int and Float apart.
    (cd "$c/mix" && timeout 300 "$csfrog" run mix-cli.flet) > "$work/mix-cs.log" 2>&1
    echo "C# frog, Int and Float: $(tail -1 "$work/mix-cs.log")"
    LD_LIBRARY_PATH="${libs}${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}" timeout 120 python3 "$work/click.py" "$browser" \
        "$work/web-mix" mix.html go 1 out > "$work/browser-mix.log" 2>&1
    echo "browser, Int and Float: $(head -1 "$work/browser-mix.log")"
    check "browser, Int and Float: the page shows what the C# frog prints" sh -c "[ -n \"\$(tail -1 '$work/mix-cs.log')\" ] && grep -qxF \"text: \$(tail -1 '$work/mix-cs.log')\" '$work/browser-mix.log' && grep -qxF 'text: 3 2 2.5 4.5 4 4.5 6.5 1 -3 true' '$work/browser-mix.log'"
    check "browser, Int and Float: no exception" sh -c "! grep -q '^exception:' '$work/browser-mix.log'"
fi

echo "$((total - failed)) of $total checks pass"
[ "$failed" -eq 0 ]
