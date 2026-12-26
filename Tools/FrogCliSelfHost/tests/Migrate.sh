#!/usr/bin/env bash
# Proves editions and `frog migrate` (step P3.8; Tools/FrogletEvals/DESIGN-EDITIONS.md) in the frog written in Froglet.
# With the real table: `--list` says 2026 is the only edition and explains the module alias rewrite; `edition = 2026` and
# `edition = [2026, strict]` compile; an unknown edition is FLET1509, two are FLET1510; a project in the current edition
# has nothing to migrate. With the test table (FROGLET_EDITIONS_TEST=1): a project in an older edition still compiles and
# runs, with one FLET1509 warning; `frog migrate --check` writes nothing; `frog migrate` rewrites the retired forms,
# several on one line too, states the new edition (block and line formats; Windows line ends kept) and the program prints
# the same; a project with a rewrite to check, or one that does not compile, is refused with every file unchanged; a
# retired edition is refused when compiling and still migrated; in the current edition a retired form is FLET1759, which
# `frog check` repairs (R2) without touching the edition, and `frog run` writes nothing; a file outside any project is in
# the current edition; a dependency folder with its own project.pad is left alone; `--to` goes forward only. Also runs the
# commands of Examples/Froglet/editions/README.md on a copy and compares their output with the README's.
#
#   Tools/FrogCliSelfHost/tests/Migrate.sh <native frog> <work folder>
#
# <native frog>: a frog built from Tools/FrogCliSelfHost (selfcompile.sh's frog-next). <work folder>: a new or empty
# folder; HOME and USERPROFILE point inside it. One line per check (`ok` or `FAIL`), then `N of M checks passed`; exit 0
# when all do.
set -u
usage="usage: Migrate.sh <native frog> <work folder>"
frog=${1:?$usage}
work=${2:?$usage}
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
mkdir -p "$work"
work=$(cd "$work" && pwd)
if [ -n "$(ls -A "$work" 2>/dev/null)" ]; then
    echo "Migrate.sh: $work is not empty" >&2
    exit 2
fi
mkdir -p "$work/home" "$work/cases"
export FROG_REPO_ROOT=$root HOME=$work/home USERPROFILE=$work/home
unset FROGLET_EDITIONS_TEST
example=$root/Examples/Froglet/editions
c=$work/cases

passed=0; total=0
check() { # check <name> <condition as a command...>
    local name=$1; shift
    total=$((total + 1))
    if "$@" > /dev/null 2>&1; then passed=$((passed + 1)); echo "ok   $name"; else echo "FAIL $name"; fi
}
run() { # run <name> <folder> <frog arguments...>: output in $work/<name>.out, exit code in $work/<name>.exit
    local name=$1 dir=$2; shift 2
    (cd "$dir" && timeout 300 "$frog" "$@" < /dev/null > "$work/$name.out" 2>&1; echo $? > "$work/$name.exit")
}
trun() { # trun: run with the test editions
    FROGLET_EDITIONS_TEST=1 run "$@"
}
has() { grep -qF -- "$2" "$work/$1.out"; }
lacks() { ! grep -qF -- "$2" "$work/$1.out"; }
exits() { [ "$(cat "$work/$1.exit")" = "$2" ]; }
fresh() { rm -rf "$c/$1"; cp -R "$example" "$c/$1"; }
same_tree() { diff -r "$1" "$2"; }
project() { # project <name> <project.pad text> <main.flet text>
    mkdir -p "$c/$1"
    printf '%s' "$2" > "$c/$1/project.pad"
    printf '%s' "$3" > "$c/$1/main.flet"
}

# ==== The real table: one edition, no change ====

run list "$work" migrate --list
check "list: 2026 is the current edition" has list "2026  current"
check "list: no change yet" has list "Changes: none yet"
check "list: module alias rewrite" has list "'import module as name'"
check "list: exit 0" exits list 0

project stated 'project stated {
    include std
    edition = 2026
}
' 'for (i in 0..2) { print(i); }
'
run stated-check "$c/stated" check --no-fix --warnings main.flet
check "edition = 2026 compiles, with no warning" exits stated-check 0
check "edition = 2026: no FLET1509" lacks stated-check FLET1509

