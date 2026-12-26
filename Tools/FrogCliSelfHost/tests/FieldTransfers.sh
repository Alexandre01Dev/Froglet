#!/usr/bin/env bash
# FieldTransfers.sh <native frog> <scratch folder>
set -euo pipefail
frog=$1
work=$(mktemp -d "$2/field-transfers.XXXXXX")
export HOME="$work" USERPROFILE="$work"
cat > "$work/tree.flet" <<'FLET'
class Node {
    var id: Int;
    var left: Node?;
    var right: Node?;
    init(id: Int, left: Node?, right: Node?) { this.id = id; this.left = left; this.right = right; }
}
fun fail(): Node { throw Error("TEST", "last argument"); }
fun leaf(n: Int): Node { return Node(n, null, null); }
fun build(n: Int): Node {
    Node h = leaf(1);
    for (i in 0..n) { h = Node(i + 2, h, h); }
    return h;
}
fun exercise(n: Int) {
    Node h = build(n);
    var l = h.left;
    var r = h.right;
    if (l != null && r != null) { print(l == r, l.id, r.id); }
    try { h = Node(0, leaf(8), fail()); } catch (e: Error) { print(e.code, e.message); }
    print(h.id);
    Node saved = h;
    h = Node(43, h, leaf(7));
    print(saved.id, h.left == saved);
}
class Checked {
    var next: Node?;
    init(next: Node?) {
        this.next = next;
        if (next != null) { throw Error("TEST", "constructor"); }
    }
}
fun captured() {
    Node? h = leaf(12);
    fun read(): Node? { return h; }
    h = Node(13, h, read());
    var after = read();
    if (after != null) { print(after.id, after.left == after.right); }
}
exercise(150);
captured();
try { var c = Checked(leaf(9)); print(c.next == null); } catch (e: Error) { print(e.message); }
FLET
cat > "$work/want" <<'EOF'
true 150 150
TEST last argument
151
151 true
13 true
constructor
EOF
for chunks in 1 4; do
    FROG_CHECK_NATIVE_MODULE=1 "$frog" build --native --no-cache --chunks "$chunks" "$work/tree.flet" -o "$work/program"
    FROGLET_LEAK_REPORT=1 "$work/program" > "$work/out" 2> "$work/err"
    diff -u "$work/want" "$work/out"
    if [ -s "$work/err" ]; then cat "$work/err" >&2; exit 1; fi
done
echo "ok   duplicate loans, retained aliases, argument errors, captured locals and throwing constructors"
