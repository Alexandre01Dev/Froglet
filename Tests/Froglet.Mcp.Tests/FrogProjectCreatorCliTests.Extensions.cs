using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using Froglet.Mcp.Tests.Harness;
using Xunit;

namespace Froglet.Mcp.Tests;

/// <summary>
/// The extension store through the real <c>frog</c>: the example extensions of the repository are packed into
/// <c>.frogpkg</c> files and installed from a file, they contribute project types, examples and settings, and
/// disabling or removing one takes them away and keeps what projects stored. A package that is not an extension is
/// refused and the others go on. Browsing (<c>frog search --json</c>, <c>frog info</c>, <c>frog install --gui</c>) too.
/// </summary>
public sealed partial class FrogProjectCreatorCliTests
{
    private string ExampleExtension(string name) => Path.Combine(RepositoryLayout.Root, "Examples", "Extensions", name);

    private async Task<string> Pack(string name)
    {
        FrogRun packed = await Frog("packs", null, "extension", "pack", ExampleExtension(name), "--output", _folder.Full($"packs/{name}.frogpkg"), "--json");
        ExpectExit(0, packed);
        using JsonDocument document = JsonDocument.Parse(packed.Output);
        Assert.Equal(name, document.RootElement.GetProperty("id").GetString());
        Assert.StartsWith("sha256:", document.RootElement.GetProperty("integrity").GetString());
        return _folder.Full($"packs/{name}.frogpkg");
    }

    private async Task<JsonDocument> Catalog()
    {
        FrogRun catalog = await Frog(null, null, "new", "--catalog", "--json");
        ExpectExit(0, catalog);
        return JsonDocument.Parse(catalog.Output);
    }

