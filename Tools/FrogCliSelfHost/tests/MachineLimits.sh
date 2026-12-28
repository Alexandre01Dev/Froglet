#!/usr/bin/env bash
# MachineLimits.sh <frog> <work folder> [a folder of runners]: what a host may ask of FletVm for a stranger's bytecode
# (Docs/froglet/embed-machine.md): a call that does not end, or that takes too much memory or stack, is an error with its
# place, after which the machine takes the next call; a sandbox leaves nothing of the machine; and a file no compiler
# writes is an error too. machine_limits/host.py loads the runners as a host does, through their C ABI. Without a
# folder, the runners are built first (Tools/FletVm/build-runners.sh: minutes). FILES=<n> changed files are tried, 3000
# when not set, and a third as many pages. Prints one line a check.
set -u
[ $# -ge 2 ] || { echo "usage: MachineLimits.sh <frog> <work folder> [a folder of runners]" >&2; exit 2; }
frog=$(cd "$(dirname "$1")" && pwd)/$(basename "$1")
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
mkdir -p "$2" && work=$(cd "$2" && pwd)
[ -z "$(ls -A "$work")" ] || { echo "MachineLimits.sh: $work is not empty" >&2; exit 2; }
[ -z "${3:-}" ] || runners=$(cd "$3" && pwd)
export FROG_REPO_ROOT=$root HOME=$work PYTHONDONTWRITEBYTECODE=1
cp -R "$here"/machine_limits/. "$work/"
cd "$work" || exit 1
unset FLETVM_STEPS FLETVM_MEMORY FLETVM_SANDBOX FLETVM_NESTING

all=0 bad=0
pass() { all=$((all + 1)); echo "ok    $1"; }
fail() { all=$((all + 1)); bad=$((bad + 1)); echo "FAIL  $1"; [ -z "${2:-}" ] || head -40 "$2"; }
check() { # check <what> <file shown when it fails> <command...>
    what=$1 shown=$2; shift 2
    if "$@" > /dev/null 2>&1; then pass "$what"; else fail "$what" "$shown"; fi
}

if [ -z "${runners:-}" ]; then
    runners=$work/runners
    FROG=$frog bash "$root/Tools/FletVm/build-runners.sh" "$runners" dom embed > runners.txt 2>&1 ||
        { fail "the runners are built" runners.txt; exit 1; }
fi
case "$(uname -s)" in Darwin) end=dylib ;; *) end=so ;; esac
embed=$runners/libfletvm_embed.$end dom=$runners/libfletvm_dom.$end
for file in guest.flet reading.flet endless.fletx large.fletx printing.fletx keeping.fletx; do
    "$frog" build --bytecode "$file" -o "${file%.*}.fletbc" > build.txt 2>&1 || { fail "$file is compiled" build.txt; exit 1; }
done

# The threads a host has: a second one of a Mac has 512 KB, a main one 8 MB.
for stack in 512 8192; do
    python3 host.py limits "$embed" guest.fletbc $stack > limits-$stack.txt 2>&1
    check "each call past a limit is an error with its place, and the next one runs (a thread of $stack KB)" limits-$stack.txt \
        eval '[ "$(tail -1 limits-$stack.txt)" = "problems: 0" ] && [ "$(grep -c "^ok" limits-$stack.txt)" = 37 ]'
done

python3 host.py free "$embed" guest.fletbc > free.txt 2>&1
cat > free.want <<'TEXT'
spoken
before: speak 1 | wait 1 | time goes on
in: speak 1 | printed 'spoken\n' | time 0.0 | wait FLET5005: sleep is not given to a program in a sandbox: it w | good 42
in: speak 1 | printed 'spoken\n' | time 0.0 | wait FLET5005: sleep is not given to a program in a sandbox: it w | good 42
TEXT
check "in a sandbox a program prints to its host, reads a clock in milliseconds and does not sleep" free.txt cmp free.want free.txt

"$frog" build --native reading.flet -o reading > build.txt 2>&1 && ./reading > reading.want 2>&1
python3 host.py run "$embed" reading.fletbc > reading.txt 2>&1
check "std.json reads, refuses and writes as in a native program" reading.txt eval '[ -s reading.want ] && cmp reading.want reading.txt'

# A wait holds the host as a loop does.
printf 'async fun late() {\n    await sleep(60s);\n    print("woke");\n}\nlate();\n' > waiting.flet
sed 's/60s/20ms/' waiting.flet > short.flet
for file in waiting short; do "$frog" build --bytecode $file.flet -o $file.fletbc > build.txt 2>&1; done
FLETVM_STEPS=2000000 python3 host.py run "$embed" waiting.fletbc > waiting.txt 2>&1
check "a wait past the steps is an error at its place" waiting.txt eval 'grep -q "FLET5006: .*waiting.flet:2:5" waiting.txt && ! grep -q woke waiting.txt'
FLETVM_STEPS=2000000 python3 host.py run "$embed" short.fletbc > waiting.txt 2>&1
check "and a short one ends as it would" waiting.txt eval '[ "$(cat waiting.txt)" = woke ]'

