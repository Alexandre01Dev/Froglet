using Xunit;

namespace Froglet.Registry.Tests;

/// <summary>
/// <c>frog migrate</c> run as a user runs it (the real <c>frog</c>, offline, a private <c>FROG_HOME</c>): what it does
/// to folders that hold both manifests, to a tree with <c>--recursive</c>, and with <c>--check</c>. The conversion and
/// the renames themselves are tested in Froglet.Tests (ManifestMigrationTests, FrogOwnerNameTests).
/// </summary>
public sealed class MigrateCommandTests : IDisposable
{
    private const string LineFormat = "# an app\nname demo\nversion 0.1.0\nfroglet 0.1\ninclude std\n";
    private const string Block = "project demo {\n    version = \"0.1.0\"\n    include std\n}\n";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "frog-migrate-cli-" + Guid.NewGuid().ToString("N"));

    public MigrateCommandTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task AFolderWithBothManifestsIsAnErrorAndNothingIsWritten()
    {
        string folder = Folder("both", ("project.pad", Block), ("froglet.fletproj", LineFormat));

        (int exit, string output) = await Frog(folder, "migrate", "--offline");

        Assert.NotEqual(0, exit);
        Assert.Contains("both project.pad and froglet.fletproj are here", output, StringComparison.Ordinal);
        Assert.Equal(Block, File.ReadAllText(Path.Combine(folder, "project.pad")));
        Assert.Equal(LineFormat, File.ReadAllText(Path.Combine(folder, "froglet.fletproj")));
    }

    [Fact]
    public async Task RecursiveFindsEachFolderOnceUnderEitherNameAndSkipsInstalledPackages()
    {
        string tree = Path.Combine(_root, "tree");
        Folder(Path.Combine("tree", "old"), ("froglet.fletproj", LineFormat));
        Folder(Path.Combine("tree", "current"), ("project.pad", Block));
        string both = Folder(Path.Combine("tree", "both"), ("project.pad", Block), ("froglet.fletproj", LineFormat));
        string installed = Folder(Path.Combine("tree", "old", ".frog", "packages", "dep"), ("froglet.fletproj", LineFormat));
        string built = Folder(Path.Combine("tree", "bin", "copy"), ("froglet.fletproj", LineFormat));

        (int exit, string output) = await Frog(tree, "migrate", "--recursive", "--offline");

        // The folder with both names is one folder with an error, not two.
        Assert.Contains("1 manifest migrated, 1 already current, 1 with errors.", output, StringComparison.Ordinal);
        Assert.NotEqual(0, exit);
        Assert.False(File.Exists(Path.Combine(tree, "old", "froglet.fletproj")));
        Assert.StartsWith("// an app\nproject demo {", File.ReadAllText(Path.Combine(tree, "old", "project.pad")).ReplaceLineEndings("\n"));
        Assert.Equal(Block, File.ReadAllText(Path.Combine(tree, "current", "project.pad")));
        Assert.Equal(LineFormat, File.ReadAllText(Path.Combine(both, "froglet.fletproj")));
        Assert.Equal(LineFormat, File.ReadAllText(Path.Combine(installed, "froglet.fletproj")));
        Assert.Equal(LineFormat, File.ReadAllText(Path.Combine(built, "froglet.fletproj")));
        Assert.False(File.Exists(Path.Combine(installed, "project.pad")));
    }

    [Fact]
    public async Task CheckReportsAnOldManifestAndWritesNothing()
    {
        string folder = Folder("check", ("froglet.fletproj", LineFormat));

        (int exit, string output) = await Frog(folder, "migrate", "--check", "--offline");

        Assert.NotEqual(0, exit);
        Assert.Contains("is in the line format, under the old file name", output, StringComparison.Ordinal);
        Assert.Equal(LineFormat, File.ReadAllText(Path.Combine(folder, "froglet.fletproj")));
        Assert.False(File.Exists(Path.Combine(folder, "project.pad")));

        // After frog migrate, --check passes.
        Assert.Equal(0, (await Frog(folder, "migrate", "--offline")).Exit);
        (int again, string current) = await Frog(folder, "migrate", "--check", "--offline");
        Assert.True(again == 0, current);
        Assert.Contains("is already a project block", current, StringComparison.Ordinal);
    }

    private string Folder(string relative, params (string Name, string Text)[] files)
    {
        string folder = Path.Combine(_root, relative);
        Directory.CreateDirectory(folder);
        foreach ((string name, string text) in files)
            File.WriteAllText(Path.Combine(folder, name), text);
        return folder;
    }

    private Task<(int Exit, string Output)> Frog(string directory, params string[] arguments) =>
        PackageWalkthroughTests.Frog(arguments, directory, new Dictionary<string, string>
        {
            ["FROG_HOME"] = Path.Combine(_root, "home"),
            ["FROG_REGISTRY"] = Path.Combine(_root, "registry"),
            ["NO_COLOR"] = "1",
        });
}