    private static string[] Ids(JsonDocument catalog) =>
        catalog.RootElement.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetString()!).ToArray();

    [Fact(Timeout = Timeout)]
    public async Task WithoutAnExtensionTheCatalogueHoldsOnlyCoreAndExamples()
    {
        using JsonDocument catalog = await Catalog();
        string[] ids = Ids(catalog);
        Assert.NotEmpty(ids);
        Assert.All(ids, id => Assert.StartsWith(id.StartsWith("core:", StringComparison.Ordinal) ? "core:" : "example:", id));
        Assert.DoesNotContain(ids, id => id.StartsWith("ext:", StringComparison.Ordinal));
        string text = catalog.RootElement.GetRawText();
        Assert.DoesNotContain("lilyframe", text, StringComparison.OrdinalIgnoreCase);
        FrogRun list = await Frog(null, null, "extension", "list", "--json");
        ExpectExit(0, list);
        Assert.Empty(JsonDocument.Parse(list.Output).RootElement.GetProperty("extensions").EnumerateArray());
    }

    [Fact(Timeout = Timeout)]
    public async Task AnExtensionPackedFromTheRepositoryIsInstalledFromAFileAndItsItemsAppear()
    {
        string archive = await Pack("gamekit");
        FrogRun inspect = await Frog(null, null, "extension", "inspect", archive, "--json");
        ExpectExit(0, inspect);
        Assert.Equal("gamekit", JsonDocument.Parse(inspect.Output).RootElement.GetProperty("id").GetString());

        FrogRun refused = await Frog(null, null, "install", archive, "--json");
        Assert.NotEqual(0, refused.ExitCode);
        Assert.Contains("--yes", refused.Error);
        Assert.Empty(JsonDocument.Parse((await Frog(null, null, "extension", "list", "--json")).Output).RootElement.GetProperty("extensions").EnumerateArray());

        // `frog install <file>` is `frog extension install <file>`.
        ExpectExit(0, await Frog(null, null, "install", archive, "--yes"));
        using (JsonDocument catalog = await Catalog())
        {
            string[] ids = Ids(catalog);
            Assert.Contains("ext:gamekit/arcade", ids);
            Assert.Contains("ext:gamekit/adventure", ids);
            Assert.Contains("ext:gamekit/snake", ids);
            JsonElement arcade = catalog.RootElement.GetProperty("items").EnumerateArray().First(item => item.GetProperty("id").GetString() == "ext:gamekit/arcade");
            Assert.StartsWith("data:image/png;base64,", arcade.GetProperty("logo").GetString());
            Assert.StartsWith("data:image/png;base64,", arcade.GetProperty("banner").GetString());
            Assert.Equal("Game Kit", arcade.GetProperty("source").GetString());
            Assert.Equal("genre", arcade.GetProperty("questions")[0].GetProperty("id").GetString());
            Assert.Contains(catalog.RootElement.GetProperty("categories").EnumerateArray(),
                category => category.GetProperty("id").GetString() == "games" && category.GetProperty("extensionId").GetString() == "gamekit");
        }

        // A project made from the extension's type has its files and what it asked.
        FrogRun made = await Frog("made", """{"name":"breakout","kind":"game","template":"ext:gamekit/arcade","answers":{"genre":"puzzle","players":"2"}}""",
            "new", "--from-json", "--json");
        ExpectExit(0, made);
        Assert.True(File.Exists(_folder.Full("made/breakout/rules.flet")));
        Assert.Contains("score", _folder.Read("made/breakout/main.flet"));
        Assert.Contains("breakout", _folder.Read("made/breakout/main.flet"));
        Assert.Contains("puzzle", _folder.Read($"made/breakout/{Manifest}"));
        FrogRun listed = await Frog("made/breakout", null, "config", "list", "--json");
        ExpectExit(0, listed);
        Assert.Contains("ext.gamekit.genre", listed.Output);

        // An example of the extension is copied under the chosen name.
        ExpectExit(0, await Frog("made", """{"name":"snk","kind":"app","template":"ext:gamekit/snake"}""", "new", "--from-json", "--json"));
        Assert.Contains("Snake", _folder.Read("made/snk/main.flet"));
    }

    [Fact(Timeout = Timeout)]
    public async Task DisablingOrRemovingAnExtensionTakesItsItemsAwayAndKeepsWhatProjectsStored()
    {
        ExpectExit(0, await Frog(null, null, "install", await Pack("gamekit"), "--yes"));
        ExpectExit(0, await Frog("made", """{"name":"keep","kind":"game","template":"ext:gamekit/arcade","answers":{"genre":"story"}}""", "new", "--from-json", "--json"));

        ExpectExit(0, await Frog(null, null, "extension", "disable", "gamekit"));
        using (JsonDocument off = await Catalog())
            Assert.DoesNotContain(Ids(off), id => id.StartsWith("ext:gamekit", StringComparison.Ordinal));
        FrogRun hidden = await Frog("made/keep", null, "config", "list", "--json");
        ExpectExit(0, hidden);
        Assert.DoesNotContain("\"ext.gamekit.genre\"", hidden.Output);
        Assert.Contains("story", _folder.Read($"made/keep/{Manifest}"));

        ExpectExit(0, await Frog(null, null, "extension", "enable", "gamekit"));
        using (JsonDocument on = await Catalog())
            Assert.Contains("ext:gamekit/arcade", Ids(on));
        Assert.Contains("ext.gamekit.genre", (await Frog("made/keep", null, "config", "list", "--json")).Output);

        ExpectExit(0, await Frog(null, null, "extension", "remove", "gamekit"));
        using (JsonDocument gone = await Catalog())
            Assert.DoesNotContain(Ids(gone), id => id.StartsWith("ext:", StringComparison.Ordinal));
        Assert.Empty(JsonDocument.Parse((await Frog(null, null, "extension", "list", "--json")).Output).RootElement.GetProperty("extensions").EnumerateArray());
        Assert.Contains("story", _folder.Read($"made/keep/{Manifest}"));

        FrogRun again = await Frog("made", """{"name":"nope","kind":"game","template":"ext:gamekit/arcade"}""", "new", "--from-json", "--json");
        Assert.NotEqual(0, again.ExitCode);
        Assert.Contains("unknown template", again.Error + again.Output);
    }

    [Fact(Timeout = Timeout)]
    public async Task TwoExtensionsWorkTogetherAndABrokenPackageIsRefusedWithoutHarmingThem()
    {
        ExpectExit(0, await Frog(null, null, "install", await Pack("gamekit"), "--yes"));
        ExpectExit(0, await Frog(null, null, "install", await Pack("lilyframe"), "--yes"));
        using (JsonDocument both = await Catalog())
        {
            string[] ids = Ids(both);
            Assert.Contains("ext:gamekit/arcade", ids);
            Assert.Contains("ext:lilyframe/desktop-app", ids);
            Assert.Contains("ext:lilyframe/hello-window", ids);
        }

        // Not an archive; an archive without a manifest; a manifest naming a path outside the package.
        string garbage = _folder.Full("packs/garbage.frogpkg");
        File.WriteAllText(garbage, "not a zip");
        FrogRun notZip = await Frog(null, null, "install", garbage, "--yes");
        Assert.NotEqual(0, notZip.ExitCode);

        string empty = _folder.Full("packs/empty.frogpkg");
        using (ZipArchive zip = ZipFile.Open(empty, ZipArchiveMode.Create))
            zip.CreateEntry("project.pad").Open().Dispose();
        FrogRun noManifest = await Frog(null, null, "install", empty, "--yes");
        Assert.NotEqual(0, noManifest.ExitCode);
        Assert.Contains("frog-extension.json", noManifest.Error);

        string traversal = _folder.Full("packs/traversal.frogpkg");
        using (ZipArchive zip = ZipFile.Open(traversal, ZipArchiveMode.Create))
        {
            using (StreamWriter writer = new(zip.CreateEntry("frog-extension.json").Open()))
                writer.Write("""{"format":1,"id":"evil","name":"Evil","publisher":"x","version":"1.0.0","logo":"../../secret.png"}""");
            zip.CreateEntry("../outside.txt").Open().Dispose();
        }
        FrogRun escaping = await Frog(null, null, "install", traversal, "--yes");
        Assert.NotEqual(0, escaping.ExitCode);
        Assert.False(File.Exists(_folder.Full("outside.txt")));
        Assert.DoesNotContain("evil", (await Frog(null, null, "extension", "list", "--json")).Output);

        using JsonDocument still = await Catalog();
        Assert.Contains("ext:gamekit/arcade", Ids(still));
        Assert.Contains("ext:lilyframe/desktop-app", Ids(still));
    }

    [Fact(Timeout = Timeout)]
    public async Task SearchAndInfoSpeakJsonForTheBrowser()
    {
        FrogRun search = await Frog(null, null, "search", "http", "--json", "--kind", "bundled");
        ExpectExit(0, search);
        using (JsonDocument document = JsonDocument.Parse(search.Output))
        {
            JsonElement http = document.RootElement.GetProperty("results").EnumerateArray().First(result => result.GetProperty("name").GetString() == "std.http");
            Assert.Equal("bundled", http.GetProperty("kind").GetString());
            Assert.Equal("std.http", http.GetProperty("modules")[0].GetString());
        }
        FrogRun info = await Frog(null, null, "info", "std.http", "--json");
        ExpectExit(0, info);
        using (JsonDocument document = JsonDocument.Parse(info.Output))
        {
            Assert.Equal("std.http", document.RootElement.GetProperty("name").GetString());
            Assert.Equal("net", document.RootElement.GetProperty("capabilities")[0].GetString());
            Assert.True(document.RootElement.TryGetProperty("readme", out _));
        }
        FrogRun badKind = await Frog(null, null, "search", "--json", "--kind", "nonsense");
        ExpectExit(64, badKind);
        FrogRun unknown = await Frog(null, null, "info", "std.nothing");
        Assert.NotEqual(0, unknown.ExitCode);
    }

    [Fact(Timeout = Timeout)]
    public async Task InstallGuiOpensTheBrowserInFrogLightOrSaysWhatIsMissing()
    {
        _environment["FROG_FROGLIGHT"] = _folder.Full("nowhere/froglight.exe");
        FrogRun missing = await Frog(null, null, "install", "--gui");
        ExpectExit(1, missing);
        Assert.Contains("FrogLight is not installed", missing.Error);
        Assert.Contains("frog install --gui", missing.Error);
        Assert.Contains("frog install <package>", missing.Error);

        FrogRun both = await Frog(null, null, "install", "frogengine.kit", "--gui");
        ExpectExit(64, both);

        if (!OperatingSystem.IsWindows())
            return;
        string froglight = FakeFrogLight();
        _environment["FROG_FROGLIGHT"] = froglight;
        _environment["FROG_PROJECT_WINDOW"] = FakeWindow();
        ExpectExit(0, await Frog(null, null, "new", "pond"));
        FrogRun opened = await Frog("pond", null, "install", "--gui");
        ExpectExit(0, opened);
        string arguments = File.ReadAllText(Path.Combine(Path.GetDirectoryName(froglight)!, "args.txt"));
        Assert.Contains("--project-mode browse", arguments);
        Assert.Contains("--project-root", arguments);
        Assert.Contains("--grant froglet-native,project", arguments);
        Assert.Contains("Nothing installed.", opened.Output);

        FrogRun outside = await Frog("elsewhere", null, "install", "--gui");
        ExpectExit(0, outside);
        Assert.DoesNotContain("--project-root", File.ReadAllText(Path.Combine(Path.GetDirectoryName(froglight)!, "args.txt")));
    }

    [Fact(Timeout = Timeout)]
    public async Task SetupInstallsTheProjectWindowFromFrogLightsArchive()
    {
        // A release folder as build-release.sh makes it: FrogLight's archive carries project-window/ beside its program.
        string release = _folder.Full("release");
        Directory.CreateDirectory(release);
        string window = _folder.Full("window-src");
        string site = FakeWindow();
        string rid = OperatingSystem.IsWindows() ? "win-x64" : OperatingSystem.IsMacOS() ? "osx-arm64" : "linux-x64";
        string archive = Path.Combine(release, $"froglight-{rid}.{(OperatingSystem.IsWindows() ? "zip" : "tar.gz")}");
        string program = OperatingSystem.IsWindows() ? "froglight.exe" : "froglight";
        string staging = _folder.Full("archive-staging");
        Directory.CreateDirectory(staging);
        File.WriteAllText(Path.Combine(staging, program), "not a real FrogLight");
        CopyTree(site, Path.Combine(staging, "project-window"));
        if (OperatingSystem.IsWindows())
        {
            System.IO.Compression.ZipFile.CreateFromDirectory(staging, archive);
        }
        else
        {
            ProcessStartInfo tar = new("tar") { UseShellExecute = false };
            tar.ArgumentList.Add("-czf");
            tar.ArgumentList.Add(archive);
            tar.ArgumentList.Add("-C");
            tar.ArgumentList.Add(staging);
            tar.ArgumentList.Add(".");
            using Process pack = Process.Start(tar)!;
            await pack.WaitForExitAsync();
        }
        string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(archive))).ToLowerInvariant();
        File.WriteAllText(Path.Combine(release, "release.json"),
            JsonSerializer.Serialize(new { version = "9.9.9", tag = "frog-v9.9.9", files = new Dictionary<string, string> { [Path.GetFileName(archive)] = hash } }));

        FrogRun setup = await Frog(null, null, "setup", "--only", "froglight", "--from", release, "--yes", "--force");
        ExpectExit(0, setup);
        string installed = _folder.Full("frog-home/project-window");
        Assert.True(File.Exists(Path.Combine(installed, "project.native.html")), setup.Output + setup.Error);
        Assert.True(Directory.EnumerateFiles(Path.Combine(installed, ".lily", "froglet")).Any());
        Assert.True(File.Exists(_folder.Full($"frog-home/bin/{program}")));
        _ = window;

        // Installed there, the window is found without FROG_PROJECT_WINDOW: frog doctor says so.
        FrogRun doctor = await Frog(null, null, "doctor");
        Assert.Contains("project window", doctor.Output + doctor.Error, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("frog setup --only froglight --force", doctor.Output + doctor.Error);
    }

    private static void CopyTree(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (string file in Directory.GetFiles(from))
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)), overwrite: true);
        foreach (string folder in Directory.GetDirectories(from))
            CopyTree(folder, Path.Combine(to, Path.GetFileName(folder)));
    }}
