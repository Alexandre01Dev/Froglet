#!/usr/bin/env bash
# Proves Flint (Packages/flint: opt-in validation profiles) in the frog written in Froglet against the C# frog, the
# reference: for each validation rule and each forbidden syntax, a small project that breaks it and one that keeps it;
# the diagnostics of both frogs (code, file, line, column, message) must be the same, and so must success or failure.
# Also: a project that installs a profile without enabling it, and one without Flint, are unaffected; configuration
# errors (FLET1743, FLET1601); an imported module is checked, a generated one is not; Packages/flint's own descriptor
# (flint.strict, flint.safe); and `frog run`, `build` and `test`, which compile as `check` does.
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
        /^  --> / && head != "" {
            place = substr($0, 7); n = split(place, parts, "/"); place = parts[n]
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
fun read(): Result<Int, Error> { return Ok(1); }
read();
EOF
run_ flint-strict-break fail
flint_ flint-safe-break flint.safe <<'EOF'
fun dynamic(x) { print(x); }
dynamic(1);
fun read(): Result<Int, Error> { return Ok(1); }
read();
EOF
run_ flint-safe-break fail
flint_ flint-safe-keep flint.safe <<'EOF'
Int count = 0;
var other: Int = 1;
fun total(a: Int, b: Int): Int { return a + b; }
print(total(count, other));
EOF
run_ flint-safe-keep pass

# ---- run, build and test compile as check does ----
run_ explicit-types-break fail run
run_ explicit-types-break fail build
cp "$work/cases/explicit-types-break/main.flet" "$work/cases/explicit-types-break/main_test.flet"
run_ explicit-types-break fail test main_test.flet
run_ explicit-types-keep pass run

echo "$passed of $total cases passed"
[ "$passed" = "$total" ]
