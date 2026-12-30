#!/usr/bin/env bash
# Report open obligations. Only --write regenerates the source inventory.
set -euo pipefail
cd "$(dirname "$0")/.."
file=Docs/design/csharp-ledger.tsv
if [[ "${1:-}" = --write ]]; then
    python3 -I scripts/csharp_ledger.py
fi
awk -F '\t' 'NR>1 {split($2,p,"/"); k=p[1]; if(k=="Tools"||k=="Tests"||k=="Editors"||k=="Web")k=k"/"p[2]; n[k]++; if($5=="open")o[k]++} END{for(k in n)print k, o[k]+0, "open of",n[k]}' "$file" | sort
if [[ "${1:-}" != --summary ]]; then awk -F '\t' '$5=="open"' "$file"; fi
