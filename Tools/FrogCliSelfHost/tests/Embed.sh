#!/usr/bin/env bash
# Embed.sh <frog> <work folder> [<libfletvm_dom>]: `frog embed` (Docs/froglet/embed.md). Makes the pages and the script of
# tests/embed/pages, reads what is written, and drives the programs from an application of its own (embed/host.py): their
# native library, and their bytecode when the page runner of FletVm is given (`frog build --lib Tools/FletVm/PageDom.flet
# --name fletvm_dom`). Then the messages of the command, what a second run does, several pages in one folder, and the two
# examples. Needs clang and python3. Prints one line a check.
set -u
[ $# -ge 2 ] || { echo "usage: Embed.sh <frog> <work folder> [<libfletvm_dom>]" >&2; exit 2; }
frog=$(cd "$(dirname "$1")" && pwd)/$(basename "$1")
runner=${3:-}
[ -z "$runner" ] || runner=$(cd "$(dirname "$runner")" && pwd)/$(basename "$runner")
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
mkdir -p "$2" && work=$(cd "$2" && pwd)
[ -z "$(ls -A "$work")" ] || { echo "Embed.sh: $work is not empty" >&2; exit 2; }
export FROG_REPO_ROOT=$root HOME=$work/home PYTHONDONTWRITEBYTECODE=1
mkdir -p "$HOME"
cp -R "$here/embed/pages" "$work/pages"
cp -R "$root/Examples/Froglet/embed" "$work/examples"
rm -rf "$work"/examples/*/.lily "$work"/examples/*/*.html
cd "$work" || exit 1

all=0 bad=0
pass() { all=$((all + 1)); echo "ok    $1"; }
fail() { all=$((all + 1)); bad=$((bad + 1)); echo "FAIL  $1"; [ -z "${2:-}" ] || head -20 "$2"; }
check() { # check <what> <file shown when it fails> <command...>
    what=$1 shown=$2; shift 2
    if "$@" > /dev/null 2>&1; then pass "$what"; else fail "$what" "$shown"; fi
}
json() { # json <file> <expression of the object d>: whether it holds
    python3 -c 'import json, sys; d = json.load(open(sys.argv[1])); sys.exit(0 if eval(sys.argv[2]) else 1)' "$1" "$2"
}
drive() { # drive <what> <arguments of drive.py>: its lines are checks of this script
    local name=$1; shift
    python3 "$here/embed/drive.py" "$@" > "$name.drive" 2>&1
    while IFS= read -r line; do
        case $line in
            ok*) all=$((all + 1)); echo "ok    $name:${line#ok   }";;
            *) echo "$line"; case $line in FAIL*) all=$((all + 1)); bad=$((bad + 1));; esac;;
        esac
    done < "$name.drive"
    [ -s "$name.drive" ] && ! grep -q Traceback "$name.drive" || fail "$name: the programs were driven to the end" "$name.drive"
}

# What the compiler says of a function of the application.
check "check accepts it" check.txt eval '"$frog" check --no-fix pages/all.fletx > check.txt 2>&1'
for how in "build --bytecode" "build --lib" "build --target web" "run" ; do
    "$frog" $how pages/all.fletx -o out > refused.txt 2>&1
    check "$how refuses it, and says what to do" refused.txt grep -q "FLET1880.*frog embed" refused.txt
done

