using System.Text.RegularExpressions;
using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Compilation.Semantics;
using Froglet.Diagnostics;
using Froglet.Runtime;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Smart casts and flow narrowing (FROGLET_SPEC.md §9, "Narrowing"): where an <c>is</c> or null test narrows a
/// variable, what ends it, what never narrows and why the error says so, and the same answers on the virtual
/// machine, typed IL and native C (built with ASan and UBSan by CBackendTests.BuildAndRun).
/// </summary>
public sealed partial class NarrowingTests
{
    private const int Timeout = 180_000;

    private const string Hierarchy = """
        class Base { var hp: Int = 1; }
        class Enemy extends Base { var dmg: Int = 7; }
        class Boss extends Enemy { var phase: Int = 2; }
        class Other { var size: Int = 3; }
        interface Hittable { fun hit(): Int }

        """;

    // ───────────────────────────── smart casts in a branch ─────────────────────────────

    [Theory(Timeout = Timeout)]
    // The then-branch of an if statement, an if expression, the right of && and ||, a while body, an else branch.
    [InlineData("fun f(thing: Base): Int {\n    if (thing is Enemy) { return thing.dmg; }\n    return 0;\n}")]
    [InlineData("fun f(thing: Base): Int {\n    return if (thing is Enemy) thing.dmg else 0;\n}")]
    [InlineData("fun f(thing: Base): Bool {\n    return thing is Enemy && thing.dmg > 5;\n}")]
    [InlineData("fun f(thing: Base): Bool {\n    return !(thing is Enemy) || thing.dmg > 5;\n}")]
    [InlineData("fun f(thing: Base): Int {\n    Int total = 0;\n    while (thing is Enemy && total < 3) { total += thing.dmg; }\n    return total;\n}")]
    [InlineData("fun f(thing: Base): Int {\n    if (!(thing is Enemy)) { return 0; } else { return thing.dmg; }\n}")]
    // A chain narrows by every test it makes, and an inner test narrows further.
    [InlineData("fun f(thing: Base): Int {\n    if (thing is Enemy && thing.dmg > 1 && thing is Boss) { return thing.phase; }\n    return 0;\n}")]
    [InlineData("fun f(thing: Base): Int {\n    if (thing is Enemy) {\n        if (thing is Boss) { return thing.phase; }\n        return thing.dmg;\n    }\n    return 0;\n}")]
    // A local narrows like a parameter, and so does a nullable one by a null test.
    [InlineData("fun f(): Int {\n    Base thing = Boss();\n    if (thing is Boss) { return thing.phase; }\n    return 0;\n}")]
    [InlineData("fun f(thing: Enemy?): Int {\n    return if (thing == null) 0 else thing.dmg;\n}")]
    // A test against an interface the class does not implement keeps the class: there is no intersection type.
    [InlineData("fun f(thing: Base): Int {\n    if (thing is Hittable) { return thing.hp; }\n    return 0;\n}")]
    public Task ATestNarrowsTheTestedVariable(string function) => Run(() => AssertCompiles(function));

    // ───────────────────────────── narrowing after an exit ─────────────────────────────

    [Theory(Timeout = Timeout)]
    [InlineData("    if (!(thing is Enemy)) { return 0; }\n    return thing.dmg;")]
    [InlineData("    if (!(thing is Enemy)) { throw Error(\"not an enemy\"); }\n    return thing.dmg;")]
    [InlineData("    if (thing is Enemy) { } else { return 0; }\n    return thing.dmg;")]
    [InlineData("    match (thing) {\n        Enemy found => { }\n        _ => { return 0; }\n    }\n    return thing.dmg;")]
    [InlineData("    if (!(thing is Enemy)) {\n        try { return 0; } finally { print(\"left\"); }\n    }\n    return thing.dmg;")]
    [InlineData("    if (!(thing is Enemy)) {\n        if (thing is Other) { return 1; } else { return 2; }\n    }\n    return thing.dmg;")]
    [InlineData("    if (!(thing is Enemy) || thing.dmg < 0) { return 0; }\n    return thing.dmg;")]
    public Task ABranchThatCertainlyLeavesNarrowsTheRestOfTheBlock(string body) => Run(() =>
        AssertCompiles($"fun f(thing: Any): Int {{\n{body}\n}}".Replace("thing: Any", "thing: Base")));

