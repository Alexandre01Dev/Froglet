using System.Text;
using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Packages;
using Froglet.ProjectSystem;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;
using static Froglet.Tests.FrogPackageResolverTests;

namespace Froglet.Tests;

/// <summary>
/// Package names as owner.name (Docs/PACKAGES.md, "Package names"): parsing and refusals, old names moved to an owner
/// (the resolver, frog.lock's aliases, imports by either name), and frog migrate on a sample project.
/// </summary>
public sealed class FrogOwnerNameTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "frog-owner-" + Guid.NewGuid().ToString("N"));

    public FrogOwnerNameTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    // ───────────────────────────── names ─────────────────────────────

    [Theory]
    [InlineData("frogengine.paged_map", FletPackageNaming.Kind.Qualified)]
    [InlineData("alice.json", FletPackageNaming.Kind.Qualified)]
    [InlineData("a1_b.c2_d", FletPackageNaming.Kind.Qualified)]
    [InlineData("paged_map", FletPackageNaming.Kind.Legacy)]
    [InlineData("json", FletPackageNaming.Kind.Legacy)]
    [InlineData("a.b.c", FletPackageNaming.Kind.Invalid)]
    [InlineData("std.json", FletPackageNaming.Kind.Invalid)]
    [InlineData("froglet.json", FletPackageNaming.Kind.Invalid)]
    [InlineData("std", FletPackageNaming.Kind.Invalid)]
    [InlineData("froglet", FletPackageNaming.Kind.Invalid)]
    [InlineData("Alice.json", FletPackageNaming.Kind.Invalid)]
    [InlineData("alice.Json", FletPackageNaming.Kind.Invalid)]
    [InlineData("alice.", FletPackageNaming.Kind.Invalid)]
    [InlineData(".json", FletPackageNaming.Kind.Invalid)]
    [InlineData("alice..json", FletPackageNaming.Kind.Invalid)]
    [InlineData("1alice.json", FletPackageNaming.Kind.Invalid)]
    [InlineData("_alice.json", FletPackageNaming.Kind.Invalid)]
    [InlineData("alice.if", FletPackageNaming.Kind.Invalid)]
    [InlineData("if.json", FletPackageNaming.Kind.Invalid)]
    [InlineData("alice-x.json", FletPackageNaming.Kind.Invalid)]
    [InlineData("alice.json-x", FletPackageNaming.Kind.Invalid)]
    [InlineData("", FletPackageNaming.Kind.Invalid)]
    public void NamesAreOwnerDotNameOrLegacy(string name, FletPackageNaming.Kind kind)
    {
        Assert.Equal(kind, FletPackageNaming.Classify(name));
        Assert.Equal(kind != FletPackageNaming.Kind.Invalid, FletPackageMetadata.IsValidName(name));
        Assert.Equal(kind == FletPackageNaming.Kind.Invalid, FletPackageNaming.Refusal(name) is not null);
    }

    [Fact]
    public void OwnerAndNameSegmentsHaveTheirOwnLimits()
    {
        string owner32 = "o" + new string('x', 31);
        string name64 = "n" + new string('x', 63);
        Assert.True(FletPackageNaming.IsQualified(owner32 + "." + name64));
        Assert.False(FletPackageNaming.IsValid(owner32 + "x." + name64));
        Assert.False(FletPackageNaming.IsValid(owner32 + "." + name64 + "x"));
        Assert.True(FletPackageNaming.IsLegacy(name64));
        Assert.False(FletPackageNaming.IsValid(name64 + "x"));
    }

    [Fact]
    public void OwnerAndShortNameAreTheTwoSegments()
    {
        Assert.Equal("frogengine", FletPackageNaming.OwnerOf("frogengine.paged_map"));
        Assert.Null(FletPackageNaming.OwnerOf("paged_map"));
        Assert.Null(FletPackageNaming.OwnerOf("std.json"));
        Assert.Equal("paged_map", FletPackageNaming.ShortName("frogengine.paged_map"));
        Assert.Equal("paged_map", FletPackageNaming.ShortName("paged_map"));
        Assert.True(FletPackageNaming.IsValidOwner("frogengine"));
        Assert.False(FletPackageNaming.IsValidOwner("std"));
        Assert.False(FletPackageNaming.IsValidOwner("froglet"));
    }

    [Fact]
    public void RefusalsSayWhatIsWrong()
    {
        Assert.Contains("never more", FletPackageNaming.Refusal("a.b.c"));
        Assert.Contains("reserved for the language", FletPackageNaming.Refusal("std.json"));
        Assert.Contains("reserved for the language", FletPackageNaming.Refusal("froglet"));
        Assert.Contains("not a valid owner", FletPackageNaming.Refusal("Alice.json"));
        Assert.Contains("not a valid package name", FletPackageNaming.Refusal("alice.if"));
        Assert.Null(FletPackageNaming.Refusal("paged_map"));
        Assert.Contains("has no owner", FletPackageNaming.Refusal("paged_map", requireOwner: true));
        Assert.Null(FletPackageNaming.Refusal("frogengine.paged_map", requireOwner: true));
    }

    // ───────────────────────────── resolver and lock ─────────────────────────────

    private static MemoryRegistry MovedRegistry() => new MemoryRegistry()
        .Add("paged_map", "0.1.0")
        .Add("frogengine.paged_map", "0.1.0").Add("frogengine.paged_map", "0.2.0")
        .Move("paged_map", "frogengine.paged_map")
        .Add("frogengine.paged_list", "0.1.0", ("paged_map", "^0.2"));

    [Fact]
    public async Task AnOldRootNameResolvesToTheNewPackage()
    {
        FrogResolution resolution = await FrogResolver.ResolveAsync(Roots(("paged_map", "^0.2")), MovedRegistry());

        FrogResolvedPackage package = Assert.Single(resolution.Packages);
        Assert.Equal("frogengine.paged_map", package.Name);
        Assert.Equal("0.2.0", package.Version);
        Assert.Equal(new Dictionary<string, string> { ["paged_map"] = "frogengine.paged_map" }, resolution.Aliases);
    }

    [Fact]
    public async Task AnOldNameInsideAPackageIsCanonicalised()
    {
        FrogResolution resolution = await FrogResolver.ResolveAsync(Roots(("frogengine.paged_list", "^0.1")), MovedRegistry());

        Assert.Equal(["frogengine.paged_list", "frogengine.paged_map"], resolution.Packages.Select(package => package.Name));
        Assert.Equal("0.2.0", resolution.Packages[0].Dependencies["frogengine.paged_map"]);
        Assert.False(resolution.Packages[0].Dependencies.ContainsKey("paged_map"));
        Assert.Equal("frogengine.paged_map", resolution.Aliases["paged_map"]);
    }

    [Fact]
    public async Task TheOldAndTheNewNameTogetherAreOneDependencyDeclaredTwice()
    {
        FrogResolutionException error = await Assert.ThrowsAsync<FrogResolutionException>(() =>
            FrogResolver.ResolveAsync(Roots(("paged_map", "^0.2"), ("frogengine.paged_map", "^0.2")), MovedRegistry()));
        Assert.Contains("an old name of it", error.Message);
        Assert.Contains("frog migrate", error.Hint);
    }

    [Fact]
    public async Task ANameMovesOnceNeverInAChain()
    {
        MemoryRegistry registry = new MemoryRegistry()
            .Add("old", "1.0.0").Add("alice.mid", "1.0.0").Add("bob.last", "1.0.0")
            .Move("old", "alice.mid").Move("alice.mid", "bob.last");

        FrogPackageException error = await Assert.ThrowsAsync<FrogPackageException>(() =>
            FrogResolver.ResolveAsync(Roots(("old", "^1")), registry));
        Assert.Contains("moved again", error.Message);
    }

    [Fact]
    public async Task OnlyTheAliasesTheGraphUsesAreKept()
    {
        FrogResolution resolution = await FrogResolver.ResolveAsync(Roots(("frogengine.paged_map", "^0.2")), MovedRegistry());
        Assert.Empty(resolution.Aliases);
        Assert.DoesNotContain("aliases", Encoding.UTF8.GetString(resolution.ToLock().ToBytes()));
    }

    [Fact]
    public async Task TheLockPinsTheCanonicalNameAndRecordsTheOldOne()
    {
        FletDependencyLock original = (await FrogResolver.ResolveAsync(Roots(("paged_map", "^0.2")), MovedRegistry())).ToLock();
        string text = Encoding.UTF8.GetString(original.ToBytes());

        Assert.Contains("\"aliases\": {", text);
        Assert.Contains("\"paged_map\": \"frogengine.paged_map\"", text);
        Assert.True(text.IndexOf("\"packages\"", StringComparison.Ordinal) < text.IndexOf("\"aliases\"", StringComparison.Ordinal));

        FletDependencyLock? read = FletDependencyLock.Read(original.ToBytes(), out string? error);
        Assert.Null(error);
        Assert.Equal(original.ToBytes(), read!.ToBytes());
        Assert.Equal("frogengine.paged_map", Assert.Single(read.Packages).Name);
        Assert.Equal("frogengine.paged_map", read.Canonical("paged_map"));
        Assert.Equal("frogengine.paged_map", read.Find("paged_map")!.Name);
        Assert.Equal("other", read.Canonical("other"));
        Assert.True(read.MatchesManifest(Roots(("paged_map", "^0.2"))));
    }

    [Theory]
    [InlineData("\"paged_map\": \"frogengine.other\"")] // the target is not pinned
    [InlineData("\"paged_map\": \"paged_map\"")] // to itself, and not owner.name
    [InlineData("\"paged_map\": \"other_legacy\"")] // the target is not owner.name
    [InlineData("\"frogengine.paged_map\": \"frogengine.paged_map\"")] // the alias is itself pinned
    [InlineData("\"Paged_Map\": \"frogengine.paged_map\"")] // not a package name
    [InlineData("\"paged_map\": 3")] // not a string
    public async Task InvalidAliasesAreRefused(string alias)
    {
        FletDependencyLock original = (await FrogResolver.ResolveAsync(Roots(("paged_map", "^0.2")), MovedRegistry())).ToLock();
        string text = Encoding.UTF8.GetString(original.ToBytes())
            .Replace("\"paged_map\": \"frogengine.paged_map\"", alias, StringComparison.Ordinal);

        Assert.Null(FletDependencyLock.Read(Encoding.UTF8.GetBytes(text), out string? error));
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public void AnAliasMustNameAPackageTheLockPins()
    {
        Assert.Throws<ArgumentException>(() => new FletDependencyLock(
            new Dictionary<string, string>(), [], aliases: new Dictionary<string, string> { ["old"] = "alice.new" }));
    }

    [Fact]
    public async Task ALockAliasPointsAtAnOwnerDotNamePackage()
    {
        // A lock that pins a package without an owner, and names it again under an alias: an alias only ever stands
        // for an owner.name package, so the file is refused even though everything it names is pinned.
        FletDependencyLock legacy = (await FrogResolver.ResolveAsync(Roots(("text", "^1")), new MemoryRegistry().Add("text", "1.0.0"))).ToLock();
        string text = Encoding.UTF8.GetString(legacy.ToBytes());
        string withAlias = text.TrimEnd().TrimEnd('}').TrimEnd() + ",\n  \"aliases\": {\n    \"old\": \"text\"\n  }\n}\n";

        Assert.NotNull(FletDependencyLock.Read(legacy.ToBytes(), out _));
        Assert.Null(FletDependencyLock.Read(Encoding.UTF8.GetBytes(withAlias), out string? error));
        Assert.Contains("owner.name", error);
    }

    // ───────────────────────────── install, imports, migrate ─────────────────────────────

    [Fact]
    public async Task AnOldNameInstallsWithANoteAndImportsByEitherName()
    {
        FrogFolderRegistry registry = new(Path.Combine(_root, "registry"));
        await Publish(registry, TextPackage("text", "0.1.0"));
        await Publish(registry, TextPackage("alice.text", "0.2.0"));
        await registry.MoveAsync("text", "alice.text");

        string app = Project("app", "name app\nversion 0.1.0\ninclude std\ndependency text ^0.2\n", ("main.flet", """
            import text.{bracket};
            print(bracket("old"));
            """), ("README.md", "# app\n\n```froglet\nimport text.{bracket};\n```\n\n```text\nimport text\n```\n"));

        FrogInstallReport report = await Install(app, registry);

        Assert.Equal("alice.text", Assert.Single(report.Lock.Packages).Name);
        Assert.Equal("alice.text", report.Lock.Aliases["text"]);
        Assert.Contains(report.Notices, notice => notice.Contains("'text' is an old name of 'alice.text'", StringComparison.Ordinal));
        Assert.True(File.Exists(Path.Combine(FletPackageLayout.PackageDirectory(app, "alice.text"), "text.flet")));
        Assert.Equal("[old]\n", Run(Path.Combine(app, "main.flet")));

        // frog migrate: the manifest, the import and the README's froglet block; the other block is left alone.
        FrogProject project = FrogProject.Load(app);
        Dictionary<string, string> renames = await FrogNameMigration.FindRenamesAsync(project, registry);
        Assert.Equal(new Dictionary<string, string> { ["text"] = "alice.text" }, renames);

        FrogMigrationReport check = FrogNameMigration.Apply(app, renames, write: false);
        Assert.Equal(["README.md", "froglet.fletproj", "main.flet"], check.Files.Select(file => file.Path));
        Assert.Contains("dependency text ^0.2", File.ReadAllText(Path.Combine(app, "froglet.fletproj")));

        FrogMigrationReport written = FrogNameMigration.Apply(app, renames, write: true);
        Assert.True(written.HasChanges);
        Assert.Contains("dependency alice.text ^0.2", File.ReadAllText(Path.Combine(app, "froglet.fletproj")));
        Assert.StartsWith("import alice.text.{bracket};", File.ReadAllText(Path.Combine(app, "main.flet")));
        string readme = File.ReadAllText(Path.Combine(app, "README.md"));
        Assert.Contains("```froglet\nimport alice.text.{bracket};\n```", readme);
        Assert.Contains("```text\nimport text\n```", readme);

        FrogInstallReport again = await Install(app, registry);
        Assert.Empty(again.Lock.Aliases);
        Assert.DoesNotContain("aliases", File.ReadAllText(Path.Combine(app, "frog.lock")));
        Assert.DoesNotContain(again.Notices, notice => notice.Contains("old name", StringComparison.Ordinal));
        Assert.Equal("[old]\n", Run(Path.Combine(app, "main.flet")));

        Assert.Empty(FrogNameMigration.Apply(app, await FrogNameMigration.FindRenamesAsync(FrogProject.Load(app), registry), true).Files);
    }

    [Fact]
    public async Task AFolderRegistryWithTokensKeepsEachOwnersNamesAndMovesOnce()
    {
        FrogFolderRegistry registry = new(Path.Combine(_root, "registry"));
        byte[] text = FrogPublisher.Pack(FrogProject.Load(TextPackage("alice.text", "0.1.0"))).Archive;

        FrogPublishForbiddenException other = await Assert.ThrowsAsync<FrogPublishForbiddenException>(() =>
            registry.PublishAsAsync(text, publisher: "bob"));
        Assert.Contains("this token belongs to 'bob'", other.Message);
        await registry.PublishAsAsync(text, publisher: "alice");
        await registry.PublishAsAsync(FrogPublisher.Pack(FrogProject.Load(TextPackage("alice.mid", "0.1.0"))).Archive, publisher: "alice");
        await registry.PublishAsAsync(FrogPublisher.Pack(FrogProject.Load(TextPackage("text", "0.1.0"))).Archive, publisher: "alice");

        await Assert.ThrowsAsync<FrogPackageException>(() => registry.MoveAsync("text", "alice.ghost"));
        await Assert.ThrowsAsync<FrogPackageException>(() => registry.MoveAsync("text", "other_legacy"));
        await Assert.ThrowsAsync<FrogPackageException>(() => registry.MoveAsync("alice.text", "alice.text"));
        await registry.MoveAsync("alice.mid", "alice.text");
        FrogPackageException chain = await Assert.ThrowsAsync<FrogPackageException>(() => registry.MoveAsync("text", "alice.mid"));
        Assert.Contains("itself moved", chain.Message);

        await registry.MoveAsync("text", "alice.text");
        Assert.Equal("alice.text", (await registry.GetIndexAsync("text"))!.MovedTo);
        Assert.Equal(["0.1.0"], (await registry.GetIndexAsync("text"))!.Versions.Select(version => version.Version));
        FrogPublishForbiddenException moved = await Assert.ThrowsAsync<FrogPublishForbiddenException>(() =>
            registry.PublishAsAsync(FrogPublisher.Pack(FrogProject.Load(TextPackage("text", "0.2.0"))).Archive, publisher: "alice"));
        Assert.Contains("moved to 'alice.text'", moved.Message);
    }

    [Fact]
    public async Task AnOwnedPackageImportsItselfAndOthersByOwnerDotName()
    {
        FrogFolderRegistry registry = new(Path.Combine(_root, "registry"));
        await Publish(registry, TextPackage("alice.text", "0.1.0"));
        await Publish(registry, Project("alice.json", """
            name alice.json
            version 1.0.0
            froglet 0.1
            license MIT
            include std
            dependency alice.text ^0.1
            """, ("json.flet", """
            import alice.text.{bracket};
            import alice.json.format.{object};

            export fun field(name: String, value: String): String {
                return object("\"" + name + "\": " + bracket(value));
            }
            """), ("json/format.flet", """
            export fun object(content: String): String {
                return "{ " + content + " }";
            }
            """)));

        string app = Project("weather", "name bob.weather\nversion 0.1.0\ninclude std\ndependency alice.json ^1\n", ("main.flet", """
            import alice.json.{field};
            import alice.json.format.{object};
            print(object(field("city", "Lyon")));
            """));
        await Install(app, registry);

        Assert.Equal("{ { \"city\": [Lyon] } }\n", Run(Path.Combine(app, "main.flet")));
    }

    [Fact]
    public async Task MigrateWithAnOwnerRenamesTheProjectAndLeavesTheRestAlone()
    {
        string package = Project("paged_list", "name paged_list\nversion 0.1.0\ninclude std\n",
            ("paged_list.flet", "import paged_list.nodes.{node};\nexport fun first(): Int { return node(); }\n"),
            ("paged_list/nodes.flet", "export fun node(): Int { return 1; }\n"),
            ("examples/demo.flet", "    import paged_list.{first};\ninclude \"paged_list.flet\"\n// import paged_list\nimport paged_listing.{x};\n"),
            (".frog/packages/x/x.flet", "import paged_list;\n"),
            ("bin/out.flet", "import paged_list;\n"),
            ("nested/froglet.fletproj", "name nested\n"),
            ("nested/main.flet", "import paged_list;\n"));

        Dictionary<string, string> renames = await FrogNameMigration.FindRenamesAsync(FrogProject.Load(package), registry: null, owner: "frogengine");
        Assert.Equal(new Dictionary<string, string> { ["paged_list"] = "frogengine.paged_list" }, renames);

        FrogMigrationReport report = FrogNameMigration.Apply(package, renames, write: true);

        Assert.Equal(["examples/demo.flet", "froglet.fletproj", "paged_list.flet"], report.Files.Select(file => file.Path));
        Assert.StartsWith("name frogengine.paged_list\n", File.ReadAllText(Path.Combine(package, "froglet.fletproj")));
        Assert.Equal("import frogengine.paged_list.nodes.{node};", File.ReadAllLines(Path.Combine(package, "paged_list.flet"))[0]);
        Assert.Equal(
            "    import frogengine.paged_list.{first};\ninclude \"paged_list.flet\"\n// import paged_list\nimport paged_listing.{x};\n",
            File.ReadAllText(Path.Combine(package, "examples", "demo.flet")));
        Assert.Equal("import paged_list;\n", File.ReadAllText(Path.Combine(package, ".frog", "packages", "x", "x.flet")));
        Assert.Equal("import paged_list;\n", File.ReadAllText(Path.Combine(package, "bin", "out.flet")));
        Assert.Equal("import paged_list;\n", File.ReadAllText(Path.Combine(package, "nested", "main.flet")));
        // The files keep their layout under the short name.
        Assert.True(File.Exists(Path.Combine(package, "paged_list", "nodes.flet")));
    }

    [Fact]
    public async Task MigrateRefusesAnotherOwnerOrALanguageOwner()
    {
        string owned = Project("owned", "name alice.tool\nversion 0.1.0\n");
        await Assert.ThrowsAsync<FrogPackageException>(() =>
            FrogNameMigration.FindRenamesAsync(FrogProject.Load(owned), null, owner: "bob"));
        Assert.Empty(await FrogNameMigration.FindRenamesAsync(FrogProject.Load(owned), null, owner: "alice"));

        string legacy = Project("legacy", "name tool\nversion 0.1.0\n");
        await Assert.ThrowsAsync<FrogPackageException>(() =>
            FrogNameMigration.FindRenamesAsync(FrogProject.Load(legacy), null, owner: "std"));
    }

    [Theory]
    [InlineData("import paged_map.{a};", "import frogengine.paged_map.{a};")]
    [InlineData("import paged_map;", "import frogengine.paged_map;")]
    [InlineData("import paged_map", "import frogengine.paged_map")]
    [InlineData("import paged_map.codecs.{a, b};", "import frogengine.paged_map.codecs.{a, b};")]
    [InlineData("export import paged_map.{a};", "export import frogengine.paged_map.{a};")]
    [InlineData("include paged_map as map", "include frogengine.paged_map as map")]
    [InlineData("\timport paged_map.{a};", "\timport frogengine.paged_map.{a};")]
    [InlineData("import frogengine.paged_map.{a};", "import frogengine.paged_map.{a};")]
    [InlineData("import paged_maps.{a};", "import paged_maps.{a};")]
    [InlineData("include \"paged_map.flet\"", "include \"paged_map.flet\"")]
    [InlineData("let paged_map = 1; // import paged_map", "let paged_map = 1; // import paged_map")]
    public void ImportPathsAreRewrittenByTheirFirstSegment(string source, string expected)
    {
        Dictionary<string, string> renames = new() { ["paged_map"] = "frogengine.paged_map" };
        Assert.Equal(expected, FrogNameMigration.RewriteSource(source, renames, out int changes));
        Assert.Equal(source == expected ? 0 : 1, changes);
    }

    [Fact]
    public void ManifestDependencyLinesAreRenamedInPlace()
    {
        const string manifest = "name app\nversion 0.1.0\n# paged_map is used for the cache\ndependency paged_map ^0.1\ndependency other ^1\n";
        string rewritten = FrogNameMigration.RewriteManifest(manifest, new Dictionary<string, string> { ["paged_map"] = "frogengine.paged_map" },
            out int changes);
        Assert.Equal(1, changes);
        Assert.Equal("name app\nversion 0.1.0\n# paged_map is used for the cache\ndependency frogengine.paged_map ^0.1\ndependency other ^1\n",
            rewritten);
    }

    [Fact]
    public void ABlockManifestHasOnlyItsKeysAndNameRenamed()
    {
        const string manifest = """
            // project.pad
            project paged_list { // the name moves with --owner
                version = "0.1.0"
                // paged_map is used for the cache
                dependencies {
                    paged_map = "^0.1" // keep this comment
                    other     = "^1"
                }
                dependencies { text = "^2" }
            }

            """;
        Dictionary<string, string> renames = new()
        {
            ["paged_map"] = "frogengine.paged_map",
            ["paged_list"] = "frogengine.paged_list",
            ["absent"] = "alice.absent",
        };

        string rewritten = FrogNameMigration.RewriteManifest(manifest, renames, out int changes);

        Assert.Equal(2, changes);
        Assert.Equal("""
            // project.pad
            project frogengine.paged_list { // the name moves with --owner
                version = "0.1.0"
                // paged_map is used for the cache
                dependencies {
                    frogengine.paged_map = "^0.1" // keep this comment
                    other     = "^1"
                }
                dependencies { text = "^2" }
            }

            """, rewritten);
        FletProjectManifest parsed = FletProjectManifest.ParsePackageManifest(rewritten).Manifest!;
        Assert.Equal("frogengine.paged_list", parsed.Package.Name);
        Assert.Contains(parsed.Dependencies, dependency => dependency.Name == "frogengine.paged_map");
        Assert.DoesNotContain(parsed.Dependencies, dependency => dependency.Name == "paged_map");
    }

    // FLET1516 about a dependency's name underlines the name, in either format; about its range, the range.
    [Theory]
    [InlineData("project demo {\n    dependencies { Json = \"^1.0.0\" }\n}", "Json", "Invalid dependency name")]
    [InlineData("project demo {\n    dependencies { a.b.c = \"^1.0.0\" }\n}", "a.b.c", "Invalid dependency name")]
    [InlineData("project alice.demo {\n    dependencies { alice.demo = \"^1.0.0\" }\n}", "alice.demo", "cannot depend on itself")]
    [InlineData("project demo {\n    dependencies { json = \"^^1\" }\n}", "\"^^1\"", "Invalid version range")]
    [InlineData("name demo\ndependency Json ^1.0.0\n", "Json", "Invalid dependency name")]
    [InlineData("name demo\ndependency json ^1\ndependency json ^2\n", "json", "already declared")]
    public void DependencyNameErrorsUnderlineTheName(string text, string underlined, string message)
    {
        FletProjectManifestResult result = FletProjectManifest.ParsePackageManifest(text);
        Diagnostic diagnostic = Assert.Single(result.Diagnostics, diagnostic => diagnostic.Code == "FLET1516");
        Assert.Contains(message, diagnostic.Message, StringComparison.Ordinal);
        Assert.Equal(underlined, text.Substring(diagnostic.Span.Start, diagnostic.Span.Length));
        // The last occurrence: the dependency's, not the project's name or an earlier line.
        Assert.Equal(text.LastIndexOf(underlined, StringComparison.Ordinal), diagnostic.Span.Start);
    }

    [Fact]
    public void ABlockManifestNameIsSetOnlyWhenItDiffers()
    {
        const string manifest = "project frogengine.paged_list {\n    version = \"0.1.0\"\n}\n";
        Assert.Equal(manifest, FrogManifestEditor.SetName(manifest, "frogengine.paged_list", out bool same));
        Assert.False(same);
        Assert.Equal(manifest, FrogManifestEditor.RenameDependency(manifest, "paged_map", "frogengine.paged_map", out bool renamed));
        Assert.False(renamed);
        // An application has no name: nothing to set.
        Assert.Equal("project {\n}\n", FrogManifestEditor.SetName("project {\n}\n", "alice.app", out bool unnamed));
        Assert.False(unnamed);
    }

    [Fact]
    public void AManifestOfTheOldKindIsConvertedThenRenamedInOneText()
    {
        // What frog migrate does to a folder that still has froglet.fletproj: the line format becomes the project
        // block, and the names are renamed in that text, so project.pad is written once.
        const string legacy = "# the greeter\nname paged_list\nversion 0.1.0\nfroglet 0.1\ninclude std\ndependency paged_map ^0.1 # cache\ndependency other ^1\n";
        FletManifestMigrationResult converted = FletManifestMigration.Migrate(legacy, FletProjectManifest.LegacyFileName);
        Assert.True(converted.IsSuccess, converted.Error);
        Assert.True(converted.Changed);

        string rewritten = FrogNameMigration.RewriteManifest(converted.Text!,
            new Dictionary<string, string> { ["paged_map"] = "frogengine.paged_map", ["paged_list"] = "frogengine.paged_list" },
            out int changes);

        Assert.Equal(2, changes);
        Assert.True(FletManifestSyntax.IsBlock(rewritten));
        Assert.StartsWith("// the greeter", rewritten);
        Assert.Contains("project frogengine.paged_list {", rewritten);
        Assert.Contains("// cache", rewritten);
        Assert.DoesNotContain("paged_map =", rewritten.Replace("frogengine.paged_map =", "", StringComparison.Ordinal));
        FletProjectManifestResult parsed = FletProjectManifest.ParsePackageManifest(rewritten);
        Assert.Empty(parsed.Diagnostics);
        Assert.Equal("frogengine.paged_list", parsed.Manifest!.Package.Name);
        Assert.Equal(["frogengine.paged_map", "other"], parsed.Manifest.Dependencies.Select(dependency => dependency.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task ABlockProjectIsMigratedAndItsSourcesWithIt()
    {
        MemoryRegistry registry = MovedRegistry();
        string app = Path.Combine(_root, "projects", "block-app");
        Directory.CreateDirectory(Path.Combine(app, "nested"));
        File.WriteAllText(Path.Combine(app, FletProjectManifest.DefaultFileName), """
            project app {
                version = "0.1.0"
                include std
                dependencies { paged_map = "^0.1" }
            }

            """);
        File.WriteAllText(Path.Combine(app, "main.flet"), "import paged_map.{put};\n");
        // A nested project, in either format, is migrated on its own.
        File.WriteAllText(Path.Combine(app, "nested", FletProjectManifest.LegacyFileName), "name nested\n");
        File.WriteAllText(Path.Combine(app, "nested", "n.flet"), "import paged_map.{put};\n");

        FrogProject project = FrogProject.Load(app);
        Assert.True(FrogNameMigration.NeedsRegistry(project));
        Dictionary<string, string> renames = await FrogNameMigration.FindRenamesAsync(project, registry);
        Assert.Equal("frogengine.paged_map", renames["paged_map"]);

        FrogMigrationReport report = FrogNameMigration.Apply(app, renames, write: true);

        Assert.Equal(["main.flet", FletProjectManifest.DefaultFileName], report.Files.Select(file => file.Path));
        Assert.Contains("dependencies { frogengine.paged_map = \"^0.1\" }", File.ReadAllText(Path.Combine(app, FletProjectManifest.DefaultFileName)));
        Assert.Equal("import frogengine.paged_map.{put};\n", File.ReadAllText(Path.Combine(app, "main.flet")));
        Assert.Equal("import paged_map.{put};\n", File.ReadAllText(Path.Combine(app, "nested", "n.flet")));
        // Every name has an owner now: a second pass needs no registry and changes nothing.
        FrogProject after = FrogProject.Load(app);
        Assert.False(FrogNameMigration.NeedsRegistry(after));
        Assert.Empty(FrogNameMigration.Apply(app, await FrogNameMigration.FindRenamesAsync(after, registry: null), write: true).Files);
    }

    [Fact]
    public void SourcesAreRewrittenWithoutTheManifest()
    {
        string app = Project("sources-only", "name app\ndependency paged_map ^0.1\n", ("main.flet", "import paged_map.{put};\n"));
        Dictionary<string, string> renames = new() { ["paged_map"] = "frogengine.paged_map" };

        IReadOnlyList<FrogMigratedFile> files = FrogNameMigration.RewriteSources(app, renames, write: false);
        Assert.Equal(["main.flet"], files.Select(file => file.Path));
        Assert.Equal("import paged_map.{put};\n", File.ReadAllText(Path.Combine(app, "main.flet")));

        FrogNameMigration.RewriteSources(app, renames, write: true);
        Assert.Equal("import frogengine.paged_map.{put};\n", File.ReadAllText(Path.Combine(app, "main.flet")));
        Assert.Contains("dependency paged_map ^0.1", File.ReadAllText(Path.Combine(app, FletProjectManifest.LegacyFileName)));
    }

    // ───────────────────────────── helpers ─────────────────────────────

    private string TextPackage(string name, string version) => Project(name + "-" + version, $"""
        name {name}
        version {version}
        froglet 0.1
        license MIT
        include std
        """, (FletPackageNaming.ShortName(name) + ".flet", """
        export fun bracket(word: String): String {
            return "[" + word + "]";
        }
        """));

    private static async Task Publish(IFrogRegistry registry, string project) =>
        await registry.PublishAsync(FrogPublisher.Pack(FrogProject.Load(project)).Archive, null);

    private string Project(string name, string manifest, params (string Path, string Content)[] files)
    {
        string directory = Path.Combine(_root, "projects", name);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "froglet.fletproj"), manifest + "\n");
        foreach ((string path, string content) in files)
        {
            string full = Path.Combine(directory, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, content);
        }
        return directory;
    }

    private Task<FrogInstallReport> Install(string project, IFrogRegistry registry) =>
        FrogInstaller.InstallAsync(new FrogInstallRequest
        {
            Project = FrogProject.Load(project),
            Registry = registry,
            Cache = new FrogCache(Path.Combine(_root, "cache"))
        });

    private static string Run(string entry)
    {
        StringWriter output = new();
        FletHost host = new FletHostBuilder().AddModule(new StandardFletModule(output), exposeGlobally: true).Build();
        FletCompilationResult compilation = FletCompilation.Create(File.ReadAllText(entry, Encoding.UTF8), entry).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        using FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult result = vm.Execute();
        Assert.True(result.IsSuccess, result.Error?.ToString());
        return output.ToString().Replace("\r\n", "\n");
    }
}
