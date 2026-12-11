using Froglet.Bytecode;
using Froglet.Bytecode.Serialization;
using Froglet.Runtime;
using Xunit;
using Xunit.Abstractions;

namespace Froglet.Tests.Ccmel;

/// <summary>
/// The fast path of Tools/Ccmel/bootstrap.sh (its default, --vm csharp): runs the CCMEL bytecode file CCMEL_RUN_FLETBC
/// names on the C# virtual machine, with CCMEL's host, so that CCMEL compiled by itself compiles CCMEL again without
/// going through FletVm. CCMEL reads its own arguments (CCMEL_IN, CCMEL_OUT, ...) from the environment, which this
/// process inherits from bootstrap.sh. Without CCMEL_RUN_FLETBC it does nothing. DECISIONS.md D13.
/// </summary>
[Trait("Category", "Ccmel")]
public sealed class CcmelStageRunnerTests(ITestOutputHelper log)
{
    [Fact]
    public void TheCSharpMachineRunsACcmelStage()
    {
        string? path = Environment.GetEnvironmentVariable("CCMEL_RUN_FLETBC");
        if (string.IsNullOrEmpty(path))
        {
            log.WriteLine("CCMEL_RUN_FLETBC is not set: nothing run.");
            return;
        }
        StringWriter printed = new();
        var host = CcmelHost.Create(printed);
        BytecodeModule module = FletBytecodeFile.Read(File.ReadAllBytes(path), host);
        using FletVirtualMachine machine = new(module, host);
        FletExecutionResult result = machine.Execute(new FletExecutionOptions { InstructionBudget = long.MaxValue });
        log.WriteLine(printed.ToString());
        Assert.True(result.IsSuccess, $"{path} failed on the C# machine: {result.Error}");
    }
}