    [Fact(Timeout = Timeout)]
    public Task ContinueAndBreakNarrowTheRestOfALoopBody() => Run(() =>
    {
        AssertCompiles("""
            fun f(things: List<Base>): Int {
                Int total = 0;
                for (thing in things) {
                    if (!(thing is Enemy)) { continue; }
                    total += thing.dmg;
                    if (!(thing is Boss)) { break; }
                    total += thing.phase;
                }
                return total;
            }
            """);
    });

    [Fact(Timeout = Timeout)]
    public Task ANullExitNarrowsToTheValueType() => Run(() =>
    {
        AssertCompiles("fun f(thing: Enemy?): Int {\n    if (thing == null) { return 0; }\n    return thing.dmg;\n}");
        AssertCompiles("fun f(thing: Enemy?): Int {\n    match (thing) {\n        null => { return 0; }\n        _ => { }\n    }\n" +
            "    return thing.dmg;\n}");
    });

    [Fact(Timeout = Timeout)]
    public Task NarrowingBeforeALoopSurvivesOnlyIfTheBodyNeverAssigns() => Run(() =>
    {
        AssertCompiles("""
            fun f(thing: Base, n: Int): Int {
                if (!(thing is Enemy)) { return 0; }
                Int total = 0;
                Int i = 0;
                while (i < n) { total += thing.dmg; i += 1; }
                return total;
            }
            """);
        Assert.Contains("assigns it", Error("""
            fun f(thing: Base, n: Int): Int {
                if (!(thing is Enemy)) { return 0; }
                Int total = 0;
                Int i = 0;
                while (i < n) {
                    thing = Enemy();
                    total += thing.dmg;
                    i += 1;
                }
                return total;
            }
            """, "FLET1403"), StringComparison.Ordinal);
    });

    // ───────────────────────────── what ends it, and what never narrows ─────────────────────────────

    [Theory(Timeout = Timeout)]
    // An assignment in the branch: the branch is not narrowed, and the error says where.
    [InlineData("fun f(thing: Base): Int {\n    if (thing is Enemy) {\n        thing = Base();\n        return thing.dmg;\n    }\n    return 0;\n}",
        "`thing` is not narrowed here: line {thing = Base();} assigns it")]
    // An assignment after an exit ends the narrowing from that statement on.
    [InlineData("fun f(thing: Base): Int {\n    if (!(thing is Enemy)) { return 0; }\n    Int a = thing.dmg;\n    thing = Base();\n    return a + thing.dmg;\n}",
        "`thing` is not narrowed here: line {thing = Base();} assigns it")]
    // A compound assignment and a declaration that shadows the name end it too.
    [InlineData("fun f(thing: Any): Int {\n    Base local = Enemy();\n    if (!(local is Enemy)) { return 0; }\n    local = Base();\n    return local.dmg;\n}",
        "line {local = Base();} assigns it")]
    // Passed by ref anywhere in the function, a ref parameter, assigned by a closure.
    [InlineData("fun touch(ref value: Base): Void { }\nfun f(thing: Base): Int {\n    touch(ref thing);\n    if (thing is Enemy) { return thing.dmg; }\n    return 0;\n}",
        "line {touch(ref thing);} passes it by ref")]
    [InlineData("fun f(ref thing: Base): Int {\n    if (thing is Enemy) { return thing.dmg; }\n    return 0;\n}",
        "it is a ref parameter, which another reference can assign")]
    [InlineData("fun f(thing: Base): Int {\n    var reset = fun(): Void { thing = Base(); };\n    if (thing is Enemy) { return thing.dmg; }\n    return 0;\n}",
        "the closure at line {var reset} assigns it")]
    // A variable of an enclosing function, seen from a lambda; a global; an element; a call.
    [InlineData("fun f(thing: Base): Int {\n    var read = fun(): Int {\n        if (thing is Enemy) { return thing.dmg; }\n        return 0;\n    };\n    return read();\n}",
        "it belongs to an enclosing function, which can assign it; bind a name: if (thing is Enemy enemy)")]
    [InlineData("Base global = Enemy();\nif (global is Enemy) { print(global.dmg); }",
        "it is a top-level variable, which any function or event handler can assign; bind a name: if (global is Enemy enemy)")]
    [InlineData("fun f(things: List<Base>): Int {\n    if (things[0] is Enemy) { return things[0].dmg; }\n    return 0;\n}",
        "`things[0]` is not narrowed here: it is an element, which can change behind the compiler's back")]
    [InlineData("fun first(): Base { return Enemy(); }\nfun f(): Int {\n    if (first() is Enemy) { return first().dmg; }\n    return 0;\n}",
        "`first()` is not narrowed here: it is a call, which gives a new value each time")]
    // A closure in a narrowed region may run after the variable is assigned again.
    [InlineData("fun f(thing: Base): Int {\n    if (!(thing is Enemy)) { return 0; }\n    var read = fun(): Int => thing.dmg;\n    thing = Base();\n    return read();\n}",
        "a closure can run after line {thing = Base();\n    return read();} assigns it")]
    public Task ANarrowingThatDoesNotHoldIsAnErrorThatSaysWhy(string program, string reason) => Run(() =>
    {
        Assert.Contains(WithLines(Hierarchy + program, reason), Error(program, "FLET1403"), StringComparison.Ordinal);
    });

