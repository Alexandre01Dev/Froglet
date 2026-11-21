using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Hosting;
using Froglet.Runtime;
using Xunit;
using static Froglet.Tests.CollectionTypeTests;

namespace Froglet.Tests;

/// <summary>
/// <c>SlotMap&lt;T&gt;</c>: generational handles that detect staleness instead of aliasing, dense iteration, and
/// O(1) removal, held against a model of every handle ever issued.
/// </summary>
public sealed class SlotMapTests
{
    [Fact]
    public void Handles_StayStaleForeverAfterTheirValueIsRemoved()
    {
        Random random = new(3);
        FletSlotMap slots = new(1);
        Dictionary<long, long> live = [];
        HashSet<long> stale = [];
        List<long> issued = [];

        for (int step = 0; step < 50_000; step++)
        {
            if (live.Count == 0 || random.Next(100) < 55)
            {
                long handle = slots.Insert(FletValue.FromInteger(step));
                Assert.True(handle > 0);
                Assert.DoesNotContain(handle, stale);
                Assert.True(live.TryAdd(handle, step), "A live handle was issued twice.");
                issued.Add(handle);
            }
            else if (random.Next(100) < 80)
            {
                long handle = issued[random.Next(issued.Count)];
                bool wasLive = live.Remove(handle);
                Assert.Equal(wasLive, slots.Remove(handle));
                if (wasLive)
                    stale.Add(handle);
            }
            else
            {
                long handle = issued[random.Next(issued.Count)];
                Assert.True(slots.Set(handle, FletValue.FromInteger(-step)) == live.ContainsKey(handle));
                if (live.ContainsKey(handle))
                    live[handle] = -step;
            }

            if (step % 5_000 == 0)
                AssertMatches(slots, live, stale);
        }
        AssertMatches(slots, live, stale);

        // Slots are reused rather than grown without bound: the map never held more than its peak live count.
        (int used, int free, int retired) = slots.DescribeSlots();
        Assert.Equal(0, retired);
        Assert.Equal(live.Count + free, used);
    }

    [Fact]
    public void ASlotAtItsLastGenerationRetiresInsteadOfWrapping()
    {
        FletSlotMap slots = new(1);
        long first = slots.Insert(FletValue.FromInteger(1));
        slots.Remove(first);
        slots.SetGenerationForTest(0, int.MaxValue);
        long last = slots.Insert(FletValue.FromInteger(2));
        Assert.Equal(int.MaxValue, last >> 32);
        Assert.True(slots.Remove(last));

        long next = slots.Insert(FletValue.FromInteger(3));
        Assert.NotEqual(0, next & 0xFFFFFFFF);
        Assert.False(slots.Contains(first));
        Assert.False(slots.Contains(last));
        Assert.Equal((2, 0, 1), slots.DescribeSlots());
    }

    [Fact]
    public void Clear_MakesEveryIssuedHandleStale()
    {
        FletSlotMap slots = new(1);
        long[] handles = Enumerable.Range(0, 10).Select(index => slots.Insert(FletValue.FromInteger(index))).ToArray();
        slots.Clear();
        Assert.Equal(0, slots.Count);
        Assert.All(handles, handle => Assert.False(slots.Contains(handle)));
        long reused = slots.Insert(FletValue.Null);
        Assert.DoesNotContain(reused, handles);
    }

    [Fact]
    public void SlotMap_WorksOnBothBackends()
    {
        AssertSameOnVmAndIl("""
            record Enemy { name: String, hp: Int }
            SlotMap<Enemy> enemies = SlotMap();
            var frog = enemies.insert(Enemy(name: "frog", hp: 3));
            var toad = enemies.insert(Enemy(name: "toad", hp: 5));
            var newt = enemies.insert(Enemy(name: "newt", hp: 1));
            print(enemies.length, enemies[toad].name, enemies.contains(frog));
            print(enemies.remove(frog), enemies.remove(frog), enemies.contains(frog), enemies.get(frog) == null);
            var eft = enemies.insert(Enemy(name: "eft", hp: 2));
            print(eft != frog, enemies.contains(frog), enemies[eft].name);
            enemies[newt] = enemies[newt] with { hp: 9 };
            var total = 0;
            for (enemy in enemies) {
                total = total + enemy.hp;
            }
            print(total, enemies.length, enemies.handleAt(0) == newt || enemies.handleAt(0) == toad);
            print(enemies.set(frog, Enemy(name: "ghost", hp: 0)), enemies.length);
            print(enemies[frog].name);
            """,
            "3 toad true\ntrue false false true\ntrue false eft\n16 3 true\nfalse 3\n", "FLET2509");
    }

