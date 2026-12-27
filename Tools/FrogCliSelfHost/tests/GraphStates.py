"""Bounded graph model. Run: python3 -B GraphStates.py

Two ordered external roots, then two ordered strong slots per labelled node
(a two-element list has the same representation). 0 is null; nodes are 1..n,
exhaustive for 0..3, sampled with a fixed seed for 4..9. For each selected
fully reachable state, try every single write, including null and same-value
writes. Below each bound, n+1 installs a fresh node with two null slots.
Also clear every pair of occupied slots up to three nodes and every larger
subset up to two nodes. A batch writes distinct slots simultaneously, then
repairs once, including when several old slots pointed to the same node.

Sequences carry the candidate's links across writes, empty root sets and
reuse of cleared labels. Long chains are separate directed tests. This model
has no connection to production code and is not a proof of FR. It does not
exercise a real allocator, intermediate write ordering or concurrency.

Replay: python3 -B GraphStates.py --replay 102010 0 0
The digits encode roots 1,0 and fields 2,0 / 1,0. Slot 0 (zero-based) loses
the only external reference to the cycle. Add --mutant last-support to see
the checker reject a leak. For up to nine labels, --free MASK specifies
vacant labels (bit i for node i); writing a vacant label allocates it again.
Replay the depth limit: python3 -B GraphStates.py --replay 1220304010 0 0 --mutant depth-2
Append more SLOT VALUE pairs to replay an atomic batch. For example:
python3 -B GraphStates.py --replay 12232030 2 0 3 0 --mutant first-only
"""
import argparse
from functools import lru_cache
from itertools import combinations, permutations, product
from math import comb
from random import Random
from shlex import quote
import sys


LIMIT = 3
MAX_LABEL = 9
SEED = 0xF09
CHAINS = (9, 32, 128, 512)


