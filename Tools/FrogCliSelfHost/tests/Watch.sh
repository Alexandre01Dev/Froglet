#!/usr/bin/env bash
# Proves `frog check --watch` (Tools/FrogCliSelfHost/src/Cli/Watch.flet) in the frog written in Froglet, on a copy of
# Examples/Froglet/check-watch: the first check; an edit checked with the files importing it only; what changed
# printed (+ new, - fixed, ~ moved) and nothing else; after each edit, the error count of a whole `frog check --no-fix`
# of the same files; an error found when the bytecode is made (a String's slice) while the other modules are read
# without their bodies; a parse error, then the whole project again; project.pad changed, a file added; the files never
# written (a repair is shown, not applied); a folder dependency changed; a .ts beside a .flet; the human format. Then the time from a save to
# its status line, on a copy of Tools/FletLlvm: printed, and bounded loosely (the machine may be busy).
#
#   Tools/FrogCliSelfHost/tests/Watch.sh <native frog> <work folder>
#
# <native frog>: a frog built from Tools/FrogCliSelfHost (selfcompile.sh's frog-next). <work folder>: a new or empty
# folder; HOME and USERPROFILE point inside it. One line per check (`ok` or `FAIL`), then `N of M checks passed`; exit 0
# when all do. About a minute.
set -u
usage="usage: Watch.sh <native frog> <work folder>"
frog=${1:?$usage}
work=${2:?$usage}
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
mkdir -p "$work"
work=$(cd "$work" && pwd)
if [ -n "$(ls -A "$work" 2>/dev/null)" ]; then
    echo "Watch.sh: $work is not empty" >&2
    exit 2
fi
mkdir -p "$work/home"
export FROG_REPO_ROOT=$root HOME=$work/home USERPROFILE=$work/home

passed=0; total=0
check() { # check <name> <condition as a command...>
    local name=$1; shift
    total=$((total + 1))
    if "$@" > /dev/null 2>&1; then passed=$((passed + 1)); echo "ok   $name"; else echo "FAIL $name"; fi
}

watcher=
stop_watch() { [ -n "$watcher" ] && kill "$watcher" 2> /dev/null; wait "$watcher" 2> /dev/null; watcher=; }
trap stop_watch EXIT
# start_watch <folder> <output file> <arguments...>
start_watch() {
    local dir=$1 out=$2; shift 2
    : > "$out"
    (cd "$dir" && exec "$frog" check --watch "$@" < /dev/null > "$out" 2>&1) &
    watcher=$!
}
statuses() { grep -c '^watch' "$1"; }
# wait_status <output file> <count>: waits (60 s at most) until the watch has printed <count> status lines.
wait_status() {
    local i=0
    while [ "$(statuses "$1")" -lt "$2" ] && [ $i -lt 3000 ]; do sleep 0.02; i=$((i + 1)); done
    [ "$(statuses "$1")" -ge "$2" ]
}
# step: the lines the watch printed for its last check (after the previous status line).
since() { awk -v n="$2" '/^watch/ { k++; next } k == n - 1 { print }' "$1"; }
last_status() { grep '^watch' "$1" | tail -1; }
step_has() { since "$1" "$2" | grep -q -- "$3"; }
field() { last_status "$1" | tr ' ' '\n' | sed -n "s/^$2=//p"; }
# whole_errors <folder>: the errors of a whole `frog check --no-fix` of the folder's main.flet.
whole_errors() { (cd "$1" && "$frog" check --no-fix --format agent main.flet 2>&1 | grep -cE ':[0-9]+:[0-9]+ FLET[0-9]+ '); }

# ── the example runs (README.md) ──
cp -R "$root/Examples/Froglet/check-watch" "$work/r"
(cd "$work/r" && timeout 170 "$frog" run main.flet > "$work/run.out" 2>&1)
check "the example runs: total area: 12" grep -qx 'total area: 12' "$work/run.out"

# ── the example, agent format ──
p=$work/p
cp -R "$root/Examples/Froglet/check-watch" "$p"
out=$work/agent.out
start_watch "$p" "$out" --format agent
check "start: a status line" wait_status "$out" 1
check "start: every file checked" grep -q '^watch changed=started checked=4/4 ' "$out"
check "start: no error" test "$(field "$out" errors)" = 0
n=1

