"""LentPrograms.py <native frog> <scratch folder> [<first seed> <programs>]

Programs made at random, of functions that mix locals given what a list or an object holds, what the caller holds, and small records
put in a cell for an Any. What each one has to print is worked out here, without Froglet. `frog run` prints it, and so does the program built
natively: with the usual thresholds, and with a collection at every chance over memory that is scribbled on. It holds as many bytes after its
fourth turn as after its second.
"""
from pathlib import Path
import os
import random
import subprocess
import sys
import tempfile

HEAD = """include std.memory as memory;
record Pair { name: String, n: Int }
record Other { name: String, n: Int, m: Int }
class Holder { var any: Any = 0; var pair: Pair? = null; var next: Holder? = null; }
fun size(v: Any?): Int {
    if (v is Pair) { return v.name.length + v.n; }
    if (v is Other) { return v.name.length + v.n + v.m; }
    if (v is String) { return v.length; }
    return -1;
}
fun noise(i: Int): Int { return "some noise ${i} in the place of the cell, of the heap".length + "other noise ${i * 7} in the place of the cell".length; }
fun same(p: Any): Any { return p; }
fun known(p: Any): Any { return p as Pair; }
fun boxed(p: Pair): Any { return p; }
fun wrap(p: Pair, o: Other, c: Bool): Any {
    if (c) { return p; }
    return o;
}
fun first(l: List<Any>): Any { return l[0]; }
"""
TAIL = """fun holder(i: Int): Holder {
    Holder h = Holder();
    h.any = Pair(name: "held ${i} by the holder", n: i);
    h.pair = Pair(name: "pair ${i} of the holder", n: i);
    return h;
}
fun fresh(i: Int): List<Any> { return [Pair(name: "element ${i} of the list", n: i), "text ${i} of the list"]; }
"""
LOCALS = ["a", "b", "k", "j"]
FUNCTIONS = 120


def pair(name, n):
    return "Pair", name, n


def other(name, n, m):
    return "Other", name, n, m


def size(value):
    return len(value) if isinstance(value, str) else len(value[1]) + sum(value[2:])


def noise(i):
    return len(f"some noise {i} in the place of the cell, of the heap") + len(f"other noise {i * 7} in the place of the cell")


# Each expression with what it is worth: `v` has the locals and the parameters, `h.any`, `h.pair`, `l0` and `l1` among them.
FIRST = {
    "x": lambda v: v["x"], "y": lambda v: v["y"], "l[0]": lambda v: v["l0"], "l[1]": lambda v: v["l1"], "h.any": lambda v: v["h.any"],
    "same(x)": lambda v: v["x"], "p": lambda v: v["p"], "o": lambda v: v["o"], "boxed(p)": lambda v: v["p"],
    "wrap(p, o, c)": lambda v: v["p"] if v["c"] else v["o"],
}
VALUES = {
    **FIRST, "known(l[0])": lambda v: v["l0"], "wrap(p, o, !c)": lambda v: v["o"] if v["c"] else v["p"], "first(l)": lambda v: v["l0"],
    "(h.pair as Pair)": lambda v: v["h.pair"], "boxed(h.pair as Pair)": lambda v: v["h.pair"],
    'Pair(name: "new ${i}", n: i)': lambda v: pair(f"new {v['i']}", v["i"]), "(l[0] as Pair)": lambda v: v["l0"],
    "(l[0] as Pair).name": lambda v: v["l0"][1],
}


def value(r, depth=0):
    if depth < 2 and r.random() < 0.2:
        (one, first), (two, second) = value(r, depth + 1), value(r, depth + 1)
        return f"(if (c) {one} as Any else {two} as Any)", lambda v: first(v) if v["c"] else second(v)
    one = r.choice(list(VALUES) + LOCALS * 3)
    return one, VALUES.get(one) or (lambda v: v[one])


def store(r, names, chosen=None):
    name, (text, worth) = r.choice(names), chosen or value(r)
    return f"{name} = {text};", lambda v: v.update({name: worth(v)})


def statement(r):
    q = r.random()
    if q < 0.62:
        return store(r, LOCALS if q < 0.55 else ["x", "y"])
    if q < 0.70:
        (one, first), (two, second) = store(r, LOCALS), store(r, LOCALS)
        return f"if (c) {{ {one} }} else {{ {two} }}", lambda v: (first if v["c"] else second)(v)
    if q < 0.78:
        # Never entered: only what the compiler makes of a loop.
        return f"while (t < 0) {{ {store(r, LOCALS)[0]} }}", lambda v: None
    if q < 0.84:
        return "t += noise(i);", lambda v: v.update(t=v["t"] + noise(v["i"]))
    if q < 0.88:
        return 'l[0] = Pair(name: "changed ${i} in the list", n: i);', lambda v: v.update(l0=pair(f"changed {v['i']} in the list", v["i"]))
    if q < 0.92:
        return ('h.any = Pair(name: "changed ${i} in the holder", n: i);',
                lambda v: v.update({"h.any": pair(f"changed {v['i']} in the holder", v["i"])}))
    name = r.choice(LOCALS)
    return f"t += size({name}) + noise(i);", lambda v: v.update(t=v["t"] + size(v[name]) + noise(v["i"]))


