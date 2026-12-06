#!/usr/bin/env bash
# Prints Stryker "mutate" entries (JSON strings) for the lines a branch added to the files of one project.
# usage: stryker-added-lines.sh <base> <project-dir> <file>...   (files relative to the repository root)
set -euo pipefail
base=$1; project=$2; shift 2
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
    while read -r s e; do
      # Character offsets of the first character of line s and the last character of line e.
      span=$(awk -v s="$s" -v e="$e" 'BEGIN { pos = 0 }
        { len = length($0) + 1; if (NR == s) from = pos; if (NR == e) to = pos + len - 1; pos += len }
        END { print from ".." to }' "$file")
      entry+="${entry:+, }\"$rel{$span}\""
    done <<< "$ranges"
  fi
  if [ $first -eq 1 ]; then first=0; else printf ',\n'; fi
  printf '    %s' "$entry"
done
printf '\n'
