using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Gpu.Runtime;

namespace Froglet.Gpu.Tests;

/// <summary>
/// The GPU subset is checked at compile time: every rejected construct gives its code, at its line, with a message
/// that names it.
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
        Assert.False(result.IsSuccess, "the compilation should have failed");
        return result.Diagnostics;
    }

    /// <summary>The body starts at line 5: body line `bodyLine` is file line 4 + bodyLine.</summary>
    private static void AssertAt(IReadOnlyList<Diagnostic> diagnostics, string code, int bodyLine, string mention)
    {
        Diagnostic? found = diagnostics.FirstOrDefault(d => d.Code == code);
        Assert.True(found is not null,
            $"{code} expected; got: {string.Join(" | ", diagnostics.Select(d => d.ToString()))}");
        Assert.Equal(4 + bodyLine, found!.Position.Line);
        Assert.Contains(mention, found.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void StringIsRefused() => AssertAt(Errors("""
        for (i in 0..xs.length) {
            var s = "text";
        }
        """), "FLET1943", 2, "string");

    [Fact]
    public void AllocationIsRefused() => AssertAt(Errors("""
        for (i in 0..xs.length) {
            var l = [1, 2, 3];
        }
        """), "FLET1944", 2, "allocate");

    [Fact]
    public void RecursionIsRefused() => AssertAt(Errors("""
        for (i in 0..xs.length) {
            k(xs);
        }
        """), "FLET1945", 2, "recursion");

    [Fact]
    public void OtherFunctionCallIsRefused() => AssertAt(Errors("""
        for (i in 0..xs.length) {
            xs[i] = helper(xs[i]);
        }
        """), "FLET1945", 2, "helper");

    [Fact]
    public void ClosureIsRefused() => AssertAt(Errors("""
        for (i in 0..xs.length) {
            var f = fun(x: Int): Int => x + 1;
        }
        """), "FLET1946", 2, "closure");

    [Fact]
    public void InputOutputIsRefused() => AssertAt(Errors("""
        for (i in 0..xs.length) {
            print(xs[i]);
        }
        """), "FLET1948", 2, "print");

    [Fact]
    public void RaceOnOuterVariableIsRefused() => AssertAt(Errors("""
        var total = 0.0;
        for (i in 0..xs.length) {
            total += xs[i];
        }
        """), "FLET1949", 3, "race");

    [Fact]
    public void ParameterWriteIsRefused() => AssertAt(Errors("""
        for (i in 0..xs.length) {
            n = 3;
        }
        """, "xs: List<Float32>, n: Int"), "FLET1949", 2, "shared");

    [Fact]
    public void DoubleListParameterIsRefused() =>
        AssertAt(Errors("for (i in 0..xs.length) { }", "xs: List<Float>"), "FLET1941", 0, "Float32");

    [Fact]
    public void StringParameterIsRefused() =>
        AssertAt(Errors("for (i in 0..1) { }", "name: String"), "FLET1943", 0, "string");

    [Fact]
    public void ReturnValueIsRefused() => AssertAt(Errors("""
        for (i in 0..xs.length) {
            return 1;
        }
        """), "FLET1942", 2, "value");

    [Fact]
    public void BreakOutOfParallelLoopIsRefused() => AssertAt(Errors("""
        for (i in 0..xs.length) {
            break;
        }
        """), "FLET1940", 2, "break");

    [Fact]
    public void MissingParallelLoopIsRefused() => AssertAt(Errors("""
        var a = 1;
        """), "FLET1940", 0, "for");

    [Fact]
    public void StatementAfterLoopIsRefused() => AssertAt(Errors("""
        for (i in 0..xs.length) {
            xs[i] = 1.0;
        }
        var after = 2;
        """), "FLET1940", 4, "Nothing follows");

    [Fact]
    public void TryIsRefused() => AssertAt(Errors("""
        for (i in 0..xs.length) {
            throw "x";
        }
        """), "FLET1947", 2, "throw");

    [Fact]
    public void GlobalReadIsRefused() => AssertAt(Errors("""
        for (i in 0..xs.length) {
            xs[i] = someGlobal;
        }
        """), "FLET1950", 2, "globals");

    [Fact]
    public void BadModeIsRefused() => AssertAt(Errors("for (i in 0..xs.length) { }", annotation: "@gpu(mode: \"fast\")"),
        "FLET1951", -1, "mode");

    [Fact]
    public void BadWorkgroupIsRefused() =>
        AssertAt(Errors("for (i in 0..xs.length) { }", annotation: "@gpu(workgroup: 48)"), "FLET1951", -1,
            "power of two");
}
