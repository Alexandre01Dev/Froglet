#!/usr/bin/env bash
# Bootstraps CCMEL, the Froglet compiler written in Froglet, and checks its fixed point:
#
#   stage0  the C# compiler (frog)            compiles CCMEL in memory and runs it on the C# VM   = stage1
#   stage1                                     compiles CCMEL                                       -> stage2.fletbc
#   stage2  run by the C# VM, or by FletVm      compiles CCMEL                                       -> stage3.fletbc
#   stage3  run by FletVm (--full only)        compiles CCMEL                                       -> stage4.fletbc
#
# and requires stage2 == stage3 (== stage4), byte for byte, and the C# compiler's bytes. Usage, from anywhere:
#
#   bash Tools/Ccmel/bootstrap.sh [--frog path/to/frog] [--quick | --full] [--vm csharp|native|vm]
#
#   (default)    the fast routine (DECISIONS.md D13, about 15 min): stage2 runs on the C# VM (CcmelStageRunnerTests),
#                which proves the compiler's fixed point without FletVm.
#   --quick      stage2 runs on FletVm built by Froglet's C backend (about 45 min): the fixed point and FletVm.
#   --full       as --quick, then stage3 on FletVm too (about 90 min): required before a merge into main.
#   --vm X       runs stage2 (and stage3) on X: csharp, native (FletVm natively; on Windows the script calls
#                vcvars64.bat itself) or vm (FletVm on frog's VM: an interpreter on an interpreter, slow).
#   --reuse-stage2  keeps build/src and its stage2.fletbc from the last run (to iterate on FletVm only).
#
# Everything is written under Tools/Ccmel/build (ignored by git).
set -euo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
repo="$(cd "$here/../.." && pwd)"
frog="${FROG:-}"
vm_tier="csharp"
quick=1
reuse=0
while [[ $# -gt 0 ]]; do
    case "$1" in
        --frog) frog="$2"; shift 2 ;;
        --vm) vm_tier="$2"; shift 2 ;;
        --quick) quick=1; vm_tier="native"; shift ;;
        --full) quick=0; vm_tier="native"; shift ;;
        --reuse-stage2) reuse=1; shift ;;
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
if [[ "$reuse" -eq 0 ]]; then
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
fi

src_native="$(native_path "$src")"
entry="$src_native/main.flet"
export CCMEL_IN="$entry"
export CCMEL_SURFACE="$src_native/host-surface.txt"
export CCMEL_CWD="$src_native"

seconds() { date +%s; }

if [[ "$reuse" -eq 0 ]]; then
echo "· stage1: frog compiles CCMEL and runs it; it compiles CCMEL -> stage2.fletbc"
start=$(seconds)
(cd "$src" && CCMEL_OUT="$src_native/out/stage2.fletbc" "$frog" run --vm main.flet 2>&1) | grep -Ev 'FLET1471|^ *[|]|^ *-->|^$|^warning' || true
[[ -f "$out/stage2.fletbc" ]] || { echo "bootstrap.sh: stage1 wrote no stage2.fletbc" >&2; exit 1; }
echo "  $(( $(seconds) - start )) s"
else
    [[ -f "$out/stage2.fletbc" ]] || { echo "bootstrap.sh: --reuse-stage2 needs $out/stage2.fletbc" >&2; exit 1; }
    rm -f "$out/stage3.fletbc" "$out/stage4.fletbc"
    echo "· stage1: reusing $out/stage2.fletbc"
fi

# FletVm, the VM written in Froglet, runs a stage: natively by default (frog run --native compiles it with Froglet's
# C backend, once, then caches it), or on frog's VM with --vm vm.
fletvm_dir="$repo/Tools/FletVm"
vcvars=""
if [[ "$vm_tier" == "native" || "$vm_tier" == "vm" || "$vm_tier" == "csharp" ]]; then :; else echo "bootstrap.sh: --vm is csharp, native or vm" >&2; exit 2; fi
if [[ "$vm_tier" == "csharp" && "$quick" -eq 0 ]]; then echo "bootstrap.sh: --full runs on FletVm (--vm native or vm)" >&2; exit 2; fi
if [[ "$vm_tier" == "native" ]] && command -v cmd.exe >/dev/null 2>&1 && [[ -z "${INCLUDE:-}" ]]; then
    vswhere="/c/Program Files (x86)/Microsoft Visual Studio/Installer/vswhere.exe"
    if [[ -x "$vswhere" ]]; then
        # Every installation, newest first: the latest may be a Build Tools without the C++ toolset.
        while IFS= read -r install; do
            if [[ -n "$install" && -f "$install/VC/Auxiliary/Build/vcvars64.bat" ]]; then
                vcvars="$install\VC\Auxiliary\Build\vcvars64.bat"
                break
            fi
        done < <("$vswhere" -products '*' -sort -property installationPath | tr -d '\r')
    fi
