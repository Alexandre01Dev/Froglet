using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The IL tier's typed representations — records as generated structs, and the rest as they land — against the
/// virtual machine: the same output, the same error code, and the refined compilation actually used rather than
/// silently abandoned for the unrefined one.
/// </summary>
public sealed class IlTypedRepresentationTests
{
    [Theory]
    [InlineData("""
        record Vec { x: Int, y: Int }
        record Body { position: Vec, velocity: Vec, mass: Int, name: String }
        fun advance(body: Body): Body {
            var p = body.position;
            return body with { position: Vec(x: p.x + body.velocity.x, y: p.y + body.velocity.y) };
        }
        fun describe(v: Vec): String { return "(" + str(v.x) + ", " + str(v.y) + ")"; }
        var b = Body(position: Vec(x: 1, y: 2), velocity: Vec(x: 3, y: -1), mass: 5, name: "frog");
        var i = 0;
        while (i < 4) { b = advance(b); i += 1; }
        print(str(b));
        print(describe(b.position));
        print(str(b.position == Vec(x: 13, y: -2)));
        print(str(b == advance(b)));
        """)]
    [InlineData("""
        record Vec { x: Int, y: Int }
        fun describe(v: Vec): String { return "(" + str(v.x) + ", " + str(v.y) + ")"; }
        List<Vec> vs = [];
        vs.add(Vec(x: 1, y: 2));
        vs.add(Vec(x: 7, y: 8));
        for (v in vs) { print(describe(v)); }
        print(str(vs));
        var m = {"a": Vec(x: 3, y: 4)};
        print(str(m["a"]));
        Any boxed = vs[0];
        print(str(boxed));
        fun takeAny(value: Any): Vec { return value; }
        print(describe(takeAny(Vec(x: 9, y: 9))));
        fun pick(flag: Bool): Any {
            if (flag) { return Vec(x: 1, y: 1); }
            return "no";
        }
        Vec checked = pick(true);
        print(describe(checked));
        print(str(vs[1] is Vec));
        """)]
    [InlineData("""
        record Opt { v: Int?, s: String? }
        record Node { value: Int, next: Node? }
        record Mixed { f: Float, small: Int8, b: Bool, tags: List<Int> }
        var o = Opt(v: null, s: "x");
        print(str(o));
        var o2 = o with { v: 4 };
        print(str(o2.v ?? -1));
        var n = Node(value: 1, next: Node(value: 2, next: null));
        print(str(n));
        print(str(n.next ?? n));
        var m = Mixed(f: 2, small: 7, b: true, tags: [1, 2]);
        print(str(m));
        m.tags.add(3);
        print(str(m.tags));
        var m2 = m with { f: 1.5 };
        print(str(m2.f * 2));
        print(str(m == m2));
        var counter = 0;
        fun bump(r: Opt): Opt {
            counter += 1;
            return r with { v: counter };
        }
        var x = bump(o);
        x = bump(x);
        print(str(x));
        var fns = [fun(r: Opt): Int? { return r.v; }];
        print(str(fns[0](x) ?? -1));
        class Holder { var held: Opt? = null; }
        var h = Holder();
        h.held = x;
        print(str(h.held ?? o));
        """)]
    [InlineData("""
        record R { a: Int, b: String }
        fun safe(n: Int): R {
            try {
                if (n > 2) { throw Error("big"); }
                return R(a: n, b: "ok");
            } catch (e) {
                return R(a: -1, b: e.message);
            }
        }
        print(str(safe(1)));
        print(str(safe(5)));
        fun bad(v: Any): R {
            try {
                return v;
            } catch (e) {
                return R(a: 0, b: "caught");
            }
        }
        print(str(bad(R(a: 3, b: "x"))));
        print(str(bad("nope")));
        """)]
    public void Records_AgreeWithTheVm(string source) => AssertSameAsVm(source);

    [Theory]
    [InlineData("""
        record Vec { x: Int, y: Int }
        fun describe(v: Vec): String { return str(v.x); }
        fun pick(flag: Bool) {
            if (flag) { return Vec(x: 1, y: 1); }
            return "no";
        }
        print(describe(pick(true)));
        print(describe(pick(false)));
        """, "FLET2005")]
    [InlineData("""
        record Vec { x: Int, y: Int }
        fun asVec(value: Any): Vec { return value; }
        print(str(asVec(Vec(x: 2, y: 3)).y));
        print(str(asVec(42).y));
        """, "FLET2006")]
    [InlineData("""
        record Person { age: Int }
        fun pick(flag: Bool) {
            if (flag) { return "old"; }
            return 1;
        }
        var p = Person(age: pick(false));
        print(str(p.age));
        var q = Person(age: pick(true));
        """, "FLET2005")]
    [InlineData("""
        record A { x: Int }
        record B { x: Int }
        fun readA(value: Any): Int {
            A a = value;
            return a.x;
        }
        print(str(readA(A(x: 1))));
        print(str(readA(B(x: 2))));
        """, "FLET2005")]
    public void RecordContracts_FailLikeTheVm(string source, string code)
    {
        (string vmOutput, string? vmCode) = RunVm(source);
        Assert.Equal(code, vmCode);
        AssertSameAsVm(source);
        Assert.NotNull(vmOutput);
    }

