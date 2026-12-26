#!/usr/bin/env bash
# RangeFill.sh <native frog> <scratch folder>
set -euo pipefail
frog=$1
work=$(mktemp -d "$2/fill.XXXXXX")
export HOME="$work" USERPROFILE="$work"
cat > "$work/fill.flet" <<'FLET'
class Item {
    var value: Int;
    init(value: Int) { this.value = value; }
}
Int attempts = 0;
class Fragile {
    var value: Int;
    init(value: Int) { attempts += 1; this.value = 100 / (value - 3); }
}
fun partial(): Int {
    List<Fragile> a = [];
    for (i in 0..133) { a.add(Fragile(i)); }
    Int total = 0;
    for (x in a) { total += x.value; }
    return total;
}
fun sum(): Int {
    List<Item> a = [];
    for (i in 0..127) { a.add(Item(i)); }
    Int total = 0;
    for (x in a) { total += x.value; }
    return total;
}
fun large(): Int {
    List<Int> a = [];
    for (i in 0..4097) { a.add(i); }
    Int total = 0;
    for (x in a) { total += x; }
    return total;
}
fun grows(): Int {
    List<Int> a = [];
    for (i in 0..128) { a.add(i); }
    a.add(101);
    Int last = a[-1];
    a.clear();
    a.add(last);
    return a[0];
}
fun escaped(): List<Int> {
    List<Int> a = [];
    for (i in 0..129) { a.add(i); }
    return a;
}
fun stop(): Int {
    List<Int> a = [];
    for (i in 0..130) { a.add(i); if (i == 4) { break; } }
    Int total = 0;
    for (x in a) { total += x; }
    return total;
}
fun changed() {
    List<Int> a = [];
    for (i in 0..131) { a.add(i); }
    for (x in a) { a.add(x); }
}
fun failure(): Int {
    List<Int> a = [];
    for (i in 0..132) { a.add(100 / (i - 3)); }
    Int total = 0;
    for (x in a) { total += x; }
    return total;
}
print(sum());
print(large());
print(grows());
print(escaped().length);
print(stop());
try { changed(); } catch (e: Error) { print(e.code); }
try { print(failure()); } catch (e: Error) { print(e.code); }
try { print(partial()); } catch (e: Error) { print(e.code); }
print(attempts);
FLET
FROG_CHECK_NATIVE_MODULE=1 "$frog" build --native --no-cache --chunks 1 "$work/fill.flet" -o "$work/program"
"$work/program" > "$work/got"
diff -u - "$work/got" <<'EXPECTED'
8001
8390656
101
129
10
FLET2504
FLET2002
FLET2002
4
EXPECTED
ir=("$work"/.frog/cache/selfhost-rt/work_fill-*/*.ll)
grep -Eq 'call i64 @fletllvm_new_list\(ptr %mod, i32 [^,]+, i64 127,' "${ir[@]}"
grep -Eq 'call i64 @fletllvm_new_list\(ptr %mod, i32 [^,]+, i64 133,' "${ir[@]}"
if grep -E 'call i64 @fletllvm_new_list\(ptr %mod, i32 [^,]+, i64 (128|129|130|131|132|4097),' "${ir[@]}"; then
    echo "unexpected inline reservation" >&2
    exit 1
fi
echo "ok   range fill, growth, clear, iteration, escape, error and size limit"
