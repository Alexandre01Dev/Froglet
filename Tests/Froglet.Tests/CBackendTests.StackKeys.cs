using System.Text.RegularExpressions;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Strings built per iteration that stay in the frame: a map key looked up and stored, which the map copies off the
/// stack only when it adds it, and a string handed through an interpolation's <c>str</c>.
/// </summary>
public sealed partial class CBackendTests
{
    [Fact]
    public void AMapKeyBuiltPerLookupIsBuiltOnTheStackAndCopiedWhenTheMapAddsIt()
    {
        const string source = """
            fun count(iterations: Int): Map<String, Int> {
                Map<String, Int> totals = Map<String, Int>();
                Int index = 0;
                while (index < iterations) {
                    String key = "k" + str(index % 5);
                    if (totals.containsKey(key)) {
                        totals[key] = totals[key] + index;
                    } else {
                        totals[key] = index;
                    }
                    index += 1;
                }
                return totals;
            }

            Map<String, Int> totals = count(23);
            for (key in totals) {
                print(key + "=" + str(totals[key]));
            }
            print(totals.length);
            """;
        AssertVmAndNativeAgree(source, "k0=50\nk1=55\nk2=60\nk3=42\nk4=46\n5\nstatus ok");
        Assert.Matches(new Regex(@"froglet_text_concat_i64\([^;]*&x\d+_buffer, status\)"), EmittedProgram(source));
    }

    [Fact]
    public void AMapKeyLongerThanAStackBufferStillWorks()
    {
        const string source = """
            Map<String, Int> seen = Map<String, Int>();
            String stem = "a key that is longer than the seventy-two bytes a stack buffer holds, so it goes to the heap ";
            Int index = 0;
            while (index < 6) {
                String key = stem + str(index % 3);
                seen[key] = index;
                index += 1;
            }
            for (key in seen) {
                print(key.length + seen[key]);
            }
            """;
        AssertVmAndNativeAgree(source, "97\n98\n99\nstatus ok");
    }

    [Fact]
    public void AStringInterpolatedRightAfterItIsBuiltStaysOnTheStack()
    {
        const string source = """
            fun total(iterations: Int): Int {
                Int checksum = 0;
                Int index = 0;
                while (index < iterations) {
                    String name = "frog" + str(index % 1000);
                    String label = "${name}:${index % 7}";
                    checksum += label.length;
                    if (label.contains("7")) {
                        checksum += 1;
                    }
                    index += 1;
                }
                return checksum;
            }

            print(total(120));
            """;
        AssertVmAndNativeAgree(source, "991\nstatus ok");
        string emitted = EmittedProgram(source);
        Assert.Matches(new Regex(@"froglet_text_concat_i64\([^;]*&x\d+_buffer, status\)"), emitted);
        Assert.DoesNotMatch(new Regex(@"froglet_text_concat_i64\([^;]*NULL, status\)"), emitted);
    }
}