# 1. An error in a body of shapes.flet: its declarations unchanged, it is checked alone.
sed -i 's/    return r.width \* r.height;/    Int wrong = "area";\n    return r.width * r.height;/' "$p/shapes.flet"
n=$((n + 1)); wait_status "$out" $n
check "edit: one new error" step_has "$out" $n '^+ .*shapes.flet:5:17 FLET1215 '
check "edit: only it printed" test "$(since "$out" $n | grep -c '^[-+~] ')" = 1
check "edit inside a body: that file alone checked" grep -q '^watch changed=shapes.flet checked=1/4 ' <(last_status "$out")
check "edit: as many errors as a whole check" test "$(field "$out" errors)" = "$(whole_errors "$p")"

# 2. A line added above it: the same error, moved.
sed -i 's|^// Areas of a few shapes; main.flet imports this module.|&\n|' "$p/shapes.flet"
n=$((n + 1)); wait_status "$out" $n
check "move: shown as moved" step_has "$out" $n '^~ .*shapes.flet:6:17 FLET1215 '
check "move: not as new or fixed" test "$(since "$out" $n | grep -c '^[-+] ')" = 0

# 3. A file nobody imports: checked alone; nothing printed but the status.
printf 'fun unused(): Int {\n    return 1;\n}\n' > "$p/spare.flet"
n=$((n + 1)); wait_status "$out" $n
check "added file: the whole project again" grep -q '^watch changed=spare.flet checked=5/5 ' "$out"
printf 'fun unused(): Int {\n    return 2;\n}\n' > "$p/spare.flet"
n=$((n + 1)); wait_status "$out" $n
check "a file nobody imports: checked alone" grep -q '^watch changed=spare.flet checked=1/5 ' <(last_status "$out")
check "a file nobody imports: no diagnostic printed" test "$(since "$out" $n | grep -c '^[-+~] ')" = 0

# 4. The error fixed.
sed -i '/    Int wrong = "area";/d' "$p/shapes.flet"
n=$((n + 1)); wait_status "$out" $n
check "fix: shown as fixed" step_has "$out" $n '^- .*shapes.flet:6:17 FLET1215 '
check "fix: no error left" test "$(field "$out" errors)" = 0

# 5. An error the bytecode compiler finds (a String's slice), the other modules read without their bodies.
sed -i 's|    return "${name}: ${value}";|    String first = name[0:3];\n    return "${first}: ${value}";|' "$p/labels.flet"
n=$((n + 1)); wait_status "$out" $n
check "late failure: found" step_has "$out" $n '^+ .*labels.flet:3:20 FLET2503 '
check "late failure: its repair shown" step_has "$out" $n '^  write: '
check "late failure: as many errors as a whole check" test "$(field "$out" errors)" = "$(whole_errors "$p")"
check "late failure: the file not written" grep -q 'name\[0:3\]' "$p/labels.flet"

# 6. A parse error: the next check is whole.
sed -i 's|    String first = name\[0:3\];|    String first = name.substring(0, 3);|; s|^export fun label(name: String, value: Float): String {|export fun label(name: String, value: Float): String {{|' "$p/labels.flet"
n=$((n + 1)); wait_status "$out" $n
check "parse error: reported" test "$(field "$out" errors)" -ge 1
check "parse error: the slice fixed" step_has "$out" $n '^- .*FLET2503 '
sed -i 's|): String {{|): String {|' "$p/labels.flet"
n=$((n + 1)); wait_status "$out" $n
check "after a parse error: the whole project" grep -q '^watch changed=labels.flet checked=5/5 ' <(last_status "$out")
check "after a parse error: no error left" test "$(field "$out" errors)" = 0

