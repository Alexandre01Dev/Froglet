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
    # What Tools/FletVm/project.pad grants the machine itself (Host/Files.flet): the bytecode it reads, its settings.
    printf 'project fletvm {\n    include std\n    capability fs "/"\n    capability env\n    native c\n}\n' > "$work/vm/project.pad"
    cat > "$work/vm/main.flet" <<'FLET'
import Host.Exit.{writeErrorLine, exitProcess};
import Host.Files.{environmentVariable};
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
    timeout 300 "$frog" run --gc-warning off "$probe.flet" > got 2>&1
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
"$frog" run --gc-warning off "$example/main.flet" > got 2>&1
check "Examples/Froglet/futures/main.flet" got "$example/expected.txt"

# Invalid calls have no result to discard in strict mode or to assign to the declared type. Still check each argument.
cat > arity.flet <<'FLET'
strict;
Future.race();
Future.any([Future.resolved(1)], [Future.resolved(2)]);
Future.all(futures: [Future.resolved(3)]);
Future.withTimeout(Future.resolved(4));
Future.withTimeout(future: Future.resolved(5), 1ms);
Future.withTimeout(Future.race(), limit: missing);
Future.resolved(1, 2);
Future.failed();
Future.from(executor: fun(complete) {});
Future<String> named = Future.any(futures: [Future.resolved(1)]);
async fun check() {
    String first = await Future.race([Future.resolved(1)], []);
    String second = await Future.withTimeout(Future.resolved(1), 1s, 2s);
}
Future.race([Future.resolved(1)]);
FLET
"$frog" check --no-cache --no-fix arity.flet > arity.log 2>&1
grep '^error FLET' arity.log > got
cat > expected <<'END'
error FLET1205: Future.race takes one argument, a List of Futures.
error FLET1205: Future.any takes one argument, a List of Futures.
error FLET1205: Future.all takes one argument, a List of Futures.
error FLET1205: Future.withTimeout takes two arguments, a Future and a Duration.
error FLET1205: Future.withTimeout takes two arguments, a Future and a Duration.
error FLET1205: Future.withTimeout takes two arguments, a Future and a Duration.
error FLET1205: Future.race takes one argument, a List of Futures.
error FLET1202: Undefined name 'missing'.
error FLET1205: Future.resolved expects exactly one argument, but received 2.
error FLET1205: Future.failed expects exactly one argument, but received 0.
error FLET1294: Named argument 'executor' is not supported: Future.from takes one positional argument.
error FLET1205: Future.any takes one argument, a List of Futures.
error FLET1961: This Future is ignored: nothing awaits it, so its result and any error are lost. Await it, call then or detach on it, or keep it in a variable.
error FLET1205: Future.race takes one argument, a List of Futures.
error FLET1205: Future.withTimeout takes two arguments, a Future and a Duration.
END
check "the arguments of the Future functions" got expected

cat > types.flet <<'FLET'
Future.withTimeout(42, 1s);
Future.withTimeout(Future.resolved(1), 2);
Future.any([Future.resolved(1), null]);
Future.race(Future.resolved(1));
Future<String> wrong = Future.race([Future.resolved(1)]);
FLET
"$frog" check --no-cache --no-fix types.flet > types.log 2>&1
grep '^error FLET' types.log > got
cat > expected <<'END'
error FLET1216: Argument for parameter 'future' expects 'Future<Any>', but received 'Int'.
error FLET1216: Argument for parameter 'limit' expects 'Duration', but received 'Int'.
error FLET1216: Argument for parameter 'futures' expects 'List<Future<Any>>', but received 'List<Any>'.
error FLET1216: Argument for parameter 'futures' expects 'List<Future<Any>>', but received 'Future<Int>'.
error FLET1215: Cannot assign a value of type 'Future<Int>' to variable 'wrong' of type 'Future<String>'.
END
check "the types of Future arguments and results" got expected

