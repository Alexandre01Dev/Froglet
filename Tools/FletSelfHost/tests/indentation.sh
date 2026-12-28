#!/usr/bin/env bash
# FROG="frog run --no-cache" bash Tools/FletSelfHost/tests/indentation.sh [work folder]
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
tools=$(cd "$here/../.." && pwd)
work=${1:-$(mktemp -d)}
mkdir -p "$work"
# Only the workbench's dependencies, with the pure Froglet host used by the CLI.
for dir in Diagnostics Extensions Foreign Host Hosting Lexing Moss ProjectSystem Runtime Syntax Text Workbench; do
    cp -R "$tools/FletSelfHost/$dir" "$work/"
done
cp "$tools/Ccmel/src/Host/Numbers.flet" "$tools"/FrogCliSelfHost/src/Host/*.flet "$work/Host/"
cp "$here/indentation/main.flet" "$here/fast_parser/Same.flet" "$tools"/../Examples/modular/indentation/{steps.fgram,main.steps} "$work/"
cat > "$work/project.pad" <<'PAD'
project indentation {
    include std
    capabilities fs env process
    capability process "The folder a relative path starts from"
    capability env
    capability fs "/"
}
PAD
cd "$work"
frog=${FROG:-frog run --no-cache}
$frog --entry main main.flet
output=$($frog generated.flet)
if [[ $output != $'10\n30\n40' ]]; then
    echo "Unexpected output from main.steps: $output" >&2
    exit 1
fi
echo "indentation: example printed 10, 30, 40"