    [Theory]
    [InlineData("""
        class Counter {
            var value: Int = 0;
            var steps: Int = 0;
            var log: List<Int> = [];
            var label: String = "c";
            fun add(amount: Int): Int {
                this.value = this.value + amount;
                this.steps += 1;
                this.log.add(amount);
                return this.value;
            }
            fun reset(): Void {
                this.value = 0;
            }
        }
        var c = Counter();
        var d = Counter();
        c.add(3);
        c.add(4);
        d.add(10);
        print(str(c.value) + " " + str(c.steps) + " " + str(c.log) + " " + c.label);
        c.reset();
        print(str(c.value));
        print(str(c));
        print(str(d));
        print(str(c == d));
        print(str(c == c));
        Any any = d;
        print(str(any));
        List<Counter> all = [c, d];
        for (x in all) { x.add(1); }
        print(str(c.value) + " " + str(d.value));
        var m = {"k": c};
        print(str(m["k"].value));
        """)]
    [InlineData("""
        interface Shape {
            fun area(): Int
            fun name(): String
        }
        class Square : Shape {
            var side: Int = 0;
            init(side: Int) { this.side = side; }
            fun area(): Int { return this.side * this.side; }
            fun name(): String { return "square"; }
        }
        class Rect : Shape {
            var width: Int = 0;
            var height: Int = 0;
            init(width: Int, height: Int) {
                this.width = width;
                this.height = height;
            }
            fun area(): Int { return this.width * this.height; }
            fun name(): String { return "rect"; }
            fun toString(): String { return "Rect(" + str(this.width) + "x" + str(this.height) + ")"; }
        }
        fun total(shapes: List<Shape>): Int {
            Int sum = 0;
            for (s in shapes) { sum += s.area(); }
            return sum;
        }
        fun describe(s: Shape): String { return s.name() + "=" + str(s.area()); }
        List<Shape> shapes = [Square(3), Rect(2, 5), Square(1)];
        print(str(total(shapes)));
        for (s in shapes) { print(describe(s)); }
        print(str(shapes[1]));
        Shape first = shapes[0];
        print(str(first.area()));
        """)]
    [InlineData("""
        abstract class Animal {
            var name: String = "?";
            var legs: Int = 4;
            fun speak(): String { return this.name + " makes a sound"; }
            fun describe(): String { return this.speak() + " on " + str(this.legs) + " legs"; }
        }
        class Dog extends Animal {
            var tricks: Int = 0;
            init(name: String) { this.name = name; }
            fun speak(): String { return this.name + " barks"; }
        }
        class Bird extends Animal {
            init(name: String) {
                this.name = name;
                this.legs = 2;
            }
        }
        class Puppy extends Dog {
            init(name: String) { this.name = name + " jr"; }
            fun speak(): String { return this.name + " yips"; }
        }
        List<Animal> zoo = [Dog("rex"), Bird("tweety"), Puppy("rex")];
        for (a in zoo) { print(a.describe()); }
        Dog d = Dog("fido");
        d.tricks += 2;
        print(str(d.tricks) + " " + d.speak());
        Animal a = d;
        print(a.speak());
        """)]
    [InlineData("""
        class Node {
            var value: Int = 0;
            var next: Node? = null;
            init(value: Int) { this.value = value; }
        }
        var head = Node(1);
        head.next = Node(2);
        var n = head.next ?? head;
        print(str(n.value));
        class Acc {
            var total: Float = 0;
            var items: Map<String, Int> = {};
            fun bump(by: Float): Float {
                this.total += by;
                return this.total;
            }
        }
        var acc = Acc();
        acc.bump(1.5);
        acc.bump(2);
        print(str(acc.total));
        acc.items["a"] = 1;
        print(str(acc.items));
        var f = fun(x: Acc): Float { return x.bump(1); };
        print(str(f(acc)));
        class Pair {
            var a: Int = 1;
            var b: Int = 2;
            fun equals(other: Pair): Bool { return this.a == other.a; }
            fun hashCode(): Int { return this.a; }
        }
        var p = Pair();
        var q = Pair();
        q.b = 9;
        print(str(p == q));
        Map<Pair, Int> lookup = Map<Pair, Int>();
        lookup[p] = 1;
        print(str(lookup[q]));
        print(str(p));
        """)]
    public void Classes_AgreeWithTheVm(string source) => AssertSameAsVm(source);

    [Theory]
    [InlineData("""
        class Box {
            var value: Int = 0;
            fun set(v: Any): Void { this.value = v; }
        }
        var b = Box();
        b.set(3);
        print(str(b.value));
        b.set("no");
        """, "FLET2403")]
    [InlineData("""
        class Box { var value: Int = 0; }
        fun read(b: Box): Int { return b.value; }
        fun pick(flag: Bool): Any {
            if (flag) { return Box(); }
            return 5;
        }
        print(str(read(pick(true))));
        print(str(read(pick(false))));
        """, "FLET2005")]
    public void ClassContracts_FailLikeTheVm(string source, string code)
    {
        (_, string? vmCode) = RunVm(source);
        Assert.Equal(code, vmCode);
        AssertSameAsVm(source);
    }

    /// <summary>
    /// Structs as .NET value types: a mutation through a method or a field lands where the virtual machine's
    /// shared object would have it — the local, a list element, a class field, a nested struct, a captured
    /// cell — and identities drawn by struct copies keep every later identity where the VM puts it.
    /// </summary>
    [Theory]
    [InlineData("""
        struct Vec2 {
            Int x = 0;
            Int y = 0;
            fun translate(dx: Int, dy: Int): Void {
                this.x += dx;
                this.y += dy;
            }
            fun sum(): Int { return this.x + this.y; }
        }
        fun moved(value: Vec2): Vec2 {
            value.translate(1, 2);
            return value;
        }
        Vec2 a = Vec2();
        Vec2 b = a;
        b.translate(5, 5);
        print(str(a) + " " + str(b));
        Vec2 c = moved(b);
        print(str(b) + " " + str(c));
        c.x = 100;
        print(str(c.x) + " " + str(c.sum()));
        List<Vec2> list = [a, b, c];
        list[0].translate(7, 7);
        print(str(list));
        print(str(a));
        Vec2 first = list[0];
        first.translate(1, 1);
        print(str(list[0]) + " " + str(first));
        print(str(a == Vec2()));
        print(str(b == list[1]));
        class Holder {
            var pos: Vec2;
            init() { this.pos = Vec2(); }
        }
        var h = Holder();
        h.pos.translate(3, 4);
        print(str(h.pos));
        Vec2 taken = h.pos;
        taken.translate(1, 0);
        print(str(h.pos) + " " + str(taken));
        var counter = Holder();
        print(str(counter));
        """)]
    [InlineData("""
        struct Inner {
            Int v = 1;
            fun bump(): Void { this.v += 1; }
        }
        struct Outer {
            Inner inner;
            init() { this.inner = Inner(); }
            Int n = 0;
            List<Int> log = [];
            fun bumpInner(): Void {
                this.inner.bump();
                this.n += 1;
                this.log.add(this.n);
            }
        }
        Outer o = Outer();
        o.bumpInner();
        o.inner.bump();
        Outer p = o;
        p.bumpInner();
        print(str(o) + " / " + str(p));
        print(str(o.log) + " " + str(p.log));
        class Thing { var id: Int = 0; }
        var t = Thing();
        print(str(t));
        """)]
    [InlineData("""
        struct Inner {
            Int v = 1;
            fun bump(): Void { this.v += 1; }
        }
        struct Outer {
            Inner inner;
            init() { this.inner = Inner(); }
        }
        Outer o = Outer();
        print(str(o));
        o.inner.bump();
        print(str(o));
        """)]
    [InlineData("""
        struct P {
            Int x = 0;
            fun inc(): Void { this.x += 1; }
        }
        P p = P();
        var f = fun(): Int {
            p.inc();
            return p.x;
        };
        print(str(f()));
        print(str(f()));
        print(str(p.x));
        P q = p;
        q.inc();
        print(str(p.x) + " " + str(q.x));
        """)]
    public void Structs_AgreeWithTheVm(string source) => AssertSameAsVm(source);

