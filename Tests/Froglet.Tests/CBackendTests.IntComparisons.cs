using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

public sealed partial class CBackendTests
{
    /// <summary>
    /// Two Ints order as Ints on every tier, typed or dynamic: beyond 2^53 two neighbours round to one double, so
    /// reading them as Floats said 922337203685477580 > 922337203685477579 was false. An Int against a Float still
    /// compares as two doubles, as C# and C compare a long with a double. Each pair is tried with every operator,
    /// both ways round, as globals (the plain comparison), as locals in an <c>if</c> (the fused compare-and-jump),
    /// against a constant, through computed operands, and as <c>Any</c> (the dynamic comparison of each tier).
    /// </summary>
    [Fact]
    public void IntsBeyondTwoToTheFiftyThreeAndNearTheEndsOfInt64OrderExactlyOnEveryTier()
    {
        const string source = """
            fun bits(a: Int, b: Int): Int {
                var r = 0;
                if (a < b) { r = r + 1; }
                if (a <= b) { r = r + 2; }
                if (a > b) { r = r + 4; }
                if (a >= b) { r = r + 8; }
                if (a == b) { r = r + 16; }
                if (a != b) { r = r + 32; }
                return r;
            }
            fun computed(a: Int, b: Int): Int {
                var r = 0;
                if (a + 0 < b + 0) { r = r + 1; }
                if (a + 0 <= b + 0) { r = r + 2; }
                if (a + 0 > b + 0) { r = r + 4; }
                if (a + 0 >= b + 0) { r = r + 8; }
                return r;
            }
            fun dynamic(a: Any, b: Any): Int {
                var r = 0;
                if (a < b) { r = r + 1; }
                if (a <= b) { r = r + 2; }
                if (a > b) { r = r + 4; }
                if (a >= b) { r = r + 8; }
                if (a == b) { r = r + 16; }
                if (a != b) { r = r + 32; }
                return r;
            }
            fun againstConstant(a: Int): Int {
                var r = 0;
                if (a < 9007199254740993) { r = r + 1; }
                if (a <= 9007199254740992) { r = r + 2; }
                if (a > 9007199254740992) { r = r + 4; }
                if (a >= 9007199254740993) { r = r + 8; }
                return r;
            }
            var a = 922337203685477580;
            var b = 922337203685477579;
            print(a < b, a <= b, a > b, a >= b, a == b, a != b);
            var big = 9007199254740993;
            var edge = 9007199254740992;
            print(big < edge, big <= edge, big > edge, big >= edge, big == edge, big != edge);
            print(edge < big, edge <= big, edge > big, edge >= big, edge == big, edge != big);
            var top = 9223372036854775807;
            var belowTop = 9223372036854775806;
            var bottom = -9223372036854775807 - 1;
            var aboveBottom = -9223372036854775807;
            print(bits(big, edge), bits(edge, big), bits(big, big), bits(a, b), bits(b, a));
            print(bits(top, belowTop), bits(belowTop, top), bits(bottom, aboveBottom), bits(aboveBottom, bottom),
                bits(bottom, top), bits(top, top), bits(bottom, bottom));
            print(computed(big, edge), computed(edge, big), computed(top, belowTop), computed(bottom, aboveBottom));
            print(dynamic(big, edge), dynamic(edge, big), dynamic(big, big), dynamic(top, belowTop),
                dynamic(belowTop, top), dynamic(bottom, aboveBottom), dynamic(aboveBottom, bottom));
            print(againstConstant(edge), againstConstant(big));
            Float twoToTheFiftyThree = 9007199254740992.0;
            // The Float on the left: natively an Int on the left of a Float is refused (FLETC1508), not compared.
            print(twoToTheFiftyThree < big, twoToTheFiftyThree <= big, twoToTheFiftyThree == big,
                9223372036854775807.0 > top, 9223372036854775807.0 <= top);
            print(dynamic(big, twoToTheFiftyThree), dynamic(twoToTheFiftyThree, big));
            """;

        Assert.Equal("""
            false false true true false true
            false false true true false true
            true true false false false true
            44 35 26 44 35
            44 35 35 44 35 26 26
            12 3 12 3
            44 35 26 44 35 35 44
            3 12
            false true true false true
            26 26
            status ok
            """.ReplaceLineEndings("\n"), RunWholeProgramOnVm(source, out _));

        // The comparison helper below skips the IL tier when it cannot compile the program; this one must.
        FletHost ilHost = new FletHostBuilder().AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true).Build();
        Assert.True(new FletIlCompiler(FletCompilation.Create(source, "program.flet").Compile(ilHost).Module!, ilHost)
            .CompileModule().IsSuccess);
        AssertTiersAgree(source);
    }
}
