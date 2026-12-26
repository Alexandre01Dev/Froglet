#!/usr/bin/env bash
# bash Tools/FletSelfHost/tests/kernel_graph.sh <native frog> <work folder>
set -euo pipefail
root=$(cd "$(dirname "$0")/../../.." && pwd)
frog=${1:?native frog}
mkdir -p "${2:?work folder}"
work=$(mktemp -d "$2/graph.XXXXXX")
bash "$root/Tools/FrogCliSelfHost/assemble.sh" "$work/src"
cmp "$root/Examples/modular/kernels/froglet.kernel/builder.flet" "$work/src/Kernel/Builder.flet"
cp "$root/Tools/FletSelfHost/tests/kernel_graph/main.flet" "$work/src/graph.flet"
mkdir -p "$work/home"
export HOME="$work/home" USERPROFILE="$work/home" FROG_REPO_ROOT="$root"
"$frog" run --dev --entry main "$work/src/graph.flet"
