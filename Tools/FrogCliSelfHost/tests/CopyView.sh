#!/usr/bin/env bash
# A copied list read by index, and the same loop when a copy is observable.
# CopyView.sh <frog> <fresh work folder>
set -euo pipefail
frog=${1:?}
work=${2:?}
mkdir -p "$work/home"
work=$(cd "$work" && pwd)
export HOME="$work/home" USERPROFILE="$work/home" FROG_JOBS="${FROG_JOBS:-4}"
export FROG_REPO_ROOT=$(cd "$(dirname "$0")/../../.." && pwd)
cat > "$work/read.flet" <<'END'
class Ticket {
    var n: Int;
    init(n: Int) { this.n = n; }
}
fun pick(xs: List<Int>, i: Int): Int {
    List<Int> copy = [];
    for (x in xs) { copy.add(x); }
    return copy[i];
}
fun ends(xs: List<Int>): Int {
    List<Int> copy = [];
    for (x in xs) { copy.add(x); }
    return copy[0] + copy[-1];
}
fun ticket(xs: List<Ticket>, i: Int): Ticket {
    List<Ticket> copy = [];
    for (x in xs) { copy.add(x); }
    return copy[i];
}
fun attempt(xs: List<Int>, i: Int) {
    try { print(pick(xs, i)); } catch (e: Error) { print(e.code); }
}
List<Int> nums = [3, 5, 7];
attempt(nums, -1);
attempt(nums, -3);
attempt(nums, -4);
attempt(nums, 3);
attempt([], 0);
print(ends(nums));
List<Ticket> tickets = [Ticket(11), Ticket(12)];
Ticket t = ticket(tickets, -1);
t.n = 19;
print(tickets[1].n);
tickets.clear();
print(t.n);
END
cat > "$work/keep.flet" <<'END'
fun change(xs: List<Int>): Int { xs[0] = 90; return 0; }
fun byAlias(xs: List<Int>, ys: List<Int>): Int {
    List<Int> copy = [];
    for (x in xs) { copy.add(x); }
    ys[0] = 80;
    return copy[0];
}
fun byIndex(xs: List<Int>): Int {
    List<Int> copy = [];
    for (x in xs) { copy.add(x); }
    return copy[change(xs)];
}
fun captured(xs: List<Int>): fun(): Int {
    List<Int> copy = [];
    for (x in xs) { copy.add(x); }
    return fun(): Int => copy[0];
}
fun changed(xs: List<Int>): Int {
    List<Int> copy = [];
    for (x in xs) { copy.add(x); }
    copy[0] = 70;
    return copy[0];
}
fun partial(xs: List<Int>): Int {
    List<Int> copy = [];
    for (x in xs) { if (x != 90) { copy.add(x); } }
    return copy[0];
}
fun conditional(xs: List<Int>, write: Bool): Int {
    List<Int> copy = [];
    for (x in xs) { copy.add(x); }
    if (write) { xs[0] = 100; }
    return copy[0];
}
fun uncertain(xs: List<Any>, i: Int): Int {
    List<Any> copy = [];
    for (x in xs) { copy.add(x); }
    return copy[i] as Int;
}
fun during(xs: List<Int>): Int {
    List<Int> copy = [];
    for (x in xs) { copy.add(x); xs.add(1); }
    return copy[0];
}
struct Pair {
    var n: Int;
    init(n: Int) { this.n = n; }
}
fun field(xs: List<Pair>): Int {
    List<Pair> copy = [];
    for (x in xs) { copy.add(x); }
    return copy[0].n;
}
List<Int> xs = [4, 6];
fun(): Int saved = captured(xs);
print(byAlias(xs, xs));
print(byIndex(xs));
print(saved());
print(changed(xs));
print(xs[0]);
print(partial(xs));
print(conditional(xs, true));
print(field([Pair(21)]));
try { print(uncertain([4, "bad"], 1)); } catch (e: Error) { print(e.code); }
try { print(during(xs)); } catch (e: Error) { print(e.code); }
END
for name in read keep; do
    FROG_CHECK_NATIVE_MODULE=1 "$frog" build --native --dev -o "$work/$name" "$work/$name.flet"
    "$work/$name" > "$work/$name.actual"
done
diff -u - "$work/read.actual" <<'END'
7
3
FLET2501
FLET2501
FLET2501
10
19
19
END
diff -u - "$work/keep.actual" <<'END'
4
80
4
70
90
6
90
21
FLET2012
FLET2504
END
# There is no append outside the loops in read. The empty argument to attempt still allocates a list.
cache=$work/home/.frog/cache/selfhost-rt
if grep -q '@froglet_oom_catchable' "$cache"/work_read-*/*.ll; then
    awk '
        /^define / { limited = /@flcall_\.limited\./ }
        /load i8, ptr @froglet_oom_catchable/ { guards++ }
        /call void @fletllvm_list_(room|add)\(/ { if (limited) kept++; else unexpected++ }
        END { if (guards != 3 || !kept || unexpected) exit 1 }
    ' "$cache"/work_read-*/module.ll
    FROGLET_MEMORY_QUOTA=16777216 "$work/read" > "$work/limited"
    cmp "$work/read.actual" "$work/limited"
elif [ "$(uname -s)" = Darwin ]; then
    echo "Missing guarded indexed reads." >&2
    exit 1
fi
grep -q 'call void @fletllvm_fail_index(' "$cache"/work_read-*/*.ll
# All nine copies, including the mutable struct and the list with unknown elements, must remain.
test "$(grep -hEc 'call i64 @fletllvm_new_list\(ptr %mod, i32 [^,]+, i64 0,' "$cache"/work_keep-*/module.ll)" = 9
