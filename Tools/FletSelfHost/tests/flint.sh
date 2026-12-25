#!/usr/bin/env bash
# Proves Flint (Packages/flint: opt-in validation profiles) in the frog written in Froglet against the C# frog, the
# reference: for each validation rule and each forbidden syntax, a small project that breaks it and one that keeps it;
# the diagnostics of both frogs (code, file, line, column, message) must be the same, and so must success or failure.
# Also: a project that installs a profile without enabling it, and one without Flint, are unaffected; configuration
# errors (FLET1743, FLET1601); an imported module is checked, a generated one is not; Packages/flint's own descriptor
# (flint.strict, flint.safe); and `frog run`, `build` and `test`, which compile as `check` does. What the frog written
# in Froglet does better than the frozen C# one is held to the diagnostics written with its cases (only_).
#
#   Tools/FletSelfHost/tests/flint.sh <native frog> <C# frog> <work folder>
#
# <native frog>: a frog built from Tools/FrogCliSelfHost (selfcompile.sh's frog-next). <C# frog>: Tools/FrogCli's.
# Cases come from Tests/Froglet.Tests/FlintTests.cs where it has them. One line per case (`ok` or `FAIL`, with the first
# difference), then `N of M cases passed`; exit 0 when all do.
set -u
here=$(cd "$(dirname "$0")" && pwd)
root=$(cd "$here/../../.." && pwd)
usage="usage: flint.sh <native frog> <C# frog> <work folder>"
nat=${1:?$usage}
cs=${2:?$usage}
work=${3:?$usage}
nat=$(cd "$(dirname "$nat")" && pwd)/$(basename "$nat")
cs=$(cd "$(dirname "$cs")" && pwd)/$(basename "$cs")
mkdir -p "$work/home" "$work/cases"; work=$(cd "$work" && pwd)
export FROG_REPO_ROOT=$root HOME=$work/home USERPROFILE=$work/home
passed=0; total=0

# The diagnostics of a frog's output, one sorted line each: `<file name>:<line>:<column> <code>: <message>`.
diagnostics() {
    awk '
        /^(error|warning) [A-Z]+[0-9]+: / { head = $0; sub(/^(error|warning) /, "", head); next }
        /^ +--> / && head != "" {
            place = $0; sub(/^ +--> /, "", place); n = split(place, parts, "/"); place = parts[n]
            print place " " head; head = ""
        }' "$1" | sort
}

# case_ <name> <rules> <forbidden syntax> <on|off>: a project whose rules.json declares the feature test.strict with
# these JSON lists, enabled by its project.pad when on. main.flet is read from stdin.
case_() {
    dir=$work/cases/$1
    mkdir -p "$dir"
    printf '{"schemaVersion": 1, "id": "test.flint", "version": "0.1.0", "features": [{"name": "test.strict", "validationRules": %s, "forbiddenSyntax": %s}]}\n' "$2" "$3" > "$dir/rules.json"
    features=""
    [ "$4" = on ] && features='features { test.strict = [declarative] }\n'
    printf "project test {\ninclude std\nextensions = [\"rules.json\"]\n${features}}\n" > "$dir/project.pad"
    cat > "$dir/main.flet"
}

module_() { # module_ <case name>: module.flet of a case, from stdin.
    cat > "$work/cases/$1/module.flet"
}

