#!/usr/bin/env bash
# `frog test` of the frog written in Froglet (Cli/TestRunner.flet): which functions are tests, that each runs, alone,
# after the file's top-level code, that a failure is reported by name with its message and what it printed and hides no
# other test, and that a run in which no test ran never reads as a pass.
#
#   bash Tools/FrogCliSelfHost/tests/TestCommand.sh <native frog> <work folder>
#
# <work folder> is made if missing and holds the projects, the test programs and the object cache.
# Last line: "N of N checks pass"; exit 1 when a check fails.
set -u
usage="usage: TestCommand.sh <native frog> <work folder>"
frog=${1:?$usage}
work=${2:?$usage}
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
mkdir -p "$work"
work=$(cd "$work" && pwd)
frog=$(cd "$(dirname "$frog")" && pwd)/$(basename "$frog")
export FROG_REPO_ROOT="$root" USERPROFILE="$work/home"
mkdir -p "$work/home" "$work/kinds/sub/.hidden" "$work/project/tests" "$work/none"
windows=0
case "$(uname -s)" in MINGW* | MSYS* | CYGWIN*) windows=1 ;; esac

total=0
passed=0
check() { # <label> <ok 0|1> <detail>
    total=$((total + 1))
    if [ "$2" = 0 ]; then
        passed=$((passed + 1))
        echo "PASS  $1"
    else
        echo "FAIL  $1: $(printf '%s' "$3" | tr '\n' ' ' | cut -c1-600)"
    fi
}
# frog_test <folder> <arguments>: out.txt, err.txt and the exit code of frog test there, the times taken out.
frog_test() {
    local folder=$1
    shift
    (cd "$folder" && "$frog" test "$@" > "$work/out.raw" 2> "$work/err.txt")
    code=$?
    tr -d '\r' < "$work/out.raw" | sed -E 's/ \([0-9.]+ m?s\)$/ (T)/; s/ · [0-9.]+ m?s$/ · T/' > "$work/out.txt"
    out=$(cat "$work/out.txt")
    err=$(tr -d '\r' < "$work/err.txt")
}
says() { printf '%s\n' "$1" | grep -qF -- "$2"; }

# ── the tests of a file ──
cat > "$work/kinds/helper.flet" <<'EOF'
export fun testHelper(): Int { return 7; }
EOF
cat > "$work/kinds/all_test.flet" <<'EOF'
import helper.{testHelper};

var counter = 0;
print("top level");

fun testFirst() {
    counter += 1;
    assert(counter == 1, "the state of another test");
}

fun test_second() {
    counter += 1;
    assert(counter == 1, "the state of another test");
}

fun test() { }

fun testament() { assert(false, "not a test"); }

fun testWithParameter(x: Int) { assert(false, "not a test"); }

fun outer() {
    fun testInner() { assert(false, "not a test"); }
}

class Holder {
    fun testMethod() { assert(false, "not a test"); }
}

fun testReturnsANumber(): Int { return testHelper(); }

export async fun testAsync() {
    await sleep(1ms);
    counter += 1;
}
EOF
frog_test "$work/kinds" all_test.flet
cat > "$work/want.txt" <<'EOF'
  warning: testWithParameter takes parameters: a test takes none, so it was not run.
ok    all_test.flet › testFirst (T)
ok    all_test.flet › test_second (T)
ok    all_test.flet › test (T)
ok    all_test.flet › testReturnsANumber (T)
ok    all_test.flet › testAsync (T)
5 tests passed
  1 file · T
EOF
diff "$work/want.txt" "$work/out.txt" > "$work/kinds.diff" 2>&1 && [ "$code" = 0 ]
check "the test… functions of the file run, in order, each with a fresh state; no other function does" $? "exit $code: $(cat "$work/kinds.diff") $err"

frog_test "$work/kinds" --verbose all_test.flet
links=$(grep -c '^  linked ' "$work/out.txt")
[ "$links" = 1 ] && says "$out" "5 tests passed"
check "one program is built for the file's five tests" $? "$links links: $out"

# As the C# machine's Execute: what the top-level code left to the scheduler and to its workers ends first.
cat > "$work/kinds/setup_test.flet" <<'EOF'
include std.workers;

