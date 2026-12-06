using Froglet.Compilation;
using Xunit;
using static Froglet.Tests.CollectionTypeTests;

namespace Froglet.Tests;

/// <summary>
/// <c>List.sort()</c> and <c>List.sort(compare)</c> (FROGLET_SPEC.md §5, Lists): in place, ascending, stable. Every
/// program runs on the virtual machine and on the typed IL tier, which must agree on the output, on the number of
/// comparator calls (both run the same merge sort) and on the error code. The native C backend is held to the same
/// programs in CBackendTests.ListSort.cs, the web build in WebBuildTests.
/// </summary>
public sealed class ListSortTests
{
    [Fact]
    public void NaturalOrder_SortsIntsFloatsAndStringsEmptyAndSingleLists()
    {
        AssertSameOnVmAndIl("""
            List<Int> ints = [5, -3, 9, 0, 9, -3, 2, -9223372036854775807, 9223372036854775807];
            ints.sort();
            print(ints);
            List<Float> floats = [2.5, -1.0, 0.0, -0.0, 3.25, -7.5, 1000000.5, -0.001];
            floats.sort();
            print(floats);
            List<String> words = ["pear", "Apple", "apple", "", "Zebra", "é", "zz", "app"];
            words.sort();
            print(words);
            List<Int> none = [];
            none.sort();
            List<String> one = ["solo"];
            one.sort();
            List<Float> single = [4.5];
            single.sort();
            print(none, one, single, none.length, one.length);
            """,
            "[-9223372036854775807, -3, -3, 0, 2, 5, 9, 9, 9223372036854775807]\n" +
            "[-7.5, -1, -0.001, 0, -0, 2.5, 3.25, 1000000.5]\n" +
            "[, Apple, Zebra, app, apple, pear, zz, é]\n" +
            "[] [solo] [4.5] 0 1\n");
    }

    [Fact]
    public void NaturalOrder_ComparesIntsAndFloatsExactlyAndKeepsTiesInPlace()
    {
        // An Int and a Float compare by value, exactly: 2^53 + 1 stays above 2^53.0, and 2 ties with 2.0, which then
        // keep their order (the Float first here, the Int first in the second list).
        AssertSameOnVmAndIl("""
            List<Number> mixed = [3, 2.0, 1.5, 2, -2, 9007199254740993, 9007199254740992.0, 9007199254740992];
            mixed.sort();
            print(mixed);
            List<Number> again = [2, 2.0, 1];
            again.sort();
            print(again, typeOf(again[1]), typeOf(again[2]));
            List raw = ["b", "a", "c"];
            raw.sort();
            print(raw);
            """,
            "[-2, 1.5, 2, 2, 3, 9007199254740992, 9007199254740992, 9007199254740993]\n" +
            "[1, 2, 2] Int Float\n" +
            "[a, b, c]\n");
    }

    [Fact]
    public void Comparator_IsStableAndCalledTheSameWayOnEveryTier()
    {
        AssertSameOnVmAndIl("""
            record Entry { key: Int, tag: String }
            var entries = [Entry(key: 2, tag: "a"), Entry(key: 1, tag: "b"), Entry(key: 2, tag: "c"),
                Entry(key: 1, tag: "d"), Entry(key: 0, tag: "e"), Entry(key: 2, tag: "f")];
            entries.sort(fun(x: Entry, y: Entry): Int { return x.key - y.key; });
            var tags = "";
            for (entry in entries) { tags = tags + entry.tag; }
            print(tags);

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

            List<Int> empty = [];
            empty.sort(fun(a: Int, b: Int): Int { print("called"); return 0; });
            List<Int> lone = [7];
            lone.sort(fun(a: Int, b: Int): Int { print("called"); return 0; });
            print(empty, lone);
            """,
            "ebdacf\n" +
            "[3, 3, 2, 1, 1]\n" +
            "[fox, echo, delta, alpha, bravo, charlie] 7 da cb ef db ab df de \n" +
            "[a, d, bb, ee, ccc]\n" +
            "[] [7]\n");
    }

    [Fact]
    public void Comparator_KeepsATiedThousandInTheirOriginalOrder()
    {
        // A scramble of 0..999 with each key present twice: sorted by key, every first copy must precede its twin.
        AssertSameOnVmAndIl("""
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
            print(sorted, items[0].key, items[1999].key, keys[0], keys[1999], keys.length);
            """,
            "true 0 999 0 999 2000\n");
    }

