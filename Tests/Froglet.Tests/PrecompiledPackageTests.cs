using System.Text;
using Froglet.Bytecode.Serialization;
using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Packages;
using Froglet.ProjectSystem;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.Tests.FletVm;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// A package compiled for shipping without its sources (FROGLET_SPEC.md §15.5.4): its public declarations and its
/// stripped bytecode, which the compiler links into the programs that use it, on every backend.
/// </summary>
public sealed class PrecompiledPackageTests : IDisposable
{
    private const string Expected =
        "hi bob in lobby-1!\nhi amy in lobby-1!\nInfo(lobby-1, 2)\n41 42 1\ncount 41 1 3\nplaying with 2\n";

    private readonly string _root = Directory.CreateTempSubdirectory("froglet-precompiled").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    [Fact]
    public void TheHeadersKeepThePublicDeclarationsAndTheBytecodeKeepsNoSource()
    {
        (FletPackageBuildResult build, _) = BuildExamplePackage();

        Assert.True(build.IsSuccess, string.Join(Environment.NewLine, build.Diagnostics));
        Assert.Equal(["lobby.flet", "lobby/api.flet"], build.Headers.Keys.Order(StringComparer.Ordinal));
        string lobby = build.Headers["lobby.flet"];
        Assert.Contains("/// Opens a network under the given name.", lobby);
        Assert.Contains("export fun open(name: String): Network " + FletPackageHeaders.StubBody, lobby);
        Assert.Contains("export const PROTOCOL = 3", lobby);
        Assert.DoesNotContain("lobby.core", lobby);
        string api = build.Headers["lobby/api.flet"];
        Assert.Contains("private var offset: Int = 40;", api);
        Assert.Contains("fun bump(): Int " + FletPackageHeaders.StubBody, api);

        FletPackageExports exports = FletBytecodeFile.ReadPackageExports(build.Bytecode!)!;
        Assert.Equal("lobby", exports.Package);
        Assert.Equal(["lobby", "lobby.api"], exports.Modules);
        Assert.Equal(["Listener", "Phase", "Info", "Network", "Counter"], exports.Types);
        Assert.Contains(exports.Functions, export => export is { Module: "lobby", Name: "open" });
        Assert.DoesNotContain(exports.Functions, export => export.Name == "suffix");
        string text = Encoding.UTF8.GetString(build.Bytecode!);
        Assert.DoesNotContain("this.players + 1", text);
        Assert.DoesNotContain("Opens a network", text);
    }

    [Fact]
    public async Task AProgramRunsTheSameAgainstThePackagesSourcesAndItsPrecompiledBuild()
    {
        (FletPackageBuildResult build, string package) = BuildExamplePackage();
        Assert.True(build.IsSuccess, string.Join(Environment.NewLine, build.Diagnostics));
        string precompiled = WritePrecompiled(package, build);

        string fromSources = await App("sources", Path.GetRelativePath(Path.Combine(_root, "sources"), package));
        string fromBytecode = await App("bytecode", Path.GetRelativePath(Path.Combine(_root, "bytecode"), precompiled));

        Assert.Equal(Expected, Run(fromSources));
        Assert.Equal(Expected, Run(fromBytecode));
    }

    [Fact]
    public async Task EveryBackendRunsTheLinkedPackage()
    {
        (FletPackageBuildResult build, string package) = BuildExamplePackage();
        Assert.True(build.IsSuccess, string.Join(Environment.NewLine, build.Diagnostics));
        string precompiled = WritePrecompiled(package, build);
        string main = await App("backends", Path.GetRelativePath(Path.Combine(_root, "backends"), precompiled));
        string expected = Expected + "status ok";

        Assert.Equal("ok", BackendParityMatrixTests.RunIl(main, expected));
        Assert.Equal("ok", BackendParityMatrixTests.RunWeb(main, expected));
        string c = BackendParityMatrixTests.RunC(main, expected, CBackendTests.FindCCompiler());
        Assert.True(c is "ok" or "emitted (no C compiler)", c);
        Assert.Equal("ok", BackendParityMatrixTests.RunFletVm(new FletVmParityTests.PortOnIl(), "precompiled-package", main));
    }