# What is written.
"$frog" embed pages/all.fletx --release > embed.txt 2>&1
check "a page is embedded" embed.txt [ -s pages/.lily/embed/all.json ]
check "a value that does not cross is a note, at its place" embed.txt eval 'grep -q "^note FLET1882: The value .hidden. " embed.txt && grep -q "pages/all.fletx:24:5" embed.txt && grep -q "^note FLET1882: The function .left. " embed.txt'
check "and nothing else is said" embed.txt eval '[ "$(grep -c FLET embed.txt)" = 2 ]'
d=pages/.lily/embed/all.json
check "the description: the names of the files" $d json $d 'd["format"] == 1 and (d["kind"], d["name"], d["prefix"], d["page"], d["bytecode"]) == ("page", "all", "all_embed", "all.html", ".lily/froglet/all_embed.fletbc") and len(d["native"]) == 1'
check "the values, their types and their words" $d json $d '[(v["name"], v["type"]) for v in d["values"]] == [("count", "Int"), ("ratio", "Float"), ("lit", "Bool"), ("title", "String"), ("maybe", "Int?"), ("marks", "List<Int>"), ("scores", "Map<String, Int>"), ("place", "Place?"), ("ranks", "List<Rank>"), ("grid", "List<List<Badge>>"), ("plain", "Int")] and d["values"][0]["doc"] == "How many.\nOn two lines."'
check "the functions" $d json $d '[f["name"] for f in d["functions"]] == ["twice", "echo", "optional", "fails", "asks", "asksSoftly", "talk", "many", "badge"] and d["functions"][1]["parameters"][2] == {"name": "table", "type": "Map<String, List<Float>>"} and [p.get("optional", False) for p in d["functions"][2]["parameters"]] == [False, True, True] and d["functions"][6]["returns"] == "Void"'
check "those of the application, of the files included too" $d json $d '[(f["name"], f["returns"], f["answers"], f["doc"]) for f in d["application"]] == [("shout", "Void", None, "Says it."), ("lookup", "Void", "Badge?", ""), ("half", "Float", None, ""), ("nothing", "Void", None, ""), ("rankName", "String", None, "")]'
check "the types" $d json $d '{t["name"]: t.get("enum") or [f["name"] + ":" + f["type"] for f in t["record"]] for t in d["types"]} == {"Place": ["x:Float", "y:Float", "note:String?"], "Rank": ["low", "high"], "Badge": ["label:String", "rank:Rank", "next:Rank?"]}'
check "the styles" $d json $d '[(s["name"], s["property"], s["value"]) for s in d["styles"]] == [("color.accent", "--lf-color-accent", "#e5484d"), ("edge", "--lf-edge", "1px solid #e5484d"), ("size.big", "--lf-size-big", "20px")]'
check "the sources are as they are on the disk" $d json $d 'sorted(s["path"] for s in d["sources"]) == ["all.fletx", "look.moss", "shared/parts.fletx"] and all(__import__("os").stat("pages/" + s["path"]).st_size == s["size"] and __import__("os").stat("pages/" + s["path"]).st_mtime_ns // 1000000 == s["modified"] for s in d["sources"])'
check "the page: its first line, its title, its script" pages/all.html eval '[ "$(head -1 pages/all.html)" = "<!doctype html><!-- frog embed: all.fletx -->" ] && grep -q "<title>all</title>" pages/all.html && grep -q "<script type=\"application/froglet\" src=\"all_embed.flet\"></script>" pages/all.html && grep -q "<template id=" pages/all.html'
check "its styles follow the tokens" pages/all.html eval 'grep -q -- "--lf-edge:1px solid var(--lf-color-accent)" pages/all.html && grep -q "color:var(--lf-color-accent)" pages/all.html && grep -q "prefers-color-scheme" pages/all.html'
check "git is told to leave .lily" pages/.lily/.gitignore eval '[ "$(cat pages/.lily/.gitignore)" = "*" ]'
"$frog" embed pages/script.flet --release > script.txt 2>&1
d=pages/.lily/embed/script.json
check "a script is embedded" script.txt json $d 'd["kind"] == "script" and "page" not in d and "styles" not in d and [(v["name"], v["type"], v["doc"]) for v in d["values"]] == [("turns", "Int", "The number of turns."), ("side", "Side", "")]'
# (The lexer keeps the words it met in a file of 4096 characters or more: `use` is a directive's or a name there too.)
mkdir long; { echo 'use graphic.nowhere;'; } > long/directive.flet
{ for i in $(seq 1 80); do echo "// line $i of words that say nothing, there to make this file a long one"; done
  echo 'extern "app" fun use(item: String);'; echo 'export fun twice(item: String): Int { use(item); use(item); return 2; }'; } > long/long.flet
{ sed -n 1,80p long/long.flet; cat long/directive.flet; } > long/wrong.flet
"$frog" embed long/long.flet > long.txt 2>&1
check "a function of the application named use, in a long file" long.txt json long/.lily/embed/long.json '[f["name"] for f in d["application"]] == ["use"] and [f["name"] for f in d["functions"]] == ["twice"]'
"$frog" check --no-fix long/directive.flet > short.txt 2>&1; "$frog" check --no-fix long/wrong.flet > long.txt 2>&1
check "and the directive is still one there" long.txt eval 'grep -q "^error" short.txt && [ "$(grep "^error FLET" short.txt)" = "$(grep "^error FLET" long.txt)" ]'
mkdir roles; printf 'project {\n    include std\n    import std.platforms\n    role client\n    role server\n}\n' > roles/project.pad
echo 'export fun who(): String { return when role { client => "for the client", _ => "for the server" }; }' > roles/who.flet
"$frog" embed roles/who.flet --role client > roles.txt 2>&1; cp roles/.lily/froglet/who_embed.fletbc client.fletbc
"$frog" embed roles/who.flet --role server >> roles.txt 2>&1
check "--role chooses, and a run for another role is another run" roles.txt eval '! grep -q "nothing changed" roles.txt && [ "$(grep -c "^Embedded" roles.txt)" = 2 ] && ! cmp -s client.fletbc roles/.lily/froglet/who_embed.fletbc'
"$frog" embed pages/names.fletx --release > names.txt 2>&1
check "a page whose names are the bridge's too, with a start of its own" names.txt eval '[ "$(wc -l < names.txt)" -eq 1 ] && grep -q "^Embedded" names.txt'
"$frog" embed pages/follows.fletx --release > follows.txt 2>&1
check "a page whose styles follow its state" follows.txt eval '[ "$(wc -l < follows.txt)" -eq 1 ] && grep -q "^Embedded" follows.txt'
check "nothing is left of the writing" pages eval '[ -z "$(find pages -name ".new-*" -o -name "*.tmp")" ]'

