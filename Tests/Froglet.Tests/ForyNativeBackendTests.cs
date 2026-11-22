using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Hosting;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The native C backend and fory. A host native is emitted natively only through a C implementation registered
/// in CNativeFunctions, and fory has none yet (Froglet.Fory/README.md, "Native C"), so a function that calls
/// fory is refused as a whole with a FLETC15xx reason — never emitted half-way, never a crash — and runs on the
/// VM or IL instead. This test pins that until a C encoder lands and turns it into round trips.
/// </summary>
public sealed class ForyNativeBackendTests
{
    [Fact]
    public void AFunctionCallingFory_IsRefusedByTheCBackendWithAReason()
    {
        FletHost host = ForyTestRunner.CreateHost(TextWriter.Null);
        FletCompilationResult compilation = FletCompilation.Create("""
            record Point { x: Int, y: Int }
            fun kernel(n: Int): Int {
                List<UInt8> bytes = fory.encode(Point(x: n, y: n));
                return bytes.length;
            }
            fun plain(n: Int): Int { return n * 2; }
            """).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));

        FletCCompilationResult refused = new FletCCompiler(compilation.Module!, host).CompileFunction("kernel");
        Assert.False(refused.IsSuccess);
        Assert.StartsWith("FLETC15", refused.FailureReason!.Code);

        // The rest of the program is unaffected: a function that does not call fory still goes native.
        Assert.True(new FletCCompiler(compilation.Module!, host).CompileFunction("plain").IsSuccess);
    }
}