    /// <summary>A struct copied on assignment, on a by-value call and on return allocates nothing.</summary>
    [Fact]
    public void Structs_AllocateNothingPerIteration() => AssertNoAllocationPerIteration("""
        // Structs: a value type with a mutating method, copied on assignment and on a by-value call.
        // A benchmark-suite kernel: the suite prepends `Int iterationCount = N;` and reads the global `checksum`.

        struct Vec2 {
            Int x = 0;
            Int y = 0;

            fun translate(dx: Int, dy: Int): Void {
                this.x += dx;
                this.y += dy;
            }
        }

        fun moved(value: Vec2): Vec2 {
            value.translate(1, 2);
            return value;
        }

        fun kernel(iterations: Int): Int {
            Vec2 position = Vec2();
            Int checksum = 0;
            Int index = 0;
            while (index < iterations) {
                Vec2 copy = position;
                copy.translate(index % 3, 1);
                position = moved(copy);
                if (position.x > 10000) {
                    position.x = 0;
                }
                if (position.y > 10000) {
                    position.y = 0;
                }
                checksum += position.x + position.y;
                index += 1;
            }
            return checksum;
        }
        """);

    /// <summary>
    /// Lists and maps through the inline paths: indexed reads and writes, compound assignment through an element
    /// reference, negative indexes, iteration, the standard members, and their errors.
    /// </summary>
    [Theory]
    [InlineData("""
        List<Int> values = [];
        Int i = 0;
        while (i < 10) {
            values.add(i * 3);
            i += 1;
        }
        values[2] = 100;
        values[3] += 5;
        values[-1] = 7;
        print(str(values) + " " + str(values.length));
        Int sum = 0;
        for (v in values) { sum += v; }
        print(str(sum));
        Map<String, Int> counts = {};
        counts["a"] = 1;
        counts["b"] = counts["a"] + 1;
        counts["a"] += 10;
        print(str(counts) + " " + str(counts.containsKey("a")) + " " + str(counts.containsKey("z")) + " " + str(counts.length));
        Map<Int, Int> m = Map<Int, Int>();
        m[3] = 4;
        print(str(m[3]));
        String s = "frog";
        print(str(s.length));
        List<List<Int>> grid = [[1, 2], [3]];
        grid[0][1] = 9;
        grid[1].add(4);
        print(str(grid));
        Set<Int> set = Set<Int>();
        set.add(3);
        set.add(3);
        print(str(set) + " " + str(set.length));
        """)]
    [InlineData("""
        List<Any> xs = [];
        xs.add(1);
        xs.add(2);
        xs.add("three");
        xs[0] = 4.5;
        print(str(xs) + " " + str(xs.length));
        List<Int> ys = [1, 2, 3];
        ys.add(4);
        ys[0] = 10;
        ys[1] += 5;
        print(str(ys) + " " + str(ys.pop()) + " " + str(ys));
        var zs = [1, "a", 2];
        print(str(zs));
        List<Int> big = [];
        Int i = 0;
        while (i < 100) {
            big.add(i);
            i += 1;
        }
        Int s = 0;
        for (v in big) { s += v; }
        print(str(s) + " " + str(big[99]) + " " + str(big[-1]));
        print(str(big == big) + " " + str([1, 2] == [1, 2]));
        List<Float> fs = [1.5, 2.5];
        fs.add(3);
        print(str(fs));
        """)]
    public void Collections_AgreeWithTheVm(string source) => AssertSameAsVm(source);

    [Theory]
    [InlineData("""
        List<Int> values = [1, 2, 3];
        values[5] = 1;
        """, "FLET2501")]
    [InlineData("""
        List<Int> values = [1, 2, 3];
        print(str(values[-2]));
        print(str(values[3]));
        """, "FLET2501")]
    [InlineData("""
        List<Int> values = [1, 2, 3];
        for (v in values) {
            if (v == 2) { values.add(9); }
        }
        """, "FLET2504")]
    [InlineData("""
        Map<String, Int> m = {};
        print(str(m["missing"]));
        """, "FLET2502")]
    public void CollectionErrors_FailLikeTheVm(string source, string code)
    {
        (_, string? vmCode) = RunVm(source);
        Assert.Equal(code, vmCode);
        AssertSameAsVm(source);
    }