# run_ <name> <want: pass|fail> [<command> [<file>]]: both frogs on the case, compared.
run_() {
    name=$1; want=$2; command=${3:-check}; file=${4:-main.flet}
    dir=$work/cases/$name
    total=$((total + 1))
    out=$work/$name.$command
    before=""; after=""
    [ "$command" = build ] && before="--target web" && after="-o $work/out-$name"
    (cd "$dir" && timeout 300 "$cs" $command $before $file $after > "$out.cs" 2>&1); cs_status=$?
    (cd "$dir" && timeout 300 "$nat" $command $before $file $after > "$out.nat" 2>&1); nat_status=$?
    diagnostics "$out.cs" > "$out.cs.diag"
    diagnostics "$out.nat" > "$out.nat.diag"
    cs_ok=pass; [ $cs_status -ne 0 ] && cs_ok=fail
    nat_ok=pass; [ $nat_status -ne 0 ] && nat_ok=fail
    count=$(wc -l < "$out.cs.diag")
    if ! diff "$out.cs.diag" "$out.nat.diag" > "$out.diff" 2>&1; then
        echo "FAIL $name ($command): $(grep '^[<>]' "$out.diff" | head -2 | tr '\n' ' ')"
    elif [ "$cs_ok" != "$nat_ok" ]; then
        echo "FAIL $name ($command): C# frog ${cs_ok}s (exit $cs_status), native frog ${nat_ok}s (exit $nat_status)"
    elif [ "$cs_ok" != "$want" ]; then
        echo "FAIL $name ($command): both frogs ${cs_ok}, the case wants ${want}"
    else
        passed=$((passed + 1))
        echo "ok   $name ($command, $want, $count diagnostic(s))"
    fi
}

# only_ <name>: the native frog alone on the case; the diagnostics it must give, sorted, are read from stdin.
only_() {
    total=$((total + 1))
    out=$work/$1.only
    cat > "$out.want"
    (cd "$work/cases/$1" && timeout 300 "$nat" check main.flet > "$out.nat" 2>&1); status=$?
    diagnostics "$out.nat" > "$out.diag"
    want=0; [ -s "$out.want" ] && want=1
    if ! diff "$out.want" "$out.diag" > "$out.diff" 2>&1; then
        echo "FAIL $1 (native frog): $(grep '^[<>]' "$out.diff" | head -3 | tr '\n' ' ')"
    elif [ $status -ne $want ]; then
        echo "FAIL $1 (native frog): exit $status, the case wants $want"
    else
        passed=$((passed + 1))
        echo "ok   $1 (native frog, $(wc -l < "$out.diag" | tr -d ' ') diagnostic(s))"
    fi
}

module_used_unused='export fun used(): Int { return 1; }
export fun unused(): Int { return 2; }'

# ---- validation rules ----
case_ explicit-types-break '["explicit-types"]' '[]' on <<'EOF'
var value = 1;
fun run(x) { print(x); }
run(value);
EOF
run_ explicit-types-break fail
case_ explicit-types-keep '["explicit-types"]' '[]' on <<'EOF'
var value: Int = 1;
fun run(x: Int): Void { print(x); }
run(value);
EOF
run_ explicit-types-keep pass

case_ no-any-break '["no-any"]' '[]' on <<'EOF'
fun dynamic(x) { print(x); }
dynamic(1);
var d: Any = 1;
var m: Map = {};
var l: List = [];
print(d);
EOF
run_ no-any-break fail
case_ no-any-keep '["no-any"]' '[]' on <<'EOF'
fun show(x: Int): Void { print(x); }
show(1);
var m: Map<String, Int> = {"a": 1};
print(m["a"]);
EOF
run_ no-any-keep pass

case_ explicit-mutability-break '["explicit-mutability"]' '[]' on <<'EOF'
Int value = 1;
print(value);
EOF
run_ explicit-mutability-break fail
case_ explicit-mutability-keep '["explicit-mutability"]' '[]' on <<'EOF'
var value: Int = 1;
const limit: Int = 2;
print(value + limit);
EOF
run_ explicit-mutability-keep pass

case_ no-ref-break '["no-ref"]' '[]' on <<'EOF'
fun bump(ref x: Int): Void { x += 1; }
var n: Int = 1;
bump(ref n);
print(n);
EOF
run_ no-ref-break fail
case_ no-ref-keep '["no-ref"]' '[]' on <<'EOF'
fun bumped(x: Int): Int { return x + 1; }
var n: Int = 1;
n = bumped(n);
print(n);
EOF
run_ no-ref-keep pass

