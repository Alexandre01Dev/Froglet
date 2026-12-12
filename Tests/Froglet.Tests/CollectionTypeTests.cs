using System.Reflection;
using System.Text.RegularExpressions;
using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The standard collections beside List and Map: <c>Set&lt;T&gt;</c>, <c>Deque&lt;T&gt;</c> and
/// <c>PriorityQueue&lt;T&gt;</c>, the List stack members, and the Map's constant-time removal. Every program
/// that runs is run twice, on the virtual machine and on the typed IL tier, and the two must agree on output and
/// on the error code; the hot operations are held to zero allocated bytes per operation.
/// </summary>
public sealed partial class CollectionTypeTests
{
    // ---------------------------------------------------------------------------------------------------
    // Map: removal without the linear key-list shift
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public void MapRemoval_KeepsInsertionOrderAndBoundsTombstones()
    {
        FletMap map = new(1, []);
        for (int key = 0; key < 1000; key++)
            map.Set(FletValue.FromInteger(key), FletValue.FromInteger(key * 10));

        // Remove from the front, the order a key list paid the most for: each removal shifted every key behind it.
        for (int key = 0; key < 1000; key += 2)
        {
            Assert.True(map.Remove(FletValue.FromInteger(key)));
            Assert.True(map.UsedSlots - map.Count <= map.Count + 1,
                $"After removing {key}, {map.UsedSlots - map.Count} tombstones outnumber {map.Count} live keys.");
        }

        Assert.Equal(500, map.Count);
        Assert.Equal(
            Enumerable.Range(0, 500).Select(index => (long)(index * 2 + 1)),
            map.Entries.Select(entry => entry.Key.AsInteger()));
        for (int index = 0; index < map.Count; index++)
            Assert.Equal(index * 2 + 1, map.GetKeyAt(index).AsInteger());
        Assert.True(map.TryGetValue(FletValue.FromInteger(999), out FletValue value));
        Assert.Equal(9990, value.AsInteger());
        Assert.False(map.ContainsKey(FletValue.FromInteger(998)));

        // A removed key comes back at the end, as a new key does.
        map.Set(FletValue.FromInteger(0), FletValue.FromInteger(-1));
        Assert.Equal(0, map.Entries.Last().Key.AsInteger());
        Assert.Equal(0, map.GetKeyAt(map.Count - 1).AsInteger());
    }

    [Fact]
    public void MapRemoval_KeepsTheVersionRules()
    {
        FletMap map = new(1, []);
        map.Set(FletValue.FromString("a"), FletValue.FromInteger(1));
        map.Set(FletValue.FromString("b"), FletValue.FromInteger(2));
        map.Set(FletValue.FromString("c"), FletValue.FromInteger(3));
        int version = map.Version;

        // Replacing a value is a value mutation: it moves the version, as it always did.
        map.Set(FletValue.FromString("a"), FletValue.FromInteger(4));
        Assert.Equal(++version, map.Version);
        Assert.False(map.Remove(FletValue.FromString("missing")));
        Assert.Equal(version, map.Version);
        Assert.True(map.Remove(FletValue.FromString("a")));
        Assert.Equal(++version, map.Version);

        // The indexed read compacts the tombstone away, which no program can observe: no version change.
        Assert.Equal("b", map.GetKeyAt(0).AsString());
        Assert.Equal(version, map.Version);
        Assert.Equal(2, map.UsedSlots);

        map.Clear();
        Assert.Equal(++version, map.Version);
        map.Clear();
        Assert.Equal(version, map.Version);
    }

    [Fact]
    public void MapRemoval_FromTheBackLeavesNoTombstone()
    {
        FletMap map = new(1, []);
        for (int key = 0; key < 64; key++)
            map.Set(FletValue.FromInteger(key), FletValue.Null);
        for (int key = 63; key >= 0; key--)
        {
            map.Remove(FletValue.FromInteger(key));
            Assert.Equal(map.Count, map.UsedSlots);
        }
    }

    [Fact]
    public void MapRemoval_DuringIterationStillFails()
    {
        AssertSameOnVmAndIl("""
            Map<String, Int> scores = {frog: 1, toad: 2, newt: 3};
            scores.remove("frog");
            for (key in scores) {
                print(key);
                scores.remove("newt");
            }
            """, "toad\n", "FLET2504");
    }

