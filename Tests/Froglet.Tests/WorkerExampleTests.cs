using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Runtime;
using Xunit;
using static Froglet.Tests.WorkerTestKit;

namespace Froglet.Tests;

/// <summary>
/// Examples/Froglet/workers/noise.flet: the noise image rendered by one thread and by workers in bands, each band's
/// buffer moved to its worker and handed back, with the same preview and checksum whatever the tier of the workers.
/// </summary>
public sealed class WorkerExampleTests
{
    private const string ExpectedPreview = """
        .:-=++=+=++*##*****##++====+***+
        -=---=+++++=-==+=++===+====---==
        ++===++*#*+==--===--==++*+=--:::
        -==++**++++++==-::===++===+==-=+
        =++*##****###+=====+***+*+++**+=
        +++=-==++++=-=+====---====+***++
        #*+==-===---==++*+=--:::-=---=++
        =++++==-::===++===+==-=+++==+++*
        """;

    [Theory(Timeout = TestTimeout)]
    [InlineData(FletWorkerTier.VirtualMachine)]
    [InlineData(FletWorkerTier.TypedIl)]
    public async Task TheBandsAddUpToTheImageOneThreadRenders(FletWorkerTier tier)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Examples", "workers", "noise.flet");
        Assert.True(File.Exists(path), $"The example was not copied to the test output: {path}");
        string output = await Bounded(() =>
        {
            StringWriter writer = new();
            FletHost host = CreateHost(writer, tier);
            FletCompilationResult compilation = FletCompilation.Create(File.ReadAllText(path), path).Compile(host);
            Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
            using FletVirtualMachine vm = new(compilation.Module!, host);
            FletExecutionResult execution = vm.Execute(new FletExecutionOptions { InstructionBudget = long.MaxValue });
            Assert.True(execution.IsSuccess, execution.Error?.ToString());
            return writer.ToString().ReplaceLineEndings("\n");
        });

        string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal($"noise 128x128, {Environment.ProcessorCount} workers", lines[0]);
        Assert.Equal(ExpectedPreview.ReplaceLineEndings("\n").Split('\n'), lines[1..9]);
        Assert.Equal($"bands {Math.Min(Environment.ProcessorCount, 128)} checksum equal true", lines[9]);
        Assert.StartsWith("time: one thread", lines[10], StringComparison.Ordinal);
    }
}