var ready = false;
async fun setup() { await sleep(20ms); ready = true; }
setup();

fun answer(outbox: WorkerChannel<Int>) { outbox.sendBlocking(42); }
var answered = WorkerChannel<Int>(1);
var worker = Worker.spawn(answer, answered);

fun testReady() { assert(ready, "the top-level code has not finished"); }

fun testWorkerOfTheTopLevel() {
    assert(!worker.isRunning(), "the worker of the top-level code still runs");
    assert(answered.receiveBlocking() == 42);
    var again = Worker.spawn(answer, answered);
    assert(answered.receiveBlocking() == 42);
    again.joinBlocking();
}
EOF
frog_test "$work/kinds" setup_test.flet
[ "$code" = 0 ] && says "$out" "2 tests passed"
check "a test starts once the asynchronous work and the workers of the top-level code have ended" $? "exit $code: $out $err"
printf 'async fun late() { await sleep(1ms); throw "the setup fails"; }\nlate();\nfun testX() { }\n' > "$work/kinds/sub/late_test.flet"
frog_test "$work/kinds" sub/late_test.flet
[ "$code" = 1 ] && says "$out" "FAIL  sub/late_test.flet › testX" && says "$err" "the setup fails"
check "a file whose asynchronous work fails fails its tests" $? "exit $code: $out $err"

# ── failures ──
cat > "$work/kinds/sub/fails_test.flet" <<'EOF'
print("before every test");

fun testAssert() { print("printed by the test"); assert(1 + 1 == 3, "one and one"); }

fun testThrowText() { throw "plain text"; }

fun testThrowError() { throw Error("MyCode", "line one\nline two"); }

fun testPanic() { panic("oh no"); }

fun testIndex() {
    List<Int> xs = [1];
    print(xs[3]);
}

async fun testAsyncFails() {
    await sleep(1ms);
    throw "async boom";
}

fun testStillRuns() { print("quiet when it passes"); }
EOF
frog_test "$work/kinds" sub/fails_test.flet
[ "$code" = 1 ] && [ "$(grep -c '^FAIL  sub/fails_test.flet › test' "$work/out.txt")" = 6 ] &&
    says "$out" "ok    sub/fails_test.flet › testStillRuns (T)" && says "$err" "error: 6 of 7 tests failed"
check "each failing test is named, the one after them still runs, the exit code is 1" $? "exit $code: $out $err"
says "$err" "error FLET2011: one and one" && says "$err" "error FLET4000: plain text" && says "$err" "error MyCode: line one" &&
    says "$err" "      line two" && says "$err" "error FLET2010: oh no" && says "$err" "error FLET2501: List index must be an Int within bounds." &&
    says "$err" "FLET4000: async boom"
check "each failure comes with its code and message" $? "$err"
says "$err" "        printed by the test" && says "$err" "        before every test" && ! says "$out$err" "quiet when it passes"
check "what a failing test printed is shown, what a passing one printed is not" $? "$err"

# A failure is told from what the test wrote itself, whatever either looks like.
cat > "$work/kinds/sub/speaks_test.flet" <<'EOF'
include std.cli as cli;

fun testSpeaks() {
    cli.eprint("note: written by the test");
    throw Error("not-a-word", "expected one\nkey: value\n\nlast line");
}
EOF
frog_test "$work/kinds" sub/speaks_test.flet
cat > "$work/speaks.want" <<'EOF'
      error not-a-word: expected one
      key: value
EOF
printf '      \n      last line\n' >> "$work/speaks.want"
cat >> "$work/speaks.want" <<'EOF'
        --> sub/speaks_test.flet:5:11
        |
      5 |     throw Error("not-a-word", "expected one\nkey: value\n\nlast line");
        |           ^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^
      printed:
        note: written by the test
error: 1 of 1 test failed
EOF
printf '%s\n' "$err" | diff "$work/speaks.want" - > "$work/speaks.diff" 2>&1 && [ "$code" = 1 ]
check "a message of several lines is whole, and what the test wrote on standard error is its own" $? "exit $code: $(cat "$work/speaks.diff")"

# A test that brings its process down, and one that never ends, hide no other test.
cat > "$work/kinds/crash_test.flet" <<'EOF'
include std.process as process;