# The programs, driven.
drive native pages
[ -z "$runner" ] || drive bytecode pages "$runner"

# A second run.
stamp() { python3 -c 'import os, sys; print([os.stat(p).st_mtime_ns for p in sys.argv[1:]])' "$@"; }
files="pages/all.html pages/.lily/embed/all.json pages/.lily/froglet/all_embed.fletbc"
before=$(stamp $files)
"$frog" embed pages/all.fletx --release > again.txt 2>&1
check "nothing changed: nothing is written" again.txt eval 'grep -q "nothing changed" again.txt && [ "$before" = "$(stamp $files)" ]'
mkdir dated; echo 'export fun red(): Int { return 11; }' > dated/kept.flet; "$frog" embed dated/kept.flet > dated.txt 2>&1
python3 - <<'PY'
import os
said = os.stat("dated/kept.flet")
open("dated/kept.flet", "w").write("export fun sky(): Int { return 22; }\n")
os.utime("dated/kept.flet", ns=(said.st_atime_ns, said.st_mtime_ns))
PY
"$frog" embed dated/kept.flet >> dated.txt 2>&1
check "another text of the same size and date is embedded" dated.txt json dated/.lily/embed/kept.json '[f["name"] for f in d["functions"]] == ["sky"]'
# The same where no program gives a digest.
mkdir nosum; printf '#!/bin/sh\nexit 127\n' > nosum/sha256sum; chmod +x nosum/sha256sum
PATH="$PWD/nosum:$PATH" "$frog" embed dated/kept.flet > nosum1.txt 2>&1; PATH="$PWD/nosum:$PATH" "$frog" embed dated/kept.flet > nosum2.txt 2>&1
python3 - <<'PY'
import os
said = os.stat("dated/kept.flet")
open("dated/kept.flet", "w").write("export fun tan(): Int { return 33; }\n")
os.utime("dated/kept.flet", ns=(said.st_atime_ns, said.st_mtime_ns))
PY
PATH="$PWD/nosum:$PATH" "$frog" embed dated/kept.flet > nosum3.txt 2>&1
check "without sha256sum too, and an unchanged one is not made again" nosum3.txt eval 'grep -q "nothing changed" nosum2.txt && json dated/.lily/embed/kept.json "[f[\"name\"] for f in d[\"functions\"]] == [\"tan\"]"'
mkdir agreed; printf 'project {\n    include std\n    syntax = [contracts]\n}\n' > agreed/project.pad
printf 'export fun take(x: Int): Int\n    requires x > 0\n{\n    return x;\n}\n' > agreed/kept.flet
"$frog" embed agreed/kept.flet > agreed1.txt 2>&1; cp agreed/.lily/froglet/kept_embed.fletbc agreed1.fletbc
"$frog" embed agreed/kept.flet --no-contracts > agreed2.txt 2>&1; cp agreed/.lily/froglet/kept_embed.fletbc agreed2.fletbc
"$frog" embed agreed/kept.flet > agreed3.txt 2>&1
"$frog" embed agreed/kept.flet --plain --no-color --quiet > agreed4.txt 2>&1; "$frog" embed agreed/kept.flet --format human > agreed5.txt 2>&1
check "how it is said makes nothing again" agreed5.txt grep -q "nothing changed" agreed5.txt
"$frog" embed agreed/kept.flet --cc clang --no-contracts > /dev/null 2>&1; "$frog" embed agreed/kept.flet --cc 'clang|no-contracts' > agreed6.txt 2>&1
check "a value that looks like two options is one" agreed6.txt cmp agreed1.fletbc agreed/.lily/froglet/kept_embed.fletbc
"$frog" embed agreed/kept.flet > agreed3.txt 2>&1
check "--no-contracts, and back: each has its own bytecode" agreed3.txt eval '! cmp -s agreed1.fletbc agreed2.fletbc && cmp agreed1.fletbc agreed/.lily/froglet/kept_embed.fletbc'
"$frog" embed --json pages/all.fletx --release > again.json 2> again.err
check "the notes are said again in JSON, and nothing else" again.json eval 'json again.json "d[\"ok\"] and d[\"description\"].endswith(\"/pages/.lily/embed/all.json\") and [n[\"severity\"] for n in d[\"diagnostics\"]] == [\"note\", \"note\"]" && [ "$(wc -l < again.json)" -eq 1 ] && [ ! -s again.err ]'
sed 's/#e5484d/#00aa00/' pages/look.moss > look.new && mv look.new pages/look.moss
"$frog" embed pages/all.fletx > again.txt 2>&1
check "a sheet changed: the page is written again" again.txt eval 'grep -q "#00aa00" pages/all.html && json pages/.lily/embed/all.json "d[\"styles\"][0][\"value\"] == \"#00aa00\""'
check "without --release, the older library is gone" again.txt eval '[ -z "$(ls pages/.lily/froglet | grep -E "all_embed\.(dylib|so|dll)")" ] && json pages/.lily/embed/all.json "d[\"native\"] == {}"'
check "and the other program's is there" again.txt eval 'ls pages/.lily/froglet | grep -qE "script_embed\.(dylib|so|dll)"'
before=$(stamp $files)
printf '\nexport fun broken(): Int { return "x"; }\n' >> pages/all.fletx
"$frog" embed --json pages/all.fletx > wrong.json 2> wrong.err; code=$?
check "an error: its place in the author's file, exit 1" wrong.json eval '[ $code = 1 ] && [ ! -s wrong.err ] && json wrong.json "not d[\"ok\"] and [(e[\"severity\"], e[\"file\"].endswith(\"/pages/all.fletx\"), e[\"line\"], e[\"source\"][e[\"column\"] - 1:e[\"endColumn\"] - 1]) for e in d[\"diagnostics\"]] == [(\"error\", True, $(wc -l < pages/all.fletx), \"\\\"x\\\"\")]"'
check "and what the last run wrote is as it was" wrong.json eval '[ "$before" = "$(stamp $files)" ]'
sed '$d' pages/all.fletx > all.new && mv all.new pages/all.fletx

