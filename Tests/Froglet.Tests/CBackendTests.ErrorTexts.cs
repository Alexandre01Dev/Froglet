using Froglet.Compilation;
using Froglet.Compilation.C;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// An Error whose code or message is built at run time: the native program gives the code and message the virtual
/// machine gives, or the backend refuses the program; it never keeps a literal that was only part of the text.
/// </summary>
public sealed partial class CBackendTests
{
    // `"failure number " + str(index)` is one fused concatenation: the literal on its left must not stay the message.
    [Fact]
    public void AnErrorMessageEndingInANumberKeepsTheNumber() => AssertProgramMatches("""
        Int index = 3;
        try { throw Error("E3", "failure number " + str(index)); }
        catch (error: Error) { print(error.code, error.message); }
        """);

    // The same concatenation as the code: the literal "E" alone would be a code the program never built.
    [Fact]
    public void AnErrorCodeBuiltFromALiteralAndANumberIsNotTheLiteral()
    {
        FletCompilationResult compilation = FletCompilation.Create("""
            Int index = 3;
            try { throw Error("E" + str(index), "failure"); }
            catch (error: Error) { print(error.code); }
            """, "program.flet").Compile(Host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        FletCCompilationResult emitted = new FletCCompiler(compilation.Module!, Host).CompileProgram();
        Assert.True(!emitted.IsSuccess || !emitted.Source!.Contains("{ \"E\", \"failure\"", StringComparison.Ordinal),
            "The Error was built with the literal \"E\" as its code.");
    }
}
