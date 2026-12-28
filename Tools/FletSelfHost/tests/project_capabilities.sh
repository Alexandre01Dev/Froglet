#!/usr/bin/env bash
# Proves that the compiler written in Froglet holds a project's own code to the `capability` lines of its project.pad
# (HANDOVER-gaps-after-p3.md, gap 10): an include or import of std.fs, std.env or std.process in a file of the
# project, without the line that grants it, is FLET4202 at the include, naming the line to add; a call to std.http's
# listen without `capability net` is FLET4202 at the call (escape and the routes need no grant). Without the line
# every function of std.fs and std.env, and listen, fails when it runs (FLET3006); `process` must be requested
# (FROGLET_SPEC.md §15.4.8). `fs-read` grants reading, `capability <name> off` withdraws a line, a `capabilities` line
# holds the project to it instead (FLET1736, as a package), and a file of no project is not checked.
#
#   Tools/FletSelfHost/tests/project_capabilities.sh <native frog> <work folder>
#
# <native frog>: a frog built from Tools/FrogCliSelfHost (selfcompile.sh's frog-next). One `FAIL` line per failing
# check, then `N of M checks passed`; exit 0 when all do.
set -u
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
frog=${1:?usage: project_capabilities.sh <native frog> <work folder>}
work=${2:?usage: project_capabilities.sh <native frog> <work folder>}
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
mkdir -p "$work/home"
work=$(cd "$work" && pwd)
export FROG_REPO_ROOT=$root HOME=$work/home
passed=0; total=0
check() { # check <name> <got file> <expected file>
    total=$((total + 1))
    if diff "$2" "$3" > "$work/$1.diff" 2>&1; then passed=$((passed + 1)); echo "ok   $1"
    else echo "FAIL $1: $(head -3 "$work/$1.diff" | tr '\n' ' ')"; fi
}
# project <name> <project block lines>: a folder with that project.pad (none when the lines are "-").
project() {
    mkdir -p "$work/$1"
    if [ "$2" != "-" ]; then
        printf 'project %s {\n    include std\n%s}\n' "$1" "$2" > "$work/$1/project.pad"
    fi
}
# verdict <name> [file]: the codes, positions and lines to add that frog check gives, then its exit code.
verdict() {
    (cd "$work/$1" && timeout 300 "$frog" check --no-fix "${2:-main.flet}" > "$work/$1.out" 2>&1)
    status=$?
    {
        grep -o '^error FLET[0-9]*' "$work/$1.out"
        grep -o -- '--> [^ ]*' "$work/$1.out" | sed 's|^--> ||; s|.*/||'
        grep -o "add 'capability [a-z-]*" "$work/$1.out"
        echo "exit $status"
    } > "$work/$1.got"
}

# The case of Guarantees.sh: std.fs with no capability line.
project nocap ""
printf 'include std.fs as fs;\nprint(fs.readText("x.txt"))\n' > "$work/nocap/main.flet"
verdict nocap
printf "error FLET4202\nmain.flet:1:1\nadd 'capability fs\nexit 1\n" > "$work/nocap.want"
check fs-without-line "$work/nocap.got" "$work/nocap.want"
total=$((total + 1))
if grep -q "add 'capability fs \"<folder>\"' (or 'capability fs-read \"<folder>\"' to read only) to project.pad" "$work/nocap.out"; then
    passed=$((passed + 1)); echo "ok   message-names-the-line"
else echo "FAIL message-names-the-line: $(head -1 "$work/nocap.out")"; fi

# fs-read grants reading files: the same program compiles and reads its file.
project reading '    capability fs-read "."
'
cp "$work/nocap/main.flet" "$work/reading/main.flet"
echo hello > "$work/reading/x.txt"
verdict reading
printf 'exit 0\n' > "$work/reading.want"
check fs-read-grants "$work/reading.got" "$work/reading.want"
# Compiler notices (including the cycle collector diagnostic) go to stderr. Check the program's
# exact output and exit status independently, and keep the diagnostics in the test directory.
(cd "$work/reading" && timeout 300 "$frog" run main.flet > "$work/reading.run" 2> "$work/reading.err")
status=$?
printf 'exit %s\n' "$status" >> "$work/reading.run"
printf 'hello\n\nexit 0\n' > "$work/reading.run.want"
check fs-read-runs "$work/reading.run" "$work/reading.run.want"