fun testKilled() {
    print("about to stop");
    process.run("sh", ["-c", "kill -SEGV \$PPID"]);
}

fun testAfter() { }
EOF
if [ "$windows" = 0 ]; then
    frog_test "$work/kinds" crash_test.flet
    [ "$code" = 1 ] && says "$out" "FAIL  crash_test.flet › testKilled" && says "$err" "the test crashed (signal 11)" &&
        says "$err" "about to stop" && says "$out" "ok    crash_test.flet › testAfter (T)"
    check "a test that crashes is reported by name, with what it had printed, and the next one runs" $? "exit $code: $out $err"
    cat > "$work/kinds/endless_test.flet" <<'EOF'
fun testEndless() {
    var i = 0;
    while (true) { i += 1; }
}

fun testAfter() { }
EOF
    frog_test "$work/kinds" --max-seconds 1 endless_test.flet
    [ "$code" = 1 ] && says "$out" "FAIL  endless_test.flet › testEndless" && says "$err" "FLET5001: The time limit was exceeded" &&
        says "$out" "ok    endless_test.flet › testAfter (T)"
    check "a test that never ends is stopped, and the next one runs" $? "exit $code: $out $err"
fi

# ── files ──
printf 'print("only top level");\n' > "$work/kinds/sub/bare_test.flet"
frog_test "$work/kinds" sub/bare_test.flet
[ "$code" = 0 ] && says "$out" "ok    sub/bare_test.flet › (top-level code) (T)" && says "$out" "1 test passed"
check "a file that declares no test function is one test, named as its top-level code" $? "exit $code: $out $err"
printf 'fun testX() { }\nthrow "the top level fails";\n' > "$work/kinds/sub/top_test.flet"
frog_test "$work/kinds" sub/top_test.flet
[ "$code" = 1 ] && says "$out" "FAIL  sub/top_test.flet › testX" && says "$err" "the top level fails"
check "a file whose top-level code fails fails its tests" $? "exit $code: $out $err"
printf 'fun testBad() { Int x = "s"; }\n' > "$work/kinds/sub/broken_test.flet"
frog_test "$work/kinds" sub/broken_test.flet
[ "$code" = 1 ] && says "$out" "FAIL  sub/broken_test.flet does not compile" && says "$err" "FLET1215" && says "$err" "error: 1 test file does not compile or build"
check "a file that does not compile is a failure, with its diagnostics" $? "exit $code: $out $err"

# ── the name of a file is only a name ──
if [ "$windows" = 0 ]; then
    # `env` took a program whose path holds a `=` for one more variable, and ended with 0; sh ran a `$(...)` of a path.
    mkdir -p "$work/names" "$work/home=x"
    named=0
    for name in 'size=2' '$(touch RAN)a' '`touch RAN`b' 'c"d' "e'f" 'g\h' ' i j ' $'k\nl' 'é…' '-m'; do
        named=$((named + 1))
        printf 'fun testFails() { assert(1 == 2, "one is not two"); }\n' > "$work/names/${name}_test.flet"
    done
    frog_test "$work" names
    [ "$code" = 1 ] && [ "$(grep -c 'error FLET2011: one is not two' "$work/err.txt")" = "$named" ] && says "$err" "error: $named of $named tests failed" &&
        ! grep -q '^ok' "$work/out.txt" && [ -z "$(find "$work/names" "$work/home" -name RAN)" ]
    check "a failing test fails whatever the name of its file holds, and nothing in the name is run" $? "exit $code: $out $err"
    USERPROFILE="$work/home=x" frog_test "$work" "names/size=2_test.flet"
    [ "$code" = 1 ] && says "$err" "one is not two"
    check "so does one built under a folder whose name holds a =" $? "exit $code: $out $err"
    # The commands of a library are written by another file (LibEmitter.flet). CLibrary.sh tests what it exports.
    mkdir -p "$work/library"
    printf 'export fun area(width: Float, height: Float): Float { return width * height; }\n' > "$work/library/geo.flet"
    made="$work/library/\$(touch RAN)'\`touch RAN\`"
    (cd "$work/library" && "$frog" build --lib --shared geo.flet -o "$made" > "$work/library.log" 2>&1)
    [ $? = 0 ] && [ -n "$(find "$made" -name 'libgeo.*')" ] && [ -z "$(find "$work/library" "$work/home" -name RAN)" ]
    check "a C library is written into a folder of such a name" $? "$(cat "$work/library.log")"
