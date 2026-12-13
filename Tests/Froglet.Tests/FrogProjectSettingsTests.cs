using Froglet.Packages.Projects;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The settings model behind <c>frog new</c>'s wizard, <c>frog config</c> and the project window: a change touches
/// only the entries it owns, so comments, blank lines, alignment, order and line endings written by hand stay.
/// </summary>
public sealed class FrogProjectSettingsTests
{
    private static readonly string Commented = """
        // The manifest of 'pond', kept by hand.
        project pond {
            version     = "0.1.0"   // bumped at each release
            description = "A pond"

            // Nothing that talks to the network.
            forbid net, process   // decided on 05/12

            dependencies {
                // JSON for the save files.
                json = "^1.2.0"
            }
        }

        """.ReplaceLineEndings("\n");

    private static string Apply(string text, params FrogProjectChange[] changes) => FrogProjectSettings.Apply(text, changes);

    [Fact]
    public void SettingAValueChangesOnlyThatValue()
    {
        string after = Apply(Commented, FrogProjectChange.SetText("version", "0.2.0"));
        Assert.Equal(Commented.Replace("\"0.1.0\"", "\"0.2.0\"", StringComparison.Ordinal), after);
    }

    [Fact]
    public void ANewPropertyGoesAfterItsPredecessorAtItsNeighboursIndentation()
    {
        string after = Apply(Commented, FrogProjectChange.SetText("license", "MIT"));
        Assert.Contains("    description = \"A pond\"\n    license = \"MIT\"\n\n    // Nothing", after);
        Assert.Equal(Commented, Apply(after, FrogProjectChange.Unset("license")));
    }

    [Fact]
    public void AStatementIsRewrittenInPlaceAndKeepsItsComment()
    {
        string after = Apply(Commented, FrogProjectChange.SetItems("forbid", ["net", "fs", "ffi"]));
        Assert.Contains("    forbid net, fs, ffi   // decided on 05/12\n", after);
        Assert.Contains("// Nothing that talks to the network.", after);
        Assert.Equal(["net", "fs", "ffi"], FrogProjectSettings.Get(after, "forbid").Items);
    }

    [Fact]
    public void ForbiddenModulesAreTheirOwnStatementBesideTheCapabilities()
    {
        string after = Apply(Commented, FrogProjectChange.Add("forbid.module", "std.process"));
        Assert.Contains("    forbid net, process   // decided on 05/12\n    forbid module std.process\n", after);
        Assert.Equal(["net", "process"], FrogProjectSettings.Get(after, "forbid").Items);
        Assert.Equal(["std.process"], FrogProjectSettings.Get(after, "forbid.module").Items);
        Assert.Equal(Commented, Apply(after, FrogProjectChange.Unset("forbid.module")));
    }

    [Fact]
    public void ADependencyIsAddedBesideTheOthersAndTheCommentInsideTheBlockStays()
    {
        string after = Apply(Commented, FrogProjectChange.Add("dependencies", "text=^0.3.0"));
        Assert.Contains("        // JSON for the save files.\n        json = \"^1.2.0\"\n        text = \"^0.3.0\"\n    }", after);

        string removed = Apply(after, FrogProjectChange.Remove("dependencies", "json"), FrogProjectChange.Remove("dependencies", "text"));
        // The block holds a comment: it stays, empty, rather than losing the comment.
        Assert.Contains("    dependencies {\n        // JSON for the save files.\n    }", removed);
    }

    [Fact]
    public void ABlockWithoutCommentGoesWithItsLastEntry()
    {
        const string text = "project a {\n    version = \"1.0.0\"\n    dependencies { json = \"^1.2.0\" }\n}\n";
        Assert.Equal("project a {\n    version = \"1.0.0\"\n}\n", Apply(text, FrogProjectChange.Remove("dependencies", "json")));
    }

    [Fact]
    public void AnInlineBlockStaysInline()
    {
        const string text = "project a {\n    dependencies { json = \"^1.2.0\" }\n}\n";
        string after = Apply(text, FrogProjectChange.Add("dependencies", "text@^0.3.0"));
        Assert.Equal("project a {\n    dependencies { json = \"^1.2.0\", text = \"^0.3.0\" }\n}\n", after);
        Assert.Equal(text, Apply(after, FrogProjectChange.Remove("dependencies", "text")));
    }

    [Fact]
    public void AMissingBlockIsCreatedForAnApplicationSetting()
    {
        string after = Apply("project a {\n    version = \"1.0.0\"\n}\n", FrogProjectChange.SetText("app.id", "dev.frog.pond"));
        Assert.Equal("project a {\n    version = \"1.0.0\"\n    app {\n        id = \"dev.frog.pond\"\n    }\n}\n", after);
        Assert.Equal("dev.frog.pond", FrogProjectSettings.Get(after, "app.id").Text);
        Assert.Equal("project a {\n    version = \"1.0.0\"\n}\n", Apply(after, FrogProjectChange.Unset("app.id")));
    }

