using System.Text;
using Froglet.Tests.SelfHost;
using Xunit;

namespace Froglet.Tests.Ccmel;

/// <summary>
/// Tools/Ccmel/host-surface.txt is what CCMEL knows of its host. It is committed, so that the bootstrap
/// (Tools/Ccmel/bootstrap.sh) needs no .NET test run; this test fails when the C# host changed and the file did not.
/// Set CCMEL_WRITE_SURFACE=1 to rewrite it.
/// </summary>
[Trait("Category", "Ccmel")]
public sealed class CcmelHostSurfaceTests
{
    [Fact]
    public void TheCommittedHostSurfaceIsCurrent()
    {
        string path = Path.Combine(FletSelfHostPaths.RepositoryRoot(), CcmelHost.SurfacePath);
        string expected = CcmelHost.Surface();
        if (Environment.GetEnvironmentVariable("CCMEL_WRITE_SURFACE") == "1")
            File.WriteAllText(path, expected, new UTF8Encoding(false));
        Assert.True(File.Exists(path), $"{path} is missing: run this test with CCMEL_WRITE_SURFACE=1.");
        string committed = File.ReadAllText(path, Encoding.UTF8).Replace("\r\n", "\n");
        Assert.True(committed == expected,
            $"{CcmelHost.SurfacePath} is out of date: run this test with CCMEL_WRITE_SURFACE=1 and commit the file.");
    }
}