project ruleset 'project ruleset {
    include std
    edition = [2026, strict]
}
' 'print("ok");
'
run ruleset "$c/ruleset" check --no-fix main.flet
check "edition = [2026, strict] compiles" exits ruleset 0

project unknown 'project unknown {
    include std
    edition = 2030
}
' 'print("ok");
'
run unknown "$c/unknown" check --no-fix main.flet
check "an unknown edition is FLET1509" has unknown "error FLET1509: '2030' is not a Froglet edition; the editions are 2026 (current). Write 'edition = 2026'."
check "an unknown edition: exit 1" exits unknown 1

project twice 'project twice {
    include std
    edition = 2026
    edition = 2026
}
' 'print("ok");
'
run twice "$c/twice" check --no-fix main.flet
check "a second dated edition is FLET1510" has twice "error FLET1510: The project already states edition '2026', at line 3 of project.pad: state one edition."

fresh real
run real-migrate "$c/real" migrate
check "real table: nothing to migrate" has real-migrate "nothing to migrate: the project is in edition 2026 (project.pad states none, so it is in the base edition)."
check "real table: exit 0" exits real-migrate 0
check "real table: nothing written" same_tree "$example" "$c/real"
run real-run "$c/real" run main.flet
check "real table: the example runs" diff "$work/real-run.out" "$example/expected.txt"

# Whole modules take aliases. The same-edition migration only changes the keyword of an aliased module.
aliases=$root/Examples/Froglet/import-alias
cp -R "$aliases" "$c/alias"
run alias-example "$c/alias" run main.flet
check "source and native aliases run" diff "$work/alias-example.out" "$aliases/expected.txt"
printf 'import game.score as g;\nprint(twice(21));\n' > "$c/alias/main.flet"
run alias-scope "$c/alias" check --no-fix main.flet
check "an alias does not open the module" has alias-scope FLET1204
printf 'import game.score as g;\ninclude game.score as g;\n' > "$c/alias/main.flet"
run alias-duplicate "$c/alias" check --no-fix main.flet
check "both spellings share one namespace" has alias-duplicate FLET1308
cat > "$c/alias/main.flet" <<'FLET'
// 🐸 include fake as comment;
include game.score as g; include std as io; // two aliases
include "game/score.flet" as path;
import game.score.{twice};
io.print(g.twice(7) + path.twice(7) + twice(7));
io.print("include fake as text;");
FLET
printf 'include game.score;\r\ninclude\tstd as io;\r\nio.print(twice(1));\r\n' > "$c/alias/other.fletx"
printf '// generated by a test\ninclude game.score as g;\n' > "$c/alias/generated.flet"
mkdir -p "$c/alias/child"
printf 'project child { include std }\n' > "$c/alias/child/project.pad"
printf 'include std as io;\n' > "$c/alias/child/main.flet"
cp -R "$c/alias" "$work/alias.before"
run alias-dry "$c/alias" migrate --check
check "alias preview exits 1" exits alias-dry 1
check "alias preview shows both edits" has alias-dry "  + import game.score as g; import std as io; // two aliases"
check "alias preview leaves every file alone" same_tree "$work/alias.before" "$c/alias"
run alias-move "$c/alias" migrate --to 2026
check "aliases migrate within 2026" exits alias-move 0
check "one report per changed line" has alias-move "2 lines in 2 files"
sed '2s/include/import/g' "$work/alias.before/main.flet" > "$work/alias.want"
check "quoted paths, selections, strings and comments stay" cmp "$work/alias.want" "$c/alias/main.flet"
printf 'include game.score;\r\nimport\tstd as io;\r\nio.print(twice(1));\r\n' > "$work/other.want"
check "plain include, tabs and CRLF stay in fletx" cmp "$work/other.want" "$c/alias/other.fletx"
check "generated code stays" cmp "$work/alias.before/generated.flet" "$c/alias/generated.flet"
check "nested project stays" same_tree "$work/alias.before/child" "$c/alias/child"
check "the manifest stays" cmp "$aliases/project.pad" "$c/alias/project.pad"
run alias-again "$c/alias" migrate --check
check "alias migration is idempotent" exits alias-again 0
check "no second edit" has alias-again "nothing to migrate"
project aliasbroken 'project aliasbroken {
    include std
}
' 'include std as io;
io.print(missing);
'
cp -R "$c/aliasbroken" "$work/aliasbroken.before"
run alias-broken "$c/aliasbroken" migrate
check "invalid program refuses alias conversion" exits alias-broken 1
check "invalid program is untouched" same_tree "$work/aliasbroken.before" "$c/aliasbroken"

