using System.Diagnostics;
using System.Text.Json;
using Froglet.Mcp.Tests.Harness;
using Froglet.ProjectSystem;
using Xunit;

namespace Froglet.Mcp.Tests;

/// <summary>
/// The real <c>frog</c>: <c>frog new</c>'s wizard and its flags make the same project, <c>frog config</c> reads back
/// what they wrote and changes it without touching what was written by hand, and the window's JSON goes both ways.
/// No network: no dependency is added here (frog add has its own tests).
/// </summary>
public sealed class FrogProjectCreatorCliTests : IDisposable
{
    private const int Timeout = 120_000;
    private static readonly string Manifest = FletProjectManifest.DefaultFileName;

    private readonly TestFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact(Timeout = Timeout)]
    public async Task TheWizardsAnswersAndTheFlagsItPrintsMakeTheSameProject()
    {
        // name, kind (game), targets (vm, native), a window, platforms (desktop), forbid (net, ffi), license (Apache), no package.
        FrogRun wizard = await Frog(null, "marsh\ngame\n1,3\ny\ndesktop\nnet,ffi\nApache-2.0\n-\ny\n", "new", "--wizard");
        ExpectExit(0, wizard);
        string command = wizard.Output.Split('\n').Select(line => line.Trim()).First(line => line.StartsWith("frog new marsh", StringComparison.Ordinal));
        Assert.Equal("frog new marsh --kind game --targets vm,native --ui --platforms desktop --forbid net,ffi --license Apache-2.0", command);

        string[] flags = command["frog new marsh ".Length..].Split(' ');
        ExpectExit(0, await Frog("again", null, ["new", "marsh", .. flags]));

        Assert.Equal(_folder.Read($"marsh/{Manifest}"), _folder.Read($"again/marsh/{Manifest}"));
        Assert.Equal(_folder.Read("marsh/ui/app.fletx"), _folder.Read("again/marsh/ui/app.fletx"));
    }

    [Fact(Timeout = Timeout)]
    public async Task APackIsMadeByItsKindItsTemplateOrTheWizardAlike()
    {
        FrogRun created = await Frog(null, null, "new", "kit", "--kind", "pack", "--description", "Games, together", "--json");
        ExpectExit(0, created);
        using (JsonDocument made = JsonDocument.Parse(created.Output))
        {
            Assert.Equal("pack", made.RootElement.GetProperty("kind").GetString());
            Assert.Equal([Manifest, "README.md", ".gitignore"],
                made.RootElement.GetProperty("files").EnumerateArray().Select(file => file.GetString()));
            Assert.Equal("frog new kit --kind pack --description \"Games, together\"", made.RootElement.GetProperty("command").GetString());
        }
        string manifest = _folder.Read($"kit/{Manifest}");
        Assert.Contains("\npack kit {\n", manifest);
        Assert.Contains("description = \"Games, together\"", manifest);
        Assert.Contains("packages { }", manifest);
        Assert.DoesNotContain("startup", manifest);
        Assert.False(File.Exists(_folder.Full("kit/main.flet")));

        FrogRun template = await Frog("again", null, "new", "kit", "--template", "pack", "--description", "Games, together");
        ExpectExit(0, template);
        Assert.Contains("Pack 'kit' created", template.Output);
        Assert.Contains("frog add <owner.name>", template.Output);
        Assert.DoesNotContain("frog run", template.Output);
        Assert.Equal(manifest, _folder.Read($"again/kit/{Manifest}"));

        // name, kind, license, no package yet, yes.
        FrogRun wizard = await Frog("asked", "kit\npack\nMIT\n-\ny\n", "new", "--wizard");
        ExpectExit(0, wizard);
        Assert.Contains("frog new kit --kind pack", wizard.Output);
        Assert.DoesNotContain("Where does it run?", wizard.Output);
        Assert.Equal(manifest.Replace("Games, together", "A Froglet pack", StringComparison.Ordinal), _folder.Read($"asked/kit/{Manifest}"));

        // A pack named in full, as it is published: the folder takes the last part, the manifest the whole name.
        ExpectExit(0, await Frog("owned", null, "new", "ada.gamekit", "--kind", "pack"));
        Assert.Contains("\npack ada.gamekit {\n", _folder.Read($"owned/gamekit/{Manifest}"));
    }

    [Fact(Timeout = Timeout)]
    public async Task APackRefusesWhatOnlyCodeHasAndNamesItsPackagesInFull()
    {
        FrogRun window = await Frog(null, null, "new", "kit", "--kind", "pack", "--ui");
        Assert.NotEqual(0, window.ExitCode);
        Assert.Contains("a pack has no code, so no window", window.Error);
        FrogRun forbid = await Frog(null, null, "new", "kit", "--kind", "pack", "--forbid", "net");
        Assert.NotEqual(0, forbid.ExitCode);
        Assert.Contains("a pack cannot make it for its users", forbid.Error);
        FrogRun targets = await Frog(null, null, "new", "kit", "--kind", "pack", "--targets", "native");
        Assert.NotEqual(0, targets.ExitCode);
        Assert.Contains("no targets or platforms", targets.Error);
        FrogRun bare = await Frog(null, null, "new", "kit", "--kind", "pack", "--dep", "json");
        Assert.NotEqual(0, bare.ExitCode);
        Assert.Contains("owner first", bare.Error);
        Assert.False(Directory.Exists(_folder.Full("kit")));

        // frog init has no code to turn into a pack.
        Directory.CreateDirectory(_folder.Full("code"));
        File.WriteAllText(_folder.Full("code/main.flet"), "print(1);\n");
        FrogRun init = await Frog("code", null, "init", "--template", "pack");
        Assert.NotEqual(0, init.ExitCode);
        Assert.Contains("a pack has none", init.Error);
        Assert.False(File.Exists(_folder.Full($"code/{Manifest}")));
    }

    [Fact(Timeout = Timeout)]
    public async Task WhatTheFlagsSayIsWhatFrogConfigReadsBack()
    {
        FrogRun created = await Frog(null, null, "new", "pond", "--kind", "lib", "--targets", "il,native", "--forbid", "process",
            "--license", "none", "--description", "A pond \"of frogs\"", "--platforms", "windows,linux", "--json");
        ExpectExit(0, created);
        using (JsonDocument made = JsonDocument.Parse(created.Output))
            Assert.Equal("lib", made.RootElement.GetProperty("kind").GetString());

        FrogRun listed = await Frog("pond", null, "config", "list", "--json");
        ExpectExit(0, listed);
        using JsonDocument state = JsonDocument.Parse(listed.Output);
        Dictionary<string, JsonElement> values = state.RootElement.GetProperty("settings").EnumerateArray()
            .ToDictionary(setting => setting.GetProperty("id").GetString()!, setting => setting.GetProperty("value"));
        Assert.Equal("pond", values["name"].GetProperty("text").GetString());
        Assert.Equal(["il", "native"], Items(values["targets"]));
        Assert.Equal(["process"], Items(values["forbid"]));
        Assert.Equal(["windows", "linux"], Items(values["platforms"]));
        Assert.Equal("A pond \"of frogs\"", values["description"].GetProperty("text").GetString());
        Assert.False(values["license"].TryGetProperty("text", out _));
    }

    [Fact(Timeout = Timeout)]
    public async Task FrogConfigKeepsWhatWasWrittenByHand()
    {
        const string handWritten = """
            // Kept by hand: every comment here must survive frog config.
            project pond {
                version     = "0.1.0"   // the first release
                description = "A pond"

                /* Safety first. */
                forbid net   // no network, ever
            }

            """;
        _folder.Write($"pond/{Manifest}", handWritten.ReplaceLineEndings("\n"));

        ExpectExit(0, await Frog("pond", null, "config", "set", "version", "0.2.0"));
        ExpectExit(0, await Frog("pond", null, "config", "add", "forbid", "process,ffi"));
        ExpectExit(0, await Frog("pond", null, "config", "set", "license", "MIT"));
        ExpectExit(0, await Frog("pond", null, "config", "set", "app.orientation", "portrait"));

        Assert.Equal("""
            // Kept by hand: every comment here must survive frog config.
            project pond {
                version     = "0.2.0"   // the first release
                description = "A pond"
                license = "MIT"

                /* Safety first. */
                forbid net, process, ffi   // no network, ever
                app {
                    orientation = [portrait]
                }
            }

            """.ReplaceLineEndings("\n"), _folder.Read($"pond/{Manifest}"));

        ExpectExit(0, await Frog("pond", null, "config", "unset", "license"));
        ExpectExit(0, await Frog("pond", null, "config", "unset", "app.orientation"));
        ExpectExit(0, await Frog("pond", null, "config", "set", "forbid", "net"));
        ExpectExit(0, await Frog("pond", null, "config", "set", "version", "0.1.0"));
        Assert.Equal(handWritten.ReplaceLineEndings("\n"), _folder.Read($"pond/{Manifest}"));
    }

    [Fact(Timeout = Timeout)]
    public async Task NewProjectsAreProjectPadAndAnOldNameIsEditedWhereItIs()
    {
        ExpectExit(0, await Frog(null, null, "new", "pond"));
        Assert.Equal("project.pad", Manifest);
        Assert.True(File.Exists(_folder.Full("pond/project.pad")));
        Assert.False(File.Exists(_folder.Full($"pond/{FletProjectManifest.LegacyFileName}")));
        Assert.StartsWith("// project.pad: the manifest of 'pond'.", _folder.Read("pond/project.pad"));

        _folder.Write($"old/{FletProjectManifest.LegacyFileName}", "project old {\n    version = \"0.1.0\"\n}\n");
        ExpectExit(0, await Frog("old", null, "config", "set", "version", "0.2.0"));
        Assert.Equal("project old {\n    version = \"0.2.0\"\n}\n", _folder.Read($"old/{FletProjectManifest.LegacyFileName}"));
        Assert.False(File.Exists(_folder.Full("old/project.pad")));
    }

    [Fact(Timeout = Timeout)]
    public async Task ARefusedChangeWritesNothingAndSaysWhy()
    {
        ExpectExit(0, await Frog(null, null, "new", "pond"));
        string before = _folder.Read($"pond/{Manifest}");
        FrogRun refused = await Frog("pond", null, "config", "set", "targets", "vm,jvm");
        ExpectExit(1, refused);
        Assert.Contains("'jvm' is not a choice of Targets: vm, il, native, web.", refused.Error);
        FrogRun unknown = await Frog("pond", null, "config", "set", "licence", "MIT");
        ExpectExit(1, unknown);
        Assert.Contains("unknown setting 'licence'", unknown.Error);
        Assert.Equal(before, _folder.Read($"pond/{Manifest}"));
    }

    [Fact(Timeout = Timeout)]
    public async Task TheWindowsChangesAreAppliedTogetherOrNotAtAll()
    {
        ExpectExit(0, await Frog(null, null, "new", "pond"));
        string before = _folder.Read($"pond/{Manifest}");

        FrogRun bad = await Frog("pond", """
            [{"id": "license", "op": "set", "value": {"text": "BSD-3-Clause"}},
             {"id": "version", "op": "set", "value": {"text": "two"}}]
            """, "config", "apply", "--json");
        ExpectExit(1, bad);
        Assert.Equal(before, _folder.Read($"pond/{Manifest}"));

        FrogRun good = await Frog("pond", """
            {"changes": [{"id": "license", "op": "set", "value": {"text": "BSD-3-Clause"}},
                         {"id": "forbid", "op": "add", "item": "net"},
                         {"id": "targets", "op": "set", "value": {"items": ["vm", "native"]}},
                         {"id": "languages", "op": "add", "item": "toy"}]}
            """, "config", "apply", "--json");
        ExpectExit(0, good);
        using JsonDocument state = JsonDocument.Parse(good.Output);
        Assert.Equal(1, state.RootElement.GetProperty("version").GetInt32());
        string manifest = _folder.Read($"pond/{Manifest}");
        Assert.Contains("    license = \"BSD-3-Clause\"\n", manifest);
        Assert.Contains("    forbid net\n", manifest);
        Assert.Contains("    targets vm, native\n", manifest);
        Assert.True(File.Exists(_folder.Full("pond/.froglet/languages/toy/language.json")));

        // A setting this frog's compiler does not read yet (mods comes with froglet-caps-mods) is shown as unavailable
        // and refused, so that nothing writes a manifest the build would refuse.
        JsonElement mods = state.RootElement.GetProperty("settings").EnumerateArray()
            .First(setting => setting.GetProperty("id").GetString() == "mods.server");
        if (!mods.GetProperty("available").GetBoolean())
        {
            FrogRun refused = await Frog("pond", """[{"id": "mods.server", "op": "set", "value": {"text": "wasm"}}]""",
                "config", "apply", "--json");
            ExpectExit(1, refused);
            Assert.Contains("does not read 'mods' yet", refused.Error);
            Assert.Equal(manifest, _folder.Read($"pond/{Manifest}"));
        }

        FrogRun unknownField = await Frog("pond", """[{"id": "license", "op": "set", "value": {"text": "MIT"}, "run": "x"}]""",
            "config", "apply", "--json");
        ExpectExit(1, unknownField);
        Assert.Contains("unknown field \"run\"", unknownField.Error);
    }

    [Fact(Timeout = Timeout)]
    public async Task TheWindowsFormMakesWhatTheSameFlagsMake()
    {
        ExpectExit(0, await Frog("flags", null, "new", "marsh", "--kind", "game", "--targets", "vm,native", "--ui",
            "--forbid", "net", "--license", "none", "--platforms", "desktop"));
        ExpectExit(0, await Frog("form", """
            {"name": "marsh", "kind": "game", "targets": ["vm", "native"], "ui": true,
             "forbid": ["net"], "license": null, "platforms": ["desktop"]}
            """, "new", "--from-json"));
        Assert.Equal(_folder.Read($"flags/marsh/{Manifest}"), _folder.Read($"form/marsh/{Manifest}"));
        Assert.True(File.Exists(_folder.Full("form/marsh/ui/app.moss")));

        FrogRun unknown = await Frog("form", """{"name": "pond", "kind": "game", "shell": "rm"}""", "new", "--from-json");
        ExpectExit(1, unknown);
        Assert.Contains("unknown field \"shell\"", unknown.Error);
        Assert.False(Directory.Exists(_folder.Full("form/pond")));
    }

    [Fact(Timeout = Timeout)]
    public async Task ALanguagePackageProjectIsMadeWithFrogNewLanguagesTemplate()
    {
        ExpectExit(0, await Frog(null, null, "new", "toy", "--kind", "language", "--extension", ".ty"));
        Assert.Contains("\".ty\"", _folder.Read("toy/.froglet/languages/toy/language.json"));
        Assert.Contains("project toy {", _folder.Read($"toy/{Manifest}"));
    }

    [Fact(Timeout = Timeout)]
    public async Task OwnerDotNameMakesTheFolderOfItsLastPartAndGrantsAreWrittenOneByOne()
    {
        // frog new ada.weather: the package is ada.weather, its folder and its files are under the short name.
        ExpectExit(0, await Frog(null, null, "new", "ada.weather", "--kind", "lib"));
        Assert.Contains("project ada.weather {", _folder.Read($"weather/{Manifest}"));
        Assert.Contains("import ada.weather.{greet};", _folder.Read("weather/weather_test.flet"));
        ExpectExit(0, await Frog("weather", null, "test"));

        // Two grants typed as words: each capability's name starts one; the compiler reads them back.
        ExpectExit(0, await Frog("weather", null, "config", "set", "grant", "net", "api.example.org:443", "env", "HOME,", "FROG_*"));
        Assert.Contains("    capability net \"api.example.org:443\"\n    capability env HOME, \"FROG_*\"\n",
            _folder.Read($"weather/{Manifest}").ReplaceLineEndings("\n"));
        ExpectExit(0, await Frog("weather", null, "check"));
        ExpectExit(0, await Frog("weather", null, "config", "remove", "grant", "env HOME, \"FROG_*\""));
        Assert.DoesNotContain("capability env", _folder.Read($"weather/{Manifest}"));
    }

    [Fact(Timeout = Timeout)]
    public async Task WithoutANameOrATerminalFrogNewSaysHowToAnswer()
    {
        FrogRun run = await Frog(null, null, "new");
        ExpectExit(64, run);
        Assert.Contains("run frog new in a terminal to answer a few questions", run.Error);
    }

    [Fact(Timeout = Timeout)]
    public async Task GuiOpensTheProjectWindowForANewProjectAndForSettings()
    {
        // The window is not built yet: both say so, write nothing, and point at the terminal's equivalent.
        FrogRun creating = await Frog(null, null, "new", "--gui");
        ExpectExit(1, creating);
        Assert.Contains("frog new asks the same questions in the terminal", creating.Error);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_folder.Path).Where(entry => !entry.EndsWith("frog-home", StringComparison.Ordinal)));

        ExpectExit(0, await Frog(null, null, "new", "pond"));
        FrogRun editing = await Frog("pond", null, "config", "--gui");
        ExpectExit(1, editing);
        Assert.Contains("frog config edits the same settings in the terminal", editing.Error);

        FrogRun both = await Frog(null, "{}", "new", "--gui", "--from-json");
        ExpectExit(64, both);
    }

    private static string[] Items(JsonElement value) =>
        value.TryGetProperty("items", out JsonElement items) ? items.EnumerateArray().Select(item => item.GetString()!).ToArray() : [];

    private static void ExpectExit(int expected, FrogRun run) =>
        Assert.True(run.ExitCode == expected,
            $"frog {run.Arguments} exited with {run.ExitCode}, expected {expected}.\n" +
            $"--- standard output ---\n{run.Output}\n--- standard error ---\n{run.Error}");

    private sealed record FrogRun(int ExitCode, string Output, string Error)
    {
        public string Arguments { get; init; } = "";
    }

    /// <summary>frog in <paramref name="folder"/> (created if needed), <paramref name="input"/> on its standard input.</summary>
    private async Task<FrogRun> Frog(string? folder, string? input, params string[] arguments)
    {
        string directory = folder is null ? _folder.Path : _folder.Full(folder);
        Directory.CreateDirectory(directory);
        ProcessStartInfo start = new("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            WorkingDirectory = directory,
        };
        start.ArgumentList.Add(RepositoryLayout.FrogAssemblyPath);
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        start.ArgumentList.Add("--plain");
        start.Environment["FROG_HOME"] = _folder.Full("frog-home");
        start.Environment.Remove("FROG_REGISTRY");
        start.Environment.Remove("FROG_TOKEN");

        using Process frog = Process.Start(start)!;
        if (input is not null)
            await frog.StandardInput.WriteAsync(input.ReplaceLineEndings("\n"));
        frog.StandardInput.Close();
        Task<string> output = frog.StandardOutput.ReadToEndAsync();
        Task<string> error = frog.StandardError.ReadToEndAsync();
        using CancellationTokenSource deadline = new(TimeSpan.FromSeconds(60));
        try
        {
            await frog.WaitForExitAsync(deadline.Token);
        }
        catch (OperationCanceledException)
        {
            frog.Kill(entireProcessTree: true);
            throw new TimeoutException($"frog {string.Join(' ', arguments)} did not finish within 60 s.");
        }
        return new FrogRun(frog.ExitCode, (await output).Replace("\r\n", "\n"), (await error).Replace("\r\n", "\n"))
        {
            Arguments = string.Join(' ', arguments)
        };
    }
}
