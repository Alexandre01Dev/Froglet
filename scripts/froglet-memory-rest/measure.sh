#!/bin/sh
# measure.ps1 for Linux and macOS: a Froglet --lib at rest with malloc and with mimalloc, medians in KiB
# (resident / private). From the repository root: sh scripts/froglet-memory-rest/measure.sh [cc] [runs]
set -e
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../.." && pwd)
cc=${1:-gcc}
runs=${2:-5}
out=${FROGLET_MEASURE_OUT:-${TMPDIR:-/tmp}/froglet-memory-rest}
mkdir -p "$out"
dotnet build "$root/Tools/FrogCli/FrogCli.csproj" -c Release -o "$out/frog" > "$out/build.log" 2>&1
median() { tr ' ' '\n' | sed '/^$/d' | sort -n | awk '{ v[NR] = $1 } END { print v[int(NR / 2) + 1] }'; }
printf '%-6s %-9s %-18s %-18s %-18s\n' library malloc called rest trimmed
for lib in small page; do
    if [ $lib = small ]; then call=small_hello; work=1; else call=page_load; work=200000; fi
    for malloc in system mimalloc; do
        dir="$out/$lib-$malloc"
        rm -rf "$dir"
        "$out/frog/frog" build --lib "$here/$lib.flet" --static --cc "$cc" --malloc $malloc -o "$dir" > /dev/null 2>&1
        $cc -O2 -std=c11 -I"$dir" "-D$(echo $lib | tr a-z A-Z)_STATIC" "-DLIBHEADER=<$lib.h>" -DRT=${lib}_runtime -DCREATE=${lib}_runtime_create \
            -DDESTROY=${lib}_runtime_destroy -DCALL=$call -DWORK=$work -DTRIM=${lib}_memory_trim \
            "$here/host.c" "$dir/lib$lib.a" -o "$dir/host" -lm -lpthread
        i=0; : > "$dir/runs.txt"
        while [ $i -lt "$runs" ]; do "$dir/host" >> "$dir/runs.txt"; i=$((i + 1)); done
        cells=""
        for step in called rest trimmed; do
            r=$(grep -o "$step=[0-9]*/[0-9]*" "$dir/runs.txt" | sed 's|.*=||; s|/.*||' | median)
            p=$(grep -o "$step=[0-9]*/[0-9]*" "$dir/runs.txt" | sed 's|.*/||' | median)
            cells="$cells $(printf '%-18s' "$r / $p")"
        done
        printf '%-6s %-9s%s\n' $lib $malloc "$cells"
    done
done
