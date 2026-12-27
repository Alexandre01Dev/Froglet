#!/usr/bin/env bash
# StandaloneMemory.sh <native frog> <scratch folder>
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
if [ "${3:-}" = --fixed-work ]; then
    work="$2/standalone-memory.fixed"
    mkdir "$work"
else
    work=$(mktemp -d "$2/standalone-memory.XXXXXX")
fi
export HOME="$work" USERPROFILE="$work" FLETVM_TIER=off FLETVM_JIT=off
unset FLETVM_FS FLETVM_REPEAT FLETVM_OPSTATS FLETVM_JIT_EXPORT
unset FROGLET_GC_THRESHOLD FROG_RUNTIME_GC_THRESHOLD FROGLET_MEMORY_QUOTA
unset FROGLET_FAIL_ALLOC_AT FROGLET_FAIL_ALLOC_ONE_IN
if [ "$(uname -s)" = Darwin ]; then
    # A closed compiler pipe must not kill the process or change how the
    # application handles SIGPIPE on other descriptors.
    clang -std=c11 -I"$here/../Host/native" -x c -o "$work/pipe" - <<'C'
#include "fletvm_tier.c"
#include <assert.h>
int main(void) {
    int pair[2];
    assert(pipe(pair) == 0);
    serve_input = pair[1];
    assert(signal(SIGPIPE, SIG_DFL) != SIG_ERR);
    assert(serve_write("x") == 1);
    char ch;
    assert(read(pair[0], &ch, 1) == 1 && ch == 'x');
    close(pair[0]);
    assert(serve_write("y") == 0);
    assert(signal(SIGPIPE, SIG_DFL) == SIG_DFL);
    close(pair[1]);
    return 0;
}
C
    "$work/pipe"
fi
# Keep the native dependencies and the generated files in the test folder.
mkdir "$work/runner"
cp -R "$here/../"{Bytecode,Host,Runtime,StandardLibrary,Debugging,Driver.flet,main.flet,project.pad,frog.lock} "$work/runner/"
"$1" build --native --release --clang "$work/runner/main.flet" -o "$work/vm"
cat > "$work/guest.flet" <<'FLET'
import std.memory as memory;
class Entry { var mark: Int = 42; var link: Entry? = null; }
fun held(): Int {
    Entry? a = Entry();
    var alias = a as Entry;
    var b = Entry();
    alias.link = b;
    b.link = a;
    a = null;
    memory.collect();
    return ((alias.link as Entry).link as Entry).mark;
}
print(memory.bytes() > 0, memory.underPressure());
memory.collect();
print(held());
print(memory.collect() > 0);
print(memory.collectFor(0) >= 0, memory.collectFor(500) >= 0);
FLET
export FLETVM_FILE="$work/guest.fletbc"
"$1" build --bytecode "$work/guest.flet" -o "$FLETVM_FILE"
printf 'true false\n42\ntrue\ntrue true\n' > "$work/expected"
for mode in 0 1 2; do
    FLETVM_TYPED=$mode "$work/vm" > "$work/output"
    cmp "$work/expected" "$work/output"
    FLETVM_FS="$work" FLETVM_TYPED=$mode FLETVM_REPEAT=2 "$work/vm" > "$work/timed"
    test "$(grep -c '^#fletvm-time ' "$work/timed")" = 2
    grep -v '^#fletvm-time ' "$work/timed" > "$work/output"
    cat "$work/expected" "$work/expected" | cmp - "$work/output"
done
echo 'ok   standalone VM memory, alias survival, cycles, file grants and timed runs'