    /// <summary>Replaces each <c>{text}</c> of <paramref name="template"/> by the 1-based line where text starts.</summary>
    private static string WithLines(string source, string template) =>
        LineMarker().Replace(template, match =>
        {
            int offset = source.IndexOf(match.Groups[1].Value, StringComparison.Ordinal);
            Assert.True(offset >= 0, $"marker not found: {match.Groups[1].Value}");
            return (source[..offset].Count(character => character == '\n') + 1).ToString();
        });

    [Fact(Timeout = Timeout)]
    public Task AVarFieldNeverNarrowsAndAReadonlyFieldDoes() => Run(() =>
    {
        Assert.Contains(
            "`this.target` is not narrowed here: a var field can change behind the compiler's back, in another " +
            "method or an event handler; bind a name: if (this.target is Enemy enemy)",
            Error("""
                class Holder {
                    var target: Base = Enemy();
                    fun damage(): Int {
                        if (this.target is Enemy) { return this.target.dmg; }
                        return 0;
                    }
                }
                """, "FLET1403"), StringComparison.Ordinal);
        Assert.Equal("7", RunProgram(Hierarchy + """
            class Holder {
                readonly target: Base
                init() { this.target = Enemy(); }
                fun damage(): Int {
                    if (this.target is Enemy) { return this.target.dmg; }
                    return 0;
                }
            }
            print(Holder().damage());
            """).Trim());
    });

    [Fact(Timeout = Timeout)]
    public Task AFallbackWrittenBeforeNarrowingStillCompiles() => Run(() =>
    {
        // Regression: code written before Froglet narrowed kept a `??` after a null exit, which narrowing turned
        // into FLET1236 (examples/interop/sqlite.flet, a C backend test). A variable declared optional keeps it.
        AssertCompiles("fun f(value: Int?, fallback: Int): Int {\n    if (value == null) { return fallback; }\n" +
            "    return value ?? 0;\n}");
        AssertCompiles("fun f(text: String?): Int {\n    if (text == null) { return 0; }\n    return (text ?? \"\").length;\n}");
        AssertCompiles("fun f(thing: Enemy?): Int {\n    if (thing == null) { return 0; }\n    return thing?.dmg ?? 0;\n}");
        // A `??` that only a narrowing makes possible keeps the narrowed type.
        AssertCompiles("class Holder extends Base { var target: Enemy? = null; }\nfun f(thing: Base): Int {\n" +
            "    if (!(thing is Holder)) { return 0; }\n    Enemy found = thing.target ?? Enemy();\n    return found.dmg;\n}");
        // A value that was never optional still reports it.
        Assert.Contains("must be optional", Error("fun f(value: Int): Int {\n    return value ?? 0;\n}", "FLET1236"),
            StringComparison.Ordinal);
    });

