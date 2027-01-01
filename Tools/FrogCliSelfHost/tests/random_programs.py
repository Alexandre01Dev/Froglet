"""python3 -I random_programs.py <seed> <out.flet>: a Froglet program drawn at random (the same one for a seed), which ends
whatever it draws and prints what each of its functions gives. Two writers of its code must make it print the same
(RandomPrograms.sh)."""
import random
import sys

# What every program starts with.
HEAD = '''struct Pair { Int x = 0; Int y = 0
    fun move(dx: Int, dy: Int): Void { this.x += dx; this.y += dy; }
    fun sum(): Int { return this.x + this.y; } }
struct Mix { Int n = 0; Float f = 0.0; Bool b = false; }
record Row { a: Int, b: Int, name: String }
record Point { x: Float, y: Float }
enum Shape { Circle(Int), Rect(Int, Int), Named(String), Empty }
class Node { var value: Int = 0
    var text: String = ""
    var next: Node? = null
    init(value: Int, text: String) { this.value = value; this.text = text; }
    fun add(n: Int): Int { this.value = (this.value + n) % 100003; return this.value; }
    fun both(other: Node): Int { return this.value * 3 + other.value; } }
interface Area { fun area(): Int }
class Base { var k: Int = 1
    init(k: Int) { this.k = k; }
    fun of(n: Int): Int { return n + this.k; } }
class Higher extends Base { var z: Float = 0.5
    init(k: Int) { super(k); this.z = k * 0.5; }
    override fun of(n: Int): Int { return n * 2 - this.k; } }
fun adder(by: Int): fun(Int): Int { return fun(n: Int): Int => n + by; }
fun chosen(n: Int): String { return match (n % 5) { 0 => "zero", 1 => "one", 2 => "deux", _ => "many" }; }
class Square : Area { var side: Int = 0
    init(side: Int) { this.side = side; }
    fun area(): Int { return this.side * this.side; } }
class Flat : Area { var w: Int = 0
    var h: Int = 0
    init(w: Int, h: Int) { this.w = w; this.h = h; }
    fun area(): Int { return this.w * this.h; } }
fun abs(n: Int): Int { return if (n < 0) 0 - n else n; }
fun least(a: Int, b: Int): Int { return if (a < b) a else b; }
fun most(a: Int, b: Int): Int { return if (a < b) b else a; }
fun apply(f: fun(Int): Int, value: Int): Int { return f(value); }
fun twice(f: fun(Int): Int, value: Int): Int { return f(f(value) % 1009); }
fun bump(ref value: Int, amount: Int): Void { value += amount; }
fun moved(value: Pair): Pair { value.move(1, 2); return value; }
fun swapped(value: Pair): Pair { Pair other = value; other.x = value.y; other.y = value.x; return other; }
fun measure(shape: Shape): Int { return match (shape) { Shape.Circle(r) => 3 * r, Shape.Rect(w, h) => w * 7 + h, Shape.Named(s) => s.length, Shape.Empty => 1 }; }
fun maybe(n: Int): Int? { if (n % 3 == 0) { return null; }; return n % 97; }
fun parse(n: Int): Result<Int, String> { if (n % 5 == 0) { return Err("five"); }; return Ok(n * 2); }
fun checked(n: Int): Int { if (n % 11 == 3) { throw Error("ELEVEN", "three"); }; return n; }
Int counter = 0;
fun tick(): Int { counter = (counter + 1) % 1000; return counter; }
'''