# 6b. A declaration changed: label takes an Int; main.flet, which imports labels.flet, is checked again and fails.
sed -i 's|^export fun label(name: String, value: Float): String {|export fun label(name: String, value: Int): String {|' "$p/labels.flet"
n=$((n + 1)); wait_status "$out" $n
check "declaration: labels.flet and its importer checked" grep -q '^watch changed=labels.flet checked=2/5 ' <(last_status "$out")
check "declaration: the importer's error" step_has "$out" $n '^+ .*main.flet:6:.* FLET'
check "declaration: as many errors as a whole check" test "$(field "$out" errors)" = "$(whole_errors "$p")"
sed -i 's|^export fun label(name: String, value: Int): String {|export fun label(name: String, value: Float): String {|' "$p/labels.flet"
n=$((n + 1)); wait_status "$out" $n
check "declaration back: the importer's error fixed" step_has "$out" $n '^- .*main.flet:6:'
check "declaration back: no error left" test "$(field "$out" errors)" = 0

# 7. project.pad changed: the whole project.
printf '\n' >> "$p/project.pad"
n=$((n + 1)); wait_status "$out" $n
check "project.pad: the whole project" grep -q '^watch changed=project.pad checked=5/5 ' <(last_status "$out")
stop_watch
check "the watch printed nothing but diagnostics and status lines" test "$(grep -cvE '^(watch |[-+~] |  write: )' "$out")" = 0

# ── folder dependencies, beside the project and inside it: a change in one is one of the project's ──
d=$work/d
mkdir -p "$d/app/libs/inner" "$d/lib"
printf 'project acme.words {\n    version = "0.1.0"\n    include std\n}\n' > "$d/lib/project.pad"
printf 'export fun one(): Int { return 1; }\n' > "$d/lib/words.flet"
printf 'project acme.inner {\n    version = "0.1.0"\n    include std\n}\n' > "$d/app/libs/inner/project.pad"
printf 'export fun two(): Int { return 2; }\n' > "$d/app/libs/inner/inner.flet"
printf 'project app {\n    include std\n    dependencies {\n        acme.words { path = "../lib" }\n        acme.inner { path = "libs/inner" }\n    }\n}\n' > "$d/app/project.pad"
printf 'import acme.words.{one};\nimport acme.inner.{two};\nprint(one() + 1);\nprint(two() + 1);\n' > "$d/app/main.flet"
(cd "$d/app" && "$frog" install > "$work/d-install.log" 2>&1)
dout=$work/dependency.out
start_watch "$d/app" "$dout" --format agent main.flet
wait_status "$dout" 1
check "dependency: its files are watched" grep -q '^watch changed=started checked=7/7 .* errors=0 ' "$dout"
printf 'export fun one(): String { return "one"; }\n' > "$d/lib/words.flet"
wait_status "$dout" 2
check "dependency: a change of its declarations is checked in the project" step_has "$dout" 2 '^+ .*main.flet:3:.* FLET1224 '
check "dependency: as many errors as a whole check" test "$(field "$dout" errors)" = "$(whole_errors "$d/app")"
printf 'export fun one(): Int { return 1; }\n' > "$d/lib/words.flet"
wait_status "$dout" 3
check "dependency: and its repair" test "$(field "$dout" errors)" = 0
printf 'export fun two(): String { return "two"; }\n' > "$d/app/libs/inner/inner.flet"
wait_status "$dout" 4
check "dependency inside the project: a change of its declarations is checked too" step_has "$dout" 4 '^+ .*main.flet:4:.* FLET1224 '
printf 'export fun two(): Int { return 2; }\n' > "$d/app/libs/inner/inner.flet"
wait_status "$dout" 5
check "dependency inside the project: and its repair" test "$(field "$dout" errors)" = 0
stop_watch