    /// <summary>
    /// An object of a generated class held as its base class (returned, passed, cast with <c>as</c>), and a base
    /// class passed where a class deriving from it is expected: the refined compilation keeps them, the upcast
    /// emitting nothing and the downcast repeating the virtual machine's contract, its error included. Before, one
    /// such conversion anywhere in a module made the whole module compile unrefined: the self-hosted compiler's
    /// parser called every method by name.
    /// </summary>
    [Theory]
    [InlineData("""
        abstract class Node {
            abstract fun describe(): String;
        }
        abstract class Expr extends Node { }
        class Num extends Expr {
            var value: Int;
            init(value: Int) { this.value = value; }
            override fun describe(): String { return "num " + str(this.value); }
        }
        class Name extends Expr {
            var text: String;
            init(text: String) { this.text = text; }
            override fun describe(): String { return "name " + this.text; }
        }
        class Assign extends Node {
            var target: Name;
            var value: Expr;
            init(target: Name, value: Expr) { this.target = target; this.value = value; }
            override fun describe(): String { return this.target.describe() + " = " + this.value.describe(); }
        }
        class Arm {
            var value: Expr?;
            init(value: Expr?) { this.value = value; }
            fun result(): Node { return this.value as Expr; }
            fun asExpr(): Expr { return Num(7); }
        }
        fun build(left: Expr, right: Expr): Node {
            if (left is Name name) { return Assign(name, right); }
            return right;
        }
        print(Arm(Num(3)).result().describe());
        print(Arm(null).asExpr().describe());
        print(build(Name("x"), Num(1)).describe());
        print(build(Num(2), Num(1)).describe());
        """, null)]
    [InlineData("""
        abstract class Expr { abstract fun describe(): String; }
        class Num extends Expr {
            var value: Int;
            init(value: Int) { this.value = value; }
            override fun describe(): String { return "num " + str(this.value); }
        }
        class Name extends Expr {
            var text: String;
            init(text: String) { this.text = text; }
            override fun describe(): String { return "name " + this.text; }
        }
        class Assign {
            var target: Name;
            init(target: Name) { this.target = target; }
        }
        fun build(left: Expr): Assign { return Assign(left as Name); }
        print(build(Name("x")).target.describe());
        print(build(Num(1)).target.describe());
        """, "FLET2012")]
    public void ClassUpcastsAndCheckedDowncasts_StayRefined(string source, string? code)
    {
        (_, string? vmCode) = RunVm(source);
        Assert.Equal(code, vmCode);
        AssertSameAsVm(source);
    }

    /// <summary>
    /// A field whose contract is an enum, a class or a Result is checked as the virtual machine checks it, after
    /// a store of the right type has been accepted (the IL keeps what a contract accepted): a value of another
    /// enum, another class or a Result carrying the wrong payload is still refused, through Any.
    /// </summary>
    [Theory]
    [InlineData("""
        enum Kind { Dot, Comma }
        enum Other { Dot }
        class Token {
            var kind: Kind;
            init(kind: Kind) { this.kind = kind; }
        }
        fun wrong(): Any { return Other.Dot; }
        Token token = Token(Kind.Dot);
        token.kind = Kind.Comma;
        print(token.kind == Kind.Comma);
        token.kind = wrong();
        print("stored");
        """, "FLET2403")]
    [InlineData("""
        class Dog { fun name(): String { return "dog"; } }
        class Cat { fun name(): String { return "cat"; } }
        class Owner {
            var pet: Dog;
            init(pet: Dog) { this.pet = pet; }
        }
        fun wrong(): Any { return Cat(); }
        Owner owner = Owner(Dog());
        owner.pet = Dog();
        print(owner.pet.name());
        owner.pet = wrong();
        print("stored");
        """, "FLET2403")]
    [InlineData("""
        class Box {
            var result: Result<Int, String>;
            init(result: Result<Int, String>) { this.result = result; }
        }
        fun wrong(): Any { return Ok("text"); }
        Box box = Box(Ok(1));
        box.result = Ok(2);
        print("first");
        box.result = wrong();
        print("stored");
        """, "FLET2403")]
    [InlineData("""
        enum Kind { Dot, Comma }
        class Token {
            var kind: Kind;
            var value: Any?;
            init(kind: Kind, value: Any? = null) { this.kind = kind; this.value = value; }
        }
        Int index = 0;
        Int commas = 0;
        while (index < 50) {
            Kind kind = Kind.Dot;
            if (index % 3 == 0) { kind = Kind.Comma; }
            Token token = Token(kind, index);
            if (token.kind == Kind.Comma) { commas += 1; }
            index += 1;
        }
        print(commas);
        """, null)]
    public void FieldContracts_StillCheckedAfterAnAcceptedStore(string source, string? code)
    {
        (_, string? vmCode) = RunVm(source);
        Assert.Equal(code, vmCode);
        AssertSameAsVm(source);
    }

    private const string ManyOverrides = """
        abstract class Shape {
            fun scale(k: Int): Int { return k; }
            abstract fun name(): String;
        }
        class S0 extends Shape { override fun scale(k: Int): Int { return k * 2; }
            override fun name(): String { return "s0"; } }
        class S1 extends Shape { override fun scale(k: Int): Int { return k * 3; }
            override fun name(): String { return "s1"; } }
        class S2 extends Shape { override fun scale(k: Int): Int { return k * 4; }
            override fun name(): String { return "s2"; } }
        class S3 extends Shape { override fun scale(k: Int): Int { return k * 5; }
            override fun name(): String { return "s3"; } }
        class S4 extends Shape { override fun scale(k: Int): Int { return k * 6; }
            override fun name(): String { return "s4"; } }
        class S5 extends Shape { override fun scale(k: Int): Int { return k * 7; }
            override fun name(): String { return "s5"; } }
        class S6 extends Shape { override fun scale(k: Int): Int { return k * 8; }
            override fun name(): String { return "s6"; } }
        class S7 extends Shape { override fun scale(k: Int): Int { return k * 9; }
            override fun name(): String { return "s7"; } }
        class S8 extends Shape { override fun scale(k: Int): Int { return k * 10; }
            override fun name(): String { return "s8"; } }
        class Plain extends Shape { override fun name(): String { return "plain"; } }
        class Deeper extends S3 { override fun scale(k: Int): Int { return -k; } }
        fun shapes(): List<Shape> {
            List<Shape> all = [];
            all.add(S0()); all.add(S1()); all.add(S2()); all.add(S3()); all.add(S4()); all.add(S5());
            all.add(S6()); all.add(S7()); all.add(S8()); all.add(Plain()); all.add(Deeper());
            return all;
        }
        """;