case_ unused-imports-break '["unused-imports"]' '[]' on <<'EOF'
import module.{used, unused}; print(used());
EOF
module_ unused-imports-break <<< "$module_used_unused"
run_ unused-imports-break fail
case_ unused-imports-keep '["unused-imports"]' '[]' on <<'EOF'
import module.{used}; print(used());
EOF
module_ unused-imports-keep <<< "$module_used_unused"
run_ unused-imports-keep pass

case_ must-use-result-break '["must-use-result"]' '[]' on <<'EOF'
fun read(): Result<Int, Error> { return Ok(1); }
read();
EOF
run_ must-use-result-break fail
case_ must-use-result-keep '["must-use-result"]' '[]' on <<'EOF'
fun read(): Result<Int, Error> { return Ok(1); }
var result: Result<Int, Error> = read();
EOF
run_ must-use-result-keep pass

case_ no-implicit-numeric-conversions-break '["no-implicit-numeric-conversions"]' '[]' on <<'EOF'
var value: Float = 1;
fun take(x: Float): Void {}
take(1);
EOF
run_ no-implicit-numeric-conversions-break fail
case_ no-implicit-numeric-conversions-keep '["no-implicit-numeric-conversions"]' '[]' on <<'EOF'
var value: Float = Float(1);
fun take(x: Float): Void {}
take(Float(1));
EOF
run_ no-implicit-numeric-conversions-keep pass

# ---- forbidden syntax ----
case_ class-break '[]' '["class"]' on <<'EOF'
class Point {
    var x: Int = 0;
}
print(Point().x);
EOF
run_ class-break fail
case_ class-keep '[]' '["class"]' on <<'EOF'
record Point { x: Int }
print(Point(x: 1).x);
EOF
run_ class-keep pass

case_ inheritance-break '[]' '["inheritance"]' on <<'EOF'
class Base {}
class Derived extends Base {}
print("ok");
EOF
run_ inheritance-break fail
case_ inheritance-keep '[]' '["inheritance"]' on <<'EOF'
class Base {}
class Other {}
print("ok");
EOF
run_ inheritance-keep pass

case_ async-break '[]' '["async"]' on <<'EOF'
async fun load(): Int { return 1; }
print("ok");
EOF
run_ async-break fail
case_ async-keep '[]' '["async"]' on <<'EOF'
fun load(): Int { return 1; }
print(load());
EOF
run_ async-keep pass

case_ throw-break '[]' '["throw"]' on <<'EOF'
fun fail(): Void { throw Error("no"); }
print("ok");
EOF
run_ throw-break fail
case_ throw-keep '[]' '["throw"]' on <<'EOF'
fun fail(): Result<Int, Error> { return Err(Error("no")); }
var r: Result<Int, Error> = fail();
print("ok");
EOF
run_ throw-keep pass

case_ try-break '[]' '["try"]' on <<'EOF'
try { print(1); } catch (e: Error) { print(2); }
EOF
run_ try-break fail
case_ try-keep '[]' '["try"]' on <<'EOF'
print(1);
EOF
run_ try-keep pass

case_ lambda-break '[]' '["lambda"]' on <<'EOF'
var double = fun(x: Int): Int { return x * 2; };
var values: List<Int> = [1, 2].map(x -> x + 1);
print(double(2));
EOF
run_ lambda-break fail
case_ lambda-keep '[]' '["lambda"]' on <<'EOF'
fun double(x: Int): Int { return x * 2; }
print(double(2));
EOF
run_ lambda-keep pass

case_ wildcard-import-break '[]' '["wildcard-import"]' on <<'EOF'
import module.*;
print(used());
EOF
module_ wildcard-import-break <<< "$module_used_unused"
run_ wildcard-import-break fail
case_ wildcard-import-keep '[]' '["wildcard-import"]' on <<'EOF'
import module.{used};
print(used());
EOF
module_ wildcard-import-keep <<< "$module_used_unused"
run_ wildcard-import-keep pass