# ==== The test table ====

trun tlist "$work" migrate --list
check "test list: three editions" has tlist "  test-old  retired (was accepted until 2026-06-30)"
check "test list: 2026 accepted until its date" has tlist "  2026  accepted until 2027-12-31"
check "test list: test-next current" has tlist "  test-next  current"
check "test list: the range change" has tlist "  test-next  shortcuts.range: write range(a, b)"

project combined 'project combined {
    include std
}
' 'include std as io;
for (i in 0..2) { io.print(i); }
'
cp -R "$c/combined" "$work/combined.before"
trun combined-preview "$c/combined" migrate --check
check "combined preview shows both changes" has combined-preview "2 lines in 1 file, and project.pad"
check "combined preview changes nothing" same_tree "$work/combined.before" "$c/combined"
trun combined "$c/combined" migrate
check "edition and alias migrate together" exits combined 0
check "combined: alias" grep -qx 'import std as io;' "$c/combined/main.flet"
check "combined: range" grep -qF 'range(0, 2)' "$c/combined/main.flet"
check "combined: manifest" grep -qF 'edition = test-next' "$c/combined/project.pad"
project uncertain 'project uncertain {
    include std
}
' 'include std as io;
List<Int> xs = [1, 2, 3, 4];
io.print(xs[1:3]);
'
cp -R "$c/uncertain" "$work/uncertain.before"
trun uncertain "$c/uncertain" migrate
check "an uncertain edition rewrite also refuses the alias change" has uncertain "no certain rewrite"
check "no partial alias migration" same_tree "$work/uncertain.before" "$c/uncertain"

# Both bounds are copied from the input. The included template supplies the range operator and a slice.
project counting 'project counting {
    include std
    languages { count = "grammars/loops.fgram" }
}
' 'include std as io;
include "two.count" as loops;
io.print(loops.total());
'
mkdir -p "$c/counting/grammars"
printf '0 2\n' > "$c/counting/two.count"
printf 'language loops { start = File }\ninclude "count.fgram"\n' > "$c/counting/grammars/loops.fgram"
cat > "$c/counting/grammars/count.fgram" <<'FGRAM'
tokens {
    skip SPACE = /[ \t\r\n]+/
    token RANGE = /[0-9]+\.\.[0-9]+/
    token NUMBER = /[0-9]+/
}
rules {
    File = Bounds EOF / Copied EOF
    Bounds = start:NUMBER n:NUMBER
    Copied = r:RANGE
}
lower {
    Copied = "export fun total(): Int { var s = 0; for (i in {r}) { s += i; }; return s; }"
    Bounds = """
        export fun total(): Int {
            List<Int> xs = [1];
            var sum = xs[:].length;
            for (i in {start}..{n}) { sum += i; }
            return sum;
        }
    """
}
FGRAM
cp -R "$c/counting" "$work/counting.before"
for mode in preview apply; do
    if [ "$mode" = preview ]; then
        trun "$mode" "$c/counting" migrate --check
    else
        trun "$mode" "$c/counting" migrate
    fi
    check "$mode: grammar migration refused" exits "$mode" 1
    for form in range slice; do
        check "$mode: locate the template emitting $form" has "$mode" \
            "refused grammars/count.fgram:13 FLET1759: update the grammar template that emits shortcuts.$form for two.count:1."
    done
    check "$mode: no generated rewrite proposed" lacks "$mode" "Write '"
    check "$mode: no partial migration" same_tree "$work/counting.before" "$c/counting"
done

# The same range spliced verbatim belongs to the input, even inside a template.
printf '0..2\n' > "$c/counting/two.count"
cp -R "$c/counting" "$work/spliced.before"
trun spliced "$c/counting" migrate
check "verbatim range: refused" exits spliced 1
check "verbatim range: report the input" has spliced "two.count:1 FLET1759: '0..2' (shortcuts.range)"
check "verbatim range: no template blamed" lacks spliced "update the grammar template"
check "verbatim range: no files changed" same_tree "$work/spliced.before" "$c/counting"