    /// <summary>
    /// A method more classes implement than a chain of type tests tries: the call jumps through a table indexed by
    /// the receiver's class id, to each class's own implementation (inherited, overridden, overridden again), as the
    /// virtual machine finds it — and calls it directly, with nothing allocated, where it used to call it by name.
    /// </summary>
    [Fact]
    public void ManyOverrides_DispatchLikeTheVm() => AssertSameAsVm(ManyOverrides + "\n" + """
        Int total = 0;
        String names = "";
        for (shape in shapes()) {
            total += shape.scale(10);
            names += shape.name() + " ";
        }
        print(str(total));
        print(names);
        """);

    [Fact]
    public void ManyOverrides_AllocateNothingPerCall() => AssertNoAllocationPerIteration(ManyOverrides + "\n" + """
        fun kernel(iterations: Int): Int {
            List<Shape> all = shapes();
            Int total = 0;
            Int index = 0;
            while (index < iterations) {
                Shape shape = all[index % all.length];
                total += shape.scale(index);
                index += 1;
            }
            return total;
        }
        """);

    private const string CapturedReceiver = """
        class Counter {
            var total: Int = 0;
            var label: String = "c";
            fun add(k: Int): Int { this.total += k; return this.total; }
            fun scaled(f: Float, loud: Bool): String {
                if (loud) { return this.label + str(f * 2.0); }
                return this.label;
            }
            fun reset() { this.total = 0; }
        }
        """;

    /// <summary>
    /// A local a closure captures is a shared cell, so a method called on it goes by name through the runtime
    /// helper: the arguments and the result converted as the method's wrapper takes and gives them.
    /// </summary>
    [Fact]
    public void CapturedReceiver_CallsByNameLikeTheVm() => AssertSameAsVm(CapturedReceiver + "\n" + """
        Counter counter = Counter();
        var peek = fun(): Int { return counter.total; };
        print(str(counter.add(3)));
        print(str(counter.add(4)));
        print(counter.scaled(1.5, true));
        print(counter.scaled(1.5, false));
        counter.reset();
        print(str(peek()));
        """);

    /// <summary>
    /// A call by name allocates its argument array, and boxes only what its wrapper takes or gives as a scalar
    /// (here the Int argument and result): 152 bytes. It used to box every argument, copy the method's parameter
    /// list for each of them and build an object array too: 448 bytes.
    /// </summary>
    [Fact]
    public void CapturedReceiver_CallByNameAllocatesLittle()
    {
        FletHost host = CreateHost(TextWriter.Null);
        FletCompilationResult compilation = FletCompilation.Create(CapturedReceiver + "\n" + """
            fun kernel(iterations: Int): Int {
                Counter counter = Counter();
                var peek = fun(): Int { return counter.total; };
                Int index = 0;
                while (index < iterations) {
                    counter.add(index % 7);
                    index += 1;
                }
                return peek();
            }
            """).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        FletIlCompilationResult il = new FletIlCompiler(compilation.Module!, host).CompileFunction("kernel");
        Assert.True(il.IsSuccess, il.Reason?.ToString());
        Func<long, long> kernel = il.Function!.CreateDelegate<Func<long, long>>();
        Assert.Equal(RunVmKernel(compilation, host, 1000), kernel(1000));
        kernel(2000);
        long perCall = (Allocated(() => kernel(2000)) - Allocated(() => kernel(1000))) / 1000;
        Assert.True(perCall <= 160, $"A call by name allocated {perCall} bytes.");
    }

    /// <summary>
    /// A List of Ints is held as longs: building, rewriting and iterating one allocates what a
    /// <c>List&lt;long&gt;</c> does, and storing anything else in it moves it to the general form, invisibly.
    /// </summary>
    [Fact]
    public void IntLists_GrowLikeAListOfLong()
    {
        const string source = """
            fun kernel(iterations: Int): Int {
                List<Int> values = [];
                Int index = 0;
                while (index < iterations) {
                    values.add(index % 97);
                    index += 1;
                }
                Int total = 0;
                for (value in values) { total += value; }
                return total;
            }
            """;
        FletHost host = CreateHost(TextWriter.Null);
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        FletIlCompilationResult il = new FletIlCompiler(compilation.Module!, host).CompileFunction("kernel");
        Assert.True(il.IsSuccess, il.Reason?.ToString());
        Func<long, long> kernel = il.Function!.CreateDelegate<Func<long, long>>();
        Assert.Equal(RunVmKernel(compilation, host, 4096), kernel(4096));
        long allocated = Allocated(() => kernel(4096));
        // 4 + 8 + ... + 4096 longs, the list and its iteration: well under the 24 bytes a FletValue element takes.
        Assert.True(allocated < 4096 * 8 * 3, $"A List<Int> of 4096 elements allocated {allocated} bytes.");
    }

    /// <summary>Optional values and dynamic Ints through the inline null test, contract and arithmetic.</summary>
    [Theory]
    [InlineData("""
        fun lookup(index: Int): Int? {
            if (index % 3 == 0) { return null; }
            return index % 97;
        }
        Int total = 0;
        Int i = 0;
        while (i < 20) {
            Int? found = lookup(i);
            total += found ?? 5;
            if (found != null) { total += 1; }
            if (null == found) { total += 100; }
            i += 1;
        }
        print(str(total));
        Any a = 3;
        Any b = "x";
        Int big = 9223372036854775800;
        print(str(a + 4) + " " + str(4 * a) + " " + str(a - a));
        Float? f = null;
        f = 2.5;
        print(str(f ?? 0));
        Int? n = null;
        Any m = n ?? 7;
        print(str(m));
        """)]
    public void Optionals_AgreeWithTheVm(string source) => AssertSameAsVm(source);

    [Theory]
    [InlineData("""
        fun pick(flag: Bool): Any {
            if (flag) { return 3; }
            return "x";
        }
        Int x = pick(true);
        print(str(x));
        Int y = pick(false);
        """, "FLET2005")]
    public void InlineContracts_FailLikeTheVm(string source, string code)
    {
        (_, string? vmCode) = RunVm(source);
        Assert.Equal(code, vmCode);
        AssertSameAsVm(source);
    }