case_ type-first-declaration-break '[]' '["type-first-declaration"]' on <<'EOF'
Int value = 1;
print(value);
EOF
run_ type-first-declaration-break fail
case_ type-first-declaration-keep '[]' '["type-first-declaration"]' on <<'EOF'
var value: Int = 1;
print(value);
EOF
run_ type-first-declaration-keep pass

case_ name-first-declaration-break '[]' '["name-first-declaration"]' on <<'EOF'
var value: Int = 1;
print(value);
EOF
run_ name-first-declaration-break fail
case_ name-first-declaration-keep '[]' '["name-first-declaration"]' on <<'EOF'
Int value = 1;
print(value);
EOF
run_ name-first-declaration-keep pass

case_ nullable-loop-break '[]' '["nullable-loop"]' on <<'EOF'
var values: List<Int>? = null; for (value in values?) { print(value); }
EOF
run_ nullable-loop-break fail
case_ nullable-loop-keep '[]' '["nullable-loop"]' on <<'EOF'
var values: List<Int>? = [1];
if (values != null) {
    for (value in values) { print(value); }
}
EOF
run_ nullable-loop-keep pass

case_ safe-access-break '[]' '["safe-access"]' on <<'EOF'
var name: String? = null;
var length: Int? = name?.length;
var names: List<String>? = null;
var first: String? = names?[0];
EOF
run_ safe-access-break fail
case_ safe-access-keep '[]' '["safe-access"]' on <<'EOF'
var name: String? = "a";
if (name != null) { print(name.length); }
EOF
run_ safe-access-keep pass

case_ cast-break '[]' '["cast"]' on <<'EOF'
var value: Any = 1;
var n: Int = value as Int;
print(n);
EOF
run_ cast-break fail
case_ cast-keep '[]' '["cast"]' on <<'EOF'
var value: Int = 1;
print(value);
EOF
run_ cast-keep pass

# FlintTests.FatArrowLambdaAliasIsRejectedOnlyWhenForbidden: each alias, refused where forbidden, kept where not.
i=0
while IFS= read -r source; do
    i=$((i + 1))
    printf '%s\n' "$source" | case_ "fat-arrow-lambda-break-$i" '[]' '["fat-arrow-lambda"]' on
    run_ "fat-arrow-lambda-break-$i" fail
    printf '%s\n' "$source" | case_ "fat-arrow-lambda-allowed-$i" '[]' '[]' on
    run_ "fat-arrow-lambda-allowed-$i" pass
done <<'EOF'
var twice = x => x * 2;
var add = (a: Int, b: Int) => a + b;
var zero = () => 0;
var inc = fun(x: Int) => x + 1;
var make = fun() => {"a": 1};
EOF
# FlintTests.ThinArrowLambdasAndMatchArmsPassTheFatArrowRule.
case_ fat-arrow-lambda-keep '[]' '["fat-arrow-lambda"]' on <<'EOF'
var values: List<Int> = [1, 2, 3, 4];
var total: Int = values.filter(s -> s > 1).map((s: Int) -> s * 10).sum();
var block = fun(x: Int) -> { var t = x * 2; t > 3 };
var label: String = match (total) {
    90 => "ninety",
    _ => "other",
};
print(label);
EOF
run_ fat-arrow-lambda-keep pass

# ---- unaffected projects ----
# FlintTests.InstallationDoesNotEnableRulesAndExplicitActivationDoes: installed, not enabled.
case_ installed-not-enabled '["explicit-types", "no-any"]' '["class", "lambda", "fat-arrow-lambda"]' off <<'EOF'
var value = 1;
fun run(x) { print(x); }
run(value);
var twice = x => x * 2;
EOF
run_ installed-not-enabled pass
case_ enabled-same-source '["explicit-types", "no-any"]' '[]' on < "$work/cases/installed-not-enabled/main.flet"
run_ enabled-same-source fail
mkdir -p "$work/cases/no-flint"
printf 'project test {\ninclude std\n}\n' > "$work/cases/no-flint/project.pad"
cp "$work/cases/installed-not-enabled/main.flet" "$work/cases/no-flint/main.flet"
run_ no-flint pass

