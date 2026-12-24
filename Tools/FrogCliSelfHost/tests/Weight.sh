#!/usr/bin/env bash
# What `frog build --target web` makes lighter by itself (Cli/Weight), and what it must leave alone: small sites written
# here, built, and each file looked at. Every rule has its refusals: a rule that says yes where it cannot know is the
# mistake this file is for.
#
#   bash Tools/FrogCliSelfHost/tests/Weight.sh <frog> <work folder>
#
# <frog> is a native frog of this tree (selfcompile.sh's frog-next). <work folder> is made if missing. One line per check;
# exit 1 when one fails.
set -u
usage="usage: Weight.sh <frog> <work folder>"
frog=${1:?$usage}
work=${2:?$usage}
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
mkdir -p "$work"
work=$(cd "$work" && pwd)
export FROG_REPO_ROOT=$root
passed=0; failed=0

check() { # check <what> <command...>
    local what=$1; shift
    if "$@" > /dev/null 2>&1; then passed=$((passed + 1)); echo "ok   $what"; else failed=$((failed + 1)); echo "FAIL $what"; fi
}
has() { grep -qF -- "$2" "$1"; }
hasnt() { ! grep -qF -- "$2" "$1"; }
site() { rm -rf "${work:?}/$1" "${work:?}/$1-web"; mkdir -p "$work/$1"; cd "$work/$1" || exit 1; }
build() { # build <site> [options]: into <site>-web, its words in <site>.log, its report in <site>.txt
    local name=$1; shift
    rm -rf "${work:?}/$name-web"
    "$frog" build --target web "$work/$name" -o "$work/$name-web" --report "$work/$name.txt" "$@" > "$work/$name.log" 2>&1
}
font() { head -c "$2" /dev/zero | tr '\0' "$3" > "$1"; }

# ==== one file at several addresses ====

site copies
mkdir -p fonts deep/fonts other
font fonts/a.woff2 3000 a; cp fonts/a.woff2 deep/fonts/a.woff2; cp fonts/a.woff2 other/a.woff2
font fonts/b.woff2 3000 b
printf '@font-face{font-family:A;src:url(fonts/a.woff2)}' > main.css
printf '@font-face{font-family:A;src:url( "fonts/a.woff2?v=2#x" ) format("woff2")}\n.x{background:url(../fonts/b.woff2)}' > deep/deep.css
cat > index.html <<'H'
<!doctype html><title>x</title><link rel="stylesheet" href="main.css"><link rel=stylesheet href=deep/deep.css>
<style>@font-face{font-family:B;src:url(other/a.woff2)}</style><p>text
H
build copies
check "copies: a sheet in a folder leads to the first address, its quotes and its ? kept" has "$work/copies-web/deep/deep.css" 'url( "../fonts/a.woff2?v=2#x" )'
check "copies: a <style> too" has "$work/copies-web/index.html" "src:url(fonts/a.woff2)"
check "copies: a file of the same size and other bytes stays" has "$work/copies-web/deep/deep.css" "url(../fonts/b.woff2)"
check "copies: the copy keeps its address" test -f "$work/copies-web/other/a.woff2"
check "copies: the site itself is not touched" has "$work/copies/index.html" "other/a.woff2"

site named
mkdir -p a b
font a/f.woff2 3000 a; cp a/f.woff2 b/f.woff2
printf '@font-face{font-family:A;src:url(a/f.woff2)}' > main.css
cat > index.html <<'H'
<!doctype html><title>x</title><link rel="stylesheet" href="main.css"><script type="module" src="app.js"></script>
H
printf 'const at = (folder) => new URL(`./${folder}/f.woff2`, import.meta.url)\nnew FontFace("B", `url(${at("b")})`).load()\n' > app.js
build named
check "named: the address that a script builds is the one that stays, the sheet comes to it" has "$work/named-web/main.css" "url(b/f.woff2)"

