#!/usr/bin/env bash
# Bootstraps CCMEL, the Froglet compiler written in Froglet, and checks its fixed point:
#
#   stage0  the C# compiler (frog)            compiles CCMEL in memory and runs it on the C# VM   = stage1
#   stage1                                     compiles CCMEL                                       -> stage2.fletbc
#   stage2  run by FletVm (the VM in Froglet)  compiles CCMEL                                       -> stage3.fletbc
#   stage3  run by FletVm                      compiles CCMEL                                       -> stage4.fletbc
#
# and requires stage2 == stage3 == stage4, byte for byte. Usage, from anywhere (Git Bash or Linux):
#
#   bash Tools/Ccmel/bootstrap.sh [--frog path/to/frog] [--vm vm|native] [--quick]
#
#   --vm native  runs FletVm built by Froglet's C backend (needs a C compiler; on Windows, run from a shell where
#                vcvars64.bat was called, or let the script call it); vm (the default) runs FletVm on frog's VM.
#   --quick      stops after stage3 (stage2 == stage3 is the fixed point; stage4 only confirms it).
#
# Everything is written under Tools/Ccmel/build (ignored by git).
set -euo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
repo="$(cd "$here/../.." && pwd)"
frog="${FROG:-}"
vm_tier="vm"
quick=0
while [[ $# -gt 0 ]]; do
    case "$1" in
        --frog) frog="$2"; shift 2 ;;
        --vm) vm_tier="$2"; shift 2 ;;
        --quick) quick=1; shift ;;
        *) echo "bootstrap.sh: unknown argument $1" >&2; exit 2 ;;
    esac
done

# A path as the programs see it: C:/x/y on Windows (Git Bash), /x/y elsewhere.
native_path() {
    if command -v cygpath >/dev/null 2>&1; then cygpath -m "$1"; else echo "$1"; fi
}

if [[ -z "$frog" ]]; then
    for candidate in "$repo/Tools/FrogCli/bin/Release/net10.0/frog.exe" "$repo/Tools/FrogCli/bin/Release/net10.0/frog"; do
        if [[ -x "$candidate" ]]; then frog="$candidate"; break; fi
    done
fi
if [[ -z "$frog" ]]; then
    echo "· building frog (dotnet build Tools/FrogCli -c Release)"
    dotnet build "$repo/Tools/FrogCli/FrogCli.csproj" -c Release -v q -nologo >/dev/null
    frog="$repo/Tools/FrogCli/bin/Release/net10.0/frog.exe"
    [[ -x "$frog" ]] || frog="$repo/Tools/FrogCli/bin/Release/net10.0/frog"
fi

build="$here/build"
src="$build/src"
out="$src/out"
echo "· assembling CCMEL in $src (Tools/FletSelfHost + Tools/Ccmel/src)"
rm -rf "$src"
mkdir -p "$src"
(cd "$repo/Tools/FletSelfHost" && find . -name '*.flet' -print0 | while IFS= read -r -d '' file; do
    mkdir -p "$src/$(dirname "$file")"
    cp "$file" "$src/$file"
done)
rm -f "$src/main.flet"
cp -r "$here/src/." "$src/"
cp "$here/host-surface.txt" "$src/host-surface.txt"
mkdir -p "$out"

src_native="$(native_path "$src")"
entry="$src_native/main.flet"
export CCMEL_IN="$entry"
export CCMEL_SURFACE="$src_native/host-surface.txt"
export CCMEL_CWD="$src_native"

seconds() { date +%s; }

echo "· stage1: frog compiles CCMEL and runs it; it compiles CCMEL -> stage2.fletbc"
start=$(seconds)
(cd "$src" && CCMEL_OUT="$src_native/out/stage2.fletbc" "$frog" run --vm main.flet)
echo "  $(( $(seconds) - start )) s"
