#!/usr/bin/env bash
# RecursiveReaders.sh <native frog> <scratch folder>
set -euo pipefail
frog=$1
work=$(mktemp -d "$2/readers.XXXXXX")
export HOME="$work" USERPROFILE="$work"
cat > "$work/readers.flet" <<'FLET'
class Part {
    var weight: Int;
    var left: Part?;
    var right: Part?;
    init(weight: Int, left: Part?, right: Part?) {
        this.weight = weight; this.left = left; this.right = right;
    }
}
fun sum(p: Part?): Int {
    return if (p == null) 0 else p.weight + sum(p.left) + sum(p.right);
}
fun difference(p: Part?): Int {
    if (p == null) { return 7; }
    return p.weight - difference(p.left);
}
Part shared = Part(3, null, null);
Part root = Part(12, shared, shared);
print(sum(null));
print(sum(root));
print(difference(root));
try { print(sum(Part(1, Part(9223372036854775807, shared, null), null))); }
catch (e: Error) { print(e.code); }
print(sum(shared));

// A jump past the other arm can lead to more work before the return.
fun tail(p: Part?): Int {
    return (if (p == null) 5 else tail(p.left)) + 1;
}
print(tail(root));
Int visits = 0;
fun effects(p: Part?): Int {
    if (p == null) { visits += 1; return 0; }
    return effects(p.left) + effects(p.right);
}
print(effects(root));
print(visits);

// The recursive call can remove the only owning edge to its own argument.
Part owner = Part(1, Part(23, null, null), null);
fun detach(): Int { owner.left = null; return 0; }
fun change(p: Part?): Int {
    if (p == null) { return 0; }
    return change(p.left) + detach() + p.weight;
}
print(change(owner));
print(owner.left == null);
fun overwrite(p: Part?): Int {
    if (p == null) { return 2; }
    p.right = null;
    return overwrite(p.right);
}
print(overwrite(root));
print(sum(root));
FLET
cat > "$work/want" <<'EXPECTED'
0
18
16
FLET2003
3
8
0
4
24
true
2
15
EXPECTED
for chunks in 1 2; do
    FROG_CHECK_NATIVE_MODULE=1 "$frog" build --native --no-cache --chunks "$chunks" "$work/readers.flet" -o "$work/program"
    "$work/program" > "$work/got"
    diff -u "$work/want" "$work/got"
    if [ "$chunks" = 1 ]; then
        # Two calls in sum and one in difference. Check both the null
        # branches and the absence of counts, including the error paths.
        awk '
            /^define / { branches = counts = 0 }
            /^baseCase_[0-9]+:/ { branches++ }
            /call void @(fl_keep|fl_drop|fletllvm_drop)/ { counts++ }
            /^}/ && branches {
                if (counts) { print "unexpected reference counting in " FILENAME; exit 1 }
                readers++; calls += branches
            }
            END {
                if (readers != 2 || calls != 3) {
                    print "expected 2 readers and 3 branches, got", readers+0, calls+0
                    exit 1
                }
            }' "$work"/.frog/cache/selfhost-rt/work_readers-*/*.ll
    fi
done
echo "ok   recursive field reads, shared children, effects, mutation and overflow"
