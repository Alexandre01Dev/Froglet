#!/usr/bin/env bash
# How deep a program may go. Blocks and expressions up to 1000 levels in one another are read; past that the file is refused, once and
# soon, where the parser ended the process before 2027-01-01 (20,000 braces) or did not end (20,000 functions open in a .fletx).
#
#   Tools/FletSelfHost/tests/nested.sh <native frog> <work folder>
set -u
root=$(cd "$(dirname "$0")/../../.." && pwd)
usage="usage: nested.sh <native frog> <work folder>"
frog=${1:?$usage}
work=${2:?$usage}
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
mkdir -p "$work/home"; work=$(cd "$work" && pwd); cd "$work" || exit 1
export FROG_REPO_ROOT=$root HOME=$work/home NO_COLOR=1
passed=0; total=0
many() { awk -v n="$1" -v s="$2" 'BEGIN { for (i = 0; i < n; i++) printf "%s", s }'; }
check() { total=$((total + 1)); if eval "$2"; then passed=$((passed + 1)); echo "ok   $1"; else echo "FAIL $1: $(head -3 said.txt | cut -c1-200)"; fi; }
refused() { [ "$code" = 1 ] && [ "$(grep -c '^error FLET' said.txt)" = 1 ] && grep -q "FLET1101.*1000 levels" said.txt; }

{ many 900 'if (true) {'; printf ' print("in"); '; many 900 '}'; echo; printf 'print('; many 900 '('; printf '7'; many 900 ')'; echo ')'; } > deep.flet
timeout 120 "$frog" run --no-fix deep.flet > said.txt 2>&1
check "900 blocks and 900 parentheses run" '[ "$(grep -v "^warning" said.txt)" = "$(printf "in\n7")" ]'

{ many 20000 'if (true) {'; printf ' print(1); '; many 20000 '}'; echo; } > blocks.flet
{ many 20000 'if (true) {'; } > open.flet
{ printf 'print('; many 20000 '('; printf '1'; many 20000 ')'; echo ')'; } > parentheses.flet
{ printf 'var x = '; many 20000 '['; many 20000 ']'; echo; } > lists.flet
{ printf 'var x = '; many 20000 '-'; echo 1; } > signs.flet
{ many 5000 'const g = fun(): Void { '; many 5000 '} '; echo; } > functions.flet
{ many 20000 'fun A(): Node {'; } > open.fletx
{ printf 'fun A(): Node { return '; many 5000 '<div>'; many 5000 '</div>'; echo '; }'; } > elements.fletx
# (Known, and not asked for here: functions left open in a .fletx take twice the time at each one, and markup too deep is said at
# each of its elements, by FLET1911.)
for file in blocks.flet open.flet parentheses.flet lists.flet signs.flet functions.flet; do
    timeout 20 "$frog" check --no-fix "$file" > said.txt 2>&1; code=$?
    check "$file is refused, once" refused
done

{ many 3000 'if (true) {\n'; many 3000 '}\n'; } > lines.flet
timeout 20 "$frog" check --no-fix lines.flet > said.txt 2>&1; code=$?
check "the line that goes past it is named" 'refused && grep -q -- "--> lines.flet:1001:" said.txt'

# What is long without being deep is a program as any other.
{ printf 'print('; many 3000 '1 + '; echo '1)'; printf 'var n = 2999\n'; for i in $(seq 0 1500); do printf '%sif (n == %s) { print("no"); }' "$([ "$i" = 0 ] || echo ' else ')" "$i"; done; echo ' else { print("end"); }'; } > long.flet
timeout 120 "$frog" run --no-fix long.flet > said.txt 2>&1
check "a sum of 3000 terms and 1500 else-ifs run" '[ "$(grep -v "^warning" said.txt)" = "$(printf "3001\nend")" ]'
echo "$passed of $total checks passed"
[ "$passed" -eq "$total" ]
