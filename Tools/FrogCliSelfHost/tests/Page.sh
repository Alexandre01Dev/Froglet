#!/usr/bin/env bash
# The page writer of the frog written in Froglet: `frog build --target web` of a screen, graded as frog-evals grades it.
#
#   bash Tools/FrogCliSelfHost/tests/Page.sh <C# frog> <work folder> <FrogletEvals folder>
#
# <C# frog> hosts the frog written in Froglet (tests/frog-hosted.sh); it must have MOSS (the .moss styles compile).
# <work folder> is made if missing and holds the projects, the builds and the logs. <FrogletEvals folder> is
# Tools/FrogletEvals of the evals branch: its scripts/screen_grade.py grades each page in headless Chromium.
#
# The builds. The hosted frog compiles its own sources before it runs (80 to 110 s on the agents machine), past the
# grader's 60 s build limit. So every screen is built first by one hosted frog (frog-hosted.sh --batch: one
# `frog build --target web <project> -o <out>` per screen, in one process), and the grader's frog is then a script
# that hands back that build's output, exit code and pages for a project with the same files (exit 70 for a project
# the batch did not build). The time of the batch is printed.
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
usage="usage: Page.sh <C# frog> <work folder> <FrogletEvals folder>"
csfrog=${1:?$usage}
work=${2:?$usage}
evals=${3:?$usage}
here=$(cd "$(dirname "$0")" && pwd)
hosted="$here/frog-hosted.sh"
mkdir -p "$work"
work=$(cd "$work" && pwd)
export FROG_HOSTED_CSFROG=$csfrog
py=$(command -v python3 || command -v py)

# What a project's files are: the same for the project made here and the grader's copy of it.
cat > "$work/project-hash.sh" <<'EOF'
#!/usr/bin/env bash
cd "$1" && find . -type f | LC_ALL=C sort | while IFS= read -r f; do printf '%s\n' "$f"; cat "$f"; done | sha256sum | cut -c1-32
EOF
# The grader's frog: the batch's build of the same project, else a hosted build.
cat > "$work/page-frog.sh" <<EOF
#!/usr/bin/env bash
key=\$(bash "$work/project-hash.sh" .)
built="$work/prebuilt/\$key"
out=""
previous=""
for a in "\$@"; do [ "\$previous" = "-o" ] && out=\$a; previous=\$a; done
if [ -f "\$built/code" ] && [ -n "\$out" ] && [ "\$1" = "build" ]; then
    mkdir -p "\$out"
    [ -d "\$built/out" ] && cp -R "\$built/out/." "\$out/"
    cat "\$built/log"
    exit "\$(cat "\$built/code")"
fi
echo "page-frog.sh: the batch did not build this project (\$key): see $work/batch.log" >&2
exit 70
EOF
export FROG_SCREEN_FROG="bash $work/page-frog.sh"