site read
mkdir -p a b
font a/f.woff2 3000 a; cp a/f.woff2 b/f.woff2
printf '@font-face{font-family:A;src:url(b/f.woff2)}' > main.css
printf '@font-face{font-family:A;src:url(a/f.woff2)}' > shown.css
cat > index.html <<'H'
<!doctype html><title>x</title><link rel="stylesheet" href="shown.css"><pre></pre><script type="module" src="app.js"></script>
H
printf 'const name = "main"\ndocument.querySelector("pre").textContent = await (await fetch(name + ".css")).text()\n' > app.js
build read
check "read: a sheet whose text a script shows stays as it is" cmp "$work/read/main.css" "$work/read-web/main.css"
check "read: the report says who reads it" has "$work/read.txt" "app.js:2"

site strange
mkdir -p a b
font a/f.woff2 3000 a; cp a/f.woff2 b/f.woff2
printf '@font-face{font-family:A;src:url(a/f.woff2)}:root{--p:url(b/f.woff2)}.x{background:var(--p)}' > main.css
printf 'const x = ;\n' > broken.js
cat > index.html <<'H'
<!doctype html><title>x</title><link rel="stylesheet" href="main.css"><script src="broken.js"></script>
H
build strange
check "strange: beside a script that does not parse, nothing changes" cmp "$work/strange/main.css" "$work/strange-web/main.css"

site property
mkdir -p a b
font a/f.woff2 3000 a; cp a/f.woff2 b/f.woff2
printf ':root{--p:url(b/f.woff2)}.x{background:url(a/f.woff2),var(--p)}' > main.css
printf '<!doctype html><title>x</title><link rel="stylesheet" href="main.css"><p>x' > index.html
build property
check "property: an address kept in a custom property stays, the other comes to it" has "$work/property-web/main.css" ":root{--p:url(b/f.woff2)}.x{background:url(b/f.woff2)"

# ==== the requests ====

site requests
printf 'body{color:red}' > a.css; printf '.b{background:url(p.svg)}\n' > b.css; mkdir -p in; printf '.c{background:url(p.svg)}' > in/c.css
printf '<svg xmlns="http://www.w3.org/2000/svg"/>' > in/p.svg; printf '<svg xmlns="http://www.w3.org/2000/svg" id="o"/>' > p.svg
printf '@charset "utf-8";.d{color:blue}' > d.css
cat > index.html <<'H'
<!doctype html><title>x</title><link rel="stylesheet" href="a.css">
<link rel="stylesheet" href="b.css"><link rel="stylesheet" href="in/c.css"><link rel="stylesheet" href="d.css"><script type="module" src="app.js"></script>
H
printf 'import { b } from "./in/b.js"\nb()\n' > app.js; printf 'import { c } from "./c.js"\nexport const b = () => c()\n' > in/b.js; printf 'export const c = () => 1\n' > in/c.js
printf 'export const never = 1\n' > in/late.js; printf 'if (location.hash) import("./in/late.js")\n' >> app.js
build requests
joined=$(ls "$work/requests-web" | grep '^index-.*\.css$')
check "requests: three sheets that follow each other are one" test -n "$joined"
check "requests: it holds them in order, each address read from its own sheet" sh -c "tr -d '\n' < '$work/requests-web/$joined' | grep -qF 'body{color:red}.b{background:url(p.svg)}.c{background:url(in/p.svg)}'"
check "requests: a sheet that begins with @charset stays apart" has "$work/requests-web/index.html" 'href="d.css"'
check "requests: the page names the joined sheet, and the others no more" sh -c "grep -qF '$joined' '$work/requests-web/index.html' && ! grep -qF 'b.css' '$work/requests-web/index.html'"
check "requests: the modules that are surely imported are asked for at once" has "$work/requests-web/index.html" '<link rel="modulepreload" href="in/b.js"><link rel="modulepreload" href="in/c.js">'
check "requests: one that may never be is not" hasnt "$work/requests-web/index.html" 'late.js'
build requests; cp -R "$work/requests-web" "$work/requests-again"; build requests
check "requests: built twice, the same files" diff -r "$work/requests-web" "$work/requests-again"
rm -rf "${work:?}/requests-again"

