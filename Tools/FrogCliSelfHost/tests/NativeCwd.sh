#!/usr/bin/env bash
# The native frog acts on the working folder of its process, whatever PWD says.
#
#   bash Tools/FrogCliSelfHost/tests/NativeCwd.sh <native frog> <work folder>
#
# A program that is not a shell (an agent harness, an editor, CI, Python's subprocess.run(..., cwd=...)) can start the
# frog in a folder without updating PWD, which then still names the caller's folder. From a project folder, with PWD
# set to another existing folder, to a missing folder, and unset, then with a correct PWD (what a shell gives):
# `frog check` of a program, `frog run` of a program that reads a file beside it, and `frog build --target web` of a
# small screen. Last, an explicit FROG_CWD (set by hosts on purpose) still wins over the process's folder.
# <work folder> is made if missing and holds the project, the builds and the object cache.
# Last line: "N of N checks pass"; exit 1 when a check fails.
set -u
usage="usage: NativeCwd.sh <native frog> <work folder>"
frog=${1:?$usage}
work=${2:?$usage}
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
mkdir -p "$work"
work=$(cd "$work" && pwd)
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
export FROG_REPO_ROOT="$root" USERPROFILE="$work/home"
unset FROG_CWD CCMEL_CWD
mkdir -p "$work/home" "$work/project" "$work/elsewhere"
project="$work/project"
printf 'hello from data\n' > "$project/data.txt"
cat > "$project/main.flet" <<'EOF2'
include std.fs as fs;

print("read: ${fs.readText("data.txt").trim()}");
EOF2
cat > "$project/app.fletx" <<'EOF2'
include std.dom;

export fun App(): Node {
    state count = 0;
    return <button id="count" onClick={fun(e: Event) { count = count + 1; }}>{count}</button>;
}
EOF2

total=0
passed=0
check() { # <label> <ok 0|1> <detail>
    total=$((total + 1))
    if [ "$2" = 0 ]; then
        passed=$((passed + 1))
        echo "PASS  $1"
    else
        echo "FAIL  $1: $(printf '%s' "$3" | tr '\n' ' ' | cut -c1-300)"
    fi
}
# <how PWD is given> then the frog's arguments, run in the project folder.
in_project() {
    local how=$1
    shift
    case "$how" in
        other) (cd "$project" && PWD="$work/elsewhere" "$frog" "$@") ;;
        missing) (cd "$project" && PWD="$work/no-such-folder" "$frog" "$@") ;;
        unset) (cd "$project" && env -u PWD "$frog" "$@") ;;
        shell) (cd "$project" && "$frog" "$@") ;;
    esac
}

for how in other missing unset shell; do
    case "$how" in
        other) label="PWD names another folder" ;;
        missing) label="PWD names a missing folder" ;;
        unset) label="PWD is unset" ;;
        shell) label="PWD is the shell's (correct)" ;;
    esac
    out=$(in_project "$how" check main.flet 2>&1)
    code=$?
    [ "$code" = 0 ] && printf '%s' "$out" | grep -q '^OK main.flet'
    check "$label: frog check main.flet" $? "exit $code: $out"
    out=$(in_project "$how" run main.flet 2>&1)
    code=$?
    [ "$code" = 0 ] && [ "$out" = "read: hello from data" ]
    check "$label: frog run main.flet reads data.txt beside it" $? "exit $code: $out"
    web="$work/web-$how"
    rm -rf "$web"
    out=$(in_project "$how" build --target web app.fletx -o "$web" 2>&1)
    code=$?
    [ "$code" = 0 ] && [ -s "$web/app.html" ] && [ -s "$web/app.js" ]
    check "$label: frog build --target web app.fletx" $? "exit $code: $out"
done

# An explicit FROG_CWD keeps its meaning: the frog started in another folder reads the project named by FROG_CWD.
out=$(cd "$work/elsewhere" && FROG_CWD="$project" "$frog" check main.flet 2>&1)
code=$?
[ "$code" = 0 ] && printf '%s' "$out" | grep -q '^OK main.flet'
check "FROG_CWD names the project, the process is elsewhere: frog check main.flet" $? "exit $code: $out"

echo "$passed of $total checks pass"
[ "$passed" = "$total" ]
