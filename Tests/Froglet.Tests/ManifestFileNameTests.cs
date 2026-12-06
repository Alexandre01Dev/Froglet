using System.IO.Compression;
using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Packages;
using Froglet.ProjectSystem;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The manifest's file name (Docs/MANIFEST.md §2): <see cref="FletProjectManifest.DefaultFileName"/> first, the legacy
/// name while it is read, one manifest per package archive, and a <c>.pad</c> file never taken for a module.
/// </summary>
public sealed class ManifestFileNameTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("frog-pad-names-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private string Folder(string name, params (string File, string Text)[] files)
    {
        string folder = Path.Combine(_root, name);
        Directory.CreateDirectory(folder);
        foreach ((string file, string text) in files)
            File.WriteAllText(Path.Combine(folder, file), text);
        return folder;
    }

    private static byte[] Zip(params (string Path, string Text)[] entries)
    {
        using MemoryStream stream = new();
        using (ZipArchive zip = new(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string path, string text) in entries)
            {
                using StreamWriter writer = new(zip.CreateEntry(path).Open());
                writer.Write(text);
            }
        }
        return stream.ToArray();
    }

    [Fact]
    public void AnArchiveHoldsOneManifestUnderEitherName()
    {
        Assert.Equal(FletProjectManifest.DefaultFileName,
            FrogArchive.ManifestEntryName([FletProjectManifest.DefaultFileName, "main.flet"]));
        Assert.Equal(FletProjectManifest.LegacyFileName,
            FrogArchive.ManifestEntryName(["main.flet", FletProjectManifest.LegacyFileName]));

        FrogPackageException both = Assert.Throws<FrogPackageException>(() =>
            FrogArchive.ManifestEntryName([FletProjectManifest.LegacyFileName, FletProjectManifest.DefaultFileName]));
        Assert.Contains("both", both.Message);
        Assert.Throws<FrogPackageException>(() => FrogArchive.ManifestEntryName(["main.flet"]));
        // Only the root counts: a manifest in a sub-folder is a file like another.
        Assert.Throws<FrogPackageException>(() =>
            FrogArchive.ManifestEntryName([$"sub/{FletProjectManifest.DefaultFileName}"]));
    }

    [Fact]
    public void AnArchiveIsReadUnderTheNameItWasPackedWith()
    {
        const string manifest = "project lib {\n    version = \"1.0.0\"\n}\n";
        Assert.Equal(manifest, FrogArchive.ReadManifestText(Zip((FletProjectManifest.DefaultFileName, manifest))));
        Assert.Equal(manifest, FrogArchive.ReadManifestText(Zip((FletProjectManifest.LegacyFileName, manifest))));
        Assert.Throws<FrogPackageException>(() => FrogArchive.ReadManifestText(Zip(
            (FletProjectManifest.DefaultFileName, manifest), (FletProjectManifest.LegacyFileName, manifest))));
    }

    [Fact]
    public void PackingKeepsTheManifestsNameAndRefusesAFolderWithBoth()
    {
        const string manifest = "project lib {\n    version = \"1.0.0\"\n}\n";
        string legacy = Folder("legacy", (FletProjectManifest.LegacyFileName, manifest), ("lib.flet", "export fn one() = 1\n"));
        Assert.Equal(FletProjectManifest.LegacyFileName,
            FrogArchive.ManifestEntryName(ZipNames(FrogArchive.Pack(legacy))));

        string current = Folder("current", (FletProjectManifest.DefaultFileName, manifest), ("lib.flet", "export fn one() = 1\n"));
        Assert.Equal(FletProjectManifest.DefaultFileName,
            FrogArchive.ManifestEntryName(ZipNames(FrogArchive.Pack(current))));

        string both = Folder("both", (FletProjectManifest.DefaultFileName, manifest), (FletProjectManifest.LegacyFileName, manifest));
        Assert.Throws<FrogPackageException>(() => FrogArchive.Pack(both));
        Assert.Throws<FrogPackageException>(() => FrogArchive.Pack(Folder("none", ("lib.flet", "1\n"))));
    }

    private static IEnumerable<string> ZipNames(byte[] archive)
    {
        using ZipArchive zip = new(new MemoryStream(archive), ZipArchiveMode.Read);
        return zip.Entries.Select(entry => entry.FullName).ToArray();
    }

    [Fact]
    public void FrogProjectLoadsEitherNameAndWarnsAboutTheLegacyOne()
    {
        const string block = "project app {\n    version = \"1.0.0\"\n}\n";
        string legacy = Folder("app-legacy", (FletProjectManifest.LegacyFileName, block));
        FrogProject old = FrogProject.Load(legacy);
        Assert.Equal(Path.Combine(legacy, FletProjectManifest.LegacyFileName), old.ManifestPath);
        Assert.Equal("FLET1523", old.LegacyWarning?.Code);

        string current = Folder("app-current", (FletProjectManifest.DefaultFileName, block));
        FrogProject loaded = FrogProject.Load(Path.Combine(current, "deeper", "still"));
        Assert.Equal(Path.Combine(current, FletProjectManifest.DefaultFileName), loaded.ManifestPath);
        Assert.Null(loaded.LegacyWarning);
    }

    [Fact]
    public void ALegacyFileBesideAPadFileIsNotToldToBeRenamed()
    {
        const string block = "project app {\n    version = \"1.0.0\"\n}\n";
        string both = Folder("shadowed", (FletProjectManifest.DefaultFileName, block), (FletProjectManifest.LegacyFileName, block));
        string shadowed = Path.Combine(both, FletProjectManifest.LegacyFileName);
        Assert.True(FletManifestMigration.IsShadowed(shadowed));
        foreach (string text in new[] { block, "name app\n", "" })
        {
            Froglet.Diagnostics.Diagnostic? warning = FletManifestMigration.LegacyWarning(text, shadowed);
            Assert.Equal("FLET1523", warning?.Code);
            Assert.Contains("is not read", warning!.Message);
            Assert.DoesNotContain("Rename", warning.Message);
            Assert.DoesNotContain("frog migrate", warning.Message);
        }

        string alone = Path.Combine(Folder("alone", (FletProjectManifest.LegacyFileName, block)), FletProjectManifest.LegacyFileName);
        Assert.False(FletManifestMigration.IsShadowed(alone));
        Assert.Contains("Rename it", FletManifestMigration.LegacyWarning(block, alone)!.Message);

        // The new name is never shadowed, nor a bare name whose folder is not known.
        Assert.False(FletManifestMigration.IsShadowed(Path.Combine(both, FletProjectManifest.DefaultFileName)));
        Assert.False(FletManifestMigration.IsShadowed(FletProjectManifest.LegacyFileName));
    }

    [Fact]
    public void APadFileOfCommentsOnlyIsAnEmptyProject()
    {
        string[] texts = ["", "﻿", "\n\n", "// later\n", "/* later */\n", "# later\n", "﻿// later\n"];
        for (int index = 0; index < texts.Length; index++)
        {
            string folder = Folder($"empty-{index}", (FletProjectManifest.DefaultFileName, texts[index]));
            FrogProject project = FrogProject.Load(folder);
            Assert.Null(project.LegacyWarning);
            Assert.Empty(project.Manifest.Dependencies);

            FletProjectManifestResult result = FletProjectManifest.ParsePackageManifest(texts[index]);
            Assert.True(result.IsSuccess);
            Assert.Equal(FletManifestFormat.Block, result.Format);
            Assert.False(FletManifestMigration.Migrate(texts[index]).Changed);
        }
    }

    [Fact]
    public void TheEditorsRegisterTheNameTheConstantGives()
    {
        string? root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "Froglet.sln")))
            root = Path.GetDirectoryName(root);
        Assert.NotNull(root);

        using System.Text.Json.JsonDocument language = System.Text.Json.JsonDocument.Parse(
            File.ReadAllText(Path.Combine(root, "Editors", "Languages", "froglet-project", "language.json")));
        System.Text.Json.JsonElement match = language.RootElement.GetProperty("match");
        Assert.Equal(
            [FletProjectManifest.DefaultFileName, FletProjectManifest.LegacyFileName],
            match.GetProperty("filenames").EnumerateArray().Select(name => name.GetString()!).ToArray());
        Assert.Equal([FletProjectManifest.FileExtension],
            match.GetProperty("extensions").EnumerateArray().Select(name => name.GetString()!).ToArray());

        using System.Text.Json.JsonDocument model = System.Text.Json.JsonDocument.Parse(
            File.ReadAllText(Path.Combine(root, "Editors", "Language", "froglet-language.json")));
        System.Text.Json.JsonElement manifest = model.RootElement.GetProperty("modules").GetProperty("projectManifest");
        Assert.Equal(FletProjectManifest.DefaultFileName, manifest.GetProperty("fileName").GetString());
        Assert.Equal(FletProjectManifest.LegacyFileName, manifest.GetProperty("legacyFileName").GetString());
    }

    [Fact]
    public void APadFileIsNeverAModule()
    {
        // other.pad holds a valid module's text on purpose: were a .pad file read as a module, 'import other.one'
        // would resolve.
        string folder = Folder("modules",
            (FletProjectManifest.DefaultFileName, "project app {\n    include std\n}\n"),
            ("other.pad", "export fun one(): Int {\n    return 1;\n}\n"),
            ("main.flet", "import other.one;\nprint(one());\n"));
        string entry = Path.Combine(folder, "main.flet");
        FletProjectManifestResult manifest = FletProjectManifest.Discover(entry);
        Assert.True(manifest.IsSuccess);

        FletHost host = new FletHostBuilder().AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true).Build();
        FletCompilationResult compilation = FletCompilation.Create(File.ReadAllText(entry), entry).Compile(host);
        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Message.Contains("other", StringComparison.Ordinal));

        // The same import resolves once the file is a module: the test above is not passing for another reason.
        File.Move(Path.Combine(folder, "other.pad"), Path.Combine(folder, "other.flet"));
        FletCompilationResult resolved = FletCompilation.Create(File.ReadAllText(entry), entry).Compile(host);
        Assert.Empty(resolved.Diagnostics);
    }
}
