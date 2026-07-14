using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Xunit;

namespace Froglet.Tests;

public sealed class IlCompilationTests
{
    [Fact]
    public void CompileFunction_ExecutesTypedIntegerLoop()
    {
        FletIlCompiledFunction function = CompileFunction(
            """
            fun kernel(iterations: Int): Int {
                Int checksum = 0;
                Int index = 0;
                while (index < iterations) {
                    checksum += (index % 97) * 3;
                    index += 1;
                }
                return checksum;
            }
            """,
            "kernel");
        Func<long, long> kernel = function.CreateDelegate<Func<long, long>>();

        Assert.Equal(NativeKernel(250_000), kernel(250_000));
    }

    [Theory]
    [InlineData(4, 8)]
    [InlineData(11, 10)]
    public void CompileFunction_ExecutesTypedBranches(long value, long expected)
    {
        FletIlCompiledFunction function = CompileFunction(
            """
            fun choose(value: Int): Int {
                if (value > 10) {
                    return 10;
                }
                return value * 2;
            }
            """,
            "choose");
        Func<long, long> choose = function.CreateDelegate<Func<long, long>>();

        Assert.Equal(expected, choose(value));
    }

    [Fact]
    public void CompileFunction_ExecutesTypedBooleanOperations()
    {
        FletIlCompiledFunction function = CompileFunction(
            """
            fun isSmallAndDifferent(value: Int): Bool {
                return value < 10 && value != 5;
            }
            """,
            "isSmallAndDifferent");
        Func<long, bool> predicate = function.CreateDelegate<Func<long, bool>>();

        Assert.True(predicate(4));
        Assert.False(predicate(5));
        Assert.False(predicate(12));
    }

    [Fact]
    public void CompileFunction_PreservesCheckedIntegerOverflow()
    {
        FletIlCompiledFunction function = CompileFunction(
            "fun increment(value: Int): Int { return value + 1; }",
            "increment");
        Func<long, long> increment = function.CreateDelegate<Func<long, long>>();

        Assert.Throws<OverflowException>(() => increment(long.MaxValue));
    }

    [Fact]
    public void CompileFunction_PreservesCheckedIntegerNegation()
    {
        FletIlCompiledFunction function = CompileFunction(
            "fun negate(value: Int): Int { return -value; }",
            "negate");
        Func<long, long> negate = function.CreateDelegate<Func<long, long>>();

        Assert.Equal(-42, negate(42));
        Assert.Throws<OverflowException>(() => negate(long.MinValue));
    }

    [Fact]
    public void CompileFunction_UsesCheckedUInt8Boundaries()
    {
        FletIlCompiledFunction function = CompileFunction(
            "fun increment(value: UInt8): UInt8 { return value + 1; }",
            "increment");
        Func<byte, byte> increment = function.CreateDelegate<Func<byte, byte>>();

        Assert.Equal(255, increment(254));
        Assert.Throws<OverflowException>(() => increment(255));
    }

    [Fact]
    public void CompileFunction_UsesNativeInt32Arithmetic()
    {
        FletIlCompiledFunction function = CompileFunction(
            "fun add(left: Int32, right: Int32): Int32 { return left + right; }",
            "add");
        Func<int, int, int> add = function.CreateDelegate<Func<int, int, int>>();

        Assert.Equal(42, add(19, 23));
        Assert.Throws<OverflowException>(() => add(int.MaxValue, 1));
    }

    [Fact]
    public void CompileFunction_UsesUnsignedArithmeticAndComparisons()
    {
        FletIlCompiledFunction addFunction = CompileFunction(
            "fun add(left: UInt32, right: UInt32): UInt32 { return left + right; }",
            "add");
        FletIlCompiledFunction compareFunction = CompileFunction(
            "fun greater(left: UInt32, right: UInt32): Bool { return left > right; }",
            "greater");
        Func<uint, uint, uint> add = addFunction.CreateDelegate<Func<uint, uint, uint>>();
        Func<uint, uint, bool> greater = compareFunction.CreateDelegate<Func<uint, uint, bool>>();

        Assert.Equal(42u, add(19, 23));
        Assert.Throws<OverflowException>(() => add(uint.MaxValue, 1));
        Assert.True(greater(uint.MaxValue, 1));
    }

