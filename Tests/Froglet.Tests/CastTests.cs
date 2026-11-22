using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Diagnostics;
using Froglet.Runtime;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Expression-level casts (<c>value as T</c>, <c>value as? T</c>) and class type patterns in <c>match</c>
/// (FROGLET_SPEC.md §7.1): the checker's rules and codes, and the same answer — failures included — on the
/// virtual machine, typed IL and the native C backend.
/// </summary>
public sealed class CastTests
{
    private const int Timeout = 180_000;

    /// <summary>The hierarchy every program below works with.</summary>
    private const string Hierarchy = """
        class Base { var hp: Int = 1; }
        class Enemy extends Base { var dmg: Int = 7; }
        class Boss extends Enemy { var phase: Int = 2; }
        class Other { var size: Int = 3; }
        interface Hittable { fun hit(): Int }
        class Target : Hittable { fun hit(): Int { return 5; } }
        struct Point { Int x = 0; }
        type UserId = Int
        record Box<T> { value: T }
        record Pair { left: Int, right: Int }
        enum Load { Idle, Ready(Int) }

        """;

    // ───────────────────────────── the checker ─────────────────────────────

    [Theory(Timeout = Timeout)]
    // Unrelated classes, a String to an Int, null to a non-nullable type, a newtype read through a cast.
    [InlineData("Other o = Other();\nvar e = o as Enemy;", "FLET1470")]
    [InlineData("var e = \"text\" as Int;", "FLET1470")]
    [InlineData("var e = null as Enemy;", "FLET1470")]
    [InlineData("UserId id = UserId(1);\nvar raw = id as Int;", "FLET1470")]
    [InlineData("Pair p = Pair(left: 1, right: 2);\nvar e = p as Enemy;", "FLET1470")]
    [InlineData("Load l = Load.Idle;\nvar e = l as Pair;", "FLET1470")]
    [InlineData("Other o = Other();\nvar e = o as? Enemy;", "FLET1470")]
    // A struct that does not implement the interface has no subclass that could.
    [InlineData("Point p = Point();\nvar h = p as Hittable;", "FLET1470")]
    // `as` is not a numeric conversion, in either direction.
    [InlineData("var x = 3.7 as Int;", "FLET1472")]
    [InlineData("var x = 3 as Float;", "FLET1472")]
    [InlineData("Int n = 3;\nvar x = n as Int32;", "FLET1472")]
    [InlineData("Float f = 2.0;\nvar d = f as Duration;", "FLET1472")]
    // The limits `is` has: a generic instance, a type parameter, a newtype.
    [InlineData("Any a = 1;\nvar b = a as Box<Int>;", "FLET1279")]
    [InlineData("Any a = 1;\nvar b = a as UserId;", "FLET1279")]
    [InlineData("fun first<T>(value: Any): T { return value as T; }", "FLET1279")]
    [InlineData("Any a = 1;\nvar b = a as Missing;", "FLET1214")]
    public Task AnImpossibleOrUntestableCastIsACompileError(string body, string code) => Run(() =>
    {
        FletCompilationResult compilation = Compile(Hierarchy + body);
        Assert.False(compilation.IsSuccess);
        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == code);
    });

    [Theory(Timeout = Timeout)]
    [InlineData("Enemy e = Enemy();\nvar b = e as Base;")]
    [InlineData("Enemy e = Enemy();\nvar b = e as Enemy;")]
    [InlineData("Target t = Target();\nvar h = t as Hittable;")]
    [InlineData("Enemy e = Enemy();\nvar b = e as Any;")]
    [InlineData("Enemy e = Enemy();\nvar b = e as Enemy?;")]
    [InlineData("Int n = 3;\nvar x = n as Number;")]
    [InlineData("Enemy e = Enemy();\nvar b = e as? Base;")]
    [InlineData("Enemy? e = null;\nvar b = e as? Enemy;")]
    public Task AnUpcastIsAWarningThatTheCastIsRedundant(string body) => Run(() =>
    {
        FletCompilationResult compilation = Compile(Hierarchy + body);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        Diagnostic warning = Assert.Single(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1471");
        Assert.Equal(FletDiagnosticSeverity.Warning, warning.Severity);
        Assert.Contains("redundant", warning.Message, StringComparison.Ordinal);
    });

    [Theory(Timeout = Timeout)]
    // A downcast, a cast from Any, from an interface, to an interface, from Number, out of a nullable, from Error.
    [InlineData("Base b = Enemy();\nvar e = b as Enemy;")]
    [InlineData("Any a = Enemy();\nvar e = a as Enemy;")]
    [InlineData("Hittable h = Target();\nvar t = h as Target;")]
    [InlineData("Base b = Base();\nvar h = b as Hittable;")]
    [InlineData("Hittable h = Target();\nvar e = h as Enemy;")]
    [InlineData("Number n = 3;\nvar i = n as Int;")]
    [InlineData("Enemy? e = Enemy();\nvar d = e as Enemy;")]
    [InlineData("Any a = 1;\nvar s = a as String;")]
    [InlineData("Any a = Pair(left: 1, right: 2);\nvar p = a as Pair;")]
    [InlineData("Any a = Load.Idle;\nvar l = a as Load;")]
    [InlineData("Any a = [1, 2];\nvar l = a as List<Int>;")]
    public Task ACastThatMaySucceedCompilesWithoutADiagnostic(string body) => Run(() =>
    {
        FletCompilationResult compilation = Compile(Hierarchy + body);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        Assert.Empty(compilation.Diagnostics);
    });

    [Fact(Timeout = Timeout)]
    public Task TheMessagesNameBothTypesAndPointToTheConversions() => Run(() =>
    {
        Assert.Contains("an 'Other' is never an 'Enemy'", Message("Other o = Other();\nvar e = o as Enemy;", "FLET1470"),
            StringComparison.Ordinal);
        string numeric = Message("var x = 3.7 as Int;", "FLET1472");
        Assert.Contains("'as' does not convert numbers", numeric, StringComparison.Ordinal);
        Assert.Contains("Int(x)", numeric, StringComparison.Ordinal);
        Assert.Contains("Float(x)", Message("var x = 3 as Float;", "FLET1472"), StringComparison.Ordinal);
        Assert.Contains("'as?'", Message("var e = null as Enemy;", "FLET1470"), StringComparison.Ordinal);
        Assert.Contains("'.value'", Message("UserId id = UserId(1);\nvar raw = id as Int;", "FLET1470"),
            StringComparison.Ordinal);
        Assert.StartsWith("A cast cannot check 'UserId'", Message("Any a = 1;\nvar b = a as UserId;", "FLET1279"),
            StringComparison.Ordinal);
    });

    [Fact(Timeout = Timeout)]
    public Task TheStaticTypeOfACastIsItsTargetAndOfASafeCastTheNullableTarget() => Run(() =>
    {
        // `as` makes the member read compile; `as?` needs `?.`, and `??` gives a non-null Int.
        AssertCompiles("Any a = Enemy();\nInt d = (a as Enemy).dmg;");
        AssertCompiles("Any a = Enemy();\nInt d = (a as? Enemy)?.dmg ?? 0;");
        AssertCompiles("Any a = Enemy();\nEnemy? e = a as? Enemy;");
        AssertCompiles("Any a = Enemy();\nEnemy? e = a as? Enemy?;");
        AssertCode("Any a = Enemy();\nEnemy e = a as? Enemy;", "FLET1215");
        AssertCode("Any a = Enemy();\nInt d = (a as? Enemy).dmg;", "FLET12");
    });

    [Theory(Timeout = Timeout)]
    // `as` binds tighter than comparison and arithmetic, looser than a prefix operator, member access and a call.
    [InlineData("Any a = 3;\nBool ok = a as Int < 4;\nprint(ok);", "true")]
    [InlineData("Any a = 3;\nInt y = 2 * a as Int + 1;\nprint(y);", "7")]
    [InlineData("Any a = 3;\nInt z = -a as Int;\nprint(z);", "-3")]
    [InlineData("Any a = 3;\nBool same = a as Int == 3;\nprint(same);", "true")]
    [InlineData("Any a = Enemy();\nprint((a as Enemy).dmg);", "7")]
    [InlineData("Any a = Enemy();\nprint((a as? Boss)?.phase ?? 0);", "0")]
    [InlineData("Any a = Boss();\nprint(a as Enemy as Boss is Boss);", "true")]
    [InlineData("Any n = 3;\nprint(n as\n    Int);", "3")]
    public Task PrecedenceIsTheDocumentedOne(string body, string output) => Run(() =>
    {
        Assert.Equal(output, RunProgram(Hierarchy + body).Trim());
    });

    // ───────────────────────────── C-style casts ─────────────────────────────

    [Theory(Timeout = Timeout)]
    [InlineData("Any thing = Enemy();\nvar e = (Enemy) thing;", "write 'thing as Enemy', or 'if (thing is Enemy enemy)'")]
    [InlineData("Float x = 3.7;\nvar i = (Int) x;", "write Int(x): a conversion, which fails instead of wrapping.")]
    [InlineData("Float x = 3.7;\nvar i = (Int32) x;", "write Int(x)")]
    [InlineData("Int n = 3;\nvar f = (Float) n;", "write Float(n): a conversion.")]
    [InlineData("Any items = [1];\nvar l = (List<Int>) items;", "write 'items as List<Int>'")]
    [InlineData("var s = (String) 42;", "write '42 as String'")]
    [InlineData("Any thing = Enemy();\nvar e = (Enemy?) thing;", "'thing as Enemy?', or 'if (thing is Enemy enemy)'")]
    public Task ACStyleCastSaysWhatToWrite(string body, string advice) => Run(() =>
    {
        Diagnostic diagnostic = Assert.Single(Compile(Hierarchy + body).Diagnostics);
        Assert.Equal("FLET1113", diagnostic.Code);
        Assert.StartsWith("Froglet has no C-style cast: ", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains(advice, diagnostic.Message, StringComparison.Ordinal);
    });

    [Fact(Timeout = Timeout)]
    public Task ParsingGoesOnAfterACStyleCast() => Run(() =>
    {
        // Each C-style cast is reported once, at its own line, and parsing goes on to the next one.
        FletCompilationResult compilation = Compile(Hierarchy +
            "Any thing = Enemy();\nvar e = (Enemy) thing;\nvar f = (Boss) thing;\nprint(e, f);");
        Assert.Equal(["FLET1113", "FLET1113"], compilation.Diagnostics.Select(diagnostic => diagnostic.Code).ToArray());
        Assert.Equal(1, compilation.Diagnostics[1].Position.Line - compilation.Diagnostics[0].Position.Line);
        Assert.Contains("'thing as Boss'", compilation.Diagnostics[1].Message, StringComparison.Ordinal);
    });

    [Theory(Timeout = Timeout)]
    // Look-alikes that are expressions: a binary operator, a call of a parenthesized value, grouping, a member,
    // an index, and a value on the next line.
    [InlineData("Int a = 5;\nInt b = 2;\nprint((a) - b);", "3")]
    [InlineData("Int a = 5;\nInt b = 2;\nprint((a) -b, (a)*b);", "3 10")]
    [InlineData("var f = fun(p: Int): Int => p * 2;\nprint((f)(3));", "6")]
    [InlineData("Int a = 4;\nprint((a));", "4")]
    [InlineData("Enemy e = Enemy();\nprint((e).dmg);", "7")]
    [InlineData("List<Int> xs = [8, 9];\nprint((xs)[1]);", "9")]
    [InlineData("Int a = 1;\nvar b = (a)\nprint(b);", "1")]
    public Task ParenthesizedValuesAreNotMistakenForCasts(string body, string output) => Run(() =>
    {
        Assert.Equal(output, RunProgram(Hierarchy + body).Trim());
    });

    [Fact(Timeout = Timeout)]
    public Task ACallOfAParenthesizedTypeNameIsNotACStyleCast() => Run(() =>
    {
        // `(Point)(p)` keeps parsing as a call: whatever the checker says of it, it is not FLET1113.
        FletCompilationResult compilation = Compile(Hierarchy + "Any p = 1;\nvar q = (Point)(p);");
        Assert.DoesNotContain(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1113");
        Assert.DoesNotContain(compilation.Diagnostics, diagnostic => diagnostic.Code.StartsWith("FLET11", StringComparison.Ordinal));
    });

    // ───────────────────────────── type patterns ─────────────────────────────

    [Theory(Timeout = Timeout)]
    // A subclass after its base, or the same type twice, can never be reached.
    [InlineData("Any a = 1;\nvar s = match (a) { Enemy e => 1, Boss b => 2, _ => 3 };", "FLET1255")]
    [InlineData("Any a = 1;\nvar s = match (a) { Enemy e => 1, Enemy f => 2, _ => 3 };", "FLET1255")]
    [InlineData("Any a = 1;\nvar s = match (a) { Target t => 1, Hittable h => 2, Target u => 3, _ => 4 };", "FLET1255")]
    [InlineData("Any a = 1;\nvar s = match (a) { Float f => 1, Int i => 2, _ => 3 };", "FLET1255")]
    [InlineData("Enemy x = Enemy();\nvar s = match (x) { Base b => 1, Boss c => 2 };", "FLET1255")]
    // Without `_`, a match on types is not exhaustive: Froglet has no sealed classes.
    [InlineData("Any a = 1;\nvar s = match (a) { Boss b => 1, Enemy e => 2 };", "FLET1250")]
    [InlineData("Base x = Base();\nvar s = match (x) { Enemy e => 1, Boss b => 2 };", "FLET1250")]
    // A nullable subject covered by its own type still lacks null.
    [InlineData("Enemy? x = null;\nvar s = match (x) { Enemy e => 1 };", "FLET1254")]
    // A type the subject can never have, an untestable type, a nullable type pattern, a binding twice.
    [InlineData("Other x = Other();\nvar s = match (x) { Enemy e => 1, _ => 2 };", "FLET1470")]
    [InlineData("Any a = 1;\nvar s = match (a) { Box<Int> b => 1, _ => 2 };", "FLET1279")]
    [InlineData("Any a = 1;\nvar s = match (a) { UserId u => 1, _ => 2 };", "FLET1279")]
    [InlineData("Any a = 1;\nvar s = match (a) { Enemy? e => 1, _ => 2 };", "FLET1111")]
    [InlineData("Any a = 1;\nvar s = match (a) { Nope n => 1, _ => 2 };", "FLET1214")]
    [InlineData("Load l = Load.Ready(1);\nvar s = match (l) { Load.Ready(Pair p) => 1, _ => 2 };", "FLET1470")]
    public Task TypePatternsAreChecked(string body, string code) => Run(() =>
    {
        FletCompilationResult compilation = Compile(Hierarchy + body);
        Assert.False(compilation.IsSuccess);
        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == code);
    });

    [Theory(Timeout = Timeout)]
    // The subject's own type covers it, so the match is exhaustive without `_`.
    [InlineData("Enemy x = Boss();\nvar s = match (x) { Boss b => b.phase, Enemy e => e.dmg };\nprint(s);", "2")]
    [InlineData("Enemy? x = null;\nvar s = match (x) { null => 0, Enemy e => e.dmg };\nprint(s);", "0")]
    // Each arm sees the subject variable narrowed, as an enum or record pattern narrows it.
    [InlineData("Enemy? x = Boss();\nvar s = match (x) { Boss _ => x.phase, _ => 0 };\nprint(s);", "2")]
    [InlineData("Base x = Boss();\nvar s = match (x) { Boss _ => x.phase + x.dmg, _ => 0 };\nprint(s);", "9")]
    [InlineData("Any x = Enemy();\nvar s = match (x) { Enemy e => e.dmg + x.dmg, _ => 0 };\nprint(s);", "14")]
    // Built-in types, records and interfaces are type patterns too: the main use is a value read from JSON.
    [InlineData("Any x = \"frog\";\nprint(match (x) { Int n => n, String s => s.length, _ => -1 });", "4")]
    [InlineData("Any x = [1, 2, 3];\nprint(match (x) { Map m => 0, List l => l.length, _ => -1 });", "3")]
    [InlineData("Any x = Pair(left: 2, right: 5);\nprint(match (x) { Pair p => p.right, _ => -1 });", "5")]
    [InlineData("Any x = Target();\nprint(match (x) { Hittable h => h.hit(), _ => -1 });", "5")]
    // Nested in an enum payload.
    [InlineData("enum Slot { Empty, Full(Any) }\nSlot s = Slot.Full(Boss());\n" +
                "print(match (s) { Slot.Full(Boss b) => b.phase, Slot.Full(_) => 1, Slot.Empty => 0 });", "2")]
    // A statement match with block arms.
    [InlineData("Any x = Enemy();\nmatch (x) {\n    Boss b => { print(\"boss\"); }\n    Enemy e => { print(e.dmg); }\n" +
                "    _ => { print(\"none\"); }\n}", "7")]
    public Task TypePatternsMatchNarrowAndBind(string body, string output) => Run(() =>
    {
        Assert.Equal(output, RunProgram(Hierarchy + body).Trim());
    });

    // ───────────────────────────── three tiers ─────────────────────────────

    [Theory(Timeout = Timeout)]
    // A downcast that succeeds, through a base class, Any and an interface.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Base b = Boss();
            Any a = Enemy();
            Hittable h = Target();
            Enemy e = b as Enemy;
            return e.dmg + (a as Enemy).dmg * 10 + (h as Target).hit() * 100 + iterations * 1000;
        }
        """, 3)]
    // A failed downcast: FLET2012 on every tier.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Base b = Base();
            if (iterations > 1) { b = Enemy(); }
            return (b as Enemy).dmg;
        }
        """, 1)]
    // A failed cast from Any, and null cast to a non-nullable type.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Any a = Other();
            return (a as Enemy).dmg;
        }
        """, 1)]
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Enemy? e = null;
            if (iterations > 5) { e = Enemy(); }
            return (e as Enemy).dmg;
        }
        """, 2)]
    // as? gives the value, or null when it is not one.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Any hit = Boss();
            Any miss = Other();
            Int total = (hit as? Boss)?.phase ?? 100;
            total += (miss as? Enemy)?.dmg ?? 1000;
            Enemy? none = miss as? Enemy;
            if (none == null) { total += 10000; }
            return total + iterations;
        }
        """, 4)]
    // A cast into a typed local, and a cast that keeps a nullable target.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Any a = Enemy();
            Any? missing = null;
            Enemy? kept = missing as Enemy?;
            Enemy e = a as Enemy;
            e.dmg = iterations;
            if (kept == null) { return e.dmg * 2; }
            return 0;
        }
        """, 21)]
    // A cast inside a loop: every iteration tests its own value.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            List<Base> things = [Enemy(), Boss(), Base()];
            Int total = 0;
            for (thing in things) {
                total += (thing as? Enemy)?.dmg ?? 1;
            }
            return total * iterations;
        }
        """, 5)]
    // Type patterns: subclasses first, an interface, a wildcard.
    [InlineData("""
        fun score(thing: Any): Int {
            return match (thing) {
                Boss b => b.phase * 100 + b.dmg,
                Enemy e => e.dmg,
                Hittable h => h.hit() * 1000,
                Base _ => 1,
                _ => 0
            };
        }
        fun kernel(iterations: Int): Int {
            return score(Boss()) + score(Enemy()) * 10000 + score(Target()) + score(Base()) * 1000000 +
                score(Other()) + iterations;
        }
        """, 7)]
    // A type pattern on a base-class subject, exhaustive through the subject's own type.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Base b = Enemy();
            if (iterations > 3) { b = Boss(); }
            return match (b) {
                Boss boss => boss.phase,
                Enemy enemy => enemy.dmg,
                Base base => base.hp
            };
        }
        """, 2)]
    // Casts of values that are not objects: an Int, a record and an enum from Any, an Int from Number.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Any count = iterations;
            Number n = iterations * 2;
            Any pair = Pair(left: 3, right: 4);
            Any load = Load.Ready(5);
            Int total = (count as Int) + (n as Int) * 10;
            total += (pair as Pair).right * 100;
            // Bound first: a match whose arms join a payload and a typed value cannot be an operand on typed
            // IL yet (FLETIL1305, with or without a cast).
            Int fromLoad = match (load as Load) { Load.Ready(v) => v * 1000, Load.Idle => 0 };
            return total + fromLoad;
        }
        """, 6)]
    // A record that is not the cast's record, and a Float that is not an Int.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Any pair = Load.Idle;
            return (pair as Pair).left;
        }
        """, 1)]
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Any half = 2.5;
            return (half as Int) + iterations;
        }
        """, 1)]
    // A cast picks one of two disjoint overloads at compile time, on every tier.
    [InlineData("""
        fun pick(value: Int): Int { return value * 10; }
        fun pick(value: Enemy): Int { return value.dmg; }
        fun kernel(iterations: Int): Int {
            Any a = Enemy();
            Any n = iterations;
            return pick(a as Enemy) + pick(n as Int);
        }
        """, 3)]
    public Task EveryTierGivesTheSameAnswer(string kernel, long argument) => Run(() =>
    {
        AssertAgrees(Hierarchy + kernel, argument);
    });

    [Fact(Timeout = Timeout)]
    public Task ACastOnAnAnyArgumentSelectsTheOverloadAtCompileTime() => Run(() =>
    {
        const string overloads = """
            fun describe(value: Int): String { return "int"; }
            fun describe(value: String): String { return "string"; }
            Any text = "frog";
            Any number = 3;

            """;
        // A gradual argument leaves a run-time choice between the overloads (a TYPE_IS per candidate)...
        Assert.Contains(CompileModule(overloads + "print(describe(text));", appendKernel: false).Instructions,
            instruction => instruction.OpCode == OpCode.TypeIs);
        // ...a cast gives it a static type, and the call goes straight to one overload.
        Assert.DoesNotContain(
            CompileModule(overloads + "print(describe(text as String), describe(number as Int));", appendKernel: false)
                .Instructions,
            instruction => instruction.OpCode == OpCode.TypeIs);
        Assert.Equal("string int string int",
            RunProgram(overloads + "print(describe(text), describe(number), describe(text as String), " +
                "describe(number as Int));").Trim());
        // The cast is checked before any overload runs: an Int is never handed to the String overload.
        Assert.Equal("FLET2012", RunAndFail(overloads + "print(describe(number as String));").Error!.Code);
    });

    [Fact(Timeout = Timeout)]
    public Task AFailedCastReportsFLET2012NamingBothTypes() => Run(() =>
    {
        BytecodeModule module = CompileModule(Hierarchy + """
            fun kernel(iterations: Int): Int {
                Base b = Base();
                return (b as Enemy).dmg;
            }
            """);
        Assert.Equal("error FLET2012", CBackendTests.RunOnVirtualMachine(module, 1));
        Assert.Equal("error FLET2012", CBackendTests.RunOnIl(module, 1));

        FletExecutionResult failure = RunAndFail(Hierarchy + "Any a = Base();\nvar e = a as Enemy;");
        Assert.Equal("FLET2012", failure.Error!.Code);
        Assert.Equal("Cannot cast a 'Base' to 'Enemy'.", failure.Error.Message);
        Assert.Equal("Cannot cast null to 'Enemy'.",
            RunAndFail(Hierarchy + "Any? a = null;\nvar e = a as Enemy;").Error!.Message);
    });

    [Fact(Timeout = Timeout)]
    public Task AnUnannotatedVariableIsDynamicSoItsCastIsTestedAtRunTime() => Run(() =>
    {
        // `var price = 3.7` has no static type in gradual code (it may hold anything later), so `price as Int` is
        // a run-time test rather than FLET1472, and it fails: a Float is not an Int.
        FletCompilationResult compilation = Compile("var price = 3.7;\nvar whole = price as Int;");
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        Assert.Empty(compilation.Diagnostics);
        Assert.Equal("FLET2012", RunAndFail("var price = 3.7;\nvar whole = price as Int;").Error!.Code);
        Assert.Equal("FLET1472", Assert.Single(Compile("Float price = 3.7;\nvar whole = price as Int;").Diagnostics).Code);
    });

    [Fact(Timeout = Timeout)]
    public Task AFailedCastIsCaughtLikeAnyRuntimeError() => Run(() =>
    {
        Assert.Equal("caught FLET2012", RunProgram(Hierarchy + """
            Any a = Other();
            try {
                var e = a as Enemy;
                print("not reached");
            }
            catch (error: Error) {
                print("caught", error.code);
            }
            """).Trim());
    });

    [Fact(Timeout = Timeout)]
    public Task ACastToAFloatLeavesAnIntAsItIsOnTheVirtualMachineAndTypedIl() => Run(() =>
    {
        // Regression: the CheckType after the guard made typed IL turn the Int into a Float while the virtual
        // machine kept it, so typeOf disagreed. A cast is not a conversion: both keep the Int.
        BytecodeModule module = CompileModule("""
            fun kernel(iterations: Int): Int {
                Any a = iterations;
                Any back = a as Float;
                if (back is Int) { return 1; }
                return 0;
            }
            """);
        Assert.Equal("ok 1", CBackendTests.RunOnVirtualMachine(module, 3));
        Assert.Equal("ok 1", CBackendTests.RunOnIl(module, 3));
        Assert.Equal("Int Float", RunProgram("Any a = 3;\nAny b = 2.5;\nprint(typeOf(a as Float), typeOf(b as Float));")
            .Trim());
        Assert.Equal("FLET2012", RunAndFail("Any b = 2.5;\nvar i = b as Int;").Error!.Code);
    });

    [Theory(Timeout = Timeout)]
    // Regression: `as?` first merged its value and its null at a fall-through, which typed IL refuses to widen
    // (FLETIL1305); both paths now reach the end by a jump.
    [InlineData("Any a = Enemy();\n    Enemy? e = a as? Enemy;\n    if (e != null) { return e.dmg; }\n    return 0;")]
    // Regression: on a class-typed value the value path carried the class into the merge, and the temporary of
    // `?.` disagreed with itself between two passes (FLETIL1306); the value path is now dynamic too.
    [InlineData("Base thing = Enemy();\n    return (thing as? Enemy)?.dmg ?? 1;")]
    // Regression: in a function with a try, typed IL never widens a merge, so the value and the null of `as?`
    // must already join as one dynamic type.
    [InlineData("Any a = Enemy();\n    Int factor = 0;\n    try { factor = 1; } catch (error: Error) { factor = 2; }\n" +
                "    return ((a as? Enemy)?.dmg ?? 0) * factor;")]
    public Task ASafeCastLowersToTypedIlRatherThanFallingBack(string body) => Run(() =>
    {
        BytecodeModule module = CompileModule(Hierarchy + "fun kernel(iterations: Int): Int {\n    " + body + "\n}\n");
        Assert.Equal("ok 7", CBackendTests.RunOnIl(module, 1));
    });

    [Fact(Timeout = Timeout)]
    public Task ANumericContractRunsInATypedIlModuleWithoutGeneratedTypes() => Run(() =>
    {
        // Regression: `frog run --il` failed with "Attempt by method ... to access method
        // IlTypedOperations.AcceptsNumber failed": a module with no generated types got an assembly without the
        // IgnoresAccessChecksTo grant the inline Float contract needs. A cast to Float goes through it too.
        // The `is` binding on a class value makes the refined lowering give up, so the module is compiled again
        // without generated types: that second assembly is the one that lacked the grant.
        const string source = """
            class Base { var hp: Int = 1; }
            class Enemy extends Base { var dmg: Int = 7; }
            fun kernel(n: Int): Int {
                Base b = Enemy();
                if (b is Enemy e) { print(e.dmg); }
                Any a = n;
                Float f = a;
                print(f + 0.5);
                print((a as Float) + 1.5);
                return 0;
            }
            print(kernel(3));
            """;
        StringWriter vmOutput = new();
        Froglet.Hosting.FletHost vmHost = new Froglet.Hosting.FletHostBuilder()
            .AddModule(new Froglet.StandardLibrary.StandardFletModule(vmOutput), exposeGlobally: true).Build();
        FletCompilationResult vmSource = FletCompilation.Create(source, "contract.flet").Compile(vmHost);
        Assert.True(vmSource.IsSuccess, string.Join(Environment.NewLine, vmSource.Diagnostics));
        using (FletVirtualMachine machine = new(vmSource.Module!, vmHost))
            Assert.True(machine.Execute().IsSuccess);

        StringWriter ilOutput = new();
        Froglet.Hosting.FletHost ilHost = new Froglet.Hosting.FletHostBuilder()
            .AddModule(new Froglet.StandardLibrary.StandardFletModule(ilOutput), exposeGlobally: true).Build();
        FletCompilationResult ilSource = FletCompilation.Create(source, "contract.flet").Compile(ilHost);
        Froglet.Compilation.Il.FletIlModuleCompilationResult il =
            new Froglet.Compilation.Il.FletIlCompiler(ilSource.Module!, ilHost).CompileModule();
        Assert.True(il.IsSuccess, il.FailureReason);
        using Froglet.Compilation.Il.FletIlCompiledModule compiled = il.Module!;
        compiled.Initialize();

        Assert.Equal("7\n3.5\n4.5\n0\n", vmOutput.ToString().ReplaceLineEndings("\n"));
        Assert.Equal(vmOutput.ToString(), ilOutput.ToString());
    });

    [Fact(Timeout = Timeout)]
    public Task TheCompilerEmitsAGuardThenTheNarrowingCheck() => Run(() =>
    {
        BytecodeModule module = CompileModule(Hierarchy + """
            fun kernel(iterations: Int): Int {
                Any a = Enemy();
                return (a as Enemy).dmg;
            }
            """);
        FletFunction kernel = module.Functions.Single(function => function.Name == "kernel");
        Instruction[] body = module.Instructions.Skip(kernel.EntryPoint).TakeWhile(i => i.OpCode != OpCode.Return).ToArray();
        int guard = Array.FindIndex(body, instruction => instruction.OpCode == OpCode.CastType);
        Assert.True(guard >= 0, "no CastType in kernel");
        Assert.Equal(OpCode.CheckType, body[guard + 1].OpCode);
        Assert.Equal(module.Constants[body[guard].Operand].AsString(), module.Constants[body[guard + 1].Operand].AsString());

        // A redundant cast emits nothing at all.
        BytecodeModule redundant = CompileModule(Hierarchy + """
            fun kernel(iterations: Int): Int {
                Enemy e = Enemy();
                return (e as Base).hp;
            }
            """, allowWarnings: true);
        Assert.DoesNotContain(redundant.Instructions, instruction => instruction.OpCode == OpCode.CastType);
    });

    [Fact(Timeout = Timeout)]
    public Task ACastOperandCanAwait() => Run(() =>
    {
        // The async lowering splits the operand of a cast like any other operand.
        Assert.Equal("Ok(7)", RunProgram(Hierarchy + """
            async fun load(): Any { return Enemy(); }
            async fun main(): Int { return (await load() as Enemy).dmg; }
            main().then(fun(result) { print(result); });
            """).Trim());
    });

    // ───────────────────────────── helpers ─────────────────────────────

    private static Task Run(Action body) => Task.Run(body);

    private static FletCompilationResult Compile(string source) =>
        FletCompilation.Create(source, "casts.flet").Compile(CBackendTests.Host);

    private static void AssertCompiles(string body)
    {
        FletCompilationResult compilation = Compile(Hierarchy + body);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
    }

    private static void AssertCode(string body, string codePrefix)
    {
        FletCompilationResult compilation = Compile(Hierarchy + body);
        Assert.False(compilation.IsSuccess);
        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code.StartsWith(codePrefix, StringComparison.Ordinal));
    }

    private static string Message(string body, string code) =>
        Assert.Single(Compile(Hierarchy + body).Diagnostics, diagnostic => diagnostic.Code == code).Message;

    private static BytecodeModule CompileModule(string source, bool allowWarnings = false, bool appendKernel = true)
    {
        FletCompilationResult compilation = FletCompilation
            .Create(appendKernel ? $"{source}{Environment.NewLine}var unused = kernel(1);" : source, "casts.flet")
            .Compile(CBackendTests.Host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        if (!allowWarnings)
            Assert.Empty(compilation.Diagnostics);
        return compilation.Module!;
    }

    private static string RunProgram(string source)
    {
        StringWriter output = new();
        Froglet.Hosting.FletHost host = new Froglet.Hosting.FletHostBuilder()
            .AddModule(new Froglet.StandardLibrary.StandardFletModule(output), exposeGlobally: true)
            .Build();
        FletCompilationResult compilation = FletCompilation.Create(source, "casts.flet").Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        using FletVirtualMachine machine = new(compilation.Module!, host);
        FletExecutionResult result = machine.Execute(new FletExecutionOptions { InstructionBudget = 1_000_000 });
        Assert.True(result.IsSuccess, result.Error?.ToString());
        return output.ToString().ReplaceLineEndings("\n");
    }

    private static FletExecutionResult RunAndFail(string source)
    {
        FletCompilationResult compilation = Compile(source);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        using FletVirtualMachine machine = new(compilation.Module!, CBackendTests.Host);
        FletExecutionResult result = machine.Execute(new FletExecutionOptions { InstructionBudget = 1_000_000 });
        Assert.False(result.IsSuccess);
        return result;
    }

    /// <summary>The virtual machine's answer, typed IL's and the native binary's, all equal.</summary>
    private static void AssertAgrees(string source, long argument)
    {
        BytecodeModule module = CompileModule(source);
        string expected = CBackendTests.RunOnVirtualMachine(module, argument);
        Assert.Equal(expected, CBackendTests.RunOnIl(module, argument));
        FletCCompilationResult emitted = new FletCCompiler(module, CBackendTests.Host).CompileFunction("kernel");
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());
        if (CBackendTests.FindCCompiler() is not { } compiler)
            return;
        Assert.Equal(expected, CBackendTests.BuildAndRun(compiler, emitted, argument));
    }
}
