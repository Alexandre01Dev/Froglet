#!/usr/bin/env bash
# Run the assembled module and compare every name and text with the grammar folder. Where PowerShell is installed,
# both assemblers must write the same bytes.
#
#   FROG="<a frog> run" bash Tools/FrogCliSelfHost/tests/ShippedPieces.sh
set -euo pipefail
frog=${FROG:-${CSFROG:?set FROG to a command that runs a .flet file, or CSFROG to the C# frog} run --vm}
root=$(cd "$(dirname "$0")/../../.." && pwd)
work=$(mktemp -d "${TMPDIR:-/tmp}/shipped-pieces.XXXXXXXX")
trap 'rm -rf "$work"' EXIT
cli=Tools/FrogCliSelfHost
pieces=Tools/FletSelfHost/Bundled/froglet.grammar
for path in "$cli"/{assemble.sh,assemble.ps1,src} Tools/FletSelfHost/{Host,Workbench/ShippedPieces.flet,Bundled/interop.typescript} \
    "$pieces" Tools/Ccmel/src Tools/FletJvm/Jvm Tools/FletLlvm/{Bytecode,Ir,runtime} \
    Tools/FletVm/{Bytecode,Runtime,Debugging,Host,StandardLibrary} Froglet/Native; do
    mkdir -p "$work/${path%/*}"
    cp -R "$root/$path" "$work/$path"
done

# The uppercase name sorts before lowercase letters. Its text has a UTF-8 BOM, CRLF and no final newline.
fixture='Z-${piece}.fgram'
line='// café "${value}" \n \\'
printf '\357\273\277%s\r\n\r\n%s' "$line" 'end' > "$work/$pieces/$fixture"
: > "$work/$pieces/empty.fgram"
printf 'ignored\n' > "$work/$pieces/ignored.txt"
bash "$work/$cli/assemble.sh" "$work/src"
module=Workbench/ShippedPieces.flet
if grep -q $'\r' "$work/src/$module"; then echo "Unexpected CR in $module" >&2; exit 1; fi
if ps=$(command -v pwsh || command -v powershell); then
    "$ps" -NoProfile -NonInteractive -File "$work/$cli/assemble.ps1"
    cmp "$work/src/$module" "$work/$cli/build/src/$module"
else
    echo "SKIP assemble.ps1: PowerShell is not installed"
fi

cat > "$work/src/main.flet" <<'FLET'
import Workbench.ShippedPieces.{shippedPiece, shippedPieceNames};
for (name in shippedPieceNames()) {
    print(name);
    print(shippedPiece(name) ?? "missing piece");
}
if (shippedPiece("missing.fgram") != null || shippedPiece("ignored.txt") != null) { print("unexpected piece"); }
FLET
(
    export LC_ALL=C
    for file in "$work/$pieces"/*.fgram; do
        printf '%s\n' "${file##*/}"
        if [ "${file##*/}" = "$fixture" ]; then printf '%s\n\nend' "$line"
        else tr -d '\r' < "$file"; fi
        printf '\n'
    done
) > "$work/expected"
$frog "$work/src/main.flet" | sed $'s/\r$//' > "$work/got"
diff -u "$work/expected" "$work/got"
echo "Shipped pieces: ok"