fi

# Several frogs at once on one file: each runs the program of the text it read, to the end. The first one's slow test
# gives the others, which read the tests in another order, the time to build theirs before it goes on.
printf 'async fun testSlow() { await sleep(3s); }\n\nfun testTotal() { assert(1 == 2, "the total is wrong"); }\n\nfun testOther() { }\n' > "$work/kinds/race_test.flet"
printf 'async fun testSlow() { await sleep(3s); }\n\nfun testOther() { }\n\nfun testTotal() { assert(1 == 2, "the total is wrong"); }\n' > "$work/swapped"
for n in 1 2 3; do
    (cd "$work/kinds" && "$frog" test race_test.flet > "$work/race$n.out" 2>&1; echo "exit $?" >> "$work/race$n.out") &
    sleep 0.7
    [ "$n" != 1 ] || cp "$work/swapped" "$work/kinds/race_test.flet"
done
wait
raced=0
for n in 1 2 3; do
    grep -q '^FAIL  race_test.flet › testTotal' "$work/race$n.out" && grep -q '^ok    race_test.flet › testOther' "$work/race$n.out" &&
        grep -q '^ok    race_test.flet › testSlow' "$work/race$n.out" && grep -q '^exit 1$' "$work/race$n.out" || raced=1
done
check "frog tests at once on one file, changed between them, each give the right answer" $raced "$(cat "$work"/race?.out)"
if [ "$windows" = 0 ]; then
    left=$(find "$work/home" -name 'run-*' | wc -l | tr -d ' ')
    check "and leave no program behind" "$left" "$left folders"
fi

# ── discovery and the filter ──
mkdir -p "$work/found/a/.frog" "$work/found/bin"
[ "$windows" = 1 ] || ln -sfn .. "$work/found/a/loop"
for file in a/one_test.flet a/.frog/hidden_test.flet bin/built_test.flet two_test.flet notatest.flet; do
    printf 'fun testIn() { }\nfun testOther() { }\n' > "$work/found/$file"
done
frog_test "$work" found
[ "$code" = 0 ] && [ "$(grep -c '^ok' "$work/out.txt")" = 4 ] && says "$out" "ok    found/a/one_test.flet › testIn (T)" && says "$out" "4 tests passed"
check "frog test <folder> finds the *_test.flet files, but in hidden folders and build output, and follows no link" $? "exit $code: $out $err"
if [ "$windows" = 0 ]; then
    # The folder may itself be a link, given or stood in: with a second link that leads back, the search did not end.
    ln -sfn .. "$work/found/a/again"
    ln -sfn found "$work/linked"
    frog_test "$work" linked
    [ "$code" = 0 ] && [ "$(grep -c '^ok' "$work/out.txt")" = 4 ] && says "$out" "4 tests passed"
    check "a folder given through a link is searched the same" $? "exit $code: $out $err"
    frog_test "$work/linked"
    [ "$code" = 0 ] && says "$out" "4 tests passed"
    check "so is the current one" $? "exit $code: $out $err"
fi
frog_test "$work" found --filter Other
[ "$code" = 0 ] && [ "$(grep -c '^ok' "$work/out.txt")" = 2 ] && says "$out" "› testOther (T)" && says "$out" "2 tests passed"
check "--filter keeps the tests whose name has it" $? "exit $code: $out $err"
frog_test "$work" found --filter one_test
[ "$code" = 0 ] && [ "$(grep -c '^ok    found/a/one_test.flet' "$work/out.txt")" = 2 ] && says "$out" "2 tests passed"
check "--filter keeps the files whose path has it" $? "exit $code: $out $err"

# ── no test is no pass ──
frog_test "$work" found --filter nothingHasThisName
[ "$code" = 1 ] && says "$err" "no test ran" && ! says "$out" "passed"
check "a filter that keeps no test is a failure" $? "exit $code: $out $err"
frog_test "$work/none" .
[ "$code" = 1 ] && says "$out" "No tests found." && says "$err" "no test ran"
check "a folder with no test file is a failure" $? "exit $code: $out $err"
frog_test "$work/none" missing_test.flet
[ "$code" = 1 ] && says "$err" "missing_test.flet"
check "a test file that does not exist is a failure" $? "exit $code: $out $err"

