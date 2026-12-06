using Xunit;

namespace Froglet.Tests;

/// <summary>
/// <c>for (key, value in map)</c> compiled natively, held to the virtual machine's answer as the other collection
/// programs are: a Map's values read in place at each position, a SortedMap's through the cursor its keys moved, a
/// PersistentMap's beside each flattened key, and FLET2504 when the map changes under the loop.
/// </summary>
public sealed partial class CBackendTests
{
    [Theory]
    [InlineData("""
        Map<String, Int> stock = {apples: 3, pears: 0, plums: 7};
        stock.remove("pears");
        stock["figs"] = 2;
        stock["apples"] = 4;
        var total = 0;
        for (fruit, count in stock) {
            print(fruit, count);
            total = total + count * fruit.length;
        }
        print("total", total);
        Map<Int, String> names = {};
        for (i in 0..500) { names[i * 7 % 503] = "n" + str(i); }
        for (i in 0..250) { names.remove(i * 2); }
        var checksum = 0;
        for (key, name in names) { checksum = (checksum * 31 + key + name.length) % 1000003; }
        print(names.length, checksum);
        """)]
    [InlineData("""
        var timeline = SortedMap<Int, String>();
        for (i in 0..3000) { timeline[(i * 7919) % 10007] = "e" + str(i % 97); }
        for (i in 0..1000) { timeline.remove((i * 31) % 10007); }
        var checksum = 0;
        var previous = -1;
        var ordered = true;
        for (time, what in timeline) {
            ordered = ordered && time > previous;
            previous = time;
            checksum = (checksum * 31 + time + what.length) % 1000003;
        }
        print(timeline.length, ordered, checksum);
        """)]
    [InlineData("""
        var prices = PersistentMap<String, Int>();
        for (i in 0..300) { prices = prices.set("item" + str(i), i * 3); }
        var sum = 0;
        var lengths = 0;
        for (item, price in prices) {
            sum = sum + price;
            lengths = lengths + item.length;
        }
        print(prices.length, sum, lengths);
        """)]
    [InlineData("""
        Map<String, Int> stock = {apples: 1, pears: 2};
        for (fruit, count in stock) {
            print(fruit, count);
            stock[fruit] = count + 1;
        }
        """)]
    public void AKeyValueLoopGivesTheVirtualMachinesAnswerNatively(string source) => AssertProgramMatches(source);

    [Fact]
    public void TheKeyValueCorpusProgramRunsNatively() =>
        AssertProgramMatches(File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Tests", "Froglet.Corpus",
            "programs", "for-key-value.flet")));
}