# The page runner is opened by another library, which sets no limit: the environment does.
FLETVM_STEPS=200000 python3 host.py page "$dom" endless.fletbc large.fletbc > steps.txt 2>&1
check "FLETVM_STEPS ends a page's call that does not end, and the next page opens" steps.txt \
    eval '[ "$(grep -c "start: FLET5006: .*fletx:[0-9]*:[0-9]*) @[1-9]" steps.txt)" = 2 ]'
FLETVM_MEMORY=50000000 python3 host.py page "$dom" large.fletbc printing.fletbc > memory.txt 2>&1
check "FLETVM_MEMORY ends one that keeps too much, and the next page runs" memory.txt \
    eval 'grep -q "large.fletbc: start: FLET5007: .*large.fletx:[0-9]*:[0-9]*) @[1-9]" memory.txt && grep -q "printing.fletbc: started" memory.txt'
python3 host.py page "$dom" printing.fletbc > none.txt 2>&1
check "without them there is no limit, and no sandbox" none.txt \
    eval 'grep -q "printing.fletbc: started" none.txt && grep -q "^printed after 300000 turns" none.txt'
FLETVM_SANDBOX=1 python3 host.py page "$dom" printing.fletbc > sandbox.txt 2>&1
check "FLETVM_SANDBOX=1 keeps a page off the standard output" sandbox.txt \
    eval 'grep -q "printing.fletbc: started" sandbox.txt && ! grep -q "^printed" sandbox.txt'
for wrong in FLETVM_STEPS=many FLETVM_MEMORY=64MB FLETVM_SANDBOX=yes; do
    env $wrong python3 host.py page "$dom" printing.fletbc > wrong.txt 2>&1
    check "$wrong is refused, not left out" wrong.txt eval 'grep -q FLETVM06 wrong.txt && ! grep -q started wrong.txt'
done

# One runtime a library: a second page runs in a copy of the file under another name.
mkdir copies
python3 host.py pair "$dom" keeping.fletbc copies > pair.txt 2>&1
cat > pair.want <<'TEXT'
two runtimes: True
calls in turn: True
on two threads: True
one ends: FLET5006 | the other: 5501 b1 last
one is gone, the other: 5502 b1 alone
TEXT
check "two copies of the runner run two pages at once, each with its own globals, limits and end" pair.txt cmp pair.want pair.txt
rm -rf copies

# Bytecode no compiler writes: made on purpose, then by chance.
python3 forge.py guest.fletbc forged > forge.txt 2>&1
python3 host.py forged "$embed" forged > forged.txt 2>&1
check "jumps, counts and types no compiler writes are errors" forged.txt \
    eval '[ "$(grep -c "^ok" forged.txt)" = "$(ls forged | wc -l | tr -d " ")" ] && ! grep -q WRONG forged.txt'
check "a loop closed by its test, by a catch, a long turn and a long call count their steps" forged.txt \
    eval '[ "$(grep -c "^ok *\(loop-closed-by-its-test\|loop-through-a-catch\|long-turn\|long-call\): FLET5006" forged.txt)" = 4 ]'
change() { # change <runner> <file> <how many>: the file changed that many times, each one run
    first=0 tried=0
    while [ $first -lt "$3" ]; do
        rm -f seed
        python3 host.py mutate "$1" "$2" $first 250 "$work" 2>&1
        code=$?
        if [ $code != 0 ]; then
            # The process fell: which file did it, then the ones after it.
            echo "WRONG the runner fell (status $code) on seed $(cat seed)"
            first=$(($(cat seed) + 1))
        else
            first=$((first + 250))
        fi
        tried=$((tried + 1)); [ $tried -lt 200 ] || break
    done
}
files=${FILES:-3000}
change "$embed" guest.fletbc "$files" > mutated.txt
check "$files files changed at random are refused, or run to an answer or an error" mutated.txt \
    eval '! grep -q WRONG mutated.txt && grep -q " [1-9][0-9]* opened" mutated.txt'
change "$dom" keeping.fletbc $((files / 3)) > mutated-page.txt
check "$((files / 3)) pages changed at random, too" mutated-page.txt \
    eval '! grep -q WRONG mutated-page.txt && grep -q " [1-9][0-9]* opened" mutated-page.txt'

echo "$((all - bad)) of $all checks passed"
[ $bad = 0 ]
