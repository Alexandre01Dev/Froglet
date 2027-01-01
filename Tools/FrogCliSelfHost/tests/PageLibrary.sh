#!/usr/bin/env bash
# PageLibrary.sh <frog> <work folder> [a frog of before]: a page built as a C library (frog build --lib of a file that
# asks std.dom), as Docs/froglet/c-abi.md says, "Pages". A small host in C (page_library/host.c) drives one through its
# four page functions, then calls them in each wrong way. The page written beside an application, a page someone wrote,
# which keeps its text, and what a library without a page keeps: nothing of this. With a frog of before, that is
# compared byte for byte. Prints one line a check.
set -u
[ $# -ge 2 ] || { echo "usage: PageLibrary.sh <frog> <work folder> [a frog of before]" >&2; exit 2; }
frog=$(cd "$(dirname "$1")" && pwd)/$(basename "$1")
before=${3:-}
[ -z "$before" ] || before=$(cd "$(dirname "$before")" && pwd)/$(basename "$before")
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
mkdir -p "$2" && work=$(cd "$2" && pwd)
[ -z "$(ls -A "$work")" ] || { echo "PageLibrary.sh: $work is not empty" >&2; exit 2; }
export FROG_REPO_ROOT=$root HOME=$work
cp -R "$here"/page_library/. "$work/"
cd "$work" || exit 1
cc=${CC:-clang}

all=0 bad=0
pass() { all=$((all + 1)); echo "ok    $1"; }
fail() { all=$((all + 1)); bad=$((bad + 1)); echo "FAIL  $1"; [ -z "${2:-}" ] || head -20 "$2"; }
check() { # check <what> <file shown when it fails> <command...>
    what=$1 shown=$2; shift 2
    if "$@" > /dev/null 2>&1; then pass "$what"; else fail "$what" "$shown"; fi
}
functions() { sed -n 's/^PAGE_API .* \**\([a-z_]*\)(.*/\1/p' "$1" | sort; }

"$frog" build --lib page.flet --shared -o lib > lib.txt 2>&1
check "a file that asks std.dom is built as a library, with no warning" lib.txt eval '[ -s lib/page.h ] && ! grep -q warning lib.txt'
check "its header has the four functions of a page and their types" lib/page.h \
    eval '[ "$(grep -c "page_dom_\(attach\|dispatch\|message\|forget\)(page_runtime" lib/page.h)" = 4 ] && grep -q FrogletDomHostFn lib/page.h'

# The sources it leaves build it elsewhere: here with the cells counted, and the checkers of memory and of what C leaves undefined.
sources="lib/src/page.ll lib/src/page_lib.c lib/src/fletllvm-lib.c host.c"
flags="-Ilib/src -DFLETLLVM_PAGE=1 -DFROGLET_STANDALONE=1 -DFROGLET_TRACK_ALLOCATIONS -Wno-override-module -lm"
$cc -O1 $sources $flags -fsanitize=address,undefined -fno-sanitize-recover=undefined -o driven > driven.txt 2>&1
./driven > driven.out 2> driven.err
if diff expected.txt driven.out > driven.diff && [ ! -s driven.err ]; then pass "a host drives it, and each wrong call is refused"
else fail "a host drives it, and each wrong call is refused" driven.diff; head -20 driven.txt driven.err; fi
$cc -O1 ${sources/host.c/closes.c} $flags -fsanitize=address,undefined -fno-sanitize-recover=undefined -o closes > closes.txt 2>&1
./closes > closes.out 2> closes.err
check "a page that closes its window while it asks something: its host may free its own, and is not called again" closes.err \
    test "$(cat closes.out)" = "closed at each question: more than 3 of its start, more than 1 of a call; the host called 0 times after that"
# The library as it is given, on mimalloc: the whole heap of the runtime goes back at once.
"$frog" build --lib page.flet --malloc mimalloc -o pool > pool.txt 2>&1
$cc -O1 closes.c -Ipool pool/libpage.a -pthread -lm -fsanitize=address -o pooled >> pool.txt 2>&1
./pooled > pooled.out 2>> pool.txt
check "the same with mimalloc, whose heap goes back whole with the runtime" pool.txt cmp -s closes.out pooled.out

# The compiler's std.dom and the runtime's table name the same members (bind and list are written in Froglet).
sed 's/\\\$/$/g' "$root/Tools/FrogCliSelfHost/src/Cli/DefaultHostSurface.flet" |
    grep -o 'std\.dom\\t[^\\]*\\tstd\.dom\.[^\\]*' | sed 's/.*tstd\.dom\.//' |
    grep -vxE 'bind|list' | sort -u > compiler.names
sed -n 's/^{"\([^"]*\)".*/\1/p' "$root/Tools/FletLlvm/runtime/fletllvm-dom-members.h" | sort -u > runtime.names
check "the runtime has each member of std.dom the compiler knows" names.diff eval '[ -s compiler.names ] && diff compiler.names runtime.names > names.diff'

# An application: its page and its sheet in the site folder, its library where a host looks for it, under its name.
( cd site && "$frog" build --lib ui/app.fletx --shared ) > site.txt 2>&1
check "an application gets its page, its sheet and a library of its name" site.txt \
    eval '[ -s site/dist/app.html ] && [ -s site/dist/app.css ] && [ -s site/dist/.lily/froglet/app.h ]'
page=site/dist/app.html
check "the page has the project's title and colors, the sheet, the templates and the script" "$page" eval '
    grep -q "<title>The greeting</title>" $page && grep -q -- "--lf-window-radius:12px;--lf-window-border:#1d6b43" $page &&
    grep -q "href=\"app.css\"" $page && [ "$(grep -c theme-color $page)" = 2 ] &&
    grep -q "<template id=\"fx-" $page && grep -q "<script type=\"application/froglet\" src=\"app.fletx\">" $page'
check "the site has the files of the public folder, and the page names its manifest" "$page" eval '
    cmp site/public/manifest.json site/dist/manifest.json && cmp site/public/icons/leaf.svg site/dist/icons/leaf.svg &&
    grep -q "<link rel=\"manifest\" href=\"manifest.json\">" $page'
# What a public folder hides, or takes from outside by a link, is no part of a site.
printf 'KEY=1\n' > site/public/.env; printf 'KEY=1\n' > outside.txt; mkdir -p site/public/.git site/public/.well-known
printf 'x\n' > site/public/.git/config; printf 'x\n' > site/public/.well-known/security.txt
ln -s ../../outside.txt site/public/notes.txt; ln -s ../../.. site/public/up; ln -s .env site/public/env.txt
ln -s icons site/public/pictures; ln -s ../public site/public/icons/around
( cd site && "$frog" build --lib ui/app.fletx --shared ) > site.txt 2>&1
( cd site/dist && find . -type f | grep -v '^./app\.\|^./\.lily/' | sort ) > given.txt
printf './.well-known/security.txt\n./icons/leaf.svg\n./manifest.json\n./pictures/leaf.svg\n' > given.want
check "a hidden file, and a link that leaves the public folder, are not in the site" given.txt cmp given.want given.txt
check "and the build names them" site.txt grep -q "not in the site: .*\.env, .*notes.txt" site.txt
d=site/public/icons; for i in 1 2 3 4 5 6 7; do d=$d/a/b/c/d/e; done; mkdir -p "$d"
( cd site && "$frog" build --lib ui/app.fletx --shared ) > site.txt 2>&1
check "a public folder too deep is refused" site.txt grep -q "more than 32 folders" site.txt
rm -r site/public/icons/a; mv site/public elsewhere; ln -s ../elsewhere site/public
( cd site && "$frog" build --lib ui/app.fletx --shared ) > site.txt 2>&1
check "and so is one that is itself a link out of the project" site.txt grep -q "a link that leaves the project" site.txt
rm site/public; mv elsewhere site/public
( cd site && "$frog" build --lib ui/app.fletx --shared ) > site.txt 2>&1
check "App does not cross to C, start does" site/dist/.lily/froglet/app.h \
    eval 'grep -q "app_start(app_runtime" site/dist/.lily/froglet/app.h && ! grep -q "app_App" site/dist/.lily/froglet/app.h'
cp "$page" first.html
touch -t 202001010000 "$page" site/dist/app.css
touch -t 202001010001 generated-stamp
( cd site && "$frog" build --lib ui/app.fletx --shared ) > site.txt 2>&1
check "built again, the page is the same" "$page" cmp first.html "$page"
check "unchanged generated pages and sheets keep their timestamps" site.txt \
    eval '[ "$page" -ot generated-stamp ] && [ site/dist/app.css -ot generated-stamp ]'
sed 's/Written by hand/Written by hand · café 🐸/' written.html > unicode.html
cp unicode.html "$page"
( cd site && "$frog" build --lib ui/app.fletx --shared ) > site.txt 2>&1
sed '/^<!--fletx-templates-->$/,/^<!--\/fletx-templates-->$/d' "$page" > kept.html
check "a page someone wrote gets the templates before its script, and keeps its text" "$page" \
    eval 'cmp unicode.html kept.html && grep -B1 "application/froglet" $page | grep -q "/fletx-templates"'
cp "$page" merged.html
touch -t 202001010000 "$page"
( cd site && "$frog" build --lib ui/app.fletx --shared ) > site.txt 2>&1
check "and once, however often it is built" "$page" cmp merged.html "$page"
check "unchanged custom pages keep their timestamps" site.txt test "$page" -ot generated-stamp
{ printf '\357\273\277'; cat unicode.html; } > marked.html; cp marked.html "$page"
( cd site && "$frog" build --lib ui/app.fletx --shared ) > site.txt 2>&1
sed '/^<!--fletx-templates-->$/,/^<!--\/fletx-templates-->$/d' "$page" > kept.html
check "and the mark its editor put at the beginning of the file" "$page" cmp marked.html kept.html
cp unicode.html "$page"; ( cd site && "$frog" build --lib ui/app.fletx --shared ) > site.txt 2>&1
( cd site && "$frog" build --lib ui/other.fletx --shared ) > other.txt 2>&1
check "other.native.fletx is built for other.fletx, whose page it is" other.txt \
    eval 'grep -q Natively site/dist/other.html && ! grep -q Another site/dist/other.html && grep -q "src=\"other.fletx\"" site/dist/other.html'

# On Windows links are not looked for, and a system may have no perl: the same copy, told so. (Windows' own paths and
# programs were not tried.)
mkdir -p copies/links/public/icons copies/plain/public/icons copies/away
for one in links plain; do cp site/public/manifest.json site/public/icons/leaf.svg copies/$one/public/icons; printf 'KEY=1\n' > copies/$one/public/.env; done
ln -s ../../../outside.txt copies/links/public/notes.txt; ln -s ../../site/public copies/away/public
bash "$root/Tools/FrogCliSelfHost/assemble.sh" "$work/src" > /dev/null && cp public_copy.flet src/
( cd src && "$frog" run --gc-warning off public_copy.flet -- "$work/copies/links" "$work/copies/plain" "$work/copies/away" ) > copies.txt 2>&1
cat > copies.want <<'TEXT'
copied
  on Windows, links are not looked for in the public folder: the site is given what one leads to
  not in the site: .env (hidden, or a link out of the public folder or in a circle)
the public folder 'links/public' holds links, or cannot be searched, and /nowhere/perl, which says where a link leads, is not there: install perl, or take the links away.
copied
  not in the site: .env (hidden, or a link out of the public folder or in a circle)
the public folder 'away/public' is a link that leaves the project.
TEXT
sed "s|$work/copies/||" copies.txt > copies.got
check "without perl a public folder with links is refused, and Windows says it does not look for them" copies.txt cmp copies.want copies.got
( cd copies && find . -path '*dist*' -type f | sort ) > copies.given
printf './links/dist/icons/leaf.svg\n./links/dist/icons/manifest.json\n./links/dist/notes.txt\n./plain/dist/icons/leaf.svg\n./plain/dist/icons/manifest.json\n' > copies.files
check "and either way what is hidden stays out of the site" copies.given cmp copies.files copies.given

# A project writes in its own folder only.
for line in 'site = "../out"' 'public = "/etc"' 'site = "."'; do
    printf 'project escapes {\n    include std\n    %s\n}\n' "$line" > site/ui/project.pad
    ( cd site/ui && "$frog" build --lib app.fletx --shared ) > escape.txt 2>&1
    code=$?
    check "a project whose folder is outside is refused: $line" escape.txt eval '[ $code != 0 ] && grep -q FLET1526 escape.txt && [ ! -e site/out ]'
done
rm site/ui/project.pad

# A page of the network is bytecode, run by the page runner: this path takes files only, and nothing is fetched.
for address in flet://example.test/app.fletx flets://example.test/app.fletx https://example.test/app.fletx; do
    "$frog" build --lib "$address" --shared -o net > net.txt 2>&1
    code=$?
    check "$address is not built: it is no file" net.txt eval '[ $code != 0 ] && grep -q "file not found" net.txt && [ ! -e net ]'
done
for line in 'include "flet://example.test/part.fletx" as part;' 'import "flet://example.test/part.fletx" as part;'; do
    printf 'include std.dom;\n%s\nexport fun App(): Node { return <p>x</p>; }\n' "$line" > net.fletx
    "$frog" build --lib net.fletx --shared -o net > net.txt 2>&1
    code=$?
    check "nor does a local page take a part of itself from there (${line%% *})" net.txt eval '[ $code != 0 ] && [ ! -e net ]'
done

# A library without a page has nothing of this.
"$frog" build --lib plain.flet -o plain > plain.txt 2>&1
check "a library without a page has none of it" plain.txt \
    eval '[ -s plain/plain.h ] && ! grep -qi "_dom_\|FrogletDom" plain/plain.h && ! grep -q PAGE plain/src/plain_lib.c && [ ! -e plain/src/fletllvm-dom.h ]'
if [ -n "$before" ]; then
    "$before" build --lib plain.flet --shared -o old > old.txt 2>&1
    check "and is what the frog of before made" old.txt eval 'cmp plain/plain.h old/plain.h && cmp plain/src/plain_lib.c old/src/plain_lib.c && cmp plain/src/plain.ll old/src/plain.ll'
fi

echo "$((all - bad)) of $all checks passed"
[ "$bad" -eq 0 ]
