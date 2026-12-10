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

    /// <summary>The folder registry every frog run of the test uses, when one is set.</summary>
    private string? _registry;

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

    [Fact(Timeout = Timeout)]
    public async Task APathDependencyIsReadFromItsSourcesFolder()
    {
        _folder.Write("greet/project.pad", """
            project frogs.greet {
                version = "0.1.0"
                include std
                sources = "src"
            }
            """);
        _folder.Write("greet/src/greet.flet", """
            import frogs.greet.words.{word};
            export fun hello(name: String): String {
                return word() + " " + name;
            }
            """);
        _folder.Write("greet/src/greet/words.flet", "export fun word(): String {\n    return \"hello\";\n}\n");
        _folder.Write("app/project.pad", """
            project {
                include std
                dependencies {
                    frogs.greet { path = "../greet" }
                }
            }
            """);
        _folder.Write("app/main.flet", "import frogs.greet.{hello};\nprint(hello(\"frog\"));\n");
        ExpectExit(0, await Frog("app", "install"));

        FrogRun run = await Frog("app", "run", "main.flet");
        ExpectExit(0, run);
        Assert.Contains("hello frog", run.Output);
    }

    [Fact(Timeout = Timeout)]
    public async Task APathDependencyWithoutAVersionResolvesAsTheImplicitPathVersion()
    {
        _folder.Write("greet/project.pad", """
            project frogs.greet {
                include std
            }
            """);
        _folder.Write("greet/greet.flet", "export fun hello(name: String): String {\n    return \"hello \" + name;\n}\n");
        _folder.Write("app/project.pad", """
            project frogs.app {
                version = "0.1.0"
                license = "MIT"
                description = "Greets"
                froglet = "0.1"
                include std
                dependencies {
                    frogs.greet { path = "../greet" }
                }
            }
            """);
        _folder.Write("app/app.flet", "import frogs.greet.{hello};\nexport fun greet(): String {\n    return hello(\"frog\");\n}\nprint(greet());\n");
        FrogRun install = await Frog("app", "install");
        ExpectExit(0, install);
        Assert.Contains("0.0.0-path", install.Output);
        Assert.Contains("\"version\": \"0.0.0-path\"", File.ReadAllText(_folder.Full("app/frog.lock")));

        FrogRun run = await Frog("app", "run", "app.flet");
        ExpectExit(0, run);
        Assert.Contains("hello frog", run.Output);

        // Only publishing names the missing version: a folder dependency is refused there anyway, and the refusal says
        // how frog read it.
        FrogRun publish = await Frog("app", "publish", "--dry-run");
        Assert.NotEqual(0, publish.ExitCode);
        Assert.Contains("declares no 'version'", publish.Output + publish.Error);
        Assert.Contains("0.0.0-path", publish.Output + publish.Error);
    }

    [Fact(Timeout = Timeout)]
    public async Task APackageWithASourcesFolderIsPackedFromItAndInstallsFromTheRegistry()
    {
        _registry = _folder.Full("registry");
        Directory.CreateDirectory(_registry);
        _folder.Write("greet/project.pad", """
            project frogs.greet {
                version = "0.1.0"
                froglet = "0.1"
                description = "Greets"
                license = "MIT"
                include std
                sources = "src"
            }
            """);
        _folder.Write("greet/LICENSE", "MIT");
        _folder.Write("greet/src/greet.flet", "import frogs.greet.words.{word};\nexport fun hello(name: String): String {\n    return word() + \" \" + name;\n}\n");
        _folder.Write("greet/src/greet/words.flet", "export fun word(): String {\n    return \"hello\";\n}\n");

        FrogRun dry = await Frog("greet", "publish", "--dry-run");
        ExpectExit(0, dry);
        Assert.Contains("src/greet.flet", dry.Output);
        ExpectExit(0, await Frog("greet", "publish", "--registry", _registry, "--no-sign"));

        _folder.Write("app/project.pad", """
            project {
                include std
                dependencies {
                    frogs.greet = "^0.1.0"
                }
            }
            """);
        _folder.Write("app/main.flet", "import frogs.greet.{hello};\nprint(hello(\"frog\"));\n");
        ExpectExit(0, await Frog("app", "install"));
        FrogRun run = await Frog("app", "run", "main.flet");
        ExpectExit(0, run);
        Assert.Contains("hello frog", run.Output);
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
        if (_registry is not null)
            start.Environment["FROG_REGISTRY"] = _registry;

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
