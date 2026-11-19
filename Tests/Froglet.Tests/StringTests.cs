using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

public sealed class StringTests
{
    [Fact]
    public void Execute_SupportsImmutableStringPropertiesAndMethods()
    {
        const string source = """
            var name: String = "Froglet";
            var length: Int = name.length;
            var empty: Bool = name.isEmpty;
            var contains: Bool = name.contains("ogle");
            var starts: Bool = name.startsWith("Frog");
            var ends: Bool = name.endsWith("let");
            var index: Int = name.indexOf("let");
            var changed: String = "  frog  ".trim().toUpper().replace("FROG", "TOAD");
            """;
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult execution = vm.Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        AssertGlobal(vm, "length", FletValue.FromInteger(7));
        AssertGlobal(vm, "empty", FletValue.False);
        AssertGlobal(vm, "contains", FletValue.True);
        AssertGlobal(vm, "starts", FletValue.True);
        AssertGlobal(vm, "ends", FletValue.True);
        AssertGlobal(vm, "index", FletValue.FromInteger(4));
        AssertGlobal(vm, "changed", FletValue.FromString("TOAD"));
    }

    [Fact]
    public void Execute_StringLengthCountsUtf16CodeUnits()
    {
        string source = "var ascii: Int = \"frog\".length;\n" +
            "var emoji: Int = \"\U0001F438\".length;\n" +
            "var combining: Int = \"e\u0301\".length;\n" +
            "var empty: Int = \"\".length;";
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        using FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult execution = vm.Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        AssertGlobal(vm, "ascii", FletValue.FromInteger(4));
        AssertGlobal(vm, "emoji", FletValue.FromInteger(2));
        AssertGlobal(vm, "combining", FletValue.FromInteger(2));
        AssertGlobal(vm, "empty", FletValue.FromInteger(0));
    }

    [Fact]
    public void Compile_AllowsReadOnlyStringOperationsInRealTimeCallbacks()
    {
        FletCompilationResult compilation = FletCompilation
            .Create("var text = \"frog\"; on game.update(dt) { var found = text.contains(\"r\"); }")
            .Compile(CreateHost());

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
    }

    [Fact]
    public void Compile_RejectsAllocatingStringOperationsInRealTimeCallbacks()
    {
        FletCompilationResult compilation = FletCompilation
            .Create("var text = \"frog\"; on game.update(dt) { var upper = text.toUpper(); }")
            .Compile(CreateHost());

        var diagnostic = Assert.Single(compilation.Diagnostics);
        Assert.Equal("FLET5004", diagnostic.Code);
        Assert.Contains("std.String.toUpper", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Execute_ReportsInvalidSubstringBounds()
    {
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation
            .Create("var value = \"frog\".substring(2, 9);", "string-error.flet")
            .Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.False(execution.IsSuccess);
        Assert.Equal("FLET3002", execution.Error?.Code);
        Assert.Equal("substring length must remain within the String bounds.", execution.Error?.Message);
    }

    private static FletHost CreateHost() => new FletHostBuilder()
        .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
        .AddModule(new TestGameFletModule())
        .Build();

    private static void AssertGlobal(FletVirtualMachine vm, string name, FletValue expected)
    {
        Assert.True(vm.TryGetGlobal(name, out FletValue actual));
        Assert.Equal(expected, actual);
    }

    private static string FormatDiagnostics(FletCompilationResult result) =>
        string.Join(Environment.NewLine, result.Diagnostics.Select(diagnostic => diagnostic.ToString()));
}