# Two pages of a folder.
"$frog" embed pages/all.fletx > /dev/null 2>&1; before=$(stamp $files)
"$frog" embed pages/plain.fletx > plain.txt 2>&1
check "a second page of the folder leaves the first as it is" plain.txt eval '[ "$before" = "$(stamp $files)" ] && [ -s pages/plain.html ] && [ -s pages/.lily/froglet/plain_embed.fletbc ] && ! grep -q look pages/.lily/embed/plain.json'
mkdir pages/.lily/embed/.new-old pages/.lily/embed/.new-other; touch -t 202001010000 pages/.lily/embed/.new-old
"$frog" embed pages/all.fletx --no-cache > /dev/null 2>&1
check "what a stopped run left goes after an hour, and not before" plain.txt eval '[ ! -e pages/.lily/embed/.new-old ] && [ -e pages/.lily/embed/.new-other ]'
rmdir pages/.lily/embed/.new-other
( for i in 1 2 3 4; do "$frog" embed pages/all.fletx --no-cache > "par$i.txt" 2>&1 & done; wait )
check "four at once: whole files, nothing left over" par1.txt eval 'json pages/.lily/embed/all.json "d[\"name\"] == \"all\"" && [ -z "$(find pages -name ".new-*")" ] && [ "$(grep -l "^Embedded" par?.txt | wc -l)" -eq 4 ]'
cp pages/plain.fletx pages/Plain-.fletx; mkdir names; mv pages/Plain-.fletx names/my-hud.fletx; cp names/my-hud.fletx names/my_hud.fletx
"$frog" embed names/my-hud.fletx > names.txt 2>&1; "$frog" embed names/my_hud.fletx > names2.txt 2>&1
check "two names that would be one file" names2.txt eval 'grep -q "^Embedded" names.txt && grep -q "FLET1883.*my_hud_embed" names2.txt'