    [Fact]
    public void AnEmptyProjectIsOpened()
    {
        Assert.Equal("project a {\n    version = \"1.0.0\"\n}\n", Apply("project a {}\n", FrogProjectChange.SetText("version", "1.0.0")));
        Assert.Equal("project b {\n}\n", Apply("project {\n}\n", FrogProjectChange.SetText("name", "b")));
    }

    [Fact]
    public void WindowsLineEndingsAreKept()
    {
        string crlf = Commented.Replace("\n", "\r\n", StringComparison.Ordinal);
        string after = Apply(crlf, FrogProjectChange.SetText("license", "MIT"), FrogProjectChange.Add("dependencies", "text=^0.3.0"));
        Assert.DoesNotContain("\r\r", after);
        Assert.Equal(after.Split("\r\n").Length, after.Split('\n').Length);
        Assert.Contains("    license = \"MIT\"\r\n", after);
    }

    [Fact]
    public void ChoicesAreWrittenAsNamesAndTextsAsStrings()
    {
        string after = Apply("project a {\n}\n",
            FrogProjectChange.SetItems("targets", ["vm", "native"]),
            FrogProjectChange.SetItems("platforms", ["desktop", "web"]),
            FrogProjectChange.SetText("edition", "strict"),
            FrogProjectChange.SetItems("authors", ["Ada \"the first\" Lovelace"]),
            FrogProjectChange.SetText("description", "Costs $5"));
        Assert.Contains("    edition = strict\n", after);
        Assert.Contains("    targets vm, native\n    platforms desktop, web\n", after);
        Assert.Contains("    authors = [\"Ada \\\"the first\\\" Lovelace\"]\n", after);
        Assert.Contains("    description = \"Costs \\$5\"\n", after);
        Assert.Equal("Costs $5", FrogProjectSettings.Get(after, "description").Text);
        Assert.Equal(["Ada \"the first\" Lovelace"], FrogProjectSettings.Get(after, "authors").Items);
    }

    [Fact]
    public void GrantsAreOneStatementForEachCapability()
    {
        // Fine grants are capability statements (FROGLET_SPEC.md §15.4.8); an application's device capability is not one.
        const string granted = "project a {\n    capability net \"api.example.org:443\"\n    capability fs \"data\"\n" +
                               "    capability env HOME, \"FROG_*\"\n    capability fs-read\n}\n";
        Assert.Equal(["net \"api.example.org:443\"", "fs \"data\"", "env HOME, \"FROG_*\"", "fs-read"],
            FrogProjectSettings.Get(granted.Replace("    capability fs-read\n", "    capability fs-read\n    capability camera \"To scan.\"\n"), "grant").Items);

        // What frog config writes for a grant typed by hand: servers and folders quoted, a variable bare when a name.
        Assert.Equal("fs \"data\"", FrogProjectSettings.GrantStatement("fs data"));
        Assert.Equal("env HOME, \"FROG_*\"", FrogProjectSettings.GrantStatement("env HOME, FROG_*"));
        Assert.Equal("fs-read \"a, b/\", \"c\"", FrogProjectSettings.GrantStatement("fs-read \"a, b/\", c"));
        Assert.Equal("net", FrogProjectSettings.GrantStatement("net"));
        Assert.Null(FrogProjectSettings.GrantStatement("process anything"));
        Assert.Null(FrogProjectSettings.GrantStatement("camera"));
        // Two grants run together, or a string followed by more: not one value, refused rather than quoted again.
        Assert.Null(FrogProjectSettings.GrantStatement("net \"api.example.org:443\" env HOME"));
        Assert.Null(FrogProjectSettings.GrantStatement("fs a\"b"));
        Assert.Contains("given twice", FrogProjectSettings.Check(FrogProjectSchema.Find("grant")!,
            FrogProjectValue.OfItems(["env HOME", "env PATH"])));

        // The compiler reads them (feat/caps-grants): frog config writes them and the manifest reads back as written.
        Assert.True(FrogProjectSchema.Find("grant")!.IsAvailable);
        string written = Apply("project a {\n}\n",
            FrogProjectChange.Add("grant", "net \"api.example.org:443\""), FrogProjectChange.Add("grant", "fs data"),
            FrogProjectChange.Add("grant", "env HOME, FROG_*"), FrogProjectChange.Add("grant", "fs-read"));
        Assert.Equal(granted, written);
        Assert.True(Froglet.ProjectSystem.FletProjectManifest.Parse(written).IsSuccess);
        Assert.Equal("project a {\n}\n", Apply(written, FrogProjectChange.Unset("grant")));
    }

