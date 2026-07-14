using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Runtime;
using Xunit;

namespace Froglet.Tests;

public sealed class NumericTypeTests
{
    [Theory]
    [InlineData("Int", "Int64", typeof(long))]
    [InlineData("Int8", "Int8", typeof(sbyte))]
    [InlineData("Int16", "Int16", typeof(short))]
    [InlineData("Int32", "Int32", typeof(int))]
    [InlineData("UInt8", "UInt8", typeof(byte))]
    [InlineData("Byte", "UInt8", typeof(byte))]
    [InlineData("UInt16", "UInt16", typeof(ushort))]
    [InlineData("UInt32", "UInt32", typeof(uint))]
    [InlineData("UInt64", "UInt64", typeof(ulong))]
    [InlineData("Float", "Float64", typeof(double))]
    [InlineData("Float32", "Float32", typeof(float))]
    [InlineData("Float64", "Float64", typeof(double))]
    public void Registry_ResolvesNumericTypesAndAliases(
        string typeName,
        string canonicalName,
        Type clrType)
    {
        Assert.True(FletTypeFacts.TryGetNumericType(typeName, out FletNumericType? numericType));
        Assert.Equal(canonicalName, numericType!.CanonicalName);
        Assert.Equal(clrType, numericType.ClrType);
        Assert.True(FletTypeFacts.IsBuiltIn(typeName));
    }

    [Fact]
    public void CompileAndExecute_EnforcesNumericContractsWithoutTypedLiteralSuffixes()
    {
        FletHost host = new FletHostBuilder().Build();
        FletCompilationResult compilation = FletCompilation.Create(
            """
            UInt8 alpha = 255;
            Byte channel = 128;
            Int16 offset = -32000;
            UInt32 mask = 4294967295;
            Float32 ratio = 2.5;
            Float64 precise = 2.5;
            """).Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult execution = vm.Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        AssertGlobal(vm, "alpha", FletValue.FromInteger(255));
        AssertGlobal(vm, "channel", FletValue.FromInteger(128));
        AssertGlobal(vm, "offset", FletValue.FromInteger(-32000));
        AssertGlobal(vm, "mask", FletValue.FromInteger(4294967295));
        AssertGlobal(vm, "ratio", FletValue.FromFloat(2.5));
        AssertGlobal(vm, "precise", FletValue.FromFloat(2.5));
    }

    [Fact]
    public void Compile_ReportsAnIntegerLiteralOutsideItsDeclaredRange()
    {
        FletCompilationResult compilation = FletCompilation
            .Create("UInt8 alpha = 256;")
            .Compile(new FletHostBuilder().Build());

        var diagnostic = Assert.Single(compilation.Diagnostics);
        Assert.Equal("FLET1234", diagnostic.Code);
        Assert.Contains("0 to 255", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Runtime_RejectsAComputedValueOutsideItsDeclaredRange()
    {
        FletHost host = new FletHostBuilder().Build();
        FletCompilationResult compilation = FletCompilation
            .Create("Int source = 250; UInt8 alpha = source + 10;")
            .Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.False(execution.IsSuccess);
        Assert.Equal("FLET2005", execution.Error?.Code);
        Assert.Contains("UInt8", execution.Error?.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Runtime_RechecksNumericRangeAfterCompoundAssignment()
    {
        FletHost host = new FletHostBuilder().Build();
        FletCompilationResult compilation = FletCompilation
            .Create("UInt8 alpha = 255; alpha += 1;")
            .Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.False(execution.IsSuccess);
        Assert.Equal("FLET2005", execution.Error?.Code);
    }

    [Fact]
    public void CompileAndExecute_AcceptsExactWidthIntegersInRangesAndIndexes()
    {
        FletHost host = new FletHostBuilder().Build();
        FletCompilationResult compilation = FletCompilation.Create(
            """
            Int32 end = 3;
            UInt8 index = 1;
            List<Int> values = [10, 20, 30];
            Int total = 0;
            for (item in 0..end) {
                total += item;
            }
            Int selected = values[index];
            """).Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult execution = vm.Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        AssertGlobal(vm, "total", FletValue.FromInteger(3));
        AssertGlobal(vm, "selected", FletValue.FromInteger(20));
    }

    [Fact]
    public void Compile_RejectsUnaryNegationOfUnsignedValues()
    {
        FletCompilationResult compilation = FletCompilation.Create(
            """
            UInt8 value = 1;
            var invalid = -value;
            """).Compile(new FletHostBuilder().Build());

        var diagnostic = Assert.Single(compilation.Diagnostics);
        Assert.Equal("FLET1224", diagnostic.Code);
        Assert.Contains("unsigned", diagnostic.Message, StringComparison.Ordinal);
    }

    private static void AssertGlobal(FletVirtualMachine vm, string name, FletValue expected)
    {
        Assert.True(vm.TryGetGlobal(name, out FletValue actual));
        Assert.Equal(expected, actual);
    }

    private static string FormatDiagnostics(FletCompilationResult compilation) =>
        string.Join(Environment.NewLine, compilation.Diagnostics.Select(diagnostic => diagnostic.ToString()));
}