    [Fact]
    public void MapRemoval_IteratesInInsertionOrderOnBothBackends()
    {
        AssertSameOnVmAndIl("""
            Map<String, Int> scores = {a: 1, b: 2, c: 3, d: 4, e: 5};
            scores.remove("b");
            scores.remove("a");
            scores.set("f", 6);
            scores.remove("d");
            scores.set("a", 7);
            for (key in scores) {
                print(key, scores[key]);
            }
            print(scores, scores.length);
            """, "c 3\ne 5\nf 6\na 7\n{c: 3, e: 5, f: 6, a: 7} 4\n");
    }

    // ---------------------------------------------------------------------------------------------------
    // List as a stack
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public void ListStack_PopsAndPeeksTheLastValue()
    {
        AssertSameOnVmAndIl("""
            List<Int> stack = [];
            for (i in 0..5) {
                stack.add(i * i);
            }
            Int top = stack.last;
            var total = 0;
            while (stack.length > 0) {
                total = total + stack.pop();
            }
            stack.add(7);
            print(top, total, stack.last, stack);
            """, "16 30 7 [7]\n");
    }

    [Fact]
    public void ListStack_EmptyEndsFailWithFlet2507()
    {
        AssertSameOnVmAndIl("""
            List<Int> stack = [1];
            print(stack.pop());
            print(stack.pop());
            """, "1\n", "FLET2507");
        AssertSameOnVmAndIl("""
            List<Int> stack = [];
            print(stack.last);
            """, string.Empty, "FLET2507");
    }

    [Fact]
    public void ListStack_PropagatesTheElementType()
    {
        FletCompilationResult compilation = Compile("""
            List<Int> stack = [1, 2];
            String wrong = stack.pop();
            String alsoWrong = stack.last;
            Int right = stack.pop();
            """);

        Assert.Equal(2, compilation.Diagnostics.Count(diagnostic => diagnostic.Code == "FLET1215"));
    }

    // ---------------------------------------------------------------------------------------------------
    // Set<T>
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public void Set_AddsRemovesAndIteratesInInsertionOrder()
    {
        AssertSameOnVmAndIl("""
            Set<String> seen = Set<String>();
            var added = 0;
            for (word in ["frog", "toad", "frog", "newt", "toad", "frog"]) {
                if (seen.add(word)) {
                    added = added + 1;
                }
            }
            print(added, seen.length, seen.contains("newt"), seen.contains("eft"));
            print(seen.remove("frog"), seen.remove("frog"), seen);
            for (word in seen) {
                print(word);
            }
            seen.add("frog");
            print(seen);
            seen.clear();
            print(seen.length, seen);
            """,
            "3 3 true false\ntrue false Set{toad, newt}\ntoad\nnewt\nSet{toad, newt, frog}\n0 Set{}\n");
    }

    [Fact]
    public void Set_ComparesMembersAsMapKeysDo()
    {
        AssertSameOnVmAndIl("""
            record Point { x: Int, y: Int }
            class Node { var n: Int = 0; }

            Set<Any> mixed = Set<Any>();
            mixed.add(Point(x: 1, y: 2));
            print(mixed.add(Point(x: 1, y: 2)), mixed.contains(Point(x: 1, y: 2)));
            var node = Node();
            mixed.add(node);
            print(mixed.add(Node()), mixed.add(node));
            List<Int> numbers = [1];
            mixed.add(numbers);
            print(mixed.add([1]), mixed.contains(numbers));
            print(mixed.add(1), mixed.add(1.0), mixed.length);
            """, "false true\ntrue false\ntrue true\ntrue false 6\n");
    }

    [Fact]
    public void Set_AddingAPresentValueIsNotAMutationDuringIteration()
    {
        AssertSameOnVmAndIl("""
            Set<Int> values = Set<Int>();
            values.add(1);
            values.add(2);
            for (value in values) {
                values.add(1);
                print(value);
            }
            for (value in values) {
                values.add(3);
            }
            """, "1\n2\n", "FLET2504");
    }

    [Fact]
    public void Set_DefaultsToEmptyAndChecksElementsStatically()
    {
        AssertSameOnVmAndIl("""
            Set<Int> declared;
            class Holder { var tags: Set<String>; }
            var holder = Holder();
            holder.tags.add("x");
            print(declared, declared.length, holder.tags);
            """, "Set{} 0 Set{x}\n");

        FletCompilationResult compilation = Compile("""
            Set<Int> values = Set<Int>();
            values.add("wrong");
            values.remove(false);
            values.contains("wrong");
            values.add(1);
            Set<Any> dynamicValues = Set<Any>();
            dynamicValues.add("anything");
            """);
        Assert.Equal(3, compilation.Diagnostics.Count(diagnostic => diagnostic.Code == "FLET1226"));
        Assert.Contains(compilation.Diagnostics, diagnostic =>
            diagnostic.Message.Contains("Set element expects 'Int'", StringComparison.Ordinal));
    }

