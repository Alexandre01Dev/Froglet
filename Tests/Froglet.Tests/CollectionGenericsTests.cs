using Froglet.Compilation;
using Xunit;
using static Froglet.Tests.CollectionTypeTests;

namespace Froglet.Tests;

/// <summary>
/// The collections under A7's simple generics: constructions whose type arguments are inferred, generic functions
/// over them, erased contracts, and joins that respect each collection's variance.
/// </summary>
public sealed class CollectionGenericsTests
{
    [Fact]
    public void Construction_InfersTypeArgumentsFromTheSourceOrTheContext()
    {
        AssertSameOnVmAndIl("""
            Set<Int> seen = Set();
            seen.add(3);
            SortedMap<String, Int> scores = SortedMap();
            scores["frog"] = 4;
            var history = PersistentList([1, 2, 3]);
            var lookup = PersistentMap({hp: 3, mp: 1});
            Int third = history[2];
            Int hp = lookup["hp"];
            var anything = Deque();
            anything.pushBack("text");
            anything.pushBack(1);
            print(seen, scores, history.add(4), hp, third, anything);
            """,
            "Set{3} SortedMap{frog: 4} PersistentList[1, 2, 3, 4] 3 3 Deque[text, 1]\n");

        FletCompilationResult typed = Compile("""
            Set<Int> seen = Set();
            seen.add("wrong");
            var history = PersistentList([1, 2, 3]);
            String wrong = history[0];
            var lookup = PersistentMap({hp: 3});
            String alsoWrong = lookup["hp"];
            var free = Set();
            free.add("anything");
            free.add(1);
            """);
        Assert.Single(typed.Diagnostics, diagnostic => diagnostic.Code == "FLET1226");
        Assert.Equal(2, typed.Diagnostics.Count(diagnostic => diagnostic.Code == "FLET1215"));
    }

    [Fact]
    public void GenericFunctions_TakeAndReturnTheCollections()
    {
        AssertSameOnVmAndIl("""
            fun drain<T>(queue: Deque<T>): List<T> {
                List<T> drained = [];
                while (queue.length > 0) {
                    drained.add(queue.popFront());
                }
                return drained;
            }
            fun lowest<T>(set: SortedSet<T>): T {
                return set.first;
            }
            fun snapshot<T>(items: List<T>): PersistentList<T> {
                return PersistentList(items);
            }
            Deque<Int> queue = Deque();
            queue.pushBack(1);
            queue.pushBack(2);
            List<Int> drained = drain(queue);
            Int first = drained[0];
            SortedSet<String> names = SortedSet();
            names.add("toad");
            names.add("frog");
            String low = lowest(names);
            PersistentList<Int> kept = snapshot(drained);
            print(drained, first, low, kept, queue.length);
            """, "[1, 2] 1 frog PersistentList[1, 2] 0\n");

        FletCompilationResult wrong = Compile("""
            fun lowest<T>(set: SortedSet<T>): T {
                return set.first;
            }
            SortedSet<String> names = SortedSet();
            Int notAString = lowest(names);
            """);
        Assert.Contains(wrong.Diagnostics, diagnostic => diagnostic.Code == "FLET1215");
    }

    [Fact]
    public void Joins_WidenPersistentCollectionsButNotMutableOnes()
    {
        FletCompilationResult persistent = Compile("""
            var condition = true;
            PersistentList<Int> integers = PersistentList([1]);
            PersistentList<Number> numbers = PersistentList<Number>([2.5]);
            PersistentList<Number> joined = if (condition) integers else numbers;
            """);
        Assert.True(persistent.IsSuccess, FormatDiagnostics(persistent));

        FletCompilationResult mutable = Compile("""
            var condition = true;
            Set<Int> integers = Set();
            Set<Number> numbers = Set();
            Set<Number> joined = if (condition) integers else numbers;
            """);
        Assert.False(mutable.IsSuccess);
    }

    [Fact]
    public void InferredConstruction_IsARealTimeAllocation()
    {
        FletCompilationResult compilation = CompileWithGame("""
            on game.update(dt) {
                Set<Int> fresh = Set();
                var copy = PersistentList([1, 2]);
            }
            """);
        Assert.Equal(3, compilation.Diagnostics.Count(diagnostic => diagnostic.Code == "FLET5004"));
    }
}
