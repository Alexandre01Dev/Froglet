using Froglet.Bytecode;
using Froglet.Compilation.C;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// What the C backend refused in the self-hosted compiler (Tools/FletSelfHost), one construct a test, each in a few
/// lines: the program must compile as C and give the virtual machine's answers.
/// </summary>
public sealed partial class CBackendTests
{
    /// <summary>
    /// A <c>List&lt;UInt8&gt;?</c> indexed after a null test (<c>if (bytes == null) return …; bytes[0]</c>), as the
    /// self-hosted compiler's readAllText does: FLETC1510 "indexing into 'List&lt;UInt8&gt;?'" before.
    /// </summary>
    [Fact]
    public void ANullableListIndexedAfterANullTestCompilesAsC()
    {
        const string source = """
            fun bytesOf(empty: Bool): List<UInt8>? {
                if (empty) {
                    return null;
                }
                List<UInt8> all = [];
                all.add(7);
                all.add(239);
                return all;
            }
            fun first(empty: Bool): Int {
                List<UInt8>? bytes = bytesOf(empty);
                if (bytes == null) {
                    return -1;
                }
                return bytes[0] + bytes[bytes.length - 1];
            }
            print(first(false), first(true));
            """;

        Assert.Equal("""
            246 -1
            status ok
            """.ReplaceLineEndings("\n"), RunWholeProgramOnVm(source, out BytecodeModule module));
        FletCCompilationResult program = new FletCCompiler(module, Host).CompileProgram();
        Assert.True(program.IsSuccess, program.FailureReason?.ToString());
        AssertTiersAgree(source);
    }
}
