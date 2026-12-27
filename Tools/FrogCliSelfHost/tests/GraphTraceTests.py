"""Positive and negative controls for GraphTrace, without a compiler."""
from itertools import product
from pathlib import Path
import tempfile

from GraphTrace import Violation, cycles, replay


def numbered(events):
    return [f"{i} {event}" for i, event in enumerate(events, 1)]


def example(events):
    rows = ["app open"] + ["app " + e for e in events.split("; ")] + ["app close"]
    return numbered(rows + [f"- end 1 {events.count('alloc ')}"])


def reject(lines, reason, dot=None):
    try:
        replay(lines, dot)
    except Violation as err:
        if reason not in str(err):
            raise
    else:
        raise AssertionError(f"missed {reason}: {lines}")


def forest(reverse, back):
    # Remove two links to B, then the second root's only path to D.
    # Without D -> B, only D is saved by that path.
    events = [f"alloc {v}:1" for v in "ABCDX"]
    events += ["root r1 - A:1", "root r2 - X:1"]
    edges = ["A p B", "A q B", "B n C", "C n B", "C d D", "X n D"]
    if back:
        edges.append("D n B")
    for row in reversed(edges) if reverse else edges:
        v, label, w = row.split()
        events.append(f"edge {v}:1 {label} - {w}:1")
    events += ["edge A:1 p B:1 -", "checkpoint", "edge A:1 q B:1 -"]
    if not back:
        events += ["free B:1 C:1"]
    events += ["checkpoint", "edge X:1 n D:1 -", "free B:1 C:1 D:1" if back else "free D:1",
               "checkpoint", "alloc B:2", "free B:2", "root r1 A:1 -", "root r2 X:1 -", "free A:1 X:1"]
    return example("; ".join(events))


def check_components():
    # Cross-check SCCs by transitive closure on every directed graph of 4 cells.
    nodes = set(range(4))
    for masks in product(range(16), repeat=4):
        edges = {v: {w: w for w in nodes if masks[v] & (1 << w)} for v in nodes}
        reach = list(masks)
        for mid in nodes:
            for v in nodes:
                if reach[v] & (1 << mid):
                    reach[v] |= reach[mid]
        want = {tuple(w for w in sorted(nodes) if reach[v] & (1 << w) and reach[w] & (1 << v))
                for v in nodes if reach[v] & (1 << v)}
        assert sorted(map(tuple, cycles(edges, nodes))) == sorted(want), masks
    chain = {i: {"next": (i + 1) % 10000} for i in range(10000)}
    assert list(cycles(chain, set(chain))) == [list(range(10000))]


def test():
    assert __debug__
    pair = ("alloc A:1; alloc B:1; root r1 - A:1; root r2 - B:1; "
            "edge A:1 next - B:1; edge B:1 next - A:1; root r1 A:1 -; ")
    tail = "edge B:1 next A:1 -; free A:1; checkpoint; root r2 B:1 -; free B:1"
    assert replay(example(pair + tail)) == (1, 2)
    for reverse, back in product((False, True), repeat=2):
        assert replay(forest(reverse, back)) == (1, 6)
    valid = numbered(["host open", "host alloc A:1", "host root host - A:1", "worker open",
                      "worker alloc A:1", "worker pin borrow A:1", "worker use A:1", "worker unpin borrow A:1",
                      "worker free A:1", "worker close", "host root host A:1 -", "host free A:1",
                      "host close", "- end 2 2"])
    assert replay(valid) == (2, 2)
    simple = "alloc A:1; "
    cases = [
        (pair + "free A:1", "r2 -> B:1 / next -> A:1"),
        (pair + "root r2 B:1 -; checkpoint", "cycles: [['A:1', 'B:1']]"),
        (pair + "root r2 B:1 -; free A:1", "dangling edge"),
        (pair + "edge A:1 other - B:1; edge A:1 next A:1 -", "wrong previous"),
        (simple + "alloc A:2", "reuse while live"),
        (simple + "free A:1; alloc A:1", "wrong generation"),
        (simple + "free A:1; alloc A:2; use A:1", "expired"),
        (simple + "free A:1; free A:1", "expired"),
        (simple + "alloc B:1; free A:1 A:1", "invalid release group"),
        (simple + "pin release A:1; free A:1", "storage still in use"),
        (simple + "pin loan A:1; checkpoint", "unfinished access"),
        (simple + "pin loan A:1; unpin other A:1", "wrong pin"),
        (simple + "pin loan A:1; pin loan A:1", "duplicate pin"),
        (simple + "edge A:1 loop - A:1; checkpoint", "cycles: [['A:1']]"),
        (simple + "root global - A:1", "live roots"),
        (simple + "unknown A:1", "unknown operation"),
        (simple + "edge A:1 next - B:1", "expired"),
        (simple + "root held - A:1; root held A:1 A:1; free A:1", "reachable release"),
    ]
    for text, reason in cases:
        reject(example(text), reason)
    invalid = [
        ([], "missing trace footer"), (valid[:-1], "missing trace footer"),
        (valid[:4] + valid[5:], "missing or reordered"),
        (valid + valid, "data after footer"),
        (valid[:-1] + ["14 - end 2 1"], "incomplete trace"),
        (numbered(["app open", "app close", "- end 1 0"]), "incomplete trace"),
        (numbered(["app open", "app close", "app open"]), "duplicate"),
        (numbered(["a open", "a alloc A:1", "b open", "b use A:1"]), "expired"),
        (numbered(["a open", "a alloc A:1", "b open", "a free A:1", "a close", "- end 2 1"]), "incomplete"),
    ]
    for lines, reason in invalid:
        reject(lines, reason)
    with tempfile.TemporaryDirectory() as folder:
        p = Path(folder) / "witness.dot"
        reject(example(cases[0][0]), cases[0][1], p)
        assert '"root r2" -> "B:1"' in p.read_text() and '"A:1" [color=firebrick]' in p.read_text()
    check_components()
    print(f"ok   lifetime traces: 6 positive, {len(cases) + len(invalid)} negative, 65536 graphs, 10000-cell cycle")


if __name__ == "__main__":
    test()