# ---- FlintTests' other cases ----
case_ combined '["explicit-types", "no-any", "explicit-mutability", "no-ref"]' '["type-first-declaration"]' on <<'EOF'
Any dynamic = 1; Int value = 1; ref Int alias = value; fun run(x) {}
EOF
run_ combined fail
case_ imported-module-checked '["explicit-types"]' '[]' on <<'EOF'
import module.{used}; print(used(1));
EOF
module_ imported-module-checked <<'EOF'
export fun used(x) { return x; }
EOF
run_ imported-module-checked fail
case_ generated-not-checked '["explicit-types"]' '[]' on <<'EOF'
include std.trace as trace;
trace.measure("work", fun(): Void {});
EOF
run_ generated-not-checked pass
case_ graph-failure '["explicit-types"]' '[]' on <<'EOF'
include std.trace as trace;
trace.measure("work", fun(): Void {});
import missing.{work};
EOF
run_ graph-failure fail
case_ null-map '["explicit-types", "no-any", "explicit-mutability", "no-ref", "must-use-result", "no-implicit-numeric-conversions"]' '[]' on <<'EOF'
var calls: Int = 0;
fun greet(): String {
    calls += 1;
    return "hello";
}
fun fill(map: Map<String, String>?): Void {
    if (map != null) {
        map["world"] = map.get("world") ?? greet();
    }
}
fill(null);
var values: Map<String, String> = Map<String, String>();
fill(values);
fill(values);
print(calls);
EOF
run_ null-map pass

# ---- configuration errors ----
case_ unknown-rule '["not-a-rule"]' '["class"]' on < /dev/null
run_ unknown-rule fail
case_ unknown-syntax '["no-any"]' '["not-a-syntax"]' on < /dev/null
run_ unknown-syntax fail
case_ missing-feature '[]' '[]' on < /dev/null
printf 'project test {\ninclude std\nextensions = ["rules.json"]\nfeatures { test.missing = [declarative] }\n}\n' > "$work/cases/missing-feature/project.pad"
run_ missing-feature fail

# ---- Packages/flint's descriptor, as its README enables it ----
flint_() { # flint_ <name> <feature>: main.flet from stdin.
    dir=$work/cases/$1
    mkdir -p "$dir/flint"
    cp "$root/Packages/flint/froglet-package.json" "$dir/flint/froglet-package.json"
    printf 'project test {\n    include std\n    extensions = ["flint/froglet-package.json"]\n    features { %s = [declarative] }\n}\n' "$2" > "$dir/project.pad"
    cat > "$dir/main.flet"
}
flint_ flint-strict-readme flint.strict <<'EOF'
var count: Int = 0;
fun increment(value: Int): Int {
    return value + 1;
}
count = increment(count);
EOF
run_ flint-strict-readme pass
flint_ flint-strict-break flint.strict <<'EOF'
Int count = 0;
var values: List<Int>? = null;
for (value in values?) { print(value); }
var twice = x => x * 2;
var half: Float = 1;
fun read(kept: Result<Int, Error>): Result<Int, Error> { return kept; }
fun forget(kept: Result<Int, Error>): Void { read(kept); }
EOF
run_ flint-strict-break fail
flint_ flint-safe-break flint.safe <<'EOF'
fun dynamic(x) { print(x); }
dynamic(1);
fun read(kept: Result<Int, Error>): Result<Int, Error> { return kept; }
fun forget(kept: Result<Int, Error>): Void { read(kept); }
EOF
run_ flint-safe-break fail
flint_ flint-safe-keep flint.safe <<'EOF'
Int count = 0;
var other: Int = 1;
fun total(a: Int, b: Int): Int { return a + b; }
print(total(count, other));
EOF
run_ flint-safe-keep pass

