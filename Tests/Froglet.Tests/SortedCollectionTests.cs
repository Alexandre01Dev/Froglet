using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Hosting;
using Froglet.Runtime;
using Xunit;
using static Froglet.Tests.CollectionTypeTests;

namespace Froglet.Tests;

/// <summary>
/// <c>SortedMap&lt;K, V&gt;</c> and <c>SortedSet&lt;T&gt;</c> as the language sees them, on both backends; the tree
/// itself is held to its invariants in <see cref="SortedTableTests"/>.
/// </summary>
public sealed class SortedCollectionTests
{
    [Fact]
    public void SortedMap_KeepsKeysInOrderWithRangeQueriesOnBothBackends()
    {
        AssertSameOnVmAndIl("""
            SortedMap<Int, String> events = SortedMap<Int, String>();
            events[30] = "boss";
            events[10] = "start";
            events.set(20, "chest");
            events[25] = "trap";
            print(events, events.first, events.last, events.length);
            print(events.floor(22) ?? -1, events.ceiling(22) ?? -1, events.floor(5) ?? -1, events.range(10, 26));
            print(events.get(25) ?? "none", events.get(99, "missing"), events[20], events.containsKey(30));
            for (time in events) {
                print(time, events[time]);
            }
            print(events.remove(25), events.remove(25), events);
            events.clear();
            print(events.length, events);
            """,
            "SortedMap{10: start, 20: chest, 25: trap, 30: boss} 10 30 4\n" +
            "20 25 -1 PersistentList[10, 20, 25]\n" +
            "trap missing chest true\n" +
            "10 start\n20 chest\n25 trap\n30 boss\n" +
            "true false SortedMap{10: start, 20: chest, 30: boss}\n" +
            "0 SortedMap{}\n");
    }

    [Fact]
    public void SortedSet_OrdersStringsOrdinallyAndNumbersExactly()
    {
        AssertSameOnVmAndIl("""
            SortedSet<String> names = SortedSet<String>();
            for (name in ["toad", "frog", "newt", "frog", "Axolotl"]) {
                names.add(name);
            }
            print(names, names.first, names.last, names.contains("newt"), names.ceiling("g") ?? "", names.range("b", "o"));
            SortedSet<Number> numbers = SortedSet<Number>();
            numbers.add(2.5);
            numbers.add(1);
            numbers.add(2);
            print(numbers.add(1.0), numbers, numbers.floor(2.4) ?? 0);
            var count = 0;
            for (value in numbers) {
                count = count + 1;
                if (value > 2) {
                    numbers.add(3);
                }
            }
            """,
            "SortedSet{Axolotl, frog, newt, toad} Axolotl toad true newt PersistentList[frog, newt]\n" +
            "false SortedSet{1, 2, 2.5} 2\n",
            "FLET2504");
    }

    [Fact]
    public void SortedCollections_RefuseKeysTheyCannotOrder()
    {
        AssertSameOnVmAndIl("""
            SortedSet<Any> mixed = SortedSet<Any>();
            mixed.add(1);
            mixed.add("one");
            """, string.Empty, "FLET2508");
        AssertSameOnVmAndIl("""
            SortedMap<Any, Int> map = SortedMap<Any, Int>();
            map["key"] = 1;
            map[2] = 2;
            """, string.Empty, "FLET2508");
        AssertSameOnVmAndIl("""
            SortedMap<Number, Int> map = SortedMap<Number, Int>();
            map[0.0 / 1.0] = 1;
            print(map.first);
            SortedSet<Int> empty = SortedSet<Int>();
            print(empty.last);
            """, "0\n", "FLET2507");

        FletCompilationResult compilation = Compile("""
            record Point { x: Int, y: Int }
            SortedSet<Bool> flags = SortedSet<Bool>();
            SortedMap<Point, Int> byPoint = SortedMap<Point, Int>();
            SortedMap<List<Int>, Int> byList = SortedMap<List<Int>, Int>();
            SortedSet<Int?> optional = SortedSet<Int?>();
            SortedSet<Float> fine = SortedSet<Float>();
            SortedMap<String, Point> alsoFine = SortedMap<String, Point>();
            fine.add("wrong");
            alsoFine.set(1, Point(x: 0, y: 0));
            String key = alsoFine.first;
            Int notAKey = alsoFine.first;
            """);
        string[] codes = [.. compilation.Diagnostics.Select(diagnostic => diagnostic.Code)];
        Assert.Equal(4 * 2, codes.Count(code => code == "FLET1249")); // the declared type and the construction
        Assert.Single(codes, code => code == "FLET1226");
        Assert.Equal(2, codes.Count(code => code == "FLET1215"));
    }

