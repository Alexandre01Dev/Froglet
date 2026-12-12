using System.Diagnostics;
using Froglet.Bytecode;
using Froglet.Bytecode.Serialization;
using Froglet.Hosting;
using Froglet.Mcp.Tests.Harness;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Mcp.Tests;

/// <summary>
/// <c>frog build --bytecode</c> through the real <c>frog</c>: a module written as a .fletbc a machine runs (FletVm, and
/// FrogLight in development through Tools/FletVm/PageLogic.flet), where the native library would go in a project with a
/// site folder, and what the build refuses. Every run has its own <c>FROG_HOME</c>.
/// </summary>
public sealed class FrogBuildBytecodeCliTests : IDisposable
{
    private const int Timeout = 120_000;

    private const string Logic = """
        var count = 0;
        export fun start(): String { return "text\tcount\tCount: " + str(count) + "\n"; }
        export fun handle(kind: String, action: String, target: String): String {
            count = count + 1;
            return "text\tcount\tCount: " + str(count) + "\n";
        }
        """;

    private readonly TestFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact(Timeout = Timeout)]
    public async Task AFileIsWrittenAsBytecodeThatAMachineRuns()
    {
        _folder.Write("plain/logic.flet", Logic);
        FrogRun build = await Frog("plain", "build", "--bytecode", "logic.flet");
        ExpectExit(0, build);
        Assert.Contains("Built the bytecode", build.Output);

        FletHost host = new FletHostBuilder().AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true).Build();
        BytecodeModule module = FletBytecodeFile.Read(File.ReadAllBytes(_folder.Full("plain/build/logic.fletbc")), host);
        Assert.NotEqual(0, module.Source.Length);
        using FletVirtualMachine machine = new(module, host);
        Assert.True(machine.Execute().IsSuccess);
        FletExecutionResult started = machine.InvokeFunction("start");
        Assert.Equal("text\tcount\tCount: 0\n", started.Value.AsString());

        ExpectExit(0, await Frog("plain", "build", "--bytecode", "logic.flet", "-o", "out/page.fletbc", "--strip"));
        BytecodeModule stripped = FletBytecodeFile.Read(File.ReadAllBytes(_folder.Full("plain/out/page.fletbc")), host);
        Assert.Equal(0, stripped.Source.Length);
    }

    [Fact(Timeout = Timeout)]
    public async Task ASitesLogicGoesWhereItsLibraryWouldAndThePageWithIt()
    {
        _folder.Write("shop/froglet.fletproj", "name shop\ninclude std\nsite www\npublic public\n");
        _folder.Write("shop/logic.flet", Logic);
        _folder.Write("shop/public/robots.txt", "User-agent: *\n");
        ExpectExit(0, await Frog("shop", "build", "--bytecode", "logic.flet"));
        Assert.True(File.Exists(_folder.Full("shop/www/.lily/froglet/logic.fletbc")));
        Assert.Equal("User-agent: *\n", File.ReadAllText(_folder.Full("shop/www/robots.txt")).ReplaceLineEndings("\n"));
        Assert.False(File.Exists(_folder.Full("shop/www/.lily/froglet/logic.fletbc.partial")));
    }

    [Fact(Timeout = Timeout)]
    public async Task BytecodeIsNoLibraryModNorTarget()
    {
        _folder.Write("refused/logic.flet", Logic);
        foreach (string[] other in new[] { new[] { "--lib" }, new[] { "--mod" }, new[] { "--target", "web" } })
        {
            FrogRun run = await Frog("refused", ["build", "--bytecode", "logic.flet", .. other]);
            Assert.NotEqual(0, run.ExitCode);
        }
        _folder.Write("broken/logic.flet", "export fun start(): String { return 1; }\n");
        FrogRun broken = await Frog("broken", "build", "--bytecode", "logic.flet");
        ExpectExit(1, broken);
        Assert.Contains("Compilation failed", broken.Output + broken.Error);
    }

    [Fact(Timeout = Timeout)]
    public async Task AWebBuildTakesItsMossClassNamingOnTheCommandLine()
    {
        // lily dev sets FROGLET_MOSS_CLASSES; the option says the same on the command line (frog help build).
        _folder.Write("web/app.fletx", """
            include std.dom;
            export fun App(): Node { return <p class="hello">Hello</p>; }
            """);
        FrogRun stable = await Frog("web", "build", "--target", "web", "app.fletx", "--moss-classes", "stable", "-o", "out");
        ExpectExit(0, stable);
        Assert.True(File.Exists(_folder.Full("web/out/app.js")));
        FrogRun unknown = await Frog("web", "build", "--target", "web", "app.fletx", "--moss-classes", "pretty", "-o", "out");
        Assert.NotEqual(0, unknown.ExitCode);
        Assert.Contains("atomic (the default) or stable", unknown.Output + unknown.Error);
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
