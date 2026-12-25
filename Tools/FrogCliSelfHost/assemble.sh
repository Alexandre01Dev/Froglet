#!/usr/bin/env bash
# Assembles the unified pure-Froglet CLI source tree, as assemble.ps1 does, for Linux and macOS (no PowerShell):
# Tools/FletSelfHost, Tools/Ccmel/src (bytecode writer, Host/Numbers.flet), Tools/FletLlvm (under Llvm/), Tools/FletVm
# (under Vm/, for frog debug) and Tools/FrogCliSelfHost/src on top.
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

# 1b. TypeScript is a library (Bundled/interop.typescript): its front end under TypeScript/, and what its programs run, as a text.
cp -R "$root/Tools/FletSelfHost/Bundled/interop.typescript/front" "$out/TypeScript"
{
    echo "// Written by Tools/FrogCliSelfHost/assemble.sh from Bundled/interop.typescript/runtime/typescript.flet."
    echo "export fun typescriptRuntime(): String {"
    printf '    return "'
    sed -e 's/\\/\\\\/g' -e 's/"/\\"/g' -e 's/\$/\\$/g' -e 's/$/\\n/' "$root/Tools/FletSelfHost/Bundled/interop.typescript/runtime/typescript.flet" | tr -d '\n'
    printf '";\n}\n'
} > "$out/TypeScript/TsRuntimeText.flet"

# 1c. The pieces of grammar shipped with frog (Bundled/froglet.grammar/), as texts, in place of the module that holds none.
{
    echo "// Written by Tools/FrogCliSelfHost/assemble.sh from Bundled/froglet.grammar/."
    names=""
    echo "/// The text of the piece \`name\` (\`flet-if.fgram\`), or null."
    echo "export fun shippedPiece(name: String): String? {"
    for piece in "$root"/Tools/FletSelfHost/Bundled/froglet.grammar/*.fgram; do
        [ -f "$piece" ] || continue
        names="$names${names:+, }\"$(basename "$piece")\""
        printf '    if (name == "%s") {\n        return "' "$(basename "$piece")"
        sed -e 's/\\/\\\\/g' -e 's/"/\\"/g' -e 's/\$/\\$/g' -e 's/$/\\n/' "$piece" | tr -d '\n'
        printf '";\n    }\n'
    done
    echo "    return null;"
    echo "}"
    echo "/// The names of the pieces, sorted."
    echo "export fun shippedPieceNames(): List<String> {"
    echo "    List<String> names = [$names];"
    echo "    return names;"
    echo "}"
} > "$out/Workbench/ShippedPieces.flet"

# 2. CCMEL's bytecode writer and its pure-Froglet Host/Numbers.flet.
mkdir -p "$out/Ccmel" "$out/Host"
cp "$root/Tools/Ccmel/src/Ccmel/ByteSink.flet" "$root/Tools/Ccmel/src/Ccmel/BytecodeWriter.flet" "$out/Ccmel/"
cp "$root/Tools/Ccmel/src/Host/Numbers.flet" "$out/Host/Numbers.flet"

# 3. FletLlvm's reader and full IR emitter under Llvm/, their imports renamed.
mkdir -p "$out/Llvm/Bytecode" "$out/Llvm/Ir"
for rel in Bytecode/ByteSource.flet Bytecode/Module.flet Bytecode/OpCode.flet Ir/StackEffects.flet \
    Ir/Globals.flet Ir/Constructors.flet Ir/Handlers.flet Ir/Kinds.flet Ir/Frames.flet Ir/FullEmitter.flet Ir/UnitShares.flet Ir/ExternCalls.flet; do
    sed -e 's/import Bytecode\./import Llvm.Bytecode./g' -e 's/import Ir\./import Llvm.Ir./g' \
        "$root/Tools/FletLlvm/$rel" > "$out/Llvm/$rel"
done

# 3b. FletJvm's full back end under Jvm/: it reads FletLlvm's module (Llvm/Bytecode), made in memory by Cli/NativeModule.flet.
mkdir -p "$out/Jvm"
for name in Asm ClassFile Code FullBody FullClasses FullEmitter FullFlow FullNatives FullOps FullPlan FullTypes JavaApi JavaTypes RuntimeClasses; do
    cp "$root/Tools/FletJvm/Jvm/$name.flet" "$out/Jvm/$name.flet"
done

# 4. The bytecode machine `frog debug` runs a program on, under Vm/, its imports renamed: FletVm without its tiers and
#    its C runtime (Host/Files.flet), which this frog's own sources cannot declare.
for rel in $(cd "$root/Tools/FletVm" && find Bytecode Runtime Debugging -name '*.flet') Host/Floats.flet Host/Text.flet \
    StandardLibrary/StandardFletModule.flet; do
    mkdir -p "$out/Vm/$(dirname "$rel")"
    sed -E 's/^import (Bytecode|Runtime|Debugging|Host|StandardLibrary)\./import Vm.\1./' "$root/Tools/FletVm/$rel" > "$out/Vm/$rel"
done

# 5. Tools/FrogCliSelfHost/src on top (Host/Files.flet, Host/FileSystem.flet, Host/System.flet, project.pad, main.flet, Cli/).
cp -R "$here/src/." "$out/"
rm -f "$out/Bench.flet"

# 6. What the frog is built from, in Cli/BuildStamp.flet: the SHA-256 of every assembled file but that one and of the
#    runtime sources, and that of Llvm/ alone (the IR writer). The frog's identity for its build cache and its LLVM
#    object cache (Cli/BuildCache.flet), known without reading its own executable. Left empty if a digest fails.
if command -v sha256sum > /dev/null 2>&1; then sum256="sha256sum"; else sum256="shasum -a 256"; fi
sum256() { $sum256 "$@"; }
tree_sums() { # <folder>...: "<digest>  <path>" of each file of those folders of the tree, sorted by path
    (cd "$out" && find "$@" -type f ! -path './Cli/BuildStamp.flet' -print0 | LC_ALL=C sort -z | xargs -0 $sum256)
}
frog_stamp=$({ tree_sums . && (cd "$root" && sum256 Froglet/Native/*.[ch] Tools/FletLlvm/runtime/*.[ch]); } | sum256 | cut -c1-64) || frog_stamp=""
emitter_stamp=$(tree_sums ./Llvm | sum256 | cut -c1-64) || emitter_stamp=""
cat > "$out/Cli/BuildStamp.flet" <<EOF
// Written by Tools/FrogCliSelfHost/assemble.sh: what this frog is built from (see src/Cli/BuildStamp.flet).

export fun frogSourceStamp(): String {
    return "$frog_stamp";
}

export fun emitterSourceStamp(): String {
    return "$emitter_stamp";
}
EOF

echo "Assembled FrogCliSelfHost into $out ($(find "$out" -name '*.flet' | wc -l) .flet files)"