# env needs its own line, at its include; std.http's escape and routes need no grant, so its include is not refused.
project netenv '    capability fs "."
'
printf 'include std.fs as fs;\ninclude std.env as env;\ninclude http;\nprint(escapeHtml("<b>"))\n' > "$work/netenv/main.flet"
verdict netenv
printf "error FLET4202\nmain.flet:2:1\nadd 'capability env\nexit 1\n" > "$work/netenv.want"
check env-at-include "$work/netenv.got" "$work/netenv.want"
project escape ''
printf 'include http;\nvar server = HttpServer()\nserver.get("/", fun(request: HttpRequest, response: HttpResponse) {\n    response.text("hi")\n})\nprint(escapeHtml("<b>"), server.listening)\n' > "$work/escape/main.flet"
verdict escape
printf 'exit 0\n' > "$work/escape.want"
check http-without-listen "$work/escape.got" "$work/escape.want"
# (Such programs run without a grant: Tools/FrogCliSelfHost/tests/HttpServer.sh.)

# Listening needs net: the call to listen is refused, naming the line; with the line it compiles.
project listen ''
printf 'include http;\nvar server = HttpServer()\nprint(server.listening)\nif (server.listening) {\n    server.listen(8080)\n}\n' > "$work/listen/main.flet"
verdict listen
printf "error FLET4202\nmain.flet:5:5\nadd 'capability net\nexit 1\n" > "$work/listen.want"
check listen-without-net "$work/listen.got" "$work/listen.want"
project listening '    capability net "127.0.0.1:8080"
'
cp "$work/listen/main.flet" "$work/listening/main.flet"
verdict listening
printf 'exit 0\n' > "$work/listening.want"
check listen-with-net "$work/listening.got" "$work/listening.want"

# A module of the project that the entry imports is held to the same lines.
project imported '    capability fs "."
'
printf 'include std.process as process;\nexport fun shell(): String {\n    return "sh";\n}\n' > "$work/imported/tools.flet"
printf 'import tools.{shell};\nprint(shell())\n' > "$work/imported/main.flet"
verdict imported
printf "error FLET4202\ntools.flet:1:1\nadd 'capability process\nexit 1\n" > "$work/imported.want"
check imported-module "$work/imported.got" "$work/imported.want"

# `capability fs off` withdraws the line before it.
project withdrawn '    capability fs "."
    capability fs off
'
cp "$work/nocap/main.flet" "$work/withdrawn/main.flet"
verdict withdrawn
printf "error FLET4202\nmain.flet:1:1\nadd 'capability fs\nexit 1\n" > "$work/withdrawn.want"
check off-withdraws "$work/withdrawn.got" "$work/withdrawn.want"

# A `capabilities` line holds the project's code to what it declares, as a package is held (FLET1736), and what it
# declares is enough: its users grant it.
project library '    capabilities fs net
'
printf 'include std.fs as fs;\ninclude http;\nprint("x")\n' > "$work/library/main.flet"
verdict library
printf 'exit 0\n' > "$work/library.want"
check capabilities-line "$work/library.got" "$work/library.want"
project tidy '    capabilities env
'
printf 'include http;\nprint("x")\n' > "$work/tidy/main.flet"
verdict tidy
printf 'error FLET1736\nmain.flet:1:1\nexit 1\n' > "$work/tidy.want"
check capabilities-line-holds "$work/tidy.got" "$work/tidy.want"
total=$((total + 1))
if grep -q "Package 'tidy' reaches module 'std.http', which needs the 'net' capability .*add 'net' to its 'capabilities' line" "$work/tidy.out"; then
    passed=$((passed + 1)); echo "ok   capabilities-line-message"
else echo "FAIL capabilities-line-message: $(head -1 "$work/tidy.out")"; fi

# A file of no project (a script) is not checked.
project script -
cp "$work/nocap/main.flet" "$work/script/main.flet"
verdict script
printf 'exit 0\n' > "$work/script.want"
check no-project "$work/script.got" "$work/script.want"

echo "$passed of $total checks passed"
[ "$passed" = "$total" ]