    [Fact]
    public void Comparator_FailurePropagatesAndLeavesTheListAsItWas()
    {
        AssertSameOnVmAndIl("""
            List<Int> values = [3, 1, 2];
            values.sort(fun(a: Int, b: Int): Int {
                if (a == 2 || b == 2) { panic("no twos"); }
                return a - b;
            });
            """, string.Empty, "FLET2010");

        AssertSameOnVmAndIl("""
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
            """,
            "NoTwos the comparator refused a two\n[3, 1, 2]\n");
    }

    [Fact]
    public void Comparator_ThatChangesTheListOrAnswersNoIntFails()
    {
        AssertSameOnVmAndIl("""
            List<Int> values = [3, 1, 2];
            values.sort(fun(a: Int, b: Int): Int { values.add(0); return a - b; });
            """, string.Empty, "FLET2504");

        AssertSameOnVmAndIl("""
            List<Int> values = [3, 1, 2];
            Any later = fun(a, b) => "later";
            values.sort(later);
            """, string.Empty, "FLET3002");

        AssertSameOnVmAndIl("""
            List<Int> values = [3, 1, 2];
            Any notAFunction = 5;
            values.sort(notAFunction);
            """, string.Empty, "FLET2028");

        AssertSameOnVmAndIl("""
            List<Int> values = [];
            Any three = fun(a: Int, b: Int, c: Int): Int { return 0; };
            values.sort(three);
            """, string.Empty, "FLET2029");
    }

    [Fact]
    public void NaturalOrder_RefusesWhatItCannotOrderAtRunTime()
    {
        AssertSameOnVmAndIl("""
            List<Any> mixed = [1, "one"];
            mixed.sort();
            """, string.Empty, "FLET2508");
        AssertSameOnVmAndIl("""
            List<Any> flags = [true];
            flags.sort();
            """, string.Empty, "FLET2508");
    }

    [Fact]
    public void SortMovesTheVersionAnIterationWatches()
    {
        AssertSameOnVmAndIl("""
            List<Int> values = [2, 1];
            for (value in values) { values.sort(); }
            """, string.Empty, "FLET2504");
    }

    [Fact]
    public void TheCheckerRefusesWhatCannotBeSortedAndAcceptsComparatorsItCanCall()
    {
        static IEnumerable<string> Codes(string source) =>
            Compile(source).Diagnostics.Select(diagnostic => diagnostic.Code);

        Assert.Contains("FLET1249", Codes("List<Bool> flags = [true];\nflags.sort();"));
        Assert.Contains("FLET1249", Codes("record P { x: Int }\nList<P> points = [];\npoints.sort();"));
        Assert.Contains("FLET1216", Codes("List<Int> xs = [1];\nxs.sort(3);"));
        Assert.Contains("FLET1216", Codes("List<Int> xs = [1];\nxs.sort(fun(a: String, b: String): Int { return 0; });"));
        Assert.Contains("FLET1216", Codes("List<Int> xs = [1];\nxs.sort(fun(a: Int): Int { return 0; });"));
        Assert.Contains("FLET1216", Codes("List<Int> xs = [1];\nxs.sort(fun(a: Int, b: Int): String { return \"\"; });"));
        Assert.Contains("FLET1289", Codes("List<Int> xs = [1];\nReadList<Int> view = xs;\nview.sort();"));

        foreach (string accepted in (string[])[
                     "List<Int> xs = [2, 1];\nxs.sort();",
                     "List<Float> xs = [2.0, 1.0];\nxs.sort();",
                     "List<String> xs = [\"b\"];\nxs.sort();",
                     "List<Number> xs = [2, 1.5];\nxs.sort();",
                     "List<Duration> xs = [2s, 1s];\nxs.sort();",
                     "List<Int> xs = [2, 1];\nxs.sort(fun(a, b) => a - b);",
                     "List<Int> xs = [2, 1];\nxs.sort(fun(a: Any, b: Number): Int { return 0; });",
                     "fun order(a: Int, b: Int): Int { return a - b; }\nList<Int> xs = [2, 1];\nxs.sort(order);",
                     "record P { x: Int }\nList<P> ps = [];\nps.sort(fun(a: P, b: P): Int { return a.x - b.x; });",
                     "fun sorted<T>(items: List<T>): List<T> { items.sort(); return items; }"])
        {
            FletCompilationResult compilation = Compile(accepted);
            Assert.True(compilation.IsSuccess, accepted + "\n" + FormatDiagnostics(compilation));
        }
    }
}