# Rejecting an input must neither stop the pending work nor leave a listener that protects it from the next race.
cat > invalid.flet <<'FLET'
include std.math as math;

async fun check(name: String) {
    var stops = 0;
    Future<String> pending = Future.from(fun(complete): fun(): Void {
        return fun() { stops += 1; };
    });
    Any mixed = [pending, 7, false];
    Any wrong = 7;
    try {
        if (name == "all") { print(await Future.all(mixed)); }
        if (name == "any") { print(await Future.any(mixed)); }
        if (name == "race") { print(await Future.race(mixed)); }
        if (name == "timeout") { print(await Future.withTimeout(pending, 1s * math.sqrt(-1.0))); }
        if (name == "infinite") { print(await Future.withTimeout(pending, 1s * math.exp(1000.0))); }
        if (name == "negative-infinite") { print(await Future.withTimeout(pending, -1s * math.exp(1000.0))); }
        if (name == "too-large") { print(await Future.withTimeout(pending, 461168601843s)); }
        if (name == "negative") { print(await Future.withTimeout(pending, -1ms)); }
        // A bad argument fails at the call itself, even without await.
        if (name == "list") { Future.any(wrong).detach(); }
        if (name == "runners") { Future.race(wrong).detach(); }
        if (name == "work") { Future.withTimeout(wrong, 60min).detach(); }
    } catch (e) {
        if (name == "list" || name == "runners" || name == "work") {
            print(name, e.code, stops);
        } else {
            print(name, e.code, e.message, stops);
        }
    }
    print(await Future.race([pending, Future.resolved("winner")]), stops);
}

async fun main() {
    await check("all");
    await check("any");
    await check("race");
    await check("timeout");
    await check("infinite");
    await check("negative-infinite");
    await check("too-large");
    await check("negative");
    await check("list");
    await check("runners");
    await check("work");
}
main().detach();
FLET
cat > expected <<'END'
all FLET2033 await and then need a Future, but found Int. 0
winner 1
any FLET2033 await and then need a Future, but found Int. 0
winner 1
race FLET2005 Parameter 'future' expects 'Future<Any?>', but received 'Int'. 0
winner 1
timeout FLET3002 sleep needs a finite Duration. 0
winner 1
infinite FLET3002 sleep needs a finite Duration. 0
winner 1
negative-infinite FLET3002 sleep needs a finite Duration. 0
winner 1
too-large FLET3002 sleep needs a finite Duration. 0
winner 1
negative TimedOut The Future took longer than its limit. 1
winner 1
list FLET2005 0
winner 1
runners FLET2005 0
winner 1
work FLET2005 0
winner 1
END
"$frog" build --no-cache --target web invalid.flet -o web-invalid > got 2>&1 && timeout 30 node "$here/shortcuts_web.mjs" web-invalid/invalid.js > got 2>&1
check "listeners after invalid Future arguments, web" got expected
# The VM names the declared parameter type; the page names its runtime type.
sed 's/Future<Any[?]>/Future<T>/' expected > expected-vm
"$frog" build --no-cache --bytecode invalid.flet -o invalid.fletbc > got 2>&1 && FLETVM_FILE=invalid.fletbc timeout 30 "$fletvm" > got 2>&1
check "listeners after invalid Future arguments, FletVm" got expected-vm
# Native and JVM should match the VM's messages as well as both stop counts.
timeout 300 "$frog" run --gc-warning off invalid.flet > native.log 2>&1 || echo "native failed: $?" >> native.log
check "listeners after invalid Future arguments, native" native.log expected-vm
if [ -n "$java" ]; then
    "$frog" build --target jvm invalid.flet -o invalid.jar > java.log 2>&1 && timeout 30 "$java" -jar invalid.jar > java.log 2>&1 || echo "Java failed: $?" >> java.log
    check "listeners after invalid Future arguments, Java" java.log expected-vm
fi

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
