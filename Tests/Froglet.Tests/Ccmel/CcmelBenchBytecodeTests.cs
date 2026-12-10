using System.Text;
using Froglet.Bytecode;
using Froglet.Bytecode.Serialization;
using Froglet.Diagnostics;
using Froglet.Tests.SelfHost;
using Froglet.Text;
using Xunit;
using Xunit.Abstractions;

namespace Froglet.Tests.Ccmel;

/// <summary>
/// The C# side of Tools/Ccmel/bench: for every <c>.flet</c> file of the folder CCMEL_BENCH_DIR names, the C# compiler
/// compiles it against CCMEL's host and the C# writer writes it beside it as <c>name.csharp.fletbc</c>, so the bench can
/// compare those bytes with what CCMEL wrote for the same file. Without CCMEL_BENCH_DIR it does nothing.
/// </summary>
[Trait("Category", "Ccmel")]
public sealed class CcmelBenchBytecodeTests(ITestOutputHelper log)
{
    [Fact]
    public void TheCSharpCompilerWritesEachBenchProgram()
    {
        string? folder = Environment.GetEnvironmentVariable("CCMEL_BENCH_DIR");
        if (string.IsNullOrEmpty(folder))
        {
            log.WriteLine("CCMEL_BENCH_DIR is not set: nothing written.");
            return;
        }
        foreach (string file in Directory.GetFiles(folder, "*.flet").Order(StringComparer.Ordinal))
        {
            // The entry path as the bench hands it to CCMEL (forward slashes), since the module keeps it.
            string entry = Path.GetFullPath(file).Replace('\\', '/');
            (BytecodeModule? module, IReadOnlyList<Diagnostic> diagnostics) = FletSelfHostReference.Compile(
                SourceText.From(File.ReadAllText(file, Encoding.UTF8), entry), CcmelHost.Create(TextWriter.Null));
            string output = Path.ChangeExtension(file, ".csharp.fletbc");
            if (module is null)
            {
                File.WriteAllText(Path.ChangeExtension(file, ".csharp.errors.txt"), string.Join(Environment.NewLine,
                    diagnostics.Where(d => d.Severity == FletDiagnosticSeverity.Error)));
                log.WriteLine($"{Path.GetFileName(file)}: refused by the C# compiler.");
                continue;
            }
            File.WriteAllBytes(output, FletBytecodeFile.Write(module, CcmelHost.Create(TextWriter.Null)));
            log.WriteLine($"{Path.GetFileName(file)} -> {Path.GetFileName(output)}");
        }
    }
}
