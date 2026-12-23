# Sourced by the Cli*.sh tests: runs commands of a frog in a work folder and compares what each one says and its exit code
# with tests/cli/<area>.txt, the transcript the C# frog gave for the same commands.
#
#   Cli<Area>.sh <frog> <work folder>            compares: one line per command (`ok` or `FAIL`, with the difference), then
#                                                `N of M commands answer as the C# frog does`; exit 0 when all do
#   Cli<Area>.sh <C# frog> <work folder> --write writes the transcript again, with the C# frog
#
# <work folder>: a new or empty folder; HOME, USERPROFILE and FROG_HOME point inside it. In a transcript @work stands for it.
set -u
area=$1; frog=${2:?a frog}; work=${3:?a work folder}; mode=${4:-}
tests=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
root=$(cd "$tests/../../.." && pwd)
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
mkdir -p "$work"; work=$(cd "$work" && pwd -P)
if [ -n "$(ls -A "$work" 2>/dev/null)" ]; then echo "$area: $work is not empty" >&2; exit 2; fi
mkdir -p "$work/home" "$work/p"
export FROG_REPO_ROOT=$root HOME=$work/home USERPROFILE=$work/home FROG_HOME=$work/home/.frog NO_COLOR=1
unset FROG_AI_HOME FROG_REGISTRY FROG_FORMAT FROG_TRACE_DIR XDG_STATE_HOME
expected=$tests/cli/$area.txt
said=$work/said.txt
: > "$said"
cd "$work/p" || exit 2

note() { printf '%s\n' "$1" | sed -e "s#$work#@work#g" >> "$said"; }
f() { # f <arguments...>: runs frog, standard input from $input when it is set
    note "\$ frog $*"
    local code tries=0
    # The C# frog gives each rule of its review of AI skills one second, too short on a loaded machine: again, from the same files.
    if [ "$mode" = "--write" ]; then rm -rf "$work/before"; cp -R "$work/p" "$work/before"; fi
    while :; do
        if [ -n "${input:-}" ]; then printf '%s' "$input" | "$frog" "$@" > "$work/out" 2>&1; else "$frog" "$@" < /dev/null > "$work/out" 2>&1; fi
        code=$?
        if [ "$mode" != "--write" ] || ! grep -q RegexMatchTimeoutException "$work/out"; then break; fi
        tries=$((tries + 1)); if [ $tries -gt 60 ]; then echo "$area: the C# frog's review times out" >&2; exit 3; fi
        cp -R "$work/before/." "$work/p/"; sleep 3
    done
    sed -e "s#$work#@work#g" "$work/out" >> "$said"
    note "= exit $code"
}
shows() { # shows <file>...: each file's text, in the transcript
    local each
    for each in "$@"; do note "\$ cat $each"; if [ -f "$each" ]; then sed -e "s#$work#@work#g" "$each" >> "$said"; else note "(none)"; fi; note "= end"; done
}
tree() { # tree <folder>: the files under it
    note "\$ find $1"; (cd "$1" && find . -type f | LC_ALL=C sort) >> "$said"; note "= end"
}
finish() {
    if [ "$mode" = "--write" ]; then cp "$said" "$expected"; echo "$expected written: $(grep -c '^\$ ' "$expected") commands"; exit 0; fi
    awk -v expected="$expected" -v said="$said" '
        function load(file, keys, texts,   line, n) {
            n = 0
            while ((getline line < file) > 0) {
                if (line ~ /^\$ /) { n++; keys[n] = line; texts[n] = "" } else texts[n] = texts[n] line "\n"
            }
            return n
        }
        BEGIN {
            all = load(expected, wantedKey, wanted); had = load(said, givenKey, given); same = 0
            for (i = 1; i <= all; i++) {
                if (givenKey[i] == wantedKey[i] && given[i] == wanted[i]) { same++; print "ok   " substr(wantedKey[i], 3); continue }
                print "FAIL " substr(wantedKey[i], 3)
                a = split(wanted[i], w, "\n"); b = split(given[i], g, "\n"); shown = 0
                for (k = 1; k <= (a > b ? a : b) && shown < 6; k++) if (w[k] != g[k]) { print "     C#:  " w[k]; print "     new: " g[k]; shown++ }
            }
            printf "%d of %d commands answer as the C# frog does\n", same, all
            exit !(same == all && had == all)
        }'
}