# ── TypeScript: a .ts that imports a .flet, then a project whose .ts files are no source of its program ──
t=$work/t
mkdir -p "$t" "$work/u"
printf 'project watched {\n    include std\n}\n' | tee "$t/project.pad" > "$work/u/project.pad"
printf 'export fun area(side: Float): Float {\n    return side * side;\n}\n' > "$t/geometry.flet"
printf 'import { area } from "./geometry.flet";\n\nconst size: number = area(3);\nconsole.log(size);\n' > "$t/app.ts"
tout=$work/typescript.out
start_watch "$t" "$tout" --format agent app.ts
wait_status "$tout" 1
check "TypeScript: app.ts and what it imports are watched" grep -q '^watch changed=started checked=3/3 .* errors=0 ' "$tout"
printf 'export fun area(side: Float): String {\n    return "large";\n}\n' > "$t/geometry.flet"
wait_status "$tout" 2
check "TypeScript: another type in geometry.flet is an error of app.ts" step_has "$tout" 2 '^+ .*app.ts:3:.* FLET1362 '
printf 'export fun area(side: Float): Float {\n    return side * side;\n}\n' > "$t/geometry.flet"
wait_status "$tout" 3
check "TypeScript: and its repair" test "$(field "$tout" errors)" = 0
printf 'const wrong: string = size;\n' >> "$t/app.ts"
wait_status "$tout" 4
check "TypeScript: a mistake saved in app.ts" step_has "$tout" 4 '^+ .*app.ts:5:.* FLET1362 '
stop_watch
printf 'print(1);\n' > "$work/u/main.flet"
printf 'a segment of a video\n' > "$work/u/segment0.ts"
uout=$work/segments.out
start_watch "$work/u" "$uout" --format agent main.flet
wait_status "$uout" 1
check "a .ts that no file lets in is not watched" grep -q '^watch changed=started checked=2/2 ' "$uout"
printf 'another one\n' > "$work/u/segment0.ts"
sleep 2
check "and nothing is checked when it changes" test "$(statuses "$uout")" = 1
stop_watch

# ── the human format ──
h=$work/h
cp -R "$root/Examples/Froglet/check-watch" "$h"
hout=$work/human.out
start_watch "$h" "$hout"
wait_status "$hout" 1
check "human: the first line" grep -q '^watch: watching 4 files under .* (Ctrl+C to stop); checked in [0-9]* ms: 0 error(s), 0 warning(s) (no change)$' "$hout"
sed -i 's|^print(label("total area", total(rects)))|print(label("total area", total(rects)).size())|' "$h/main.flet"
wait_status "$hout" 2
check "human: the new error, its file and code" grep -q '^  new   error FLET1218 main.flet:6:' "$hout"
check "human: its repair" grep -q '^        write: ' "$hout"
check "human: the status" grep -q '^watch: main.flet changed; 1 of 4 files checked in [0-9]* ms: 1 error(s), 0 warning(s) (1 new, 0 fixed, 0 moved)$' "$hout"
check "human: the repair not applied" grep -q '\.size()' "$h/main.flet"
stop_watch

# ── the time from a save to its status line, on a copy of Tools/FletLlvm ──
l=$work/llvm
cp -R "$root/Tools/FletLlvm" "$l"
lout=$work/llvm.out
start_watch "$l" "$lout" --format agent main.flet
check "FletLlvm: first check" wait_status "$lout" 1
sleep 1
line=$(grep -n '    return ' "$l/Ir/Emitter.flet" | head -1 | cut -d: -f1)
times=()
for k in 1 2 3 4; do
    if [ $((k % 2)) = 1 ]; then
        sed -i "${line}s/^/    Int watchProbe = \"x\";\n/" "$l/Ir/Emitter.flet"
    else
        sed -i '/    Int watchProbe = "x";/d' "$l/Ir/Emitter.flet"
    fi
    t0=$(date +%s%N)
    wait_status "$lout" $((k + 1))
    times+=($(( ($(date +%s%N) - t0) / 1000000 )))
    sleep 0.5
done
stop_watch
grep '^watch changed=Ir' "$lout" | sed 's/^/  /'
echo "  save to status line (ms): ${times[*]}"
check "FletLlvm: an edit inside a body checks Emitter.flet alone" sh -c "[ \"\$(grep -c '^watch changed=Ir/Emitter.flet checked=1/[0-9]* ' '$lout')\" = 4 ]"
check "FletLlvm: the error found, then fixed" sh -c "grep -q '^+ .*Emitter.flet:${line}:.* FLET1215 ' '$lout' && grep -q '^- .*Emitter.flet:${line}:.* FLET1215 ' '$lout'"
best=$(printf '%s\n' "${times[@]}" | sort -n | head -1)
check "FletLlvm: a save checked in under 3 s (best ${best} ms)" test "$best" -lt 3000

echo "$passed of $total checks passed"
[ "$passed" = "$total" ]
