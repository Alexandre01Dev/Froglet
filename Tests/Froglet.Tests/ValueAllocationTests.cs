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
    private static FletRecordDefinition Definition(int count) =>
        new(0, "R", [.. Enumerable.Range(0, count).Select(index => new FletRecordFieldDefinition($"f{index}", "Any"))]);

    private static FletValue[] Values(int count) =>
        [.. Enumerable.Range(0, count).Select(index => index % 2 == 0
            ? FletValue.FromInteger(index * 10)
            : FletValue.FromString($"s{index}"))];

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(9)]
    public void AnInlineRecordIsTheRecordItsFieldsMake(int count)
    {
        FletRecordDefinition definition = Definition(count);
        FletValue[] fields = Values(count);
        FletRecordValue inline = FletInlineRecordValue.Create(definition, fields);
        FletRecordValue array = FletRecordValue.Adopt(definition, [.. fields]);

        Assert.Equal(count is >= 1 and <= FletInlineRecordValue.MaximumFields, inline is FletInlineRecordValue);
        Assert.Same(definition, inline.Definition);
        Assert.Equal(count, inline.Count);
        Assert.Equal(fields, inline.Fields);
        Assert.Equal(count, inline.Fields.Count);
        for (int index = 0; index < count; index++)
        {
            Assert.Equal(fields[index], inline.GetField(index));
            Assert.Equal(fields[index], inline.Fields[index]);
        }
        Assert.Throws<IndexOutOfRangeException>(() => inline.GetField(count));
        Assert.Throws<IndexOutOfRangeException>(() => inline.GetField(-1));

        // Equal to the array form, field for field, hash and text included, in both directions.
        Assert.True(inline.Equals(array));
        Assert.True(array.Equals(inline));
        Assert.Equal(array.GetHashCode(), inline.GetHashCode());
        Assert.Equal(array.ToDisplayString(), inline.ToDisplayString());

        FletRecordValue duplicate = inline.Duplicate();
        Assert.NotSame(inline, duplicate);
        Assert.Equal(inline.GetType(), duplicate.GetType());
        Assert.True(duplicate.Equals(inline));

        // A copy with each field replaced in turn changes that field alone and leaves the original as it was.
        for (int index = 0; index < count; index++)
        {
            FletRecordValue changed = inline.WithField(index, FletValue.FromInteger(-1));
            Assert.Equal(inline.GetType(), changed.GetType());
            for (int field = 0; field < count; field++)
                Assert.Equal(field == index ? FletValue.FromInteger(-1) : fields[field], changed.GetField(field));
            Assert.Equal(fields[index], inline.GetField(index));
            Assert.False(changed.Equals(inline));
        }
        Assert.ThrowsAny<IndexOutOfRangeException>(() => inline.WithField(count, FletValue.Null));
    }

    [Fact]
    public void TwoInlineRecordsDifferingInOneFieldDiffer()
    {
        FletRecordDefinition definition = Definition(4);
        FletRecordValue left = FletInlineRecordValue.Create(definition, Values(4));
        for (int index = 0; index < 4; index++)
        {
            FletValue[] other = Values(4);
            other[index] = FletValue.FromInteger(999);
            Assert.False(left.Equals(FletInlineRecordValue.Create(definition, other)));
        }
        Assert.Equal(Values(4), (IEnumerable<FletValue>)left.Fields);
    }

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

    [Fact]
    public void AFunctionValueCallAllocatesNoBoxOnTheIlTier()
    {
        // The call itself: the arguments' array the generated code builds, and nothing per argument or result.
        FletHost host = CreateHost();
        BytecodeModule module = Compile("""
            fun apply(f: fun(Int, Float): Int, value: Int): Int { return f(value, 0.5); }
            fun kernel(n: Int): Int {
                Int total = 0;
                var triple = fun(x: Int, y: Float): Int => x * 3;
                Int index = 0;
                while (index < n) { total += apply(triple, index); index += 1; }
                return total;
            }
            """, host);
        FletIlCompilationResult compiled = new FletIlCompiler(module, host).CompileFunction("kernel");
        Assert.True(compiled.IsSuccess, compiled.FailureReason);
        Func<long, long> kernel = compiled.Function!.CreateDelegate<Func<long, long>>();
        Assert.Equal(3 * 4950, kernel(100));
        long before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(3 * 4950, kernel(100));
        long perCall = (GC.GetAllocatedBytesForCurrentThread() - before) / 100;
        // A FletValue[2] is 72 bytes; the boxed path took more than 500.
        Assert.True(perCall <= 80, $"{perCall} bytes per call");
    }

    [Theory]
    [InlineData("str(range(0, 5))", "[0, 1, 2, 3, 4]")]
    [InlineData("str(range(5, 0, -2))", "[5, 3, 1]")]
    [InlineData("str(range(3, 3))", "[]")]
    [InlineData("str(range(9223372036854775806, 9223372036854775807))", "[9223372036854775806]")]
    public void RangeIsAListOfIntsInTheIntForm(string expression, string expected)
    {
        FletHost host = CreateHost();
        BytecodeModule module = Compile(
            $"fun kernel(n: Int): String {{ List<Int> values = range(0, 3); values.add(n); return {expression}; }}\n" +
            "fun form(n: Int): List<Int> { return range(0, n); }\n" +
            "String reached = kernel(1);\nList<Int> formed = form(1);", host);
        Assert.Equal(expected, OnVm(module, host, "kernel", 1));
        Assert.Equal(expected, OnIl(module, host, "kernel", 1));
        using FletVirtualMachine machine = new(module, host);
        Assert.True(machine.Execute().IsSuccess);
        Assert.Equal(FletListForm.Int64, machine.InvokeFunction("form", [FletValue.FromInteger(4)]).Value.AsList().Form);
    }

    // Each name read once and remembered: the second reading of a name must give what the first gave, a name that is
    // not a Result included.
    [Theory]
    [InlineData("Result<Int, Error>", true, "Int", "Error")]
    [InlineData("Result<List<Int>, Map<String, Int>>", true, "List<Int>", "Map<String, Int>")]
    [InlineData("Result<Int>", false, "Any", "Any")]
    [InlineData("Option<Int>", false, "Any", "Any")]
    [InlineData("Result", false, "Any", "Any")]
    public void AResultNameReadsTheSameEveryTime(string name, bool isResult, string success, string error)
    {
        for (int reading = 0; reading < 2; reading++)
        {
            Assert.Equal(isResult, FletTypeFacts.TryGetResultTypes(name, out string ok, out string err));
            Assert.Equal(success, ok);
            Assert.Equal(error, err);
        }
    }

    // A function contract is checked on every call of a function that takes one; with its signature remembered, a
    // value of another signature is still refused, on the first call and on the next.
    [Fact]
    public void AFunctionContractStillRefusesAnotherSignatureOnEveryCall()
    {
        FletHost host = CreateHost();
        BytecodeModule module = Compile("""
            fun apply(f: fun(Int): Int, value: Int): Int { return f(value); }
            fun kernel(n: Int): Int { return apply(fun(x: Int): Int => x + n, n); }
            fun wrong(n: Int): Int {
                Any f = fun(x: Float): Int => n;
                return apply(f, n);
            }
            """, host);
        using FletVirtualMachine machine = new(module, host);
        Assert.True(machine.Execute().IsSuccess);
        for (int call = 0; call < 2; call++)
        {
            Assert.Equal(6, machine.InvokeFunction("kernel", [FletValue.FromInteger(3)]).Value.AsInteger());
            Assert.Equal("FLET2005", machine.InvokeFunction("wrong", [FletValue.FromInteger(3)]).Error?.Code);
        }
    }
}
