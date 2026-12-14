using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.ProjectSystem;
using Froglet.Runtime;
using Xunit;

namespace Froglet.Tests;

public sealed class ParallelProjectTests
{
    [Theory]
    [InlineData("include std", true)]
    [InlineData("parallel off", false)]
    [InlineData("parallel on", true)]
    [InlineData("project demo {\n parallel = off\n}", false)]
    [InlineData("project demo {\n parallel = on\n}", true)]
    public void ReadsBothManifestFormats(string text, bool expected)
    {
        FletProjectManifestResult parsed = FletProjectManifest.Parse(text);
        Assert.True(parsed.IsSuccess);
        Assert.Equal(expected, parsed.Manifest!.ParallelEnabled);
    }

    [Theory]
    [InlineData("parallel")]
    [InlineData("parallel false")]
    [InlineData("parallel on off")]
    [InlineData("parallel off\nparallel on")]
    [InlineData("project demo {\n parallel = nope\n}")]
    public void RejectsUnknownAndRepeatedSettings(string text)
    {
        FletProjectManifestResult parsed = FletProjectManifest.Parse(text);
        Assert.False(parsed.IsSuccess);
        Assert.Contains(parsed.Diagnostics, item => item.Code == "FLET1533");
    }

    [Fact]
    public void MigrationPreservesTheProjectLimit()
    {
        FletManifestMigrationResult migration = FletManifestMigration.Migrate("name demo\ninclude std\nparallel off\n");
        Assert.True(migration.Changed, migration.Error);
        Assert.Contains("parallel = off", migration.Text);
        Assert.False(FletProjectManifest.Parse(migration.Text!).Manifest!.ParallelEnabled);
        Assert.NotEqual(FletManifestMigration.Fingerprint(FletProjectManifest.Parse("parallel off").Manifest!),
            FletManifestMigration.Fingerprint(FletProjectManifest.Parse("parallel on").Manifest!));
    }

    [Fact]
    public void ProjectLimitDoesNotAffectTheNextCompilationOnTheSameHost()
    {
        string path = Path.GetFullPath("../../../../../Examples/Froglet/workers/sequential/main.flet",
            AppContext.BaseDirectory);
        StringWriter writer = new();
        FletHost host = WorkerTestKit.CreateHost(writer);
        FletCompilationResult project = FletCompilation.Create(File.ReadAllText(path), path).Compile(host);
        Assert.True(project.IsSuccess, string.Join("\n", project.Diagnostics));
        using (FletVirtualMachine vm = new(project.Module!, host))
            Assert.True(vm.Execute().IsSuccess);
        Assert.Equal("1\n[9, 25, 4]\n[1, 1, 1]\n", writer.ToString().ReplaceLineEndings("\n"));

        writer.GetStringBuilder().Clear();
        FletCompilationResult other = FletCompilation.Create("print(cpuCount());").Compile(host);
        Assert.True(other.IsSuccess);
        using (FletVirtualMachine vm = new(other.Module!, host))
            Assert.True(vm.Execute().IsSuccess);
        int expected = int.TryParse(Environment.GetEnvironmentVariable("FROGLET_THREADS"), out int n) && n > 0
            ? n : Environment.ProcessorCount;
        Assert.Equal(expected.ToString(), writer.ToString().Trim());
    }
}
