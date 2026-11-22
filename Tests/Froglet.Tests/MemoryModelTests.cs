using System.Runtime.CompilerServices;
using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Defends the three load-bearing facts of the Froglet memory model, on .NET, before any of it is written in C:
/// record/enum acyclicity, the backend-conditional memory diagnostics contract, and the size of
/// <see cref="FletValue"/>.
/// </summary>
public sealed class MemoryModelTests
{
    private static readonly FletHost Host = new FletHostBuilder()
        .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true).Build();

    /// <summary>
    /// The measured size of <see cref="FletValue"/>. It was 72 bytes while the struct carried nine fields; one
    /// 64-bit payload word, one managed reference slot and two discriminator bytes bring it to 24. The ceiling is
    /// the measurement, so any future field that widens the value makes this test fail instead of quietly
    /// multiplying the memory traffic of every push, argument pass and return.
    /// </summary>
    private const int FletValueSizeCeiling = 24;

    [Fact]
    public void FletValueSize_StaysUnderTheDocumentedCeiling()
    {
        int size = Unsafe.SizeOf<FletValue>();

        Assert.True(
            size <= FletValueSizeCeiling,
            $"FletValue measures {size} bytes, above the {FletValueSizeCeiling}-byte ceiling. Merging another " +
            "payload into the existing slots is the fix; adding a field is not.");
    }

    [Fact]
    public void FletValue_CarriesEveryScalarKindThroughTheNarrowedStorage()
    {
        Assert.Equal(7L, FletValue.FromInteger(7).AsInteger());
        Assert.Equal(-7L, FletValue.FromInteger(-7).AsInteger());
        Assert.Equal(long.MinValue, FletValue.FromInteger(long.MinValue).AsInteger());
        Assert.Equal(long.MaxValue, FletValue.FromInteger(long.MaxValue).AsInteger());
        Assert.True(FletValue.True.AsBoolean());
        Assert.False(FletValue.False.AsBoolean());

        // The Float payload now lives in the same 64-bit word as the Int payload, reinterpreted bit for bit.
        double[] doubles =
        [
            0d, -0d, 1d, -1d, 0.1d, double.Epsilon, double.MaxValue, double.MinValue,
            double.NaN, double.PositiveInfinity, double.NegativeInfinity
        ];
        foreach (double value in doubles)
        {
            FletValue carried = FletValue.FromFloat(value);
            Assert.Equal(
                BitConverter.DoubleToInt64Bits(value),
                BitConverter.DoubleToInt64Bits(carried.AsFloat()));
        }

        // Signed zero and NaN keep .NET double equality semantics, not raw bit equality.
        Assert.Equal(FletValue.FromFloat(0d), FletValue.FromFloat(-0d));
        Assert.Equal(FletValue.FromFloat(double.NaN), FletValue.FromFloat(double.NaN));

        // Length keeps its value and its unit although the unit shares the reference discriminator byte.
        foreach (LengthUnit unit in Enum.GetValues<LengthUnit>())
        {
            Assert.Equal(new Length(2.5, unit), FletValue.FromLength(new Length(2.5, unit)).AsLength());
            Assert.Equal(unit, FletValue.FromLengthUnit(unit).AsLengthUnit());
            Assert.Equal(
                FletValue.FromLength(new Length(2.5, unit)).GetHashCode(),
                FletValue.FromLength(new Length(2.5, unit)).GetHashCode());
        }
        Assert.NotEqual(
            FletValue.FromLength(new Length(2.5, LengthUnit.Px)),
            FletValue.FromLength(new Length(2.5, LengthUnit.Em)));
        Assert.Equal(
            FletValue.FromLength(new Length(0d, LengthUnit.Px)),
            FletValue.FromLength(new Length(-0d, LengthUnit.Px)));

        Assert.Equal("frog", FletValue.FromString("frog").AsString());
        Assert.Equal("Sprite", FletValue.FromNativeObject("Sprite", 9).NativeTypeName);
        Assert.Equal(9L, FletValue.FromNativeObject("Sprite", 9).AsNativeHandle());
    }

    [Fact]
    public void ValueDisplay_IsUnchangedByTheNarrowedStorage()
    {
        Assert.Equal("null", FletValue.Null.ToDisplayString());
        Assert.Equal("true", FletValue.True.ToDisplayString());
        Assert.Equal("false", FletValue.False.ToDisplayString());
        Assert.Equal("-12", FletValue.FromInteger(-12).ToDisplayString());
        Assert.Equal("1.5", FletValue.FromFloat(1.5).ToDisplayString());
        Assert.Equal("0", FletValue.FromFloat(0d).ToDisplayString());
        Assert.Equal("NaN", FletValue.FromFloat(double.NaN).ToDisplayString());
        Assert.Equal("frog", FletValue.FromString("frog").ToDisplayString());
        Assert.Equal("2.5px", FletValue.FromLength(new Length(2.5, LengthUnit.Px)).ToDisplayString());
        Assert.Equal("3%", FletValue.FromLength(new Length(3, LengthUnit.Percent)).ToDisplayString());
        Assert.Equal("rem", FletValue.FromLengthUnit(LengthUnit.Rem).ToDisplayString());
        Assert.Equal("<Sprite #4>", FletValue.FromNativeObject("Sprite", 4).ToDisplayString());
        Assert.Equal("<ref>", FletValue.FromReferenceCell(new FletReferenceCell(FletValue.Null)).ToDisplayString());

        using FletVirtualMachine vm = Start(Compile("""
            record Person { name: String, age: Int }
            enum Load { Idle, Ready(Int) }
            class Node { var n: Int = 0; }
            var person = Person(name: "Ada", age: 36);
            var idle = Load.Idle;
            var ready = Load.Ready(7);
            var numbers = [1, 2];
            var scores = {frog: 4};
            var callable = fun(x: Int): Int => x;
            """));
        Assert.Equal("Person(Ada, 36)", Global(vm, "person").ToDisplayString());
        Assert.Equal("Idle", Global(vm, "idle").ToDisplayString());
        Assert.Equal("Ready(7)", Global(vm, "ready").ToDisplayString());
        Assert.Equal("[1, 2]", Global(vm, "numbers").ToDisplayString());
        Assert.Equal("{frog: 4}", Global(vm, "scores").ToDisplayString());
        Assert.Equal("<function>", Global(vm, "callable").ToDisplayString());
    }

    /// <summary>
    /// The zero-allocation contract on scalar equality and hashing must survive the narrowed storage: the merged
    /// reference slot is read through a cast, which must not box, and the Float payload is reinterpreted, which
    /// must not allocate either. Length and LengthUnit are included because their accessors now rebuild a struct.
    /// </summary>
    [Fact]
    public void ScalarEqualityAndHashing_StillAllocateNothingAfterWarmup()
    {
        FletValue integer = FletValue.FromInteger(42);
        FletValue floatingPoint = FletValue.FromFloat(42.0);
        FletValue text = FletValue.FromString("allocation-check");
        FletValue sameText = FletValue.FromString(new string("allocation-check".ToCharArray()));
        FletValue length = FletValue.FromLength(new Length(2.5, LengthUnit.Px));
        FletValue sameLength = FletValue.FromLength(new Length(2.5, LengthUnit.Px));
        FletValue unit = FletValue.FromLengthUnit(LengthUnit.Rem);
        FletValue nativeObject = FletValue.FromNativeObject("Sprite", 4);
        FletValue sameNativeObject = FletValue.FromNativeObject(new string("Sprite".ToCharArray()), 4);

        int checksum = Exercise(20_000);
        Assert.NotEqual(0, checksum);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        checksum = unchecked(checksum + Exercise(20_000));
        long allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;

        Assert.NotEqual(0, checksum);
        Assert.Equal(0, allocatedBytes);

        int Exercise(int iterations)
        {
            int total = 0;
            for (int index = 0; index < iterations; index++)
            {
                total = unchecked(total
                    + integer.GetHashCode()
                    + text.GetHashCode()
                    + length.GetHashCode()
                    + unit.GetHashCode()
                    + nativeObject.GetHashCode()
                    + floatingPoint.GetHashCode());
                if (!integer.Equals(floatingPoint) || !text.Equals(sameText) ||
                    !length.Equals(sameLength) || !nativeObject.Equals(sameNativeObject) ||
                    integer.Equals(unit) || !integer.IsTruthy())
                {
                    throw new InvalidOperationException("Scalar value semantics changed during the allocation run.");
                }
            }
            return total;
        }
    }

    /// <summary>
    /// The rule this test defends: structural traversal of a Froglet value follows record fields and enum payloads
    /// and nothing else. A child of any other kind keeps reference identity, so traversal never enters a mutable
    /// container.
    /// </summary>
    /// <remarks>
    /// Two independent assertions guard the two halves of the mechanism. The identity table fails if equality or
    /// hashing of a container child ever becomes content-based. The hash-invariance block fails if the traversal
    /// itself widens: it was verified by temporarily adding <c>List</c> to the traversed kinds, which makes this
    /// test and <see cref="RecordEnumGraph_StaysAcyclicThroughAContainerSelfReference"/> fail. The final kind
    /// enumeration forces a new <see cref="FletValueKind"/> onto one side of that line.
    /// </remarks>
    [Fact]
    public void StructuralTraversal_TreatsEveryNonRecordNonEnumChildAsAnIdentity()
    {
        using FletVirtualMachine vm = Start(Compile("""
            record Inner { n: Int }
            record Box { item: Any? }
            enum Tag { Some(Int) }
            class Node { var n: Int = 0; }

            var nullLeft = Box(item: null);
            var nullRight = Box(item: null);
            var boolLeft = Box(item: true);
            var boolRight = Box(item: true);
            var intLeft = Box(item: 7);
            var intRight = Box(item: 7);
            var floatLeft = Box(item: 7.5);
            var floatRight = Box(item: 7.5);
            var stringLeft = Box(item: "fr" + "og");
            var stringRight = Box(item: "fro" + "g");
            var lengthLeft = Box(item: 2.5px);
            var lengthRight = Box(item: 2.5px);
            var recordLeft = Box(item: Inner(n: 1));
            var recordRight = Box(item: Inner(n: 1));
            var enumLeft = Box(item: Tag.Some(1));
            var enumRight = Box(item: Tag.Some(1));
            var listLeft = Box(item: [1]);
            var listRight = Box(item: [1]);
            var mapLeft = Box(item: {frog: 1});
            var mapRight = Box(item: {frog: 1});
            var objectLeft = Box(item: Node());
            var objectRight = Box(item: Node());
            var functionLeft = Box(item: fun(x: Int): Int => x);
            var functionRight = Box(item: fun(x: Int): Int => x);
            var setLeft = Box(item: Set<Int>());
            var setRight = Box(item: Set<Int>());
            var dequeLeft = Box(item: Deque<Int>());
            var dequeRight = Box(item: Deque<Int>());
            var priorityQueueLeft = Box(item: PriorityQueue<Int>());
            var priorityQueueRight = Box(item: PriorityQueue<Int>());
            var sortedSetLeft = Box(item: SortedSet<Int>());
            var sortedSetRight = Box(item: SortedSet<Int>());
            var sortedMapLeft = Box(item: SortedMap<Int, Int>());
            var sortedMapRight = Box(item: SortedMap<Int, Int>());
            var slotMapLeft = Box(item: SlotMap<Int>());
            var slotMapRight = Box(item: SlotMap<Int>());
            var persistentListLeft = Box(item: PersistentList<Int>([1, 2]));
            var persistentListRight = Box(item: PersistentList<Int>().add(1).add(2));
            var persistentMapLeft = Box(item: PersistentMap<String, Int>({frog: 1, toad: 2}));
            var persistentMapRight = Box(item: PersistentMap<String, Int>().set("toad", 2).set("frog", 1));
            var workerChannelLeft = Box(item: WorkerChannel<Int>());
            var workerChannelRight = Box(item: WorkerChannel<Int>());

            var sharedList = [];
            var sharedMap = {};
            var sharedNode = Node();
            var listHolder = Box(item: sharedList);
            var mapHolder = Box(item: sharedMap);
            var objectHolder = Box(item: sharedNode);
            fun mutateContainers() {
                sharedList.add(1);
                sharedMap.set("a", 1);
                sharedNode.n = 5;
            }

            var nullItem = nullLeft.item;
            var boolItem = boolLeft.item;
            var intItem = intLeft.item;
            var floatItem = floatLeft.item;
            var stringItem = stringLeft.item;
            var lengthItem = lengthLeft.item;
            var recordItem = recordLeft.item;
            var enumItem = enumLeft.item;
            var listItem = listLeft.item;
            var mapItem = mapLeft.item;
            var objectItem = objectLeft.item;
            var functionItem = functionLeft.item;
            var setItem = setLeft.item;
            var dequeItem = dequeLeft.item;
            var priorityQueueItem = priorityQueueLeft.item;
            var sortedSetItem = sortedSetLeft.item;
            var sortedMapItem = sortedMapLeft.item;
            var slotMapItem = slotMapLeft.item;
            var persistentListItem = persistentListLeft.item;
            var persistentMapItem = persistentMapLeft.item;
            var workerChannelItem = workerChannelLeft.item;
            """));

        // Value kinds that compare by content: equal content means equal records.
        (string Name, FletValueKind Kind)[] structural =
        [
            ("null", FletValueKind.Null),
            ("bool", FletValueKind.Bool),
            ("int", FletValueKind.Integer),
            ("float", FletValueKind.Float),
            ("string", FletValueKind.String),
            ("length", FletValueKind.Length),
            ("record", FletValueKind.Record),
            ("enum", FletValueKind.Enum),
            // Immutable values built from values that already existed: traversing them cannot loop.
            ("persistentList", FletValueKind.PersistentList),
            ("persistentMap", FletValueKind.PersistentMap)
        ];

        // Kinds that keep reference identity. Every one of them is a mutable container or a mutable capture
        // holder: a List, a Map, a Set, a Deque, a PriorityQueue, a class instance with var fields, or a
        // closure over cells.
        (string Name, FletValueKind Kind)[] identity =
        [
            ("list", FletValueKind.List),
            ("map", FletValueKind.Map),
            ("object", FletValueKind.Object),
            ("function", FletValueKind.Function),
            ("set", FletValueKind.Set),
            ("deque", FletValueKind.Deque),
            ("priorityQueue", FletValueKind.PriorityQueue),
            ("sortedSet", FletValueKind.SortedSet),
            ("sortedMap", FletValueKind.SortedMap),
            ("slotMap", FletValueKind.SlotMap),
            // A channel between workers is one shared object, told apart by identity like any queue.
            ("workerChannel", FletValueKind.Shared)
        ];

        foreach ((string name, FletValueKind kind) in structural)
        {
            FletValue left = Global(vm, name + "Left");
            FletValue right = Global(vm, name + "Right");
            Assert.Equal(kind, Global(vm, name + "Item").Kind);
            Assert.True(left.Equals(right), $"Records holding equal {kind} children must be equal.");
            Assert.Equal(left.GetHashCode(), right.GetHashCode());
        }

        foreach ((string name, FletValueKind kind) in identity)
        {
            FletValue left = Global(vm, name + "Left");
            FletValue right = Global(vm, name + "Right");
            Assert.Equal(kind, Global(vm, name + "Item").Kind);
            Assert.False(
                left.Equals(right),
                $"A {kind} child must keep reference identity. Comparing it structurally means record/enum " +
                "traversal has entered a mutable container, which destroys record/enum acyclicity.");
            Assert.True(left.Equals(left));
        }

        // A record's hash must not depend on the contents of a container it holds: traversal stops at the
        // container, so mutating it through the shared reference cannot move the record's hash. This is the
        // sharpest statement of the rule, and it fails outright once traversal follows a container.
        (string Name, int Hash)[] before =
        [
            ("listHolder", Global(vm, "listHolder").GetHashCode()),
            ("mapHolder", Global(vm, "mapHolder").GetHashCode()),
            ("objectHolder", Global(vm, "objectHolder").GetHashCode())
        ];
        FletExecutionResult mutated = vm.InvokeFunction("mutateContainers");
        Assert.True(mutated.IsSuccess, mutated.Error?.ToString());
        Assert.True(Global(vm, "sharedList").IsTruthy(), "The mutation must really have changed the List.");
        foreach ((string name, int hash) in before)
        {
            Assert.Equal(hash, Global(vm, name).GetHashCode());
        }

        // Every kind a record field can actually hold is classified above, so a new kind cannot be added to
        // FletValueKind without being placed on one side of this line.
        FletValueKind[] unreachableAsRecordField =
        [
            // Not producible as a record field by a Froglet program: an engine handle, a runtime error payload,
            // a ref value and the LengthUnit companion of Length are never stored in a record by the VM.
            FletValueKind.NativeObject,
            FletValueKind.Error,
            FletValueKind.Reference,
            FletValueKind.LengthUnit,
            // A future compares by identity — two futures carrying the same result are still two futures —
            // and FletValue already treats it that way. It sits here rather than in the identity list only
            // because no Froglet syntax can produce one yet, so the list above cannot build the pair this
            // test needs. It moves up as soon as the language can hold a future in a record field.
            FletValueKind.Future
        ];
        Assert.Equal(
            Enum.GetValues<FletValueKind>().Order().ToArray(),
            structural.Select(entry => entry.Kind)
                .Concat(identity.Select(entry => entry.Kind))
                .Concat(unreachableAsRecordField)
                .Order()
                .ToArray());
    }

    /// <summary>
    /// The consequence of the rule: the record/enum half of the heap is a directed acyclic graph even when a
    /// record is reachable from its own List field. If traversal followed the List, that reachability would be a
    /// structural cycle, cyclic roots would fall back to identity comparison, and the two records built over the
    /// same list would stop being equal. This is what makes reference counting without weak references complete
    /// on that half of the heap.
    /// </summary>
    [Fact]
    public void RecordEnumGraph_StaysAcyclicThroughAContainerSelfReference()
    {
        using FletVirtualMachine vm = Start(Compile("""
            record Loop { links: List, tag: Int }
            enum Chain { Link(List) }
            var links = [];
            var loop = Loop(links: links, tag: 1);
            var sharedLoop = Loop(links: links, tag: 1);
            links.add(loop);
            var chain = Chain.Link(links);
            var sharedChain = Chain.Link(links);
            var ownLinks = [];
            var ownLoop = Loop(links: ownLinks, tag: 1);
            ownLinks.add(ownLoop);
            """));

        FletValue loop = Global(vm, "loop");
        FletValue sharedLoop = Global(vm, "sharedLoop");
        FletValue chain = Global(vm, "chain");
        FletValue sharedChain = Global(vm, "sharedChain");
        FletValue ownLoop = Global(vm, "ownLoop");

        // The record is reachable from its own field's List, and equality and hashing still terminate.
        Assert.True(loop.Equals(sharedLoop));
        Assert.Equal(loop.GetHashCode(), sharedLoop.GetHashCode());
        Assert.True(chain.Equals(sharedChain));
        Assert.Equal(chain.GetHashCode(), sharedChain.GetHashCode());

        // Were the List traversed, loop and sharedLoop would be cyclic roots and compare by identity only.
        Assert.False(loop.Equals(ownLoop));

        // Equal values must keep equal hashes, including through the container-held self reference.
        FletValue[] values = [loop, sharedLoop, chain, sharedChain, ownLoop];
        foreach (FletValue left in values)
        {
            foreach (FletValue right in values)
            {
                if (left.Equals(right))
                    Assert.Equal(left.GetHashCode(), right.GetHashCode());
            }
        }

        // A record field cannot be assigned, so a record can never be made to point at itself directly either.
        FletCompilationResult assignment = FletCompilation.Create("""
            record Loop { next: Loop? }
            var first = Loop(next: null);
            first.next = first;
            """).Compile(Host);
        Assert.False(assignment.IsSuccess);
        Assert.Contains(
            assignment.Diagnostics,
            diagnostic => diagnostic.ToString()!.Contains("FLET1274", StringComparison.Ordinal));
    }

    [Fact]
    public void MemoryDiagnostics_OnDotNetReportEveryMetric()
    {
        FletMemoryDiagnostics diagnostics = FletMemoryDiagnostics.ForDotNet();
        Assert.True(diagnostics.Capabilities.HasReclaimingCollector);

        diagnostics.BeginFrame();
        List<byte[]> keepAlive = [];
        for (int index = 0; index < 32; index++)
            keepAlive.Add(new byte[64 * 1024]);
        FletMemoryStats stats = diagnostics.Stats();

        Assert.NotNull(stats.ManagedBytes);
        Assert.True(stats.ManagedBytes > 0);
        Assert.NotNull(stats.AllocatedThisFrame);
        Assert.True(stats.AllocatedThisFrame >= 32 * 64 * 1024);
        Assert.NotNull(stats.CollectionCount);
        Assert.True(stats.CollectionCount >= 0);

        FletMemoryCollectResult collected = diagnostics.Collect(insideRealTimeCallback: false);
        Assert.True(collected.IsSuccess);
        Assert.Equal(FletMemoryCollectStatus.Collected, collected.Status);
        Assert.NotNull(collected.Pause);
        Assert.True(collected.Pause >= TimeSpan.Zero);
        Assert.NotNull(diagnostics.Stats().LastPause);
        Assert.Equal(32, keepAlive.Count);

        // A new frame resets the per-frame counter without resetting the live-bytes measurement.
        diagnostics.BeginFrame();
        FletMemoryStats fresh = diagnostics.Stats();
        Assert.NotNull(fresh.AllocatedThisFrame);
        Assert.True(fresh.AllocatedThisFrame < 64 * 1024);
        Assert.NotNull(fresh.ManagedBytes);
    }

    /// <summary>
    /// The point of the contract: on a backend whose records and enums are reference counted and whose frame
    /// values live in a bump arena, there is no collector, so collector-dependent metrics are null and a
    /// collection request succeeds without doing anything. Nothing here is a fabricated zero.
    /// </summary>
    [Fact]
    public void MemoryDiagnostics_OnABackendWithoutACollectorReportNullAndCollectNothing()
    {
        bool collectorRan = false;
        FletMemoryDiagnostics diagnostics = FletMemoryDiagnostics.ForBackend(
            FletMemoryCapabilities.ReferenceCounted,
            liveBytes: static () => 4_096,
            allocatedBytes: static () => 1_024);

        FletMemoryStats stats = diagnostics.Stats();
        Assert.Equal(4_096L, stats.ManagedBytes!.Value);
        Assert.Equal(0L, stats.AllocatedThisFrame!.Value);
        Assert.Null(stats.CollectionCount);
        Assert.Null(stats.LastPause);

        FletMemoryCollectResult result = diagnostics.Collect(
            insideRealTimeCallback: false,
            collect: () => collectorRan = true);
        Assert.True(result.IsSuccess);
        Assert.Equal(FletMemoryCollectStatus.NothingToCollect, result.Status);
        Assert.Null(result.Pause);
        Assert.False(collectorRan);
        Assert.Null(diagnostics.Stats().LastPause);
    }

    [Fact]
    public void MemoryDiagnostics_OnACycleCollectorCountRunsAndStillReportNoPause()
    {
        long collections = 0;
        FletMemoryDiagnostics diagnostics = FletMemoryDiagnostics.ForBackend(
            FletMemoryCapabilities.ReferenceCountedWithCycleCollector,
            liveBytes: static () => 2_048,
            allocatedBytes: static () => 0,
            collectionCount: () => collections);

        Assert.Equal(0L, diagnostics.Stats().CollectionCount!.Value);
        Assert.Null(diagnostics.Stats().LastPause);

        FletMemoryCollectResult result = diagnostics.Collect(
            insideRealTimeCallback: false,
            collect: () => collections++);
        Assert.True(result.IsSuccess);
        Assert.Equal(FletMemoryCollectStatus.Collected, result.Status);
        Assert.Null(result.Pause);
        Assert.Equal(1L, diagnostics.Stats().CollectionCount!.Value);
        Assert.Null(diagnostics.Stats().LastPause);
    }

    [Fact]
    public void MemoryDiagnostics_RefuseCollectionInsideARealTimeCallback()
    {
        bool collectorRan = false;
        FletMemoryCapabilities[] backends =
        [
            FletMemoryCapabilities.DotNet,
            FletMemoryCapabilities.ReferenceCounted,
            FletMemoryCapabilities.ReferenceCountedWithCycleCollector
        ];
        foreach (FletMemoryCapabilities capabilities in backends)
        {
            FletMemoryCollectResult result = FletMemoryDiagnostics
                .ForBackend(capabilities)
                .Collect(insideRealTimeCallback: true, collect: () => collectorRan = true);

            Assert.False(result.IsSuccess);
            Assert.Equal(FletMemoryCollectStatus.RealtimeViolation, result.Status);
            Assert.Null(result.Pause);
        }
        Assert.False(collectorRan);
    }

    [Fact]
    public void MemoryDiagnostics_SnapshotsKeepTheirLabelledReading()
    {
        FletMemoryDiagnostics diagnostics = FletMemoryDiagnostics.ForBackend(
            FletMemoryCapabilities.ReferenceCounted,
            liveBytes: static () => 512);

        FletMemoryStats taken = diagnostics.Snapshot("before-level");

        Assert.Equal(512L, taken.ManagedBytes!.Value);
        Assert.Equal(taken, Assert.Contains("before-level", diagnostics.Snapshots));
        Assert.Throws<ArgumentException>(() => diagnostics.Snapshot("  "));
    }

    private static FletCompilationResult Compile(string source)
    {
        FletCompilationResult result = FletCompilation.Create(source).Compile(Host);
        Assert.True(result.IsSuccess, string.Join(Environment.NewLine, result.Diagnostics));
        return result;
    }

    private static FletVirtualMachine Start(FletCompilationResult compilation)
    {
        FletVirtualMachine vm = new(compilation.Module!, Host);
        FletExecutionResult result = vm.Execute();
        Assert.True(result.IsSuccess, result.Error?.ToString());
        return vm;
    }

    private static FletValue Global(FletVirtualMachine vm, string name)
    {
        Assert.True(vm.TryGetGlobal(name, out FletValue value), $"Global '{name}' was not found.");
        return value;
    }
}