    private const string ShowNullable = """
        fun showI(v: Int?): String {
            if (v == null) { return "null"; }
            return str(v ?? 0);
        }
        fun showB(v: Bool?): String {
            if (v == null) { return "null"; }
            return str(v ?? false);
        }
        fun showF(v: Float?): String {
            if (v == null) { return "null"; }
            return str(v ?? 0.0);
        }
        """;

    /// <summary>
    /// Int?, Float? and Bool? held as .NET nullables: returns, parameters, Int widened into Float?, presence tests
    /// on either side, <c>??</c>, values read out of lists, maps and record fields, a referenced local (kept
    /// uniform) and a captured one.
    /// </summary>
    [Theory]
    [InlineData("""
        fun half(value: Float?): Float { return (value ?? 1.5) / 2; }
        fun flip(flag: Bool?): Bool? {
            if (flag == null) { return null; }
            return !(flag ?? false);
        }
        fun describe(value: Int?): String {
            if (value != null) { return "some " + showI(value); }
            return "none";
        }
        print(describe(4), describe(null));
        print(half(3.0), half(null), half(4));
        print(showB(flip(true)), showB(flip(false)), showB(flip(null)));
        Int? a = 5;
        Int? b = null;
        print(showI(a), showI(b), a == null, b == null, a != null, null != b);
        a = b;
        print(showI(a));
        Float? f = 3;
        print(showF(f));
        List<Int?> xs = [1, null, 3];
        Int? first = xs[0];
        Int? second = xs[1];
        print(showI(first), showI(second), (first ?? 0) + (second ?? 10));
        Map<String, Int?> m = {"a": 1, "b": null};
        Int? ma = m["a"];
        print(showI(ma), showI(m["b"]));
        """)]
    [InlineData("""
        record Box { value: Int? }
        fun unwrap(box: Box): Int { return box.value ?? -1; }
        print(unwrap(Box(value: 3)), unwrap(Box(value: null)));
        fun same(a: Int?, b: Int?): Bool { return a == b; }
        print(same(1, 1), same(null, null), same(1, null), same(null, 2));
        fun take(value: Int?): Int { return value ?? -1; }
        Any ok = 7;
        Any? none = null;
        print(take(ok), take(none));
        """)]
    [InlineData("""
        fun bump(ref value: Int?): Void { value = (value ?? 0) + 1; }
        Int? counter = null;
        bump(ref counter);
        bump(ref counter);
        print(showI(counter));
        fun makeCounter(): fun(): Int {
            Int? seen = null;
            return fun(): Int {
                seen = (seen ?? 0) + 1;
                return seen ?? 0;
            };
        }
        var next = makeCounter();
        next();
        print(next());
        """)]
    [InlineData("""
        fun count(limit: Int): Int {
            Int? best = null;
            Int i = 0;
            while (i < limit) {
                if (best == null || (best ?? 0) < i % 7) { best = i % 7; }
                i += 1;
            }
            return best ?? -1;
        }
        print(count(0), count(20));
        fun twice(v: Int): Int { return v * 2; }
        fun scaled(v: Float): Float { return v * 1.5; }
        Int? maybe = 21;
        if (maybe != null) { print(twice(maybe), scaled(maybe)); }
        Bool? flag = true;
        if (flag ?? false) { print("flag"); }
        Float? ratio = 0.5;
        print((ratio ?? 0.0) * 4);
        """)]
    public void NullableScalars_AgreeWithTheVm(string source) => AssertSameAsVm(ShowNullable + "\n" + source);

    [Theory]
    [InlineData("""
        Any wrong = "x";
        Int? n = wrong;
        """, "FLET2005")]
    [InlineData("""
        fun take(value: Int?): Int { return value ?? -1; }
        Any wrong = 2.5;
        print(take(wrong));
        """, "FLET2005")]
    public void NullableScalarContracts_FailLikeTheVm(string source, string code)
    {
        (_, string? vmCode) = RunVm(source);
        Assert.Equal(code, vmCode);
        AssertSameAsVm(source);
    }

    /// <summary>Contracts no kind test answers, checked through the checker the generated module holds.</summary>
    [Theory]
    [InlineData("""
        fun pick(flag: Bool): Any {
            if (flag) { return [1, 2, 3]; }
            return {"a": 1};
        }
        Int total = 0;
        Int i = 0;
        while (i < 5) {
            List<Int> ok = pick(true);
            total += ok.length;
            i += 1;
        }
        print(str(total));
        List<Int> bad = pick(false);
        """, "FLET2005")]
    [InlineData("""
        fun pick(flag: Bool): Any {
            if (flag) { return {"a": 1}; }
            return fun(x: Int): Int => x;
        }
        Map<String, Int> ok = pick(true);
        print(str(ok["a"]));
        Map<String, Int> bad = pick(false);
        """, "FLET2005")]
    public void GeneralContracts_FailLikeTheVm(string source, string code)
    {
        (_, string? vmCode) = RunVm(source);
        Assert.Equal(code, vmCode);
        AssertSameAsVm(source);
    }

    [Fact]
    public void NullableScalars_AllocateNothingPerIteration() => AssertNoAllocationPerIteration("""
        fun lookup(index: Int): Int? {
            if (index % 3 == 0) { return null; }
            return index % 97;
        }
        fun kernel(iterations: Int): Int {
            Int total = 0;
            Int i = 0;
            while (i < iterations) {
                Int? found = lookup(i);
                total += found ?? 5;
                if (found != null) { total += 1; }
                i += 1;
            }
            return total;
        }
        """);

