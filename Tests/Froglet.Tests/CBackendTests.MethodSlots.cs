using Xunit;

namespace Froglet.Tests;

/// <summary>
/// A method called on a receiver whose class is known only at run time, through the slot every class's method of
/// that name shares: each argument is checked against the parameters of the method the receiver runs, as the
/// virtual machine checks them, never against the first class's (canon.math's Decimal.plus ran as if it were
/// BigInt.plus's and failed with FLET2005).
/// </summary>
public sealed partial class CBackendTests
{
    [Theory]
    // The receiver comes out of a Result, so its class is not known statically: Weight.plus must accept a Weight.
    [InlineData("""
        class Money {
            var cents: Int = 0;
            init(cents: Int) { this.cents = cents; }
            fun plus(other: Money): Money { return Money(this.cents + other.cents); }
        }
        class Weight {
            var grams: Int = 0;
            init(grams: Int) { this.grams = grams; }
            fun plus(other: Weight): Weight { return Weight(this.grams + other.grams); }
        }
        fun heavier(grams: Int): Result<Weight, String> {
            return if (grams >= 0) Ok(Weight(grams)) else Err("negative");
        }
        fun total(): Int {
            Weight base = Weight(5);
            Weight sum = match (heavier(7)) { Ok(found) => found.plus(base), Err(_) => base };
            Money money = match (Ok(Money(3))) { Ok(found) => found.plus(Money(4)), Err(_) => Money(0) };
            return sum.grams * 100 + money.cents;
        }
        print(total());
        Int result = total();
        """)]
    public void ADispatchedMethodChecksItsOwnParameters(string source) => AssertProgramMatchesVirtualMachine(source);
}
