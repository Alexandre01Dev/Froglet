#!/usr/bin/env bash
# FROG=<frog> bash Tools/FletSelfHost/tests/ordinal.sh [work folder]
set -euo pipefail
frog=${FROG:?set FROG to a frog}
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
work=${1:-$(mktemp -d)}
mkdir -p "$work/Host"
cp "$here"/../Host/{Ordinal,Chars,UnicodeTables}.flet "$work/Host/"
cp "$here/ordinal.flet" "$work/main.flet"

# sqlite3_raw.* exports the handles through their generated classes, after the externs.
raw="$root/Examples/Froglet/interop/sqlite/sqlite3_raw.flet"
awk '/^    (const|fun) / { sub(/[:(].*/, "", $2); print $2 }
     /^    handle / { handles[++n] = $2 }
     END { for (i = 1; i <= n; i++) print handles[i] }' "$raw" > "$work/names"
test -s "$work/names"
awk 'BEGIN { print "export fun names(): List<String> { return [" }
     { print "\"" $0 "\"," }
     END { print "]; }" }' "$work/names" > "$work/Sqlite.flet"
LC_ALL=C sort "$work/names" > "$work/expected"
"$frog" build --native --dev -o "$work/ordinal" "$work/main.flet"
"$work/ordinal" > "$work/actual"
diff -u "$work/expected" "$work/actual"
echo "Ordinal sort passed, including $(wc -l < "$work/names" | tr -d ' ') SQLite exports."
