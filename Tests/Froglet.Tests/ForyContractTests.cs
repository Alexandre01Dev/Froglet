using Froglet.Fory;
using Froglet.Fory.Codecs;
using Froglet.Hosting;
using Xunit;

namespace Froglet.Tests;

/// <summary>The shipped fory.fleti and codec.fleti are exactly what the live modules describe.</summary>
public sealed class ForyContractTests
{
    [Theory]
    [InlineData("fory")]
    [InlineData("codec")]
    public void PhysicalInterface_ExactlyMatchesTheLiveDescriptor(string module)
    {
        ForyFletModule fory = new();
        FletHost host = new FletHostBuilder().AddModule(fory).AddModule(new CodecFletModule(fory)).Build();
        string generated = FletLibraryInterfaceGenerator.Generate(host, "std." + module);
        string path = Path.Combine(FindRepositoryRoot(), "Bundled", "std." + module, "interfaces", $"{module}.fleti");
        // FROGLET_WRITE_CONTRACTS=1 rewrites the files after an interface change; the test then holds them.
        if (Environment.GetEnvironmentVariable("FROGLET_WRITE_CONTRACTS") == "1")
            File.WriteAllText(path, generated, new System.Text.UTF8Encoding(false));
        Assert.Equal(generated, File.ReadAllText(path).Replace("\r\n", "\n"));
    }

    private static string FindRepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Froglet.sln")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new DirectoryNotFoundException("Unable to locate the repository root.");
    }
}
