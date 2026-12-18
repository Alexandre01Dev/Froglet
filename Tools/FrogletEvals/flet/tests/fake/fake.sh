#!/usr/bin/env bash
# A fake model for the harness's tests: no model is called. Usage, as a profile's command:
#   bash fake.sh <mode> <suite folder> [seconds]
# It reads the conversation on its standard input, finds the task whose prompt's first line it holds (the longest
# such line wins), and prints a canned reply:
#   reference  the task's reference solution, fenced with its language
#   nocompile  a file that does not compile
#   wrong      the task's first wrong* file, else the next task's solution
#   nocode     a reply whose only fence is empty
#   fail       nothing, and exit code 1 with a message on standard error
#   slow       waits <seconds>, then answers as reference; with a fourth argument, appends "start <time>" and
#              "end <time>" lines to that file
mode="$1"
suite="$2"
input="$(cat)"
task=""
best=0
for dir in "$suite"/tasks/*/; do
    first="$(head -n 1 "$dir/prompt.md" | tr -d '\r')"
    if [ -n "$first" ] && [ "${#first}" -gt "$best" ] && grep -qF -- "$first" <<< "$input"; then
        task="$(basename "$dir")"
        best="${#first}"
    fi
done
# The fence's language is the file's extension (froglet for .flet, python for .py).
fence() {
    local language="${1##*.}"
    [ "$language" = flet ] && language=froglet
    [ "$language" = py ] && language=python
    printf '```%s\n%s\n```\n' "$language" "$(cat "$1")"
}
solution() { ls "$suite/tasks/$1"/solution.* | head -n 1; }
case "$mode" in
    reference) fence "$(solution "$task")" ;;
    nocompile) printf 'Here it is:\n\n```froglet\nfun broken( {\n    return\n```\n' ;;
    wrong)
        wrong="$(ls "$suite/tasks/$task"/wrong* 2> /dev/null | head -n 1)"
        if [ -n "$wrong" ]; then
            fence "$wrong"
        else
            next="$(ls "$suite/tasks" | grep -A1 -x -- "$task" | tail -n 1)"
            [ "$next" = "$task" ] && next="$(ls "$suite/tasks" | head -n 1)"
            fence "$(solution "$next")"
        fi ;;
    nocode) printf 'I would rather not.\n\n```\n\n```\n' ;;
    fail) echo "fake failure: the usage limit is reached" >&2; exit 1 ;;
    slow)
        [ -n "${4:-}" ] && echo "start $(date +%s.%N)" >> "$4"
        sleep "$3"
        [ -n "${4:-}" ] && echo "end $(date +%s.%N)" >> "$4"
        fence "$(solution "$task")" ;;
    *) echo "unknown mode $mode" >&2; exit 3 ;;
esac
