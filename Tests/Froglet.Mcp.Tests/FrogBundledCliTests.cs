using System.Diagnostics;
using System.Text.Json;
using Froglet.Mcp.Tests.Harness;
using Xunit;

namespace Froglet.Mcp.Tests;

/// <summary>
/// The packages that ship with Froglet through the real <c>frog</c> (Docs/DESIGN-BUNDLED-PACKAGES.md §4.4):
/// <c>add</c> explains and writes nothing, <c>remove</c> has nothing to remove, <c>search</c> lists them first,
/// <c>doc</c> prints one offline, <c>bundled list</c> prints them all.
/// </summary>
public sealed class FrogBundledCliTests : IDisposable
{
    private const string Manifest = "project app {\n    froglet = \"0.1\"\n}\n";

    private readonly TestFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task AddingABundledPackageExplainsItAndWritesNothing()
    {
        string manifest = _folder.Write("project.pad", Manifest);

        (int exitCode, string output, string error) = await RunFrog("add", "std.process");

        Assert.True(exitCode == 0, output + error);
        Assert.Contains("std.process ships with Froglet ", output);
        Assert.Contains("nothing to install. `include std.process` works in every project.", output);
        Assert.Contains("capabilities: process   runs on: windows, macos, linux, android", output);
        Assert.Contains("docs: frog doc std.process", output);
        Assert.Equal(Manifest, File.ReadAllText(manifest));
        Assert.False(File.Exists(Path.Combine(_folder.Path, "frog.lock")));
    }

    [Fact]
    public async Task AddingABundledPackageNeedsNoProject()
    {
        (int exitCode, string output, string error) = await RunFrog("add", "std.dom@1.0", "froglet.lowering");

        Assert.True(exitCode == 0, output + error);
        Assert.Contains("std.dom ships with Froglet", output);
        Assert.Contains("capabilities: none   runs on: every platform", output);
        Assert.Contains("froglet.lowering ships with Froglet", output);
        Assert.Contains("It is part of the language in every project.", output);
    }

    [Fact]
    public async Task TheCorePackageSaysItsModuleIsEverywhere()
    {
        (int exitCode, string output, string error) = await RunFrog("add", "std.core");

        Assert.True(exitCode == 0, output + error);
        Assert.Contains("Its module std is included in every file.", output);
    }

    [Fact]
    public async Task AnUnknownBundledNameSuggestsTheNearestOne()
    {
        (int exitCode, string output, string error) = await RunFrog("add", "std.domm");

        Assert.Equal(1, exitCode);
        string all = output + error;
        Assert.Contains("'std.domm' is not a package that ships with Froglet", all);
        Assert.Contains("no other package can be named std.*", all);
        Assert.Contains("Did you mean std.dom?", all);
    }

    [Fact]
    public async Task AnUnknownBundledNameFarFromAnyListsThemAll()
    {
        (int exitCode, string output, string error) = await RunFrog("add", "froglet.teleporter");

        Assert.Equal(1, exitCode);
        string all = output + error;
        Assert.Contains("no other package can be named froglet.*", all);
        Assert.Contains("Every package that ships with Froglet: frog bundled list", all);
    }

    [Fact]
    public async Task RemovingABundledPackageHasNothingToRemove()
    {
        string manifest = _folder.Write("project.pad", Manifest);

        (int exitCode, string output, string error) = await RunFrog("remove", "std.dom");

        Assert.Equal(1, exitCode);
        Assert.Contains("std.dom ships with Froglet and is not a dependency: there is nothing to remove.", output + error);
        Assert.Equal(Manifest, File.ReadAllText(manifest));
    }

    [Fact]
    public async Task TheListHasEveryBundledPackage()
    {
        (int exitCode, string output, string error) = await RunFrog("bundled", "list");

        Assert.True(exitCode == 0, output + error);
        Assert.StartsWith("Packages that ship with Froglet ", output);
        foreach (string name in new[] { "std.core", "std.dom", "std.http", "std.fory", "froglet.lowering", "froglet.workbench" })
            Assert.Contains(name, output);
    }

    [Fact]
    public async Task TheListAsJsonNamesTheToolchainAndEachPackage()
    {
        (int exitCode, string output, string error) = await RunFrog("bundled", "--json");

        Assert.True(exitCode == 0, output + error);
        using JsonDocument document = JsonDocument.Parse(output);
        Assert.False(string.IsNullOrEmpty(document.RootElement.GetProperty("froglet").GetString()));
        JsonElement http = document.RootElement.GetProperty("packages").EnumerateArray()
            .Single(package => package.GetProperty("name").GetString() == "std.http");
        Assert.Equal("library", http.GetProperty("kind").GetString());
        Assert.Equal(["std.http"], http.GetProperty("modules").EnumerateArray().Select(module => module.GetString()));
        Assert.Equal(["http"], http.GetProperty("aliases").EnumerateArray().Select(alias => alias.GetString()));
        Assert.Equal(["net"], http.GetProperty("capabilities").EnumerateArray().Select(capability => capability.GetString()));
        Assert.Equal(24, document.RootElement.GetProperty("packages").GetArrayLength());
    }

    [Fact]
    public async Task BundledHasOneCommand()
    {
        (int exitCode, string output, string error) = await RunFrog("bundled", "frobnicate");

        Assert.NotEqual(0, exitCode);
        Assert.Contains("frog bundled has two commands: list and export (not 'frobnicate').", output + error);
    }

    [Fact]
    public async Task DocPrintsABundledPackageOffline()
    {
        (int exitCode, string output, string error) = await RunFrog("doc", "std.http");

        Assert.True(exitCode == 0, output + error);
        Assert.Contains("std.http [bundled]  A small HTTP/1.1 server", output);
        Assert.Contains("Ships with Froglet ", output);
        Assert.Contains("modules: std.http (also http)", output);
        Assert.Contains("capabilities: net   runs on: every platform", output);
        Assert.Contains("license: Froglet", output);
    }

    [Fact]
    public async Task DocOfAFolderNamedLikeABundledPackageDocumentsTheFolder()
    {
        _folder.Write("std.dom/README.md", "# not a project\n");

        (int exitCode, string output, string error) = await RunFrog("doc", "std.dom");

        Assert.NotEqual(0, exitCode);
        Assert.Contains("No project.pad in", output + error);
    }

    [Fact]
    public async Task SearchListsTheBundledPackagesFirst()
    {
        string registry = Path.Combine(_folder.Path, "registry");
        Directory.CreateDirectory(registry);

        (int exitCode, string output, string error) = await RunFrog("search", "http", "--registry", registry);

        Assert.True(exitCode == 0, output + error);
        Assert.Contains("std.http", output);
        Assert.Contains("[bundled]", output);
        Assert.DoesNotContain("No package matches", output);
    }

    private async Task<(int ExitCode, string Output, string Error)> RunFrog(params string[] arguments)
    {
        ProcessStartInfo start = new("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = _folder.Path,
        };
        start.Environment["FROG_HOME"] = Path.Combine(_folder.Path, ".frog-home");
        start.Environment["NO_COLOR"] = "1";
        start.ArgumentList.Add(RepositoryLayout.FrogAssemblyPath);
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        using Process frog = Process.Start(start)!;
        Task<string> output = frog.StandardOutput.ReadToEndAsync();
        Task<string> error = frog.StandardError.ReadToEndAsync();
        using CancellationTokenSource timeout = new(TimeSpan.FromMinutes(2));
        try
        {
            await frog.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            frog.Kill(entireProcessTree: true);
            throw;
        }

        return (frog.ExitCode, await output, await error);
    }
}
