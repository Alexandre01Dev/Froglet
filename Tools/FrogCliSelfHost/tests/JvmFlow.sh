#!/usr/bin/env bash
# JvmFlow.sh <native frog> <scratch folder> (Java 17+)
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
frog=$(cd "$(dirname "$1")" && pwd)/$(basename "$1")
work=$(mktemp -d "$2/jvm-flow.XXXXXX")
cd "$work"

# Assemble just the JVM back end and its bytecode reader, as in assemble.sh.
mkdir -p Jvm Llvm/Bytecode 8 17
cp "$root"/Tools/FletJvm/Jvm/{Full*,Asm,ClassFile,Code}.flet Jvm/
for file in ByteSource Module; do
    sed 's/import Bytecode\./import Llvm.Bytecode./g' \
        "${FROG_REPO_ROOT:-$root}/Tools/FletLlvm/Bytecode/$file.flet" > "Llvm/Bytecode/$file.flet"
done
cp "$here/jvm_flow.flet" probe.flet
cat > example.flet <<'FLET'
class Box {
    fun show(x: Int, y: Any, z: Bool): String { return "${x}:${y}:${z}"; }
}
fun alternate(flag: Bool, other: Any): String {
    Box b = Box();
    var n = 1;
    var read = fun(): Int { n += 1; return n; };
    var out = "";
    for (i in 0..3) {
        try {
            if (i == 1) { throw Error("SKIP", "skip"); }
            out += b.show(read(), if (flag) 99 else other, i == 0) + ";";
        } catch (e: Error) { out += e.code + ";"; }
    }
    return out;
}
print(alternate(true, "mixed"), alternate(false, "mixed"));
print([1, "a", true, 4.5, 0, "z"]);
FLET
"$frog" build --bytecode example.flet -o example.fletbc
"$frog" build --target jvm --java-release 8 example.flet -o runtime.jar
"$frog" run --dev probe.flet
for release in 8 17; do
    "${JAVA:-java}" -Xverify:all -cp "$release:runtime.jar" Main > result
    diff -u - result <<'EXPECTED'
2:99:true;SKIP;3:99:false; 2:mixed:true;SKIP;3:mixed:false;
[1, a, true, 4.5, 0, z]
EXPECTED
    echo "ok   JVM stack order, conversions, captures and handlers (release $release)"
done
