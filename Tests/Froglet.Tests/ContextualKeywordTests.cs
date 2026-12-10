using Xunit;
using static Froglet.Tests.TypeSystemTestKit;

namespace Froglet.Tests;

/// <summary>
/// `on` begins an event handler only where a statement begins; where only a name can stand it is a name: an enum
/// variant (lily.app's `enum Power { on, off }`), a member after a dot, a contextual `.on`, a match arm.
/// </summary>
public sealed class ContextualKeywordTests
{
    [Fact]
    public void OnIsAnEnumVariantWhereverAVariantNameStands()
    {
        AssertBothBackendsPrint("""
            enum Power { on, off, dimmed(Int) }
            fun flip(power: Power): Power {
                return match (power) {
                    .on => Power.off,
                    Power.off => .on,
                    dimmed(level) => if (level > 5) Power.on else Power.off
                };
            }
            Power lamp = .on;
            print(str(lamp));
            print(str(flip(lamp)));
            print(str(flip(Power.off) == Power.on));
            print(str(flip(Power.dimmed(9))));
            print(str(match (lamp) { on => 1, _ => 0 }));
            """, "on\noff\ntrue\non\n1\n");
    }

    [Fact]
    public void OnStillBeginsAnEventHandlerAtTheStartOfAStatement()
    {
        Compile("""
            event ping(value: Int);
            enum Power { on, off }
            on ping(value) {
                print("ping " + str(value) + " " + str(Power.on));
            }
            """);
    }

    [Fact]
    public void TwoEnumsMayBothNameAVariantOn()
    {
        Compile("""
            enum Mode { on, off }
            enum Other { off, on }
            Mode m = Mode.on;
            Other o = .on;
            print(str(m) + str(o));
            """);
    }
}