fi

run_fletvm() {
    local input="$1" output="$2"
    if [[ "$vm_tier" == "csharp" ]]; then
        # The C# machine runs the stage: CcmelStageRunnerTests reads CCMEL_RUN_FLETBC, CCMEL reads the rest.
        CCMEL_RUN_FLETBC="$src_native/out/$input.fletbc" CCMEL_OUT="$src_native/out/$output.fletbc"             dotnet test "$repo/Tests/Froglet.Tests/Froglet.Tests.csproj" -c Release -nologo             --filter "FullyQualifiedName~CcmelStageRunnerTests" | grep -E "error|failed|Failed|échec|Échoué" || true
        return
    fi
    export FLETVM_FILE="$src_native/out/$input.fletbc"
    export FLETVM_FS="$src_native"
    export FLETVM_ENV="CCMEL_"
    export CCMEL_OUT="$src_native/out/$output.fletbc"
    local flag="--$vm_tier"
    if [[ -n "$vcvars" ]]; then
        local script="$build/fletvm.cmd"
        printf '@echo off\r\ncall "%s" >nul 2>nul\r\n"%s" run %s main.flet\r\n' "$vcvars" "$(native_path "$frog")" "$flag" > "$script"
        (cd "$fletvm_dir" && cmd.exe //c "$(native_path "$script")")
    else
        (cd "$fletvm_dir" && "$frog" run "$flag" main.flet)
    fi
}

same() {
    if cmp -s "$out/$1.fletbc" "$out/$2.fletbc"; then
        echo "  $1.fletbc == $2.fletbc ($(wc -c < "$out/$1.fletbc") bytes)"
    else
        echo "bootstrap.sh: $1.fletbc and $2.fletbc differ: $(cmp "$out/$1.fletbc" "$out/$2.fletbc" | head -1)" >&2
        exit 1
    fi
}

echo "· stage2: the $vm_tier machine runs stage2.fletbc; it compiles CCMEL -> stage3.fletbc"
start=$(seconds)
run_fletvm stage2 stage3 2>&1 | grep -Ev 'FLET1471|^ *[|]|^ *-->|^$|^warning|vswhere|ou externe' || true
[[ -f "$out/stage3.fletbc" ]] || { echo "bootstrap.sh: stage2 wrote no stage3.fletbc" >&2; exit 1; }
echo "  $(( $(seconds) - start )) s"
same stage2 stage3

if [[ "$quick" -eq 0 ]]; then
    echo "· stage3: FletVm ($vm_tier) runs stage3.fletbc; it compiles CCMEL -> stage4.fletbc"
    start=$(seconds)
    run_fletvm stage3 stage4 2>&1 | grep -Ev 'FLET1471|^ *[|]|^ *-->|^$|^warning|vswhere|ou externe' || true
    [[ -f "$out/stage4.fletbc" ]] || { echo "bootstrap.sh: stage3 wrote no stage4.fletbc" >&2; exit 1; }
    echo "  $(( $(seconds) - start )) s"
    same stage3 stage4
fi

echo "· the C# compiler and writer on the same sources (CcmelBootstrapTests)"
if command -v dotnet >/dev/null 2>&1 && [[ "${CCMEL_SKIP_DOTNET:-0}" != "1" ]]; then
    dotnet test "$repo/Tests/Froglet.Tests/Froglet.Tests.csproj" -c Release --filter "FullyQualifiedName~Ccmel" -nologo \
        --logger "console;verbosity=normal" | grep -E "identical|differs|Passed|Failed|Réussi|échec|total" || true
    dotnet test "$repo/Tests/Froglet.Tests/Froglet.Tests.csproj" -c Release --no-build --filter "FullyQualifiedName~Ccmel" -nologo >/dev/null \
        || { echo "bootstrap.sh: CcmelBootstrapTests failed" >&2; exit 1; }
fi
echo "· fixed point reached: CCMEL compiles itself to the same bytes as the C# compiler does."