# An older edition keeps compiling and running, with one warning.
fresh old
trun old-check "$c/old" check --no-fix --warnings main.flet
check "older edition: compiles" exits old-check 0
check "older edition: FLET1509 warning with its date" has old-check "warning FLET1509: This project states no edition, so it is in edition 2026, which is accepted until 2027-12-31; the current edition is test-next."
trun old-run "$c/old" run main.flet
check "older edition: runs as before" diff "$work/old-run.out" "$example/expected.txt"
check "older edition: check and run wrote nothing" same_tree "$example" "$c/old"

# --check: the whole migration in memory.
fresh dry
trun dry "$c/dry" migrate --check
check "--check: would change" has dry "would change main.flet:7 shortcuts.range (edition test-next)"
check "--check: exit 1 (something to move)" exits dry 1
check "--check: nothing written" same_tree "$example" "$c/dry"

# The migration: two forms, two on one line, project.pad stating the new edition, the same output.
fresh moved
trun moved "$c/moved" migrate
check "migrate: exit 0" exits moved 0
check "migrate: the range rewritten" has moved "  + for (i in range(0, sorted.length)) {"
check "migrate: the slice rewritten" has moved "  + List<Int> sorted = scores.clone();"
check "migrate: two places on one line" has moved "  + for (i in range(0, 2)) { print(scores.clone().length + i); }"
check "migrate: project.pad states the edition" grep -qx "    edition = test-next" "$c/moved/project.pad"
check "migrate: the summary" has moved "from edition 2026 to test-next: 3 lines in 1 file, and project.pad."
check "migrate: the sub-project is not touched" same_tree "$example/tocheck" "$c/moved/tocheck"
trun moved-run "$c/moved" run main.flet
check "migrate: same output" diff "$work/moved-run.out" "$example/expected.txt"
trun moved-check "$c/moved" check --no-fix --warnings main.flet
check "migrate: the result checks with no FLET1509" lacks moved-check FLET1509
check "migrate: the result checks" exits moved-check 0
trun moved-again "$c/moved" migrate
check "migrate again: nothing to migrate" has moved-again "nothing to migrate: the project is in edition test-next."

# A rewrite to check refuses the migration, and nothing changes.
fresh refused
trun refused "$c/refused/tocheck" migrate
check "to check: refused, with the proposal" has refused "refused main.flet:4 shortcuts.slice: no certain rewrite (to check: 'print(xs.skip(1).take(2));')"
check "to check: not migrated" has refused "not migrated: 1 place cannot be moved with certainty"
check "to check: exit 1" exits refused 1
check "to check: every file unchanged" same_tree "$example" "$c/refused"

# A project that does not compile in its own edition is refused.
project broken 'project broken {
    include std
}
' 'for (i in 0..2) { print(i); }
print(missing);
'
cp -R "$c/broken" "$work/broken.before"
trun broken "$c/broken" migrate
check "broken: refused" has broken "not migrated: the project does not compile in its own edition 2026; fix it first. No file was changed."
check "broken: unchanged" same_tree "$work/broken.before" "$c/broken"

# A retired edition: refused when compiling, still migrated (two editions crossed).
project retired 'project retired {
    include std
    edition = test-old
}
' 'for (i in 0..2) { print(i); }
'
trun retired-check "$c/retired" check --no-fix main.flet
check "retired: FLET1509 naming frog migrate" has retired-check "error FLET1509: Edition test-old was accepted until 2026-06-30 and is retired: 'frog migrate' moves the project to edition test-next"
check "retired: exit 1" exits retired-check 1
trun retired "$c/retired" migrate
check "retired: migrated" exits retired 0
check "retired: the stated edition replaced" grep -qx "    edition = test-next" "$c/retired/project.pad"
trun retired-run "$c/retired" run main.flet
check "retired: runs after" grep -qx 1 "$work/retired-run.out"

