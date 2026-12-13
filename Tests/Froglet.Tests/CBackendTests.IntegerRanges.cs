using System.Text.RegularExpressions;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Integer arithmetic whose operands' ranges keep the result inside Int64 is emitted without its overflow test;
/// arithmetic that can still overflow keeps it, and fails as the virtual machine does.
/// </summary>
public sealed partial class CBackendTests
{
    [Fact]
    public void ArithmeticUnderABranchThatBoundsItsOperandHasNoOverflowTest()
    {
        const string source = """
            fun fib(n: Int): Int {
                if (n < 2) {
                    return n;
                }
                return fib(n - 1) + fib(n - 2);
            }

            fun kernel(iterations: Int): Int {
                Int checksum = 0;
                Int index = 0;
                while (index < iterations) {
                    checksum += fib(10 + index % 8);
                    index += 1;
                }
                return checksum;
            }

            print(kernel(20));
            """;
        AssertVmAndNativeAgree(source, "8705\nstatus ok");
        string emitted = EmittedProgram(source);
        string fib = FunctionBody(emitted, "fib");
        Assert.DoesNotContain("froglet_try_sub_i64", fib);
        Assert.Single(Regex.Matches(fib, "froglet_try_add_i64"));
        string kernel = FunctionBody(emitted, "kernel");
        // `10 + index % 8` is within [3, 17]; only the running checksum can still overflow.
        Assert.Single(Regex.Matches(kernel, "froglet_try_add_i64"));
    }

    [Fact]
    public void ArithmeticThatCanStillOverflowKeepsItsTestAtTheEdgeOfTheRange()
    {
        const string source = """
            fun belowTheTop(n: Int): Int {
                if (n > 9223372036854775806) {
                    return 0;
                }
                return n + 1;
            }

            fun atTheTop(n: Int): Int {
                if (n >= 0) {
                    return n + 1;
                }
                return 0;
            }

            print(belowTheTop(9223372036854775806));
            print(belowTheTop(9223372036854775807));
            print(atTheTop(9223372036854775806));
            print(atTheTop(9223372036854775807));
            """;
        AssertVmAndNativeAgree(source, "9223372036854775807\n0\n9223372036854775807\nstatus FLET2003");
        string emitted = EmittedProgram(source);
        Assert.DoesNotContain("froglet_try_add_i64", FunctionBody(emitted, "belowTheTop"));
        Assert.Contains("froglet_try_add_i64", FunctionBody(emitted, "atTheTop"));
    }

    [Fact]
    public void ALoopThatWidensItsCounterStillChecksWhatCanOverflow()
    {
        const string source = """
            fun kernel(start: Int): Int {
                Int value = start;
                Int steps = 0;
                while (steps < 5) {
                    value = value * 3 - 1;
                    steps += 1;
                }
                Int small = steps * 2 - 1;
                return value + small;
            }

            print(kernel(4));
            print(kernel(3074457345618258602));
            """;
        AssertVmAndNativeAgree(source, "860\nstatus FLET2003");
        string kernel = FunctionBody(EmittedProgram(source), "kernel");
        Assert.Contains("froglet_try_mul_i64", kernel);
    }
}