def oracle(slots):
    """Trace from both roots, then reconstruct all surviving slots and links."""
    live = set()
    kept = [0] * len(slots)
    incoming = [0] * (len(slots) // 2)
    stack = [0, 1]
    while stack:
        slot = stack.pop()
        node = slots[slot]
        if not node:
            continue
        kept[slot] = node
        incoming[node] += 1 << slot
        if node not in live:
            live.add(node)
            stack.extend((2 * node, 2 * node + 1))

    nodes = range(1, len(slots) // 2)
    free = sum(1 << node for node in nodes if node not in live)
    return tuple(kept), tuple(incoming), free


# Only the exhaustive pass revisits enough identical post-write graphs to cache.
small_oracle = lru_cache(maxsize=None)(oracle)


def index_links(slots):
    # One bit per source slot, so two references from one owner stay distinct.
    links = [0] * (len(slots) // 2)
    for i, target in enumerate(slots):
        if target:
            links[target] |= 1 << i
    return tuple(links)


def expand(slots, nodes, one_level=False):
    """Grow a work list in place and return the mask of its owned slots."""
    owned = 0
    for node in nodes[:] if one_level else nodes:
        start = 2 * node
        owned |= 3 << start
        for child in slots[start:start + 2]:
            if child and child not in nodes:
                nodes.append(child)
    return owned


def withdraw(slots, links, group, mutant):
    # A remaining root at the first target says nothing about other targets.
    if mutant == "first-only":
        group = group[:1]
    if len(group) == 1:
        incoming = links[group[0]]
        if incoming & 3 or (mutant == "last-support" and incoming):
            return 0
    # Take the union first: an edge from a different displaced subgraph
    # cannot serve as outside support when its owner might also die.
    internal = expand(slots, group)
    outside = 3 if mutant == "roots-only" else ~internal
    saved = [node for node in group if links[node] & outside]
    if saved and mutant == "whole-group":
        return 0
    if mutant == "depth-2":
        expand(slots, saved, one_level=True)
        expand(slots, saved, one_level=True)
    elif mutant != "direct-only":
        expand(slots, saved)

    freed = 0
    for node in group:
        if node in saved:
            continue
        freed |= 1 << node
        for i in (2 * node, 2 * node + 1):
            target = slots[i]
            if target and not (mutant == "stale-links" and target in saved):
                links[target] &= ~(1 << i)
            slots[i] = 0
    return freed


def repair(before, incoming, edits, mutant=None):
    """Apply the entire write set before inspecting any displaced target."""
    slots = list(before)
    links = list(incoming)
    displaced = []
    for slot, value in edits:
        old = before[slot]
        if old == value and mutant != "same-value":
            continue
        if value == len(links):
            slots.extend((0, 0))
            links.append(0)
        slots[slot] = value
        if value:
            links[value] |= 1 << slot
        if old:
            remove = 3 << (slot & ~1) if mutant == "duplicates" else 1 << slot
            links[old] &= ~remove
            if old not in displaced:
                displaced.append(old)
    freed = withdraw(slots, links, displaced, mutant) if displaced else 0
    return tuple(slots), tuple(links), freed


def replay(before, edits, mutant=None, free=0):
    command = f"python3 -B {quote(sys.argv[0])}"
    n = len(before) // 2 - 1
    if n > MAX_LABEL:
        command += f" --chain {n}"
    else:
        digits = "".join(map(str, before))
        command += f" --replay {digits}"
        for slot, value in edits:
            command += f" {slot} {value}"
        if free:
            command += f" --free {free}"
    return command if not mutant else command + " --mutant " + mutant


def check(before, incoming, edits, mutant=None, free=0):
    written = list(before)
    for slot, value in edits:
        written[slot] = value
        if value == len(written) // 2:
            written.extend((0, 0))
    written = tuple(written)
    try:
        expected = small_oracle(written) if len(written) <= 2 + 2 * LIMIT else oracle(written)
        actual = repair(before, incoming, edits, mutant)
    except Exception:
        print("Replay:", replay(before, edits, mutant, free), file=sys.stderr)
        raise
    if free:
        # A vacant label has zero fields and no incoming edges. Installing it
        # reuses that storage. The candidate reports only newly reclaimed nodes.
        kept, links, released = actual
        vacant = free
        for _, value in edits:
            vacant &= ~(1 << value)
        if released & vacant:
            raise SystemExit("Double release: " + replay(before, edits, mutant, free))
        actual = kept, links, vacant | released
    # Exact equality checks identities, unchanged live slots, cleared dead
    # slots, no dangling references and every incoming edge with multiplicity.
    if actual != expected:
        raise SystemExit(f"Mismatch (slots, incoming slot masks, free node mask):\n"
                         f"  oracle: {expected}\n  repair: {actual}\n"
                         f"  {replay(before, edits, mutant, free)}")
    return actual


# Before, simultaneous (slot, value) writes, independently expected deaths, fault exposed.
WITNESSES = (
    ("00", ((1, 0),), (), None),                  # Null to null.
    ("00", ((0, 1),), (), None),                  # First allocation.
    ("102010", ((0, 3),), (1, 2), None),          # Replace a rooted cycle.
    ("102020", ((2, 3),), (2,), None),            # Allocate over the last edge to a self-loop.
    ("1000", ((0, 1),), (), "same-value"),
    ("112010", ((0, 0),), (), None),              # The second root is an alias.
    ("102010", ((0, 0),), (1, 2), "last-support"),
    ("102200", ((2, 0),), (), "duplicates"),      # Only one list slot disappears.
    ("13201020", ((0, 0),), (), "roots-only"),    # Node 3 supports the cycle via 2.
    ("10203020", ((2, 0),), (2, 3), None),        # Withdraw the last external field.
    ("10203020", ((2, 3),), (), "direct-only"),   # Reroute that field to re-adopt via 3.
    ("10203010", ((2, 0),), (2, 3), "whole-group"),
    ("13201300", ((0, 0),), (1, 2), "stale-links"),
    ("1220304010", ((0, 0),), (), "depth-2"),     # Root 2 rescues 1 through 3 and 4.
    ("12232030", ((2, 0), (3, 0)), (3,), "first-only"),  # Rooted 2 lives; 3 must die.
    ("102220", ((2, 0), (3, 0)), (2,), None),     # Clear both copies of the same edge.
    ("121010", ((0, 0), (1, 0)), (1, 2), None),   # Dying 2 cannot support 1.
    ("121020", ((0, 2), (1, 1)), (), None),       # Atomic root swap.
    ("10232030", ((2, 3), (3, 2)), (), None),     # Atomic field swap.
    ("12344534605600", ((0, 0), (4, 3)), (1,), None),  # New support for 3 rescues 4.
    ("12344534605600", ((2, 0), (3, 0), (5, 0)), (3, 5), None),
    ("12344534605600", ((0, 0), (4, 0), (5, 0)), (1, 3, 4, 5, 6), None),
)


def check_witnesses():
    killed = orders = 0
    for digits, edits, deaths, mutant in WITNESSES:
        before = tuple(map(int, digits))
        incoming = index_links(before)
        if oracle(before) != (before, incoming, 0):
            raise SystemExit("Invalid witness: " + replay(before, edits))
        result = check(before, incoming, edits)
        if result[2] != sum(1 << node for node in deaths):
            raise SystemExit(f"Expected deaths {deaths}: " + replay(before, edits))
        for order in permutations(edits):
            if order != edits:
                if check(before, incoming, order) != result:
                    raise SystemExit("Order-dependent repair: " + replay(before, order))
                orders += 1
        if mutant:
            bad = repair(before, incoming, edits, mutant)
            if bad == result:
                raise SystemExit("Undetected mutant: " + replay(before, edits, mutant))
            if mutant == "depth-2" and bad[2] != 1 << 1:
                raise SystemExit("Expected loss of node 1: " + replay(before, edits, mutant))
            if mutant == "first-only" and bad[2] != 0:
                raise SystemExit("Expected leak of node 3: " + replay(before, edits, mutant))
            killed += 1
    print(f"ok   {len(WITNESSES)} witnesses, {orders} extra orders, {killed} mutants detected")


def count_live(n, marked=0):
    """Count live assignments with an unordered choice of marked non-null slots."""
    width = 2 + 2 * n
    if marked > width:
        return 0
    total = comb(width, marked) * n**marked * (n + 1)**(width - marked)
    # Subtract each proper reachable set exactly once. Of the marked slots,
    # j belong to unreachable owners, whose targets can use all n labels.
    for k in range(n):
        outside = 2 * (n - k)
        for j in range(min(outside, marked) + 1):
            choices = comb(outside, j) * n**j * (n + 1)**(outside - j)
            total -= comb(n, k) * count_live(k, marked - j) * choices
    return total


def exhaustive():
    total_states = total_steps = 0
    pairs = larger = 0
    for n in range(LIMIT + 1):
        states = writes = unchanged = allocations = 0
        targets = range(n + 1)
        width = 2 + 2 * n
        max_clear = 2 if n == LIMIT else width
        sizes = range(2, max_clear + 1)
        clears = [0] * (max_clear + 1)
        for before in product(targets, repeat=width):
            if small_oracle(before)[2]:
                continue
            states += 1
            incoming = index_links(before)
            for slot, old in enumerate(before):
                for value in targets:
                    check(before, incoming, ((slot, value),))
                    writes += 1
                    unchanged += value == old
                if n < LIMIT:
                    check(before, incoming, ((slot, n + 1),))
                    allocations += 1
            occupied = [(i, 0) for i, target in enumerate(before) if target]
            for size in sizes:
                for edits in combinations(occupied, size):
                    check(before, incoming, edits)
                    clears[size] += 1

        for size in sizes:
            expected = count_live(n, size)
            if clears[size] != expected:
                raise SystemExit(f"n={n}, clear {size}: expected {expected}, got {clears[size]}")
        pairs += clears[2]
        larger += sum(clears[3:])
        live = count_live(n)
        places = live * width
        expected = live, places * (n + 1), places, places if n < LIMIT else 0
        actual = states, writes, unchanged, allocations
        if actual != expected:
            raise SystemExit(f"n={n}: expected counts {expected}, got {actual}")
        print(f"ok   n={n}: {states} live states, {writes} writes "
              f"({unchanged} unchanged), {allocations} allocations")
        total_states += states
        total_steps += writes + allocations
    small_oracle.cache_clear()
    print(f"ok   exhaustive: {total_states} live states, {total_steps} transitions")
    print(f"ok   atomic clears: {pairs} pairs (n<=3), {larger} larger sets (n<=2)")


def sampled():
    rng = Random(SEED)
    states = steps = 0
    for n in range(LIMIT + 1, MAX_LABEL + 1):
        seen = set()
        width = 2 + 2 * n
        targets = range(n + 1 + (n < MAX_LABEL))
        while len(seen) < 128:
            before = tuple(rng.randrange(n + 1) for _ in range(width))
            if before in seen or oracle(before)[2]:
                continue
            seen.add(before)
            incoming = index_links(before)
            for slot in range(width):
                for value in targets:
                    check(before, incoming, ((slot, value),))
                    steps += 1
        states += len(seen)
    print(f"ok   sampled n=4..9, seed={SEED}: {states} live states, {steps} transitions")


class Walk:
    """Only the initial state gets a fresh index. All steps use candidate output."""

    def __init__(self, slots):
        self.slots = slots
        self.links = index_links(slots)
        self.free = self.steps = self.reuses = 0
        if oracle(slots) != (slots, self.links, 0):
            raise SystemExit(f"Invalid initial graph: {slots}")

    def write(self, slot, value, mutant=None):
        self.batch(((slot, value),), mutant)

    def batch(self, edits, mutant=None):
        vacant = self.free
        for slot, value in edits:
            if self.free & (1 << (slot // 2)):
                raise SystemExit("Write through a vacant owner: "
                                 + replay(self.slots, edits, mutant, self.free))
            if vacant & (1 << value):
                self.reuses += 1
                vacant &= ~(1 << value)
        self.slots, self.links, self.free = check(
            self.slots, self.links, edits, mutant, self.free)
        self.steps += 1


def scope_exits():
    # Frame slots are ordinary strong slots. Unwinding may clear a field
    # of a node that will itself be reclaimed by the same batch.
    steps = 0
    for reverse in (False, True):
        walk = Walk(tuple(map(int, "12344534605600")))
        for slots, dead in (
                ((2, 3), (3,)),                       # Inner clear; 2 still supports 4.
                ((4, 5, 11), (3, 4, 5, 6)),           # Exception unwinds two owners.
                ((0, 1), (1, 2, 3, 4, 5, 6))):        # Both external roots leave.
            edits = tuple((slot, 0) for slot in slots)
            walk.batch(edits[::-1] if reverse else edits)
            if walk.free != sum(1 << node for node in dead):
                raise SystemExit(f"Wrong survivors at scope exit {walk.steps}")
        steps += walk.steps
    print(f"ok   scope exits: {steps} atomic batches across two orders")


def chain(n, mutant=None):
    # First a path, then close it by reusing label 1. Saving node 1 from
    # the remaining root now requires n-1 hops. Finally cut the ring in two.
    path = (1, 2) + tuple(x for v in range(2, n + 1) for x in (v, 0)) + (0, 0)
    walk = Walk(path)
    cut = n // 2
    all_nodes = (1 << (n + 1)) - 2
    survivors = (1 << (cut + 1)) - 4  # Nodes 2..cut.
    for slot, value, vacant in (
            (0, 0, 1 << 1),
            (2 * n, 1, 0),
            (2, 2, 0),
            (0, 1, 0),
            (0, 0, 0),
            (2 * cut, 0, all_nodes ^ survivors),
            (1, 0, all_nodes)):
        walk.write(slot, value, mutant)
        if walk.free != vacant:
            raise SystemExit(f"Unexpected survivors in --chain {n}, step {walk.steps}")
    return walk.steps


def sequences():
    rng = Random(SEED + 1)
    runs = steps = drains = reuses = 0
    for n in range(LIMIT + 1, MAX_LABEL + 1):
        for _ in range(16):
            walk = Walk((0, 0))
            for node in range(1, n + 1):
                walk.write(2 * (node - 1), node)
            for _ in range(5):
                for _ in range(64):
                    # A vacant source cannot write. A vacant target is a
                    # legal allocation, even after both roots were emptied.
                    slot = rng.randrange(2 * n + 2)
                    while walk.free & (1 << (slot // 2)):
                        slot = rng.randrange(2 * n + 2)
                    walk.write(slot, rng.randrange(n + 1))
                for root in (0, 1):
                    walk.write(root, rng.randint(1, n))
                for root in rng.sample((0, 1), 2):
                    walk.write(root, 0)
                if (walk.free != (1 << (n + 1)) - 2 or any(walk.links) or any(walk.slots)):
                    raise SystemExit(f"Nonempty graph after drain {drains + 1}")
                drains += 1
            runs += 1
            steps += walk.steps
            reuses += walk.reuses
    if reuses < drains - runs:
        raise SystemExit("Missing reuse after empty root sets")
    print(f"ok   sequences, seed={SEED + 1}: {runs} runs, {steps} transitions, "
          f"{drains} root drains, {reuses} label reuses")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__,
                                     formatter_class=argparse.RawDescriptionHelpFormatter)
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--replay", nargs="+", metavar="ARG",
                      help="DIGITS SLOT VALUE [SLOT VALUE ...] in one atomic operation")
    mode.add_argument("--chain", type=int, choices=CHAINS)
    parser.add_argument("--free", type=int, default=0, metavar="MASK")
    parser.add_argument("--mutant", choices=[m for *_, m in WITNESSES if m])
    args = parser.parse_args()
    if args.free and not args.replay:
        parser.error("--free requires --replay")
    if args.replay:
        digits, *updates = args.replay
        if (len(digits) not in range(2, 2 * MAX_LABEL + 3, 2) or not digits.isdecimal()
                or not updates or len(updates) % 2):
            parser.error("expected 2..20 digits in pairs, then one or more SLOT VALUE pairs")
        state = tuple(map(int, digits))
        size = len(state) // 2 - 1
        links = index_links(state) if max(state) <= size else None
        if links is None or oracle(state) != (state, links, args.free):
            parser.error("invalid targets, unreachable nodes or uncleared vacant slots")
        edits = {}
        for index, target in zip(updates[::2], updates[1::2]):
            if (not 1 <= len(index) <= 2 or len(target) != 1 or not (index + target).isdecimal()
                    or int(index) >= len(state) or int(target) > min(size + 1, MAX_LABEL)):
                parser.error("slot or target out of bounds")
            if args.free & (1 << (int(index) // 2)):
                parser.error("cannot write through a vacant owner")
            if int(index) in edits:
                parser.error("each slot may be written only once per batch")
            edits[int(index)] = int(target)
        print("ok   (slots, incoming slot masks, free node mask):",
              check(state, links, tuple(edits.items()), args.mutant, args.free))
    elif args.chain:
        print(f"ok   chain n={args.chain}: {chain(args.chain, args.mutant)} transitions")
    elif args.mutant:
        parser.error("--mutant requires --replay or --chain")
    else:
        check_witnesses()
        scope_exits()
        exhaustive()
        sampled()
        print(f"ok   chains {CHAINS}: {sum(map(chain, CHAINS))} transitions")
        sequences()
