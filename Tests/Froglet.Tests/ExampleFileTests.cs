using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

public sealed class ExampleFileTests
{
    [Theory]
    [InlineData("hello.flet", "Hello from Froglet!\nRunning on FrogEngine\nfalse\n")]
    [InlineData("control_flow.flet", "Score 5\nLoop complete\n")]
    [InlineData("functions.flet", "factorial(6) 720\n10 is even true\n")]
    [InlineData("modules/main.flet", "9 is odd true\n")]
    [InlineData("classes.flet", "score 6\n")]
    [InlineData(
        "collections.flet",
        "inventory 3 potion\nindexed 0 key\nindexed 1 potion\nindexed 2 coin\n" +
        "item key\nitem potion\nitem coin\nscore froggy 12\nscore toad 7\n")]
    public void Example_CompilesAndExecutesFromARealFletFile(string fileName, string expectedOutput)
    {
        string filePath = Path.Combine(AppContext.BaseDirectory, "Examples", fileName);
        Assert.True(File.Exists(filePath), $"Example file was not copied to the test output: {filePath}");

        string source = File.ReadAllText(filePath);
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .Build();
        FletCompilationResult compilation = FletCompilation.Create(source, filePath).Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute();

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.Equal(expectedOutput.ReplaceLineEndings(), output.ToString());
        Assert.InRange(execution.ExecutedInstructionCount, 1, FletExecutionOptions.DefaultInstructionBudget);
    }

    [Fact]
    public void InstructionBudgetExample_StopsWithoutBlockingTheHost()
    {
        string filePath = Path.Combine(
            AppContext.BaseDirectory,
            "Examples",
            "errors",
            "instruction_budget.flet");
        Assert.True(File.Exists(filePath), $"Example file was not copied to the test output: {filePath}");

        string source = File.ReadAllText(filePath);
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .Build();
        FletCompilationResult compilation = FletCompilation.Create(source, filePath).Compile(host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));

        FletExecutionResult execution = new FletVirtualMachine(compilation.Module!, host).Execute(
            new FletExecutionOptions { InstructionBudget = 100 });

        Assert.False(execution.IsSuccess);
        Assert.NotNull(execution.Error);
        Assert.Equal("FLET5001", execution.Error.Code);
        Assert.Equal("Instruction budget of 100 was exceeded.", execution.Error.Message);
        Assert.Equal(filePath, execution.Error.FilePath);
        Assert.Equal(100, execution.ExecutedInstructionCount);
    }

    private static string FormatDiagnostics(FletCompilationResult result) =>
        string.Join(Environment.NewLine, result.Diagnostics.Select(diagnostic => diagnostic.ToString()));
}