# What it refuses.
refuses() { # refuses <what> <words> <arguments>: exit 1 with FLET1883 and the words
    local what=$1 words=$2; shift 2
    "$frog" embed "$@" > refused.txt 2>&1
    [ $? = 1 ] && grep -q "$words" refused.txt && pass "$what" || fail "$what" refused.txt
}
mkdir written; cp pages/plain.fletx written/; cp pages/plain.fletx written/other.fletx; echo '<!doctype html><p>mine' > written/plain.html
refuses "a page someone wrote is left as it is" "FLET1883.*someone wrote" written/plain.fletx
check "and it is" written/plain.html eval '[ "$(cat written/plain.html)" = "<!doctype html><p>mine" ] && [ ! -e written/.lily ]'
refuses "a file that is not there" "FLET1883: There is no file" written/none.fletx
refuses "a file of another kind" "FLET1883: 'plain.html' is not a program" written/plain.html
mkdir empty; refuses "a folder with nothing to embed" "FLET1883: The folder" empty
echo 'export fun help(): Int { return 1; }' > empty/part.fletx
refuses "a page with no App" "FLET1883: part.fletx has nothing to show" empty
printf 'include std.dom;\nexport fun App(name: String): Node { return <p>{name}</p>; }\n' > empty/part.fletx
refuses "an App that asks something" "FLET1883: App is called with nothing" empty
refuses "a native library with no compiler" "FLET1883: .*compiler" written/other.fletx --release --cc /none/clang
check "and nothing is left of it" refused.txt eval '[ -z "$(find written -name ".new-*")" ] && [ ! -e written/other.html ]'
refuses "a language without bindings" "FLET1883: frog embed --types has no bindings for 'cobol'" written/plain.fletx --types cobol
cat > empty/app.fletx <<'END'
include std.dom;
export class Player { var n: Int = 0; }
type Score = Int;
extern "app" fun save(player: Player);
extern "app" fun best(): Score;
extern "app" fun watch(every: fun(Int), name: String);
extern "app" fun both(then: fun(Int)): Int;
export fun App(): Node { return <p></p>; }
END
"$frog" embed --json empty > crossing.json 2>&1
check "a function of the application whose types do not cross, each at its place" crossing.json json crossing.json \
    '[(e["code"], e["line"], e["source"][e["column"] - 1:e["endColumn"] - 1]) for e in d["diagnostics"]] == [("FLET1881", 4, "Player"), ("FLET1881", 5, "Score"), ("FLET1881", 6, "fun(Int)"), ("FLET1881", 7, "Int")]'
