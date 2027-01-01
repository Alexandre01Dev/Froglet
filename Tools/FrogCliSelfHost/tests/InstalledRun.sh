#!/usr/bin/env bash
# What a person who has just installed Froglet meets, with nothing else: no checkout, no FROG_REPO_ROOT.
#
#   bash Tools/FrogCliSelfHost/tests/InstalledRun.sh <native frog> <work folder>
#
# Lays out an install the way an installer does, under a throw-away home in <work folder>: home/.frog/bin/frog (a copy
# of <native frog>) and home/.frog/runtime (installer/runtime/assemble.sh of the checkout this script is in). Then,
# under `env -i` (HOME and USERPROFILE the throw-away home, PATH the install's bin and /usr/bin:/bin for the system's
# compiler) and from a folder of <work folder> that no checkout is above: frog new demo, and in it frog check, frog run
# (twice: the first compiles the runtime objects into home/.frog/cache/selfhost-rt, the second reuses them; both timed),
# frog test, frog build and the program it built; frog run of a single file in an empty folder; frog doctor. Last, what
# a person reads when the runtime is missing (a frog copied alone) and when no C compiler is on PATH.
#
# On Windows the install ships its runtime compiled (assemble.sh is given the frog, and the caller's clang compiles it):
# everything is then done with no clang on PATH, and no runtime object goes in the cache. The last two cases take that
# compiled runtime away.
# <work folder> must not be inside a checkout and must be new or empty.
# Last line: "InstalledRun.sh: N of N checks pass"; exit 1 when a check fails.
set -u
usage="usage: InstalledRun.sh <native frog> <work folder>"
frog_in=${1:?$usage}
work=${2:?$usage}
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
mkdir -p "$work"
work=$(cd "$work" && pwd)
if [ -n "$(ls -A "$work")" ]; then
    echo "InstalledRun.sh: $work is not empty" >&2
    exit 2
fi
d=$work
while [ "$d" != / ]; do
    if [ -f "$d/Froglet/Native/froglet-rt.c" ]; then
        echo "InstalledRun.sh: $work is inside a checkout ($d)" >&2
        exit 2
    fi
    d=$(dirname "$d")
done

home="$work/home"
bin="$home/.frog/bin"
mkdir -p "$bin" "$work/play" "$work/single" "$work/alone/bin"
exe=""
shown() { printf '%s\n' "$1"; } # a path as frog writes it
if [ -n "${WINDIR:-}" ]; then
    exe=.exe
    shown() { cygpath -w "$1"; }
fi
cp "$frog_in" "$bin/frog$exe"
chmod +x "$bin/frog$exe"
sh "$root/installer/runtime/assemble.sh" "$root" "$home/.frog/runtime" ${exe:+"$frog_in"} > "$work/assemble.log"

total=0
passed=0
check() { # <label> <ok 0|1> <detail>
    total=$((total + 1))
    if [ "$2" = 0 ]; then
        passed=$((passed + 1))
        echo "PASS  $1"
    else
        echo "FAIL  $1: $(printf '%s' "$3" | tr '\n' ' ' | cut -c1-400)"
    fi
}
# <folder> then the command: run with nothing of the caller's environment.
fresh() {
    local dir=$1
    shift
    (cd "$dir" && env -i ${exe:+WINDIR="$WINDIR" SYSTEMROOT="$SYSTEMROOT" PROCESSOR_ARCHITECTURE="$PROCESSOR_ARCHITECTURE"} HOME="$home" USERPROFILE="$home" PATH="$bin:/usr/bin:/bin" "$@")
}
stamps() {
    if [ "$(uname -s)" = Darwin ]; then
        /usr/bin/stat -f '%i %m %N' "$cache"/froglet-rt-*.o "$cache"/fletllvm-full-rt-*.o 2>/dev/null
    else
        ls -l --time-style=+%s.%N "$cache"/froglet-rt-*.o "$cache"/fletllvm-full-rt-*.o 2>/dev/null
    fi
}
now() { date +%s.%N; }
secs() { awk -v a="$1" -v b="$2" 'BEGIN { printf "%.2f", b - a }'; }

out=$(fresh "$work/play" frog new demo 2>&1)
code=$?
[ "$code" = 0 ] && [ -f "$work/play/demo/project.pad" ] && [ -f "$work/play/demo/main.flet" ]
check "frog new demo" $? "exit $code: $out"
demo="$work/play/demo"
cat > "$demo/demo_test.flet" <<'EOF2'
if (2 + 2 != 4) {
    throw Error("TestFailed", "2 + 2");
}
print("demo_test ran");
EOF2

out=$(fresh "$demo" frog check 2>&1)
code=$?
[ "$code" = 0 ] && printf '%s' "$out" | grep -q '^OK main.flet'
check "frog check in the new project" $? "exit $code: $out"

