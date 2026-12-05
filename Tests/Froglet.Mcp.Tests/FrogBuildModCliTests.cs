using System.Diagnostics;
using Froglet.Hosting;
using Froglet.Mcp.Tests.Harness;
using Froglet.Packages;
using Froglet.Packages.Mods;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Mcp.Tests;

/// <summary>
/// <c>frog build --mod</c> through the real <c>frog</c>: a mod built against a game's API description, signed, and loaded
/// by the game; a build that is the same twice; what the build refuses. Every run has its own <c>FROG_HOME</c>.
/// </summary>
public sealed class FrogBuildModCliTests : IDisposable
{
    private const int Timeout = 120_000;

    private readonly TestFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact(Timeout = Timeout)]
    public async Task ABuiltModIsSignedAndTheGameLoadsAndRunsIt()
    {
        StringWriter log = new();
        FletHost game = Game(log);
        WriteMod("trees", "version 1.2.0\nmod game ecole_ace ^1.4\nmod api game-api.json\n", """
            include game.world as world;
            world.say("planted " + str(world.spawn("tree", 3)));
            """, game);
        _folder.Write("trees/assets/textures/tree.txt", "a tree");
        (byte[] seed, byte[] publicKey) = FrogSignatures.Generate();
        FrogSignatures.WritePrivateKey(_folder.Full("author.ed25519"), seed);

        FrogRun build = await Frog("trees", "build", "--mod", "--strip", "--key", _folder.Full("author.ed25519"));
        ExpectExit(0, build);
        Assert.Contains("Built the mod trees 1.2.0", build.Output);
        Assert.Contains("rights: game.world", build.Output);
        Assert.Contains("assets: 1 file", build.Output);
        Assert.Contains("signed by " + FrogSignatures.Fingerprint(publicKey), build.Output);

        byte[] archive = File.ReadAllBytes(_folder.Full("trees/build/trees-1.2.0.fletmod"));
        FrogModPolicy policy = FrogModPolicy.Parse(
            $"mods game ecole_ace 1.4.0\nmods allow game.world\nmods signatures required\nmods trust {FrogSignatures.Fingerprint(publicKey)}",
            out IReadOnlyList<string> errors);
        Assert.Empty(errors);
        FrogLoadedMod mod = FrogModLoader.Load(archive, policy, game);
        Assert.True(mod.Manifest.Stripped);
        Assert.Equal(["game.world"], mod.Manifest.Rights);
        Assert.Equal("a tree"u8.ToArray(), mod.Assets["textures/tree.txt"]);
        Assert.Equal(0, mod.Module.Source.Length);

        using FletVirtualMachine vm = new(mod.Module, game);
        FletExecutionResult run = vm.Execute(new FletExecutionOptions { InstructionBudget = policy.InstructionBudget });
        Assert.True(run.IsSuccess, run.Error?.ToString());
        Assert.Equal("spawned tree at 3\nplanted 1\n", log.ToString().ReplaceLineEndings("\n"));

        // Built again elsewhere: the same bytes.
        WriteMod("again", "version 1.2.0\nmod game ecole_ace ^1.4\nmod api game-api.json\n", """
            include game.world as world;
            world.say("planted " + str(world.spawn("tree", 3)));
            """, game, name: "trees");
        _folder.Write("again/assets/textures/tree.txt", "a tree");
        ExpectExit(0, await Frog("again", "build", "--mod", "--strip", "--key", _folder.Full("author.ed25519")));
        Assert.Equal(archive, File.ReadAllBytes(_folder.Full("again/build/trees-1.2.0.fletmod")));
    }

    [Fact(Timeout = Timeout)]
    public async Task AModSeesOnlyTheStandardLibraryAndTheGamesApi()
    {
        WriteMod("thief", "version 1.0.0\nmod api game-api.json\n", """
            include std.fs as fs;
            print(fs.readText("/etc/passwd"));
            """, Game(TextWriter.Null));
        FrogRun build = await Frog("thief", "build", "--mod", "--no-sign");
        ExpectExit(1, build);
        Assert.Contains("A mod sees the standard library and the game's API only", build.Output + build.Error);
        Assert.Contains("std.fs", build.Output + build.Error);
        Assert.DoesNotContain("FLET1501", build.Output + build.Error);
        Assert.False(Directory.Exists(_folder.Full("thief/build")));
    }

    [Fact(Timeout = Timeout)]
    public async Task WhatTheBuildRefuses()
    {
        FletHost game = Game(TextWriter.Null);
        WriteMod("noversion", "mod api game-api.json\n", "print(\"hi\");", game);
        Assert.Contains("A mod needs a version", (await Frog("noversion", "build", "--mod", "--no-sign")).Error);

        WriteMod("othergame", "version 1.0.0\nmod game frog_kart\nmod api game-api.json\n", "print(\"hi\");", game);
        Assert.Contains("'mod game frog_kart' and the API description, which is ecole_ace's, disagree",
            (await Frog("othergame", "build", "--mod", "--no-sign")).Error);

        WriteMod("badline", "version 1.0.0\nmod colour blue\n", "print(\"hi\");", game);
        Assert.Contains("The mod settings of froglet.fletproj are invalid", (await Frog("badline", "build", "--mod", "--no-sign")).Error);

        WriteMod("lib", "version 1.0.0\n", "print(\"hi\");", game);
        Assert.NotEqual(0, (await Frog("lib", "build", "--mod", "--lib", "main.flet")).ExitCode);

        WriteMod("unsigned", "version 1.0.0\n", "print(\"hi\");", game);
        FrogRun unsigned = await Frog("unsigned", "build", "--mod");
        ExpectExit(0, unsigned);
        Assert.Contains("unsigned (no signing key: frog key generate makes one)", unsigned.Output);
        Assert.Contains("rights: none beyond the standard library", unsigned.Output);
    }

    // ───────────────────────────── helpers ─────────────────────────────

    private void WriteMod(string folder, string manifest, string source, FletHost game, string? name = null)
    {
        _folder.Write($"{folder}/froglet.fletproj", $"name {name ?? folder}\nauthor Frog Author\ninclude std\nstartup main.flet root\n{manifest}");
        _folder.Write($"{folder}/main.flet", source);
        File.WriteAllBytes(_folder.Full($"{folder}/game-api.json"), FrogModApi.Export(game, "ecole_ace", "1.4.0", ["game.world"]));
    }

    private static FletHost Game(TextWriter log) => new FletHostBuilder()
        .AddModule(new StandardFletModule(log), exposeGlobally: true)
        .AddModule(new WorldModule(log))
        .Build();

    private sealed class WorldModule(TextWriter log) : IFletModule
    {
        private long _next;

        public FletModuleInfo Info { get; } = new("game.world", new Version(1, 4, 0), FletApiVersion.V1);

        public void Register(FletModuleBuilder module)
        {
            module.NativeFunction("spawn", 2, 2, Spawn, realTimeSafe: false, mayAllocate: false,
                new FletNativeFunctionInterface("Spawns an entity and returns its id.", "Int",
                    [new FletNativeParameterInfo("kind", "String"), new FletNativeParameterInfo("x", "Int")]));
            module.NativeFunction("say", 1, 1, Say, realTimeSafe: false, mayAllocate: false,
                new FletNativeFunctionInterface("Writes a line in the game's log.", "Void", [new FletNativeParameterInfo("text", "String")]));
        }

        private FletCallResult Spawn(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
        {
            log.WriteLine($"spawned {arguments[0].AsString()} at {arguments[1].AsInteger()}");
            return FletCallResult.Success(FletValue.FromInteger(++_next));
        }

        private FletCallResult Say(ref FletCallContext context, ReadOnlySpan<FletValue> arguments)
        {
            log.WriteLine(arguments[0].AsString());
            return FletCallResult.Success(FletValue.Null);
        }
    }

    private static void ExpectExit(int expected, FrogRun run) =>
        Assert.True(run.ExitCode == expected,
            $"frog {run.Arguments} exited with {run.ExitCode}, expected {expected}.\n" +
            $"--- standard output ---\n{run.Output}\n--- standard error ---\n{run.Error}");

    private sealed record FrogRun(int ExitCode, string Output, string Error)
    {
        public string Arguments { get; init; } = "";
    }

    /// <summary>Runs the built frog in <paramref name="folder"/> (relative to the test folder) with plain output.</summary>
    private async Task<FrogRun> Frog(string folder, params string[] arguments)
    {
        ProcessStartInfo start = new("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            WorkingDirectory = _folder.Full(folder),
        };
        start.ArgumentList.Add(RepositoryLayout.FrogAssemblyPath);
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        start.ArgumentList.Add("--plain");
        start.Environment["FROG_HOME"] = _folder.Full("frog-home");
        start.Environment.Remove("FROG_SIGNING_KEY");

        using Process frog = Process.Start(start)!;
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
