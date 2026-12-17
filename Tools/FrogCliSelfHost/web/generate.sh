#!/usr/bin/env bash
# Writes Tools/FrogCliSelfHost/src/Cli/PageRuntime.flet: the script a page built by the frog written in Froglet loads
# (froglet-vm.js in the built folder), as Froglet strings the page writer copies. It is Froglet.Js/Web/froglet-lib.js
# (the values and helpers of the C# web build, every chunk, as it is) followed by Tools/FrogCliSelfHost/web/froglet-vm.js
# (the interpreter of the module's bytecode and std.dom's natives), each less its lines that start with "//".
#
#   bash Tools/FrogCliSelfHost/web/generate.sh            # writes the file
#   bash Tools/FrogCliSelfHost/web/generate.sh --check    # exit 1 when the file is not what this script writes
set -eu
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
target=$root/Tools/FrogCliSelfHost/src/Cli/PageRuntime.flet
out=$(mktemp)
{
    echo '// The script of a page built by the frog written in Froglet (froglet-vm.js beside the page). Generated from'
    echo '// Froglet.Js/Web/froglet-lib.js and Tools/FrogCliSelfHost/web/froglet-vm.js by Tools/FrogCliSelfHost/web/generate.sh:'
    echo '// do not edit.'
    { grep -v '^//' "$root/Froglet.Js/Web/froglet-lib.js"; grep -v '^//' "$here/froglet-vm.js"; } |
        sed -e 's/\\/\\\\/g' -e 's/"/\\"/g' -e 's/\$/\\$/g' -e 's/\t/\\t/g' -e 's/\r$//' |
        awk '
            NR % 120 == 1 { if (NR > 1) print "}"; n = int(NR / 120); chunks = n; print "fun pageRuntimePart" n "(out: List<String>) {" }
            { print "    out.add(\"" $0 "\");" }
            END { print "}"; print ""; print "/// The page runtime, line by line joined."; print "export fun pageRuntimeScript(): String {";
                  print "    List<String> out = [];"; for (i = 0; i <= chunks; i++) print "    pageRuntimePart" i "(out);";
                  print "    return out.join(\"\\n\") + \"\\n\";"; print "}" }'
} > "$out"
if [ "${1:-}" = "--check" ]; then
    if cmp -s "$out" "$target"; then rm -f "$out"; exit 0; fi
    rm -f "$out"
    echo "generate.sh: $target is not up to date: run bash Tools/FrogCliSelfHost/web/generate.sh" >&2
    exit 1
fi
mv "$out" "$target"
echo "wrote $target"