# ── a project ──
printf 'project acme.shop {\n    include std\n    sources = "src"\n    capability fs "."\n}\n' > "$work/project/project.pad"
mkdir -p "$work/project/src/shop"
printf 'export fun price(): Int { return 3; }\n' > "$work/project/src/shop.flet"
printf 'export fun tax(): Int { return 1; }\n' > "$work/project/src/shop/tax.flet"
printf 'from the project\n' > "$work/project/data.txt"
cat > "$work/project/tests/shop_test.flet" <<'EOF'
import acme.shop.{price};
import acme.shop.tax.{tax};
include std.fs as fs;

fun testPrice() { assert(price() + tax() == 4); }

fun testReadsBesideTheManifest() { assert(fs.readText("data.txt").trim() == "from the project"); }
EOF
frog_test "$work" project
[ "$code" = 0 ] && says "$out" "ok    project/tests/shop_test.flet › testReadsBesideTheManifest (T)" && says "$out" "2 tests passed"
check "a project's test imports its modules by the project's name and runs in the project's folder" $? "exit $code: $out $err"
mkdir -p "$work/limits"
printf 'project acme.limits {\n    include std\n    capability fs "."\n}\n' > "$work/limits/project.pad"
printf 'granted\n' > "$work/limits/data.txt"
cat > "$work/limits/limits_test.flet" <<'EOF'
include std.fs as fs;

fun testReadsOutside() { print(fs.readText("../kinds/helper.flet")); }

fun testReadsInside() { assert(fs.exists("data.txt")); }
EOF
frog_test "$work" limits
[ "$code" = 1 ] && says "$out" "FAIL  limits/limits_test.flet › testReadsOutside" && says "$out" "ok    limits/limits_test.flet › testReadsInside" &&
    says "$err" "error FLET3006: '../kinds/helper.flet' is outside the folders granted to read (" && ! says "$out$err" "testHelper"
check "a test reaches the files its project.pad grants, and no other" $? "exit $code: $out $err"

