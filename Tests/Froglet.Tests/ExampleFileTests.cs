using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

public sealed class ExampleFileTests
{
    [Theory]
    [InlineData(
        "hello.flet",
        "Hello from Froglet!\nRunning on FrogEngine\n5\n" +
        "Number at index 0 is 1\nNumber at index 1 is 2\nNumber at index 2 is 3\n" +
        "Number at index 3 is 4\n10\n")]
    [InlineData("control_flow.flet", "Score 5\nLoop complete\n")]
    [InlineData("functions.flet", "factorial(6) 720\n10 is even true\n")]
    [InlineData("qualified_modules/main.flet", "9 is odd true\n")]
    [InlineData("internal_modules/main.flet", "Hello, frog #1\nHello, toad #2\nHello, pond!\nHello, newt #1 v2\nribbit...\n4\n")]
    [InlineData(
        "type_modules/main.flet",
        "frog player 12 8\nplayers created 1\n")]
    [InlineData("classes.flet", "score 6\n")]
    [InlineData(
        "constructors.flet",
        "point 3 4\npoint -3 -4\ntext frog\n25\nno distance to the moon\npoint 1 1 255\n" +
        "text lily pad\npoint 5 0\n")]
    [InlineData(
        "error_handling.flet",
        "Save failed: saves/slot-1.json\nSave attempt finished\nRequired score: 7\n" +
        "Missing score: SCORE_REQUIRED A score is required\n" +
        "Narrowed save path: saves/slot-2.json\n")]
    [InlineData(
        "nullability_defaults.flet",
        "defaults 0 0 false true\nprofile frog\ncollections 1 5 1 0\nscore 5\nseeded elixir\n" +
        "coalesced 8\n")]
    [InlineData(
        "collections.flet",
        "last 60\nwithout last [10, 20, 30, 40, 50]\nlast three [40, 50, 60]\n" +
        "reversed [60, 50, 40, 30, 20, 10]\nevery second reversed [60, 40, 20]\n" +
        "inventory 3 potion\nindexed 0 key\nindexed 1 potion\nindexed 2 coin\n" +
        "item key\nitem potion\nitem coin\nscore froggy 12\nscore toad 7\n")]
    [InlineData(
        "structs_static.flet",
        "after copy: 1 2\nafter ref: 4 6\nsecond: 11 22\nmap key: first position\n" +
        "equal: false\ncounter: 1 2\n")]
    [InlineData(
        "optional_collections.flet",
        "optional false frog\nscore 12 missing true\nloaded 7\n")]
    [InlineData(
        "casts.flet",
        "enemy dealing 3\nboss in phase 2\nharmless entity\ndamage of each 3 0\ndamage 3\nphase 0\nfrog 12 2\n3\n" +
        "FLET2012 Cannot cast an 'Enemy' to 'Boss'.\n")]
    [InlineData(
        "source_events.flet",
        "Score received 7 total 7\nScore audit 7\n" +
        "Score received 5 total 12\nScore audit 5\nDoEvent action\n")]
    [InlineData(
        "memory.flet",
        "rooms built 200\ncollected now 0\nwaiting for the next frame 0\nno pressure\nholds memory true\n")]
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
