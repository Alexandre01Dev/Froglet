using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Shared helpers for the A7 type-system tests: run a program on the virtual machine and on typed IL and compare
/// what each printed, and collect the diagnostic codes of a program that must not compile.
/// </summary>
internal static class TypeSystemTestKit
{
    public static FletHost CreateHost(TextWriter output) => new FletHostBuilder()
        .AddModule(new StandardFletModule(output), exposeGlobally: true)
        .Build();

    /// <summary>Runs <paramref name="source"/> on the VM and returns what it printed.</summary>
    public static string RunOnVirtualMachine(string source, string? path = null)
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult compilation = Compile(source, host, path);
        using FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult execution = vm.Execute();
        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        return output.ToString().ReplaceLineEndings("\n");
    }

    /// <summary>Lowers the whole module to typed IL, runs its initializer, and returns what it printed.</summary>
    public static string RunOnTypedIl(string source, string? path = null)
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult compilation = Compile(source, host, path);
        FletIlModuleCompilationResult il = new FletIlCompiler(compilation.Module!, host).CompileModule();
        Assert.True(il.IsSuccess, il.Reason?.ToString());
        using FletIlCompiledModule module = il.Module!;
        module.Initialize();
        return output.ToString().ReplaceLineEndings("\n");
    }

    /// <summary>Asserts that both backends print <paramref name="expected"/>.</summary>
    public static void AssertBothBackendsPrint(string source, string expected, string? path = null)
    {
        string normalizedExpected = expected.ReplaceLineEndings("\n");
        Assert.Equal(normalizedExpected, RunOnVirtualMachine(source, path));
        Assert.Equal(normalizedExpected, RunOnTypedIl(source, path));
    }

    /// <summary>Compiles a program that must succeed.</summary>
    public static FletCompilationResult Compile(string source, FletHost? host = null, string? path = null)
    {
        FletCompilationResult compilation = path is null
            ? FletCompilation.Create(source).Compile(host ?? CreateHost(TextWriter.Null))
            : FletCompilation.Create(source, path).Compile(host ?? CreateHost(TextWriter.Null));
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        return compilation;
    }

    /// <summary>Compiles a program that must fail and returns its diagnostic codes.</summary>
    public static IReadOnlyList<string> CompileErrors(string source, string? path = null)
    {
        FletHost host = CreateHost(TextWriter.Null);
        FletCompilationResult compilation = path is null
            ? FletCompilation.Create(source).Compile(host)
            : FletCompilation.Create(source, path).Compile(host);
        Assert.False(compilation.IsSuccess, "The program was expected not to compile.");
        return compilation.Diagnostics.Select(diagnostic => diagnostic.Code).ToArray();
    }

    /// <summary>Compiles a program that must fail with exactly the given code (possibly several times).</summary>
    public static void AssertOnlyError(string source, string code)
    {
        IReadOnlyList<string> codes = CompileErrors(source);
        Assert.All(codes, actual => Assert.Equal(code, actual));
    }

    /// <summary>A throwaway directory for multi-module programs.</summary>
    public sealed class TemporaryProject : IDisposable
    {
        public TemporaryProject()
        {
            RootPath = Path.Combine(Path.GetTempPath(), $"froglet-a7-{Guid.NewGuid():N}");
            Directory.CreateDirectory(RootPath);
        }

        public string RootPath { get; }

        public string Write(string relativePath, string source)
        {
            string filePath = Path.Combine(RootPath, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
            File.WriteAllText(filePath, source);
            return filePath;
        }

        public void Dispose() => Directory.Delete(RootPath, recursive: true);
    }
}
