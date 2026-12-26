#!/usr/bin/env bash
# EnumReturns.sh <native frog> <scratch folder>
set -euo pipefail
frog=$1
work=$(mktemp -d "$2/enum-returns.XXXXXX")
export HOME="$work" USERPROFILE="$work" FROG_CHECK_KINDS=0
cat > "$work/tags.flet" <<'FLET'
Int calls = 0;
fun read(n: Int): Result<Int, String> {
    calls += 1;
    if (n < 0) { return Err("bad ${n}"); }
    return Ok(n + 1);
}
fun total(a: Int, b: Int): Result<Int, String> {
    var x = read(a)?;
    var y = read(b)?;
    return Ok(x + y);
}
fun show(a: Int, b: Int) {
    match (total(a, b)) {
        Err(text) => { print(text, calls); },
        Ok(n) => { print(n, calls); }
    }
}
// The same runtime enum, with a different tag for each arm.
fun other(ok: Bool): Result<String, Bool> {
    if (ok) { return Ok("kept"); }
    return Err(false);
}
fun reverse(ok: Bool) {
    match (other(ok)) { Ok(s) => { print(s); }, Err(b) => { print(b); } }
}
// Unlike the match above, ? consumes the original. The result may escape.
fun decorate(ok: Bool): Result<String, Bool> {
    var s = other(ok)?;
    return Ok(s + "!");
}
fun decorated(ok: Bool) {
    match (decorate(ok)) { Ok(s) => { print(s); }, Err(b) => { print(b); } }
}
enum Sample { Label(String), Count(Int) }
fun sample(n: Int): Sample {
    if (n == 0) { return Sample.Label("none"); }
    return Sample.Count(n);
}
fun describe(n: Int) {
    match (sample(n)) { Sample.Label(s) => { print(s); }, Sample.Count(k) => { print(k); } }
}
// Two different payloads of the same variant must keep their actual tags.
fun mixed(n: Int): Result<Any, String> {
    if (n == 0) { return Err("zero"); }
    if (n < 0) { return Ok("negative"); }
    return Ok(n);
}
// The return value also has a path around the last constructor.
fun joined(n: Int): Result<Any, String> {
    if (n == 0) { return Err("empty"); }
    Any word = "many";
    Any count = n;
    return if (n > 1) Ok(word) else Ok(count);
}
fun loose(r: Result<Any, String>) {
    match (r) { Ok(x) => { print(x); }, Err(s) => { print(s); } }
}
fun shared(items: List<Int>): Result<List<Int>, String> {
    if (items.length == 0) { return Err("empty"); }
    return Ok(items);
}
fun mutate(items: List<Int>) {
    match (shared(items)) { Ok(xs) => { xs[0] += 5; }, Err(s) => { print(s); } }
}
// Propagating either literal still leaves the module holding the String.
fun source(n: Int): Result<Int, String> {
    if (n < 0) { return Err("low"); }
    if (n > 9) { return Err("high"); }
    return Ok(n);
}
fun forward(n: Int): Result<Int, String> {
    var value = source(n)?;
    return Ok(value * 3);
}
fun display(n: Int) {
    match (forward(n)) {
        Ok(x) => { print(x); },
        Err(s) => { print(s, s.length); }
    }
}
// One computed String disqualifies borrowing, even if its tag agrees.
fun different(n: Int): Result<Int, String> {
    if (n < 0) { return Err("low"); }
    if (n > 9) { return Err("high ${n}"); }
    return Ok(n);
}
fun keep(n: Int): String {
    match (different(n)) {
        Ok(x) => { return "ok"; },
        Err(s) => { return s; }
    }
}
fun nullable(yes: Bool): Result<Any?, String> {
    Any? missing = null;
    if (yes) { return Ok(missing); }
    return Err("absent");
}
fun maybe(yes: Bool) {
    match (nullable(yes)) { Ok(x) => { print(x == null); }, Err(s) => { print(s); } }
}
// An Int or Bool in the first arm must not suppress the argument check
// or the status check. The producer can fail before it builds either arm.
fun guarded(n: Int, unused: Int): Result<Int, String> {
    if (n < 0) { return Err("negative"); }
    return Ok(42 / n);
}
fun boolArm(n: Int, unused: Int): Result<Bool, String> {
    if (n < 0) { return Err("negative"); }
    return Ok(n == 0);
}
Any wrong = "wrong";
try { guarded(1, wrong); } catch (e: Error) { print(e.code); }
try { boolArm(1, wrong); } catch (e: Error) { print(e.code); }
try { guarded(0, 7); } catch (e: Error) { print(e.code); }
show(2, 4);
show(-7, 9);
show(3, -2);
try { show(9223372036854775807, 0); } catch (e: Error) { print(e.code, calls); }
try { show(9223372036854775806, 0); } catch (e: Error) { print(e.code, calls); }
reverse(true);
reverse(false);
decorated(true);
decorated(false);
reverse(true);
describe(0);
describe(42);
for (i in [-1, 0, 1, 2]) { loose(mixed(i)); loose(joined(i)); }
List<Int> items = [7];
mutate(items);
print(items[0]);
display(-2);
display(4);
display(11);
print(keep(17), keep(-3), keep(4));
maybe(true);
maybe(false);
FLET
cat > "$work/expected" <<'EXPECTED'
FLET2005
FLET2005
FLET2002
8 2
bad -7 3
bad -2 5
FLET2003 6
FLET2003 8
kept
false
kept!
false
kept
none
42
negative
-1
zero
empty
1
1
2
many
12
low 3
12
high 4
high 17 low ok
true
absent
EXPECTED
for chunks in 128 3; do
    FROG_CHECK_NATIVE_MODULE=1 "$frog" build --native --release --no-cache --keep-ir --chunks "$chunks" "$work/tags.flet" -o "$work/program"
    if [ "$chunks" = 128 ]; then
        # Both propagation and matching derive the payload tag. Only the
        # literal arm can dispense with a counted String local. Mixed, joined,
        # nullable and shared values must still read their actual tag.
        awk '
            /^define / { pair = stored = prints = 0 }
            /select i1 .*i64 2, i64 6$/ { pair++ }
            /select i1 .*i64 6, i64 1$/ { reversed++ }
            /select i1 .*i64 6, i64 2$/ { custom++ }
            /load i64, ptr %rest/ { actual++ }
            /call void @fl_drop_some/ { stored++ }
            /call void @fletllvm_native_std_print/ { prints++ }
            /^}/ && pair == 2 { propagate++ }
            /^}/ && pair == 1 && prints && stored { owned++ }
            /^}/ && pair == 1 && prints && !stored { borrowed++ }
            END {
                if (!propagate || !owned || !borrowed || !reversed || !custom || actual < 4) {
                    print "Missing enum return optimization or fallback:", propagate+0, owned+0, borrowed+0, reversed+0, custom+0, actual+0
                    exit 1
                }
            }
        ' "$work"/.frog/cache/selfhost-rt/work_tags-*/module.ll
    fi
    FROGLET_GC_THRESHOLD=1 FROGLET_POOL_CAPACITY=1 FROGLET_LEAK_REPORT=1 "$work/program" > "$work/got" 2> "$work/err"
    diff -u "$work/expected" "$work/got"
    test ! -s "$work/err" || { cat "$work/err" >&2; exit 1; }
    for setting in FROGLET_MEMORY_QUOTA=16777216 FROGLET_FAIL_ALLOC_AT=1000000; do
        env "$setting" "$work/program" > "$work/got"
        diff -u "$work/expected" "$work/got"
    done
    for setting in FROGLET_MEMORY_QUOTA=1024 FROGLET_FAIL_ALLOC_AT=10; do
        if env "$setting" "$work/program" > "$work/failure" 2>&1; then
            echo "Expected allocation failure with $setting" >&2
            exit 1
        fi
        grep -q FLET9030 "$work/failure"
    done
done
echo "ok   enum returns, propagation, effects, overflow, mixed payloads and aliases"
