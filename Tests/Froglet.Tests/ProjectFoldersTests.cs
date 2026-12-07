using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.ProjectSystem;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The project's folders (FROGLET_SPEC.md §15.1.3): <c>sources</c>, <c>site</c> and <c>public</c> in both manifest
/// formats, refused outside the project (FLET1526); dotted paths resolving from <c>sources</c> for a test beside it;
/// and the page's theme colours from <c>app theme-color</c> and <c>app theme-color-dark</c>.
/// </summary>
public sealed class ProjectFoldersTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("frog-project-folders-").FullName;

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

    private string Write(string path, string text)
    {
        string full = Path.Combine(_root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
        return full;
    }

    private const string Block = """
        project scalpel {
            include std
            sources = "src"
            site    = "dist/web"
            public  = "public"
            app {
                theme-color      = "#ffffff"
                theme-color-dark = "#1c1f26"
            }
        }
        """;

    private const string Lines = """
        name scalpel
        include std
        sources src
        site dist/web
        public public
        app theme-color "#ffffff"
        app theme-color-dark "#1c1f26"
        """;

    [Theory]
    [InlineData(Block)]
    [InlineData(Lines)]
    public void BothFormatsReadTheFoldersAndTheThemeColors(string text)
    {
        FletProjectManifestResult result = FletProjectManifest.Parse(text, Path.Combine(_root, FletProjectManifest.DefaultFileName));
        Assert.True(result.IsSuccess, string.Join("\n", result.Diagnostics));
        FletProjectManifest manifest = result.Manifest!;
        Assert.Equal("src", manifest.SourcesFolder);
        Assert.Equal("dist/web", manifest.SiteFolder);
        Assert.Equal("public", manifest.PublicFolder);
        Assert.Equal(Path.Combine(_root, "dist", "web"), manifest.FullPathOf(manifest.SiteFolder));
        Assert.Null(manifest.FullPathOf(null));
        Assert.Equal(new FletPageTheme("#ffffff", "#1c1f26"), FletPageTheme.Of(manifest));
    }

    [Fact]
    public void TheMigrationKeepsTheFolders()
    {
        FletManifestMigrationResult migrated = FletManifestMigration.Migrate(Lines);
        Assert.True(migrated.IsSuccess, migrated.Error);
        Assert.Contains("sources = \"src\"", migrated.Text);
        Assert.Contains("site = \"dist/web\"", migrated.Text!.Replace("    ", " ").Replace("  ", " "));
        FletProjectManifest before = FletProjectManifest.Parse(Lines).Manifest!;
        FletProjectManifest after = FletProjectManifest.Parse(migrated.Text!).Manifest!;
        Assert.Equal(FletManifestMigration.Fingerprint(before), FletManifestMigration.Fingerprint(after));
        Assert.Contains("folders: src dist/web public", FletManifestMigration.Fingerprint(after));
    }

    [Theory]
    [InlineData("sources = \"../src\"", "must be a relative folder inside the project")]
    [InlineData("site = \"/var/www\"", "must be a relative folder inside the project")]
    [InlineData("public = \"a/./b\"", "must be a relative folder inside the project")]
    [InlineData("site = \"C:/site\"", "must be a relative folder inside the project")]
    [InlineData("site = \"\"", "must be a relative folder inside the project")]
    [InlineData("sources = \"src\"\n    sources = \"lib\"", "already set")]
    public void AFolderOutsideTheProjectOrNamedTwiceIsRefused(string setting, string message)
    {
        FletProjectManifestResult result = FletProjectManifest.Parse($"project app {{\n    {setting}\n}}\n");
        Assert.False(result.IsSuccess);
        Diagnostic diagnostic = Assert.Single(result.Diagnostics, found => found.Code == "FLET1526");
        Assert.Contains(message, diagnostic.Message);
    }

    [Fact]
    public void AFolderGivenAsAListIsAKeyInTheWrongShape()
    {
        FletProjectManifestResult result = FletProjectManifest.Parse("project app {\n    sources = [\"a\", \"b\"]\n}\n");
        Assert.False(result.IsSuccess);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "FLET1524");

        // The line format has no shapes: two words are one too many.
        FletProjectManifestResult line = FletProjectManifest.Parse("sources a b\n");
        Diagnostic diagnostic = Assert.Single(line.Diagnostics, found => found.Code == "FLET1526");
        Assert.Contains("Expected 'sources <folder>'", diagnostic.Message);
    }

    [Fact]
    public void AFolderEndingInASlashOrWithBackslashesIsTheSameFolder()
    {
        FletProjectManifest manifest = FletProjectManifest.Parse("project app {\n    sources = \"code\\\\lib/\"\n}\n").Manifest!;
        Assert.Equal("code/lib", manifest.SourcesFolder);
    }

    [Theory]
    [InlineData("white")]
    [InlineData("#12345")]
    [InlineData("#gggggg")]
    public void AThemeColorThatIsNotAHexColourIsRefused(string color)
    {
        FletProjectManifestResult result = FletProjectManifest.Parse($"project app {{\n    app {{ theme-color = \"{color}\" }}\n}}\n");
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "FLET4211");
    }

    [Fact]
    public void ATestBesideTheSourcesImportsThemByTheirDottedPath()
    {
        Write(FletProjectManifest.DefaultFileName, "project app {\n    include std\n    sources = \"src\"\n}\n");
        Write("src/model/tiles.flet", "export fun count(): Int {\n    return 3;\n}\n");
        Write("src/app/main.flet", "include model.tiles as tiles;\nprint(tiles.count());\n");
        string test = Write("tests/tiles_test.flet", "include model.tiles as tiles;\nprint(tiles.count() + 1);\n");

        FletHost host = new FletHostBuilder().AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true).Build();
        foreach (string entry in (string[])[test, Path.Combine(_root, "src", "app", "main.flet")])
        {
            FletCompilationResult compiled = FletCompilation.Create(File.ReadAllText(entry), entry).Compile(host);
            Assert.True(compiled.IsSuccess, entry + ": " + string.Join("\n", compiled.Diagnostics));
        }

        // Without the sources folder, a dotted path resolves from the entry's own folder, as before.
        Write(FletProjectManifest.DefaultFileName, "project app {\n    include std\n}\n");
        FletCompilationResult unresolved = FletCompilation.Create(File.ReadAllText(test), test).Compile(host);
        Assert.False(unresolved.IsSuccess);
    }

    [Fact]
    public void ThePageCarriesOneThemeColorPerScheme()
    {
        Dictionary<string, string> none = [];
        string both = FletPage.Generate("Scalpel", "scalpel.fletx", [], none, theme: new FletPageTheme("#ffffff", "#1c1f26"));
        Assert.Contains(
            "<meta name=\"theme-color\" content=\"#ffffff\" media=\"(prefers-color-scheme: light)\">\n" +
            "<meta name=\"theme-color\" content=\"#1c1f26\" media=\"(prefers-color-scheme: dark)\">\n", both);
        string light = FletPage.Generate("Scalpel", "scalpel.fletx", [], none, theme: new FletPageTheme("#fff", null));
        Assert.Contains("<meta name=\"theme-color\" content=\"#fff\">\n", light);
        Assert.DoesNotContain("media=", light);
        string dark = FletPage.Generate("Scalpel", "scalpel.fletx", [], none, theme: new FletPageTheme(null, "#000"));
        Assert.Contains("<meta name=\"theme-color\" content=\"#000\" media=\"(prefers-color-scheme: dark)\">", dark);
        Assert.DoesNotContain("theme-color", FletPage.Generate("Scalpel", "scalpel.fletx", [], none));
        Assert.Null(FletPageTheme.Of(null));
    }

    [Fact]
    public void ThePageCarriesTheWindowsCornersAndBorder()
    {
        Dictionary<string, string> none = [];
        string page = FletPage.Generate("Scalpel", "scalpel.fletx", [], none,
            window: new FletPageWindow("12px", "#1d6b43", null, "#c3ccc0", "#3f4b41"));
        Assert.Contains("<style>:root{--lf-window-radius:12px;--lf-window-border:#1d6b43;" +
            "--lf-window-border-inactive:#c3ccc0;--lf-window-border-inactive-dark:#3f4b41}</style>\n", page);
        Assert.DoesNotContain("border-dark", page);
        // Square corners are a setting too, and a page with no window setting says nothing about it.
        Assert.Contains("<style>:root{--lf-window-radius:0}</style>", FletPage.Generate("S", "s.fletx", [], none,
            window: new FletPageWindow("0", null, null, null, null)));
        Assert.DoesNotContain("--lf-window", FletPage.Generate("S", "s.fletx", [], none));
        Assert.Null(FletPageWindow.Of(null));

        FletProjectManifestResult result = FletProjectManifest.Parse("""
            project scalpel {
                include std
                app {
                    window-radius = "8px"
                    window-border = "#336699"
                    window-border-dark = "#99ccff"
                }
            }
            """, Path.Combine(_root, FletProjectManifest.DefaultFileName));
        Assert.True(result.IsSuccess, string.Join("\n", result.Diagnostics));
        Assert.Equal(new FletPageWindow("8px", "#336699", "#99ccff", null, null), FletPageWindow.Of(result.Manifest));
    }

    [Theory]
    [InlineData("window-radius = \"0\"", true)]
    [InlineData("window-radius = \"10px\"", true)]
    [InlineData("window-radius = \"12.5px\"", true)]
    [InlineData("window-radius = \"10\"", false)]
    [InlineData("window-radius = \"round\"", false)]
    [InlineData("window-border = \"#1d6b43\"", true)]
    [InlineData("window-border = \"green\"", false)]
    public void TheWindowSettingsAreChecked(string setting, bool valid)
    {
        FletProjectManifestResult result = FletProjectManifest.Parse(
            "project scalpel {\n    include std\n    app {\n        " + setting + "\n    }\n}\n",
            Path.Combine(_root, FletProjectManifest.DefaultFileName));
        Assert.Equal(valid, result.IsSuccess);
    }
}
