#!/usr/bin/env bash
# RecordTransfers.sh <native frog> <scratch folder>
set -euo pipefail
frog=$1
work=$(mktemp -d "$2/record-transfers.XXXXXX")
export HOME="$work" USERPROFILE="$work" FROG_CHECK_KINDS=0
cat > "$work/records.flet" <<'FLET'
include std.memory as memory;
record Branch { mass: Int, low: Branch?, high: Branch? }

fun make(n: Int): Branch {
    if (n <= 1) { return Branch(mass: n, low: null, high: null); }
    Branch x = make(n - 1);
    Branch y = make(n - 2);
    return Branch(mass: n, high: x, low: y);
}
fun total(b: Branch?): Int {
    if (b == null) { return 3; }
    return b.mass + total(b.low) + total(b.high);
}
fun repeated(n: Int): Branch {
    Branch x = make(n);
    return Branch(mass: 5, low: x, high: x);
}
fun lent(x: Branch): Branch {
    return Branch(mass: 6, low: x, high: x);
}
fun inspect(n: Int): Int { return total(make(n)); }
fun task(offset: Int): Int { return inspect(6) + offset; }

Int visits = 0;
fun count(b: Branch?): Int {
    if (b == null) { visits += 1; return 0; }
    return 1 + count(b.low) + count(b.high);
}
fun failed(): Branch { throw Error("TEST", "field"); }
fun interrupted(n: Int): Branch {
    Branch saved = make(n);
    try { return Branch(mass: n, low: saved, high: failed()); }
    catch (e: Error) { print(e.code); return saved; }
}
fun exercise() {
    Branch shared = repeated(2);
    Branch saved = lent(shared);
    print(total(null), total(shared), total(saved), total(shared));
    print(count(shared), visits);
    Branch large = Branch(mass: 9223372036854775807, low: null, high: shared);
    try { print(total(lent(large))); } catch (e: Error) { print(e.code); }
    print(total(interrupted(2)), total(shared));
}

// A mutable back edge makes these records cycle candidates.
class Link { var value: Step? = null; }
record Step { next: Step?, link: Link }
fun follow(s: Step?): Int {
    if (s == null) { return 2; }
    return 1 + follow(s.next);
}
fun connect(l: Link): Step {
    Step first = Step(next: null, link: l);
    return Step(next: first, link: l);
}
fun cycle(): Int {
    Link l = Link();
    l.value = connect(l);
    return follow(l.value);
}
fun main(): Int {
    exercise();
    print(inspect(6), Worker.spawn(task, 1).joinBlocking());
    print(cycle());
    memory.collect();
    Int before = memory.bytes();
    for (i in 0..32) { cycle(); inspect(6); }
    memory.collect();
    print(memory.bytes() == before);
    return 0;
}
FLET
cat > "$work/expected" <<'EXPECTED'
3 35 76 35
7 8
FLET2003
TEST
15 35
124 125
4
true
EXPECTED
for chunks in 1 4; do
    FROG_CHECK_NATIVE_MODULE=1 "$frog" build --native --release --no-cache --keep-ir --entry main --chunks "$chunks" "$work/records.flet" -o "$work/program"
    FROGLET_GC_THRESHOLD=1 FROGLET_POOL_CAPACITY=1 FROGLET_LEAK_REPORT=1 "$work/program" > "$work/got" 2> "$work/err"
    diff -u "$work/expected" "$work/got"
    if test -s "$work/err"; then cat "$work/err" >&2; exit 1; fi
    for setting in FROGLET_MEMORY_QUOTA=1024 FROGLET_FAIL_ALLOC_AT=31; do
        if env "$setting" "$work/program" > "$work/failure" 2>&1; then
            echo "Expected allocation failure with $setting" >&2
            exit 1
        fi
        grep -q FLET9030 "$work/failure"
    done
    if [ "$chunks" = 1 ]; then
        # Only the pure reader of acyclic records can borrow. The builder
        # still allocates in both arms; neither child needs a new count.
        awk '
            /^define / { cold = branches = counts = keeps = makes = checks = drops = 0 }
            /^(fail|at)_[0-9]+:/ { cold = 1 }
            /^baseCase_[0-9]+:/ { branches++ }
            !cold && /call void @(fl_keep|fl_drop|fletllvm_drop)/ { counts++ }
            cold && /call void @fletllvm_drop\(/ { drops++ }
            /call void @fl_keep/ { keeps++ }
            /call i64 @fletllvm_new_record/ { makes++ }
            /call void @fletllvm_check_type/ { checks++ }
            /^}/ && branches { if (counts || drops != branches) exit 1; readers++; calls += branches }
            /^}/ && makes == 2 && !keeps && !checks { builders++ }
            /^}/ && makes == 1 && keeps == 2 { borrowers++ }
            /^}/ && makes == 2 && keeps == 3 { cycles++ }
            END { if (readers != 1 || calls != 2 || builders != 1 || !borrowers || !cycles) exit 1 }
        ' "$work"/.frog/cache/selfhost-rt/work_records-*/*.ll
    fi
done
echo "ok   record counts, shared children, errors, cycles and workers"
