#!/usr/bin/env bash
# The page writer of the frog written in Froglet: `frog build --target web` of a screen, graded as frog-evals grades it.
#
#   bash Tools/FrogCliSelfHost/tests/Page.sh <native frog> <work folder> [<FrogletEvals folder>]
#
# <work folder> is made if missing and holds the tasks and the logs. <FrogletEvals folder>: this tree's Tools/FrogletEvals when not
# given; its scripts/screen_grade.py builds each screen with this frog and grades the page in headless Chromium (CAPTURE_BROWSER names
# one).
#
# 1. The 22 reference answers of froglet-screens, froglet-screens-2 and froglet-styles (solution.fletx or
#    solution.moss, with the task's given files), graded: one line per task.
# 2. Defect 3: `state text = "";` then `text.toUpper()`, and `derived shown = matching(query);` then `shown.length`,
#    with no type written, build and work.
# 3. Defect 4: a field bound to a state (`value={text}`) follows it: assigning the state empties the field after the
#    person typed (the field shows its placeholder again); typing still reaches onInput; a box bound to a state
#    (`checked={done}`) follows it too.
# 4. A screen with a compile error builds nothing and exits 1.
# 5. Cli/PageRuntime.flet is what web/generate.sh writes.
# Last line: "N of 22 reference screens pass their checks when built by the frog written in Froglet".
set -u
usage="usage: Page.sh <native frog> <work folder> [<FrogletEvals folder>]"
frog=$(cd "$(dirname "${1:?$usage}")" && pwd)/$(basename "$1")
work=${2:?$usage}
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
evals=${3:-$root/Tools/FrogletEvals}
mkdir -p "$work"
work=$(cd "$work" && pwd)
export FROG_SCREEN_FROG="'$frog'" FROG_REPO_ROOT=$root
py=$(command -v python3 || command -v py)

mkdir -p "$work/graded" "$work/tasks"
own_task() { # <name> <screen> <checks>: a task of our own, a screen and its checks, no given file
    mkdir -p "$work/tasks/$1/given"
    printf '%s\n' "$2" > "$work/tasks/$1/app.fletx"
    printf '%s\n' "$3" > "$work/tasks/$1/checks.json"
}

