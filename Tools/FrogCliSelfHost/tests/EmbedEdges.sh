#!/usr/bin/env bash
# EmbedEdges.sh <frog> <work folder> [<libfletvm_dom>]: `frog embed` with what people really do. The pages of
# tests/embed/edges: every type that crosses, names that are keywords elsewhere, a page in a folder with its sheet above it,
# a page with nothing to give, none to show; an application that sends anything (embed/edges.py). Then files saved at bad
# times: an error and its repair, a file taken away, a folder that cannot be written, a path with spaces and accents; and a
# program that calls a native library. Needs clang and python3. Prints one line a check.
set -u
[ $# -ge 2 ] || { echo "usage: EmbedEdges.sh <frog> <work folder> [<libfletvm_dom>]" >&2; exit 2; }
frog=$(cd "$(dirname "$1")" && pwd)/$(basename "$1")
runner=${3:-}
[ -z "$runner" ] || runner=$(cd "$(dirname "$runner")" && pwd)/$(basename "$runner")
here=$(cd "$(dirname "$0")" && pwd)
mkdir -p "$2" && work=$(cd "$2" && pwd)
[ -z "$(ls -A "$work")" ] || { echo "EmbedEdges.sh: $work is not empty" >&2; exit 2; }
export FROG_REPO_ROOT=$(cd "$here/../../.." && pwd) HOME=$work/home PYTHONDONTWRITEBYTECODE=1
mkdir -p "$HOME"
cp -R "$here/embed/edges" "$work/edges"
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
drive() { # drive <name> <arguments of edges.py>: its lines are checks of this script
    local name=$1; shift
    python3 "$here/embed/edges.py" "$@" > "$name.drive" 2>&1
    while IFS= read -r line; do
        case $line in
            ok*) all=$((all + 1)); echo "ok    $name:${line#ok   }";;
            *) echo "$line"; case $line in FAIL*) all=$((all + 1)); bad=$((bad + 1));; esac;;
        esac
    done < "$name.drive"
    [ -s "$name.drive" ] && ! grep -q Traceback "$name.drive" || fail "$name: the programs were driven to the end" "$name.drive"
}

# An author's pages.
for page in ui/screens/everything.fletx ui/keywords.fletx ui/list.fletx ui/untyped.fletx ui/nostore.fletx ui/emptystore.fletx twosheets.fletx wrong.fletx mainy.flet nothing.flet hello.flet bare.flet; do
    "$frog" embed "edges/$page" --release > said.txt 2>&1
    check "$page has nothing to say" said.txt eval '[ "$(wc -l < said.txt)" -eq 1 ] && grep -q "^Embedded" said.txt'
