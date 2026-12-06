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

    // A code computed at run time, with a literal or a computed message: what a function building the Errors it is
    // asked for does (an interpreter written in Froglet, a reader reporting a format error).
    [Theory]
    [InlineData("""
        Int index = 3;
        try { throw Error("E" + str(index), "failure number " + str(index)); }
        catch (error: Error) { print(error.code, error.message); }
        """)]
    [InlineData("""
        fun formatError(code: String, message: String, offset: Int): Error {
            if (offset >= 0) {
                return Error(code, "${message} (at byte ${offset})");
            }
            return Error(code, message);
        }
        for (offset in [-1, 12]) {
            try { throw formatError("FLET6001", "the file ends early.", offset); }
            catch (error: Error) { print(error.code, error.message); }
        }
        """)]
    [InlineData("""
        fun failWith(code: String): Error {
            return Error(code, "a literal message");
        }
        try { throw failWith("MOD" + str(7)); }
        catch (error: Error) { print(error.code, error.message); }
        throw failWith("UNCAUGHT");
        """)]
    public void AnErrorCodeComputedAtRunTimeIsTheOneTheVirtualMachineGives(string source) =>
        AssertProgramMatches(source);

    // A computed code the native runtime keeps for its own uncatchable failures: the virtual machine catches it as any
    // other; natively it could not be caught, so the program stops with FLET9032 rather than take another path.
    [Fact]
    public void AComputedCodeTheRuntimeKeepsStopsTheProgram() => AssertProgramMatches("""
        fun failWith(code: String): Error {
            return Error(code, "taken");
        }
        try { throw failWith("FLET" + str(9030)); }
        catch (error: Error) { print("caught", error.code); }
        """, nativeExpected: "status FLET9032");
}
