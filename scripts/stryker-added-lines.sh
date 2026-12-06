#!/usr/bin/env bash
# Prints Stryker "mutate" entries (JSON strings) for the lines a branch added to the files of one project.
# usage: stryker-added-lines.sh <base> <project-dir> <file>...   (files relative to the repository root)
set -euo pipefail
base=$1; project=$2; shift 2

# For each "start end" line range on stdin, the span Stryker reads: the offset of the first character of line start
# and the end of line end (its line break, so a node that ends the line is inside), counted as Roslyn counts them (UTF-16 code units of the decoded text, the
# byte order mark left out, a CR kept). Not awk: mawk, the VM's, counts bytes, so every non-ASCII character before a
# changed line (→, …, é) moved the spans onto lines nobody changed.
spans() {
  python3 -c '
import sys
text = open(sys.argv[1], encoding="utf-8-sig", newline="").read()
starts = [0]
for line in text.split("\n"):
    starts.append(starts[-1] + len(line.encode("utf-16-le")) // 2 + 1)
for pair in sys.stdin.read().split("\n"):
    if pair.strip():
        start, end = map(int, pair.split())
        print(f"{starts[start - 1]}..{starts[end] - 1}")
' "$1"
}
first=1
for file in "$@"; do
  rel=${file#"$project"/}
  if ! git cat-file -e "$base:$file" 2>/dev/null; then
    entry="\"$rel\""
  else
    # Added line ranges, as "start end" pairs, from the zero-context diff.
    ranges=$(git diff -U0 "$base" -- "$file" | awk '/^@@/ {
        split($3, a, ","); start = substr(a[1], 2) + 0; count = (a[2] == "" ? 1 : a[2] + 0);
        if (count > 0) print start, start + count - 1 }')
    [ -z "$ranges" ] && continue
    entry=""
    while read -r span; do
      entry+="${entry:+, }\"$rel{$span}\""
    done < <(spans "$file" <<< "$ranges")
  fi
  if [ $first -eq 1 ]; then first=0; else printf ',\n'; fi
  printf '    %s' "$entry"
done
printf '\n'
