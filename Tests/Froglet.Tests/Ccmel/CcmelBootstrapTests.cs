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
/// CCMEL's bootstrap (Tools/Ccmel/bootstrap.sh) against the C# compiler: the C# compiler compiles the CCMEL sources the
/// bootstrap assembled, the C# writer writes the module, and the bytes must be those CCMEL wrote for itself (stage2,
/// and stage3 when the bootstrap went that far). Equal bytes say both at once: CCMEL compiles itself as the C# compiler
/// does, and its writer writes as the C# one.
/// </summary>
/// <remarks>
/// The bootstrap takes minutes (CCMEL runs on a virtual machine), so this test does not run it: it reads what the last
/// run left in Tools/Ccmel/build, and says so and passes when there is nothing there. Run
/// <c>bash Tools/Ccmel/bootstrap.sh</c> first; its last step runs this test.
/// </remarks>
[Trait("Category", "Ccmel")]
public sealed class CcmelBootstrapTests(ITestOutputHelper log)
{
    [Fact]
    public void TheCSharpCompilerAndWriterGiveCcmelsOwnBytes()
    {
        string source = Path.Combine(FletSelfHostPaths.RepositoryRoot(), "Tools", "Ccmel", "build", "src");
        string stage2 = Path.Combine(source, "out", "stage2.fletbc");
        if (!File.Exists(stage2))
        {
            log.WriteLine($"No bootstrap output in {source}: run bash Tools/Ccmel/bootstrap.sh first. Nothing compared.");
            return;
        }
        // The entry path as bootstrap.sh hands it to CCMEL (cygpath -m: forward slashes), since the module keeps it.
        string entry = Path.Combine(source, "main.flet").Replace('\\', '/');
        (BytecodeModule? module, IReadOnlyList<Diagnostic> diagnostics) = FletSelfHostReference.Compile(
            SourceText.From(File.ReadAllText(entry, Encoding.UTF8), entry), CcmelHost.Create(TextWriter.Null));
        Assert.True(module is not null,
            string.Join(Environment.NewLine, diagnostics.Where(d => d.Severity == FletDiagnosticSeverity.Error)));
        byte[] expected = FletBytecodeFile.Write(module, CcmelHost.Create(TextWriter.Null));
        foreach (string stage in new[] { "stage2", "stage3", "stage4" })
        {
            string path = Path.Combine(source, "out", stage + ".fletbc");
            if (!File.Exists(path))
                continue;
            byte[] actual = File.ReadAllBytes(path);
            int first = FirstDifference(expected, actual);
            Assert.True(first < 0,
                $"{stage}.fletbc ({actual.Length} bytes) differs from the C# writer's ({expected.Length} bytes) at byte {first}.");
            log.WriteLine($"{stage}.fletbc: {actual.Length} bytes, identical to the C# compiler's and writer's.");
        }
    }

    private static int FirstDifference(byte[] left, byte[] right)
    {
        int common = Math.Min(left.Length, right.Length);
        for (int index = 0; index < common; index++)
        {
            if (left[index] != right[index])
                return index;
        }
        return left.Length == right.Length ? -1 : common;
    }
}