    /// <summary>
    /// Enums as generated variant classes and Result through its inline contract: construction, matching,
    /// payloads, equality, map keys, display, and the contracts' errors.
    /// </summary>
    [Theory]
    [InlineData("""
        enum Shape { Circle(Int), Rect(Int, Int), Label(String), Empty }
        enum Direction { North, East, South, West }
        fun area(shape: Shape): Int {
            return match (shape) {
                Shape.Circle(radius) => 3 * radius * radius,
                Shape.Rect(width, height) => width * height,
                Shape.Label(text) => text.length,
                Shape.Empty => 0
            };
        }
        fun turn(direction: Direction): Direction {
            return match (direction) {
                Direction.North => Direction.East,
                Direction.East => Direction.South,
                Direction.South => Direction.West,
                Direction.West => Direction.North
            };
        }
        List<Shape> shapes = [Shape.Circle(2), Shape.Rect(3, 4), Shape.Label("frog"), Shape.Empty];
        Int total = 0;
        for (s in shapes) { total += area(s); }
        print(str(total));
        print(str(shapes));
        print(str(Shape.Circle(2) == Shape.Circle(2)) + " " + str(Shape.Circle(2) == Shape.Rect(2, 2)) + " " + str(Shape.Empty == Shape.Empty));
        Direction d = Direction.North;
        Int i = 0;
        while (i < 6) {
            d = turn(d);
            i += 1;
        }
        print(str(d));
        Map<Direction, Int> seen = Map<Direction, Int>();
        seen[Direction.East] = 1;
        seen[turn(Direction.North)] = seen[Direction.East] + 1;
        print(str(seen));
        """)]
    public void Enums_AgreeWithTheVm(string source) => AssertSameAsVm(source);

    [Theory]
    [InlineData("""
        fun parse(value: Int): Result<Int, String> {
            if (value % 10 == 0) {
                return Err("multiple of ten");
            }
            return Ok(value * 2);
        }
        fun combine(a: Int, b: Int): Result<Int, String> {
            var left = parse(a)?;
            var right = parse(b)?;
            return Ok(left + right);
        }
        Int checksum = 0;
        Int index = 0;
        while (index < 30) {
            match (combine(index % 7, index % 13)) {
                Ok(value) => { checksum += value; },
                Err(message) => { checksum += message.length; }
            }
            index += 1;
        }
        print(str(checksum));
        print(str(combine(1, 2)) + " " + str(combine(10, 2)));
        fun bad(flag: Bool): Result<Int, String> {
            Any v = "not an int";
            if (flag) { return Ok(v); }
            return Ok(1);
        }
        print(str(bad(false)));
        print(str(bad(true)));
        """, "FLET2005")]
    [InlineData("""
        enum Box { Full(Int), Empty }
        fun pick(flag: Bool): Any {
            if (flag) { return 3; }
            return "x";
        }
        print(str(Box.Full(pick(true))));
        print(str(Box.Full(pick(false))));
        """, "FLET2005")]
    [InlineData("""
        enum Shape { Circle(Int), Rect(Int, Int), Empty }
        enum Other { Circle(Int), Empty }
        fun area(shape: Shape): Int {
            return match (shape) {
                Shape.Circle(radius) => radius,
                Shape.Rect(width, height) => width * height,
                Shape.Empty => 0
            };
        }
        fun pick(index: Int): Any {
            if (index == 0) { return Shape.Rect(2, 3); }
            if (index == 1) { return Shape.Empty; }
            return Other.Circle(5);
        }
        Shape first = pick(0);
        Shape second = pick(1);
        print(str(area(first) + area(second)));
        Shape third = pick(2);
        print(str(area(third)));
        """, "FLET2005")]
    public void SumTypeContracts_FailLikeTheVm(string source, string code)
    {
        (_, string? vmCode) = RunVm(source);
        Assert.Equal(code, vmCode);
        AssertSameAsVm(source);
    }

    /// <summary>Native functions and String members called through the stack buffer, and their errors.</summary>
    [Theory]
    [InlineData("""
        Int total = 0;
        Int i = 0;
        while (i < 50) {
            String name = "frog" + str(i % 10);
            String label = "${name}:${i % 7}";
            total += label.length;
            if (label.contains("7")) { total += 1; }
            total += label.indexOf(":");
            if (label.startsWith("frog1")) { total += 2; }
            i += 1;
        }
        print(str(total));
        String text = "  Hello Frog  ";
        print(text.trim().toUpper() + "|" + text.substring(2, 5) + "|" + text.replace("o", "0"));
        print(str(text.endsWith("  ")) + " " + str(str(3.5)) + " " + str(true));
        """)]
    public void DirectNativeCalls_AgreeWithTheVm(string source) => AssertSameAsVm(source);

    [Theory]
    [InlineData("""
        String s = "frog";
        print(s.substring(10, 2));
        """, "FLET3002")]
    public void DirectNativeCalls_FailLikeTheVm(string source, string code)
    {
        (_, string? vmCode) = RunVm(source);
        Assert.Equal(code, vmCode);
        AssertSameAsVm(source);
    }

    /// <summary>A long-lived object whose methods read and write its fields allocates nothing per call.</summary>
    [Fact]
    public void MethodCalls_AllocateNothingPerIteration() => AssertNoAllocationPerIteration("""
        class Counter {
            var value: Int = 0;
            var steps: Int = 0;
            fun add(amount: Int): Int {
                this.value = this.value + amount;
                this.steps = this.steps + 1;
                return this.value;
            }
            fun reset(): Void {
                this.value = 0;
            }
        }
        fun kernel(iterations: Int): Int {
            Counter counter = Counter();
            Int checksum = 0;
            Int index = 0;
            while (index < iterations) {
                counter.add(index % 97);
                if (counter.value > 100000) {
                    checksum += counter.value;
                    counter.reset();
                }
                index += 1;
            }
            return checksum + counter.value + counter.steps;
        }
        """);

