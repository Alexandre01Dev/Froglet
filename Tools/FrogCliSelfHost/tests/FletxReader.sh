#!/usr/bin/env bash
# bash Tools/FrogCliSelfHost/tests/FletxReader.sh /absolute/path/to/frog [scratch directory]
set -euo pipefail
frog=${1:?pass the self-hosted frog}
root=$(cd "$(dirname "$0")/../../.." && pwd)
work=$(mktemp -d "${2:-${TMPDIR:-/tmp}}/screen-reader.XXXXXX")
export FROG_REPO_ROOT="$root" HOME="$work/home" USERPROFILE="$work/home" NO_COLOR=1 FROG_NO_CACHE=1
mkdir -p "$HOME"
cd "$work"
printf 'project screen {\n    include std\n}\n' > project.pad
printf 'Invalid local grammar.\n' > fletx.fgram
cp "$root/Examples/Froglet/fletx/counter/app.fletx" counter.fletx
cat > part.fletx <<'EOF'
include std.dom;
export fun Badge(value: Int): Node {
    return <span class="badge">{value}</span>;
}
EOF
cat > main.fletx <<'EOF'
include std.dom;
include "part.fletx" as part;
export fun App(): Node {
    state n = 21;
    derived twice = n * 2;
    return <article><part.Badge value={twice}/></article>;
}
EOF
for source in counter.fletx main.fletx; do
    for mode in 0 1; do
        export FROG_FGRAM_FLETX=$mode
        "$frog" build --bytecode --no-cache -o "$mode.fletbc" "$source" > "$mode.log"
        "$frog" build --target web --no-cache -o "$source-$mode" "$source" >> "$mode.log"
    done
    cmp 0.fletbc 1.fletbc
    diff -r "$source-0" "$source-1"
    echo "ok   $source: identical bytecode and web assets"
done
for sample in '1912 var x = <script/>;' '1917 var x = <p id="a" id="b"/>;' \
              '1921 var x = <a href="javascript:run()"/>;' '1931 state x = 1; var x = 2;' \
              '1932 derived x = 1; x = 2;' '1933 state x = 1; var y = (x = 2);'; do
    printf '%s\n' "${sample#* }" > bad.fletx
    for mode in 0 1; do
        if FROG_FGRAM_FLETX=$mode "$frog" check --no-cache --no-fix bad.fletx > "$mode.error" 2>&1; then
            echo "unexpected acceptance: $sample" >&2
            exit 1
        fi
        grep -q "FLET${sample%% *}" "$mode.error"
    done
    cmp 0.error 1.error
    echo "ok   FLET${sample%% *}: identical diagnostics"
done
