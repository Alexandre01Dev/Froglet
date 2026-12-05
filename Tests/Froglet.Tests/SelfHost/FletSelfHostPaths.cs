using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests.SelfHost;

/// <summary>What the self-host parity tests share: the repository, the Froglet driver run on the VM, cleanup.</summary>
internal static class FletSelfHostPaths
{
    /// <summary>
    /// Compiles a call of Driver.flet's <paramref name="function"/> (two String arguments, an Int result) next to it
    /// and runs it on the virtual machine, with no instruction budget, as <c>frog run</c> gives none: the corpus runs
    /// to hundreds of millions of instructions.
    /// </summary>
    public static long RunDriver(string function, FletValue[] arguments, out string output)
    {
        string selfHost = Path.Combine(RepositoryRoot(), "Tools", "FletSelfHost");
        string driverPath = Path.Combine(selfHost, "parity_driver.flet");
        string source = $"import Driver.{{{function}}};\n\nfun parity(first: String, second: String): Int {{\n" +
            $"    return {function}(first, second);\n}}\n";
        StringWriter writer = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(writer), exposeGlobally: true)
            .AllowNativeLibraries()
            .Build();
        FletCompilationResult compilation = FletCompilation.Create(source, driverPath).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        using FletVirtualMachine machine = new(compilation.Module!, host);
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