    [Fact]
    public void CompileFunction_UsesNativeFloat32AndFloat64Arithmetic()
    {
        FletIlCompiledFunction singleFunction = CompileFunction(
            "fun scale(value: Float32): Float32 { return value * 2.0; }",
            "scale");
        FletIlCompiledFunction doubleFunction = CompileFunction(
            "fun add(left: Float64, right: Float64): Float64 { return left + right; }",
            "add");
        Func<float, float> scale = singleFunction.CreateDelegate<Func<float, float>>();
        Func<double, double, double> add = doubleFunction.CreateDelegate<Func<double, double, double>>();

        Assert.Equal(5.0f, scale(2.5f));
        Assert.Equal(4.0, add(1.5, 2.5));
    }

    [Fact]
    public void CompileFunction_ChecksFloat64ToFloat32Narrowing()
    {
        FletIlCompiledFunction function = CompileFunction(
            "fun narrow(value: Float64): Float32 { return value; }",
            "narrow");
        Func<double, float> narrow = function.CreateDelegate<Func<double, float>>();

        Assert.Equal(2.5f, narrow(2.5));
        Assert.Throws<OverflowException>(() => narrow(double.MaxValue));
    }

    [Fact]
    public void CompileFunction_PreservesFloatingPointNaNComparisonSemantics()
    {
        FletIlCompiledFunction function = CompileFunction(
            "fun between(left: Float32, right: Float32): Bool { return left <= right; }",
            "between");
        Func<float, float, bool> between = function.CreateDelegate<Func<float, float, bool>>();

        Assert.True(between(1.0f, 2.0f));
        Assert.False(between(float.NaN, 2.0f));
        Assert.False(between(1.0f, float.NaN));
    }

    [Fact]
    public void CompileFunction_UsesFullUInt64DelegateSignatures()
    {
        FletIlCompiledFunction function = CompileFunction(
            "fun identity(value: UInt64): UInt64 { return value; }",
            "identity");
        Func<ulong, ulong> identity = function.CreateDelegate<Func<ulong, ulong>>();

        Assert.Equal(ulong.MaxValue, identity(ulong.MaxValue));
    }

    [Fact]
    public void CompileFunction_RejectsDynamicParametersForVmFallback()
    {
        FletCompilationResult compilation = Compile(
            "fun increment(value): Int { return value + 1; }");
        FletIlCompilationResult ilCompilation = new FletIlCompiler(compilation.Module!)
            .CompileFunction("increment");

        Assert.False(ilCompilation.IsSuccess);
        Assert.Contains("explicit type", ilCompilation.FailureReason, StringComparison.Ordinal);
    }

    [Fact]
    public void CreateDelegate_RejectsAnIncompatibleSignature()
    {
        FletIlCompiledFunction function = CompileFunction(
            "fun increment(value: Int): Int { return value + 1; }",
            "increment");

        Assert.Throws<ArgumentException>(() => function.CreateDelegate<Func<int, int>>());
    }

    [Fact]
    public void Invoke_ExecutesAFunctionThroughTheToolingBoundary()
    {
        FletIlCompiledFunction function = CompileFunction(
            "fun increment(value: Int): Int { return value + 1; }",
            "increment");

        object? result = function.Invoke(41L);

        Assert.Equal(typeof(long), function.ReturnType);
        Assert.Equal([typeof(long)], function.ParameterTypes);
        Assert.Equal(42L, result);
    }

    [Fact]
    public void Invoke_RejectsAnArgumentWithTheWrongClrType()
    {
        FletIlCompiledFunction function = CompileFunction(
            "fun increment(value: Int): Int { return value + 1; }",
            "increment");

        ArgumentException exception = Assert.Throws<ArgumentException>(() => function.Invoke(41));

        Assert.Contains("must be 'Int64'", exception.Message, StringComparison.Ordinal);
    }

    private static FletIlCompiledFunction CompileFunction(string source, string functionName)
    {
        FletCompilationResult compilation = Compile(source);
        FletIlCompilationResult ilCompilation = new FletIlCompiler(compilation.Module!)
            .CompileFunction(functionName);

        Assert.True(ilCompilation.IsSuccess, ilCompilation.FailureReason);
        return ilCompilation.Function!;
    }

    private static FletCompilationResult Compile(string source)
    {
        FletHost host = new FletHostBuilder().Build();
        FletCompilationResult compilation = FletCompilation.Create(source, "il-test.flet").Compile(host);
        Assert.True(
            compilation.IsSuccess,
            string.Join(Environment.NewLine, compilation.Diagnostics.Select(diagnostic => diagnostic.ToString())));
        return compilation;
    }

    private static long NativeKernel(long iterations)
    {
        long checksum = 0;
        for (long index = 0; index < iterations; index++)
            checksum += index % 97 * 3;
        return checksum;
    }
}
