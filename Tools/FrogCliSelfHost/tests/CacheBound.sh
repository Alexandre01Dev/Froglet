#!/usr/bin/env bash
# CacheBound.sh <native frog> <work folder>: what frog keeps from a build to the next is bounded. `frog cache` says what there is; past
# the bound, what was used the longest ago goes, and what was used in the last ten minutes stays; a program started again counts as
# used; two frogs that let go at once, and one that builds meanwhile, all end well; a build lets go of what is over by itself, without
# waiting; `frog cache clear` empties it, and the next build works. In a home of its own. Prints one line a check.
set -u
[ $# -eq 2 ] || { echo "usage: CacheBound.sh <native frog> <work folder>" >&2; exit 2; }
given=$(cd "$(dirname "$1")" && pwd)/$(basename "$1")
mkdir -p "$2" && work=$(cd "$2" && pwd)
[ -z "$(ls -A "$work")" ] || { echo "CacheBound.sh: $work is not empty" >&2; exit 2; }
export FROG_REPO_ROOT=$(cd "$(dirname "$0")/../../.." && pwd) HOME=$work/home
unset FROG_CACHE_LIMIT FROG_NO_CACHE
mkdir -p "$work/bin" "$HOME" && cp "$given" "$work/bin/frog" && cd "$work" || exit 1
frog=$work/bin/frog cache=$HOME/.frog/cache/selfhost-rt

all=0 bad=0
check() { all=$((all + 1)); if eval "$2"; then echo "ok    $1"; else bad=$((bad + 1)); echo "FAIL  $1"; "$frog" cache; ls -l "$cache/builds"; fi; }
slot() { ls -d "$cache"/builds/v2-"$1"-* 2> /dev/null | grep -v '\.gone$' | head -1; }
# Nothing of a program was used since that day.
age() { find "$(slot "$1")" "$cache"/work_*"$1"* -exec touch -t "$2" {} + 2> /dev/null; }

for n in one two three; do
    printf 'print("%s");\n' "$n" > "$n.flet"
    "$frog" build --native -o "$n" "$n.flet" > "$n.log" 2>&1 || cat "$n.log"
done
"$frog" cache > said.txt
check "frog cache says what is kept, and the bound" 'grep -q "programs kept *3, " said.txt && grep -q "at most" said.txt'
FROG_CACHE_LIMIT=0M "$frog" cache trim > said.txt
check "what was used in the last ten minutes stays, whatever the bound" '[ -n "$(slot one)" ] && [ -n "$(slot two)" ] && [ -n "$(slot three)" ]'
age one 202612010000; age two 202612020000; age three 202612030000
"$frog" build --native -o one one.flet > one.log 2>&1
FROG_CACHE_LIMIT=0M "$frog" cache trim > said.txt
check "past the bound, what was not used for the longest goes, and a program started again was used" '[ -n "$(slot one)" ] && [ -z "$(slot two)" ] && [ -z "$(slot three)" ]'
check "and what it gave back is said" 'grep -q "given back" said.txt'

for n in 1 2 3 4 5 6; do printf 'print("%s");\n' "$n" > "p$n.flet"; "$frog" build --native -o "p$n" "p$n.flet" > /dev/null 2>&1; age "p$n" 202612010000; done
FROG_CACHE_LIMIT=0M "$frog" cache trim > first.txt 2>&1 & a=$!
FROG_CACHE_LIMIT=0M "$frog" cache trim > second.txt 2>&1 & b=$!
printf 'print("meanwhile");\n' > new.flet; "$frog" build --native -o new new.flet > new.log 2>&1; built=$?
wait $a; first=$?; wait $b; second=$?
check "two at once, and a build meanwhile" '[ "$first$second$built" = 000 ] && [ "$(./new)" = meanwhile ] && [ -z "$(slot p1)" ] && [ -z "$(slot p6)" ] && [ -z "$(ls -d "$cache"/builds/*.gone "$cache"/*.gone 2> /dev/null)" ]'

"$frog" build --native -o two two.flet > /dev/null 2>&1; age two 202612010000; touch -t 202612010000 "$cache/tended"
FROG_CACHE_LIMIT=0M "$frog" build --native -o three three.flet > /dev/null 2>&1
for _ in $(seq 1 50); do [ -n "$(slot two)" ] || break; sleep 0.2; done
check "after a build, what is over goes by itself" '[ -z "$(slot two)" ] && [ -n "$(slot three)" ]'

"$frog" cache clear > said.txt
check "frog cache clear empties it" '[ -z "$(ls "$cache/builds")" ] && [ -z "$(ls -d "$cache"/work_* 2> /dev/null)" ]'
"$frog" run one.flet > out.txt 2>&1
check "and the next build makes it again" '[ "$(cat out.txt)" = one ]'

echo "$((all - bad)) of $all"
[ "$bad" -eq 0 ]
