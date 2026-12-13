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
/// std.store (Docs/froglet/store.md): Examples/Froglet/store as its header runs it, then the syntax, the policy, the
/// migration hook and the values a reload carries, each on its own.
/// </summary>
public sealed class StoreTests : IDisposable
{
    private const string Contract = """
        export interface Thing { fun show(): String; }
        """;

    private const string HostPrelude = """
        include std.plugins as plugins;
        include std.store as store;
        import game.api.{Thing};
        fun show(p: plugins.Plugin) {
            for (line in p.report()) {
                print(line);
            }
        }

        """;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "froglet-store-" + Guid.NewGuid().ToString("N"));

    public StoreTests()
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
    public void TheExampleGameKeepsItsPlayersStateAcrossReloadsUnderItsPolicy()
    {
        string example = ExampleFolder();
        foreach (string file in Directory.EnumerateFiles(example, "*.flet", SearchOption.AllDirectories))
        {
            string target = Path.Combine(_folder, Path.GetRelativePath(example, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
        foreach (string plugin in new[] { "player_v1", "player_v2", "player_v3" })
            BuildPlugin(plugin + ".flet", File.ReadAllText(Path.Combine(_folder, plugin + ".flet")), $"build/{plugin}.fletbc");

        string output = RunHost(File.ReadAllText(Path.Combine(_folder, "host.flet")));

        Assert.Equal("""
            Ada has 15 coins
            Ada has 30 coins
            reload 2:
              converted coins (Int -> Float)
              kept name
              added level
              dropped bonus (Int)
            Ada has 45 coins at level 1
            reload 3 refused: FLET3116
            Ada has 60 coins at level 1
            reload 3:
              kept coins
              kept name
              migrated level
            Ada has 80 coins, rank level 1

            """.ReplaceLineEndings("\n"), output.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void StoreIsStillAnOrdinaryNameAndAStoreFieldNeedsItsTypeAndValue()
    {
        Assert.Equal("3\n", RunHost("var store = 3;\nprint(store);\n").ReplaceLineEndings("\n"));

        string path = Path.Combine(_folder, "bad.flet");
        FletCompilationResult compiled = FletCompilation.Create("store var count = 1;\n", path).Compile(Host(TextWriter.Null));
        Assert.False(compiled.IsSuccess);
        Assert.Contains(compiled.Diagnostics, diagnostic => diagnostic.Code == "FLET1945");
    }

    [Fact]
    public void ARemovedFieldIsDroppedByDefaultRefusedOnRequestAndAcceptedByAHook()
    {
        BuildPlugin("v1.flet", Plugin("store var gold: Int = 7;\nstore var gems: Int = 2;", "\"${gold} ${gems}\""), "v1.fletbc");
        BuildPlugin("v2.flet", Plugin("store var gold: Int = 0;", "\"${gold}\""), "v2.fletbc");

        string output = RunHost(HostPrelude + """
            Thing loose = plugins.load<Thing>("v1.fletbc");
            plugins.of(loose).reload("v2.fletbc");
            show(plugins.of(loose));
            Thing looseNext = plugins.of(loose).main();
            print(looseNext.show());

            Thing strict = plugins.load<Thing>("v1.fletbc", removed: store.OnRemoved.refuse);
            plugins.Plugin p = plugins.of(strict);
            try { p.reload("v2.fletbc"); } catch (error: Error) { print(error.code, p.generation()); }
            p.onReload(fun(change: store.Change): Void {
                print("conflicts:", change.conflicts.length, change.conflicts[0]);
                change.set("gold", (change.value("gold") as Int) + (change.value("gems") as Int) * 10);
                change.accept("gems");
            });
            p.reload("v2.fletbc");
            show(p);
            Thing strictNext = p.main();
            print(strictNext.show());
            """);

        Assert.Equal("""
            kept gold
            dropped gems (Int)
            7
            FLET3116 0
            conflicts: 1 removed gems (Int)
            migrated gold
            dropped gems (Int)
            27

            """.ReplaceLineEndings("\n"), output.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void ARetypedFieldIsResetByDefaultAndWideningKeepsTheValue()
    {
        BuildPlugin("v1.flet", Plugin("store var hp: String = \"ten\";\nstore var speed: Int = 3;\nstore var tag: String = \"x\";",
            "hp + \" ${speed} \" + tag"), "v1.fletbc");
        BuildPlugin("v2.flet", Plugin("store var hp: Int = 10;\nstore var speed: Float = 0.5;\nstore var tag: String? = null;",
            "\"${hp} ${speed} ${tag}\""), "v2.fletbc");

        string output = RunHost(HostPrelude + """
            Thing thing = plugins.load<Thing>("v1.fletbc");
            plugins.of(thing).reload("v2.fletbc");
            show(plugins.of(thing));
            Thing next = plugins.of(thing).main();
            print(next.show());
            """);

        Assert.Equal("""
            reset hp (String -> Int)
            converted speed (Int -> Float)
            converted tag (String -> String?)
            10 3 x

            """.ReplaceLineEndings("\n"), output.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void ListsMapsRecordsAndEnumsCarryAndAnObjectStartsOver()
    {
        const string declarations = """
            record Spot { x: Int, y: Int }
            enum Mood { calm, angry }
            class Pet {
                var age: Int;

                init(age: Int) {
                    this.age = age;
                }
            }
            store var path: List<Spot> = [];
            store var counts: Map<String, Int> = {"a": 0};
            store var mood: Mood = Mood.calm;
            store var pet: Pet = Pet(1);
            export fun grow() {
                path.add(Spot(x: 1, y: 2));
                counts["a"] = 5;
                mood = Mood.angry;
                pet.age = 9;
            }
            fun describe(): String {
                Int? a = counts["a"];
                return "${path.length} ${path[0].y} ${a} ${mood == Mood.angry} ${pet.age}";
            }
            """;
        const string show = "describe()";
        BuildPlugin("v1.flet", Plugin(declarations, show), "v1.fletbc");
        BuildPlugin("v2.flet", Plugin(declarations + "\nexport fun again(): Int { return 2; }", show), "v2.fletbc");

        string output = RunHost(HostPrelude + """
            Thing thing = plugins.load<Thing>("v1.fletbc");
            plugins.Plugin p = plugins.of(thing);
            p.call("grow");
            print(thing.show());
            p.reload("v2.fletbc");
            show(p);
            Thing next = p.main();
            print(next.show());
            """);

        Assert.Equal("""
            1 2 5 true 9
            kept path
            kept counts
            kept mood
            reset pet (Pet: its value cannot be carried, an object of a class starts over)
            1 2 5 true 1

            """.ReplaceLineEndings("\n"), output.ReplaceLineEndings("\n"));
    }

    private static string Plugin(string state, string show) => $$"""
        import game.api.{Thing};
        {{state}}
        export class Shown : Thing {
            fun show(): String { return {{show}}; }
        }
        """;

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
            string candidate = Path.Combine(directory.FullName, "Examples", "Froglet", "store");
            if (Directory.Exists(candidate))
                return candidate;
            directory = directory.Parent;
        }
        throw new DirectoryNotFoundException("Examples/Froglet/store was not found above the test's folder.");
    }
}