# ---- what an expression alone does not say of its type is read from the type expected of it ----
flint_ no-any-known flint.safe <<'EOF'
record User { name: String, last: Result<Int, String> }
record Pair<A, B> { a: A, b: B }
enum Opt<T> { Some(T), None }
class Store {
    var last: Result<Int, String>?;
    fun put(row: Result<Int, String>): Void { this.last = row; }
}
fun read(n: Int): Result<Int, String> {
    if (n > 0) {
        return Ok(n);
    }
    return Err("no");
}
fun take(r: Result<Int, String>): Int {
    return match (r) { Ok(v) => v, Err(e) => 0 };
}
async fun later(n: Int): Result<Int, String> {
    if (n > 1) { return Err("late"); }
    return Ok(n);
}
var a: Result<Int, String> = Ok(1);
a = Err("x");
print(take(Ok(3)), take(Err("e")), take(a), take(read(1)));
var list: List<Int> = [];
var map: Map<String, Int> = {};
var results: List<Result<Int, String>> = [Ok(1), Err("n")];
var named: Map<String, Result<Int, String>> = {"a": Ok(1), "b": Err("n")};
results.add(Ok(4));
results.add((Err("x")));
results[0] = Err("y");
named["c"] = Ok(4);
fun count(xs: List<Int> = []): Int { return xs.length; }
print(count([]), count());
fun pick(n: Int): Result<Int, String> {
    return if (n > 0) Ok(n) else (Err("no"));
}
fun chosen(n: Int): Result<Int, String> {
    return match (n) { 1 => Ok(n), _ => Err("no") };
}
fun deep(n: Int): Result<List<Int>, String>? {
    return if (n > 0) (match (n) { 1 => Ok([]), _ => Err("no") }) else null;
}
print(deep(1) == null, chosen(1), pick(1));
var next: fun(Int): Int = (x: Int) -> x + 1;
var store: Store = Store();
store.put(Ok(3));
var user: User = User(name: "a", last: Ok(1));
var box: Result<Result<Int, String>, String> = Ok(Err("inner"));
var pair: Pair<Int, Result<Int, String>> = Pair(a: 1, b: Ok(1));
var some: Opt<Result<Int, String>> = Opt.Some(Ok(1));
// Nothing says the type of the other half: only the known one is checked.
var alone = Ok(1);
var both = [Ok(1), Ok(2)];
EOF
only_ no-any-known < /dev/null
flint_ no-any-real flint.safe <<'EOF'
record Pair<A, B> { a: A, b: B }
fun real(x: Any): Result<Int, String> { return Ok(x); }
fun half(e: Error): Result<Any, Error> { return Err(e); }
var x = 1;
var failed: Result<Int, String> = Err(x);
var raw = [];
var map = {};
var mixed = [1, "a"];
var inner: List<Int> = [x];
var many: List<Result<Int, String>> = [Ok(x)];
var pick: Result<Int, String> = if (1 > 2) Ok(x) else Err("a");
print(half(Error("a")));
var pair: Pair<Int, Result<Int, String>> = Pair(a: 1, b: Ok(x));
var next: fun(Int): Int = v -> v;
EOF
unknown() { echo "main.flet:$1 FLINT1002: Expression type '$2' contains Any; this profile requires a statically known type."; }
{
    for at in 2:13 3:28; do echo "main.flet:$at FLINT1002: Any and untyped collections are forbidden by this profile."; done
    unknown 2:48 'Result<Any, String>'; unknown 2:51 Any
    unknown 3:49 'Result<Any, Error>'
    unknown 5:35 'Result<Int, Any>'; unknown 5:39 Any
    unknown 6:11 'List<Any>'; unknown 7:11 'Map<Any, Any>'; unknown 8:13 'List<Any>'
    unknown 9:24 'List<Any>'; unknown 9:25 Any
    unknown 10:39 'List<Result<Any, String>>'; unknown 10:40 'Result<Any, String>'; unknown 10:43 Any
    unknown 11:44 'Result<Any, String>'; unknown 11:47 Any
    unknown 12:7 'Result<Any, Error>'
    unknown 13:44 'Pair<Int, Result<Any, Any>>'; unknown 13:58 'Result<Any, String>'; unknown 13:61 Any
    unknown 14:27 Any; unknown 14:32 Any
} | sort | only_ no-any-real