done
d=edges/ui/screens/.lily/embed/everything.json
check "files above the page are its sources" $d json $d 'sorted(s["path"] for s in d["sources"]) == ["../../shared/kinds.flet", "../../shared/look.moss", "everything.fletx"]'
check "a token says that a running page takes it" $d json $d '[(s["name"], s["live"]) for s in d["styles"]][:2] == [("color.accent", True), ("edge", True)]'
d=edges/.lily/embed/twosheets.json
check "a token two sheets have has two names" $d json $d '[(s["name"], s["property"], s["value"]) for s in d["styles"] if s["name"].startswith("ink")] == [("ink", "--lf-ink", "#0000cc"), ("ink--in-look", "--lf-ink--in-look", "#222222")]'
mkdir round; printf 'include std.dom;\ninclude "round.moss" as s;\nexport fun App(): Node { return <p class={s.card}>x</p>; }\n' > round/round.fletx
printf 'tokens { gap: 8px; }\nstyle card { radius: gap * 2; }\n' > round/round.moss
"$frog" embed --json round/round.fletx > said.json 2>&1
check "a place that keeps a token's value is a note, and the token is not live" said.json eval 'json said.json "[(n[\"severity\"], n[\"code\"], n[\"file\"][-11:], n[\"line\"]) for n in d[\"diagnostics\"]] == [(\"note\", \"FLET1354\", \"/round.moss\", 2)]" && json round/.lily/embed/round.json "[(s[\"name\"], s[\"live\"]) for s in d[\"styles\"]] == [(\"gap\", False)]"'
"$frog" embed round/round.fletx --types python,rust > said.txt 2>&1; "$frog" embed edges/twosheets.fletx --release --types python > said2.txt 2>&1
check "nor do the bindings offer it" said.txt eval '[ -s round/round.py ] && ! grep -q "gap" round/round.py round/round.rs && grep -q "ink_in_look" edges/twosheets.py'
"$frog" embed edges/ui/noapp.fletx > said.txt 2>&1
check "a page without App is told how to have one" said.txt eval 'grep -q "error FLET1883: noapp.fletx has nothing to show" said.txt && grep -q "export fun App(): Node" said.txt'
"$frog" embed edges/ui/privateapp.fletx > said.txt 2>&1
check "one whose App is not exported, too" said.txt eval 'grep -q "error FLET.*App" said.txt && [ ! -e edges/ui/privateapp.html ]'
mkdir odd; for line in 'extern "app" fun price(item: String): Int; extern "app" fun price(item: Int): Int;|FLET1881|declared twice in this file' 'extern "App" fun price(item: String): Int;|FLET3102|in small letters' \
    'store { n: Int = 1; __lfe: Int = 2 }|FLET1883|is the bridge'; do
    { echo 'include std.dom;'; echo "${line%%|*}"; echo 'export fun App(): Node { return <p>x</p>; }'; } > odd/one.fletx
    "$frog" embed odd/one.fletx > said.txt 2>&1; code=$?; rest=${line#*|}
    check "refused with words: ${line%%|*}" said.txt eval '[ $code = 1 ] && grep -q "^error ${rest%%|*}" said.txt && grep -q "${rest#*|}" said.txt'
done
printf 'include std.dom;\nexport fun App(): Int { return 5; }\n' > odd/one.fletx; "$frog" embed odd/one.fletx > said.txt 2>&1
check "an App that is no Node, at its type" said.txt eval 'grep -q "error FLET1883: App is what the page shows, a Node, and this one returns a value of type Int" said.txt && grep -q "one.fletx:2:19" said.txt'
cp -R "$FROG_REPO_ROOT/Packages/optional/lilyframe.moss" provider
printf 'project screens {\n    include std\n    dependencies {\n        lilyframe.moss { path = "../provider" }\n    }\n}\n' > edges/project.pad
(cd edges && "$frog" install --offline) || exit 1
"$frog" embed edges/ui/screens/everything.fletx --moss-tokens fixed -o fixed > said.txt 2>&1
d=fixed/.lily/embed/everything.json
check "tokens may stay as they are written" $d eval 'json $d "all(not s[\"live\"] for s in d[\"styles\"])" && ! grep -q "var(--lf" fixed/everything.html'

# Everything of them, both ways; and an application that sends anything.
for how in author host; do
    drive "$how, native" edges - $how
    [ -z "$runner" ] || drive "$how, bytecode" edges "$runner" $how
done
check "what is shipped does not name the folders of who made it" edges eval '! grep -rlF "$work" edges/.lily/froglet edges/ui/.lily/froglet edges/ui/screens/.lily/froglet edges/.lily/embed/*.json'

# Files saved at bad times. The program's folder: accents, a space, a quote.
room="$work/Écran d'accueil (é) \$1"
mkdir -p "$room/img"
cat > "$room/hud.fletx" <<'END'
include std.dom;
include "look.moss" as s;
include "parts.fletx" as parts;
store { health: Int = 100 }
export fun App(): Node { return <p class={s.panel}><parts.Line of={health()} /></p>; }
END
printf 'include std.dom;\nexport fun Line(of: Int): Node { return <b>{of}</b>; }\n' > "$room/parts.fletx"
printf 'tokens { ink: #222222; }\nstyle panel { color: ink; }\n' > "$room/look.moss"
embed() { "$frog" embed --json "$room/hud.fletx" "$@" > said.json 2> said.err; code=$?; }
kept() { ( cd "$room" && find . -type f -not -name '*.built' | LC_ALL=C sort | while IFS= read -r file; do cksum "$file"; done ); }
errs() { # errs <expression of the errors e>: the run failed, with these
    [ $code = 1 ] && [ "$(wc -l < said.json)" -eq 1 ] && json said.json "(lambda e: not d['ok'] and ($1))([x for x in d['diagnostics'] if x['severity'] == 'error'])"
}
embed
check "a path with spaces, accents, a quote and a dollar" said.json eval '[ $code = 0 ] && json said.json "__import__(\"os\").path.exists(d[\"description\"])" && json "$room/.lily/embed/hud.json" "sorted(s[\"path\"] for s in d[\"sources\"]) == [\"hud.fletx\", \"look.moss\", \"parts.fletx\"]"'
embed
check "and nothing to do the second time" said.json eval '[ $code = 0 ] && json said.json "d[\"ok\"]"'
embed --release
check "its native library" said.json eval '[ $code = 0 ] && json "$room/.lily/embed/hud.json" "len(d[\"native\"]) == 1"'
embed
kept > before.txt
for file in hud.fletx parts.fletx look.moss; do
    cp "$room/$file" good.txt
    printf '\nexport fun ((((\n' >> "$room/$file"
    embed
    check "$file saved with an error: it is told, in its own file" said.json errs "e and all(x['file'].endswith('/$file') and x['line'] >= 1 for x in e)"
    cat good.txt > "$room/$file"; kept > after.txt
    check "$file: what was made before is still there, whole" after.txt cmp before.txt after.txt
    embed
    check "$file right again: it builds" said.json eval '[ $code = 0 ] && json said.json "d[\"ok\"] and d[\"diagnostics\"] == []"'
    kept > after.txt
    check "$file: and gives the same, but the dates" after.txt eval 'diff before.txt after.txt | grep "^[<>]" | grep -v "/hud.json$" | wc -l | grep -qw 0'
    : > "$room/$file"
    embed
    check "$file saved empty: errors with words, or a page" said.json eval '[ "$(wc -l < said.json)" -eq 1 ] && json said.json "d[\"ok\"] or all(x[\"message\"] for x in d[\"diagnostics\"])"'
    mv "$room/$file" away.txt
    embed
    check "$file taken away: it is told, with a file and words" said.json errs "e and all(x['message'] and x['file'].startswith('/') for x in e) and '$file' in str(e)"
    cat good.txt > "$room/$file"; embed; kept > before.txt
done
printf '\xff\xfe\x00\x80 not text' > "$room/hud.fletx"; embed
check "a file that is no text" said.json eval '[ "$(wc -l < said.json)" -eq 1 ] && json said.json "not d[\"ok\"]"'
printf 'include std.dom;\nexport fun App(): Node { return <p>cut' > "$room/hud.fletx"; embed
check "a file cut in the middle" said.json errs "e[0]['line'] == 2"
printf '\xef\xbb\xbfinclude std.dom;\r\nstore { n: Int = 1 }\r\nexport fun App(): Node { return <p>{n()}</p>; }\r\nexport fun f(): Int { return "x"; }\r\n' > "$room/hud.fletx"; embed
check "a file of Windows: its lines and its columns" said.json errs "[(x['line'], x['source'][x['column'] - 1:x['endColumn'] - 1]) for x in e] == [(4, '\"x\"')]"
printf 'include std.dom;\nexport fun App(): Node { return <p>ok</p>; }\n' > "$room/hud.fletx"; embed
check "right again" said.json eval '[ $code = 0 ]'
( for i in 1 2 3 4 5 6; do printf 'include std.dom;\nexport fun App(): Node { return <p>turn %s</p>; }\n' $i > "$room/hud.new"; mv "$room/hud.new" "$room/hud.fletx"; sleep 0.1; done ) &
for i in 1 2 3 4 5 6; do "$frog" embed --json "$room/hud.fletx" > "turn$i.json" 2>&1; done; wait; embed
check "saved six times while it is built: the last one is what is there" "$room/hud.html" eval '[ $code = 0 ] && [ "$(grep -l "\"ok\":true" turn?.json | wc -l)" -eq 6 ] && grep -rq "turn 6" "$room/hud.html" "$room/.lily/froglet/hud_embed.fletbc"'

printf '{' > "$room/.lily/embed/hud.json"; embed
check "a description cut short by someone else is written again" said.json json "$room/.lily/embed/hud.json" 'd["name"] == "hud"'
mv "$room/.lily" "$room/.gone"; embed
check "and so is all of it, taken away" said.json json "$room/.lily/embed/hud.json" 'd["name"] == "hud"'
mkdir -p taken/plain.html taken/.lily/embed/other.json; cp edges/ui/nostore.fletx taken/plain.fletx; cp edges/ui/nostore.fletx taken/other.fletx
for name in plain other; do
    "$frog" embed --json taken/$name.fletx > said.json 2> said.err; code=$?
    check "a folder where a file goes ($name): an error, nothing written" said.json eval 'errs "\"is a folder\" in e[0][\"message\"]" && [ -z "$(ls taken/plain.html taken/.lily/embed/other.json | grep -v :)" ] && [ ! -e taken/other.html ]'
done
"$frog" embed --json "" > said.json 2> said.err; code=$?
check "an empty path" said.json errs "e[0]['code'] == 'FLET1883'"

if [ "$(id -u)" != 0 ]; then
    mkdir closed; cp edges/ui/nostore.fletx closed/; chmod 555 closed
    "$frog" embed --json closed/nostore.fletx > said.json 2> said.err; code=$?
    check "a folder that cannot be written" said.json errs "e[0]['code'] == 'FLET1883' and '/closed' in e[0]['message']"
    "$frog" embed --json closed/nostore.fletx -o opened > said.json 2> said.err; code=$?
    check "-o elsewhere does without it" said.json eval '[ $code = 0 ] && [ -s opened/nostore.html ]'
    chmod 755 closed; "$frog" embed closed/nostore.fletx > /dev/null 2>&1; cksum closed/nostore.html closed/.lily/embed/nostore.json > before.txt
    printf '\nexport fun one(): Int { return 1; }\n' >> closed/nostore.fletx; chmod 555 closed closed/.lily closed/.lily/embed closed/.lily/froglet
    "$frog" embed --json closed/nostore.fletx > said.json 2> said.err; code=$?
    cksum closed/nostore.html closed/.lily/embed/nostore.json > after.txt
    check "one closed later: an error, and what was there" said.json eval 'errs "e[0][\"code\"] == \"FLET1883\"" && cmp before.txt after.txt'
    chmod 755 closed closed/.lily closed/.lily/embed closed/.lily/froglet
    chmod 000 closed/nostore.fletx; "$frog" embed --json closed/nostore.fletx > said.json 2> said.err; code=$?
    check "a page that cannot be read" said.json errs "'nostore.fletx' in str(e)"
    chmod 644 closed/nostore.fletx
fi

# A native library, which bytecode cannot call.
case "$(uname -s)" in
    Darwin) end=dylib shared=-dynamiclib;;
    *) end=so shared="-shared -fPIC";;