    /// <summary>
    /// A record built and updated in a loop never leaves its struct: twice the iterations allocate exactly what
    /// the shorter run allocates, so nothing is allocated per iteration.
    /// </summary>
    [Theory]
    [InlineData("""
        record State { position: Int, velocity: Int, steps: Int }
        fun step(state: State): State {
            var next = state with { position: state.position + state.velocity, steps: state.steps + 1 };
            if (next.position > 1000) {
                return next with { velocity: -1 };
            }
            if (next.position < 0) {
                return next with { velocity: 1 };
            }
            return next;
        }
        fun kernel(iterations: Int): Int {
            var state = State(position: 0, velocity: 1, steps: 0);
            Int index = 0;
            while (index < iterations) { state = step(state); index += 1; }
            return state.position * 1000000 + state.steps;
        }
        """)]
    [InlineData("""
        record Vec { x: Int, y: Int }
        record Body { position: Vec, velocity: Vec, mass: Int }
        fun advance(body: Body): Body {
            var position = body.position;
            return body with { position: Vec(x: position.x + body.velocity.x, y: position.y + body.velocity.y) };
        }
        fun kernel(iterations: Int): Int {
            var body = Body(position: Vec(x: 0, y: 0), velocity: Vec(x: 3, y: -2), mass: 5);
            Int checksum = 0;
            Int index = 0;
            while (index < iterations) {
                body = advance(body);
                if (body.position.x > 1000) { body = body with { velocity: Vec(x: -3, y: body.velocity.y) }; }
                checksum += body.position.x + body.mass;
                index += 1;
            }
            return checksum;
        }
        """)]
    public void LocalRecords_AllocateNothingPerIteration(string source) => AssertNoAllocationPerIteration(source);

    [Fact]
    public void AClassReadAsItsBaseClassKeepsTheModuleRefined() => AssertSameAsVm("""
        // A subclass returned, passed, stored and cast up to a base class: the generated .NET classes derive as the
        // Froglet ones do, so each is the same reference, and none may make the module fall back to uniform values.
        class Node {
            init() { }
            fun kind(): Int { return 0; }
        }
        class Leaf extends Node {
            Int value;
            init(value: Int) { this.value = value; }
            override fun kind(): Int { return this.value; }
        }
        class Branch extends Node {
            Leaf? left;
            Node? parent;
            init(left: Leaf?) { this.left = left; }
            override fun kind(): Int { return 100; }
            fun first(): Node {
                if (this.left == null) { return this; }
                return this.left as Leaf;
            }
        }
        class Holder {
            Leaf leaf;
            init(leaf: Leaf) { this.leaf = leaf; }
        }
        fun widen(leaf: Leaf): Node { return leaf; }
        fun leafValue(leaf: Leaf): Int { return leaf.value; }
        // Down again where the virtual machine checks a contract: an `is` binding passed on, built into an object
        // and returned, each as the derived class the binding proved.
        fun narrowed(node: Node): Int {
            if (node is Leaf leaf) { return leafValue(leaf) + Holder(leaf).leaf.value; }
            return -1;
        }
        fun asLeaf(node: Node): Leaf {
            if (node is Leaf leaf) { return leaf; }
            return Leaf(0);
        }
        fun total(node: Node): Int { return node.kind(); }
        Node stored = Leaf(3);
        var branch = Branch(Leaf(5));
        branch.parent = Leaf(11);
        Node local = branch;
        print(branch.first().kind(), Branch(null).first().kind(), total(Leaf(7)), widen(Leaf(9)).kind(), stored.kind());
        print(local.kind(), (branch.parent ?? stored).kind());
        print(narrowed(Leaf(4)), narrowed(branch), asLeaf(stored).value, asLeaf(branch).value);
        """);

    internal static void AssertSameAsVm(string source)
    {
        (string vmOutput, string? vmCode) = RunVm(source);
        (string ilOutput, string? ilCode, string? refinementFailure) = RunIl(source);
        Assert.Null(refinementFailure);
        Assert.Equal(vmOutput, ilOutput);
        Assert.Equal(vmCode, ilCode);
    }

    internal static void AssertNoAllocationPerIteration(string source)
    {
        FletHost host = CreateHost(TextWriter.Null);
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        FletIlCompilationResult il = new FletIlCompiler(compilation.Module!, host).CompileFunction("kernel");
        Assert.True(il.IsSuccess, il.Reason?.ToString());
        Assert.Null(FletIlCompiler.LastRefinementFailure);
        Func<long, long> kernel = il.Function!.CreateDelegate<Func<long, long>>();
        long vmChecksum = RunVmKernel(compilation, host, 1000);
        Assert.Equal(vmChecksum, kernel(1000));
        kernel(2000);
        long shortRun = Allocated(() => kernel(1000));
        long longRun = Allocated(() => kernel(2000));
        Assert.Equal(shortRun, longRun);
    }

    private static long RunVmKernel(FletCompilationResult compilation, FletHost host, long iterations)
    {
        FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        FletExecutionResult result = vm.InvokeFunction("kernel", [FletValue.FromInteger(iterations)]);
        Assert.True(result.IsSuccess, result.Error?.ToString());
        return result.Value.AsInteger();
    }

    private static long Allocated(Action action)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        action();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    private static FletHost CreateHost(TextWriter output) => new FletHostBuilder()
        .AddModule(new StandardFletModule(output), exposeGlobally: true).Build();

    private static (string Output, string? Code) RunVm(string source)
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult result = vm.Execute();
        return (output.ToString(), result.IsSuccess ? null : result.Error!.Code);
    }

    private static (string Output, string? Code, string? RefinementFailure) RunIl(string source)
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        FletIlModuleCompilationResult il = new FletIlCompiler(compilation.Module!, host).CompileModule();
        string? refinementFailure = FletIlCompiler.LastRefinementFailure;
        Assert.True(il.IsSuccess, il.Reason?.ToString());
        using FletIlCompiledModule module = il.Module!;
        try
        {
            module.Initialize();
            return (output.ToString(), null, refinementFailure);
        }
        catch (Exception exception)
        {
            Exception inner = exception is System.Reflection.TargetInvocationException { InnerException: { } cause }
                ? cause
                : exception;
            int index = inner.Message.IndexOf("FLET", StringComparison.Ordinal);
            string code = index >= 0 && inner.Message.Length >= index + 8
                ? inner.Message.Substring(index, 8)
                : inner.GetType().Name;
            return (output.ToString(), code, refinementFailure);
        }
    }
}
