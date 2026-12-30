#!/usr/bin/env bash
# Run with a native frog and a scratch folder. To check the same execution trace
# against an older checkout, pass its Tools/FletVm folder as the third argument.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
frog=${1:?usage: LazyPrograms.sh <frog> <scratch> [baseline FletVm folder]}
work=${2:?missing scratch folder}
vm=${3:-"$here/.."}
mkdir -p "$work/Host" "$work/StandardLibrary"
cp -R "$vm/Bytecode" "$vm/Runtime" "$work/"
cp "$vm/Host/"{Floats,Text}.flet "$work/Host/"
cp "$vm/StandardLibrary/StandardFletModule.flet" "$work/StandardLibrary/"
if [[ -f $vm/StandardLibrary/JsonCalls.flet ]]; then cp "$vm/StandardLibrary/JsonCalls.flet" "$work/StandardLibrary/"; fi
cp "$here/LazyPrograms.flet" "$work/main.flet"
mode=lazy
if [[ $# -ge 3 ]]; then mode=eager; fi
"$frog" run --dev --no-cache "$work/main.flet" -- "$mode"
