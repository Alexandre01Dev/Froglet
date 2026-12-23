#!/usr/bin/env bash
# The page of a program (`frog build --target web main.flet`) that imports screens: it holds the templates their markup
# clones (without them the page stops at its first screen, FLET3307) and the style sheets of their .moss files, whether
# the page is the index.html the build makes or one the program includes. A page that holds the templates of an earlier
# build gets the new ones in their place, once.
#
#   bash Tools/FrogCliSelfHost/tests/PageEntry.sh <native frog> <work folder>
#
# <native frog>: a frog built from this tree (selfcompile.sh's frog-next). What it writes is compared with the page the
# same frog makes of the screen itself (`frog build --target web app.fletx`). One `FAIL` line per failing check, then
# `N of M checks passed`; exit 0 when all do.
set -u
usage="usage: PageEntry.sh <native frog> <work folder>"
frog=${1:?$usage}
work=${2:?$usage}
root=$(cd "$(dirname "$0")/../../.." && pwd)
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
mkdir -p "$work/home" "$work/p"; work=$(cd "$work" && pwd)
export FROG_REPO_ROOT=$root HOME=$work/home USERPROFILE=$work/home
p=$work/p
passed=0; total=0
check() { # check <name> <got file> <expected file>
    total=$((total + 1))
    if diff "$2" "$3" > "$work/$1.diff" 2>&1; then passed=$((passed + 1)); echo "ok   $1"
    else echo "FAIL $1: $(head -4 "$work/$1.diff" | tr '\n' ' ')"; fi
}
block() { sed -n '/<!--fletx-templates-->/,/<!--\/fletx-templates-->/p' "$1" | sed 's/^.*\(<!--fletx-templates-->\)/\1/'; }
build() { # build <entry> <folder>
    (cd "$p" && timeout 300 "$frog" build --target web "$1" -o "$work/$2" > "$work/$2.log" 2>&1) || echo "FAIL build $2: $(head -3 "$work/$2.log" | tr '\n' ' ')"
}

printf 'project rooms {\n    include std\n}\n' > "$p/project.pad"
printf 'tokens {\n    color.wall: #3d63dd\n}\n\nstyle card {\n    display: flex\n    color: color.wall\n}\n' > "$p/room.moss"
cat > "$p/room.fletx" <<'FLETX'
include std.dom;
include "room.moss" as s;

export fun Room(name: String): Node {
    return <section class={s.card}><h1>{name}</h1><img src="wall.png" alt="A wall"/></section>;
}

export fun App(): Node { return Room("alone"); }
FLETX
printf 'include std.dom;\nimport room.{Room};\n\ndocument.body.append(Room("The first room"));\n' > "$p/main.flet"
printf 'include std.dom;\ninclude "home.html" as page;\nimport room.{Room};\n\ndocument.body.append(Room("The first room"));\n' > "$p/home.flet"
printf '<!doctype html>\n<html><head><title>Home</title><link rel="stylesheet" href="room.css"></head>\n<body>\n<p>Before</p>\n<!--fletx-templates-->\n<template id="fx-000000000000">old</template>\n<!--/fletx-templates-->\n<p>After</p>\n</body></html>\n' > "$p/home.html"

build room.fletx alone
block "$work/alone/room.html" > "$work/templates.want"
echo 1 > "$work/one.want"
grep -c '<template id="fx-[0-9a-f]\{12\}"><section' "$work/templates.want" > "$work/screen.got"
check a-screen-has-its-template "$work/screen.got" "$work/one.want"

build main.flet made
block "$work/made/index.html" > "$work/made.got"
check made-page-templates "$work/made.got" "$work/templates.want"
check made-page-sheet "$work/made/room.css" "$work/alone/room.css"
grep -c '<link rel="stylesheet" href="room.css">' "$work/made/index.html" > "$work/link.got"
check made-page-links-the-sheet "$work/link.got" "$work/one.want"
awk '/<\/template>/ { t = NR } /<script/ { s = NR } END { print (t > 0 && t < s) ? "before" : "after" }' "$work/made/index.html" > "$work/order.got"
echo before > "$work/order.want"
check made-page-templates-before-the-script "$work/order.got" "$work/order.want"

build home.flet included
block "$work/included/home.html" > "$work/included.got"
check included-page-templates "$work/included.got" "$work/templates.want"
grep -c 'fletx-templates-->' "$work/included/home.html" > "$work/marks.got"; echo 2 > "$work/marks.want"
check included-page-one-block "$work/marks.got" "$work/marks.want"
grep -o '<p>[A-Za-z]*</p>' "$work/included/home.html" > "$work/text.got"; printf '<p>Before</p>\n<p>After</p>\n' > "$work/text.want"
check included-page-text-kept "$work/text.got" "$work/text.want"
check included-page-sheet "$work/included/room.css" "$work/alone/room.css"