    // ---------------------------------------------------------------------------------------------------
    // Deque<T>
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public void Deque_PushesAndPopsAtBothEnds()
    {
        AssertSameOnVmAndIl("""
            Deque<Int> deque = Deque<Int>();
            deque.pushBack(1);
            deque.pushBack(2);
            deque.pushFront(0);
            print(deque, deque.front, deque.back, deque[1], deque[-1], deque.length);
            deque[0] = 10;
            deque[-1] += 5;
            Int first = deque.popFront();
            print(first, deque.popBack(), deque);
            for (item in deque) {
                print("item", item);
            }
            deque.clear();
            print(deque.length, deque);
            """, "Deque[0, 1, 2] 0 2 1 2 3\n10 7 Deque[1]\nitem 1\n0 Deque[]\n");
    }

    [Fact]
    public void Deque_IsAQueueThatWrapsAroundItsBuffer()
    {
        // The front advances past the buffer's end and the back wraps to its start, many times over, while the
        // buffer grows in the middle of a wrapped run.
        AssertSameOnVmAndIl("""
            Deque<Int> queue = Deque<Int>();
            var next = 0;
            var checksum = 0;
            for (round in 0..50) {
                for (i in 0..(round % 7 + 1)) {
                    queue.pushBack(next);
                    next = next + 1;
                }
                for (i in 0..(round % 5)) {
                    if (queue.length > 0) {
                        checksum = checksum * 31 % 1000003 + queue.popFront();
                    }
                }
                if (round % 3 == 0) {
                    queue.pushFront(-round);
                }
            }
            var ordered = true;
            var previous = queue.front;
            for (value in queue) {
                if (value >= 0 && previous >= 0 && value < previous) {
                    ordered = false;
                }
                if (value >= 0) {
                    previous = value;
                }
            }
            print(queue.length, checksum, ordered, queue.back == next - 1);
            """, null);
    }

    [Fact]
    public void Deque_ChecksBoundsAndEmptiness()
    {
        AssertSameOnVmAndIl("""
            Deque<Int> deque = Deque<Int>();
            deque.pushBack(1);
            print(deque[-1]);
            print(deque[1]);
            """, "1\n", "FLET2501");
        AssertSameOnVmAndIl("""
            Deque<Int> deque = Deque<Int>();
            print(deque.popFront());
            """, string.Empty, "FLET2507");
        AssertSameOnVmAndIl("""
            Deque<Int> deque = Deque<Int>();
            print(deque.back);
            """, string.Empty, "FLET2507");
    }