    [Fact]
    public void SlotMap_ChecksElementsHandlesAndRealTimeRules()
    {
        FletCompilationResult typed = Compile("""
            SlotMap<Int> scores = SlotMap();
            scores.insert("wrong");
            var handle = scores.insert(1);
            String notAnInt = scores[handle];
            scores[handle] = "wrong";
            var bad = scores["handle"];
            Int? maybe = scores.get(handle);
            """);
        Assert.Equal(2, typed.Diagnostics.Count(diagnostic => diagnostic.Code == "FLET1226"));
        Assert.Single(typed.Diagnostics, diagnostic => diagnostic.Code == "FLET1227");
        Assert.Contains(typed.Diagnostics, diagnostic => diagnostic.Code == "FLET1215");

        FletCompilationResult realTime = CompileWithGame("""
            SlotMap<Int> scores = SlotMap();
            var handle = scores.insert(1);
            on game.update(dt) {
                var made = scores.insert(2);
                if (scores.contains(handle)) {
                    scores.set(handle, scores[handle] + 1);
                    var value = scores.get(handle) ?? 0;
                    scores.remove(handle);
                    var first = scores.handleAt(0);
                }
                scores.clear();
            }
            """);
        Assert.Equal(2, realTime.Diagnostics.Count(diagnostic => diagnostic.Code == "FLET5004"));
    }

    [Fact]
    public void NativeCBackend_EmitsTheSlotMapAndRefusesItsBareForm()
    {
        // Native since the C backend's slot map, with the virtual machine's handles; CBackendTests.Collections
        // compares them. The bare gradual form has no element layout and is refused.
        (string Kernel, bool Native)[] kernels =
        [
            ("fun kernel(n: Int): Int { var slots = SlotMap<Int>(); return slots.insert(n); }", true),
            ("fun kernel(n: Int): Int { var slots = SlotMap(); return slots.insert(n); }", false)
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
    [InlineData("var h = slots.insert(i); total = total + (slots.get(h) ?? 0); slots.remove(h);")]
    [InlineData("for (value in slots) { total = total + value; }")]
    [InlineData("if (slots.contains(kept)) { slots.set(kept, i); total = total + slots.length; }")]
    public void HotOperations_AllocateNothingPerIterationInTheVirtualMachine(string body)
    {
        FletHost host = CreateHost(TextWriter.Null);
        FletCompilationResult compilation = FletCompilation.Create($$"""
            SlotMap<Int> slots = SlotMap();
            for (i in 0..64) {
                slots.insert(i);
            }
            var kept = slots.handleAt(3);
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

    private static void AssertMatches(FletSlotMap slots, Dictionary<long, long> live, HashSet<long> stale)
    {
        Assert.Equal(live.Count, slots.Count);
        foreach ((long handle, long value) in live)
        {
            Assert.True(slots.TryGet(handle, out FletValue actual));
            Assert.Equal(value, actual.AsInteger());
        }
        foreach (long handle in stale)
            Assert.False(slots.Contains(handle));

        HashSet<long> handlesInOrder = [];
        for (int position = 0; position < slots.Count; position++)
        {
            long handle = slots.HandleAt(position);
            Assert.True(handlesInOrder.Add(handle));
            Assert.Equal(live[handle], slots[position].AsInteger());
        }
        Assert.Equal(live.Keys.ToHashSet(), handlesInOrder);
    }
}
