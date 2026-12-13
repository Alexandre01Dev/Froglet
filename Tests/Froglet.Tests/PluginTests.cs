using System.Text;
using Froglet.Bytecode;
using Froglet.Bytecode.Serialization;
using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.StandardLibrary.Files;
using Froglet.StandardLibrary.Plugins;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// std.plugins (Docs/froglet/plugins.md): Examples/Froglet/plugins as its README runs it, then each refusal and each
/// rule of a reload on its own.
/// </summary>
public sealed class PluginTests : IDisposable
{
    private const string Contract = """
        export interface HostApi { fun log(text: String); fun playerName(): String; }
        export interface Mod { fun onEnable(api: HostApi); fun score(points: Int): Int; }
        """;

    private const string Greeter = """
        import game.api.{HostApi, Mod};
        var calls = 0;
        var label = "first";
        var notes: List<Int> = [];
        export class Greeter : Mod {
            fun onEnable(api: HostApi) { api.log("hello, " + api.playerName() + "!"); }
            fun score(points: Int): Int { calls = calls + 1; notes.add(points); return points * 2 + calls; }
        }
        export fun state(): String { return label + " ${calls} ${notes.length}"; }
        """;

    private const string HostPrelude = """
        include std.plugins as plugins;
        import game.api.{HostApi, Mod};
        class Console : HostApi {
            fun log(text: String) { print("[plugin] " + text); }
            fun playerName(): String { return "Ada"; }
        }

        """;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "froglet-plugins-" + Guid.NewGuid().ToString("N"));

    public PluginTests()
    {
        Directory.CreateDirectory(Path.Combine(_folder, "game"));
        File.WriteAllText(Path.Combine(_folder, "game", "api.flet"), Contract);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public void TheExampleGameLoadsCallsReloadsStopsAndUnloadsItsPlugins()
    {
        string example = ExampleFolder();
        foreach (string file in Directory.EnumerateFiles(example, "*.flet", SearchOption.AllDirectories))
        {
            string target = Path.Combine(_folder, Path.GetRelativePath(example, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
        foreach (string plugin in new[] { "greeter", "greeter_v2", "spinner" })
            BuildPlugin(plugin + ".flet", File.ReadAllText(Path.Combine(_folder, plugin + ".flet")), $"build/{plugin}.fletbc");

        string output = RunHost(File.ReadAllText(Path.Combine(_folder, "host.flet")));

        Assert.Equal("""
            [plugin] hello, Ada!
            score: 43
            score: 44
            version: greeter 1
            old object alive: false
            [plugin] welcome back, Ada!
            score: 213
            version: greeter 2 generation: 1
            spinner stopped: FLET5001
            greeter unloaded
            after unload: FLET3113

            """.ReplaceLineEndings("\n"), output.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void APluginCallsItsHostBackThroughTheInterfaceItWasHanded()
    {
        BuildPlugin("greeter.flet", Greeter, "greeter.fletbc");

        string output = RunHost(HostPrelude + """
            Mod mod = plugins.load<Mod>("greeter.fletbc");
            mod.onEnable(Console());
            print(mod.score(1), mod.score(1), mod is Mod);
            """);

        Assert.Equal("[plugin] hello, Ada!\n3 4 true\n", output.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void AReloadKeepsScalarGlobalsRestartsTheOthersAndMakesOldObjectsStale()
    {
        BuildPlugin("greeter.flet", Greeter, "greeter.fletbc");
        BuildPlugin("greeter2.flet", Greeter.Replace("\"first\"", "\"second\""), "greeter2.fletbc");

        string output = RunHost(HostPrelude + """
            Mod mod = plugins.load<Mod>("greeter.fletbc");
            mod.score(1); mod.score(1);
            plugins.Plugin p = plugins.of(mod);
            Any? before = p.call("state");
            print("${before}");
            p.reload("greeter2.fletbc");
            Any? after = p.call("state");
            print("${after}", p.generation(), plugins.alive(mod));
            try { mod.score(1); } catch (error: Error) { print(error.code); }
            Mod fresh = p.main();
            print(fresh.score(1), plugins.alive(fresh));
            """);

        // `label` (a String) keeps "first": the old value wins over the new initialiser; `calls` keeps 2; the list restarts.
        Assert.Equal("first 2 2\nfirst 2 0 1 false\nFLET3113\n5 true\n", output.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void AReloadThatFailsKeepsTheOldVersionRunning()
    {
        BuildPlugin("greeter.flet", Greeter, "greeter.fletbc");
        File.WriteAllText(Path.Combine(_folder, "broken.fletbc"), "not bytecode");

        string output = RunHost(HostPrelude + """
            Mod mod = plugins.load<Mod>("greeter.fletbc");
            plugins.Plugin p = plugins.of(mod);
            try { p.reload("broken.fletbc"); } catch (error: Error) { print(error.code); }
            print(mod.score(5), p.generation(), plugins.alive(mod));
            """);

        Assert.Equal("FLET3110\n11 0 true\n", output.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void APluginBuiltAgainstAnotherVersionOfTheContractIsRefusedAtLoad()
    {
        File.WriteAllText(Path.Combine(_folder, "game", "api.flet"), Contract.Replace(
            "fun score(points: Int): Int; }", "fun score(points: Int): Int; fun extra(): Int; }"));
        BuildPlugin("greeter.flet", Greeter.Replace("export fun state", "fun unused(): Int { return 0; }\nexport fun state")
            .Replace("fun score(points: Int): Int {", "fun extra(): Int { return 1; }\n    fun score(points: Int): Int {"),
            "greeter.fletbc");
        File.WriteAllText(Path.Combine(_folder, "game", "api.flet"), Contract);

        string output = RunHost(HostPrelude + """
            try { Mod mod = plugins.load<Mod>("greeter.fletbc"); }
            catch (error: Error) { print(error.code, error.message.contains("Mod.extra")); }
            """);

        Assert.Equal("FLET3111 true\n", output.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void APluginWithoutTheCapabilityOfAModuleItCallsIsRefusedAndWithItLoads()
    {
        BuildPlugin("reader.flet", """
            include std.fs as fs;
            import game.api.{HostApi, Mod};
            export class Reader : Mod {
                fun onEnable(api: HostApi) { }
                fun score(points: Int): Int {
                    if (fs.exists("nothing-here")) {
                        return 1;
                    }
                    return 0;
                }
            }
            """, "reader.fletbc");

        string output = RunHost(HostPrelude + """
            try { plugins.load<Mod>("reader.fletbc"); } catch (error: Error) { print(error.code); }
            Mod reader = plugins.load<Mod>("reader.fletbc", caps: ["fs-read:."]);
            print(reader.score(0));
            try { plugins.load<Mod>("reader.fletbc", caps: ["teleport"]); } catch (error: Error) { print(error.code); }
            """);

        Assert.Equal("FLET3112\n0\nFLET3112\n", output.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void FuelStopsAPluginThatNeverReturnsAndTheHostGoesOn()
    {
        BuildPlugin("spinner.flet", """
            import game.api.{HostApi, Mod};
            export class Spinner : Mod {
                fun onEnable(api: HostApi) { }
                fun score(points: Int): Int {
                    var total = 0;
                    while (true) {
                        total = total + points;
                    }
                    return total;
                }
            }
            """, "spinner.fletbc");

        string output = RunHost(HostPrelude + """
            Mod spinner = plugins.load<Mod>("spinner.fletbc", fuel: 5000);
            try { spinner.score(1); } catch (error: Error) { print(error.code); }
            print(plugins.of(spinner).fuelSpent() >= 5000, plugins.alive(spinner));
            """);

        Assert.Equal("FLET5001\ntrue true\n", output.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void ListsAreCopiedAndAPluginsOwnClassesCanBeMadeByName()
    {
        BuildPlugin("shop.flet", """
            import game.api.{HostApi, Mod};
            export class Shop : Mod {
                fun onEnable(api: HostApi) { }
                fun score(points: Int): Int { return points; }
            }
            export class Goblin : Mod {
                var hp: Int;
                init(hp: Int) { this.hp = hp; }
                fun onEnable(api: HostApi) { }
                fun score(points: Int): Int { return this.hp - points; }
            }
            export fun total(items: List<Int>): Int {
                var sum = 0;
                for (item in items) {
                    sum = sum + item;
                }
                items.add(99);
                return sum;
            }
            """, "shop.fletbc");

        string output = RunHost(HostPrelude + """
            plugins.Plugin p = plugins.open("shop.fletbc", main: "Shop");
            List<Int> items = [1, 2, 3];
            Any? total = p.call("total", [items]);
            print("${total}", items.length);
            Mod goblin = p.create("Goblin", [10]);
            print(goblin.score(3));
            """);

        Assert.Equal("6 3\n7\n", output.ReplaceLineEndings("\n"));
    }

    private void BuildPlugin(string file, string source, string output)
    {
        string path = Path.Combine(_folder, file);
        File.WriteAllText(path, source);
        FletHost host = Host(TextWriter.Null);
        FletCompilationResult compiled = FletCompilation.Create(source, path).Compile(host);
        Assert.True(compiled.IsSuccess, string.Join("\n", compiled.Diagnostics));
        string target = Path.Combine(_folder, output);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllBytes(target, FletBytecodeFile.Write(compiled.Module!, host));
    }

    private string RunHost(string source)
    {
        StringWriter output = new();
        FletHost host = Host(output);
        string path = Path.Combine(_folder, "host_main.flet");
        File.WriteAllText(path, source);
        FletCompilationResult compiled = FletCompilation.Create(source, path).Compile(host);
        Assert.True(compiled.IsSuccess, string.Join("\n", compiled.Diagnostics));
        using FletVirtualMachine vm = new(compiled.Module!, host);
        FletExecutionResult run = vm.Execute(new FletExecutionOptions { InstructionBudget = 10_000_000 });
        Assert.True(run.IsSuccess, run.Error?.ToString() + "\n" + output);
        return output.ToString();
    }

    // Paths resolve from the test's folder through the host's grants, never through the process's current directory,
    // which tests running in parallel would share.
    private FletHost Host(TextWriter output) => new FletHostBuilder()
        .UseGrants(FletRuntimeGrants.Create(_folder, writeFolders: [_folder], readFolders: [_folder]))
        .AddModule(new StandardFletModule(output), exposeGlobally: true)
        .AddModule(new StandardFsModule())
        .AddModule(new PluginHostModule())
        .Build();

    private static string ExampleFolder()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            string candidate = Path.Combine(directory.FullName, "Examples", "Froglet", "plugins");
            if (Directory.Exists(candidate))
                return candidate;
            directory = directory.Parent;
        }
        throw new DirectoryNotFoundException("Examples/Froglet/plugins was not found above the test's folder.");
    }
}
