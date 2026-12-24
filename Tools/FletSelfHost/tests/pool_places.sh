#!/usr/bin/env bash
# Proves that what the compiler says of a `pool` block, and of a function with contracts, names the author's lines and
# columns, and that `frog check` repairs the author's text there and never writes a lowering's into the file. Both are
# lowered to plain Froglet before the file is parsed (Extensions/FletBundledLowering.flet, LibrarySlotsPass.flet);
# Text/SourceText.flet's `rewritten` keeps where each part comes from.
#
#   Tools/FletSelfHost/tests/pool_places.sh <frog> <work folder>
#
# pool-places/*.expected are the C# frog's codes and places (`frog check`), in this frog's order, but for the options of
# a `pool(...)`: the C# frog puts what is wrong in them at the block's end, this one where they are written. A program
# that stops in a `pool` block is checked when <frog> runs one: its place too is the author's.
# One `FAIL` line per failing check, then `N of M checks passed`; exit 0 when all do.
set -u
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
frog=${1:?usage: pool_places.sh <frog> <work folder>}
work=${2:?usage: pool_places.sh <frog> <work folder>}
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
mkdir -p "$work/home"; work=$(cd "$work" && pwd)
export FROG_REPO_ROOT=$root HOME=$work/home
passed=0; total=0
check() { # check <name> <got file> <expected file>
    total=$((total + 1))
    if diff "$2" "$3" > "$work/$1.diff" 2>&1; then passed=$((passed + 1)); echo "ok   $1"
    else echo "FAIL $1: $(head -6 "$work/$1.diff" | tr '\n' ' ')"; fi
}
places() { # places <frog check's output>: a line `CODE line:column` for each error
    paste -d' ' <(grep -o '^error FLET[0-9]*' "$1" | cut -c7-) <(grep -o '^ *--> [a-z]*.flet:[0-9]*:[0-9]*' "$1" | sed 's/.*flet://')
}
rm -rf "$work/p"; cp -R "$here/pool-places" "$work/p"; cd "$work/p" || exit 1
for name in errors nested refused; do
    timeout 300 "$frog" check --no-fix $name.flet > "$work/$name.out" 2>&1
    places "$work/$name.out" > "$work/$name.got"
    check "places-$name" "$work/$name.got" $name.expected
done
(cd contracts && timeout 300 "$frog" check --no-fix main.flet > "$work/contracts.out" 2>&1)
places "$work/contracts.out" > "$work/contracts.got"
check places-contracts "$work/contracts.got" contracts/expected

# What does not follow the pattern of a construct, or parse in its block: the first error, as C#'s parser has it.
: > "$work/broken.got"; : > "$work/broken.want"
while IFS='|' read -r want source; do
    printf '%b' "$source" > broken.flet
    timeout 300 "$frog" check --no-fix broken.flet > "$work/broken.out" 2>&1
    echo "$(places "$work/broken.out" | head -1)|$source" >> "$work/broken.got"
    echo "$want|$source" >> "$work/broken.want"
done <<'CASES'
FLET1103 2:30|var xs = [1, 2];\npool for (x in xs) { print(x }\n
FLET1103 3:1|var xs = [1, 2];\npool for (x in xs) { print(x);\n
FLET1718 2:10|var xs = [1, 2];\npool for x in xs { print(x); }\n
FLET1104 2:20|var xs = [1, 2];\npool for (x in xs) print(x);\n
FLET1102 1:25|pool together { var y = ; }\n
FLET1101 1:29|pool together { print(1); } print(2)\n
FLET1752 2:11|var xs = [1, 2];\npool for (x xs) { pool for (y in xs) { print(y); } }\n
FLET1103 2:39|var xs = [1, 2];\nvar ys = pool for (x in xs) { print(x };\nprint(ys);\n
|var xs = [1, 2];\npool for (x in xs)\n{ print(x); }\n
CASES
check places-broken "$work/broken.got" "$work/broken.want"

# The certain repairs, and nothing else, in the author's lines.
sed 's/xs\.size()/xs.length/' errors.flet > "$work/errors.want"
timeout 300 "$frog" check errors.flet > "$work/errors.fixed" 2>&1
check repair-pool errors.flet "$work/errors.want"
sed 's/xs\.size()/xs.length/g' contracts/main.flet > "$work/contracts.want"
(cd contracts && timeout 300 "$frog" check main.flet > "$work/contracts.fixed" 2>&1)
check repair-contracts contracts/main.flet "$work/contracts.want"

# A `pool` inside a `pool` runs; a program that stops in one, or after one on its line, says where.
cat > runs.flet <<'FLET'
fun half(x: Int): Int { return 10 / x }
async fun main() {
    const rows = [[1, 2], [5]]
    pool for (row in rows) { pool for (x in row) { half(x) } }
    const halves = await pool for (x in [1, 2, 5]) { half(x) }
    print(halves)
    pool for (x in [0]) { print(half(x)) }
}
main()
FLET
timeout 300 "$frog" run runs.flet > "$work/runs.out" 2>&1
echo "exit $?" >> "$work/runs.out"
{ grep '^\[' "$work/runs.out"; grep -o '^error FLET[0-9]*' "$work/runs.out"; grep -o 'runs.flet:[0-9]*:[0-9]*' "$work/runs.out"; grep '^exit' "$work/runs.out"; } > "$work/runs.got"
printf '[10, 5, 2]\nerror FLET2032\nruns.flet:1:32\nexit 2\n' > "$work/runs.want"
check runs "$work/runs.got" "$work/runs.want"

echo "$passed of $total checks passed"
[ "$passed" -eq "$total" ]
