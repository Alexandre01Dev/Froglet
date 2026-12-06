using Xunit;

namespace Froglet.Tests;

/// <summary>
/// <c>List.sort</c> compiled natively (froglet_list_sort) and held to the virtual machine's answer: the same order,
/// the same comparator calls in the same order, the same failure code, and no cell left alive — comparators that
/// capture, records boxed for the comparator and Strings held by count included.
/// </summary>
public sealed partial class CBackendTests
{
    [Theory]
    // The natural order: Ints (qsort), Floats with a tie between 0.0 and -0.0 kept in place, Strings by UTF-16 unit,
    // the empty and one-element lists, and a sort inside a function on its parameter.
    [InlineData("""
        List<Int> ints = [5, -3, 9, 0, 9, -3, 2, -9223372036854775807, 9223372036854775807];
        ints.sort();
        List<Float> floats = [2.5, -1.0, 0.0, -0.0, 3.25, -7.5, 1000000.5, -0.001];
        floats.sort();
        List<String> words = ["pear", "Apple", "apple", "", "Zebra", "é", "zz", "app", "日本", "€"];
        words.sort();
        List<Int> none = [];
        none.sort();
        List<String> one = ["solo"];
        one.sort();
        print(ints);
        print(floats);
        print(words);
        print(none, one, none.length, one.length);
        fun median(values: List<Int>): Int {
            values.sort();
            return values[values.length / 2];
        }
        print(median([9, 1, 8, 2, 7]));
        """)]
    // A comparator: stability on duplicate keys of value records, an unannotated lambda, a named function, the
    // calls and their order observed through a captured counter and String.
    [InlineData("""
        record Entry { key: Int, weight: Float }
        var entries = [Entry(key: 2, weight: 0.5), Entry(key: 1, weight: 1.5), Entry(key: 2, weight: 2.5),
            Entry(key: 1, weight: 3.5), Entry(key: 0, weight: 4.5), Entry(key: 2, weight: 5.5)];
        entries.sort(fun(x: Entry, y: Entry): Int { return x.key - y.key; });
        var order = "";
        for (entry in entries) { order = order + str(entry.key) + ":" + str(Int(entry.weight)) + " "; }
        print(order);
        List<Int> descending = [3, 1, 2, 3, 1];
        descending.sort(fun(a, b) => b - a);
        print(descending);
        var calls = 0;
        var seen = "";
        List<String> names = ["delta", "alpha", "charlie", "bravo", "echo", "fox"];
        names.sort(fun(a: String, b: String): Int {
            calls += 1;
            seen = seen + a.substring(0, 1) + b.substring(0, 1) + " ";
            return a.length - b.length;
        });
        print(names, calls, seen);
        fun byLength(a: String, b: String): Int { return a.length - b.length; }
        List<String> sizes = ["ccc", "a", "bb", "d", "ee"];
        sizes.sort(byLength);
        print(sizes);
        """)]
    // A tied thousand: each key twice, sorted by key, every first copy before its twin.
    [InlineData("""
        record Item { key: Int, order: Int }
        List<Item> items = [];
        for (i in 0..2000) { items.add(Item(key: i * 7919 % 1000, order: i)); }
        items.sort(fun(a: Item, b: Item): Int { return a.key - b.key; });
        var sorted = true;
        for (i in 1..2000) {
            var before = items[i - 1];
            var after = items[i];
            if (before.key > after.key || before.key == after.key && before.order > after.order) { sorted = false; }
        }
        List<Int> keys = [];
        for (i in 0..2000) { keys.add((i * 7919) % 1000); }
        keys.sort();
        List<Float> halves = [];
        for (i in 0..500) { halves.add(Float(i * 31 % 97) / 2.0); }
        halves.sort();
        var ascending = true;
        for (i in 1..500) { if (halves[i - 1] > halves[i]) { ascending = false; } }
        print(sorted, items[0].key, items[1999].key, keys[0], keys[1999], keys.length, ascending, halves[0], halves[499]);
        """)]
    // Objects, held by count: a comparator over class instances, the list released afterwards.
    [InlineData("""
        class Card {
            var rank: Int = 0;
            var name: String = "";
            init(rank: Int, name: String) { this.rank = rank; this.name = name; }
        }
        List<Card> hand = [Card(3, "c"), Card(1, "a"), Card(3, "d"), Card(2, "b")];
        hand.sort(fun(a: Card, b: Card): Int { return a.rank - b.rank; });
        var names = "";
        for (card in hand) { names = names + card.name; }
        print(names);
        """)]
    // A comparator that fails: the failure ends the program with its code, and a try catches what it threw.
    [InlineData("""
        List<Int> values = [3, 1, 2];
        try {
            values.sort(fun(a: Int, b: Int): Int {
                if (a == 2 || b == 2) { throw Error("NoTwos", "the comparator refused a two"); }
                return a - b;
            });
        } catch (error: Error) {
            print(error.code, error.message);
        }
        print(values);
        values.sort(fun(a: Int, b: Int): Int {
            if (a == 2 || b == 2) { panic("no twos"); }
            return a - b;
        });
        """)]
    // A comparator that changes the List it sorts: FLET2504.
    [InlineData("""
        List<Int> values = [3, 1, 2];
        values.sort(fun(a: Int, b: Int): Int { values.add(0); return a - b; });
        """)]
    // A comparator that answers something other than an Int: FLET3002.
    [InlineData("""
        List<Int> values = [3, 1, 2];
        Any later = fun(a, b) => "later";
        values.sort(later);
        """)]
    // The version moves: a sort inside the iteration of the list it sorts is FLET2504.
    [InlineData("""
        List<Int> values = [2, 1];
        for (value in values) { values.sort(); }
        """)]
    public void ListSortGivesTheVirtualMachinesAnswerNatively(string source) => AssertProgramMatches(source);
}
