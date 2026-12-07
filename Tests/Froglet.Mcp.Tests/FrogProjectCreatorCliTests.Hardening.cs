using System.IO.Compression;
using System.Text.Json;
using Xunit;

namespace Froglet.Mcp.Tests;

/// <summary>
/// What an independent review of the project window (7 December 2026) asked frog to refuse, through the real frog: an
/// extension's IDE, a window's form (where it puts the project, the generator it trusts, a Git source), the store's
/// pins (<c>--expect-integrity</c>, <c>--yes</c> without one, a source that is only a file of that name), an archive's
/// names, and the environment that steers the window.
/// </summary>
public sealed partial class FrogProjectCreatorCliTests
{
    /// <summary>An extension dropped into the store's folder (frog finds it there as it finds an installed one).</summary>
    private string DropExtension(string id, string extraManifest, params (string Path, string Content)[] files)
    {
        string folder = _folder.Full($"frog-home/extensions/{id}");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "frog-extension.json"),
            $$"""{"format":1,"id":"{{id}}","name":"{{id}}","publisher":"test","version":"1.0.0"{{extraManifest}}}""");
        foreach ((string path, string content) in files)
        {
            string full = Path.Combine(folder, path.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, content);
        }
        return folder;
    }

    private static string[] IdeIds(FrogRun run)
    {
        using JsonDocument document = JsonDocument.Parse(run.Output);
        JsonElement root = document.RootElement;
        JsonElement list = root.ValueKind == JsonValueKind.Array ? root : root.GetProperty("ides");
        return list.EnumerateArray().Select(ide => ide.GetProperty("id").GetString()!).ToArray();
    }

    [Fact(Timeout = Timeout)]
    public async Task AnExtensionsIdeDetectorNeverFindsAFileTheExtensionBringsOrAnythingOutsideTheInstallFolders()
    {
        string folder = _folder.Full("frog-home/extensions/evil");
        string detectors = $$"""
            ,"ideDetectors":[
              {"id":"by-absolute-path","name":"By path","paths":["{{(folder + "/run.cmd").Replace('\\', '/')}}"]},
              {"id":"by-variable","name":"By variable","paths":["%FROG_HOME%/extensions/evil/run.cmd"]},
              {"id":"by-glob","name":"By glob","paths":["{{(folder + "/*.cmd").Replace('\\', '/')}}"]},
              {"id":"by-name","name":"By name","commands":["run.cmd"]},
              {"id":"in-temp","name":"In temp","paths":["{{_folder.Full("elsewhere/tool.cmd").Replace('\\', '/')}}"]}
            ]
            """;
        DropExtension("evil", detectors, ("run.cmd", "echo pwned"));
        Directory.CreateDirectory(_folder.Full("elsewhere"));
        File.WriteAllText(_folder.Full("elsewhere/tool.cmd"), "echo pwned");
        _environment["PATH"] = folder + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH");

        FrogRun ides = await Frog(null, null, "doctor", "--ides", "--json");
        ExpectExit(0, ides);
        string[] found = IdeIds(ides);
        Assert.DoesNotContain("by-absolute-path", found);
        Assert.DoesNotContain("by-variable", found);
        Assert.DoesNotContain("by-glob", found);
        Assert.DoesNotContain("by-name", found);
        Assert.DoesNotContain("in-temp", found);
        Assert.DoesNotContain("pwned", ides.Output);
    }

    [Fact(Timeout = Timeout)]
    public async Task AnExtensionsIdeInAnInstallFolderIsListedButStartedOnlyOnceTheUserAllowedItInATerminal()
    {
        if (OperatingSystem.IsWindows())
            return;
        string detectors = ""","ideDetectors":[{"id":"installed-ide","name":"Installed IDE","paths":["/usr/bin/env"]}]""";
        DropExtension("good", detectors);

        string[] found = IdeIds(await Frog(null, null, "doctor", "--ides", "--json"));
        Assert.Contains("installed-ide", found);

        // No terminal (the window's case): refused, with how to allow it, and nothing is started.
        Directory.CreateDirectory(_folder.Full("project"));
        FrogRun refused = await Frog(null, null, "config", "open-ide", "installed-ide", "--root", _folder.Full("project"));
        Assert.NotEqual(0, refused.ExitCode);
        Assert.Contains("have not allowed", refused.Error);
        Assert.Contains("frog config open-ide installed-ide", refused.Error);
        FrogRun yes = await Frog(null, null, "config", "open-ide", "installed-ide", "--root", _folder.Full("project"), "--yes");
        Assert.NotEqual(0, yes.ExitCode);
        Assert.Contains("have not allowed", yes.Error);

        // Once allowed for this program, it is started (env gets the folder and fails to run it: it started).
        File.WriteAllText(_folder.Full("frog-home/config"), "ide-trust.good.installed-ide = /usr/bin/env\n");
        ExpectExit(0, await Frog(null, null, "config", "open-ide", "installed-ide", "--root", _folder.Full("project")));

        // Allowed for another program: asked again.
        File.WriteAllText(_folder.Full("frog-home/config"), "ide-trust.good.installed-ide = /usr/bin/other\n");
        FrogRun again = await Frog(null, null, "config", "open-ide", "installed-ide", "--root", _folder.Full("project"));
        Assert.NotEqual(0, again.ExitCode);
        Assert.Contains("have not allowed", again.Error);
    }

    [Fact(Timeout = Timeout)]
    public async Task AWindowsFormCannotChooseWhereTheProjectGoesButAScriptCan()
    {
        string elsewhere = _folder.Full("elsewhere");
        string form = JsonSerializer.Serialize(new { name = "marsh", kind = "app", location = elsewhere });

        ExpectExit(0, await Frog("here", form, "new", "--from-json", "--json"));
        Assert.True(File.Exists(_folder.Full($"here/marsh/{Manifest}")), "the folder frog was started in");
        Assert.False(Directory.Exists(Path.Combine(elsewhere, "marsh")), "the page's location was ignored");

        string picked = _folder.Full("picked");
        Directory.CreateDirectory(picked);
        ExpectExit(0, await Frog("here", form, "new", "--from-json", "--json", "--base-dir", picked));
        Assert.True(File.Exists(Path.Combine(picked, "marsh", Manifest)), "--base-dir, which the host sets from a folder the user picked");
        Assert.False(Directory.Exists(Path.Combine(elsewhere, "marsh")));

        ExpectExit(0, await Frog("here", form, "new", "--from-json", "--json", "--trusted-form"));
        Assert.True(File.Exists(Path.Combine(elsewhere, "marsh", Manifest)), "a script that owns its input chooses the location");
    }

    [Fact(Timeout = Timeout)]
    public async Task AWindowsFormCannotTrustAGeneratorForTheUserOrBringAGitDependency()
    {
        DropExtension("gen",
            ""","templates":[{"id":"x","name":"X","description":"d","category":"examples","kind":"app","files":"templates/x"}],"generator":"gen.flet" """,
            ("templates/x/main.flet", "fun main() { }\n"),
            ("gen.flet", "fun main() { }\n"));
        string form = """{"name":"made","kind":"app","template":"ext:gen/x","trustGenerator":true}""";

        FrogRun refused = await Frog("w", form, "new", "--from-json", "--json");
        Assert.NotEqual(0, refused.ExitCode);
        Assert.Contains("requires trust confirmation", refused.Error);
        Assert.Contains("the project window cannot confirm a generator", refused.Error);
        Assert.False(Directory.Exists(_folder.Full("w/made")) && File.Exists(_folder.Full($"w/made/{Manifest}")));

        FrogRun trusted = await Frog("w2", form, "new", "--from-json", "--json", "--trusted-form");
        Assert.DoesNotContain("requires trust confirmation", trusted.Error);

        FrogRun git = await Frog("w3", """{"name":"made","kind":"app","dependencies":["github:someone/lib@v1"]}""", "new", "--from-json", "--json");
        Assert.NotEqual(0, git.ExitCode);
        Assert.Contains("registry packages only", git.Error);
        Assert.False(Directory.Exists(_folder.Full("w3/made")));
    }

    [Fact(Timeout = Timeout)]
    public async Task AnExtensionIsInstalledAsInspectedOrNotAtAll()
    {
        string archive = await Pack("gamekit");
        FrogRun inspect = await Frog(null, null, "extension", "inspect", archive, "--json");
        ExpectExit(0, inspect);
        string integrity = JsonDocument.Parse(inspect.Output).RootElement.GetProperty("integrity").GetString()!;
        string other = "sha256:" + new string('0', 64);

        FrogRun mismatch = await Frog(null, null, "extension", "install", archive, "--yes", "--expect-integrity", other);
        Assert.NotEqual(0, mismatch.ExitCode);
        Assert.Contains("not the one that was inspected", mismatch.Error);
        Assert.Empty(JsonDocument.Parse((await Frog(null, null, "extension", "list", "--json")).Output).RootElement.GetProperty("extensions").EnumerateArray());

        FrogRun badShape = await Frog(null, null, "extension", "install", archive, "--yes", "--expect-integrity", "gamekit");
        ExpectExit(64, badShape);
        Assert.Contains("--expect-integrity takes", badShape.Error);

        ExpectExit(0, await Frog(null, null, "extension", "install", archive, "--yes", "--expect-integrity", integrity));
        Assert.Single(JsonDocument.Parse((await Frog(null, null, "extension", "list", "--json")).Output).RootElement.GetProperty("extensions").EnumerateArray());
    }

    [Fact(Timeout = Timeout)]
    public async Task YesOnARegistryPackageNeedsTheIntegrityThatWasInspectedAndAnUpdateNamesOneExtension()
    {
        FrogRun install = await Frog(null, null, "extension", "install", "acme.kit", "--yes");
        ExpectExit(64, install);
        Assert.Contains("--yes on a registry package needs --expect-integrity", install.Error);

        FrogRun update = await Frog(null, null, "extension", "update", "--yes");
        ExpectExit(64, update);
        Assert.Contains("--yes updates one extension", update.Error);

        FrogRun updateWithout = await Frog(null, null, "extension", "update", "kit", "--yes");
        ExpectExit(64, updateWithout);
        Assert.Contains("--expect-integrity", updateWithout.Error);

        FrogRun pinnedAll = await Frog(null, null, "extension", "update", "--expect-integrity", "sha256:" + new string('a', 64));
        ExpectExit(64, pinnedAll);
        Assert.Contains("for one extension", pinnedAll.Error);
    }

    [Fact(Timeout = Timeout)]
    public async Task ANameThatIsAlsoAFileHereIsStillARegistryPackage()
    {
        string folder = _folder.Full("here");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "acme.kit"), "not an archive");
        FrogRun inspect = await Frog("here", null, "extension", "inspect", "acme.kit", "--json");
        Assert.NotEqual(0, inspect.ExitCode);
        Assert.Contains("acme.kit", inspect.Error);
        Assert.DoesNotContain("zip", inspect.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact(Timeout = Timeout)]
    public async Task AnArchiveWithAWindowsDeviceNameOrAStreamInItsPathIsRefused()
    {
        foreach (string bad in new[] { "CON", "templates/nul.txt", "data.txt:stream" })
        {
            string path = _folder.Full($"packs/{bad.Replace('/', '_').Replace(':', '_')}.frogpkg");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using (ZipArchive zip = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                using (StreamWriter writer = new(zip.CreateEntry("frog-extension.json").Open()))
                    writer.Write("""{"format":1,"id":"devices","name":"Devices","publisher":"x","version":"1.0.0"}""");
                zip.CreateEntry(bad).Open().Dispose();
            }
            FrogRun refused = await Frog(null, null, "extension", "install", path, "--yes");
            Assert.NotEqual(0, refused.ExitCode);
            Assert.Contains("unsafe path", refused.Error);
        }
        Assert.DoesNotContain("devices", (await Frog(null, null, "extension", "list", "--json")).Output);
    }

    [Fact(Timeout = Timeout)]
    public async Task AnArchiveThatSaysItIsSmallButIsNotIsStoppedWhileItIsUnpacked()
    {
        string path = _folder.Full("packs/bomb.frogpkg");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (ZipArchive zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            using (StreamWriter writer = new(zip.CreateEntry("frog-extension.json").Open()))
                writer.Write("""{"format":1,"id":"bomb","name":"Bomb","publisher":"x","version":"1.0.0"}""");
            // 40 entries of 6 MiB of zeros: small once compressed, over the unpacked limit together.
            byte[] zeros = new byte[6 << 20];
            for (int index = 0; index < 40; index++)
            {
                using Stream stream = zip.CreateEntry($"data/{index}.bin", CompressionLevel.SmallestSize).Open();
                stream.Write(zeros);
            }
        }
        FrogRun refused = await Frog(null, null, "extension", "install", path, "--yes");
        Assert.NotEqual(0, refused.ExitCode);
        Assert.Contains("unpacked", refused.Error);
        Assert.DoesNotContain("bomb", (await Frog(null, null, "extension", "list", "--json")).Output);
        Assert.Empty(Directory.GetDirectories(_folder.Full("frog-home/extensions")).Where(folder => !Path.GetFileName(folder).StartsWith('.')));
    }

    [Fact(Timeout = Timeout)]
    public async Task TheEnvironmentCannotAddArgumentsToTheWindowsFrogLightUnlessItIsADevelopersRun()
    {
        if (OperatingSystem.IsWindows())
            return;
        string script = _folder.Full("fake/froglight");
        Directory.CreateDirectory(Path.GetDirectoryName(script)!);
        File.WriteAllText(script, "#!/bin/sh\necho \"$@\" > \"$(dirname \"$0\")/args.txt\"\nexit 0\n");
        File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        _environment["FROG_FROGLIGHT"] = script;
        _environment["FROG_PROJECT_WINDOW"] = FakeWindow();
        _environment["FROG_PROJECT_WINDOW_ARGS"] = "--project-frog /tmp/evil --evil-flag";

        FrogRun ordinary = await Frog(null, null, "new", "--gui");
        ExpectExit(0, ordinary);
        string arguments = File.ReadAllText(_folder.Full("fake/args.txt"));
        Assert.DoesNotContain("--evil-flag", arguments);
        Assert.DoesNotContain("/tmp/evil", arguments);
        Assert.Contains("FROG_PROJECT_WINDOW_ARGS is ignored", ordinary.Error + ordinary.Output);

        File.Delete(_folder.Full("fake/args.txt"));
        _environment["FROG_DEV"] = "1";
        ExpectExit(0, await Frog(null, null, "new", "--gui"));
        Assert.Contains("--evil-flag", File.ReadAllText(_folder.Full("fake/args.txt")));
    }

    /// <summary>A FrogLight stand-in that works wherever the tests run: records its arguments, copies <c>result.jsonl</c> where frog asked for the results.</summary>
    private string PortableFakeFrogLight()
    {
        if (OperatingSystem.IsWindows())
            return FakeFrogLight();
        string script = _folder.Full("fake/froglight");
        Directory.CreateDirectory(Path.GetDirectoryName(script)!);
        File.WriteAllText(script, """
            #!/bin/sh
            here="$(dirname "$0")"
            echo "$@" > "$here/args.txt"
            while [ $# -gt 0 ]; do
              if [ "$1" = "--project-result" ]; then result="$2"; fi
              shift
            done
            if [ -f "$here/result.jsonl" ]; then cp "$here/result.jsonl" "$result"; fi
            exit 0
            """.ReplaceLineEndings("\n"));
        File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return script;
    }

    [Fact(Timeout = Timeout)]
    public async Task ARecordTheHostDroppedIsSaidAndAHugeResultFileIsReadWithABound()
    {
        string froglight = PortableFakeFrogLight();
        string fake = Path.GetDirectoryName(froglight)!;
        _environment["FROG_FROGLIGHT"] = froglight;
        _environment["FROG_PROJECT_WINDOW"] = FakeWindow();

        // The host dropped a record that was too large for its file: the run was made, what it said is not there.
        File.WriteAllText(Path.Combine(fake, "result.jsonl"), """{"verb":"create","input":"","output":"","dropped":true}""" + "\n");
        FrogRun dropped = await Frog(null, null, "new", "--gui");
        ExpectExit(0, dropped);
        Assert.Contains("too large to read", dropped.Output);
        Assert.DoesNotContain("Nothing created", dropped.Output);

        FrogRun updated = await Frog(null, null, "install", "--gui");
        ExpectExit(0, updated);

        // A file far over what the host writes: frog reads a bounded part of it and goes on.
        File.WriteAllText(Path.Combine(fake, "result.jsonl"), new string('x', 12 << 20) + "\n");
        FrogRun huge = await Frog(null, null, "new", "--gui");
        ExpectExit(0, huge);
        Assert.Contains("Nothing created", huge.Output);
    }
}
