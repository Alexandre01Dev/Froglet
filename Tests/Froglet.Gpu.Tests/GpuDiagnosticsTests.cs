using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Gpu.Runtime;

namespace Froglet.Gpu.Tests;

/// <summary>
/// Le sous-ensemble GPU est vérifié à la compilation : chaque construction refusée donne son code, à sa ligne, avec
/// un message qui la nomme.
/// </summary>
[Collection("gpu")]
public sealed class GpuDiagnosticsTests
{
    private static IReadOnlyList<Diagnostic> Errors(string body, string parameters = "xs: List<Float32>",
        string annotation = "@gpu")
    {
        string source = $$"""
            use frog.gpu;

            {{annotation}}
            fun k({{parameters}}) {
            {{body}}
            }
            """;
        FletCompilationResult result = GpuTestHost.Compile(source, out GpuRuntime runtime);
        runtime.Dispose();
        Assert.False(result.IsSuccess, "la compilation aurait dû échouer");
        return result.Diagnostics;
    }

    /// <summary>Le corps commence ligne 5 : la ligne `line` du corps est la ligne 4 + line du fichier.</summary>
    private static void AssertAt(IReadOnlyList<Diagnostic> diagnostics, string code, int bodyLine, string mention)
    {
        Diagnostic? found = diagnostics.FirstOrDefault(d => d.Code == code);
        Assert.True(found is not null,
            $"{code} attendu ; reçu : {string.Join(" | ", diagnostics.Select(d => d.ToString()))}");
        Assert.Equal(4 + bodyLine, found!.Position.Line);
        Assert.Contains(mention, found.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void StringIsRefused() => AssertAt(Errors("""
        for (i in 0..xs.length) {
            var s = "texte";
        }
        """), "FLET1923", 2, "chaîne");

    [Fact]
    public void AllocationIsRefused() => AssertAt(Errors("""
        for (i in 0..xs.length) {
            var l = [1, 2, 3];
        }
        """), "FLET1924", 2, "alloue");

    [Fact]
    public void RecursionIsRefused() => AssertAt(Errors("""
        for (i in 0..xs.length) {
            k(xs);
        }
        """), "FLET1925", 2, "récursion");

    [Fact]
    public void OtherFunctionCallIsRefused() => AssertAt(Errors("""
        for (i in 0..xs.length) {
            xs[i] = helper(xs[i]);
        }
        """), "FLET1925", 2, "helper");

    [Fact]
    public void ClosureIsRefused() => AssertAt(Errors("""
        for (i in 0..xs.length) {
            var f = fun(x: Int): Int => x + 1;
        }
        """), "FLET1926", 2, "closure");

    [Fact]
    public void InputOutputIsRefused() => AssertAt(Errors("""
        for (i in 0..xs.length) {
            print(xs[i]);
        }
        """), "FLET1928", 2, "print");

    [Fact]
    public void RaceOnOuterVariableIsRefused() => AssertAt(Errors("""
        var total = 0.0;
        for (i in 0..xs.length) {
            total += xs[i];
        }
        """), "FLET1929", 3, "course");

    [Fact]
    public void ParameterWriteIsRefused() => AssertAt(Errors("""
        for (i in 0..xs.length) {
            n = 3;
        }
        """, "xs: List<Float32>, n: Int"), "FLET1929", 2, "partagé");

    [Fact]
    public void DoubleListParameterIsRefused() =>
        AssertAt(Errors("for (i in 0..xs.length) { }", "xs: List<Float>"), "FLET1921", 0, "Float32");

    [Fact]
    public void StringParameterIsRefused() =>
        AssertAt(Errors("for (i in 0..1) { }", "name: String"), "FLET1923", 0, "chaîne");

    [Fact]
    public void ReturnValueIsRefused() => AssertAt(Errors("""
        for (i in 0..xs.length) {
            return 1;
        }
        """), "FLET1922", 2, "valeur");

    [Fact]
    public void BreakOutOfParallelLoopIsRefused() => AssertAt(Errors("""
        for (i in 0..xs.length) {
            break;
        }
        """), "FLET1920", 2, "break");

    [Fact]
    public void MissingParallelLoopIsRefused() => AssertAt(Errors("""
        var a = 1;
        """), "FLET1920", 0, "for");

    [Fact]
    public void StatementAfterLoopIsRefused() => AssertAt(Errors("""
        for (i in 0..xs.length) {
            xs[i] = 1.0;
        }
        var after = 2;
        """), "FLET1920", 4, "Rien ne suit");

    [Fact]
    public void TryIsRefused() => AssertAt(Errors("""
        for (i in 0..xs.length) {
            throw "x";
        }
        """), "FLET1927", 2, "throw");

    [Fact]
    public void GlobalReadIsRefused() => AssertAt(Errors("""
        for (i in 0..xs.length) {
            xs[i] = someGlobal;
        }
        """), "FLET1930", 2, "globales");

    [Fact]
    public void BadModeIsRefused() => AssertAt(Errors("for (i in 0..xs.length) { }", annotation: "@gpu(mode: \"fast\")"),
        "FLET1931", -1, "mode");

    [Fact]
    public void BadWorkgroupIsRefused() =>
        AssertAt(Errors("for (i in 0..xs.length) { }", annotation: "@gpu(workgroup: 48)"), "FLET1931", -1,
            "puissance de deux");
}