# The projects: the task's given files and the candidate as app.<extension>, as the grader composes them.
mkdir -p "$work/projects" "$work/built" "$work/prebuilt" "$work/tasks"
: > "$work/batch.txt"
: > "$work/names.txt"
add_project() { # <name> <task folder> <candidate>
    local project="$work/projects/$1"
    mkdir -p "$project"
    find "$project" -mindepth 1 -delete
    if [ -d "$2/given" ]; then cp -R "$2/given/." "$project/"; fi
    local extension=${3##*.}
    tr -d '\r' < "$3" > "$project/app.$extension"
    find "$work/built/$1" -mindepth 1 -delete 2>/dev/null
    printf 'build\t--target\tweb\t%s\t-o\t%s\n' "$project" "$work/built/$1" >> "$work/batch.txt"
    echo "$1" >> "$work/names.txt"
}
own_task() { # <name> <screen> <checks>: a task of our own, a screen and its checks, no given file
    mkdir -p "$work/tasks/$1/given"
    printf '%s\n' "$2" > "$work/tasks/$1/app.fletx"
    printf '%s\n' "$3" > "$work/tasks/$1/checks.json"
    add_project "$1" "$work/tasks/$1" "$work/tasks/$1/app.fletx"
}

references=()
for task in "$evals"/suites/froglet-screens/tasks/* "$evals"/suites/froglet-screens-2/tasks/* "$evals"/suites/froglet-styles/tasks/*; do
    [ -f "$task/checks.json" ] || continue
    candidate=$(ls "$task"/solution.fletx "$task"/solution.moss 2>/dev/null | head -1)
    name=$(basename "$task")
    references+=("$(basename "$(dirname "$(dirname "$task")")")/$name")
    add_project "$name" "$task" "$candidate"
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
add_project compile-error "$work/tasks/compile-error" "$work/tasks/compile-error/app.fletx"

# The batch: every project built by one hosted frog.
start=$(date +%s)
bash "$hosted" --batch "$work/batch.txt" > "$work/batch.log" 2>&1
seconds=$(( $(date +%s) - start ))
count=$(wc -l < "$work/names.txt")
echo "built $count projects with one hosted frog in $seconds s (the hosted frog compiles its own sources first)"
if ! grep -q '^frog-hosted-batch-done$' "$work/batch.log"; then
    echo "FAIL  the hosted batch did not finish: $(tail -5 "$work/batch.log" | tr '\n' ' ' | cut -c1-400)"
fi
i=0
while IFS= read -r name; do
    log="$work/built/$name.log"
    awk -v i="$i" '$0 == "frog-hosted-run " i {on=1; next} on && $0 ~ "^frog-hosted-exit " i " " {exit} on' "$work/batch.log" > "$log"
    code=$(sed -n "s/^frog-hosted-exit $i \\(-\\{0,1\\}[0-9]*\\)\$/\\1/p" "$work/batch.log")
    if [ -n "$code" ]; then
        key=$(bash "$work/project-hash.sh" "$work/projects/$name")
        mkdir -p "$work/prebuilt/$key"
        find "$work/prebuilt/$key" -mindepth 1 -delete
        echo "$code" > "$work/prebuilt/$key/code"
        cp "$log" "$work/prebuilt/$key/log"
        if [ -d "$work/built/$name" ]; then cp -R "$work/built/$name" "$work/prebuilt/$key/out"; fi
    fi
    i=$((i + 1))
done < "$work/names.txt"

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
    cp "$work/grade.log" "$work/built/${reference#*/}.grade.log"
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
    cp "$work/grade.log" "$work/built/$1.grade.log"
    if [ $code -eq 0 ]; then echo "pass  $1: $2"
    else echo "FAIL  $1 (exit $code): $2: $(first 4)"; failures=$((failures + 1)); fi
}
check_own defect3-untyped-state "state text = \"\" then text.toUpper(), derived shown = matching(query) then shown.length, no type written"
check_own defect4-bound-field "value={text} empties the field when text = \"\" after typing (:placeholder-shown), typing reaches onInput, checked={done} follows done (:checked)"

code=$(cat "$work/prebuilt/$(bash "$work/project-hash.sh" "$work/projects/compile-error")/code" 2>/dev/null || echo "?")
if [ "$code" = "1" ] && [ ! -e "$work/built/compile-error/app.html" ] && grep -q 'error' "$work/built/compile-error.log"; then
    echo "pass  compile-error: the build stops with exit 1 and writes no page ($(grep -m1 -o 'FLET[0-9]*' "$work/built/compile-error.log"))"
else
    echo "FAIL  compile-error: exit $code, app.html $( [ -e "$work/built/compile-error/app.html" ] && echo written || echo absent): $(head -3 "$work/built/compile-error.log" | tr '\n' ' ')"
    failures=$((failures + 1))
fi

if bash "$here/../web/generate.sh" --check; then echo "pass  Cli/PageRuntime.flet is what web/generate.sh writes"
else echo "FAIL  Cli/PageRuntime.flet is not what web/generate.sh writes"; failures=$((failures + 1)); fi

echo "$failures of the page writer's own 4 tests fail"
echo "$passed of ${#references[@]} reference screens pass their checks when built by the frog written in Froglet"
