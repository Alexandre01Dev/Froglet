#!/usr/bin/env bash
# std.future and cancel() on every engine (FROGLET_SPEC.md §10.1 to §10.3): each program Tools/FletLlvm/probes/futures-*.flet
# prints its .expected natively, on the web, on Java and on FletVm. Then Examples/Froglet/futures, and the texts of std.future
# and std.sync against the host surface's copies of them. With CSFROG, the C# frog, also that its virtual machine still runs the
# bytecode of an await and of an executor that returns something, as a plugin (std.plugins).
#
#   Tools/FletSelfHost/tests/futures.sh <native frog> <work folder> [<FletVm binary>]
#
# <FletVm binary>: a program that runs the bytecode file FLETVM_FILE names; without it this script builds one from
# Tools/FletVm in the work folder, without the machine's native tier and JIT, which do not build on every system. node and java
# are looked for in PATH, JAVA names another java. One `FAIL` line per failing check; exit 0 when all pass.
set -u
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
frog=${1:?usage: futures.sh <native frog> <work folder> [<FletVm binary>]}
work=${2:?usage: futures.sh <native frog> <work folder> [<FletVm binary>]}
fletvm=${3:-}
java=${JAVA:-java}
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
mkdir -p "$work/home"; work=$(cd "$work" && pwd)
export FROG_REPO_ROOT=$root HOME=$work/home
passed=0; total=0
check() { # check <name> <got file> <expected file>
    total=$((total + 1))
    if diff "$2" "$3" > "$work/diff" 2>&1; then passed=$((passed + 1)); echo "ok   $1"
    else echo "FAIL $1"; head -8 "$work/diff"; fi
}
"$java" -version > /dev/null 2>&1 || { echo "skip Java: there is no java"; java=; }
if [ -z "$fletvm" ]; then
    rm -rf "$work/vm" && mkdir "$work/vm" && cp -R "$root"/Tools/FletVm/{Bytecode,Host,Runtime,StandardLibrary,Driver.flet} "$work/vm/"
    rm -rf "$work"/vm/Host/{NativeTier,JitTier,HybridExport,TierEmitter}.flet "$work"/vm/Host/{native,jit}
    printf 'project fletvm {\n    include std\n    native c\n}\n' > "$work/vm/project.pad"
    cat > "$work/vm/main.flet" <<'FLET'
import Host.Files.{environmentVariable, writeErrorLine, exitProcess};
import Driver.{runFileOutcome, FletVmOutcome};

FletVmOutcome outcome = runFileOutcome(environmentVariable("FLETVM_FILE") ?? "", -1, null);
if (outcome.status != 0) {
    writeErrorLine("error ${outcome.code}: ${outcome.message}");
    exitProcess(2);
}
FLET
    fletvm=$work/fletvm
    (cd "$work/vm" && "$frog" build --native --dev main.flet -o "$fletvm" > "$work/fletvm.log" 2>&1) || { echo "FAIL FletVm does not build"; tail -5 "$work/fletvm.log"; }
fi

for expected in "$root"/Tools/FletLlvm/probes/futures-*.expected; do
    probe=$(basename "$expected" .expected)
    cd "$work" && cp "$root/Tools/FletLlvm/probes/$probe.flet" .
    # A timer that cancel() should have stopped waits an hour.
    timeout 300 "$frog" run "$probe.flet" > got 2>&1
    check "$probe, native" got "$expected"
    if [ -n "$java" ]; then
        rm -f "$probe.jar"
        "$frog" build --target jvm "$probe.flet" -o "$probe.jar" > got 2>&1 && timeout 30 "$java" -jar "$probe.jar" > got 2>&1
        check "$probe, Java" got "$expected"
    fi
    # The web and FletVm have no workers.
    if grep -q Worker "$probe.flet"; then continue; fi
    rm -rf web
    "$frog" build --target web "$probe.flet" -o web > got 2>&1 && timeout 30 node "$here/shortcuts_web.mjs" "web/$probe.js" > got 2>&1
    check "$probe, web" got "$expected"
    "$frog" build --bytecode "$probe.flet" -o "$probe.fletbc" > got 2>&1 && FLETVM_FILE=$probe.fletbc timeout 30 "$fletvm" > got 2>&1
    check "$probe, FletVm" got "$expected"
done

example=$root/Examples/Froglet/futures
"$frog" run "$example/main.flet" > got 2>&1
check "Examples/Froglet/futures/main.flet" got "$example/expected.txt"

# An invalid call gets one diagnostic on the public name, including when the function in std.future would reject it too.
cat > arity.flet <<'FLET'
Future.race();
Future.any([Future.resolved(1)], [Future.resolved(2)]);
Future.all(futures: [Future.resolved(3)]);
Future.withTimeout(Future.resolved(4));
FLET
"$frog" check --no-fix arity.flet > arity.log 2>&1
grep '^error FLET' arity.log > got
cat > expected <<'END'
error FLET1205: Future.race takes one argument, a List of Futures.
error FLET1205: Future.any takes one argument, a List of Futures.
error FLET1205: Future.all takes one argument, a List of Futures.
error FLET1205: Future.withTimeout takes two arguments, a Future and a Duration.
END
check "the arguments of the Future functions" got expected

if [ -n "${CSFROG:-}" ]; then
    mkdir -p plugin && cd plugin
    printf 'project host {\n    include std\n    capability fs-read "."\n}\n' > project.pad
    printf 'export interface Job {\n    fun run(): Bool;\n}\n' > job.flet
    cat > plugin.flet <<'FLET'
import job.{Job};
import std.sync.{Semaphore, Permit};

const gate = Semaphore(0);

async fun waits(): Int {
    await gate.acquire();
    return 1;
}

export class Waiter : Job {
    fun run(): Bool {
        Future.all([waits(), Future.withTimeout(waits(), 1s)]).detach();
        return gate.waiting() == 2;
    }
}
FLET
    printf 'include std.plugins as plugins;\nimport job.{Job};\n\nprint(plugins.load<Job>("plugin.fletbc").run());\n' > host.flet
    "$frog" build --bytecode plugin.flet -o plugin.fletbc > ../got 2>&1 && "$CSFROG" run --vm host.flet > ../got 2>&1
    cd .. && echo true > expected
    check "the bytecode on the C# virtual machine" got expected
fi

# One line per field, a backslash doubled; std.sync's lines end with \\r there, and its last one with a tab.
awk -F '\t' '$1 == "generatedSource" && $2 == "std.future" { sub(/^[^\t]*\t[^\t]*\t/, ""); gsub(/\t/, "\n"); gsub(/\\\\/, "\\"); print }' \
    "$root/Tools/FrogCliSelfHost/surface/cli-host-surface.txt" > got
check "std.future in the host surface" got "$root/Tools/FletSelfHost/Bundled/std.future/future.flet"
awk -F '\t' '$1 == "generatedSource" && $2 == "std.sync" { sub(/^[^\t]*\t[^\t]*\t/, ""); sub(/\t$/, ""); gsub(/\\r/, ""); gsub(/\t/, "\n"); gsub(/\\\\/, "\\"); print }' \
    "$root/Tools/Ccmel/host-surface.txt" > got
check "std.sync in the host surface" got "$root/Bundled/std.sync/sync.flet"
echo "$passed of $total checks passed"
[ "$passed" = "$total" ]
