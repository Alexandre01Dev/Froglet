using System.Text;
using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Packages;
using Froglet.ProjectSystem;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.StandardLibrary.Cli;
using Froglet.StandardLibrary.Files;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Packages' command-line tools (Docs/PACKAGES.md, "Command-line tools"): the commands, sandbox and tools blocks,
/// command names and what they may not shadow, the tool store and its receipts, installs that are shown before they
/// happen and run no package code, updates that ask again, and a command run within its sandbox.
/// </summary>
public sealed class FrogToolTests : IDisposable
{
    private const int Timeout = 60_000;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "frog-tools-" + Guid.NewGuid().ToString("N"));

    public FrogToolTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    // ───────────────────────────── the manifest ─────────────────────────────

    [Fact(Timeout = Timeout)]
    public Task TheCommandsBlockDeclaresCommandsInBothForms() => Run(() =>
    {
        FletPackageMetadata package = Package("""
            project alice.fmt {
                version = "1.0.0"
                capabilities net, fs, env
                commands {
                    fmt = main
                    fmt-check { function = check.run, description = "Checks the layout" }
                }
                sandbox {
                    net = ["api.example.org:443"]
                    fs = [cwd, "data"]
                    fs-read = [project]
                    env = ["NO_COLOR", "FMT_*"]
                }
            }
            """);
        Assert.Equal([("fmt", "main", null), ("fmt-check", "check.run", "Checks the layout")],
            package.Commands.Select(command => (command.Name, command.Function, command.Description)));
        Assert.Equal("check", package.Commands[1].ModulePath);
        Assert.Equal("run", package.Commands[1].FunctionName);
        Assert.Equal(["api.example.org:443"], package.Sandbox.Net);
        Assert.Equal(["cwd", "data"], package.Sandbox.Fs);
        Assert.Equal(["project"], package.Sandbox.FsRead);
        Assert.Equal(["NO_COLOR", "FMT_*"], package.Sandbox.Env);
    });

    [Theory(Timeout = Timeout)]
    [InlineData("commands { Fmt = main }", "FLET1527")]
    [InlineData("commands { frog-fmt = main }", "FLET1527")]
    [InlineData("commands { con = main }", "FLET1527")]
    [InlineData("commands { fmt = \"a b\" }", "FLET1527")]
    [InlineData("commands { fmt = main\n fmt = other }", "FLET1527")]
    [InlineData("commands { fmt { function = main, description = \"" + "a very long description, longer than the two hundred characters a command's one line may hold, which a terminal would wrap and a registry page would cut, and which is therefore refused when the manifest is read\" } }", "FLET1527")]
    [InlineData("commands { fmt = main }\nsandbox { net = [\"api.example.org:443\"] }", "FLET1528")]
    [InlineData("capabilities fs\ncommands { fmt = main }\nsandbox { fs = [\"/etc\"] }", "FLET1528")]
    [InlineData("capabilities fs\ncommands { fmt = main }\nsandbox { fs = [\"..\"] }", "FLET1528")]
    [InlineData("capabilities env\ncommands { fmt = main }\nsandbox { env = [\"A B\"] }", "FLET1528")]
    [InlineData("capabilities net\ncommands { fmt = main }\nsandbox { net = [\"not an endpoint\"] }", "FLET1528")]
    [InlineData("capabilities net\ncommands { fmt = main }\nsandbox { gpu = [\"x\"] }", "FLET1528")]
    [InlineData("capabilities fs\nsandbox { fs = [cwd] }", "FLET1528")]
    public Task MalformedCommandsAndSandboxesAreRefused(string lines, string code) => Run(() =>
    {
        FletProjectManifestResult result = FletProjectManifest.ParsePackageManifest(
            "project alice.fmt {\n    version = \"1.0.0\"\n" + lines + "\n}\n");
        Assert.False(result.IsSuccess);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == code);
    });

    [Fact(Timeout = Timeout)]
    public Task AProjectDeclaresItsToolsApartFromItsDependencies() => Run(() =>
    {
        FletPackageMetadata package = Package("project bob.app {\n    tools { alice.fmt = \"^1.4\" }\n}\n");
        Assert.Equal([("alice.fmt", "^1.4")], package.Tools.Select(tool => (tool.Name, tool.Requirement)));

        foreach (string bad in new[]
                 {
                     "tools { alice.fmt = \"^1.4\" }\n    dependencies { alice.fmt = \"^1.4\" }",
                     "tools { alice.fmt = \"git+https://example.org/a.git@v1.0.0\" }",
                     "tools { alice.fmt = \"not a range\" }",
                 })
        {
            FletProjectManifestResult result = FletProjectManifest.ParsePackageManifest("project bob.app {\n    " + bad + "\n}\n");
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "FLET1529");
        }
    });

    [Theory(Timeout = Timeout)]
    [InlineData("fmt", true)]
    [InlineData("fmt-check2", true)]
    [InlineData("a", true)]
    [InlineData("", false)]
    [InlineData("Fmt", false)]
    [InlineData("2fmt", false)]
    [InlineData("-fmt", false)]
    [InlineData("fmt-", false)]
    [InlineData("fmt--check", false)]
    [InlineData("fmt.exe", false)]
    [InlineData("fmt_check", false)]
    [InlineData("frog", false)]
    [InlineData("frog-x", false)]
    [InlineData("froglet-lsp", false)]
    [InlineData("nul", false)]
    [InlineData("lpt1", false)]
    [InlineData("abcdefghijabcdefghijabcdefghijabc", false)]
    public Task CommandNamesAreShortPortableAndNotFrogs(string name, bool valid) => Run(() =>
        Assert.Equal(valid, FletCommandNames.IsValid(name)));

    // ───────────────────────────── shadowing ─────────────────────────────

    [Fact(Timeout = Timeout)]
    public Task ANameThatHidesOrIsHiddenIsListedWithWhatItMeets() => Run(() =>
    {
        FrogToolPaths paths = new(Path.Combine(_root, "home"));
        string folder = Path.Combine(_root, "path");
        Directory.CreateDirectory(folder);
        string program = Path.Combine(folder, OperatingSystem.IsWindows() ? "lint.exe" : "lint");
        File.WriteAllText(program, "");
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        // Not a program: no execute bit on Unix, no PATHEXT extension on Windows.
        File.WriteAllText(Path.Combine(folder, OperatingSystem.IsWindows() ? "notes.txt" : "notes"), "");
        // frog's own folder is left out: a tool's launcher there is the tool itself.
        Directory.CreateDirectory(paths.Bin);
        File.WriteAllText(Path.Combine(paths.Bin, OperatingSystem.IsWindows() ? "mine.exe" : "mine"), "");

        FrogToolIndex index = new();
        index.Set("pretty", "bob.pretty", "pretty");
        FrogShadowContext context = new()
        {
            Path = string.Join(Path.PathSeparator, folder, paths.Bin, "relative/ignored"),
            PathExt = ".COM;.EXE;.BAT",
            Bin = paths.Bin,
            Index = index,
            Tool = "alice.fmt",
        };
        Assert.Equal([program], FrogCommandShadowing.Find("lint", context).Select(conflict => conflict.What));
        Assert.Equal(["the command 'pretty' of bob.pretty"], FrogCommandShadowing.Find("pretty", context).Select(conflict => conflict.What));
        Assert.Single(FrogCommandShadowing.Find("cd", context));
        Assert.Single(FrogCommandShadowing.Find("git", context));
        Assert.Single(FrogCommandShadowing.Find("frog-x", context));
        Assert.Empty(FrogCommandShadowing.Find("notes", context));
        Assert.Empty(FrogCommandShadowing.Find("mine", context));
        Assert.Empty(FrogCommandShadowing.Find("fmt", context));
        // The tool being updated keeps its own launchers.
        Assert.Empty(FrogCommandShadowing.Find("pretty", new FrogShadowContext
        {
            Path = "", Bin = paths.Bin, Index = index, Tool = "bob.pretty"
        }));
        if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
            Assert.Single(FrogCommandShadowing.Find("LINT".ToLowerInvariant(), context));
    });

    // ───────────────────────────── the store ─────────────────────────────

    [Fact(Timeout = Timeout)]
    public Task AReceiptReadsBackExactlyAndAnyDamageIsRefused() => Run(() =>
    {
        FrogToolReceipt receipt = new("alice.fmt", "^1.4.0", "1.4.2", "https://registry.example.org",
            [new FrogToolCommand("afmt", "fmt", "main", "Formats"), new FrogToolCommand("fmt-check", "fmt-check", "check.run", null)],
            ["net", "fs"], new FletCommandSandbox(["api.example.org:443"], ["cwd", "data"], [], ["NO_COLOR"]),
            new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero));
        byte[] bytes = receipt.ToBytes();
        Assert.DoesNotContain((byte)'\r', bytes);
        FrogToolReceipt? read = FrogToolReceipt.Read(bytes, out string? error);
        Assert.Null(error);
        Assert.Equal(bytes, read!.ToBytes());
        Assert.Equal(receipt.Commands, read.Commands);

        string text = Encoding.UTF8.GetString(bytes);
        foreach ((string from, string to) in new[]
                 {
                     ("\"formatVersion\": 1", "\"formatVersion\": 2"),
                     ("\"alice.fmt\"", "\"Alice.Fmt\""),
                     ("\"afmt\"", "\"frog\""),
                     ("\"check.run\"", "\"check run\""),
                     ("\"cwd\"", "\"/etc\""),
                     ("\"NO_COLOR\"", "\"NO COLOR\""),
                     ("\"1.4.2\"", "\"latest\""),
                     ("\"https://registry.example.org\"", "\"https://user:pass@registry.example.org\""),
                     ("\"net\",", "\"gpu\","),
                 })
        {
            Assert.Contains(from, text);
            Assert.Null(FrogToolReceipt.Read(Encoding.UTF8.GetBytes(text.Replace(from, to, StringComparison.Ordinal)), out string? refused));
            Assert.NotNull(refused);
        }
        Assert.Null(FrogToolReceipt.Read("[]"u8.ToArray(), out _));
        Assert.Null(FrogToolReceipt.Read("{"u8.ToArray(), out _));
    });

    [Fact(Timeout = Timeout)]
    public Task TheCommandsIndexRoundTripsAndAMalformedOneAsksForRelink() => Run(() =>
    {
        FrogToolPaths paths = new(Path.Combine(_root, "home"));
        Directory.CreateDirectory(paths.Tools);
        FrogToolIndex index = new();
        index.Set("fmt", "alice.fmt", "fmt");
        index.Set("afmt", "alice.fmt", "fmt-check");
        index.Set("lint", "bob.lint", "lint");
        index.Save(paths);
        FrogToolIndex read = FrogToolIndex.Load(paths);
        Assert.Equal(index.Entries.OrderBy(pair => pair.Key), read.Entries.OrderBy(pair => pair.Key));
        Assert.Equal(["afmt", "fmt"], read.NamesOf("alice.fmt").Order(StringComparer.Ordinal));
        read.RemoveTool("alice.fmt");
        Assert.Equal(["lint"], read.Entries.Keys);

        foreach (string bad in new[]
                 {
                     "[]", "{}", "{\"commands\": []}", "{\"commands\": {\"Fmt\": {\"tool\": \"alice.fmt\", \"command\": \"fmt\"}}}",
                     "{\"commands\": {\"fmt\": {\"tool\": \"../x\", \"command\": \"fmt\"}}}", "not json",
                 })
        {
            File.WriteAllText(paths.CommandsIndex, bad);
            FrogPackageException refused = Assert.Throws<FrogPackageException>(() => FrogToolIndex.Load(paths));
            Assert.Contains("frog tool relink", refused.Hint);
        }
    });

    [Theory(Timeout = Timeout)]
    [InlineData("../evil")]
    [InlineData("alice/../../x")]
    [InlineData("")]
    [InlineData("Alice.Fmt")]
    public Task AToolFolderIsOnlyEverAPackageName(string name) => Run(() =>
        Assert.ThrowsAny<Exception>(() => new FrogToolPaths(_root).Tool(name)));

    // ───────────────────────────── installing ─────────────────────────────

    [Fact(Timeout = Timeout)]
    public async Task AnInstallIsShownFirstAndRunsNoPackageCode()
    {
        FrogFolderRegistry registry = Registry();
        // The module does not even compile: an install that compiled or ran anything would fail.
        await Publish(registry, Tool("alice.fmt", "1.0.0", """
            export fun main(args: List<String>): Int {
                return args.length
            }
            var broken: Int = "not an int"
            """, commands: "fmt = main"));
        FrogToolPaths paths = Paths();
        RecordingLaunchers launchers = new();
        FrogToolPlan plan = await FrogToolInstaller.PrepareAsync(Request(paths, registry, "alice.fmt", "^1.0.0"));
        Assert.False(plan.NeedsConsent);
        Assert.Empty(plan.Conflicts);
        Assert.Equal(["fmt"], plan.AddedCommands.Select(command => command.Name));
        Assert.False(Directory.Exists(paths.Tool("alice.fmt")));
        Assert.False(File.Exists(paths.CommandsIndex));

        FrogToolInstaller.Commit(plan, launchers);
        Assert.Equal(["write fmt alice.fmt fmt"], launchers.Calls);
        Assert.Equal(("alice.fmt", "fmt"), FrogToolIndex.Load(paths).Entries["fmt"]);
        FrogToolReceipt receipt = FrogToolInstaller.ReadReceipt(paths, "alice.fmt")!;
        Assert.Equal("1.0.0", receipt.Version);
        Assert.Empty(receipt.Capabilities);
        string entry = FrogToolEntry.EntryFile(paths.Tool("alice.fmt"), "fmt");
        Assert.Equal("// Written by frog tool: calls the command's function with the program's arguments. Do not edit.\n" +
                     "include std.cli as __frog_cli\nimport alice.fmt.{main}\nfun __frog_command(): Int {\n" +
                     "    return main(__frog_cli.args())\n}\n", File.ReadAllText(entry));
        Assert.Empty(Directory.GetDirectories(paths.Tools, ".staging-*"));
    }

    [Fact(Timeout = Timeout)]
    public async Task ACommandWhoseFunctionCannotBeCalledIsRefusedBeforeAnythingIsInPlace()
    {
        FrogFolderRegistry registry = Registry();
        // Published by hand: frog publish would refuse it (FrogPublishRules.ValidateCommands), a registry could not.
        string folder = Tool("alice.bad", "1.0.0", "export fun main(a: Int, b: Int): Int {\n    return a + b\n}\n");
        await Assert.ThrowsAsync<FrogPackageException>(() => registry.PublishAsync(FrogArchive.Pack(folder), null));
        string text = "fun main(): Int {\n    return 0\n}\n";
        File.WriteAllText(Path.Combine(folder, "bad.flet"), text);
        await Assert.ThrowsAsync<FrogPackageException>(() => registry.PublishAsync(FrogArchive.Pack(folder), null));
        File.WriteAllText(Path.Combine(folder, "bad.flet"), "export fun main(): String {\n    return \"\"\n}\n");
        FrogPackageException refused = await Assert.ThrowsAsync<FrogPackageException>(() =>
            registry.PublishAsync(FrogArchive.Pack(folder), null));
        Assert.Contains("returns String", refused.Message);
    }

    [Fact(Timeout = Timeout)]
    public async Task CapabilitiesNeedAYesAndAnUpdateThatWantsMoreAsksAgain()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Tool("alice.env", "1.0.0", Echo, capabilities: "env", sandbox: "env = [\"HOME\"]"));
        FrogToolPaths paths = Paths();
        RecordingLaunchers launchers = new();
        FrogToolPlan install = await FrogToolInstaller.PrepareAsync(Request(paths, registry, "alice.env", "^1.0.0"));
        Assert.True(install.NeedsConsent);
        Assert.Equal(["env"], install.AddedCapabilities);
        Assert.Equal(["env HOME"], install.AddedSandbox);
        Assert.Equal([("alice.env", "1.0.0", (IReadOnlyList<string>)["env"])],
            install.PackageCapabilities.Select(entry => (entry.Name, entry.Version, entry.Capabilities)));
        FrogToolInstaller.Commit(install, launchers);
        Directory.CreateDirectory(paths.Data("alice.env"));
        File.WriteAllText(Path.Combine(paths.Data("alice.env"), "kept.txt"), "kept");

        // The same capabilities again: nothing to ask.
        await Publish(registry, Tool("alice.env", "1.0.1", Echo, capabilities: "env", sandbox: "env = [\"HOME\"]"));
        FrogToolPlan same = await FrogToolInstaller.PrepareAsync(Request(paths, registry, "alice.env", null, update: true));
        Assert.Equal("1.0.1", same.Receipt.Version);
        Assert.False(same.NeedsConsent);
        FrogToolInstaller.Commit(same, launchers);
        Assert.Equal("kept", File.ReadAllText(Path.Combine(paths.Data("alice.env"), "kept.txt")));

        // More: a capability, a sandbox entry, a command.
        await Publish(registry, Tool("alice.env", "1.1.0", Echo, capabilities: "env, fs", sandbox: "env = [\"HOME\", \"PATH\"]\n fs = [data]",
            commands: "say = main\n    say2 = main"));
        FrogToolPlan more = await FrogToolInstaller.PrepareAsync(Request(paths, registry, "alice.env", null, update: true));
        Assert.True(more.NeedsConsent);
        Assert.Equal(["fs"], more.AddedCapabilities);
        Assert.Equal(["env PATH", "fs data"], more.AddedSandbox.Order(StringComparer.Ordinal));
        Assert.Equal(["say2"], more.AddedCommands.Select(command => command.Name));
        // Declined: nothing changed.
        FrogToolInstaller.Discard(more);
        Assert.Equal("1.0.1", FrogToolInstaller.ReadReceipt(paths, "alice.env")!.Version);
        Assert.Empty(Directory.GetDirectories(paths.Tools, ".staging-*"));
    }

    [Fact(Timeout = Timeout)]
    public async Task ConflictingNamesBlockTheInstallAndARenameClearsThem()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Tool("alice.one", "1.0.0", Echo, commands: "say = main"));
        await Publish(registry, Tool("bob.two", "1.0.0", Echo, commands: "say = main\n    cd = main"));
        FrogToolPaths paths = Paths();
        RecordingLaunchers launchers = new();
        FrogToolInstaller.Commit(await FrogToolInstaller.PrepareAsync(Request(paths, registry, "alice.one", "^1.0.0")), launchers);

        FrogToolPlan clash = await FrogToolInstaller.PrepareAsync(Request(paths, registry, "bob.two", "^1.0.0"));
        Assert.Equal(["cd", "say"], clash.Conflicts.Select(conflict => conflict.Name).Order(StringComparer.Ordinal));
        Assert.Throws<FrogPackageException>(() => FrogToolInstaller.Commit(clash, launchers));
        FrogToolInstaller.Discard(clash);

        FrogToolPlan renamed = await FrogToolInstaller.PrepareAsync(Request(paths, registry, "bob.two", "^1.0.0",
            renames: new Dictionary<string, string> { ["say"] = "bsay", ["cd"] = "bcd" }));
        Assert.Empty(renamed.Conflicts);
        FrogToolInstaller.Commit(renamed, launchers);
        Assert.Equal(("bob.two", "say"), FrogToolIndex.Load(paths).Entries["bsay"]);
        Assert.Equal(("alice.one", "say"), FrogToolIndex.Load(paths).Entries["say"]);

        // An update keeps the names the person chose.
        await Publish(registry, Tool("bob.two", "1.0.1", Echo, commands: "say = main\n    cd = main"));
        FrogToolPlan update = await FrogToolInstaller.PrepareAsync(Request(paths, registry, "bob.two", null, update: true));
        Assert.Equal(["bcd", "bsay"], update.Receipt.Commands.Select(command => command.Name).Order(StringComparer.Ordinal));
        FrogToolInstaller.Discard(update);

        // Uninstalling removes this tool's launchers only.
        launchers.Calls.Clear();
        FrogToolInstaller.Uninstall(paths, "bob.two", launchers);
        Assert.Equal(["remove bcd", "remove bsay"], launchers.Calls.Order(StringComparer.Ordinal));
        Assert.Equal(["say"], FrogToolIndex.Load(paths).Entries.Keys);
        Assert.False(Directory.Exists(paths.Tool("bob.two")));
    }

    [Fact(Timeout = Timeout)]
    public async Task ALibraryATamperedArchiveAndAYoungVersionAreRefused()
    {
        FrogFolderRegistry registry = Registry();
        FrogToolPaths paths = Paths();
        await Publish(registry, Tool("alice.lib", "1.0.0", Echo, commands: null));
        FrogPackageException library = await Assert.ThrowsAsync<FrogPackageException>(() =>
            FrogToolInstaller.PrepareAsync(Request(paths, registry, "alice.lib", "^1.0.0")));
        Assert.Contains("declares no commands", library.Message);

        await Publish(registry, Tool("alice.young", "1.0.0", Echo));
        FrogToolRequest young = Request(paths, registry, "alice.young", "^1.0.0");
        await Assert.ThrowsAnyAsync<FrogPackageException>(() => FrogToolInstaller.PrepareAsync(new FrogToolRequest
        {
            Paths = young.Paths, Package = young.Package, Range = young.Range, Registry = young.Registry, Cache = young.Cache,
            Cooldown = TimeSpan.FromDays(1), Now = DateTimeOffset.UtcNow, Shadow = young.Shadow,
        }));

        await Publish(registry, Tool("alice.tampered", "1.0.0", Echo));
        string archive = Directory.GetFiles(Path.Combine(_root, "registry"), "*.zip", SearchOption.AllDirectories)
            .Single(file => file.Contains("tampered", StringComparison.Ordinal));
        byte[] bytes = File.ReadAllBytes(archive);
        bytes[^30] ^= 0x5A;
        File.WriteAllBytes(archive, bytes);
        await Assert.ThrowsAnyAsync<FrogPackageException>(() =>
            FrogToolInstaller.PrepareAsync(Request(paths, registry, "alice.tampered", "^1.0.0")));
        Assert.False(Directory.Exists(paths.Tool("alice.tampered")));
        Assert.Empty(Directory.GetDirectories(paths.Tools, ".staging-*"));
    }

    // ───────────────────────────── running ─────────────────────────────

    [Fact(Timeout = Timeout)]
    public async Task AnInstalledCommandRunsWithItsArgumentsWithinItsSandbox()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Tool("alice.env", "1.0.0", """
            include std.env as env
            export fun main(args: List<String>): Int {
                for (name in args) {
                    var value = env.get(name)
                    print(name + "=" + (value ?? "-"))
                }
                return 40 + args.length
            }
            """, capabilities: "env", sandbox: "env = [\"FROG_TOOL_TEST_OK\"]"));
        FrogToolPaths paths = Paths();
        FrogToolInstaller.Commit(await FrogToolInstaller.PrepareAsync(Request(paths, registry, "alice.env", "^1.0.0")), new RecordingLaunchers());
        FrogToolReceipt receipt = FrogToolInstaller.ReadReceipt(paths, "alice.env")!;
        string folder = paths.Tool("alice.env");
        FletRuntimeGrants grants = FletRuntimeGrants.Create(_root, env: receipt.Sandbox.Env, holder: "the tool alice.env:say");

        Environment.SetEnvironmentVariable("FROG_TOOL_TEST_OK", "yes");
        Environment.SetEnvironmentVariable("FROG_TOOL_TEST_NO", "secret");
        try
        {
            (string output, FletExecutionResult result) = RunEntry(FrogToolEntry.EntryFile(folder, "say"), grants,
                ["FROG_TOOL_TEST_OK", "FROG_TOOL_TEST_OK"]);
            Assert.True(result.IsSuccess, result.Error?.ToString());
            Assert.Equal(42L, result.Value.AsInteger());
            Assert.Equal("FROG_TOOL_TEST_OK=yes\nFROG_TOOL_TEST_OK=yes\n", output);

            (_, FletExecutionResult refused) = RunEntry(FrogToolEntry.EntryFile(folder, "say"), grants, ["FROG_TOOL_TEST_NO"]);
            Assert.False(refused.IsSuccess);
            Assert.Equal("FLET3006", refused.Error!.Code);
            Assert.Contains("the tool alice.env:say does not ask for it in its sandbox", refused.Error.Message);
        }
        finally
        {
            Environment.SetEnvironmentVariable("FROG_TOOL_TEST_OK", null);
            Environment.SetEnvironmentVariable("FROG_TOOL_TEST_NO", null);
        }
    }

    [Fact(Timeout = Timeout)]
    public Task StdCliGivesTheArgumentsStandardErrorAndInput() => Run(() =>
    {
        string file = Path.Combine(_root, "cli.flet");
        File.WriteAllText(file, """
            include std.cli as cli
            fun main(): Int {
                for (word in cli.args()) { print("[" + word + "]") }
                cli.eprint("to stderr")
                var first = cli.readLine()
                print("first=" + (first ?? "null"))
                print("rest=" + cli.readAll())
                var after = cli.readLine()
                print("after=" + (after ?? "null"))
                print(cli.isTerminal())
                print(cli.frogPath() ?? "no frog")
                return 0
            }
            """);
        StringWriter output = new();
        StringWriter error = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .AddModule(new StandardCliModule(["a b", "", "--x"], error, new StringReader("one\r\ntwo\nthree"), () => false,
                frogPath: "/opt/frog/bin/frog"))
            .Build();
        FletCompilationResult compiled = FletCompilation.Create(File.ReadAllText(file), file).Compile(host);
        Assert.True(compiled.IsSuccess, string.Join("\n", compiled.Diagnostics));
        using FletVirtualMachine machine = new(compiled.Module!, host);
        FletExecutionResult result = machine.Execute();
        Assert.True(result.IsSuccess, result.Error?.ToString());
        result = machine.InvokeFunction("main", ReadOnlySpan<FletValue>.Empty);
        Assert.True(result.IsSuccess, result.Error?.ToString());
        Assert.Equal("[a b]\n[]\n[--x]\nfirst=one\nrest=two\nthree\nafter=null\nfalse\n/opt/frog/bin/frog\n", output.ToString().ReplaceLineEndings("\n"));
        Assert.Equal("to stderr\n", error.ToString().ReplaceLineEndings("\n"));
        Assert.Null(new StandardCliModule().Info.Capability);
    });

    // ───────────────────────────── process and native tools ─────────────────────────────

    [Fact(Timeout = Timeout)]
    public async Task NoToolMayStartPrograms()
    {
        // The policy's one switch (FrogToolPolicy.ToolsMayStartPrograms); turning it on changes this test.
        Assert.False(FrogToolPolicy.ToolsMayStartPrograms);
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Tool("alice.spawn", "1.0.0", Echo, capabilities: "process"));
        FrogToolPaths paths = Paths();
        FrogPackageException refused = await Assert.ThrowsAsync<FrogPackageException>(() =>
            FrogToolInstaller.PrepareAsync(Request(paths, registry, "alice.spawn", "^1.0.0")));
        Assert.Contains("'process'", refused.Message);
        Assert.Contains("alice.spawn 1.0.0", refused.Message);
        Assert.Contains("deliberate limit", refused.Hint);
        Assert.Empty(Directory.GetDirectories(paths.Tools, ".staging-*"));
        Assert.False(Directory.Exists(paths.Tool("alice.spawn")));

        // Nor as a project's tool.
        string project = Path.Combine(_root, "spawn-app");
        Directory.CreateDirectory(project);
        FrogPackageException inProject = await Assert.ThrowsAsync<FrogPackageException>(() => FrogProjectTools.InstallAsync(new FrogProjectToolRequest
        {
            ProjectDirectory = project,
            Tool = Package("project bob.app {\n    tools { alice.spawn = \"^1.0.0\" }\n}\n").Tools[0],
            Locked = null,
            Registry = registry,
            Cache = new FrogCache(Path.Combine(_root, "cache")),
            AllowedCapabilities = FletCapabilities.All,
        }));
        Assert.Contains("'process'", inProject.Message);
        Assert.False(Directory.Exists(FrogProjectTools.Folder(project, "alice.spawn")));
    }

    [Fact(Timeout = Timeout)]
    public async Task ANativeToolIsKnownByTheFingerprintOfWhatItCanRun()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Tool("alice.native", "1.0.0", Echo, capabilities: "ffi"));
        FrogToolPaths paths = Paths();
        FrogToolPlan plan = await FrogToolInstaller.PrepareAsync(Request(paths, registry, "alice.native", "^1.0.0"));
        Assert.True(plan.IsNative);
        Assert.Matches("^sha256:[0-9a-f]{64}$", plan.Fingerprint);
        FrogToolInstaller.Commit(plan, new RecordingLaunchers());
        string folder = paths.Tool("alice.native");
        // In place, the same files: the same fingerprint (the receipt and the data folder are left out).
        Assert.Equal(plan.Fingerprint, FrogToolPolicy.Fingerprint(folder));
        Directory.CreateDirectory(paths.Data("alice.native"));
        File.WriteAllText(Path.Combine(paths.Data("alice.native"), "state.txt"), "kept");
        Assert.Equal(plan.Fingerprint, FrogToolPolicy.Fingerprint(folder));

        // A native file added or changed, a package source edited, an entry module rewritten: another fingerprint.
        string native = Path.Combine(folder, ".frog", "native");
        Directory.CreateDirectory(native);
        File.WriteAllBytes(Path.Combine(native, "libalice.so"), [1, 2, 3]);
        string withNative = FrogToolPolicy.Fingerprint(folder);
        Assert.NotEqual(plan.Fingerprint, withNative);
        Assert.Equal([(".frog/native/libalice.so", 3L)], FrogToolPolicy.NativeFiles(folder).Select(file => (file.Path, file.Size)));
        // A library shipped in a package is shown by the index that maps it; the index itself is not a library.
        string shipped = Path.Combine(FletPackageLayout.PackageDirectory(folder, "alice.native"), "native", "alice.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(shipped)!);
        File.WriteAllBytes(shipped, [9, 9, 9, 9]);
        string shippedPath = Path.GetRelativePath(folder, shipped).Replace('\\', '/');
        File.WriteAllText(Path.Combine(native, FrogNativeInstaller.IndexFileName),
            "{\"formatVersion\": 1, \"platform\": \"" + FletNativeLibrary.CurrentPlatform + "\", \"fromSource\": false, \"libraries\": [" +
            "{\"owner\": \"alice.native\", \"library\": \"alice\", \"origin\": \"shipped\", \"path\": \"" + shippedPath +
            "\", \"stamp\": \"shipped:x\", \"inputs\": \"x\"}]}");
        Assert.Equal([(".frog/native/libalice.so", 3L), (shippedPath, 4L)],
            FrogToolPolicy.NativeFiles(folder).Select(file => (file.Path, file.Size)));
        File.Delete(Path.Combine(native, FrogNativeInstaller.IndexFileName));
        File.Delete(shipped);
        File.WriteAllBytes(Path.Combine(native, "libalice.so"), [1, 2, 4]);
        Assert.NotEqual(withNative, FrogToolPolicy.Fingerprint(folder));
        string beforeSource = FrogToolPolicy.Fingerprint(folder);
        string source = Path.Combine(FletPackageLayout.PackageDirectory(folder, "alice.native"), "native.flet");
        File.AppendAllText(source, "\n");
        Assert.NotEqual(beforeSource, FrogToolPolicy.Fingerprint(folder));
        string beforeEntry = FrogToolPolicy.Fingerprint(folder);
        File.AppendAllText(FrogToolEntry.EntryFile(folder, "say"), "\n");
        Assert.NotEqual(beforeEntry, FrogToolPolicy.Fingerprint(folder));

        // A tool without ffi is not native.
        Assert.False(FrogToolPolicy.IsNative(["fs", "env"]));
    }

    [Fact(Timeout = Timeout)]
    public Task NativeConsentHoldsOnlyTheToolAndFingerprintAccepted() => Run(() =>
    {
        FrogToolPaths paths = Paths();
        string first = "sha256:" + new string('a', 64);
        string second = "sha256:" + new string('b', 64);
        FrogNativeConsent consent = FrogNativeConsent.Load(paths);
        Assert.False(consent.Holds("frogengine.pond", first));
        consent.Add("frogengine.pond", first);
        consent.Save(paths);

        FrogNativeConsent read = FrogNativeConsent.Load(paths);
        Assert.True(read.Holds("frogengine.pond", first));
        Assert.False(read.Holds("frogengine.pond", second));
        Assert.False(read.Holds("alice.other", first));
        read.Add("frogengine.pond", second);
        read.Save(paths);
        Assert.True(FrogNativeConsent.Load(paths).Holds("frogengine.pond", first));
        Assert.True(FrogNativeConsent.Load(paths).Holds("frogengine.pond", second));

        Assert.Throws<ArgumentException>(() => read.Add("frogengine.pond", "sha256:" + new string('A', 64)));
        Assert.Throws<ArgumentException>(() => read.Add("frogengine.pond", "md5:00"));
        Assert.Throws<ArgumentException>(() => read.Add("Not A Name", first));

        // A file that cannot be read is an error, never an empty "accepted".
        foreach (string broken in new[]
                 {
                     "not json", "[]", "{\"formatVersion\": 2, \"tools\": {}}", "{\"formatVersion\": 1}",
                     "{\"formatVersion\": 1, \"tools\": {\"frogengine.pond\": \"" + first + "\"}}",
                     "{\"formatVersion\": 1, \"tools\": {\"frogengine.pond\": [1]}}",
                     "{\"formatVersion\": 1, \"tools\": {\"frogengine.pond\": [\"sha256:short\"]}}",
                 })
        {
            File.WriteAllText(FrogNativeConsent.PathIn(paths), broken);
            Assert.Throws<FrogPackageException>(() => FrogNativeConsent.Load(paths));
        }
    });

    // ───────────────────────────── project tools ─────────────────────────────

    [Fact(Timeout = Timeout)]
    public Task ALockWithoutToolsKeepsItsBytesAndToolsRoundTrip() => Run(() =>
    {
        string integrity = FletDependencyLock.FormatIntegrity(new byte[32]);
        FletDependencyLock plain = new(new Dictionary<string, string> { ["a.b"] = "^1.0.0" },
            [new FletLockedLibrary("a.b", "1.0.0", integrity, null, new Dictionary<string, string>())]);
        Assert.DoesNotContain("\"tools\"", Encoding.UTF8.GetString(plain.ToBytes()));
        Assert.Contains("\"formatVersion\": 1,", Encoding.UTF8.GetString(plain.ToBytes()));
        FletDependencyLock tool = new(new Dictionary<string, string> { ["alice.fmt"] = "^1.4" },
            [new FletLockedLibrary("alice.fmt", "1.4.2", integrity, null, new Dictionary<string, string>(), ["fs"])]);
        FletDependencyLock both = plain.WithTools(new Dictionary<string, FletDependencyLock> { ["alice.fmt"] = tool });
        byte[] bytes = both.ToBytes();
        FletDependencyLock? read = FletDependencyLock.Read(bytes, out string? error);
        Assert.Null(error);
        Assert.Equal(bytes, read!.ToBytes());
        string text = Encoding.UTF8.GetString(bytes);
        // Tools need format 2, so that an older frog refuses the lock instead of installing without them; each
        // tool's own lock has no tools and stays at 1.
        Assert.StartsWith("{\n  \"formatVersion\": 2,", text);
        Assert.Contains("\"alice.fmt\": {\n      \"formatVersion\": 1,", text);
        Assert.Null(FletDependencyLock.Read(Encoding.UTF8.GetBytes(text.Replace("\"formatVersion\": 2,", "\"formatVersion\": 1,")), out error));
        Assert.Contains("format version 2", error);
        Assert.Null(FletDependencyLock.Read(Encoding.UTF8.GetBytes(text.Replace("\"formatVersion\": 2,", "\"formatVersion\": 3,")), out error));
        Assert.Contains("newer frog", error);
        Assert.Equal(["fs"], read.Tools["alice.fmt"].Find("alice.fmt")!.GrantedCapabilities);
        FletPackageMetadata declared = Package("project bob.app {\n    tools { alice.fmt = \"^1.4\" }\n}\n");
        Assert.True(read.MatchesTools(declared.Tools));
        Assert.False(plain.MatchesTools(declared.Tools));
        Assert.False(read.MatchesTools(Package("project bob.app {\n    tools { alice.fmt = \"^1.5\" }\n}\n").Tools));
    });

    [Fact(Timeout = Timeout)]
    public async Task AProjectToolIsPutInPlaceFromItsLockAndNeverResolvedAgain()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Tool("alice.fmt", "1.0.0", Echo));
        string project = Path.Combine(_root, "app");
        Directory.CreateDirectory(project);
        FletProjectDependency declared = Package("project bob.app {\n    tools { alice.fmt = \"^1.0.0\" }\n}\n").Tools[0];
        FrogProjectTool first = await FrogProjectTools.InstallAsync(new FrogProjectToolRequest
        {
            ProjectDirectory = project, Tool = declared, Registry = registry, Cache = new FrogCache(Path.Combine(_root, "cache")),
        });
        Assert.Equal("1.0.0", first.Receipt.Version);
        Assert.True(FrogProjectTools.IsReady(project, "alice.fmt", first.Lock));

        // A newer version exists; the lock still says 1.0.0, and that is what comes back.
        await Publish(registry, Tool("alice.fmt", "1.0.1", Echo));
        Directory.Delete(first.Folder, recursive: true);
        FrogProjectTool again = await FrogProjectTools.InstallAsync(new FrogProjectToolRequest
        {
            ProjectDirectory = project, Tool = declared, Locked = first.Lock, Registry = registry,
            Cache = new FrogCache(Path.Combine(_root, "cache")),
        });
        Assert.Equal("1.0.0", again.Receipt.Version);
        Assert.Equal(first.Lock.ToBytes(), again.Lock.ToBytes());
        // Ready: nothing is installed again.
        FrogProjectTool ready = await FrogProjectTools.InstallAsync(new FrogProjectToolRequest
        {
            ProjectDirectory = project, Tool = declared, Locked = first.Lock, Registry = registry,
            Cache = new FrogCache(Path.Combine(_root, "cache")),
        });
        Assert.Null(ready.Report);
        FrogProjectTools.RemoveUndeclared(project, []);
        Assert.False(Directory.Exists(first.Folder));
    }

    [Fact(Timeout = Timeout)]
    public async Task AProjectToolIsTrustedOnlyAsThisFrogInstalledItAndReinstallReplacesIt()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Tool("frogengine.pond", "0.1.0", Echo, commands: "pond = main"));
        string project = Path.Combine(_root, "pond-app");
        Directory.CreateDirectory(project);
        const string manifest = "project bob.app {\n    tools { frogengine.pond = \"^0.1.0\" }\n}\n";
        File.WriteAllText(Path.Combine(project, FletProjectManifest.DefaultFileName), manifest);
        FletProjectDependency declared = Package(manifest).Tools[0];
        FrogProjectTool done = await FrogProjectTools.InstallAsync(new FrogProjectToolRequest
        {
            ProjectDirectory = project, Tool = declared, Registry = registry, Cache = new FrogCache(Path.Combine(_root, "cache")),
        });
        FrogToolPaths paths = Paths();
        FrogProjectToolTrust trust = FrogProjectToolTrust.Load(paths);
        // In place but not recorded (a folder committed to a repository looks the same): not trusted.
        Assert.True(FrogProjectTools.IsReady(project, "frogengine.pond", done.Lock));
        Assert.False(FrogProjectTools.IsTrusted(trust, project, "frogengine.pond", done.Lock));

        trust.Record(project, "frogengine.pond", new FrogProjectToolRecord(FrogProjectTools.LockHash(done.Lock),
            FrogToolPolicy.Fingerprint(done.Folder), ["pond"]));
        trust.Save(paths);
        trust = FrogProjectToolTrust.Load(paths);
        Assert.True(FrogProjectTools.IsTrusted(trust, project, "frogengine.pond", done.Lock));
        Assert.True(FrogProjectTools.IsTrusted(trust, project + Path.DirectorySeparatorChar, "frogengine.pond", done.Lock));
        Assert.True(trust.AnyProjectAnswers("pond"));
        Assert.False(trust.AnyProjectAnswers("fmt"));

        // A changed file, another project, another lock: not trusted.
        string entry = FrogToolEntry.EntryFile(done.Folder, "pond");
        string original = File.ReadAllText(entry);
        File.AppendAllText(entry, "\nfun planted(): Int { return 1 }\n");
        Assert.False(FrogProjectTools.IsTrusted(trust, project, "frogengine.pond", done.Lock));
        Assert.False(FrogProjectTools.IsTrusted(trust, Path.Combine(_root, "elsewhere"), "frogengine.pond", done.Lock));

        // Reinstall puts back exactly what the lock says, even though the folder looked in place.
        FrogProjectTool again = await FrogProjectTools.InstallAsync(new FrogProjectToolRequest
        {
            ProjectDirectory = project, Tool = declared, Locked = done.Lock, Registry = registry,
            Cache = new FrogCache(Path.Combine(_root, "cache")), Reinstall = true,
        });
        Assert.NotNull(again.Report);
        Assert.Equal(original, File.ReadAllText(entry));
        Assert.True(FrogProjectTools.IsTrusted(trust, project, "frogengine.pond", done.Lock));

        // A project that drops the tool drops its record.
        trust.Keep(project, []);
        Assert.Null(trust.Find(project, "frogengine.pond"));
    }

    [Fact(Timeout = Timeout)]
    public Task TheTrustFileAndTheIndexShimsRoundTripAndRefuseWhatIsMalformed() => Run(() =>
    {
        FrogToolPaths paths = Paths();
        string hash = "sha256:" + new string('c', 64);
        FrogProjectToolTrust trust = new();
        string project = Path.Combine(_root, "p");
        trust.Record(project, "frogengine.pond", new FrogProjectToolRecord(hash, hash, ["pond", "pond-mcp"]));
        trust.Save(paths);
        Assert.Equal(["pond", "pond-mcp"], FrogProjectToolTrust.Load(paths).Find(project, "frogengine.pond")!.Commands);
        Assert.Throws<ArgumentException>(() => trust.Record(project, "frogengine.pond", new FrogProjectToolRecord("x", hash, [])));
        Assert.Throws<ArgumentException>(() => trust.Record(project, "frogengine.pond", new FrogProjectToolRecord(hash, hash, ["Bad Name"])));
        foreach (string broken in new[]
                 {
                     "{}", "{\"formatVersion\": 1, \"projects\": []}",
                     "{\"formatVersion\": 1, \"projects\": {\"relative/path\": {}}}",
                     "{\"formatVersion\": 1, \"projects\": {\"" + System.Text.Json.JsonEncodedText.Encode(project) + "\": {\"frogengine.pond\": {\"lock\": \"" + hash + "\"}}}}",
                 })
        {
            File.WriteAllText(FrogProjectToolTrust.PathIn(paths), broken);
            Assert.Throws<FrogPackageException>(() => FrogProjectToolTrust.Load(paths));
        }

        // The index: shims written only when there are some, read back, refused when malformed.
        FrogToolIndex index = new();
        index.Set("fmt", "alice.fmt", "fmt");
        index.Save(paths);
        Assert.DoesNotContain("shims", File.ReadAllText(paths.CommandsIndex));
        index.AddShim("pond");
        index.Save(paths);
        FrogToolIndex read = FrogToolIndex.Load(paths);
        Assert.True(read.Has("pond") && read.Has("fmt") && !read.Has("other"));
        Assert.Equal(["pond"], read.Shims);
        Assert.Throws<ArgumentException>(() => read.AddShim("frog"));
        File.WriteAllText(paths.CommandsIndex, "{\"commands\": {}, \"shims\": [\"Bad\"]}");
        Assert.Throws<FrogPackageException>(() => FrogToolIndex.Load(paths));
        File.WriteAllText(paths.CommandsIndex, "{\"commands\": {}, \"shims\": \"pond\"}");
        Assert.Throws<FrogPackageException>(() => FrogToolIndex.Load(paths));
    });

    [Fact(Timeout = Timeout)]
    public async Task UninstallAndRelinkKeepTheLaunchersProjectsStillUse()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Tool("frogengine.pond", "0.1.0", Echo, commands: "pond = main"));
        FrogToolPaths paths = Paths();
        RecordingLaunchers launchers = new();
        FrogToolInstaller.Commit(await FrogToolInstaller.PrepareAsync(Request(paths, registry, "frogengine.pond", "^0.1.0")), launchers);
        FrogToolIndex index = FrogToolIndex.Load(paths);
        index.AddShim("pond");
        index.AddShim("gone");
        index.Save(paths);

        launchers.Calls.Clear();
        FrogToolInstaller.Relink(paths, launchers, keepShim: name => name == "pond");
        Assert.Contains("remove gone", launchers.Calls);
        Assert.Contains("write pond  pond", launchers.Calls);
        Assert.Equal(["pond"], FrogToolIndex.Load(paths).Shims);

        // The installed pond goes; its launcher stays for the projects that declare pond.
        launchers.Calls.Clear();
        FrogToolInstaller.Uninstall(paths, "frogengine.pond", launchers);
        Assert.DoesNotContain("remove pond", launchers.Calls);
        FrogToolIndex after = FrogToolIndex.Load(paths);
        Assert.True(after.Has("pond"));
        Assert.False(after.Entries.ContainsKey("pond"));
    }

    [Fact(Timeout = Timeout)]
    public async Task TheRegistryIndexRecordsCommandsAndSandbox()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Tool("alice.env", "1.0.0", Echo, capabilities: "env", sandbox: "env = [\"HOME\"]"));
        FrogPublishedVersion version = (await registry.GetIndexAsync("alice.env"))!.Versions.Single();
        Assert.Equal([new FrogPublishedCommand("say", null)], version.Commands);
        Assert.Equal(["HOME"], version.Sandbox!["env"]);
        FrogSearchHit hit = (await registry.SearchAsync("env")).Single();
        Assert.Equal(["say"], hit.Commands);
    }

    [Fact(Timeout = Timeout)]
    public async Task AShortNameStandsForTheOnePackageOfTheRegistryWithThatName()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Tool("frogengine.hyla", "0.1.0", Echo, commands: "hyla = main"));
        // A command of the same name, or a name that only starts the same, is not the package.
        await Publish(registry, Tool("mallory.lint", "1.0.0", Echo, commands: "hyla = main"));
        await Publish(registry, Tool("alice.hylax", "1.0.0", Echo, commands: "hylax = main"));

        FrogToolNameMatch one = FrogToolNames.FromRegistry("hyla", await registry.SearchAsync("hyla"));
        Assert.Equal("frogengine.hyla", one.Package);
        Assert.Null(one.Refusal);

        FrogToolNameMatch none = FrogToolNames.FromRegistry("pond", await registry.SearchAsync("pond"));
        Assert.Null(none.Package);
        Assert.Contains("<owner>.pond", none.Refusal);

        // Two owners: a short name never picks; both are named.
        await Publish(registry, Tool("carol.hyla", "1.0.0", Echo, commands: "chyla = main"));
        FrogToolNameMatch two = FrogToolNames.FromRegistry("hyla", await registry.SearchAsync("hyla"));
        Assert.Null(two.Package);
        Assert.Equal(["carol.hyla", "frogengine.hyla"], two.Candidates);
        Assert.Contains("carol.hyla, frogengine.hyla", two.Refusal);
    }

    [Fact]
    public void AShortNameIsNeverAnOwnerNorACommandAndAFullSearchStandsForNone()
    {
        static FrogSearchHit Hit(string name, params string[] commands) => new(name, "1.0.0", null, null, 1, Commands: commands);

        // The search may answer a package by its owner, its command or an old name: only owner.<short> counts.
        FrogToolNameMatch one = FrogToolNames.FromRegistry("hyla",
            [Hit("hyla.tools", "hyla"), Hit("mallory.lint", "hyla"), Hit("hyla"), Hit("frogengine.hyla", "hyla")]);
        Assert.Equal("frogengine.hyla", one.Package);

        // A full answer may have left the real one out: fifty names that start with hyla push it past the cut.
        List<FrogSearchHit> crowd = [.. Enumerable.Range(0, FrogToolNames.SearchLimit - 1).Select(i => Hit($"m{i}.hylax"))];
        crowd.Add(Hit("aa.hyla"));
        FrogToolNameMatch full = FrogToolNames.FromRegistry("hyla", crowd);
        Assert.Null(full.Package);
        Assert.Contains("<owner>.hyla", full.Refusal);
    }

    [Theory(Timeout = Timeout)]
    [InlineData("hyla", true, true)]
    [InlineData("hyla@^0.1", true, true)]
    [InlineData("frogengine.hyla", false, false)]
    [InlineData("frogengine.hyla@^0.1", false, false)]
    [InlineData("Hyla", true, false)]
    [InlineData("hyla-x", true, false)]
    [InlineData("2hyla", true, false)]
    [InlineData("_hyla", true, false)]
    [InlineData("../hyla", false, false)]
    public Task ShortNamesAreOnlyAPackageNamesOwnPart(string spec, bool isShort, bool valid) => Run(() =>
    {
        Assert.Equal(isShort, FrogToolNames.IsShort(spec));
        string name = spec.Split('@')[0];
        Assert.Equal(valid, FrogToolNames.IsShort(spec) && FrogToolNames.IsValidShort(name));
    });

    [Fact(Timeout = Timeout)]
    public async Task AnInstalledToolIsFoundByItsShortNameThenByItsCommand()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Tool("frogengine.pond", "0.1.0", Echo, commands: "pond = main\n        pond-view = main"));
        await Publish(registry, Tool("alice.fmt", "1.0.0", Echo, commands: "afmt = main"));
        FrogToolPaths paths = Paths();
        RecordingLaunchers launchers = new();
        FrogToolInstaller.Commit(await FrogToolInstaller.PrepareAsync(Request(paths, registry, "frogengine.pond", "^0.1.0")), launchers);
        FrogToolInstaller.Commit(await FrogToolInstaller.PrepareAsync(Request(paths, registry, "alice.fmt", "^1.0.0")), launchers);
        FrogToolReceipt[] installed = FrogToolInstaller.Installed(paths).ToArray();

        Assert.Equal("frogengine.pond", FrogToolNames.Installed("pond", installed).Package);
        Assert.Equal("alice.fmt", FrogToolNames.Installed("fmt", installed).Package);
        Assert.Equal("alice.fmt", FrogToolNames.Installed("afmt", installed).Package);
        Assert.Equal("frogengine.pond", FrogToolNames.Installed("pond-view", installed).Package);
        Assert.Null(FrogToolNames.Installed("hyla", installed).Package);
        // An old name without owner, installed as it is, is named by itself before any owner's package.
        FrogToolReceipt old = installed.Single(receipt => receipt.Package == "alice.fmt") with { Package = "fmt" };
        Assert.Equal("fmt", FrogToolNames.Installed("fmt", [.. installed, old]).Package);

        // frog x: the tools with that command, and the command itself.
        FrogToolReceipt pond = FrogToolNames.WithCommand("pond-view", installed).Single();
        Assert.Equal("frogengine.pond", pond.Package);
        Assert.Equal("pond-view", FrogToolNames.CommandOf(pond, "pond-view")!.Command);
        Assert.Empty(FrogToolNames.WithCommand("hyla", installed));
    }

    [Fact]
    public void AToolDeclaresTheEnvelopeOfItsJsonErrors()
    {
        FletPackageMetadata metadata = Package(
            "project alice.pond {\n    commands { pond = main }\n    json-errors { pond = 1, kind = \"pond-error\", negative = -2 }\n}\n");
        Assert.Equal([new FletJsonErrorField("pond", "1", true), new FletJsonErrorField("kind", "pond-error", false),
            new FletJsonErrorField("negative", "-2", true)], metadata.JsonErrors);
        Assert.Empty(Package("project alice.fmt {\n    commands { fmt = main }\n}\n").JsonErrors);

        foreach (string bad in new[]
                 {
                     "json-errors { error = 1 }", "json-errors { message = 1 }", "json-errors { command = 1 }",
                     "json-errors { pond = 1.5 }", "json-errors { pond = yes }",
                     "json-errors { pond = 1, pond = 2 }", "json-errors { pond = \"" + new string('x', 101) + "\" }",
                     "json-errors { a = 1, b = 1, c = 1, d = 1, e = 1, f = 1, g = 1, h = 1, i = 1 }",
                 })
        {
            FletProjectManifestResult result = FletProjectManifest.ParsePackageManifest(
                "project alice.pond {\n    commands { pond = main }\n    " + bad + "\n}\n");
            Assert.True(result.Diagnostics.Any(diagnostic => diagnostic.Code == "FLET1527"), bad + " => " + string.Join("; ", result.Diagnostics.Select(d => d.Code + " " + d.Message)));
        }
        FletProjectManifestResult noCommands = FletProjectManifest.ParsePackageManifest("project alice.pond {\n    json-errors { pond = 1 }\n}\n");
        Assert.Contains(noCommands.Diagnostics, diagnostic => diagnostic.Code == "FLET1527");
        Assert.Null(FletJsonErrorField.NameRefusal("pond_v-2"));
        Assert.NotNull(FletJsonErrorField.NameRefusal("1x"));
        Assert.NotNull(FletJsonErrorField.NameRefusal("_x"));
        Assert.NotNull(FletJsonErrorField.NameRefusal(new string('a', 33)));
        Assert.NotNull(FletJsonErrorField.ValueRefusal("12345678901234567890", quoted: false));
        Assert.NotNull(FletJsonErrorField.ValueRefusal("a\nb", quoted: true));
    }

    [Fact(Timeout = Timeout)]
    public async Task EachWayAnUpdateReachesFurtherAsksAgainOnItsOwn()
    {
        FrogFolderRegistry registry = Registry();
        // A capability without a sandbox entry is asked about at install.
        await Publish(registry, Tool("alice.bare", "1.0.0", Echo, capabilities: "env"));
        FrogToolPaths paths = Paths();
        FrogToolPlan bare = await FrogToolInstaller.PrepareAsync(Request(paths, registry, "alice.bare", "^1.0.0"));
        Assert.True(bare.NeedsConsent);
        FrogToolInstaller.Discard(bare);

        await Publish(registry, Tool("alice.env", "1.0.0", Echo, capabilities: "env", sandbox: "env = [\"HOME\"]"));
        RecordingLaunchers launchers = new();
        FrogToolInstaller.Commit(await FrogToolInstaller.PrepareAsync(Request(paths, registry, "alice.env", "^1.0.0")), launchers);

        async Task<FrogToolPlan> Update(string version, string capabilities, string sandbox, string commands)
        {
            await Publish(registry, Tool("alice.env", version, Echo, capabilities: capabilities, sandbox: sandbox, commands: commands));
            return await FrogToolInstaller.PrepareAsync(Request(paths, registry, "alice.env", null, update: true));
        }

        // Only a command.
        FrogToolPlan command = await Update("1.1.0", "env", "env = [\"HOME\"]", "say = main\n    say2 = main");
        Assert.True(command.NeedsConsent);
        Assert.Empty(command.AddedCapabilities);
        Assert.Empty(command.AddedSandbox);
        Assert.Equal(["say2"], command.AddedCommands.Select(added => added.Name));
        Assert.Empty(command.RemovedCommands);
        FrogToolInstaller.Discard(command);
        // Only a sandbox entry.
        FrogToolPlan sandbox = await Update("1.2.0", "env", "env = [\"HOME\", \"PATH\"]", "say = main");
        Assert.True(sandbox.NeedsConsent);
        Assert.Empty(sandbox.AddedCapabilities);
        Assert.Empty(sandbox.AddedCommands);
        FrogToolInstaller.Discard(sandbox);
        // Only a capability.
        FrogToolPlan capability = await Update("1.3.0", "env, net", "env = [\"HOME\"]", "say = main");
        Assert.True(capability.NeedsConsent);
        Assert.Equal(["net"], capability.AddedCapabilities);
        Assert.Empty(capability.AddedSandbox);
        Assert.Empty(capability.AddedCommands);
        FrogToolInstaller.Discard(capability);
        // A command renamed: one added, one removed.
        FrogToolPlan renamed = await Update("1.4.0", "env", "env = [\"HOME\"]", "talk = main");
        Assert.True(renamed.NeedsConsent);
        Assert.Equal(["talk"], renamed.AddedCommands.Select(added => added.Name));
        Assert.Equal(["say"], renamed.RemovedCommands.Select(removed => removed.Name));
        FrogToolInstaller.Discard(renamed);
    }

    [Fact(Timeout = Timeout)]
    public Task TheTrustAndConsentFilesTakeOnlyWellFormedHashesNamesAndProjects() => Run(() =>
    {
        string good = "sha256:" + new string('a', 64);
        string[] bad =
        [
            "sha256:" + new string('g', 64), "sha256:g" + new string('a', 63), "sha256:" + new string('A', 64),
            "sha512:" + new string('a', 64), "sha256:" + new string('a', 63), good + "a",
        ];
        FrogNativeConsent consent = new();
        FrogProjectToolTrust trust = new();
        string project = Path.Combine(_root, "p");
        foreach (string hash in bad)
        {
            Assert.Throws<ArgumentException>(() => consent.Add("alice.native", hash));
            Assert.Throws<ArgumentException>(() => trust.Record(project, "alice.fmt", new FrogProjectToolRecord(hash, good, ["fmt"])));
            Assert.Throws<ArgumentException>(() => trust.Record(project, "alice.fmt", new FrogProjectToolRecord(good, hash, ["fmt"])));
        }
        Assert.Throws<ArgumentException>(() => consent.Add("Not A Name", good));
        Assert.Throws<ArgumentException>(() => trust.Record(project, "Not A Name", new FrogProjectToolRecord(good, good, ["fmt"])));
        // One bad command among good ones is enough.
        Assert.Throws<ArgumentException>(() => trust.Record(project, "alice.fmt", new FrogProjectToolRecord(good, good, ["fmt", "Bad Name"])));
        Assert.Empty(trust.Projects);

        // A project folder is one key, the case of its letters ignored where the file system ignores it.
        trust.Record(project, "alice.fmt", new FrogProjectToolRecord(good, good, ["fmt"]));
        trust.Record(project, "alice.lint", new FrogProjectToolRecord(good, good, ["lint"]));
        Assert.Equal(OperatingSystem.IsWindows(), trust.Find(project.ToUpperInvariant(), "alice.fmt") is not null);
        // Forgetting a tool keeps the others; forgetting them all forgets the project.
        trust.Keep(project, ["alice.lint"]);
        Assert.Null(trust.Find(project, "alice.fmt"));
        Assert.NotNull(trust.Find(project, "alice.lint"));
        trust.Keep(Path.Combine(_root, "never-recorded"), []);
        trust.Keep(project, []);
        Assert.Empty(trust.Projects);

        // A name answers when any project that still exists declares it, not only when all do.
        string first = Path.Combine(_root, "first");
        string second = Path.Combine(_root, "second");
        string gone = Path.Combine(_root, "gone");
        foreach (string folder in new[] { first, second })
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, FletProjectManifest.DefaultFileName), "project bob.app {\n}\n");
        }
        trust.Record(first, "alice.fmt", new FrogProjectToolRecord(good, good, ["fmt"]));
        trust.Record(first, "alice.lint", new FrogProjectToolRecord(good, good, ["lint"]));
        trust.Record(second, "alice.other", new FrogProjectToolRecord(good, good, ["other"]));
        trust.Record(gone, "alice.ghost", new FrogProjectToolRecord(good, good, ["ghost"]));
        Assert.True(trust.AnyProjectAnswers("fmt"));
        Assert.True(trust.AnyProjectAnswers("lint"));
        Assert.True(trust.AnyProjectAnswers("other"));
        Assert.False(trust.AnyProjectAnswers("ghost"));

        // A command list holding anything but strings is malformed.
        FrogToolPaths paths = Paths();
        Directory.CreateDirectory(paths.Tools);
        File.WriteAllText(FrogProjectToolTrust.PathIn(paths),
            "{\"formatVersion\": 1, \"projects\": {\"" + System.Text.Json.JsonEncodedText.Encode(first) + "\": {\"alice.fmt\": " +
            "{\"lock\": \"" + good + "\", \"fingerprint\": \"" + good + "\", \"commands\": [\"fmt\", 1]}}}}");
        Assert.Throws<FrogPackageException>(() => FrogProjectToolTrust.Load(paths));
        File.WriteAllText(paths.CommandsIndex, "{\"commands\": {}, \"shims\": [\"pond\", 1]}");
        Assert.Throws<FrogPackageException>(() => FrogToolIndex.Load(paths));
    });

    [Fact(Timeout = Timeout)]
    public Task TheFingerprintCoversTheManifestTheLockAndEveryFilesName() => Run(() =>
    {
        string folder = Path.Combine(_root, "tool");
        Directory.CreateDirectory(Path.Combine(folder, "commands"));
        File.WriteAllText(Path.Combine(folder, FletProjectManifest.DefaultFileName), "project a {\n}\n");
        File.WriteAllText(Path.Combine(folder, FletPackageLayout.LockFileName), "{}");
        File.WriteAllText(Path.Combine(folder, "commands", "a.flet"), "x");
        File.WriteAllText(Path.Combine(folder, "commands", "b.flet"), "y");
        string start = FrogToolPolicy.Fingerprint(folder);
        Assert.Equal(start, FrogToolPolicy.Fingerprint(folder));

        File.WriteAllText(Path.Combine(folder, FletProjectManifest.DefaultFileName), "project b {\n}\n");
        string manifest = FrogToolPolicy.Fingerprint(folder);
        Assert.NotEqual(start, manifest);
        File.WriteAllText(Path.Combine(folder, FletPackageLayout.LockFileName), "{ }");
        string lockChanged = FrogToolPolicy.Fingerprint(folder);
        Assert.NotEqual(manifest, lockChanged);
        // The same contents under other names: another fingerprint.
        File.Move(Path.Combine(folder, "commands", "b.flet"), Path.Combine(folder, "commands", "c.flet"));
        string renamed = FrogToolPolicy.Fingerprint(folder);
        Assert.NotEqual(lockChanged, renamed);
        // Contents moved from one name to the next (the names and the bytes alone are the same): another fingerprint.
        File.WriteAllText(Path.Combine(folder, "commands", "a.flet"), "xy");
        File.WriteAllText(Path.Combine(folder, "commands", "c.flet"), "");
        string shifted = FrogToolPolicy.Fingerprint(folder);
        File.WriteAllText(Path.Combine(folder, "commands", "a.flet"), "x");
        File.WriteAllText(Path.Combine(folder, "commands", "c.flet"), "y");
        Assert.Equal(renamed, FrogToolPolicy.Fingerprint(folder));
        Assert.NotEqual(renamed, shifted);
    });

    [Fact(Timeout = Timeout)]
    public async Task AProjectToolWithoutItsReceiptIsNotReadyAndAReinstallKeepsItsDataOnly()
    {
        FrogFolderRegistry registry = Registry();
        await Publish(registry, Tool("alice.fmt", "1.0.0", Echo, commands: "fmt = main"));
        string project = Path.Combine(_root, "app");
        Directory.CreateDirectory(project);
        FletProjectDependency declared = Package("project bob.app {\n    tools { alice.fmt = \"^1.0.0\" }\n}\n").Tools[0];
        FrogProjectToolRequest Request(FletDependencyLock? locked, bool reinstall) => new()
        {
            ProjectDirectory = project, Tool = declared, Locked = locked, Registry = registry,
            Cache = new FrogCache(Path.Combine(_root, "cache")), Reinstall = reinstall,
        };
        FrogProjectTool done = await FrogProjectTools.InstallAsync(Request(null, false));
        Assert.Throws<FrogPackageException>(() => FrogProjectTools.Folder(project, "Not A Name"));

        string data = Path.Combine(done.Folder, "data");
        Directory.CreateDirectory(data);
        File.WriteAllText(Path.Combine(data, "kept.txt"), "kept");
        File.WriteAllText(Path.Combine(done.Folder, "planted.txt"), "planted");
        FrogProjectTool again = await FrogProjectTools.InstallAsync(Request(done.Lock, true));
        Assert.NotNull(again.Report);
        Assert.Equal("kept", File.ReadAllText(Path.Combine(data, "kept.txt")));
        Assert.False(File.Exists(Path.Combine(done.Folder, "planted.txt")));
        string tools = Path.GetDirectoryName(done.Folder)!;
        Assert.Equal([done.Folder], Directory.GetDirectories(tools));

        File.Delete(Path.Combine(done.Folder, FrogToolReceipt.FileName));
        Assert.False(FrogProjectTools.IsReady(project, "alice.fmt", done.Lock));
        Assert.Null(FrogProjectTools.ReadReceipt(project, "alice.fmt"));
    }

    // ───────────────────────────── helpers ─────────────────────────────

    private const string Echo = "export fun main(args: List<String>): Int {\n    return args.length\n}\n";

    private static Task Run(Action body) => Task.Run(body);

    private static FletPackageMetadata Package(string text)
    {
        FletProjectManifestResult result = FletProjectManifest.ParsePackageManifest(text);
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics.Select(diagnostic => diagnostic.Code + " " + diagnostic.Message)));
        return result.Manifest!.Package;
    }

    private FrogFolderRegistry Registry() => new(Path.Combine(_root, "registry"));

    private FrogToolPaths Paths() => new(Path.Combine(_root, "home"));

    private FrogToolRequest Request(FrogToolPaths paths, IFrogRegistry registry, string package, string? range, bool update = false,
        IReadOnlyDictionary<string, string>? renames = null) => new()
    {
        Paths = paths,
        Package = package,
        Range = range,
        Update = update,
        Registry = registry,
        Cache = new FrogCache(Path.Combine(_root, "cache")),
        Renames = renames ?? new Dictionary<string, string>(),
        // A search path of its own, so the machine's programs never decide a test.
        Shadow = (index, tool) => new FrogShadowContext { Path = "", Bin = paths.Bin, Index = index, Tool = tool },
    };

    /// <summary>A package with commands (by default one, <c>say</c>, calling <c>main</c>), its module the source.</summary>
    private string Tool(string name, string version, string source, string? capabilities = null, string? sandbox = null,
        string? commands = "say = main")
    {
        string directory = Path.Combine(_root, "packages", name + "-" + version);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, FletProjectManifest.DefaultFileName),
            $"project {name} {{\n    version = \"{version}\"\n    froglet = \"0.1\"\n    license = \"MIT\"\n    include std\n" +
            (capabilities is null ? "" : $"    capabilities {capabilities}\n") +
            (commands is null ? "" : $"    commands {{\n    {commands}\n    }}\n") +
            (sandbox is null ? "" : $"    sandbox {{\n    {sandbox}\n    }}\n") +
            "}\n");
        File.WriteAllText(Path.Combine(directory, FletPackageNaming.ShortName(name) + ".flet"), source);
        return directory;
    }

    private static Task<FrogPublishedVersion> Publish(FrogFolderRegistry registry, string directory) =>
        registry.PublishAsync(FrogArchive.Pack(directory), null);

    /// <summary>Compiles a command's entry module in its tool's folder and calls it, as frog tool exec does.</summary>
    private static (string Output, FletExecutionResult Result) RunEntry(string entry, FletRuntimeGrants grants, IReadOnlyList<string> arguments)
    {
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .UseGrants(grants)
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .AddModule(new StandardEnvModule())
            .AddModule(new StandardFsModule())
            .AddModule(new StandardCliModule(arguments, TextWriter.Null, TextReader.Null, () => false))
            .Build();
        FletCompilationResult compiled = FletCompilation.Create(File.ReadAllText(entry), entry).Compile(host);
        Assert.True(compiled.IsSuccess, string.Join("\n", compiled.Diagnostics));
        using FletVirtualMachine machine = new(compiled.Module!, host);
        FletExecutionResult result = machine.Execute();
        if (result.IsSuccess)
            result = machine.InvokeFunction(FrogToolEntry.FunctionName, ReadOnlySpan<FletValue>.Empty);
        return (output.ToString().ReplaceLineEndings("\n"), result);
    }

    /// <summary>Launchers as calls, in order: the store decides which, the host how.</summary>
    private sealed class RecordingLaunchers : IFrogLauncherWriter
    {
        public List<string> Calls { get; } = [];

        public void Write(FrogToolPaths paths, string name, string tool, string command) => Calls.Add($"write {name} {tool} {command}");

        public void Remove(FrogToolPaths paths, string name) => Calls.Add($"remove {name}");
    }
}
