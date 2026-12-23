#!/usr/bin/env bash
# What `frog run` starts after a program's top-level code: the entry function, whose result is shown (an Int is the exit
# code), project.pad's startup event, then the events of --invoke with their --arg values; and --native-out, which keeps
# the program instead of running it. The expected lines are what the C# frog printed on 2026-12-24.
#
#   Tools/FrogCliSelfHost/tests/RunEvents.sh <frog> <work folder>
set -u
frog=${1:?usage: RunEvents.sh <frog> <work folder>}
work=${2:?usage: RunEvents.sh <frog> <work folder>}
root=$(cd "$(dirname "$0")/../../.." && pwd)
mkdir -p "$work/home" "$work/project"
work=$(cd "$work" && pwd -P)
export HOME="$work/home" USERPROFILE="$work/home" FROG_REPO_ROOT="$root"
failed=0
cat > "$work/main.flet" <<'FLET'
event start(name: String, rounds: Int)
event tick(dt: Float)
event any(value: Any?)
event quit()

on start(name, rounds) {
    for (round in 1..rounds + 1) { print("round", round, "for", name) }
}
on tick(dt) { print("tick", dt) }
on tick(dt) { print("again", dt * 2.0) }
on any(value) { print("any", value ?? "nothing", value is Bool, value is Int, value is Float, value is String) }
on quit() { print("bye") }
fun answer(): String { return "answered" }
fun code(): Int { return 7 }
async fun later() { print("later") }
print("ready")
FLET
cp "$work/main.flet" "$work/project/main.flet"
printf 'project {\n    include std\n    startup { file = "main.flet", event = quit }\n}\n' > "$work/project/project.pad"

# expect <name> <exit code> <lines, \n between them> <arguments of frog run…>: what it prints, error lines by their code.
expect() {
    local name=$1 code=$2 wanted got left
    wanted=$(printf "$3"); shift 3
    got=$("$frog" run "$@" 2> "$work/said"); left=$?
    got=$(printf '%s\n%s' "$got" "$(sed -n 's/^error \(FLET[0-9]*: .*\)/\1/p' "$work/said")")
    if [ "$left" = "$code" ] && [ "$(printf '%s' "$got" | tr -d '\r')" = "$wanted" ]; then echo "ok   $name"; return; fi
    echo "FAIL $name (exit $left)"; printf '%s\n' "$got"; cat "$work/said"; failed=1
}

cd "$work"
expect "events in order, a handler after the other" 0 'ready\nround 1 for lily\nround 2 for lily\ntick 0.5\nagain 1\nbye' \
    main.flet --invoke start --arg lily --arg 2 --invoke tick --arg 0.5 --invoke nothing --arg 4 --invoke quit
expect "an Int for a Float" 0 'ready\ntick 2\nagain 4' main.flet --invoke tick --arg 2
expect "the entry, its result, then the event" 0 'ready\nanswered\nbye' main.flet --entry answer --invoke quit
expect "an entry's Int is the exit code" 7 'ready\nbye' main.flet --entry code --invoke quit
expect "an async entry shows nothing of its own" 0 'ready\nlater\nbye' main.flet --entry later --invoke quit
expect "values read as Froglet's" 0 'ready
any nothing false false false false
any true true false false false
any -3 false true true false
any 4 false true true false
any 1000 false false true false
any 0.5 false false true false
any 5 false false true false
any 1E+20 false false true false
any  false false false true
any 7 false true true false
any 1,000 false false false true
any 0x10 false false false true' \
    main.flet --invoke any --arg null --invoke any --arg True --invoke any --arg -3 --invoke any --arg +4 --invoke any --arg 1e3 \
    --invoke any --arg .5 --invoke any --arg 5. --invoke any --arg 99999999999999999999 --invoke any --arg "" --invoke any --arg " 7 " \
    --invoke any --arg 1,000 --invoke any --arg 0x10
expect "a value of the wrong type" 2 "ready\nFLET2005: Parameter 'rounds' expects 'Int', but received 'String'." \
    main.flet --invoke start --arg lily --arg three
# The C# frog runs the top-level code first and exits 2.
expect "a value too many" 1 "\nFLET4002: Event 'quit' expects 0 argument(s), but received 1." main.flet --invoke quit --arg 3
expect "a port out of range" 64 '\n' main.flet --port 70000
expect "a negative port" 64 '\n' main.flet --port -5
expect "--arg before any --invoke" 64 '\n' main.flet --arg 3
expect "a file given leaves the startup event" 0 'ready' project/main.flet
cd project
expect "project.pad's startup event, then --invoke" 0 'ready\nbye\ntick 1\nagain 2' --invoke tick --arg 1
rm -rf "$work/kept"
expect "--native-out runs nothing" 0 '\n' --native-out "$work/kept/program"
got=$("$work/kept/program" 2>&1 | tr -d '\r')
if [ "$got" = "$(printf 'ready\nbye')" ]; then echo "ok   the program kept runs"; else echo "FAIL the program kept: $got"; failed=1; fi

"$frog" doctor --ides > "$work/ides.json"
if grep -q '"id": "tadpole"' "$work/ides.json" && grep -q '"commandHint": "pond view --gui --project \\u003Cdir\\u003E"' "$work/ides.json"; then
    echo "ok   doctor --ides"
else
    echo "FAIL doctor --ides"; cat "$work/ides.json"; failed=1
fi
exit $failed