class Drawn:
    """One program. int, bool, float... give an expression of that type, `d` deep in another; stmt gives the lines of a
    statement. vars: the variables in reach, each with its type and whether it can be written."""

    def __init__(g, seed):
        g.r = random.Random(seed)
        g.n = 0
        g.fns = []

    def name(g, p):
        g.n += 1
        return f'{p}{g.n}'

    def pick(g, t, write=False):
        xs = [n for n, k, w in g.vars if k == t and (w or not write)]
        return g.r.choice(xs) if xs else None

    def small(g):
        return str(g.r.choice([0, 1, 2, 3, 5, 7, 8, 10, 16, 31, 64, 97, 100, 255, 256, 1000, 4095, 65536]))

    def int(g, d=0):
        r = g.r
        c = r.random()
        if d > 3 or c < 0.16:
            v = g.pick('Int')
            return v if v and r.random() < 0.75 else g.small()
        a = lambda: g.int(d + 1)
        k = r.randrange(43)
        if k < 3:
            return f'({a()} + {a()})'
        if k < 5:
            return f'({a()} - {a()})'
        if k == 5:
            return f'({a()} % 1009 * ({a()} % 97))'
        if k == 6:
            return f'({a()} % {r.choice([2, 3, 4, 5, 7, 8, 10, 16, 97, 100, 1000, 1024])})'
        if k == 7:
            return f'({a()} / {r.choice([1, 2, 3, 4, 7, 8, 10, 100, -3])})'
        if k == 8:
            return f'(({a()}) % {r.choice([1, 8, 256, 65536])})'
        if k == 9:
            return f'(({a()}) - ({a()}))'
        if k == 10:
            return f'(({a()} % 1024) * {2 ** r.randrange(0, 12)})'
        if k == 11:
            return f'(({a()}) / {2 ** r.randrange(0, 20)})'
        if k == 12:
            return f'(if ({g.bool(d + 1)}) {a()} else {a()})'
        if k == 13:
            return f'abs({a()} % 100000)'
        if k == 14:
            return f"{r.choice(['least', 'most'])}({a()}, {a()})"
        if k == 15:
            v = g.pick('Pair')
            return f"{v}.{r.choice(['x', 'y', 'sum()'])}" if v else a()
        if k == 16:
            v = g.pick('Row')
            return f"{v}.{r.choice(['a', 'b', 'name.length'])}" if v else a()
        if k == 17:
            v = g.pick('Node')
            return r.choice([f'{v}.value', f'{v}.add({a()} % 1000)', f'{v}.text.length', f'({v}.next?.value ?? 4)']) if v else a()
        if k == 18:
            v = g.pick('List<Int>')
            return r.choice([f'{v}.length', f'{v}[abs({a()} % 100000) % {v}.length]', f'{v}[-1]']) if v else a()
        if k == 19:
            v = g.pick('String')
            return f'{v}.length' if v else a()
        if k == 20:
            v = g.pick('fun')
            return r.choice([f'{v}({a()} % 5000)', f'apply({v}, {a()} % 5000)', f'twice({v}, {a()} % 5000)']) if v else a()
        if k == 21 and g.fns:
            return f'{r.choice(g.fns)}({a()} % 50, {a()} % 9)' if g.depth < 2 and r.random() < 0.3 else a()
        if k == 22:
            return f'(maybe({a()} % 1000) ?? {g.small()})'
        if k == 23:
            return f'measure({g.shape(d + 1)})'
        if k == 24:
            return f"moved({g.pair(d + 1)}).{r.choice(['x', 'y'])}"
        if k == 25:
            v = g.pick('Mix')
            return f'{v}.n' if v else a()
        if k == 26:
            return 'tick()'
        if k == 27:
            return f'Int({g.float(d + 1)} % 1000.0)'
        if k == 28:
            v = g.pick('Area')
            return f'{v}.area()' if v else a()
        if k == 29:
            v = g.pick('Map<String, Int>')
            return f'({v}["k" + str({a()} % 7)] ?? 3)' if False else f'{v}.length' if v else a()
        if k == 29 and r.random() < 0.9:
            v = g.pick('List<Row>')
            return r.choice([f'{v}.length', f"{v}[abs({a()} % 100000) % {v}.length].{r.choice('ab')}"]) if v else a()
        if k == 33:
            v = g.pick('List<Pair>')
            return f"{v}[abs({a()} % 100000) % {v}.length].{r.choice(['x', 'y', 'sum()'])}" if v else a()
        if k == 34:
            v = g.pick('Map<String, Int>')
            w = g.small()
            return r.choice([f'{v}.length', f'(if ({v}.containsKey("k{w}")) {v}["k{w}"] else 3)']) if v else a()
        if k == 35:
            v = g.pick('Int32')
            return f'{v}' if v else a()
        if k == 36:
            v = g.pick('UInt8')
            return f'{v}' if v else a()
        if k == 37:
            v = g.pick('Base')
            return f'{v}.of({a()} % 5000)' if v else a()
        if k == 38:
            return f'adder({a()} % 1000)({a()} % 1000)'
        if k == 39:
            return f'chosen(abs({a()} % 1000)).length'
        if k == 40:
            v = g.pick('Row?')
            return f'({v}?.a ?? {g.small()})' if v else a()
        if k == 30:
            return f'checked(abs({a()} % 1000))' if g.caught else a()
        return f'({a()} * {r.choice([2, 3, 4, 5, 8, 10, -1, -2])})'

    def bool(g, d=0):
        r = g.r
        k = r.randrange(12)
        if d > 3 or k < 5:
            return f"{g.int(d + 1)} {r.choice(['<', '<=', '>', '>=', '==', '!='])} {g.int(d + 1)}"
        if k == 5:
            return f'({g.bool(d + 1)} && {g.bool(d + 1)})'
        if k == 6:
            return f'({g.bool(d + 1)} || {g.bool(d + 1)})'
        if k == 7:
            return f'!({g.bool(d + 1)})'
        if k == 8:
            return f"{g.float(d + 1)} {r.choice(['<', '<=', '>', '>='])} {g.float(d + 1)}"
        if k == 9:
            v = g.pick('Bool')
            return v or 'true'
        if k == 10:
            v = g.pick('String')
            return f'''{v}.contains("{r.choice('0123ab')}")''' if v else 'false'
        return f"{g.string(d + 1)} {r.choice(['==', '!='])} {g.string(d + 1)}"

    def float(g, d=0):
        r = g.r
        k = r.randrange(11)
        if d > 3 or k < 2:
            return g.pick('Float') or r.choice(['0.5', '1.0', '2.25', '-3.5', '1000.0', '0.1'])
        if k == 2:
            return f'({g.float(d + 1)} + {g.float(d + 1)})'
        if k == 3:
            return f'({g.float(d + 1)} - {g.float(d + 1)})'
        if k == 4:
            return f'({g.float(d + 1)} % 1000.0 * ({g.float(d + 1)} % 10.0))'
        if k == 5:
            return f"({g.float(d + 1)} / {r.choice(['2.0', '4.0', '3.0', '0.5'])})"
        if k == 6:
            return f'Float({g.int(d + 1)} % 100000)'
        if k == 7:
            v = g.pick('Mix')
            return f'{v}.f' if v else '0.75'
        if k == 8:
            v = g.pick('Point')
            return f"{v}.{r.choice('xy')}" if v else '1.5'
        if k == 9:
            return f'(if ({g.bool(d + 1)}) {g.float(d + 1)} else {g.float(d + 1)})'
        return f'({g.float(d + 1)} * 0.5)'

    def string(g, d=0):
        r = g.r
        k = r.randrange(8)
        v = g.pick('String')
        if d > 3 or k < 3:
            return v or r.choice(['"a"', '"b2"', '""', '"long enough to be held elsewhere"'])
        if k == 3:
            return f'str({g.int(d + 1)})'
        if k == 4:
            return f'''("{r.choice('abc')}" + str({g.int(d + 1)} % 100))'''
        if k == 5:
            return '"${%s}:${%s}"' % (g.plain('Int'), g.plain('Int'))
        if k == 6:
            w = g.pick('Row')
            return f'{w}.name' if w else '"r"'
        return f'(if ({g.bool(d + 1)}) {g.string(d + 1)} else {g.string(d + 1)})'

    def plain(g, t):
        return g.pick(t) or '7'

    def pair(g, d=0):
        r = g.r
        v = g.pick('Pair')
        k = r.randrange(5)
        if v and (k < 2 or d > 3):
            return v
        if v and k == 2:
            return f"{r.choice(['moved', 'swapped'])}({v})"
        return 'Pair()'

    def shape(g, d=0):
        k = g.r.randrange(5)
        if k == 0:
            return 'Shape.Empty'
        if k == 1:
            return f'Shape.Circle({g.int(d + 1)} % 1000)'
        if k == 2:
            return f'Shape.Named({g.string(d + 1)})'
        if k == 3:
            return f'Shape.Rect({g.int(d + 1)} % 1000, {g.int(d + 1)} % 1000)'
        return g.pick('Shape') or 'Shape.Empty'

    def body(g, ind, budget, loop):
        held = list(g.vars)
        out = []
        for _ in range(g.r.randrange(1, budget + 1)):
            out += g.stmt(ind, budget, loop)
        g.vars = held
        return out

    def new(g, t, v, ind, mut=True):
        n = g.name({'Int': 'i', 'Bool': 'b', 'Float': 'f', 'String': 's', 'Pair': 'p', 'Mix': 'm', 'Row': 'w', 'Point': 'q', 'Node': 'o', 'Shape': 'h', 'Area': 'z', 'List<Int>': 'l', 'Map<String, Int>': 't', 'List<Row>': 'lr', 'List<Pair>': 'lp', 'Int32': 'n', 'UInt8': 'u', 'Base': 'c', 'Row?': 'wq'}[t])
        line = f'{ind}{t} {n} = {v};'
        g.vars.append((n, t, mut))
        return line

    def stmt(g, ind, budget, loop):
        r = g.r
        k = r.randrange(52)
        I = ind + '    '
        if k < 4:
            return [g.new('Int', f'{g.int()} % 1000003', ind)]
        if k == 4:
            return [g.new('Bool', g.bool(), ind)]
        if k == 5:
            return [g.new('Float', f'{g.float()} % 100000.0', ind)]
        if k == 6:
            return [g.new('String', g.string(), ind)]
        if k < 9:
            return [g.new('Pair', g.pair(), ind)]
        if k == 9:
            l = g.new('Mix', 'Mix()', ind)
            n = g.vars[-1][0]
            return [l, f'{ind}{n}.n = {g.int()} % 1000;', f'{ind}{n}.f = {g.float()} % 1000.0;']
        if k == 10:
            return [g.new('Row', f'Row(a: {g.int()} % 1000, b: {g.int()} % 1000, name: {g.string()})', ind)]
        if k == 11:
            return [g.new('Point', f'Point(x: {g.float()} % 1000.0, y: {g.float()} % 1000.0)', ind)]
        if k == 12:
            return [g.new('Node', f'Node({g.int()} % 1000, {g.string()})', ind)]
        if k == 13:
            return [g.new('Shape', g.shape(), ind)]
        if k == 14:
            return [g.new('Area', r.choice([f'Square({g.int()} % 1000)', f'Flat({g.int()} % 1000, {g.int()} % 1000)']), ind)]
        if k == 15:
            return [g.new('List<Int>', '[' + ', '.join((f'{g.int(2)} % 1000' for _ in range(r.randrange(1, 5)))) + ']', ind)]
        if k < 18:
            n = g.name('g')
            a = g.name('a')
            g.vars.append((a, 'Int', False))
            e = g.int(1)
            g.vars.pop()
            v = g.pick('Int', True)
            w = f'{v} = ({v} + {a}) % 100019; ' if v and r.random() < 0.5 else ''
            l = f'{ind}var {n} = fun({a}: Int): Int {{ {w}return {e} % 1000003; }};' if w or r.random() < 0.5 else f'{ind}var {n} = fun({a}: Int): Int => {e} % 1000003;'
            g.vars.append((n, 'fun', False))
            return [l]
        if k < 22:
            v = g.pick('Int', True)
            if v:
                return [f'{ind}{v} = {g.int()} % 1000003;' if r.random() < 0.5 else f"{ind}{v} = ({v} {r.choice('+-*')} {g.int()}) % 1000003;"]
        if k == 22:
            v = g.pick('Pair', True)
            if v:
                return [r.choice([f'{ind}{v}.move({g.int()} % 1000, {g.int()} % 1000);', f'{ind}{v}.x = {g.int()} % 1000;', f'{ind}{v}.y = {g.int()} % 1000;', f'{ind}{v} = {g.pair()};'])]
        if k == 23:
            v = g.pick('Float', True)
            if v:
                return [f'{ind}{v} = {g.float()} % 100000.0;']
        if k == 24:
            v = g.pick('String', True)
            if v:
                return [f'{ind}if ({v}.length < 40) {{ {v} += {g.string()}; }} else {{ {v} = {g.string(3)}; }}']
        if k == 25:
            v = g.pick('Row', True)
            if v:
                return [f"{ind}{v} = {v} with {{ {r.choice('ab')}: {g.int()} % 1000 }};"]
        if k == 26:
            v = g.pick('Node')
            if v:
                return [r.choice([f'{ind}{v}.value = {g.int()} % 1000;', f'{ind}{v}.text = {g.string()};', f'{ind}{v}.next = Node({g.int()} % 1000, "n");'])]
        if k == 27:
            v = g.pick('List<Int>')
            if v:
                return [f'{ind}if ({v}.length < 60) {{ {v}.add({g.int()} % 1000); }}', f'{ind}{v}[abs({g.int()} % 100000) % {v}.length] = {g.int()} % 1000;']
        if k == 28:
            v = g.pick('Int', True)
            if v:
                return [f'{ind}bump(ref {v}, {g.int()} % 1000);', f'{ind}{v} = {v} % 1000003;']
        if k == 29:
            v = g.pick('Int', True)
            if v:
                return [f'{ind}match (parse({g.int()} % 1000)) {{', f'{I}Ok(value) => {{ {v} = ({v} + value) % 1000003; }},', f'{I}Err(message) => {{ {v} = {v} - message.length; }}', f'{ind}}}']
        if k < 33 and budget > 1:
            a = g.body(I, budget - 1, loop)
            out = [f'{ind}if ({g.bool()}) {{'] + a
            if r.random() < 0.5:
                out += [f'{ind}}} else {{'] + g.body(I, budget - 1, loop)
            return out + [ind + '}']
        if k < 36 and budget > 1 and (g.loops < 3):
            g.loops += 1
            n = g.name('n')
            g.vars.append((n, 'Int', False))
            most = r.choice([2, 3, 5, 9, 17, 40]) if g.loops < 2 else r.choice([2, 3, 5])
            form = r.randrange(3)
            b = g.body(I, budget - 1, True)
            g.loops -= 1
            g.vars.pop()
            if form == 0:
                return [f'{ind}for ({n} in 0..{most}) {{'] + b + [ind + '}']
            head = [f'{ind}Int {n} = 0;', f'{ind}while ({n} < {most}) {{', f'{I}{n} += 1;']
            return head + b + [ind + '}']
        if k == 36 and loop:
            return [f"{ind}if ({g.bool()}) {{ {r.choice(['break', 'continue'])}; }}"]
        if k == 37 and r.random() < 0.5:
            return [f'{ind}if ({g.bool()}) {{ return {g.int()} % 1000003; }}']
        if k == 38 and budget > 1:
            was = g.caught
            g.caught = True
            b = g.body(I, budget - 1, loop)
            g.caught = was
            v = g.pick('Int', True)
            return [f'{ind}try {{'] + b + [f'{ind}}} catch (problem: Error) {{'] + ([f'{I}{v} = ({v} + problem.code.length) % 1000003;'] if v else [f'{I}tick();']) + [ind + '}']
        row = lambda: f'Row(a: {g.int(2)} % 1000, b: {g.int(2)} % 1000, name: {g.string(2)})'
        if k == 40:
            return [g.new('List<Row>', '[' + ', '.join((row() for _ in range(r.randrange(1, 4)))) + ']', ind)]
        if k == 41:
            return [g.new('List<Pair>', '[' + ', '.join((g.pair() for _ in range(r.randrange(1, 4)))) + ']', ind)]
        if k == 42:
            return [g.new('Map<String, Int>', 'Map<String, Int>()', ind), f'{ind}{g.vars[-1][0]}["k{g.small()}"] = {g.int()} % 1000;']
        if k == 43:
            return [g.new('Int32', f'{g.int()} % 30000', ind)]
        if k == 44:
            return [g.new('UInt8', f'abs({g.int()} % 256)', ind)]
        if k == 45:
            return [g.new('Base', r.choice(['Base', 'Higher']) + f'({g.int()} % 1000)', ind)]
        if k == 46:
            return [g.new('Row?', f'if ({g.bool()}) null else {row()}', ind)]
        if k == 47:
            v = g.pick('List<Row>')
            w = g.pick('List<Pair>')
            if v and r.random() < 0.5:
                return [f'{ind}if ({v}.length < 30) {{ {v}.add({row()}); }}', f'{ind}{v}[abs({g.int()} % 100000) % {v}.length] = {row()};']
            if w:
                return [f'{ind}if ({w}.length < 30) {{ {w}.add({g.pair()}); }}', f'{ind}{w}[abs({g.int()} % 100000) % {w}.length] = {g.pair()};']
        if k == 48:
            v = g.pick('Map<String, Int>')
            if v:
                return [f'{ind}{v}["k" + str({g.int()} % 20)] = {g.int()} % 1000;']
        if k == 49:
            v = g.pick('Int32', True)
            w = g.pick('UInt8', True)
            if v and r.random() < 0.5:
                return [f'{ind}{v} = ({v} * 3 + {g.int()} % 1000) % 30000;']
            if w:
                return [f'{ind}{w} = ({w} + abs({g.int()} % 200)) % 251;']
        if k >= 50 and budget > 1 and (g.loops < 3):
            v = g.pick(r.choice(['List<Row>', 'List<Pair>', 'List<Int>', 'Map<String, Int>']))
            to = g.pick('Int', True)
            if v and to:
                t = [k2 for n2, k2, _ in g.vars if n2 == v][0]
                n = g.name('e')
                g.loops += 1
                was = g.vars
                g.vars = [x for x in was if x[0] != v]
                if t == 'List<Int>':
                    g.vars.append((n, 'Int', False))
                if t == 'List<Row>':
                    g.vars.append((n, 'Row', False))
                if t == 'Map<String, Int>':
                    g.vars.append((n, 'String', False))
                b = g.body(I, budget - 1, True)
                g.vars = was
                g.loops -= 1
                e = {'List<Int>': n, 'List<Row>': f'{n}.a', 'List<Pair>': f'{n}.x', 'Map<String, Int>': f'{v}[{n}]'}[t]
                return [f'{ind}for ({n} in {v}) {{', f'{I}{to} = ({to} + {e}) % 1000003;'] + b + [ind + '}']
        v = g.pick('Int', True)
        return [f'{ind}{v} = ({v} + {g.int()}) % 1000003;'] if v else [g.new('Int', g.small(), ind)]

    def function(g):
        n = g.name('run')
        g.vars = [('a', 'Int', False), ('b', 'Int', False), ('total', 'Int', True)]
        g.loops = 0
        g.caught = False
        g.depth = 0
        out = [f'fun {n}(a: Int, b: Int): Int {{', '    Int total = a * 31 + b;']
        for _ in range(g.r.randrange(4, 11)):
            out += g.stmt('    ', 4, False)
        ends = []
        for v, t, _ in g.vars[2:]:
            e = {'Int': v, 'Bool': f'(if ({v}) 1 else 2)', 'Float': f'Int({v} % 1000.0)', 'String': f'{v}.length', 'Pair': f'{v}.sum()', 'Mix': f'({v}.n + Int({v}.f))', 'Row': f'({v}.a + {v}.b * 3)', 'Point': f'Int({v}.x + {v}.y)', 'Node': f'({v}.value + ({v}.next?.value ?? 1))', 'Shape': f'measure({v})', 'Area': f'{v}.area()', 'List<Int>': f'({v}.length + {v}[0] + {v}[-1])', 'fun': f'{v}(5)', 'List<Row>': f'({v}.length + {v}[-1].b)', 'List<Pair>': f'({v}.length + {v}[0].sum())', 'Map<String, Int>': f'{v}.length', 'Int32': v, 'UInt8': v, 'Base': f'{v}.of(3)', 'Row?': f'({v}?.b ?? 6)'}.get(t)
            if e:
                ends.append(e)
        out += [f'    total = (total * 7 + {e}) % 1000000007;' for e in ends] + ['    return total;', '}']
        g.fns.append(n)
        return '\n'.join(out)

    def program(g, many=10):
        fs = [g.function() for _ in range(many)]
        out = [HEAD] + fs
        out.append('fun shown(name: String, f: fun(Int, Int): Int): Void {\n    for (k in 0..6) {\n        try { print("${name} ${k}: ${f(k * 13 + 1, k)}"); } catch (problem: Error) { print("${name} ${k}: ${problem.code} ${problem.message}"); }\n    }\n}')
        out += [f'shown("{n}", {n});' for n in g.fns]
        return '\n'.join(out) + '\n'
if __name__ == '__main__':
    open(sys.argv[2], 'w').write(Drawn(int(sys.argv[1])).program())