cache="$home/.frog/cache/selfhost-rt"
t0=$(now)
out=$(fresh "$demo" frog run 2>&1)
code=$?
t1=$(now)
first=$(secs "$t0" "$t1")
[ "$code" = 0 ] && [ "$(printf '%s' "$out" | tail -n 1 | tr -d '\r')" = "Hello, world!" ]
check "frog run in the new project prints the starter's line (first run, ${first} s)" $? "exit $code: $out"
objs=$(ls "$cache"/*.o 2>/dev/null | wc -l)
stamp_before=$(stamps)
if [ -n "$exe" ]; then
    [ -d "$cache" ] && [ "$objs" = 0 ]
    check "the first frog run took the runtime objects of the install" $? "$(ls -la "$cache" 2>&1)"
    stamp_before="none"
else
    [ "$objs" -ge 2 ]
    check "the first frog run put the runtime objects in ~/.frog/cache/selfhost-rt ($objs objects)" $? "$(ls -la "$cache" 2>&1)"
    grep -q ' -c .*fletllvm-froglet-rt\.c' "$cache"/froglet-rt-*.o.key
    check "the installed compiler uses the checked allocator" $? "$cache"
fi

t0=$(now)
out=$(fresh "$demo" frog run 2>&1)
code=$?
t1=$(now)
second=$(secs "$t0" "$t1")
stamp_after=$(stamps)
[ -z "$exe" ] || stamp_after="${stamp_after:-none}"
[ "$code" = 0 ] && [ "$(printf '%s' "$out" | tail -n 1 | tr -d '\r')" = "Hello, world!" ] && [ -n "$stamp_before" ] && [ "$stamp_before" = "$stamp_after" ]
check "a second frog run reuses the runtime objects, compiles none (${second} s)" $? "exit $code: $out / before: $stamp_before / after: $stamp_after"

out=$(fresh "$demo" frog test 2>&1)
code=$?
[ "$code" = 0 ] && printf '%s' "$out" | grep -q '^2 tests passed' && printf '%s' "$out" | grep -q 'demo_test.flet' && printf '%s' "$out" | grep -q 'greeting_test.flet'
check "frog test runs demo_test.flet" $? "exit $code: $out"

out=$(fresh "$demo" frog build 2>&1)
code=$?
[ "$code" = 0 ] && [ -x "$demo/build/demo$exe" ]
check "frog build makes build/demo" $? "exit $code: $out"
out=$(fresh "$work/play" "$demo/build/demo$exe" 2>&1 | tr -d '\r')
code=$?
[ "$code" = 0 ] && [ "$out" = "Hello, world!" ]
check "the built program runs" $? "exit $code: $out"

printf 'print("one file, no project");\n' > "$work/single/hello.flet"
out=$(fresh "$work/single" frog run hello.flet 2>&1)
code=$?
[ "$code" = 0 ] && [ "$(printf '%s' "$out" | tail -n 1 | tr -d '\r')" = "one file, no project" ]
check "frog run hello.flet in a folder with no project" $? "exit $code: $out"

out=$(fresh "$work/play" frog doctor --toolchain 2>&1)
code=$?
[ "$code" = 0 ] && printf '%s' "$out" | grep -q '^Status: OK' && printf '%s' "$out" | grep -qF "native-rt: $(shown "$home/.frog/runtime/native")"
check "frog doctor --toolchain: the toolchain is fine and the runtime is the install's" $? "exit $code: $out"

# Damage the install after a successful build: even a hot cache must not
# let frog use the raw runtime in the absence of the allocator adapter.
for file in fletllvm-allocator.h fletllvm-froglet-rt.c fletllvm-graph-world.c; do
    path="$home/.frog/runtime/llvm/$file"
    cmp -s "$root/Tools/FletLlvm/runtime/$file" "$path"
    check "the install includes $file" $? "$path"
    mv "$path" "$work/$file" || exit 1
    out=$(fresh "$demo" frog run 2>&1)
    code=$?
    mv "$work/$file" "$path" || exit 1
    [ "$code" != 0 ] && printf '%s' "$out" | grep -qF "$file is missing"
    check "a missing $file is diagnosed before reuse" $? "exit $code: $out"
done

# A frog copied alone, with no runtime beside it: what a person reads.
cp "$frog_in" "$work/alone/bin/frog$exe"
chmod +x "$work/alone/bin/frog$exe"
out=$(cd "$work/single" && env -i HOME="$home" USERPROFILE="$home" PATH="$work/alone/bin:/usr/bin:/bin" frog run hello.flet 2>&1)
code=$?
[ "$code" != 0 ] && printf '%s' "$out" | grep -q 'reinstall Froglet' && printf '%s' "$out" | grep -qF "$(shown "$work/alone/runtime")" && ! printf '%s' "$out" | grep -q 'FROG_REPO_ROOT'
check "no runtime: frog run says to reinstall, where it looked, and no FROG_REPO_ROOT" $? "exit $code: $out"
out=$(cd "$work/single" && env -i HOME="$home" USERPROFILE="$home" PATH="$work/alone/bin:/usr/bin:/bin" frog doctor 2>&1)
code=$?
[ "$code" != 0 ] && printf '%s' "$out" | grep -q 'toolchain: ERROR' && printf '%s' "$out" | grep -q 'reinstall Froglet'
check "no runtime: frog doctor says the same" $? "exit $code: $out"

# No C compiler on PATH: only the install's bin.
[ -z "$exe" ] || mv "$home/.frog/runtime/prebuilt" "$home/.frog/runtime/taken-away"
out=$(fresh "$work/single" env PATH="$bin" frog run hello.flet 2>&1)
code=$?
[ "$code" != 0 ] && printf '%s' "$out" | grep -q 'No C compiler found' && printf '%s' "$out" | grep -q 'apt install clang' && printf '%s' "$out" | grep -q 'xcode-select --install' && printf '%s' "$out" | grep -q 'winget install LLVM.LLVM'
check "no compiler: frog run says how to install clang on Linux, macOS and Windows" $? "exit $code: $out"
out=$(fresh "$work/single" env PATH="$bin" frog doctor 2>&1)
code=$?
[ "$code" != 0 ] && printf '%s' "$out" | grep -q 'toolchain: ERROR' && printf '%s' "$out" | grep -q 'No C compiler found'
check "no compiler: frog doctor says the same" $? "exit $code: $out"

echo "first frog run ${first} s, second ${second} s"
echo "InstalledRun.sh: $passed of $total checks pass"
[ "$passed" = "$total" ]
