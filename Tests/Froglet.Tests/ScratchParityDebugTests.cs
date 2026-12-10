using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.Lowering;
using Froglet.Hosting;
using Froglet.StandardLibrary;
using Xunit;
using Xunit.Abstractions;

namespace Froglet.Tests;

/// <summary>Scratch: dumps a program's functions, captures and closure sites (FROGLET_SCRATCH_FILE).</summary>
public sealed class ScratchParityDebugTests(ITestOutputHelper log)
{
    [Fact]
    public void DumpClosures()
    {
        string? path = Environment.GetEnvironmentVariable("FROGLET_SCRATCH_FILE");
        if (string.IsNullOrEmpty(path))
            return;
        FletHost host = new FletHostBuilder().AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true).Build();
        FletCompilationResult compilation = FletCompilation.Create(File.ReadAllText(path), path).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        BytecodeModule module = compilation.Module!;
        FletLoweredModule lowered = FletLoweredModule.Create(module);
        for (int id = 0; id < module.Functions.Count; id++)
        {
            FletFunction function = module.Functions[id];
            log.WriteLine($"f{id} {function.Name} entry={function.EntryPoint} end={lowered.GetExtentEnd(id)} " +
                $"captures=[{string.Join(", ", function.Captures.Select(c => $"{c.Source}:{c.Slot}"))}] " +
                $"capturedLocals=[{string.Join(", ", function.CapturedLocals)}]");
        }
        for (int index = 0; index < module.Instructions.Count; index++)
        {
            Instruction instruction = module.Instructions[index];
            if (Environment.GetEnvironmentVariable("FROGLET_SCRATCH_ALL") == "1" ||
                instruction.OpCode is OpCode.MakeClosure or OpCode.LoadUpvalue or OpCode.StoreUpvalue or OpCode.FreshLocalCell)
                log.WriteLine($"  {index}: {instruction.OpCode} {instruction.Operand} {instruction.Operand2}");
        }
    }
}