references=()
for task in "$evals"/suites/froglet-screens/tasks/* "$evals"/suites/froglet-screens-2/tasks/* "$evals"/suites/froglet-styles/tasks/*; do
    [ -f "$task/checks.json" ] || continue
    references+=("$(basename "$(dirname "$(dirname "$task")")")/$(basename "$task")")
done

own_task defect3-untyped-state 'include std.dom;

fun matching(q: String): List<String> {
    List<String> all = ["apple", "banana", "cherry"];
    List<String> found = [];
    for (fruit in all) {
        if (fruit.contains(q)) { found.add(fruit); }
    }
    return found;
}

export fun App(): Node {
    state text = "";
    state query = "";
    derived shown = matching(query);
    return <div>
        <input id="text" onInput={fun(e: Event) { text = e.target.value; }}/>
        <p id="upper">{text.toUpper()}</p>
        <input id="query" onInput={fun(e: Event) { query = e.target.value; }}/>
        <p id="count">{shown.length}</p>
    </div>;
}' '[
  {"text": "#upper", "equals": ""},
  {"text": "#count", "equals": "3"},
  {"input": "#text", "text": "froglet"},
  {"text": "#upper", "equals": "FROGLET"},
  {"input": "#query", "text": "an"},
  {"text": "#count", "equals": "1"},
  {"input": "#query", "text": "a"},
  {"text": "#count", "equals": "2"}
]'

own_task defect4-bound-field 'include std.dom;

export fun App(): Node {
    state text = "";
    state done = false;
    return <div>
        <input id="field" placeholder="type here" value={text} onInput={fun(e: Event) { text = e.target.value; }}/>
        <p id="echo">{text}</p>
        <button id="clear" onClick={fun(e: Event) { text = ""; }}>Clear</button>
        <input id="box" type="checkbox" checked={done} onChange={fun(e: Event) { done = e.target.checked; }}/>
        <p id="state">{if (done) "on" else "off"}</p>
        <button id="reset" onClick={fun(e: Event) { done = false; }}>Reset</button>
    </div>;
}' '[
  {"count": "#field:placeholder-shown", "equals": 1},
  {"input": "#field", "text": "hello"},
  {"text": "#echo", "equals": "hello"},
  {"count": "#field:placeholder-shown", "equals": 0},
  {"click": "#clear"},
  {"text": "#echo", "equals": ""},
  {"count": "#field:placeholder-shown", "equals": 1},
  {"input": "#field", "text": "again"},
  {"text": "#echo", "equals": "again"},
  {"count": "#field:placeholder-shown", "equals": 0},
  {"click": "#box"},
  {"text": "#state", "equals": "on"},
  {"count": "#box:checked", "equals": 1},
  {"click": "#reset"},
  {"text": "#state", "equals": "off"},
  {"count": "#box:checked", "equals": 0},
  {"click": "#box"},
  {"text": "#state", "equals": "on"},
  {"count": "#box:checked", "equals": 1}
]'

mkdir -p "$work/tasks/compile-error/given"
printf '%s\n' 'include std.dom;' '' 'export fun App(): Node {' '    state count = 0;' '    return <p id="n">{count + missing}</p>;' '}' > "$work/tasks/compile-error/app.fletx"

grade() { # <candidate> <task folder>: the grader's exit code; its output in $work/grade.log
    "$py" "$evals/scripts/screen_grade.py" "$1" "$2" > "$work/grade.log" 2>&1
}
first() { grep -v '^$' "$work/grade.log" | head -"$1" | tr '\n' ' ' | cut -c1-400; }

passed=0
for reference in "${references[@]}"; do
    task="$evals/suites/${reference%%/*}/tasks/${reference#*/}"
    candidate=$(ls "$task"/solution.fletx "$task"/solution.moss 2>/dev/null | head -1)
    grade "$candidate" "$task"
    code=$?
    cp "$work/grade.log" "$work/graded/${reference#*/}.log"
    if [ $code -eq 0 ]; then
        passed=$((passed + 1))
        echo "pass  $reference"
    else
        echo "FAIL  $reference (exit $code): $(first 3)"
    fi
done

failures=0
check_own() { # <name> <what it shows>
    grade "$work/tasks/$1/app.fletx" "$work/tasks/$1"
    code=$?
    cp "$work/grade.log" "$work/graded/$1.log"
    if [ $code -eq 0 ]; then echo "pass  $1: $2"
    else echo "FAIL  $1 (exit $code): $2: $(first 4)"; failures=$((failures + 1)); fi
}
check_own defect3-untyped-state "state text = \"\" then text.toUpper(), derived shown = matching(query) then shown.length, no type written"
check_own defect4-bound-field "value={text} empties the field when text = \"\" after typing (:placeholder-shown), typing reaches onInput, checked={done} follows done (:checked)"

(cd "$work/tasks/compile-error" && "$frog" build --target web app.fletx -o "$work/compile-error" > "$work/compile-error.log" 2>&1)
code=$?
if [ "$code" = "1" ] && [ ! -e "$work/compile-error/app.html" ] && grep -q 'error' "$work/compile-error.log"; then
    echo "pass  compile-error: the build stops with exit 1 and writes no page ($(grep -m1 -o 'FLET[0-9]*' "$work/compile-error.log"))"
else
    echo "FAIL  compile-error: exit $code, app.html $( [ -e "$work/compile-error/app.html" ] && echo written || echo absent): $(head -3 "$work/compile-error.log" | tr '\n' ' ')"
    failures=$((failures + 1))
fi

if bash "$here/../web/generate.sh" --check; then echo "pass  Cli/PageRuntime.flet is what web/generate.sh writes"
else echo "FAIL  Cli/PageRuntime.flet is not what web/generate.sh writes"; failures=$((failures + 1)); fi

echo "$failures of the page writer's own 4 tests fail"
echo "$passed of ${#references[@]} reference screens pass their checks when built by the frog written in Froglet"
[ $failures -eq 0 ] && [ $passed -eq ${#references[@]} ]