# ── a module replaced in the tests of one file ──
swap=$work/swap
mkdir -p "$swap/app"
printf 'project swap {\n    include std\n}\n' > "$swap/project.pad"
cat > "$swap/mailer.flet" <<'EOF'
export record Mail { to: String }
export fun send(mail: Mail): String { return "real ${mail.to}"; }
EOF
cat > "$swap/fake_mailer.flet" <<'EOF'
export record Mail { to: String }
var kept: List<String> = [];
export fun send(mail: Mail): String { kept.add(mail.to); return "fake ${mail.to}"; }
export fun sent(): Int { return kept.length; }
EOF
# One file asks for the module by an import, one by an include, one by an include with an alias; `mailer` is a variable in
# the last one.
printf 'import mailer.{Mail, send};\nexport fun hello(to: String): String { return send(Mail(to: to)); }\n' > "$swap/app/hello.flet"
printf 'include mailer;\nexport fun again(to: String): String { return send(Mail(to: to)); }\n' > "$swap/app/again.flet"
cat > "$swap/shop.flet" <<'EOF'
import app.hello.{hello};
import app.again.{again};
include mailer as post;
class Box { fun send(x: Int): Int { return x; } }
export fun open(): String {
    var mailer = Box();
    return "${hello("a")}, ${again("b")}, ${post.send(post.Mail(to: "c"))}, ${mailer.send(1)}";
}
EOF
printf 'import shop.{open};\nprint(open());\n' > "$swap/main.flet"
cat > "$swap/fake_test.flet" <<'EOF'
// The stand-in is that of the whole program of these tests.
replace { mailer = fake_mailer }
import shop.{open};
import mailer.{Mail, send};
import fake_mailer.{sent};
fun testEveryFile() { assert(open() == "fake a, fake b, fake c, 1", open()); }
fun testItself() { assert(send(Mail(to: "d")) == "fake d" && sent() == 1, "the stand-in's own state"); }
EOF
cat > "$swap/real_test.flet" <<'EOF'
import shop.{open};
fun testReal() { assert(open() == "real a, real b, real c, 1", open()); }
EOF
# The example uses the same two module names in another project. Switch projects twice in one frog.
cp -R "$root/Examples/modular/test-double" "$work/example"
frog_test "$work" swap/fake_test.flet example/mailer_test.flet example/signup_test.flet swap/real_test.flet
[ "$code" = 0 ] && says "$out" "5 tests passed" && says "$out" "testEveryFile" && says "$out" "testReal"
check "replace { ... } at the head of a test file is for the program of its tests, and for no other test file" $? "exit $code: $out $err"
[ "$code" = 0 ] && says "$out" "testNoServer" && says "$out" "testSendsAWelcome"
check "a replacement stays in its own project when two projects have the same module names" $? "exit $code: $out $err"
ran=$(cd "$swap" && "$frog" run main.flet 2>&1 | tr -d '\r')
[ "$ran" = "real a, real b, real c, 1" ]
check "nor for the program" $? "$ran"
ran=$(cd "$work/example" && "$frog" run main.flet 2>&1 | tr -d '\r')
[ "$ran" = "ada has no mail: no mail server for ada" ]
check "the example handles the real mailer's Result outside the tests" $? "$ran"
printf 'replace{mailer=fake_mailer}\nimport shop.{open};\nfun testOpen() { print(open()); }\n' > "$swap/compact_test.flet"
ran=$(cd "$swap" && "$frog" check --no-fix compact_test.flet 2>&1)
[ "$?" = 0 ] && says "$ran" "OK compact_test.flet"
check "frog check accepts a test's replace even without a space before its brace" $? "$ran"
cat > "$swap/alias_test.flet" <<'EOF'
replace { mailer = fake_mailer }
import mailer as post;
fun testAlias() { assert(post.send(post.Mail(to: "x")) == "fake x"); }
EOF
frog_test "$work" swap/alias_test.flet
[ "$code" = 0 ] && says "$out" "testAlias"
check "import as follows a test replacement for both a type and a function" $? "exit $code: $out $err"
printf 'replace{mailer=missing}\nimport mailer.{send};\n' > "$swap/included_test.flet"
printf 'include included_test;\n' > "$swap/includes.flet"
ran=$(cd "$swap" && "$frog" check --no-fix includes.flet 2>&1)
[ "$?" = 1 ] && says "$ran" "error FLET1763: 'replace { ... }'" && says "$ran" "--> included_test.flet:1:1" &&
    [ "$(grep -c '^error FLET' <<< "$ran")" = 1 ]
check "including a test reports only the refusal of its replace header and never loads its provider" $? "$ran"
cat > "$swap/broken_test.flet" <<'EOF'
disable async;
replace {
    mailer = fake_mailer
};
import mailer.{send} from mailer;
export fun broken() { print(1) print(2); }
EOF
printf 'import broken_test.{broken};\n' > "$swap/imports_test.flet"
ran=$(cd "$swap" && "$frog" check --no-fix imports_test.flet 2>&1)
[ "$?" = 1 ] && says "$ran" "error FLET1763: 'replace { ... }'" && says "$ran" "--> broken_test.flet:2:1" &&
    [ "$(grep -c '^error FLET1101:' <<< "$ran")" = 1 ] && says "$ran" "--> broken_test.flet:6:32"
check "a test importing another test still reports a missing separator after the refused header" $? "$ran"
for command in run build; do
    ran=$(cd "$swap" && "$frog" "$command" fake_test.flet 2>&1)
    [ "$?" = 1 ] && says "$ran" "error FLET1763: 'replace { ... }' at the head of a file is for the test file"
    check "frog $command refuses a test's replacement even when the test is the entry" $? "$ran"
