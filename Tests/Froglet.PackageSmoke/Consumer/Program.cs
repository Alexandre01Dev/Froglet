using System.Globalization;
using Froglet.Compilation;
using Froglet.Generated;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;

using StringWriter output = new(CultureInfo.InvariantCulture) { NewLine = "\n" };
FletHost host = new FletHostBuilder()
    .AddModule(new StandardFletModule(output), exposeGlobally: true)
    .AddModule(SmokeModule.FrogletModule, exposeGlobally: true)
    .Build();

// The .fleti is a tooling contract, not the VM's execution input. Check the signatures exercised below.
string standardPath = Path.Combine(AppContext.BaseDirectory, "Froglet", "Interfaces", "std.fleti");
string packagedStandard = File.ReadAllText(standardPath);
string runtimeStandard = FletLibraryInterfaceGenerator.Generate(host, "std");
if (args.Contains("--audit-std", StringComparer.Ordinal))
{
    if (!string.Equals(packagedStandard, runtimeStandard, StringComparison.Ordinal))
    {
        Console.Error.WriteLine("std.fleti drift: packaged contract differs from the serialized runtime contract.");
        foreach (string declaration in new[]
                 {
                     "/// Library version: 0.1.0", "/// Froglet API: V1", "native type Error {",
                     "native property code: String;", "native property message: String;",
                     "native property filePath: String;", "/// Writable: no."
                 })
        {
            if (runtimeStandard.Contains(declaration, StringComparison.Ordinal) &&
                !packagedStandard.Contains(declaration, StringComparison.Ordinal))
            {
                Console.Error.WriteLine($"Missing from packaged contract: {declaration}");
            }
        }
        Environment.ExitCode = 1;
        return;
    }
    Console.WriteLine("std.fleti exactly matches the serialized runtime contract.");
    return;
}
foreach (string signature in new[]
         {
             "native fun print(values?: Any...): Void;",
             "native fun str(value: Any): String;",
             "native fun toUpper(): String;"
         })
{
    if (!packagedStandard.Contains(signature, StringComparison.Ordinal) ||
        !runtimeStandard.Contains(signature, StringComparison.Ordinal))
    {
        throw new InvalidOperationException($"Missing standard interface signature: {signature}");
    }
}
string generatedPath = Path.Combine("obj", "Froglet", "interfaces", "smoke.fleti");
if (File.ReadAllText(generatedPath) != FletLibraryInterfaceGenerator.Generate(host, "smoke"))
{
    throw new InvalidOperationException("Generated native interface disagrees with runtime descriptors.");
}

FletCompilationResult compilation = FletCompilation.Create("print(str(doubleIt(21)), \"frog\".toUpper());")
    .Compile(host);
if (!compilation.IsSuccess || compilation.Module is null)
{
    throw new InvalidOperationException(string.Join("\n", compilation.Diagnostics));
}
using FletVirtualMachine vm = new(compilation.Module, host);
FletExecutionResult execution = vm.Execute();
if (!execution.IsSuccess || output.ToString() != "42 FROG\n")
{
    throw new InvalidOperationException($"Unexpected Froglet result: {execution.Error}; {output}");
}
Console.WriteLine("Package consumer succeeded: 42 FROG");

// Compile against the bindings produced from Scripts/player.flet, not just the native generator.
public static class ScriptBindings
{
    public static FletInvocationResult<long> UseGeneratedBindings(IFletRuntimeExports runtime)
    {
        PlayerFlet player = runtime.GetPlayer();
        player.Health = 100;
        return player.Damage(1);
    }
}

[FletModule("smoke")]
public static partial class SmokeModule
{
    [FletFunction(RealTimeSafe = true, MayAllocate = false)]
    public static int DoubleIt(int value) => value * 2;
}