# In the current edition, a retired form is refused; frog check repairs it (R2) and leaves the edition alone.
project current 'project current {
    include std
    edition = test-next
}
' 'for (i in 0..2) { print(i); }
'
trun current-run "$c/current" run main.flet
check "current: frog run refuses the form" has current-run "error FLET1759: '0..2' (shortcuts.range) is not part of edition test-next, stated at line 3 of project.pad ('edition = test-next'). Write 'range(0, 2)'; frog migrate moves a project from an older edition."
check "current: frog run wrote nothing" grep -qF "0..2" "$c/current/main.flet"
trun current-fix "$c/current" check main.flet
check "current: frog check repairs it" has current-fix "  + for (i in range(0, 2)) { print(i); }"
check "current: the repair compiles" exits current-fix 0
check "current: the edition is left alone" grep -qx "    edition = test-next" "$c/current/project.pad"

# A file outside any project is in the current edition.
mkdir -p "$c/loose"
printf 'for (i in 0..2) { print(i); }\n' > "$c/loose/main.flet"
trun loose "$c/loose" check --no-fix main.flet
check "loose file: in the current edition" has loose "is not part of edition test-next, the current edition, which a file outside any project is in."

# The line format, Windows line ends: the edition added as a line, the line ends kept.
mkdir -p "$c/lines"
printf 'name lines\ninclude std\n' > "$c/lines/project.pad"
printf 'var n = 0;\r\nfor (i in 0..3) { n += i; }\r\nprint(n);\r\n' > "$c/lines/main.flet"
trun lines "$c/lines" migrate
check "line format: migrated" exits lines 0
check "line format: edition line added" grep -qx "edition test-next" "$c/lines/project.pad"
check "line format: CRLF kept" grep -q $'^for (i in range(0, 3)) { n += i; }\r$' "$c/lines/main.flet"

# The same in the manifest's old name, read until its end of support.
mkdir -p "$c/oldname"
printf 'name oldname\ninclude std\n' > "$c/oldname/froglet.fletproj"
printf 'for (i in 0..3) { print(i); }\n' > "$c/oldname/main.flet"
trun oldname "$c/oldname" migrate
check "old name: migrated, with a warning" has oldname "warning FLET1523: froglet.fletproj is the old manifest"
check "old name: edition line added to it" grep -qx "edition test-next" "$c/oldname/froglet.fletproj"
check "old name: the file rewritten" grep -qx "for (i in range(0, 3)) { print(i); }" "$c/oldname/main.flet"

# --to goes forward only; an unknown target is a usage error.
trun back "$c/current" migrate --to 2026
check "--to backwards: refused" has back "frog migrate moves a project forward only."
check "--to backwards: exit 1" exits back 1
trun bogus "$c/current" migrate --to 2099
check "--to unknown: exit 2" exits bogus 2

# ==== The README's commands, on a copy ====
readme_block() { # <name>: the fenced block after the line `<!-- output: <name> -->` of the README
    awk -v m="<!-- output: $1 -->" '$0 == m { f = 1; next } f && /^```/ { if (b) exit; b = 1; next } f && b { print }' "$example/README.md"
}
demo="$work/editions-demo"
cp -R "$example" "$demo"
for name in list check migrate run refused; do
    case $name in
        list) (cd "$demo" && FROGLET_EDITIONS_TEST=1 timeout 300 "$frog" migrate --list; echo "exit $?") > "$work/readme-$name.out" 2>&1 ;;
        check) (cd "$demo" && FROGLET_EDITIONS_TEST=1 timeout 300 "$frog" check --no-fix --warnings main.flet; echo "exit $?") > "$work/readme-$name.out" 2>&1 ;;
        migrate) (cd "$demo" && FROGLET_EDITIONS_TEST=1 timeout 300 "$frog" migrate; echo "exit $?") > "$work/readme-$name.out" 2>&1 ;;
        run) (cd "$demo" && FROGLET_EDITIONS_TEST=1 timeout 300 "$frog" run main.flet; echo "exit $?") > "$work/readme-$name.out" 2>&1 ;;
        refused) (cd "$demo/tocheck" && FROGLET_EDITIONS_TEST=1 timeout 300 "$frog" migrate; echo "exit $?") > "$work/readme-$name.out" 2>&1 ;;
    esac
    # Only the absolute working directory varies between test runs.
    readme_block "$name" | awk -v folder="$demo" '{ sub("/tmp/editions-demo", folder); print }' > "$work/readme-$name.want"
    check "README: $name" diff "$work/readme-$name.out" "$work/readme-$name.want"
done

echo "$passed of $total checks passed"
[ "$passed" = "$total" ]