    [Fact]
    public async Task HeadersFromAnotherBuildAreRefused()
    {
        (FletPackageBuildResult build, string package) = BuildExamplePackage();
        string precompiled = WritePrecompiled(package, build);
        string api = Path.Combine(precompiled, "lobby", "api.flet");
        File.WriteAllText(api, File.ReadAllText(api).Replace(
            "export class Counter {",
            "export fun extra(): Int " + FletPackageHeaders.StubBody + "\n\nexport class Counter {",
            StringComparison.Ordinal));
        string main = await App("stale", Path.GetRelativePath(Path.Combine(_root, "stale"), precompiled));

        FletCompilationResult compiled = FletCompilation.Create(File.ReadAllText(main), main).Compile(Host(TextWriter.Null));

        Diagnostic error = Assert.Single(compiled.Diagnostics, diagnostic => diagnostic.Code == "FLET1755");
        Assert.Contains("has no 'extra' in module 'lobby.api'", error.Message);
    }

    [Fact]
    public void APackageWithDependenciesIsNotPrecompiled()
    {
        string package = Path.Combine(_root, "with-deps");
        Directory.CreateDirectory(package);
        File.WriteAllText(Path.Combine(package, FletProjectManifest.DefaultFileName),
            "project lobby {\n    version = \"1.0.0\"\n    dependencies { other = \"^1.0.0\" }\n}\n");
        File.WriteAllText(Path.Combine(package, "lobby.flet"), "export fun f(): Int { return 1; }\n");

        FletPackageBuildResult build = FletPackageBuild.Build(package, Host(TextWriter.Null));

        Assert.Null(build.Bytecode);
        Assert.Equal("FLET1754", Assert.Single(build.Diagnostics).Code);
    }

    private (FletPackageBuildResult Build, string Package) BuildExamplePackage()
    {
        string package = Path.Combine(_root, "lobby");
        CopyDirectory(Path.Combine(ExampleRoot(), "lobby"), package);
        return (FletPackageBuild.Build(package, Host(TextWriter.Null)), package);
    }

    private string WritePrecompiled(string package, FletPackageBuildResult build)
    {
        string precompiled = Path.Combine(_root, "lobby-precompiled");
        Directory.CreateDirectory(precompiled);
        File.Copy(Path.Combine(package, FletProjectManifest.DefaultFileName), Path.Combine(precompiled, FletProjectManifest.DefaultFileName), true);
        foreach ((string path, string text) in build.Headers)
        {
            string full = Path.Combine(precompiled, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, text);
        }
        File.WriteAllBytes(Path.Combine(precompiled, FletPackageBuild.BytecodeFileName("lobby")), build.Bytecode!);
        return precompiled;
    }

    private async Task<string> App(string name, string dependencyPath)
    {
        string app = Path.Combine(_root, name);
        Directory.CreateDirectory(app);
        File.WriteAllText(Path.Combine(app, FletProjectManifest.DefaultFileName),
            $"project app {{\n    include std\n    dependencies {{ lobby {{ path = \"{dependencyPath.Replace('\\', '/')}\" }} }}\n}}\n");
        string main = Path.Combine(app, "main.flet");
        File.Copy(Path.Combine(ExampleRoot(), "app", "main.flet"), main);
        await FrogInstaller.InstallAsync(new FrogInstallRequest
        {
            Project = FrogProject.Load(app),
            Registry = new FrogFolderRegistry(Path.Combine(_root, "registry")),
            Cache = new FrogCache(Path.Combine(_root, "cache"))
        });
        return main;
    }

    private static string Run(string main)
    {
        StringWriter output = new();
        FletHost host = Host(output);
        FletCompilationResult compiled = FletCompilation.Create(File.ReadAllText(main), main).Compile(host);
        Assert.True(compiled.IsSuccess, string.Join(Environment.NewLine, compiled.Diagnostics));
        Assert.Empty(Froglet.Mods.FletBytecodeVerifier.Verify(compiled.Module!, host));
        using FletVirtualMachine machine = new(compiled.Module!, host);
        FletExecutionResult result = machine.Execute();
        Assert.True(result.IsSuccess, result.Error?.ToString());
        return output.ToString().ReplaceLineEndings("\n");
    }

    private static FletHost Host(TextWriter output) =>
        new FletHostBuilder().AddModule(new StandardFletModule(output), exposeGlobally: true).Build();

    private static string ExampleRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Froglet.sln")))
            directory = directory.Parent;
        return Path.Combine(
            directory?.FullName ?? throw new InvalidOperationException("The repository root was not found."),
            "Examples", "Froglet", "precompiled_package");
    }

    private static void CopyDirectory(string from, string to)
    {
        foreach (string file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, true);
        }
    }
}