# ---- a Result is thrown away in more places than a call that is a statement, and an assignment is none of them ----
case_ must-use-result-everywhere '["must-use-result"]' '[]' on <<'EOF'
fun save(): Result<Int, String> { return Ok(1); }
fun maybe(): Result<Int, String>? { return null; }
async fun load(): Result<Int, String> { return Ok(1); }
fun row(x: Int): Result<Int, String> { return Ok(x); }
fun each(f: fun(Int): Void): Void { f(1); }
class Store {
    fun save(): Result<Int, String> { return Ok(1); }
    fun all(): Void { this.save(); }
}
var store: Store = Store();
store.save();
maybe();
load();
async fun run(): Void {
    await load();
    (await load());
    for (i in 0..2) { await load(); }
    if (true) await load() else save();
    match (await load()) { Ok(v) => save(), Err(e) => { save(); } }
    try { await load(); } finally { save(); }
    load();
}
for (i in 0..2) { save(); }
match (1) { 1 => save(), _ => { save(); } }
if (true) save() else save();
fun later(): Void { defer save(); }
[1, 2].forEach(x -> save());
[1, 2].map(x -> x + 1).forEach(row);
[1, 2].forEach(x -> {
    if (x == 1) { return; }
    save();
});
each(x -> save());
each(x -> { save(); });
var typed: fun(): Void = () -> save();
var held: fun(): Void = fun(): Void { save(); };
EOF
{
    for at in 8:23 11:1 12:1 15:5 16:5 17:23 18:5 19:37 19:57 20:11 20:37 23:19 24:18 24:33 25:1 26:27 27:21 28:32 31:5 33:11 34:13 35:32 36:39; do
        echo "main.flet:$at FLINT1006: A Result must be handled or propagated, not discarded."
    done
    for at in 13:1 21:5; do echo "main.flet:$at FLINT1006: The Result of this Future must be awaited, then handled or propagated, not discarded."; done
} | sort | only_ must-use-result-everywhere
case_ must-use-result-read '["must-use-result"]' '[]' on <<'EOF'
fun save(): Result<Int, String> { return Ok(1); }
async fun load(): Result<Int, String> { return Ok(1); }
class Store {
    var last: Result<Int, String>?;
    fun keep(): Void { this.last = save(); }
}
var last: Result<Int, String> = save();
last = save();
(last = save());
var all: List<Result<Int, String>> = [1, 2].map(x -> save());
all[0] = save();
((all[0] = save()));
fun pass(): Result<Int, String> {
    save()?;
    return save();
}
async fun run(): Void {
    last = await load();
    var kept = await load();
}
// Ignored on purpose.
var _ = save();
_ = save();
load().detach();
fun later(): Void {
    defer match (save()) { Ok(v) => null, Err(e) => null };
    [1, 2].forEach(x -> { var _ = save(); });
}
// The value of a lambda is its caller's to read.
var short: fun(): Result<Int, String> = () -> save();
EOF
only_ must-use-result-read < /dev/null

# ---- run, build and test compile as check does ----
run_ explicit-types-break fail run
run_ explicit-types-break fail build
cp "$work/cases/explicit-types-break/main.flet" "$work/cases/explicit-types-break/main_test.flet"
run_ explicit-types-break fail test main_test.flet
run_ explicit-types-keep pass run

echo "$passed of $total cases passed"
[ "$passed" = "$total" ]