    [Fact]
    public void Deque_PropagatesTheElementTypeAndChecksItsIndex()
    {
        FletCompilationResult compilation = Compile("""
            Deque<Int> deque = Deque<Int>();
            deque.pushBack("wrong");
            deque.pushFront(false);
            deque[0] = "wrong";
            String front = deque.front;
            String popped = deque.popBack();
            String indexed = deque[0];
            var bad = deque["zero"];
            Int fine = deque.popFront() + deque[0] + deque.back;
            """);

        // An indexed write of the wrong type is reported twice, as a List's is: FLET1226 for the element and
        // FLET1215 for the assignment.
        Assert.Equal(3, compilation.Diagnostics.Count(diagnostic => diagnostic.Code == "FLET1226"));
        Assert.Equal(4, compilation.Diagnostics.Count(diagnostic => diagnostic.Code == "FLET1215"));
        Assert.Single(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1227");
    }

    // ---------------------------------------------------------------------------------------------------
    // PriorityQueue<T>
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public void PriorityQueue_PopsTheLowestPriorityAndTiesInPushOrder()
    {
        AssertSameOnVmAndIl("""
            PriorityQueue<String> tasks = PriorityQueue<String>();
            tasks.push("low", 5);
            tasks.push("high", 1);
            tasks.push("tie-a", 3);
            tasks.push("urgent", -2.5);
            tasks.push("tie-b", 3.0);
            tasks.push("tie-c", 3);
            print(tasks, tasks.peek(), tasks.length);
            var order = "";
            while (tasks.length > 0) {
                order = order + tasks.pop() + " ";
            }
            print(order);
            """,
            "PriorityQueue[urgent: -2.5, high: 1, tie-a: 3, tie-b: 3, tie-c: 3, low: 5] urgent 6\n" +
            "urgent high tie-a tie-b tie-c low \n");
    }

    [Fact]
    public void PriorityQueue_OrdersAThousandItemsLikeASort()
    {
        // A deterministic scramble of 0..999, each pushed with itself as priority and a second copy with the
        // same priority, so every tie is exercised; the pops must come out sorted, first copy first.
        AssertSameOnVmAndIl("""
            PriorityQueue<Int> heap = PriorityQueue<Int>();
            for (i in 0..1000) {
                var value = i * 7919 % 1000;
                heap.push(value * 2, value);
                heap.push(value * 2 + 1, value);
            }
            var previous = -1;
            var sorted = true;
            var count = 0;
            while (heap.length > 0) {
                var item = heap.pop();
                if (item != previous + 1) {
                    sorted = false;
                }
                previous = item;
                count = count + 1;
            }
            print(sorted, count);
            """, "true 2000\n");
    }

    [Fact]
    public void PriorityQueue_RefusesNaNEmptinessAndIteration()
    {
        // Froglet itself cannot produce a NaN (0.0 / 0.0 is FLET2002), so the dynamic refusal is exercised with a
        // priority that is not a number at all, and the NaN guard on the heap directly.
        AssertSameOnVmAndIl("""
            PriorityQueue<Int> heap = PriorityQueue<Int>();
            Any priority = "first";
            heap.push(1, priority);
            """, string.Empty, "FLET3002");
        Assert.Throws<ArgumentOutOfRangeException>(() => new FletPriorityQueue(1).Push(FletValue.Null, double.NaN));
        AssertSameOnVmAndIl("""
            PriorityQueue<Int> heap = PriorityQueue<Int>();
            print(heap.peek());
            """, string.Empty, "FLET2507");

        FletCompilationResult iterated = Compile("""
            PriorityQueue<Int> heap = PriorityQueue<Int>();
            for (item in heap) {
                print(item);
            }
            heap.push("wrong", 1);
            heap.push(1, "not a number");
            String popped = heap.pop();
            """);
        Assert.Single(iterated.Diagnostics, diagnostic => diagnostic.Code == "FLET1219");
        Assert.Single(iterated.Diagnostics, diagnostic => diagnostic.Code == "FLET1226");
        Assert.Single(iterated.Diagnostics, diagnostic => diagnostic.Code == "FLET1215");
        Assert.Contains(iterated.Diagnostics, diagnostic =>
            diagnostic.Message.Contains("priority", StringComparison.Ordinal));
    }

    // ---------------------------------------------------------------------------------------------------
    // Static rules shared by the three collections
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public void ElementCollections_AreInvariantWithAGradualBareForm()
    {
        FletCompilationResult compilation = Compile("""
            Set<Int> integers = Set<Int>();
            Set<Any> widened = integers;
            Deque<Number> numbers = Deque<Int>();
            Set<Int> notADeque = Deque<Int>();
            Set raw = integers;
            Set<Int> back = raw;
            PriorityQueue rawQueue = PriorityQueue<String>();
            Set<Int, Int> tooMany = Set<Int>();
            Deque<Int>? nothing = null;
            var built = Set<Int>(1);
            """);

        // Set<Any> from Set<Int>, Deque<Number> from Deque<Int>, a Deque into a Set, and the Set<Int> stored
        // into the malformed Set<Int, Int> (whose arity is FLET1225 besides).
        Assert.Equal(4, compilation.Diagnostics.Count(diagnostic => diagnostic.Code == "FLET1215"));
        Assert.Single(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1225");
        Assert.Single(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1205");
    }

    [Fact]
    public void ElementCollections_FollowTheRealTimeRulesOfListAndMap()
    {
        FletCompilationResult growing = CompileWithGame("""
            var seen = Set<Int>();
            var queue = Deque<Int>();
            var tasks = PriorityQueue<Int>();
            on game.update(dt) {
                seen.add(1);
                queue.pushBack(1);
                queue.pushFront(1);
                tasks.push(1, 2);
                var fresh = Set<Int>();
                Deque<Int> declared;
                List<Int> list;
                seen.remove(1);
                queue.clear();
            }
            """);
        Assert.Equal(9, growing.Diagnostics.Count(diagnostic => diagnostic.Code == "FLET5004"));
        Assert.Contains(growing.Diagnostics, diagnostic =>
            diagnostic.Message.Contains("Set construction allocates", StringComparison.Ordinal));

        FletCompilationResult bounded = CompileWithGame("""
            var seen = Set<Int>();
            var queue = Deque<Int>();
            var tasks = PriorityQueue<Int>();
            List<Int> stack = [1];
            on game.update(dt) {
                if (seen.contains(1) && queue.length > 0) {
                    var front = queue.popFront();
                    var back = queue.back;
                    queue[0] = 2;
                }
                if (tasks.length > 0) {
                    var next = tasks.pop();
                    var top = tasks.peek();
                }
                if (stack.length > 0) {
                    var last = stack.last;
                    var popped = stack.pop();
                }
                for (value in seen) {
                    print(value);
                }
            }
            """);
        Assert.True(bounded.IsSuccess, FormatDiagnostics(bounded));
    }

    [Fact]
    public void NativeCBackend_EmitsTheTypedCollectionsAndRefusesTheirBareForms()
    {
        // The typed collections are native now: CBackendTests.Collections compares them with the virtual
        // machine. A bare gradual Deque is a deque of dynamic values, compared there too; a bare Set holds
        // elements of any kind, which a native set, stored by its element type, has no layout for, so it is
        // refused with a reason.
        (string Kernel, bool Native)[] kernels =
        [
            ("fun kernel(n: Int): Int { Set<Int> s = Set<Int>(); s.add(n); return s.length; }", true),
            ("fun kernel(n: Int): Int { Deque<Int> d = Deque<Int>(); d.pushBack(n); return d.popFront(); }", true),
            ("fun kernel(n: Int): Int { PriorityQueue<Int> q = PriorityQueue<Int>(); q.push(n, n); return q.pop(); }", true),
            ("fun kernel(n: Int): Int { var s = Set(); s.add(n); return s.length; }", false),
            ("fun kernel(n: Int): Int { var d = Deque(); d.pushBack(n); return d.length; }", true)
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

    // ---------------------------------------------------------------------------------------------------
    // Allocation: the hot operations allocate nothing once the storage has grown
    // ---------------------------------------------------------------------------------------------------

    [Fact]
    public void HotOperations_AllocateNothingInTheRuntime()
    {
        FletSet set = new(1);
        FletDeque deque = new(2);
        FletPriorityQueue heap = new(3);
        FletMap map = new(4, []);
        FletList list = new(5, []);
        FletValue[] keys = Enumerable.Range(0, 64).Select(value => FletValue.FromInteger(value)).ToArray();

        void Exercise(int rounds)
        {
            for (int round = 0; round < rounds; round++)
            {
                FletValue key = keys[round & 63];
                set.Add(key);
                set.Contains(key);
                set.Remove(keys[(round + 17) & 63]);
                map.Set(key, key);
                map.Remove(keys[(round + 29) & 63]);
                deque.PushBack(key);
                deque.PushFront(key);
                deque.PopBack();
                if (deque.Count > 32)
                    deque.PopFront();
                heap.Push(key, round % 97);
                if (heap.Count > 32)
                    heap.Pop();
                list.Add(key);
                list.RemoveAt(list.Count - 1);
                for (int index = 0; index < set.Count; index++)
                    set.GetKeyAt(index);
            }
        }

        Exercise(20_000);
        long allocated = MeasureAllocatedBytes(() => Exercise(20_000));

        Assert.Equal(0, allocated);
    }

    [Theory]
    [InlineData("seen.add(i % 64); seen.contains(i); seen.remove((i + 17) % 64);")]
    [InlineData("queue.pushBack(i); total = total + queue.popFront();")]
    [InlineData("queue.pushFront(i); total = total + queue.back + queue.popBack();")]
    [InlineData("heap.push(i, i % 13); total = total + heap.pop();")]
    [InlineData("stack.add(i); total = total + stack.last + stack.pop();")]
    [InlineData("scores.set(i % 64, i); scores.remove((i + 5) % 64);")]
    [InlineData("for (value in seen) { total = total + value; }")]
    [InlineData("for (value in stack) { total = total + value; }")]
    [InlineData("for (value in scores) { total = total + value; }")]
    [InlineData("for (value in queue) { total = total + value; }")]
    public void HotOperations_AllocateNothingPerIterationInTheVirtualMachine(string body)
    {
        // The ladder: the same function at two loop lengths. The call's own cost is identical in both, so the
        // difference is what the extra iterations allocated, and it must be nothing.
        FletHost host = CreateHost(TextWriter.Null);
        FletCompilationResult compilation = FletCompilation.Create($$"""
            var seen = Set<Int>();
            var queue = Deque<Int>();
            var heap = PriorityQueue<Int>();
            List<Int> stack = [];
            Map<Int, Int> scores = {};
            for (i in 0..64) {
                seen.add(i);
                queue.pushBack(i);
                heap.push(i, i);
                stack.add(i);
                scores.set(i, i);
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
            FletExecutionResult result = vm.InvokeFunction("churn", shortRun, unbounded);
            Assert.True(result.IsSuccess, result.Error?.ToString());
            result = vm.InvokeFunction("churn", longRun, unbounded);
            Assert.True(result.IsSuccess, result.Error?.ToString());
        }

        long shortBytes = MeasureAllocatedBytes(() => vm.InvokeFunction("churn", shortRun, unbounded));
        long longBytes = MeasureAllocatedBytes(() => vm.InvokeFunction("churn", longRun, unbounded));

        // Equal byte counts at 1000 and 3000 iterations: nothing per iteration, whatever the call itself costs.
        Assert.Equal(shortBytes, longBytes);
    }

    // ---------------------------------------------------------------------------------------------------
    // Harness
    // ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// Runs a program on the VM and on the typed IL tier and holds both to the same output and error code. The
    /// IL tier must accept the program: these collections are not a reason for it to fall back.
    /// </summary>
    internal static void AssertSameOnVmAndIl(string source, string? expectedOutput, string? expectedErrorCode = null)
    {
        (string vmOutput, string? vmError) = RunOnVm(source);
        if (expectedOutput is not null)
            Assert.Equal(expectedOutput, vmOutput);
        Assert.Equal(expectedErrorCode, vmError);

        (string ilOutput, string? ilError) = RunOnIl(source);
        Assert.Equal(vmOutput, ilOutput);
        Assert.Equal(vmError, ilError);
    }

    internal static (string Output, string? ErrorCode) RunOnVm(string source)
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult compilation = FletCompilation.Create(source, "collections.flet").Compile(host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        using FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult result = vm.Execute();
        return (output.ToString().ReplaceLineEndings("\n"), result.Error?.Code);
    }

    internal static (string Output, string? ErrorCode) RunOnIl(string source)
    {
        StringWriter output = new();
        FletHost host = CreateHost(output);
        FletCompilationResult compilation = FletCompilation.Create(source, "collections.flet").Compile(host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletIlModuleCompilationResult il = new FletIlCompiler(compilation.Module!, host).CompileModule();
        Assert.True(il.IsSuccess, $"The typed IL tier fell back: {il.Reason}");

        using FletIlCompiledModule module = il.Module!;
        string? errorCode = null;
        try
        {
            module.Initialize();
        }
        catch (Exception exception)
        {
            Exception root = exception is TargetInvocationException { InnerException: { } inner } ? inner : exception;
            Match code = ErrorCodePattern().Match(root.Message);
            Assert.True(code.Success, $"The IL tier failed without a Froglet error code: {root}");
            errorCode = code.Value;
        }
        return (output.ToString().ReplaceLineEndings("\n"), errorCode);
    }

    internal static long MeasureAllocatedBytes(Action action)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        long before = GC.GetAllocatedBytesForCurrentThread();
        action();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    internal static FletCompilationResult Compile(string source) =>
        FletCompilation.Create(source, "collections.flet").Compile(CreateHost(TextWriter.Null));

    internal static FletCompilationResult CompileWithGame(string source) =>
        FletCompilation.Create(source, "collections.flet").Compile(new FletHostBuilder()
            .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .AddModule(new TestGameFletModule())
            .Build());

    internal static FletHost CreateHost(TextWriter output) => new FletHostBuilder()
        .AddModule(new StandardFletModule(output), exposeGlobally: true)
        .Build();

    internal static string FormatDiagnostics(FletCompilationResult result) =>
        string.Join(Environment.NewLine, result.Diagnostics.Select(diagnostic => diagnostic.ToString()));

    [GeneratedRegex("^FLET\\d{4}")]
    private static partial Regex ErrorCodePattern();
}