"$frog" check --no-fix empty/app.fletx > crossing.txt 2>&1
check "and check says the same" crossing.txt eval '[ "$(grep -c "error FLET1881" crossing.txt)" = 4 ]'
for code in 1880 1881 1882 1883 1884 1885; do check "explain FLET$code" /dev/null eval '"$frog" explain FLET$code | grep -q "^FLET$code: "'; done

# A folder to ship.
mkdir -p ship/img; cp pages/plain.fletx ship/app.fletx; echo pixels > ship/img/a.png; echo 'p{}' > ship/own.css; echo KEY > ship/.env; echo '<p>other' > ship/other.html
"$frog" embed ship/app.fletx > /dev/null 2>&1; "$frog" embed ship -o ship/build --release > ship.txt 2>&1
( cd ship/build && find . -type f | sed -E 's/\.(dylib|so)$/.lib/' | LC_ALL=C sort ) > shipped.txt
check "-o gives a folder to ship, with the other files" shipped.txt eval '[ "$(tr "\n" " " < shipped.txt)" = "./.lily/.gitignore ./.lily/embed/app.built ./.lily/embed/app.json ./.lily/froglet/app_embed.fletbc ./.lily/froglet/app_embed.lib ./.lily/froglet/libapp_embed.lib ./app.html ./img/a.png ./other.html ./own.css " ]'
links() { grep -o 'rel="stylesheet" href="[^"]*"' "$1" | cut -d'"' -f4 | tr "\n" " "; }
check "the page links the style sheet beside it" ship/build/app.html eval '[ "$(links ship/build/app.html)" = "own.css " ]'
echo 'i{}' > ship/also.css; "$frog" embed ship > ship3.txt 2>&1
check "one put beside it since is linked too" ship3.txt eval '! grep -q "nothing changed" ship3.txt && [ "$(links ship/app.html)" = "also.css own.css " ]'
rm ship/also.css; "$frog" embed ship > ship3.txt 2>&1
check "and no more once it is gone" ship3.txt eval '[ "$(links ship/app.html)" = "own.css " ]'
echo more >> ship/img/a.png; "$frog" embed ship -o ship/build --release > ship2.txt 2>&1
check "a picture alone changed: it is copied" ship2.txt eval 'grep -q "nothing changed" ship2.txt && cmp ship/img/a.png ship/build/img/a.png'

# The examples.
"$frog" embed examples/hud > hud.txt 2>&1
check "the example of a page has nothing to say" hud.txt eval '[ "$(wc -l < hud.txt)" -eq 1 ] && json examples/hud/.lily/embed/hud.json "len(d[\"values\"]) == 2 and len(d[\"application\"]) == 2"'
"$frog" embed examples/rules/rules.flet > rules.txt 2>&1
check "nor has that of a script" rules.txt eval '[ "$(wc -l < rules.txt)" -eq 1 ] && json examples/rules/.lily/embed/rules.json "[f[\"name\"] for f in d[\"functions\"]] == [\"strike\", \"levelUp\"]"'

echo "$((all - bad)) of $all checks passed"
[ "$bad" = 0 ]
