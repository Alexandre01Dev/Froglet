using System.Diagnostics;
using Froglet.Mcp.Tests.Harness;
using Xunit;

namespace Froglet.Mcp.Tests;

/// <summary>
/// <c>frog x</c> through the real <c>frog</c>: the commands of a dependency declared by path
/// (<c>dependencies { greeter { path = "../greeter" } }</c>), read from the dependency's own folder.
/// </summary>
public sealed class FrogXPathDependencyTests : IDisposable
{
    private const int Timeout = 120_000;

    private readonly TestFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact(Timeout = Timeout)]
    public async Task APathDependencysCommandIsListedAndRuns()
    {
        _folder.Write("greeter/project.pad", """
            project greeter {
                version = "0.1.0"
                include std
                commands {
                    greet { function = main, description = "Greets whoever is named" }
                }
            }
            """);
        _folder.Write("greeter/greeter.flet", """
            export fun main(args: List<String>): Int {
                print("hello " + args[0]);
                return 3;
            }
            """);
        _folder.Write("app/project.pad", """
            project {
                include std
                dependencies {
                    greeter { path = "../greeter" }
                }
            }
            """);
        _folder.Write("app/main.flet", "fun main() {\n}\n");
        ExpectExit(0, await Frog("app", "install"));

        FrogRun list = await Frog("app", "x", "--list");
        ExpectExit(0, list);
        Assert.Contains("greet", list.Output);
        Assert.Contains("greeter", list.Output);

        FrogRun greet = await Frog("app", "x", "greet", "frog");
        ExpectExit(3, greet);
        Assert.Contains("hello frog", greet.Output);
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
