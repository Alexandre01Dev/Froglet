#!/bin/sh
# Copies the engine's Froglet contracts into EngineContracts/ (see EngineContracts/README.md), or checks them.
# Usage: scripts/sync-engine-contracts.sh <FrogEngine-Csharp checkout> [--check]
set -eu
[ "$#" -ge 1 ] || { echo "Usage: $0 <FrogEngine-Csharp checkout> [--check]" >&2; exit 2; }
engine=$1; check=${2:-}
root=$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd -P)
status=0
while read -r source target; do
  [ -f "$engine/$source" ] || { echo "missing in the engine checkout: $source" >&2; exit 1; }
  if [ "$check" = "--check" ]; then
    cmp -s "$engine/$source" "$root/EngineContracts/$target" || { echo "out of date: EngineContracts/$target ($source)"; status=1; }
  else
    cp "$engine/$source" "$root/EngineContracts/$target"
  fi
done <<'LIST'
Core/Scripting/FrogletBindings/Interfaces/core.fleti core.fleti
Studio/FrogStudio.Kernel/Scripting/Interfaces/studio.fleti studio.fleti
Core/Scripting/FrogletBindings/CoreFletModule.cs CoreFletModule.cs.txt
Core/Scripting/FrogletBindings/CoreFletEventNames.cs CoreFletEventNames.cs.txt
LIST
exit $status
