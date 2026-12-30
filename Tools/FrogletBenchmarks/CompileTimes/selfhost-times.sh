#!/usr/bin/env bash
# The original job and its managed project graph must run together.
set -eu
cd "${FROG_MANAGED_ROOT:?Run bash scripts/recover-managed.sh NEW_DIRECTORY full and set FROG_MANAGED_ROOT to that directory}"
test -f Froglet.sln
exec bash Tools/FrogletBenchmarks/CompileTimes/selfhost-times.sh "$@"
