using System.Collections.Concurrent;
using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests.SelfHost;

/// <summary>What the self-host parity tests share: the repository, the Froglet driver run on the VM, cleanup.</summary>
internal static class FletSelfHostPaths
{
    private static readonly ConcurrentDictionary<string, BytecodeModule> CompiledDrivers = new(StringComparer.Ordinal);

    /// <summary>
    /// Compiles a call of <paramref name="function"/> (two String arguments, an Int result) of the driver module
    /// <paramref name="module"/> (Driver for the lex and parse stages, CompileDriver for the compile stage) next to it
    /// and runs it on the virtual machine, with no instruction budget, as <c>frog run</c> gives none: the corpus runs
    /// to hundreds of millions of instructions. The compiled call is kept for the test process: CompileDriver imports
    /// the whole bytecode compiler, about 45 seconds to compile.
    /// </summary>
    public static long RunDriver(string function, FletValue[] arguments, out string output, string module = "Driver")
    {
        string selfHost = Path.Combine(RepositoryRoot(), "Tools", "FletSelfHost");
        string driverPath = Path.Combine(selfHost, "parity_driver.flet");
        string source = $"import {module}.{{{function}}};\n\nfun parity(first: String, second: String): Int {{\n" +
            $"    return {function}(first, second);\n}}\n";
        StringWriter writer = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(writer), exposeGlobally: true)
            .AllowNativeLibraries()
            .Build();
        // The module refers to native functions by the id the host assigns in registration order, the same in every
        // host built as above, so a module compiled against one runs against another.
        BytecodeModule compiled = CompiledDrivers.GetOrAdd(source, _ =>
        {
            FletCompilationResult compilation = FletCompilation.Create(source, driverPath).Compile(host);
            Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
            return compilation.Module!;
        });
        using FletVirtualMachine machine = new(compiled, host);
        FletExecutionOptions unlimited = new() { InstructionBudget = long.MaxValue };
        FletExecutionResult initialization = machine.Execute(unlimited);
        Assert.True(initialization.IsSuccess, initialization.Error?.ToString());
        FletExecutionResult call = machine.InvokeFunction("parity", arguments, unlimited);
        output = writer.ToString();
        Assert.True(call.IsSuccess, call.Error?.ToString() + output);
        return call.Value.AsInteger();
    }

    /// <summary>
    /// Removes a temporary directory without letting a failure hide the test's own: a run that stopped between an
    /// fopen and its fclose leaves a file open in this process.
    /// </summary>
    public static void DeleteDirectory(string directory)
    {
        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    public static string RepositoryRoot()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Froglet.sln")))
                return directory.FullName;
        }
        throw new InvalidOperationException("The repository root was not found above the test assembly.");
    }
}