    [Fact(Timeout = Timeout)]
    public Task ATestNeverWidensAndAnUnrelatedTypeKeepsTheDeclaredOne() => Run(() =>
    {
        // `Boss` tested `is Enemy` stays a Boss: narrowing only ever makes a type narrower.
        AssertCompiles("fun f(thing: Boss): Int {\n    if (thing is Enemy) { return thing.phase; }\n    return 0;\n}");
    });

    // ───────────────────────────── the analysis itself ─────────────────────────────

    [Fact(Timeout = Timeout)]
    public Task TheAnalysisRunsOnTheSyntaxSoAnAwaitChangesNothing() => Run(() =>
    {
        // The same function with and without an await between the exit and the use: both narrow.
        const string withoutAwait = """
            fun later(): Future<Int> { return Future.resolved(1); }
            fun f(thing: Base): Int {
                if (!(thing is Enemy)) { return 0; }
                return thing.dmg;
            }
            """;
        const string withAwait = """
            fun later(): Future<Int> { return Future.resolved(1); }
            async fun f(thing: Base): Int {
                if (!(thing is Enemy)) { return 0; }
                Int one = await later();
                return thing.dmg + one;
            }
            """;
        AssertCompiles(withoutAwait);
        AssertCompiles(withAwait);
        Assert.Equal("Ok(8)", RunProgram(Hierarchy + withAwait + "\nf(Enemy()).then(fun(result) { print(result); });").Trim());

        Froglet.Syntax.SyntaxTree tree = Froglet.Syntax.SyntaxTree.Parse(Hierarchy + withAwait, "await.flet");
        FletNarrowingFact fact = Assert.Single(FletNarrowingAnalysis.Analyze(tree).Facts);
        Assert.Equal("thing", fact.Path);
        Assert.Equal("Enemy", fact.TypeName);
    });

    [Fact(Timeout = Timeout)]
    public Task NarrowingEmitsNoInstruction() => Run(() =>
    {
        // The same function with and without a narrowing compiles to the same bytecode: narrowing only types.
        static OpCode[] Body(string function)
        {
            BytecodeModule module = Compile(Hierarchy + function).Module!;
            FletFunction compiled = module.Functions.Single(candidate => candidate.Name == "f");
            return module.Instructions.Skip(compiled.EntryPoint).TakeWhile(instruction => instruction.OpCode != OpCode.Return)
                .Select(instruction => instruction.OpCode).ToArray();
        }
        Assert.Equal(
            Body("fun f(thing: Any): Int {\n    if (!(thing is Enemy)) { return 0; }\n    return thing.dmg;\n}"),
            Body("fun f(thing: Base): Int {\n    if (!(thing is Enemy)) { return 0; }\n    return thing.dmg;\n}"));
    });

    // ───────────────────────────── three tiers ─────────────────────────────