site body
printf 'export const a = 1\n' > in.js; printf 'import { a } from "./in.js"\ndocument.title = a\n' > app.js; printf 'p{color:red}' > a.css; printf 'p{color:blue}' > b.css
printf '<!doctype html><title>x</title><main><p>x</p><link rel="stylesheet" href="a.css"><link rel="stylesheet" href="b.css"><script type="module" src="app.js"></script></main>' > index.html
printf '<p>no head</p><script type="module" src="app.js"></script>' > none.html
build body
check "body: nothing is added to the body, nor taken from it" has "$work/body-web/index.html" '<title>x</title><link rel="modulepreload" href="in.js"><main><p>x</p><link rel="stylesheet" href="a.css"><link rel="stylesheet" href="b.css"><script'
check "body: a page that writes no head stays as it is" cmp "$work/body/none.html" "$work/body-web/none.html"

site looked
printf 'body{color:red}' > a.css; printf 'p{color:blue}' > b.css
cat > index.html <<'H'
<!doctype html><title>x</title><link rel="stylesheet" href="a.css"><link rel="stylesheet" href="b.css"><p>x</p>
<script>document.querySelector("p").textContent = document.styleSheets.length</script>
H
build looked
check "looked: a script counts the page's sheets, they stay apart" cmp "$work/looked/index.html" "$work/looked-web/index.html"

site shared
printf 'body{color:red}' > a.css; printf 'p{color:blue}' > b.css; printf 'b{color:green}' > c.css
printf '<!doctype html><title>x</title><link rel="stylesheet" href="a.css"><link rel="stylesheet" href="b.css"><link rel="stylesheet" href="c.css"><p>x' > index.html
printf '<!doctype html><title>x</title><link rel="stylesheet" href="a.css"><p>x' > two.html
build shared
check "shared: a sheet that another page uses stays a file of its own" has "$work/shared-web/index.html" 'href="a.css"'
build shared --join-sheets
check "shared: --join-sheets joins it too" hasnt "$work/shared-web/index.html" 'href="a.css"'

# ==== the page as a text ====

site page
mkdir -p a b
font a/f.png 3000 a; cp a/f.png b/f.png; cp a/f.png b/g.png
printf '<!doctype html><!-- <img src="b/f.png"> --><title><img src="b/f.png"></title><img alt="a>b" src=b/f.png><img src="b/f.png" srcset="b/f.png 1x, b/g.png 2x"><textarea><img src="b/f.png"></textarea><a href="b/f.png">é</a><img src="a/f.png">\r\n' > index.html
build page
check "page: comments, titles and texts to type stay, the pictures change, a link that a person may keep does not" sh -c "printf '%s\r\n' '<!doctype html><!-- <img src=\"b/f.png\"> --><title><img src=\"b/f.png\"></title><img alt=\"a>b\" src=b/f.png><img src=\"b/f.png\" srcset=\"b/f.png 1x, b/f.png 2x\"><textarea><img src=\"b/f.png\"></textarea><a href=\"b/f.png\">é</a><img src=\"b/f.png\">' | cmp - '$work/page-web/index.html'"

site base
mkdir -p a b
font a/f.png 3000 a; cp a/f.png b/f.png
printf '<!doctype html><base href="a/"><title>x</title><img src="f.png"><img src="../b/f.png">' > index.html
build base
check "base: a page with a <base> stays as it is" cmp "$work/base/index.html" "$work/base-web/index.html"

# ==== the options ====

build copies --no-optimize
check "--no-optimize: every file as it is" diff -r "$work/copies" "$work/copies-web"
build requests --budget 40
check "--budget: the build fails over it, and says which page" sh -c "! '$frog' build --target web '$work/requests' -o '$work/requests-web' --budget 40 --quiet 2>&1 | grep -v 'index.html opens with'"
check "--budget: it passes under it" "$frog" build --target web "$work/requests" -o "$work/requests-web" --budget "1 MB" --quiet

echo "$passed passed, $failed failed"
[ "$failed" -eq 0 ]