    [Fact]
    public void PackageNamesAreOwnerDotName()
    {
        // The project's own name: owner.name, or a single part from before owners; never three levels.
        string named = Apply("project a {\n}\n", FrogProjectChange.SetText("name", "ada.weather"));
        Assert.Equal("project ada.weather {\n}\n", named);
        Assert.Equal("ada.weather", Froglet.ProjectSystem.FletProjectManifest.Parse(named).Manifest!.Package.Name);
        FrogProjectSetting name = FrogProjectSchema.Find("name")!;
        Assert.Null(FrogProjectSettings.Check(name, FrogProjectValue.OfText("weather")));
        Assert.Contains("never more", FrogProjectSettings.Check(name, FrogProjectValue.OfText("ada.weather.extra")));
        Assert.Contains("reserved for the language", FrogProjectSettings.Check(name, FrogProjectValue.OfText("std.weather")));
        Assert.Contains("not a valid owner", FrogProjectSettings.Check(name, FrogProjectValue.OfText("Ada.weather")));

        // A dependency's key is dotted and read as one name.
        string depending = Apply(named, FrogProjectChange.Add("dependencies", "frogengine.gpu@^0.3.0"));
        Assert.Equal("project ada.weather {\n    dependencies {\n        frogengine.gpu = \"^0.3.0\"\n    }\n}\n", depending);
        Assert.Equal([new KeyValuePair<string, string>("frogengine.gpu", "^0.3.0")],
            FrogProjectSettings.Get(depending, "dependencies").Entries);
        Assert.Equal(["frogengine.gpu"], Froglet.ProjectSystem.FletProjectManifest.Parse(depending).Manifest!.Package.Dependencies
            .Select(dependency => dependency.Name));
        Assert.Equal(named, Apply(depending, FrogProjectChange.Remove("dependencies", "frogengine.gpu")));
        Assert.Contains("never more", FrogProjectSettings.Check(FrogProjectSchema.Find("dependencies")!,
            FrogProjectValue.OfEntries([new KeyValuePair<string, string>("a.b.c", "^1.0.0")])));

        // A new project's spec: the name as given, its files under the short name.
        FrogProjectSpec spec = new() { Name = "ada.weather", Kind = "lib", Dependencies = ["frogengine.gpu@^0.3.0"] };
        Assert.Null(FrogProjectCreator.Check(spec));
        Assert.Equal("weather", spec.ShortName);
        Assert.Contains(FrogProjectCreator.Files(spec), file => file.Path == "weather.flet");
        Assert.NotNull(FrogProjectCreator.Check(spec with { Dependencies = ["Frog.Gpu"] }));
    }

    [Fact]
    public void TheModPolicyIsOneBlockOfFlatKeys()
    {
        // The game's policy as froglet-caps-mods reads it: names and numbers bare, sizes and versions quoted.
        const string policy = """
            project a {
                mods {
                    game = ecole_ace
                    api = "1.4.0"
                    allow = [game.world, game.ui]
                    signatures = required
                    server = native
                    files = 4096
                    time = "30s"
                }
            }

            """;
        IReadOnlyDictionary<string, FrogProjectValue> read = FrogProjectSettings.Read(policy.ReplaceLineEndings("\n"));
        Assert.Equal("ecole_ace", read["mods.game"].Text);
        Assert.Equal(["game.world", "game.ui"], read["mods.allow"].Items);
        Assert.Equal("4096", read["mods.files"].Text);

        FrogProjectSetting files = FrogProjectSchema.Find("mods.files")!;
        Assert.Null(FrogProjectSettings.Check(files, FrogProjectValue.OfText("4096")));
        Assert.NotNull(FrogProjectSettings.Check(files, FrogProjectValue.OfText("0")));
        Assert.NotNull(FrogProjectSettings.Check(FrogProjectSchema.Find("mods.memory")!, FrogProjectValue.OfText("1GB")));
        Assert.NotNull(FrogProjectSettings.Check(FrogProjectSchema.Find("mods.signatures")!, FrogProjectValue.OfText("true")));
        Assert.NotNull(FrogProjectSettings.Check(FrogProjectSchema.Find("mods.fallback")!, FrogProjectValue.OfText("wasm")));
        Assert.Null(FrogProjectSchema.Find("mods.runners"));

        FrogProjectChange[] changes =
        [
            FrogProjectChange.SetText("mods.game", "ecole_ace"), FrogProjectChange.SetText("mods.files", "4096"),
            FrogProjectChange.SetItems("mods.allow", ["game.world"])
        ];
        if (FrogProjectSchema.Find("mods.game")!.IsAvailable)
        {
            string written = Apply("project a {\n}\n", changes);
            Assert.Contains("    mods {\n        game = ecole_ace\n", written);
            Assert.Contains("files = 4096\n", written);
            Assert.Contains("allow = [game.world]\n", written);
            return;
        }
        // 'mods' is read by the game's host (FrogModPolicyDirective), not by frog's own compiler, which refuses it
        // (FLET1501): written by frog config, the project would no longer pass frog check. Nothing is written.
        Assert.False(Froglet.ProjectSystem.FletProjectManifest.Parse("project a {\n    mods { game = ecole_ace }\n}\n").IsSuccess);
        FrogProjectException refused = Assert.Throws<FrogProjectException>(() => Apply("project a {\n}\n", changes));
        Assert.Contains("does not read 'mods'", refused.Message);
    }