esac
"$frog" embed --json edges/weigh.flet > said.json 2> said.err; code=$?
check "a native library that is nowhere: an error at its declaration" said.json errs "[(x['code'], x['line'], 'libbag.$end' in x['help'], 'project.pad' in x['help']) for x in e] == [('FLET3102', 2, True, True)]"
echo 'int other(void) { return 1; }' > other.c; clang $shared -o edges/libbag.$end other.c
"$frog" embed --json edges/weigh.flet > said.json 2> said.err; code=$?
check "one without the function: the same" said.json errs "[(x['code'], x['line'], 'bag_weight' in x['message']) for x in e] == [('FLET3103', 2, True)]"
clang $shared -o edges/libbag.$end edges/tools.c
"$frog" embed edges/weigh.flet > said.txt 2>&1
check "beside the script: it is built as a library, and says why" said.txt eval 'grep -q "^note FLET1886: This program calls the native library .bag." said.txt && grep -q "^Embedded" said.txt'
d=edges/.lily/embed/weigh.json
check "its description names no bytecode" $d eval 'json $d "\"bytecode\" not in d and len(d[\"native\"]) == 1" && [ ! -e edges/.lily/froglet/weigh_embed.fletbc ]'
drive "a native library" edges - native
"$frog" embed --json edges/weigh.flet --release > said.json 2> said.err; code=$?
check "--release has nothing to explain" said.json eval '[ $code = 0 ] && json said.json "d[\"diagnostics\"] == []" && json $d "\"bytecode\" not in d"'
mkdir -p named/native; cp edges/weigh.flet named/; mv edges/libbag.$end named/native/
case "$(uname -s)-$(uname -m)" in
    Darwin-arm64) platform=osx-arm64;;
    Darwin-*) platform=osx-x64;;
    *-aarch64) platform=linux-arm64;;
    *) platform=linux-x64;;
esac
printf 'project named {\n    version = "0.1.0"\n    include std\n    native bag { %s = "native/libbag.%s" }\n}\n' $platform $end > named/project.pad
"$frog" embed named/weigh.flet > said.txt 2>&1
check "where project.pad says" said.txt eval 'json named/.lily/embed/weigh.json "len(d[\"native\"]) == 1 and \"project.pad\" in [s[\"path\"] for s in d[\"sources\"]]"'
check "explain FLET1886" /dev/null eval '"$frog" explain FLET1886 | grep -q "^FLET1886: "'

echo "$((all - bad)) of $all checks passed"
[ "$bad" = 0 ]