    [Fact]
    public void SortedCollections_FollowTheRealTimeRules()
    {
        FletCompilationResult growing = CompileWithGame("""
            var set = SortedSet<Int>();
            var map = SortedMap<Int, Int>();
            on game.update(dt) {
                set.add(1);
                map.set(1, 1);
                map[2] = 2;
                var keys = map.range(0, 10);
                SortedSet<Int> declared;
            }
            """);
        Assert.Equal(5, growing.Diagnostics.Count(diagnostic => diagnostic.Code == "FLET5004"));

        FletCompilationResult reading = CompileWithGame("""
            var set = SortedSet<Int>();
            var map = SortedMap<Int, Int>();
            on game.update(dt) {
                if (set.contains(1) && map.containsKey(1) && map.length > 0) {
                    var low = map.first + set.first + map[1];
                    var near = map.floor(5) ?? map.ceiling(5) ?? 0;
                    for (key in map) {
                        low = low + key;
                    }
                }
            }
            """);
        Assert.True(reading.IsSuccess, FormatDiagnostics(reading));
    }

    [Fact]
    public void NativeCBackend_EmitsIntFloatAndStringKeysAndRefusesTheRest()
    {
        // Native since the C backend's B+tree: Int, Float and String keys, compared as the virtual machine compares
        // them. A Float key is a double natively, as every Float-typed value is (CValueModel.TryGetSortedLayout); the
        // bare gradual form is refused. CBackendTests.Collections and .Gaps compare the native answers.
        (string Kernel, bool Native)[] kernels =
        [
            ("fun kernel(n: Int): Int { var set = SortedSet<Int>(); set.add(n); return set.length; }", true),
            ("fun kernel(n: Int): Int { var map = SortedMap<Int, Int>(); map[n] = n; return map.first; }", true),
            ("fun kernel(n: Int): Int { var map = SortedMap<String, Int>(); map[\"k\"] = n; return map.length; }", true),
            ("fun kernel(n: Int): Int { var map = SortedMap<Float, Int>(); map[1.5] = n; return map.length; }", true),
            ("fun kernel(n: Int): Int { var set = SortedSet<Float>(); set.add(n); return set.length; }", true),
            ("fun kernel(n: Int): Int { var set = SortedSet(); set.add(n); return set.length; }", false)
        ];
        foreach ((string kernel, bool native) in kernels)
        {
            FletCompilationResult compilation = FletCompilation
                .Create($"{kernel}\nvar unused = kernel(1);", "backend.flet")
                .Compile(CreateHost(TextWriter.Null));
            Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
            FletCCompilationResult emitted = new FletCCompiler(compilation.Module!).CompileFunction("kernel");
            Assert.True(emitted.IsSuccess == native, $"{kernel}: {emitted.FailureReason}");
            if (!native)
                Assert.StartsWith("FLETC15", emitted.FailureReason!.Code);
        }
    }

    [Theory]
    [InlineData("total = total + (map.floor(i % 500) ?? 0) + (map.ceiling(i % 500) ?? 0);")]
    [InlineData("if (set.contains(i % 700)) { total = total + 1; }")]
    // map.set rather than map[k] = v: an indexed write goes through a heap ref cell today, on List and Map as well.
    [InlineData("map.set(i % 64 * 7, i);")]
    [InlineData("for (key in map) { total = total + key; }")]
    [InlineData("total = total + map.first + set.last;")]
    public void HotOperations_AllocateNothingPerIterationInTheVirtualMachine(string body)
    {
        FletHost host = CreateHost(TextWriter.Null);
        FletCompilationResult compilation = FletCompilation.Create($$"""
            var set = SortedSet<Int>();
            var map = SortedMap<Int, Int>();
            for (i in 0..64) {
                set.add(i * 11);
                map[i * 7] = i;
            }
            fun churn(n: Int): Int {
                var total = 0;
                for (i in 0..n) {
                    {{body}}
                }
                return total;
            }
            """, "churn.flet").Compile(host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        using FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);

        FletValue[] shortRun = [FletValue.FromInteger(1_000)];
        FletValue[] longRun = [FletValue.FromInteger(3_000)];
        FletExecutionOptions unbounded = new() { InstructionBudget = long.MaxValue };
        for (int warmup = 0; warmup < 3; warmup++)
        {
            Assert.True(vm.InvokeFunction("churn", shortRun, unbounded).IsSuccess);
            Assert.True(vm.InvokeFunction("churn", longRun, unbounded).IsSuccess);
        }

        long shortBytes = MeasureAllocatedBytes(() => vm.InvokeFunction("churn", shortRun, unbounded));
        long longBytes = MeasureAllocatedBytes(() => vm.InvokeFunction("churn", longRun, unbounded));
        Assert.Equal(shortBytes, longBytes);
    }
}
