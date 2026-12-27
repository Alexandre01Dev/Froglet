"""Replay a serialized lifetime trace independently of reference counts.

Each line is: sequence domain operation arguments... (see GraphTraceTests.py).
Domains are unique lifetimes. A cell is slot:generation, starting at 1 per
domain. '-' is null. A free is the logical return of one cell or a whole
unreachable group, even if its storage goes into a pool. A pin protects
storage during an operation but cannot justify ownership at a checkpoint.
Checkpoints must be quiescent, after any permitted deferred returns.

This checks the supplied events, not the completeness of instrumentation.
"""
import argparse
from collections import deque
import json
from pathlib import Path
import re
import sys


class Violation(ValueError):
    pass


def require(ok, detail):
    if not ok:
        raise Violation(detail)


def cycles(edges, nodes):
    """Iterative Kosaraju on the unreachable subgraph, including self-loops."""
    back = {v: [] for v in nodes}
    for v in nodes:
        for w in edges[v].values():
            if w in nodes:
                back[w].append(v)
    seen, order = set(), []
    for start in sorted(nodes):
        stack = [(start, False)]
        while stack:
            v, leaving = stack.pop()
            if leaving:
                order.append(v)
            elif v not in seen:
                seen.add(v)
                stack.append((v, True))
                stack.extend((w, False) for w in edges[v].values() if w in nodes)
    seen.clear()
    for start in reversed(order):
        if start in seen:
            continue
        group, stack = [], [start]
        while stack:
            v = stack.pop()
            if v not in seen:
                seen.add(v)
                group.append(v)
                stack.extend(back[v])
        if len(group) > 1 or start in edges[start].values():
            yield sorted(group)


class World:
    def __init__(self):
        self.edges = {}
        self.generation = {}
        self.roots = {}
        self.pins = {}
        self.bad = set()

    def live(self, ref):
        require(ref in self.edges, f"unknown or expired cell {ref}")

    def paths(self):
        # A predecessor per cell also gives a shortest counterexample.
        prev, queue = {}, deque()
        for name, target in self.roots.items():
            if target not in prev:
                prev[target] = (None, name)
                queue.append(target)
        while queue:
            v = queue.popleft()
            for name, target in self.edges[v].items():
                if target not in prev:
                    prev[target] = (v, name)
                    queue.append(target)
        return prev

    def write(self, slots, name, old, new):
        require(slots.get(name, "-") == old, f"wrong previous value for {name}")
        if new == "-":
            slots.pop(name, None)
        else:
            self.live(new)
            slots[name] = new

    def release(self, cells):
        group = set(cells)
        require(group and len(group) == len(cells), "invalid release group")
        for v in cells:
            self.live(v)
        for name, v in self.pins.items():
            if v in group:
                self.bad.add(v)
                raise Violation(f"storage still in use: {name} -> {v}")
        prev = self.paths()
        for v in cells:
            if v in prev:
                self.bad.add(v)
                path = []
                while v is not None:
                    parent, name = prev[v]
                    path.append(f"{name} -> {v}")
                    v = parent
                raise Violation("reachable release: " + " / ".join(reversed(path)))
        for v, slots in self.edges.items():
            if v not in group:
                for name, child in slots.items():
                    require(child not in group, f"dangling edge {v}.{name} -> {child}")
        for v in group:
            del self.edges[v]

    def apply(self, op, args):
        if op == "free":
            self.release(args)
            return
        arity = {"alloc": 1, "root": 3, "edge": 4, "pin": 2, "unpin": 2,
                 "use": 1, "checkpoint": 0, "close": 0}
        require(arity.get(op) == len(args), f"unknown operation or wrong arity: {op}")
        if op == "alloc":
            ref, = args
            match = re.fullmatch(r"([\w.-]+):([1-9][0-9]*)", ref)
            require(match, "expected slot:generation")
            slot, number = match.groups()
            last = self.generation.get(slot, 0)
            require(f"{slot}:{last}" not in self.edges, f"reuse while live: {slot}")
            require(number == str(last + 1), f"wrong generation: {ref}")
            self.generation[slot] = last + 1
            self.edges[ref] = {}
        elif op == "root":
            self.write(self.roots, *args)
        elif op == "edge":
            self.live(args[0])
            self.write(self.edges[args[0]], *args[1:])
        elif op == "use":
            self.live(args[0])
        elif op in ("pin", "unpin"):
            token, v = args
            self.live(v)
            if op == "pin":
                require(token not in self.pins, f"duplicate pin {token}")
                self.pins[token] = v
            else:
                require(self.pins.get(token) == v, f"wrong pin {token}")
                del self.pins[token]
        else:
            require(not self.pins, f"unfinished access: {self.pins}")
            self.bad = self.edges.keys() - self.paths().keys()
            if self.bad:
                groups = list(cycles(self.edges, self.bad))
                raise Violation(f"unreachable: {sorted(self.bad)}; cycles: {groups}")
            if op == "close":
                require(not self.edges, f"live roots at close: {self.roots}")

    def dot(self):
        quote = json.dumps
        yield "digraph lifetime {"
        yield "  rankdir=LR;"
        for node, slots in self.edges.items():
            color = "firebrick" if node in self.bad else "black"
            yield f"  {quote(node)} [color={color}];"
            for name, target in slots.items():
                yield f"  {quote(node)} -> {quote(target)} [label={quote(name)}];"
        for kind, slots in (("root", self.roots), ("pin", self.pins)):
            for name, target in slots.items():
                label = quote(kind + " " + name)
                style = "dashed" if kind == "pin" else "solid"
                yield f"  {label} [shape=box];"
                yield f"  {label} -> {quote(target)} [style={style}];"
        yield "}"


def replay(lines, dot=None):
    worlds, seen = {}, set()
    allocations = 0
    ended = False
    for index, line in enumerate(lines, 1):
        fields = line.split()
        current = None
        try:
            require(not ended and len(fields) >= 3, "bad record or data after footer")
            seq, domain, op, *args = fields
            require(seq == str(index), "missing or reordered event")
            if op == "end":
                require(not worlds and domain == "-" and allocations > 0 and
                        args == [str(len(seen)), str(allocations)], "incomplete trace")
                ended = True
            elif op == "open":
                require(not args and domain != "-" and domain not in seen, "duplicate or invalid domain")
                seen.add(domain)
                worlds[domain] = World()
            else:
                require(domain in worlds, "inactive domain")
                current = worlds[domain]
                current.apply(op, args)
                if op == "alloc":
                    allocations += 1
                if op == "close":
                    del worlds[domain]
        except Violation as error:
            if dot is not None and current is not None:
                dot.write_text("\n".join(current.dot()) + "\n")
            raise Violation(f"event {index} ({line.strip()}): {error}") from None
    require(ended, "missing trace footer")
    return len(seen), allocations


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("trace", type=Path)
    parser.add_argument("--dot", type=Path, help="write the failing domain as a Graphviz graph")
    args = parser.parse_args()
    try:
        with args.trace.open() as stream:
            print("ok   %d domains, %d cell lifetimes" % replay(stream, args.dot))
    except Violation as err:
        sys.exit(str(err))