def body(r):
    """The lines of a function, and what it gives for the turn `i`."""
    firsts = [(name, r.choice(list(FIRST))) for name in LOCALS]
    steps = [statement(r) for _ in range(r.randint(3, 9))]

    def worth(i):
        v = {"x": pair(f"all {i}", i), "y": other(f"all other {i}", 1, 2), "p": pair(f"param {i}", i), "o": other(f"other {i}", 1, 2),
             "h.any": pair(f"held {i} by the holder", i), "h.pair": pair(f"pair {i} of the holder", i),
             "l0": pair(f"element {i} of the list", i), "l1": f"text {i} of the list", "c": i % 2 == 0, "i": i, "t": 0}
        for name, text in firsts:
            v[name] = FIRST[text](v)
        for _, step in steps:
            step(v)
        return (v["t"] + noise(i)) * 31 + size(v["a"]) + size(v["b"]) * 3 + size(v["k"]) * 5 + size(v["j"]) * 7

    lines = [f"Any {name} = {text};" for name, text in firsts] + ["var t = 0;"] + [text for text, _ in steps]
    return lines + ["t += noise(i);", "return t * 31 + size(a) + size(b) * 3 + size(k) * 5 + size(j) * 7;"], worth


def program(seed):
    """The text of a program, and the lines it has to print."""
    r = random.Random(seed)
    text = HEAD
    calls, worths = [], []
    for f in range(FUNCTIONS):
        lines, worth = body(r)
        worths.append(worth)
        text += f"fun f{f}(x: Any, y: Any, p: Pair, o: Other, h: Holder, l: List<Any>, c: Bool, i: Int): Int {{\n    "
        text += "\n    ".join(lines) + "\n}\n"
        calls.append(f'    print({f}, i, f{f}(all[0], all[1], Pair(name: "param ${{i}}", n: i), Other(name: "other ${{i}}", n: 1, m: 2), '
                     "holder(i), fresh(i), i % 2 == 0, i));")
    text += TAIL + "fun turn(i: Int) {\n"
    text += '    List<Any> all = [Pair(name: "all ${i}", n: i), Other(name: "all other ${i}", n: 1, m: 2)];\n' + "\n".join(calls) + "\n}\n"
    # The same digits in both turns that are compared.
    return text + """turn(1); turn(2);
memory.collect();
Int before = memory.bytes();
turn(3); turn(4);
memory.collect();
Int kept = memory.bytes() - before;
if (kept != 0) { print("kept", kept); }
""", [f"{f} {i} {worths[f](i)}" for i in range(1, 5) for f in range(FUNCTIONS)]


def main():
    frog, scratch = Path(sys.argv[1]).resolve(), Path(sys.argv[2]).resolve()
    first, count = (int(a) for a in sys.argv[3:5]) if len(sys.argv) > 4 else (200, 3)
    for seed in range(first, first + count):
        with tempfile.TemporaryDirectory(dir=scratch, prefix="lent-programs.") as work:
            env = {k: v for k, v in os.environ.items() if not k.startswith("FROGLET_")}
            env.update(HOME=work, USERPROFILE=work, NO_COLOR="1")
            text, lines = program(seed)
            Path(work, "main.flet").write_text(text)

            def run(*cmd, **more):
                return subprocess.run(cmd, cwd=work, env={**env, **more}, capture_output=True, text=True, timeout=300)

            built = run(frog, "build", "--release", "--native", "--no-cache", "--gc-warning", "off", "main.flet", "-o", "main")
            if built.returncode:
                print(built.stdout, built.stderr, sep="\n", file=sys.stderr)
                raise SystemExit(3)
            hard = {"FROGLET_GC_THRESHOLD": "1", "FROGLET_POOL_CAPACITY": "0", "MallocScribble": "1", "MallocPreScribble": "1", "MALLOC_PERTURB_": "165"}
            native = str(Path(work, "main"))
            for what, got in (("frog run", run(frog, "run", "--quiet", "--gc-warning", "off", "main.flet")), ("native", run(native)),
                              ("native, a collection at every chance", run(native, **hard))):
                said = got.stdout.splitlines()
                if got.returncode or said != lines:
                    differ = next((f"line {n}: {a!r}, not {b!r}" for n, (a, b) in enumerate(zip(said, lines), 1) if a != b), said[-1:])
                    raise SystemExit(f"FAIL seed {seed}, {what}: exit {got.returncode}, {len(said)} lines of {len(lines)}, {differ}")
    print(f"ok   {count} programs of {FUNCTIONS} functions: what each local lends is there until it is read, and nothing is left")


main()
