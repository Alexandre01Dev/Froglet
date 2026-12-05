using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Representations chosen to allocate less on the two managed tiers — records held inline, function values called
/// without boxing, <c>range</c> in the Int form — held to the same results as the forms they replaced.
/// </summary>
public sealed class ValueAllocationTests
{
    private static FletHost CreateHost() =>
        new FletHostBuilder().AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true).Build();

    private static BytecodeModule Compile(string source, FletHost host)
    {
        FletCompilationResult compilation = FletCompilation.Create(source, "values.flet").Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        return compilation.Module!;
    }

    private static string OnVm(BytecodeModule module, FletHost host, string function, long argument)
    {
        using FletVirtualMachine machine = new(module, host);
        Assert.True(machine.Execute().IsSuccess);
        FletExecutionResult result = machine.InvokeFunction(function, [FletValue.FromInteger(argument)]);
        return result.IsSuccess ? result.Value.ToDisplayString() : "error " + result.Error!.Code;
    }

    private static string OnIl(BytecodeModule module, FletHost host, string function, long argument)
    {
        FletIlModuleCompilationResult il = new FletIlCompiler(module, host).CompileModule(null);
        Assert.True(il.IsSuccess, il.FailureReason);
        using FletIlCompiledModule compiled = il.Module!;
        compiled.Initialize();
        FletExecutionResult result = compiled.InvokeFunction(function, [FletValue.FromInteger(argument)]);
        return result.IsSuccess ? result.Value.ToDisplayString() : "error " + result.Error!.Code;
    }

    // Function values of every parameter and result type the IL tier converts directly, with and without an
    // environment, called through parameters typed as functions.
    private const string FunctionValues = """
        record Point { x: Int, y: Int }
        fun twice(f: fun(Int): Int, value: Int): Int { return f(f(value)); }
        fun narrow(f: fun(Int32, UInt8, Int16): Int32, a: Int32, b: UInt8, c: Int16): Int32 { return f(a, b, c); }
        fun floats(f: fun(Float, Float32): Float, a: Float, b: Float32): Float { return f(a, b); }
        fun flags(f: fun(Bool): Bool, value: Bool): Bool { return f(value); }
        fun texts(f: fun(String, String?): String, a: String, b: String?): String { return f(a, b); }
        fun points(f: fun(Point): Point, p: Point): Point { return f(p); }
        fun nothing(f: fun(Int): Void, value: Int) { f(value); }
        fun wide(f: fun(UInt32, UInt16, Int8): Int, a: UInt32, b: UInt16, c: Int8): Int { return f(a, b, c); }

        fun kernel(n: Int): String {
            Int bias = n % 7;
            Int seen = 0;
            String a = str(twice(fun(x: Int): Int => x * 3 + bias, n));
            String b = str(narrow(fun(x: Int32, y: UInt8, z: Int16): Int32 => x + y + z, 100000, 255, -300));
            String c = str(floats(fun(x: Float, y: Float32): Float => x * 0.5 + y, 3.0, 0.25));
            String d = str(flags(fun(x: Bool): Bool => !x, n > 3));
            String e = texts(fun(x: String, y: String?): String => x + (y ?? "none"), "a", null) +
                texts(fun(x: String, y: String?): String => x + (y ?? "none"), "b", "c");
            String f = str(points(fun(p: Point): Point => Point(x: p.y + bias, y: p.x), Point(x: 1, y: 2)));
            nothing(fun(x: Int) { seen = seen + x; }, n);
            String g = str(wide(fun(x: UInt32, y: UInt16, z: Int8): Int => x + y + z, 4000000000, 65535, -128));
            return a + " " + b + " " + c + " " + d + " " + e + " " + f + " " + str(seen) + " " + g;
        }
        // The typed IL tier compiles what the module's code reaches.
        String reached = kernel(1);
        """;

    [Theory]
    [InlineData(5L)]
    [InlineData(2L)]
    public void AFunctionValueGetsAndGivesTheSameValuesOnBothTiers(long argument)
    {
        FletHost host = CreateHost();
        BytecodeModule module = Compile(FunctionValues, host);
        string expected = OnVm(module, host, "kernel", argument);
        Assert.DoesNotContain("error", expected);
        Assert.Equal(expected, OnIl(module, host, "kernel", argument));
    }
}