    [Fact]
    public void TheCompilerReadsTheTargetsItWasGiven()
    {
        string written = Apply("project a {\n}\n", FrogProjectChange.SetItems("targets", ["native", "web"]));
        Assert.Contains("    targets native, web\n", written);
        Froglet.ProjectSystem.FletProjectManifestResult read = Froglet.ProjectSystem.FletProjectManifest.Parse(written);
        Assert.True(read.IsSuccess);
        Assert.Equal(["native", "web"], read.Manifest!.Targets);
        Assert.Equal(["vm"], Froglet.ProjectSystem.FletProjectManifest.Parse("project a {\n}\n").Manifest!.Targets);

        foreach (string wrong in new[] { "targets java", "targets vm, vm", "targets vm\n    targets il" })
        {
            Froglet.ProjectSystem.FletProjectManifestResult refused = Froglet.ProjectSystem.FletProjectManifest.Parse($"project a {{\n    {wrong}\n}}\n");
            Assert.False(refused.IsSuccess, wrong);
            Assert.Contains(refused.Diagnostics, diagnostic => diagnostic.Code == "FLET1501");
        }
    }

    [Theory]
    [InlineData("version", "1.2")]
    [InlineData("targets", "java")]
    [InlineData("edition", "loose")]
    [InlineData("repository", "ftp://example.org")]
    [InlineData("license", "MIT; rm -rf")]
    [InlineData("name", "Pond")]
    public void AValueOutsideTheSettingIsRefusedAndNothingIsWritten(string id, string value)
    {
        FrogProjectSetting setting = FrogProjectSchema.Find(id)!;
        FrogProjectValue candidate = setting.Kind is FrogProjectValueKind.List or FrogProjectValueKind.Choices
            ? FrogProjectValue.OfItems([value])
            : FrogProjectValue.OfText(value);
        Assert.Throws<FrogProjectException>(() => Apply(Commented, FrogProjectChange.Set(id, candidate)));
    }

    [Fact]
    public void ALicenseOutsideTheListIsTakenWhenItIsAnSpdxId()
    {
        string after = Apply(Commented, FrogProjectChange.SetText("license", "Zlib"));
        Assert.Contains("license = \"Zlib\"", after);
    }

    [Fact]
    public void TheOldLineFormatIsRefusedWithTheWayOut()
    {
        FrogProjectException error = Assert.Throws<FrogProjectException>(() =>
            Apply("name pond\nversion 0.1.0\n", FrogProjectChange.SetText("version", "0.2.0")));
        Assert.Contains("frog migrate", error.Hint);
    }

    [Fact]
    public void AnUnknownSettingNamesTheList()
    {
        FrogProjectException error = Assert.Throws<FrogProjectException>(() => Apply(Commented, FrogProjectChange.SetText("versions", "1.0.0")));
        Assert.Contains("version", error.Hint);
    }

    [Fact]
    public void ReadingGivesEverySettingAndWritingWhatWasReadChangesNothing()
    {
        IReadOnlyDictionary<string, FrogProjectValue> values = FrogProjectSettings.Read(Commented);
        Assert.Equal("pond", values["name"].Text);
        Assert.Equal("A pond", values["description"].Text);
        Assert.Equal(["net", "process"], values["forbid"].Items);
        Assert.Equal([new KeyValuePair<string, string>("json", "^1.2.0")], values["dependencies"].Entries);
        Assert.True(values["license"].IsEmpty);
        Assert.Equal(FrogProjectSchema.All.Count, values.Count);

        string same = FrogProjectSettings.Apply(Commented,
            values.Where(pair => FrogProjectSchema.Find(pair.Key)!.Storage != FrogProjectStorage.Files)
                .Select(pair => pair.Value.IsEmpty ? FrogProjectChange.Unset(pair.Key) : FrogProjectChange.Set(pair.Key, pair.Value))
                .Where(change => change.Id != "name" || change.Operation != FrogProjectOperation.Unset));
        Assert.Equal(Commented, same);
    }
}
