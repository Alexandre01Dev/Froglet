using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.StandardLibrary.Dom;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// A native program, not a library, that reaches std.json or std.dom: their strings cross as UTF-8 through
/// froglet_lib_text_from_utf8 and froglet_lib_text_to_utf8, which only a library's froglet-rt-lib.h defined, so
/// `frog run --native` failed at the link. They are the runtime's now (froglet-rt-text.h).
/// </summary>
public sealed partial class CBackendTests
{
    [Fact]
    public void AProgramReadingStdJsonStringsLinksAndAgreesWithTheVirtualMachine() => AssertVmAndNativeAgree("""
        include std.json as json;
        String s = json.parse("\"\\u00e9x\"").text;
        print(s.length);
        print(s == "éx");
        """, "2\ntrue\nstatus ok");

    // Without a page, the first DOM call fails with FLET3301 on both sides; before, the native program did not link.
    [Fact]
    public void AProgramCallingStdDomWithoutAPageLinksAndFailsAsTheVirtualMachineDoes() => AssertVmAndNativeAgree("""
        include std.dom;
        print("before");
        Element div = document.createElement("div");
        div.setAttribute("class", "x");
        print(div.getAttribute("class") ?? "");
        """, "before\nstatus FLET3301");

    /// <summary>
    /// Runs a whole program on the virtual machine and natively with std, std.json and std.dom (no page), and asserts
    /// both printed <paramref name="expected"/> and ended the same way.
    /// </summary>
    private static void AssertVmAndNativeAgree(string source, string expected)
    {
        static FletHost PageHost(TextWriter output) => new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .AddModule(new StandardDomModule())
            .AddModule(new StandardJsonModule())
            .Build();

        StringWriter output = new();
        FletHost host = PageHost(output);
        FletCompilationResult compilation = FletCompilation.Create(source, "program.flet").Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        BytecodeModule module = compilation.Module!;
        FletExecutionResult execution = new FletVirtualMachine(module, host)
            .Execute(new FletExecutionOptions { InstructionBudget = 100_000_000 });
        string onVm = output.ToString().ReplaceLineEndings("\n") +
            (execution.IsSuccess ? "status ok" : $"status {execution.Error?.Code}");
        Assert.Equal(expected, onVm);

        FletCCompilationResult emitted = new FletCCompiler(module, PageHost(TextWriter.Null)).CompileProgram();
        Assert.True(emitted.IsSuccess, $"{emitted.FailureReason} at {emitted.FailureReason?.Where}");
        if (FindCCompiler() is not { } compiler)
            return;
        Assert.Equal(expected, BuildAndRunWholeProgram(compiler, emitted));
    }
}
