#!/usr/bin/env bash
# Assembles the unified pure-Froglet CLI source tree, as assemble.ps1 does, for Linux and macOS (no PowerShell):
# Tools/FletSelfHost, Tools/Ccmel/src (bytecode writer, Host/Numbers.flet), Tools/FletLlvm (under Llvm/) and
# Tools/FrogCliSelfHost/src on top.
#
#   Tools/FrogCliSelfHost/assemble.sh                 # into Tools/FrogCliSelfHost/build/src
#   Tools/FrogCliSelfHost/assemble.sh /tmp/frog-src   # into another folder (replaced)
set -euo pipefail

here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../.." && pwd)
out=${1:-$here/build/src}

rm -rf "$out"
mkdir -p "$out"

# 1. Tools/FletSelfHost's compiler modules: its folders and two top-level files.
for dir in "$root"/Tools/FletSelfHost/*/; do
    name=$(basename "$dir")
    case "$name" in build|bin|obj) continue ;; esac
    cp -R "$dir" "$out/$name"
done
for top in CompileDriver.flet Driver.flet; do
    [ -f "$root/Tools/FletSelfHost/$top" ] && cp "$root/Tools/FletSelfHost/$top" "$out/$top"
done

# 2. CCMEL's bytecode writer and its pure-Froglet Host/Numbers.flet.
mkdir -p "$out/Ccmel" "$out/Host"
cp "$root/Tools/Ccmel/src/Ccmel/ByteSink.flet" "$root/Tools/Ccmel/src/Ccmel/BytecodeWriter.flet" "$out/Ccmel/"
cp "$root/Tools/Ccmel/src/Host/Numbers.flet" "$out/Host/Numbers.flet"

# 3. FletLlvm's reader and full IR emitter under Llvm/, their imports renamed.
mkdir -p "$out/Llvm/Bytecode" "$out/Llvm/Ir"
for rel in Bytecode/ByteSource.flet Bytecode/Module.flet Bytecode/OpCode.flet Ir/FullEmitter.flet; do
    sed -e 's/import Bytecode\./import Llvm.Bytecode./g' -e 's/import Ir\./import Llvm.Ir./g' \
        "$root/Tools/FletLlvm/$rel" > "$out/Llvm/$rel"
done

# 4. Tools/FrogCliSelfHost/src on top (Host/Files.flet, Host/FileSystem.flet, project.pad, main.flet, Cli/).
cp -R "$here/src/." "$out/"
rm -f "$out/Bench.flet"

echo "Assembled FrogCliSelfHost into $out ($(find "$out" -name '*.flet' | wc -l) .flet files)"
