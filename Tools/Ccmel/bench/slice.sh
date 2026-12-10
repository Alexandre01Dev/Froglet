#!/usr/bin/env bash
# One short slice of the suite, under 3 minutes (vibekeep rule 5): the kernels given, 3 runs of 1 warm-up + 1 sample,
# every column measured once per run in the same order (A/B/C/A/B/C), native C built by clang -std=c11 -O2 under the
# MSVC environment. The report goes to $out/suite-<first kernel>.md; a slice already reported is skipped.
#
#   bash Tools/Ccmel/bench/slice.sh integer,control,calls
set -uo pipefail
here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
repo="$(cd "$here/../../.." && pwd)"
out="${CCMEL_BENCH_OUT:-/h/ccmel-bench}"
kernels="$1"
report="$out/suite-${kernels%%,*}.md"
[[ -f "$report" ]] && { echo "· $kernels: reported before"; exit 0; }
mkdir -p "$out/tmp"
vswhere="/c/Program Files (x86)/Microsoft Visual Studio/Installer/vswhere.exe"
vcvars=""
while IFS= read -r install; do
    if [[ -n "$install" && -f "$install/VC/Auxiliary/Build/vcvars64.bat" ]]; then
        vcvars="$install\VC\Auxiliary\Build\vcvars64.bat"; break
    fi
done < <("$vswhere" -products '*' -sort -property installationPath | tr -d '\r')
binary="$(cygpath -w "$repo/Tools/FrogletBenchmarks/bin/Release/net10.0/FrogletBenchmarks.exe")"
script="$out/slice.cmd"
printf '@echo off\r\ncall "%s" >nul 2>nul\r\nset Platform=\r\nset TMP=%s\r\nset TEMP=%s\r\n"%s" --kernel %s --runs 3 --warmups 1 --repeats 1 --report "%s"\r\n' \
    "$vcvars" "$(cygpath -w "$out/tmp")" "$(cygpath -w "$out/tmp")" "$binary" "$kernels" "$(cygpath -m "$report")" > "$script"
cmd.exe //c "$(cygpath -w "$script")" > "$out/slice-${kernels%%,*}.log" 2>&1
code=$?
grep -E "^[a-z-]+: [0-9]+ iterations|^  (C#|Froglet VM|Froglet IL|Froglet native C) " "$out/slice-${kernels%%,*}.log" | cut -c1-100
echo "exit=$code"
