#!/usr/bin/env bash
# Runs the starting projects of Tools/FrogletEvals/starters and compares what they print with their expected.txt.
#
#   check_starters.sh [--frog "<command>"] [<area>/<name>...]
#
# For each starter (all of them by default) it copies the project to a temporary folder, runs there the command of
# the README.md line starting with "Run: " (in bash, where `frog` stands for the frog command), compares the
# standard output with expected.txt, prints "ok <area>/<name>" or "FAIL <area>/<name>: <first differing line>", and
# exits with the number of failures. --frog defaults to "frog"; for example --frog "dotnet /path/to/frog.dll".
# Each command is stopped after STARTER_TIMEOUT seconds (300 by default) when `timeout` exists.
set -u

frog_command="frog"
names=()
while [ $# -gt 0 ]; do
    case "$1" in
        --frog)
            [ $# -ge 2 ] || { echo "check_starters.sh: --frog needs a command" >&2; exit 64; }
            frog_command="$2"
            shift 2
            ;;
        -h|--help)
            sed -n '2,10p' "$0" | sed 's/^# \{0,1\}//'
            exit 0
            ;;
        *)
            names+=("${1%/}")
            shift
            ;;
    esac
done

root="$(cd "$(dirname "$0")/../starters" && pwd)"
if [ ${#names[@]} -eq 0 ]; then
    for dir in "$root"/*/*/; do
        [ -d "$dir" ] || continue
        dir="${dir%/}"
        names+=("${dir#"$root"/}")
    done
fi

# Prints the first line where the two files differ, and returns 1; returns 0 when they are the same.
first_difference() {
    awk -v E="$1" -v A="$2" 'BEGIN {
        for (i = 1; ; i++) {
            re = (getline el < E); ra = (getline al < A)
            sub(/\r$/, "", el); sub(/\r$/, "", al)
            if (re <= 0 && ra <= 0) exit 0
            if (re <= 0) { printf "line %d: expected end of output, got \"%s\"\n", i, al; exit 1 }
            if (ra <= 0) { printf "line %d: expected \"%s\", got end of output\n", i, el; exit 1 }
            if (el != al) { printf "line %d: expected \"%s\", got \"%s\"\n", i, el, al; exit 1 }
        }
    }'
}

if command -v timeout >/dev/null 2>&1; then
    limit=(timeout "${STARTER_TIMEOUT:-300}")
else
    limit=()
fi

failures=0
for name in "${names[@]}"; do
    dir="$root/$name"
    if [ ! -f "$dir/README.md" ] || [ ! -f "$dir/expected.txt" ]; then
        echo "FAIL $name: no README.md or expected.txt in $dir"
        failures=$((failures + 1))
        continue
    fi
    run_line="$(grep -m1 '^Run: ' "$dir/README.md" | tr -d '\r')"
    command_text="${run_line#Run: }"
    if [ -z "$run_line" ] || [ -z "$command_text" ]; then
        echo "FAIL $name: README.md has no line starting with \"Run: \""
        failures=$((failures + 1))
        continue
    fi
    work="$(mktemp -d "${TMPDIR:-/tmp}/starter.XXXXXX")"
    cp -R "$dir/." "$work/"
    (
        cd "$work" &&
        STARTER_FROG="$frog_command" "${limit[@]}" bash -c \
            'frog() { $STARTER_FROG "$@"; }; '"$command_text" >"$work/.actual.txt" 2>"$work/.stderr.txt"
    )
    status=$?
    if difference="$(first_difference "$dir/expected.txt" "$work/.actual.txt")"; then
        echo "ok $name"
    else
        if [ "$status" -ne 0 ]; then
            difference="$difference (exit $status)"
        fi
        echo "FAIL $name: $difference"
        failures=$((failures + 1))
    fi
    rm -rf "$work"
done
exit "$failures"