done
mkdir -p "$swap/child/src"
printf 'project child {\n    include std\n}\n' > "$swap/child/project.pad"
cp "$swap/app/hello.flet" "$swap/child/src/hello.flet"
printf 'replace { mailer = fake_mailer }\nimport child.src.hello.{hello};\nfun testChild() { print(hello("a")); }\n' > "$swap/child_test.flet"
ran=$(cd "$swap" && "$frog" check --no-fix child_test.flet 2>&1)
[ "$?" = 1 ] && says "$ran" "error FLET1763: 'mailer' is replaced here, but no file of the project"
check "an import inside a nested project does not use the test's replacement" $? "$ran"
printf 'replace { mailer = fake_mailer }\nimport mailer.{send} from mailer;\nfun testFrom() {}\n' > "$swap/from_test.flet"
ran=$(cd "$swap" && "$frog" check --no-fix from_test.flet 2>&1)
[ "$?" = 1 ] && says "$ran" "error FLET1763: 'mailer' is replaced here, but no file of the project"
check "an import with its own provider does not count as using the test's replacement" $? "$ran"
# refused <head of the test file> <what is said> <label>
refused() {
    printf '%s\nimport shop.{open};\nfun testOpen() { print(open()); }\n' "$1" > "$swap/bad_test.flet"
    frog_test "$swap" bad_test.flet
    [ "$code" = 1 ] && says "$out$err" "$2" && ! says "$out" "passed"
    check "$3" $? "exit $code: $out $err"
}
printf 'export record Mail { to: String }\nexport fun send(mail: Mail): Int { return 1; }\n' > "$swap/wrong_mailer.flet"
refused 'replace { mailer = wrong_mailer }' "error FLET1764: 'wrong_mailer' cannot replace 'mailer': 'send' must have the signature" "a stand-in with another signature is refused"
refused 'replace { mialer = fake_mailer }' "error FLET1763: 'mialer' is replaced here, but no file of the project that these tests reach includes it." "so is one for a module that nothing includes"
refused 'replace { mailer = fake_mailer, mailer = wrong_mailer }' "error FLET1763: Write replace { mailer = fake_mailer }: each module once" "and two for one module"
rm "$swap/bad_test.flet"
cat > "$swap/place_test.flet" <<'EOF'
replace {
    mailer = fake_mailer
}
import shop.{open};
fun testRuns() { assert(open() != ""); }
fun testFails() { assert(open() == "", "here"); }
EOF
frog_test "$swap" place_test.flet
[ "$code" = 1 ] && says "$err" "error FLET2011: here" && says "$err" "--> place_test.flet:6:19"
check "a test that fails under a replace is shown at its own line" $? "exit $code: $out $err"
rm "$swap/place_test.flet"
printf 'import shop.{open};\nreplace { mailer = fake_mailer }\nfun testOpen() { assert(open() != ""); }\n' > "$swap/late_test.flet"
frog_test "$swap" late_test.flet
[ "$code" = 1 ] && says "$err" "= help: replace { ... } goes at the head of a test file, before its imports."
check "a replace after an import is refused, and the help says where it goes" $? "exit $code: $out $err"
rm "$swap/late_test.flet"
printf 'import std.time.{sleep};\nexport fun rest(): Int { return 1; }\n' > "$swap/rest.flet"
printf 'replace { std.time = fake_mailer }\nimport rest.{rest};\nfun testRest() { assert(rest() == 1); }\n' > "$swap/time_test.flet"
frog_test "$swap" time_test.flet
[ "$code" = 1 ] && says "$err" "error FLET1764: 'fake_mailer' cannot replace 'std.time': 'std.time' has no Froglet source to compare with"
check "a module without a Froglet source is not replaced, and the error says what to do" $? "exit $code: $out $err"
rm "$swap/time_test.flet" "$swap/rest.flet"
printf 'replace { mailer = fake_mailer }\nimport shop.{open};\nprint(open());\n' > "$swap/other.flet"
ran=$(cd "$swap" && "$frog" check other.flet 2>&1)
says "$ran" "error FLET1763: 'replace { ... }' at the head of a file is for the test file"
check "a file that is no test replaces nothing" $? "$ran"
printf 'project swap {\n    include std\n    replace { mailer = fake_mailer }\n}\n' > "$swap/project.pad"
printf 'replace { mailer = mailer }\nimport shop.{open};\nfun testReal() { assert(open() == "real a, real b, real c, 1", open()); }\n' > "$swap/real_test.flet"
frog_test "$work" swap/real_test.flet
[ "$code" = 0 ] && says "$out" "1 test passed"
check "a test file's replace wins over the project's" $? "exit $code: $out $err"

echo "$passed of $total checks pass"
[ "$passed" = "$total" ]