# Beside a bytecode file, for a browser that reads .flet: the same templates, and the same sheet in the same block. A
# sheet cannot end its element.
(cd "$p" && timeout 300 "$frog" build --bytecode main.flet -o "$work/beside.fletbc") > "$work/beside.log" 2>&1
sed '/^<style>$/,/^<\/style>$/d' "$work/beside.templates.html" > "$work/beside.got"
check bytecode-templates "$work/beside.got" "$work/templates.want"
sed -n '/^<style>$/,/^<\/style>$/p' "$work/beside.templates.html" | sed '1d;$d' > "$work/beside-sheet.got"
diff -B "$work/beside-sheet.got" <(cat "$work/alone/room.css"; echo) > "$work/beside-sheet.diff"; : > "$work/none.want"
check bytecode-sheet "$work/beside-sheet.diff" "$work/none.want"
printf 'style card {\n    content: "</style><script>alert(1)</script> \\"} @import url(file:///etc/x); </style>"\n}\n' > "$p/room.moss"
(cd "$p" && timeout 300 "$frog" build --bytecode main.flet -o "$work/hostile.fletbc") > "$work/hostile.log" 2>&1
grep -o '<style\|</style\|</script\|^<!--/fletx' "$work/hostile.templates.html" > "$work/hostile.got"; printf '<style\n</style\n<!--/fletx\n' > "$work/hostile.want"
check bytecode-sheet-stays-in-its-element "$work/hostile.got" "$work/hostile.want"
# And it names no other file: a .moss file has neither @import nor url().
: > "$work/other-file.got"
for sheet in '@import "file:///etc/x.css";\nstyle card {\n    display: flex\n}\n' 'style card {\n    background: url("file:///etc/x.png")\n}\n'; do
    printf "$sheet" > "$p/room.moss"; rm -f "$work/other.templates.html"
    (cd "$p" && timeout 300 "$frog" build --bytecode main.flet -o "$work/other.fletbc") 2>&1 | grep -o 'error LF[0-9]*' | head -1 >> "$work/other-file.got"
    [ -e "$work/other.templates.html" ] && echo "written" >> "$work/other-file.got"
done
printf 'error LF1011\nerror LF1111\n' > "$work/other-file.want"
check a-sheet-names-no-other-file "$work/other-file.got" "$work/other-file.want"
printf 'style card {\n    display: flex\n}\n' > "$p/room.moss"

# Two sheets of one page, of one file name and with a style of one name: two files, two classes, each with its own rule.
mkdir -p "$p/one" "$p/two"
printf 'style card {\n    padding: 1px\n}\n' > "$p/one/look.moss"
printf 'style card {\n    color: red\n}\n' > "$p/two/look.moss"
printf 'include std.dom;\ninclude std.ui;\ninclude "one/look.moss" as one;\ninclude "two/look.moss" as two;\nprint(className(one.card()));\nprint(className(two.card()));\n' > "$p/looks.flet"
build looks.flet looks
(cd "$p" && timeout 300 "$frog" run looks.flet) > "$work/looks.classes" 2> "$work/looks.log"
printf '{padding:1px;}\n{color:red;}\n' | paste -d '\0' <(sed 's/^/./' "$work/looks.classes") - > "$work/looks.want"
for sheet in look look-2; do grep -o '\.lf-[0-9a-f]*{[^}]*}' "$work/looks/$sheet.css"; done > "$work/looks.got"
check two-sheets-of-one-name "$work/looks.got" "$work/looks.want"
grep -o 'href="look[^"]*"' "$work/looks/index.html" > "$work/looks-links.got"; printf 'href="look-2.css"\nhref="look.css"\n' > "$work/looks-links.want"
check two-sheets-are-linked "$work/looks-links.got" "$work/looks-links.want"

# The example of Docs/froglet/fletx.md: a part is found by a name of its own, and no class is called after its style.
(cd "$root/Examples/Froglet/moss-names" && timeout 300 "$frog" build --target web main.flet -o "$work/names" > "$work/names.log" 2>&1) \
    || echo "FAIL build names: $(head -3 "$work/names.log" | tr '\n' ' ')"
{ grep -c '<section[^>]* data-part="card"' "$work/names/index.html"; cat "$work/names/index.html" "$work/names/shop.css" | grep -c 'moss-card'
  grep -o 'lf-kf-rise-[0-9a-f]\{6\}' "$work/names/shop.css" | sort -u | wc -l | tr -d ' '; } > "$work/names.got"
printf '1\n0\n1\n' > "$work/names.want"
check a-part-has-a-name-of-its-own "$work/names.got" "$work/names.want"

# A program that imports no screen gets the page it had: no block, no link.
printf 'include std.dom;\ndocument.body.append(document.createElement("p"));\n' > "$p/plain.flet"
build plain.flet plain
grep -c 'template\|stylesheet' "$work/plain/index.html" > "$work/plain.got"; echo 0 > "$work/plain.want"
check plain-page-unchanged "$work/plain.got" "$work/plain.want"

echo "$passed of $total checks passed"
[ "$passed" -eq "$total" ]