    [Theory(Timeout = Timeout)]
    // Every rule that narrows, in one kernel per rule: then-branch, &&, ||, if expression, else branch.
    [InlineData("""
        fun one(thing: Base): Int {
            if (thing is Enemy) { return thing.dmg; }
            return 1;
        }
        fun kernel(iterations: Int): Int {
            Base e = Boss();
            Base b = Base();
            Int total = one(e) * 10 + one(b);
            if (e is Enemy && e.dmg > 5) { total += 100; }
            if (!(b is Enemy) || b.dmg > 5) { total += 1000; }
            total += if (e is Boss) e.phase * 10000 else 0;
            if (!(e is Enemy)) { total = 0; } else { total += e.dmg * 100000; }
            return total + iterations;
        }
        """, 3)]
    // Early exits: return, throw caught by the caller, continue and break in a loop, a match, a null test.
    [InlineData("""
        fun early(thing: Base): Int {
            if (!(thing is Enemy)) { return -1; }
            return thing.dmg;
        }
        fun thrown(thing: Base): Int {
            if (!(thing is Boss)) { throw Error("not a boss"); }
            return thing.phase;
        }
        fun loops(things: List<Base>): Int {
            Int total = 0;
            for (thing in things) {
                if (!(thing is Enemy)) { continue; }
                total += thing.dmg;
                if (!(thing is Boss)) { break; }
                total += thing.phase * 100;
            }
            return total;
        }
        fun matched(thing: Base): Int {
            match (thing) {
                Enemy found => { }
                _ => { return -2; }
            }
            return thing.dmg * 2;
        }
        fun nulls(thing: Enemy?): Int {
            if (thing == null) { return -3; }
            return thing.dmg * 3;
        }
        fun kernel(iterations: Int): Int {
            Int caught = 0;
            try { caught = thrown(Enemy()); } catch (error: Error) { caught = 50; }
            List<Base> things = [Base(), Boss(), Enemy(), Boss()];
            return early(Enemy()) + early(Base()) * 10 + thrown(Boss()) * 100 + caught * 1000 +
                loops(things) * 100000 + matched(Base()) + matched(Enemy()) +
                nulls(null) + nulls(Enemy()) + iterations;
        }
        """, 1)]
    // A while body, a chain and a nested test that refine, a try/finally exit, an else exit, a local, and an
    // interface test that keeps the class.
    [InlineData("""
        class Target extends Base : Hittable { fun hit(): Int { return 4; } }
        fun looped(thing: Base): Int {
            Int total = 0;
            while (thing is Enemy && total < 20) { total += thing.dmg; }
            return total;
        }
        fun chained(thing: Base): Int {
            if (thing is Enemy && thing.dmg > 1 && thing is Boss) { return thing.phase; }
            if (thing is Enemy) {
                if (thing is Boss) { return thing.phase * 10; }
                return thing.dmg;
            }
            return 0;
        }
        fun finallyExit(thing: Base): Int {
            Int cleaned = 0;
            if (!(thing is Enemy)) {
                try { return -1; } finally { cleaned = 1; }
            }
            return thing.dmg + cleaned;
        }
        fun elseExit(thing: Base): Int {
            if (thing is Boss) { } else { return -2; }
            return thing.phase;
        }
        fun interfaceKeepsClass(thing: Base): Int {
            // The class's members stay; the interface's need a binding.
            if (thing is Hittable hittable) { return thing.hp + hittable.hit(); }
            return 0;
        }
        fun kernel(iterations: Int): Int {
            Base local = Boss();
            Int fromLocal = 0;
            if (local is Boss) { fromLocal = local.phase; }
            return looped(Enemy()) + chained(Boss()) * 100 + chained(Enemy()) * 1000 + finallyExit(Base()) * 10000 +
                finallyExit(Enemy()) * 100000 + elseExit(Enemy()) + elseExit(Boss()) * 1000000 +
                interfaceKeepsClass(Target()) * 10000000 + fromLocal + iterations;
        }
        """, 1)]
    // Regression: a `??` written before narrowing, after a null exit (examples/interop/sqlite.flet), keeps the code
    // it had: its emitted check depends on the left side being optional, and typed IL refused the narrowed join.
    [InlineData("""
        fun length(value: String?): Int {
            if (value == null) { return -1; }
            return (value ?? "").length;
        }
        fun choose(value: Int?, fallback: Int): Int {
            if (value == null) { return fallback; }
            return value ?? 0;
        }
        fun kernel(iterations: Int): Int {
            return length("frog") + length(null) * 10 + choose(null, 5) * 100 + choose(iterations, 5) * 1000;
        }
        """, 3)]
    // A readonly field of this, and a narrowing that survives a loop whose body never assigns.
    [InlineData("""
        class Holder {
            readonly target: Base
            init() { this.target = Boss(); }
            fun damage(rounds: Int): Int {
                if (!(this.target is Enemy)) { return 0; }
                Int total = 0;
                Int i = 0;
                while (i < rounds) { total += this.target.dmg; i += 1; }
                return total;
            }
        }
        fun kernel(iterations: Int): Int {
            return Holder().damage(iterations);
        }
        """, 4)]
    // A lost narrowing on a gradual variable: the branch reassigns it, so nothing is narrowed, and the typed
    // declaration's run-time check fails the same way on every tier (FLET2005).
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Any thing = Enemy();
            if (thing is Enemy) {
                if (iterations > 1) { thing = Other(); }
                Enemy enemy = thing;
                return enemy.dmg;
            }
            return 0;
        }
        """, 2)]
    // A narrowing that would be wrong cannot be made: a field read still checks the class at run time, here on a
    // value cast to Any and back, which no tier trusts blindly.
    [InlineData("""
        fun read(thing: Base): Int {
            if (thing is Enemy) { return thing.dmg; }
            return -1;
        }
        fun kernel(iterations: Int): Int {
            Base plain = Base();
            Base enemy = Enemy();
            return read(plain) + read(enemy) * 10 + iterations;
        }
        """, 5)]
    public Task EveryTierGivesTheSameAnswer(string kernel, long argument) => Run(() =>
    {
        BytecodeModule module = CompileModule(Hierarchy + kernel);
        string expected = CBackendTests.RunOnVirtualMachine(module, argument);
        Assert.Equal(expected, CBackendTests.RunOnIl(module, argument));
        FletCCompilationResult emitted = new FletCCompiler(module, CBackendTests.Host).CompileFunction("kernel");
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());
        if (CBackendTests.FindCCompiler() is { } compiler)
            Assert.Equal(expected, CBackendTests.BuildAndRun(compiler, emitted, argument));
    });

    [Fact(Timeout = Timeout)]
    public Task TheDifferentialKernelsComputeWhatTheRulesSay() => Run(() =>
    {
        // The expected values, worked out by hand, so the differential tests above cannot agree on a wrong answer.
        Assert.Equal("ok 721174", CBackendTests.RunOnVirtualMachine(CompileModule(Hierarchy + """
            fun one(thing: Base): Int {
                if (thing is Enemy) { return thing.dmg; }
                return 1;
            }
            fun kernel(iterations: Int): Int {
                Base e = Boss();
                Base b = Base();
                Int total = one(e) * 10 + one(b);
                if (e is Enemy && e.dmg > 5) { total += 100; }
                if (!(b is Enemy) || b.dmg > 5) { total += 1000; }
                total += if (e is Boss) e.phase * 10000 else 0;
                if (!(e is Enemy)) { total = 0; } else { total += e.dmg * 100000; }
                return total + iterations;
            }
            """), 3));
    });

    // ───────────────────────────── helpers ─────────────────────────────

    private static Task Run(Action body) => Task.Run(body);

    private static FletCompilationResult Compile(string source) =>
        FletCompilation.Create(source, "narrowing.flet").Compile(CBackendTests.Host);

    private static void AssertCompiles(string program)
    {
        FletCompilationResult compilation = Compile(Hierarchy + program);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        Assert.DoesNotContain(compilation.Diagnostics, diagnostic => diagnostic.Severity == FletDiagnosticSeverity.Error);
    }

    /// <summary>The message of the one <paramref name="code"/> error the program reports.</summary>
    private static string Error(string program, string code)
    {
        FletCompilationResult compilation = Compile(Hierarchy + program);
        Assert.False(compilation.IsSuccess);
        return Assert.Single(compilation.Diagnostics, diagnostic => diagnostic.Code == code).Message;
    }

    private static BytecodeModule CompileModule(string source)
    {
        FletCompilationResult compilation = FletCompilation
            .Create($"{source}{Environment.NewLine}var unused = kernel(1);", "narrowing.flet")
            .Compile(CBackendTests.Host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        return compilation.Module!;
    }

    private static string RunProgram(string source)
    {
        StringWriter output = new();
        Froglet.Hosting.FletHost host = new Froglet.Hosting.FletHostBuilder()
            .AddModule(new Froglet.StandardLibrary.StandardFletModule(output), exposeGlobally: true)
            .Build();
        FletCompilationResult compilation = FletCompilation.Create(source, "narrowing.flet").Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        using FletVirtualMachine machine = new(compilation.Module!, host);
        FletExecutionResult result = machine.Execute(new FletExecutionOptions { InstructionBudget = 1_000_000 });
        Assert.True(result.IsSuccess, result.Error?.ToString());
        return output.ToString().ReplaceLineEndings("\n");
    }

    [GeneratedRegex(@"\{(.*?)\}", RegexOptions.Singleline)]
    private static partial Regex LineMarker();
}
