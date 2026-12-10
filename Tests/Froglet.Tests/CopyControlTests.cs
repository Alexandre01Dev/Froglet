using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Diagnostics;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// clone(), deepClone(), the clone and readonly parameter modifiers and Read&lt;T&gt; views
/// (Docs/froglet/copy-control.md): the checker's codes, and the promise that a view costs nothing at run time.
/// </summary>
public sealed class CopyControlTests
{
    private const int Timeout = 180_000;

    private const string Classes = """
        class Arme {
            var degats: Int = 1;
            fun aiguiser() { this.degats = this.degats + 1; }
            fun lire(): Int { return this.degats; }
        }
        class Entite { var vie: Int = 1; var armes: List<Arme> = []; }
        class Boss extends Entite { var phase: Int = 1; }

        """;

    // ───────────────────────────── the checker ─────────────────────────────

    [Theory(Timeout = Timeout)]
    [InlineData("fun f(readonly e: Entite) { e.vie = 3; }", "FLET1289")]
    [InlineData("fun f(readonly e: Entite) { e.armes.add(Arme()); }", "FLET1289")]
    [InlineData("fun f(readonly e: Entite) { e.armes[0].degats = 2; }", "FLET1289")]
    [InlineData("fun f(readonly e: Entite) { e.armes[0].aiguiser(); }", "FLET1621")]
    [InlineData("fun f(e: Read<Entite>): Entite { return e; }", "FLET1217")]
    [InlineData("fun f(readonly e: Entite) { Entite x = e; }", "FLET1215")]
    // A test through a view narrows to a view of the subclass, never to a writable one.
    [InlineData("fun f(readonly e: Entite) { if (e is Boss) { e.phase = 2; } }", "FLET1289")]
    [InlineData("fun f(ref clone e: Entite) { }", "FLET1622")]
    [InlineData("fun f(ref readonly e: Entite) { }", "FLET1622")]
    [InlineData("fun f(clone n: Int) { }", "FLET1624")]
    [InlineData("fun f(readonly e: Entite) { var c = e.clone(); }", "FLET1627")]
    [InlineData("fun f(x: List) { var c = x.deepClone(); }", "FLET1623")]
    public Task AWriteThroughAViewOrAMisusedModifierIsRefused(string body, string code) => Run(() =>
    {
        FletCompilationResult compilation = Compile(Classes + body);
        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == code);
    });

    [Theory(Timeout = Timeout)]
    // Reading, calling a reading method, printing, and an owned deep copy are all allowed through a view.
    [InlineData("fun f(readonly e: Entite): Int { print(e); return e.vie + e.armes[0].lire(); }")]
    [InlineData("fun f(readonly e: Entite): Entite { var c = e.deepClone(); c.vie = 2; return c; }")]
    [InlineData("fun f(e: Entite) { Read<Entite> v = e; Read<List<Arme>> a = e.armes; print(a.length); }")]
    public Task AReadThroughAViewCompiles(string body) => Run(() =>
    {
        FletCompilationResult compilation = Compile(Classes + body);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
    });

    [Fact(Timeout = Timeout)]
    public Task DeepCloneInALoopIsFlagged() => Run(() =>
    {
        FletCompilationResult compilation = Compile(Classes +
            """
            fun f(e: Entite): Int {
                var n = 0;
                for (i in 0..3) { n = n + e.deepClone().vie; }
                return n;
            }
            """);
        Diagnostic warning = Assert.Single(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1625");
        Assert.Equal(FletDiagnosticSeverity.Warning, warning.Severity);
    });

    [Fact(Timeout = Timeout)]
    public Task AnObjectParameterNeverChangedGetsTheReadonlyHint() => Run(() =>
    {
        FletCompilation source = FletCompilation.Create(Classes + """
            fun lit(e: Entite): Int { return e.vie + e.armes.length; }
            fun change(e: Entite) { e.vie = 2; }
            fun garde(e: Entite): Entite { return e; }
            fun deja(readonly e: Entite): Int { return e.vie; }
            """, "copies.flet");
        Assert.DoesNotContain(source.Compile(CBackendTests.Host).Diagnostics,
            diagnostic => diagnostic.Code == "FLET1626"); // a build does not ask for hints
        source.ReportHints = true;
        FletCompilationResult compilation = source.Compile(CBackendTests.Host);
        Diagnostic hint = Assert.Single(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1626");
        Assert.Equal(FletDiagnosticSeverity.Hint, hint.Severity);
        Assert.Contains("'e'", hint.Message);
        Assert.Equal(Classes.Length + "fun lit(".Length, hint.Span.Start);
    });

    // ───────────────────────────── zero cost ─────────────────────────────

    /// <summary>
    /// A view is a promise the compiler checks, not an object: the same program with and without
    /// <c>readonly</c> and <c>Read&lt;T&gt;</c> compiles to the same instructions, the same constants and type
    /// names, and the same C. The two sources have the same length so that every span matches too.
    /// </summary>
    [Fact(Timeout = Timeout)]
    public Task AViewCompilesToTheSameBytecodeAndTheSameC() => Run(() =>
    {
        const string template = """
            class Entite { var pv: Int = 10; var armes: List<Int> = []; }
            fun total(@E: Entite): Int {
                var s = e.pv;
                for (a in e.armes) { s = s + a; }
                return s;
            }
            fun premier(v: @L): Int { return v[0]; }
            fun kernel(n: Int): Int { Entite e = Entite(); e.pv = n; e.armes.add(3); @V w = e; return total(e) + premier(e.armes) + w.pv; }
            """;
        string withViews = template.Replace("@E", "readonly e").Replace("@L", "Read<List<Int>>")
            .Replace("@V", "Read<Entite>");
        string without = template.Replace("@E", "         e").Replace("@L", "List<Int>      ")
            .Replace("@V", "Entite      ");
        Assert.Equal(withViews.Length, without.Length);

        BytecodeModule viewed = CompileModule(withViews);
        BytecodeModule plain = CompileModule(without);

        Assert.Equal(plain.Instructions.Select(Shape), viewed.Instructions.Select(Shape));
        Assert.Equal(plain.Constants.Select(constant => constant.ToString()),
            viewed.Constants.Select(constant => constant.ToString()));
        Assert.Equal(plain.Functions.Select(Signature), viewed.Functions.Select(Signature));
        Assert.DoesNotContain(viewed.Functions.SelectMany(function => function.Parameters),
            parameter => parameter.TypeName?.Contains("Read<", StringComparison.Ordinal) == true);

        FletCCompilationResult viewedC = new FletCCompiler(viewed, CBackendTests.Host).CompileFunction("kernel");
        FletCCompilationResult plainC = new FletCCompiler(plain, CBackendTests.Host).CompileFunction("kernel");
        Assert.True(viewedC.IsSuccess, viewedC.FailureReason?.ToString());
        Assert.Equal(plainC.Source, viewedC.Source);

        Assert.Equal(CBackendTests.RunOnVirtualMachine(plain, 5), CBackendTests.RunOnVirtualMachine(viewed, 5));
    });

    private static (OpCode, int, int) Shape(Instruction instruction) =>
        (instruction.OpCode, instruction.Operand, instruction.Operand2);

    private static string Signature(FletFunction function) =>
        $"{function.Name}({string.Join(", ", function.Parameters.Select(parameter => parameter.TypeName))}): " +
        $"{function.ReturnTypeName} locals {function.LocalCount}";

    private static Task Run(Action body) => Task.Run(body);

    private static FletCompilationResult Compile(string source) =>
        FletCompilation.Create(source, "copies.flet").Compile(CBackendTests.Host);

    private static BytecodeModule CompileModule(string source)
    {
        FletCompilationResult compilation = Compile(source);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        return compilation.Module!;
    }
}
