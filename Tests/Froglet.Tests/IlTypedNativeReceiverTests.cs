using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// A native member called on a typed String, Bool or number. Typed IL holds such a value as a CLR scalar, not as a
/// Froglet value, and used to refuse the whole module (FLETIL1317) instead of boxing the receiver.
/// </summary>
public sealed class IlTypedNativeReceiverTests
{
    [Theory]
    [InlineData("""
        fun measure(text: String): Int { return text.length; }
        fun empty(text: String): Bool { return text.isEmpty; }
        String word = "froglet";
        print(measure(word), empty(word), empty(""), word.length);
        """, "7 false true 7")]
    [InlineData("""
        fun shout(text: String): String { return text.toUpper(); }
        fun middle(text: String, start: Int): String { return text.substring(start, 2); }
        fun has(text: String, part: String): Bool { return text.contains(part); }
        fun rename(text: String): String { return text.replace("let", "s").trim(); }
        String word = "froglet";
        print(shout(word), middle(word, 2), has(word, "let"), has(word, "toad"), rename(" ${word} "));
        """, "FROGLET og true false frogs")]
    [InlineData("""
        fun lengths(words: List<String>): Int {
            Int total = 0;
            for (word in words) {
                String typed = word;
                total += typed.length;
            }
            return total;
        }
        print(lengths(["frog", "toad", "newt"]));
        """, "12")]
    public void NativeMemberOnATypedScalar_RunsOnIlAndMatchesTheVm(string source, string expected)
    {
        StringWriter vmOutput = new();
        FletHost vmHost = CreateHost(vmOutput);
        FletCompilationResult vmCompilation = FletCompilation.Create(source).Compile(vmHost);
        Assert.True(vmCompilation.IsSuccess, string.Join(Environment.NewLine, vmCompilation.Diagnostics));
        FletExecutionResult vm = new FletVirtualMachine(vmCompilation.Module!, vmHost).Execute();
        Assert.True(vm.IsSuccess, vm.Error?.ToString());

        StringWriter ilOutput = new();
        FletHost ilHost = CreateHost(ilOutput);
        FletCompilationResult ilCompilation = FletCompilation.Create(source).Compile(ilHost);
        Assert.True(ilCompilation.IsSuccess, string.Join(Environment.NewLine, ilCompilation.Diagnostics));
        FletIlModuleCompilationResult il = new FletIlCompiler(ilCompilation.Module!, ilHost).CompileModule();
        Assert.True(il.IsSuccess, il.FailureReason);
        using (FletIlCompiledModule module = il.Module!)
            module.Initialize();

        Assert.Equal(expected + Environment.NewLine, vmOutput.ToString());
        Assert.Equal(vmOutput.ToString(), ilOutput.ToString());
    }

    private static FletHost CreateHost(TextWriter output) => new FletHostBuilder()
        .AddModule(new StandardFletModule(output), exposeGlobally: true)
        .Build();
}
