namespace FrogletBenchmarks.Suite;

/// <summary>
/// Every kernel of the suite, grouped by the part of the language it exercises.
/// </summary>
/// <remarks>
/// <para>
/// The first seven are the kernels the native backend was tuned on, taken verbatim from
/// <see cref="RuntimeComparisonBenchmark"/> and <see cref="HandWrittenCKernels"/> so the suite and the
/// single-kernel tables in the README measure the same programs. The rest cover what the language offers
/// beyond them, from <c>FROGLET_SPEC.md</c> and the corpus: calls, closures, classes, interfaces, structs,
/// enums and <c>match</c>, <c>Result</c> and <c>?</c>, optionals, <c>ref</c>, exceptions, strings, maps,
/// floats, exact-width integers, units, slices and sorting.
/// </para>
/// <para>
/// A kernel's iteration count is chosen so the slowest Froglet tier, the VM, spends roughly 0.1 to 0.3 s per
/// pass on this kind of machine: long enough for the fast columns to be well above timer resolution, short
/// enough for a suite of thirty kernels to finish in minutes.
/// </para>
/// </remarks>
internal static class KernelCatalog
{
    private const string LegacySource = "Tools/FrogletBenchmarks/RuntimeComparisonBenchmark.cs";

    internal const string ScalarsAspect = "Scalars and control flow";
    internal const string FunctionsAspect = "Functions";
    internal const string RecordsAspect = "Records";
    internal const string CollectionsAspect = "Collections";
    internal const string ObjectsAspect = "Classes, interfaces and structs";
    internal const string SumTypesAspect = "Sum types and errors";
    internal const string StringsAspect = "Strings and text";

    /// <summary>The aspects in the order the report presents them.</summary>
    internal static IReadOnlyList<string> Aspects { get; } =
    [
        ScalarsAspect, FunctionsAspect, RecordsAspect, CollectionsAspect, ObjectsAspect, SumTypesAspect,
        StringsAspect
    ];

    internal static IReadOnlyList<SuiteKernel> All { get; } = Build();

    /// <summary>The kernel with this name, or null.</summary>
    internal static SuiteKernel? Find(string name) =>
        All.FirstOrDefault(kernel => string.Equals(kernel.Name, name, StringComparison.OrdinalIgnoreCase));

    private static IReadOnlyList<SuiteKernel> Build() =>
    [
        // Scalars and control flow.
        new(
            "integer", ScalarsAspect,
            "Checked integer arithmetic in a `while` loop. Allocates nothing; the control every other row is read against.",
            RuntimeComparisonBenchmark.FrogletSource, LegacySource,
            RuntimeComparisonBenchmark.NativeKernel,
            "A `for` loop over `long`.",
            [new("C by hand", CStyle.Idiomatic, HandWrittenCKernels.Integer, "The same loop with the runtime's checked helpers.")],
            SuiteIterations: 1_000_000)
        {
            Rust = TryReadResource("integer.rs")
        },
        Kernel(
            "control", ScalarsAspect,
            "`for` over an integer range with `continue`, an inner `for … step 3` with `break`, a literal `match` and an `if` expression.",
            "Two `for` loops, `continue`/`break`, a switch expression and the conditional operator.",
            [C("control.c", "C by hand", CStyle.Idiomatic, "`for` loops, a `switch` and the ternary operator.")],
            32_000),
        Kernel(
            "calls", FunctionsAspect,
            "Doubly recursive `fib(10 + i % 8)`: about 1 650 calls per iteration, nothing allocated. Function-call cost alone.",
            "The same recursive static method.",
            [C("calls.c", "C by hand", CStyle.Idiomatic, "The same recursion, with checked addition.")],
            300),
        Kernel(
            "widths", ScalarsAspect,
            "`UInt8`, `UInt16`, `UInt32` and `Int32` locals updated with mixed-width arithmetic; every assignment back to a narrow type is range-checked.",
            "`byte`, `ushort`, `uint` and `int` with the explicit narrowing casts C# requires.",
            [C("widths.c", "C by hand", CStyle.Idiomatic, "`uint8_t` … `int32_t`, with Froglet's narrowing range checks written out.")],
            400_000),
        Kernel(
            "float", ScalarsAspect,
            "A non-linear spring integrated with `Float`s: a division, multiplications and additions per step. Returns the `Float`, compared by bit pattern.",
            "The same `double` arithmetic in the same order (RyuJIT does not fuse multiply-adds).",
            [C("float.c", "C by hand", CStyle.Idiomatic, "The same `double`s with the division checked and `FP_CONTRACT OFF`, so no multiply-add is fused.")],
            300_000, KernelResultKind.Float),
        Kernel(
            "units", ScalarsAspect,
            "`Duration` and `Angle` accumulators (`16ms`, `3deg`) compared against `1s` and `360deg`. Both are erased to `Float` at runtime.",
            "`double` seconds and radians, the literals normalised exactly as the lexer does.",
            [C("units.c", "C by hand", CStyle.Idiomatic, "`double` seconds and radians with the lexer's normalisation.")],
            800_000),

        // Functions.
        Kernel(
            "closures", FunctionsAspect,
            "A higher-order `apply(f, x)` called with a non-capturing lambda, a lambda capturing a loop-local (a fresh closure every iteration) and one mutating a captured accumulator.",
            "`Func<long, long>` lambdas: the loop-local capture allocates a closure and a delegate per iteration, as Froglet allocates a cell.",
            [
                C("closures.heap.c", "C by hand, heap environments", CStyle.RuntimeShaped, "Function pointer plus environment; every captured variable in its own heap cell."),
                C("closures.c", "C by hand, optimised", CStyle.Optimised, "The same closures with their environments on the stack, since none escapes.")
            ],
            40_000),
        Kernel(
            "refs", FunctionsAspect,
            "`bump(ref total, x)`: a function mutating its caller's locals through `ref` parameters.",
            "`ref long` parameters.",
            [C("refs.c", "C by hand", CStyle.Idiomatic, "Pointer parameters.")],
            200_000),

        // Records.
        new(
            "record", RecordsAspect,
            "A two-field record and a `with` copy built per iteration and dropped.",
            RuntimeComparisonBenchmark.RecordFrogletSource, LegacySource,
            RuntimeComparisonBenchmark.RecordNativeKernel,
            "A `sealed record` and a `with` expression: two allocations per iteration.",
            [
                new("C by hand, heap records", CStyle.RuntimeShaped, HandWrittenCKernels.Record, "Typed fields in reference-counted cells from a pool."),
                new("C by hand, optimised", CStyle.Optimised, HandWrittenCKernels.RecordOptimised, "The records replaced by their fields, since they never escape.")
            ],
            SuiteIterations: 300_000)
        {
            Rust = TryReadResource("record.rs")
        },
        new(
            "state", RecordsAspect,
            "A record updated with `with` around a loop with branches: alive across the back edge and every join.",
            RuntimeComparisonBenchmark.StateFrogletSource, LegacySource,
            RuntimeComparisonBenchmark.StateNativeKernel,
            "A `sealed record` updated with `with`.",
            [new("C by hand, optimised", CStyle.Optimised, HandWrittenCKernels.State, "Three locals.")],
            SuiteIterations: 300_000)
        {
            Rust = TryReadResource("state.rs")
        },
        new(
            "step", RecordsAspect,
            "`state = step(state)`: the same update done by a function, so the record crosses a call both ways every iteration.",
            RuntimeComparisonBenchmark.StepFrogletSource, LegacySource,
            RuntimeComparisonBenchmark.StepNativeKernel,
            "A `sealed record` passed to and returned from a static method.",
            [new("C by hand, optimised", CStyle.Optimised, HandWrittenCKernels.Step, "A struct passed and returned by value.")],
            SuiteIterations: 300_000)
        {
            Rust = TryReadResource("step.rs")
        },
        Kernel(
            "nested", RecordsAspect,
            "A record holding two records, advanced by a function and bounced off four walls with `with` updates of the inner records.",
            "Nested `sealed record`s with `with`.",
            [C("nested.c", "C by hand", CStyle.Idiomatic, "Nested structs passed and returned by value.")],
            100_000),
        new(
            "allocation", RecordsAspect,
            "A record, a `with` copy and a list of three per iteration, then dropped: the shape of a frame that builds data.",
            RuntimeComparisonBenchmark.AllocationFrogletSource, LegacySource,
            RuntimeComparisonBenchmark.AllocationNativeKernel,
            "A `sealed record`, its `with` copy and a `long[]` per iteration.",
            [new("C by hand, optimised", CStyle.Optimised, HandWrittenCKernels.Allocation, "No records, and the list of three on the stack.")],
            SuiteIterations: 300_000)
        {
            Rust = TryReadResource("allocation.rs")
        },

        // Collections.
        new(
            "list", CollectionsAspect,
            "A `List<Int>` built with `add`, rewritten through its indices, then iterated.",
            RuntimeComparisonBenchmark.ListFrogletSource, LegacySource,
            RuntimeComparisonBenchmark.ListNativeKernel,
            "A `List<long>`.",
            [new("C by hand", CStyle.Idiomatic, HandWrittenCKernels.List, "A growable `int64_t` array, doubled as it fills.")],
            SuiteIterations: 300_000)
        {
            Rust = TryReadResource("list.rs")
        },
        new(
            "particles", CollectionsAspect,
            "1 000 records in a list, each replaced through its index by a `with` copy on every pass.",
            RuntimeComparisonBenchmark.ParticlesFrogletSource, LegacySource,
            RuntimeComparisonBenchmark.ParticlesNativeKernel,
            "A `List` of `sealed record`s, so every update allocates.",
            [new("C by hand, struct array", CStyle.Idiomatic, HandWrittenCKernels.Particles, "An array of structs updated in place.")],
            SuiteIterations: 300_000)
        {
            Rust = TryReadResource("particles.rs")
        },
        Kernel(
            "record-list", CollectionsAspect,
            "A fresh list of 256 three-field records per pass, then scanned for a weighted total and a maximum.",
            "A `List` of `sealed record`s per pass.",
            [C("record-list.c", "C by hand", CStyle.Idiomatic, "A growable array of structs per pass, doubled as `add` fills it.")],
            150_000),
        Kernel(
            "sort", CollectionsAspect,
            "A recursive Lomuto quicksort of a `List<Int>` filled by a linear congruential generator, then a position-weighted checksum.",
            "The same quicksort on a `List<long>` — not `List.Sort`, which would be another algorithm.",
            [C("sort.c", "C by hand", CStyle.Idiomatic, "The same quicksort on a growable `int64_t` array.")],
            20_000),
        Kernel(
            "slices", CollectionsAspect,
            "A 32-element slice `values[start:start + 32]` taken from a 64-element list on every pass, read at `[0]` and `[-1]`.",
            "`List<long>` range slicing (`values[a..b]`), which copies into a new list as Froglet's does.",
            [
                C("slices.copy.c", "C by hand, copying slice", CStyle.RuntimeShaped, "Each slice copied into a fresh heap array."),
                C("slices.c", "C by hand, optimised", CStyle.Optimised, "A pointer and a length into the list: no copy.")
            ],
            70_000),
        Kernel(
            "map-int", CollectionsAspect,
            "A `Map<Int, Int>` of 1 024 keys counted with `containsKey`, indexed reads and writes, then iterated.",
            "A `Dictionary<long, long>` with `ContainsKey` and the indexer.",
            [
                C("map-int.c", "C by hand, hash table", CStyle.Idiomatic, "Open addressing with linear probing; one probe per update."),
                C("map-int.dense.c", "C by hand, optimised", CStyle.Optimised, "Every key is below 1 024, so the map becomes an array.")
            ],
            200_000),
        Kernel(
            "map-string", CollectionsAspect,
            "A `Map<String, Int>` keyed by `\"k\" + str(i % 256)`: a string built, hashed and compared per update.",
            "A `Dictionary<string, long>` keyed by concatenated strings.",
            [C("map-string.c", "C by hand, hash table", CStyle.Idiomatic, "FNV-1a open addressing; the key formatted on the stack, copied only when inserted.")],
            150_000),
        Kernel(
            "deque", CollectionsAspect,
            "A `Deque<Int>` pushed at both ends and popped from both once it holds 64, so its ring buffer wraps all the time.",
            "A ring buffer of `long` written for it: .NET has no double-ended queue.",
            [C("deque.c", "C by hand, ring buffer", CStyle.Idiomatic, "A power-of-two ring of `int64_t`, doubled when full.")],
            300_000),
        Kernel(
            "priority-queue", CollectionsAspect,
            "A `PriorityQueue<Int>` kept at 128 items, priorities from a linear congruential generator, many of them tied.",
            "`PriorityQueue<long, (double, long)>`, the sequence number breaking ties first in first out.",
            [C("priority-queue.c", "C by hand, binary heap", CStyle.Idiomatic, "A min-heap of (priority, sequence, item) entries.")],
            200_000),
        Kernel(
            "set-int", CollectionsAspect,
            "A `Set<Int>` of up to 4 096 values: an `add` and a `contains` per step, a `remove` every fifth, then iterated.",
            "A `HashSet<long>`.",
            [C("set-int.c", "C by hand, hash set", CStyle.Idiomatic, "Open addressing with linear probing and backward-shift removal.")],
            200_000),
        Kernel(
            "sorted-map", CollectionsAspect,
            "A `SortedMap<Int, Int>` of up to 4 096 keys: a store, a `get` and a `floor` per step, a `remove` every third, then iterated in key order.",
            "A `SortedDictionary<long, long>`, with a `SortedSet<long>` of its keys for the floor query, which `SortedDictionary` lacks.",
            [C("sorted-map.c", "C by hand, treap", CStyle.Idiomatic, "A binary search tree balanced by random priorities, rotations on insertion and removal.")],
            50_000),
        Kernel(
            "persistent-list", CollectionsAspect,
            "A `PersistentList<Int>` of 4 096 elements: a `set` on the newest version, a read from it and one from a version saved every 64 steps.",
            "`ImmutableList<long>` with `SetItem` — an AVL tree, .NET's persistent list.",
            [C("persistent-list.c", "C by hand, persistent trie", CStyle.Idiomatic, "A three-level 32-way trie of `int64_t` with counted nodes and path copying.")],
            100_000),
        Kernel(
            "persistent-map", CollectionsAspect,
            "A `PersistentMap<Int, Int>` of up to 2 048 keys: a `set` and two `get`s per step, one on a version saved every 64 steps, and a `remove` every fourth.",
            "`ImmutableDictionary<long, long>` with `SetItem` and `Remove`.",
            [C("persistent-map.c", "C by hand, HAMT", CStyle.Idiomatic, "A hash array mapped trie of `int64_t` with counted nodes and path copying.")],
            100_000),
        Kernel(
            "slot-map", CollectionsAspect,
            "A `SlotMap<Int>` kept at 1 024 live values: an `insert`, a `contains` and an indexed read by a kept handle per step, the oldest removed once full.",
            "A slot map written for it — generations, dense values and a free list: .NET has none.",
            [C("slot-map.c", "C by hand, slot map", CStyle.Idiomatic, "Dense `int64_t` values, per-slot generations and a free list, swap-remove.")],
            200_000),

        Kernel(
            "ecs", CollectionsAspect,
            "core.ecs, the pure-Froglet entity-component-system: 256 particles with a position, a velocity and a lifetime, topped up by a spawner, moved by a two-component query and despawned while their query iterates, for `iterations` frames.",
            "The same ECS: `List`s of `sealed record`s per component, a sparse set per component, an interface per system.",
            [C("ecs.c", "C by hand", CStyle.Idiomatic, "The same ECS: arrays of structs, sparse sets of `int64_t`, systems through a table of function pointers.")],
            40),

        // Classes, interfaces and structs.
        Kernel(
            "methods", ObjectsAspect,
            "One long-lived class instance whose methods read and write its fields every iteration.",
            "A `sealed class` with auto-properties and instance methods.",
            [C("methods.c", "C by hand", CStyle.Idiomatic, "A struct and functions taking a pointer to it.")],
            200_000),
        Kernel(
            "objects", ObjectsAspect,
            "Two class instances constructed with `init` per iteration and combined by a method.",
            "Two `sealed class` instances per iteration.",
            [
                C("objects.heap.c", "C by hand, heap objects", CStyle.RuntimeShaped, "Each object allocated by its constructor and freed."),
                C("objects.c", "C by hand", CStyle.Idiomatic, "The same objects as structs on the stack.")
            ],
            70_000),
        Kernel(
            "dispatch", ObjectsAspect,
            "64 objects of two classes behind an `interface`, called through it on every pass: interface dispatch.",
            "An interface and two `sealed class`es in a `List<IShape>`.",
            [C("dispatch.c", "C by hand", CStyle.Idiomatic, "A table of function pointers per class, every call through it.")],
            200_000),
        Kernel(
            "structs", ObjectsAspect,
            "A `struct` with a mutating method, copied on assignment and on a by-value call and returned.",
            "A mutable C# `struct`, the same copies.",
            [C("structs.c", "C by hand", CStyle.Idiomatic, "A C struct: C's own value semantics.")],
            70_000),

        // Sum types and errors.
        Kernel(
            "enums", SumTypesAspect,
            "A payload enum built from a literal `match` and destructured by another, plus a plain enum turned by an exhaustive `match`.",
            "An abstract record with three sealed cases and switch expressions; a C# `enum` for the plain one.",
            [C("enums.c", "C by hand", CStyle.Idiomatic, "A tagged union by value and `switch`.")],
            80_000),
        Kernel(
            "optional", SumTypesAspect,
            "A function returning `Int?`, consumed with `??` and a `!= null` test.",
            "`long?` (`Nullable<long>`).",
            [C("optional.c", "C by hand", CStyle.Idiomatic, "A flag and a value returned together.")],
            300_000),
        Kernel(
            "result", SumTypesAspect,
            "`Result<Int, String>` built with `Ok`/`Err`, propagated by two `?`, and matched; one call in ten takes the error path.",
            "An abstract `Result` record with `Ok` and `Err` cases and an early return for each `?`.",
            [C("result.c", "C by hand", CStyle.Idiomatic, "A struct with an ok flag returned by value.")],
            60_000),
        Kernel(
            "exceptions", SumTypesAspect,
            "`try`/`catch` around a call that throws an `Error` one time in fifty.",
            "A custom `Exception` thrown and caught.",
            [
                C("exceptions.longjmp.c", "C by hand, setjmp/longjmp", CStyle.RuntimeShaped, "The nearest C has to throwing: a jump buffer per `try`."),
                C("exceptions.c", "C by hand, error codes", CStyle.Idiomatic, "An error code the caller tests, which is how C writes this.")
            ],
            400_000),

        // Strings.
        Kernel(
            "strings", StringsAspect,
            "`\"frog\" + str(i % 1000)`, then an interpolation `\"${name}:${i % 7}\"`, its `length` and a `contains`.",
            "Concatenation, `ToString`, an interpolated string, `Length` and `Contains`.",
            [
                C("strings.heap.c", "C by hand, heap strings", CStyle.RuntimeShaped, "Every string an immutable heap copy, as in Froglet and C#."),
                C("strings.c", "C by hand", CStyle.Idiomatic, "`snprintf` into a stack buffer.")
            ],
            200_000),
        Kernel(
            "string-build", StringsAspect,
            "`line = line + str(i % 10)` until the line reaches 64 characters, then `indexOf` and a reset: a string grown one character at a time.",
            "The same concatenation — not a `StringBuilder`, which Froglet does not have.",
            [
                C("string-build.heap.c", "C by hand, heap strings", CStyle.RuntimeShaped, "A new heap string per step, the old one copied and freed."),
                C("string-build.c", "C by hand", CStyle.Idiomatic, "One buffer appended in place with `snprintf`.")
            ],
            500_000),
        Kernel(
            "text", StringsAspect,
            "The String library on one sentence: `trim`, `substring`, `toUpper`, `replace`, `indexOf`, `startsWith`, `endsWith`.",
            "The same `string` methods, ordinal and invariant as Froglet's.",
            [
                C("text.heap.c", "C by hand, heap strings", CStyle.RuntimeShaped, "Each method returns a fresh heap copy."),
                C("text.c", "C by hand, optimised", CStyle.Optimised, "Views instead of copies; only the two rewritten strings are written, on the stack.")
            ],
            200_000)
    ];

    /// <summary>A suite kernel whose Froglet source is the embedded <c>name.flet</c>.</summary>
    private static SuiteKernel Kernel(
        string name,
        string aspect,
        string description,
        string csharpDescription,
        IReadOnlyList<HandWrittenC> handWritten,
        int suiteIterations,
        KernelResultKind resultKind = KernelResultKind.Int) => new(
        name,
        aspect,
        description,
        ReadResource($"{name}.flet"),
        $"Tools/FrogletBenchmarks/Suite/Kernels/{name}.flet",
        CSharpFor(name),
        csharpDescription,
        handWritten,
        suiteIterations,
        resultKind)
    {
        Rust = TryReadResource($"{name}.rs"),
        Cpp = TryReadResource($"{name}.cpp")
    };

    private static HandWrittenC C(string file, string label, CStyle style, string description) =>
        new(label, style, ReadResource(file), description);

    private static Func<int, long> CSharpFor(string name) => name switch
    {
        "control" => CSharpCounterparts.Control.Run,
        "calls" => CSharpCounterparts.Calls.Run,
        "widths" => CSharpCounterparts.Widths.Run,
        "float" => iterations => BitConverter.DoubleToInt64Bits(CSharpCounterparts.FloatMath.Run(iterations)),
        "units" => CSharpCounterparts.Units.Run,
        "closures" => CSharpCounterparts.Closures.Run,
        "refs" => CSharpCounterparts.Refs.Run,
        "nested" => CSharpCounterparts.Nested.Run,
        "record-list" => CSharpCounterparts.RecordList.Run,
        "sort" => CSharpCounterparts.Sort.Run,
        "slices" => CSharpCounterparts.Slices.Run,
        "map-int" => CSharpCounterparts.MapInt.Run,
        "map-string" => CSharpCounterparts.MapString.Run,
        "deque" => CSharpCounterparts.DequeBothEnds.Run,
        "priority-queue" => CSharpCounterparts.PriorityQueueTies.Run,
        "set-int" => CSharpCounterparts.SetInt.Run,
        "sorted-map" => CSharpCounterparts.SortedMapInt.Run,
        "persistent-list" => CSharpCounterparts.PersistentListInt.Run,
        "persistent-map" => CSharpCounterparts.PersistentMapInt.Run,
        "slot-map" => CSharpCounterparts.SlotMapInt.Run,
        "methods" => CSharpCounterparts.Methods.Run,
        "objects" => CSharpCounterparts.Objects.Run,
        "dispatch" => CSharpCounterparts.Dispatch.Run,
        "structs" => CSharpCounterparts.Structs.Run,
        "enums" => CSharpCounterparts.Enums.Run,
        "optional" => CSharpCounterparts.Optional.Run,
        "result" => CSharpCounterparts.Results.Run,
        "exceptions" => CSharpCounterparts.Exceptions.Run,
        "strings" => CSharpCounterparts.Strings.Run,
        "string-build" => CSharpCounterparts.StringBuild.Run,
        "text" => CSharpCounterparts.Text.Run,
        "ecs" => CSharpCounterparts.Ecs.Run,
        _ => throw new InvalidOperationException($"Kernel '{name}' has no C# counterpart.")
    };

    private static string? TryReadResource(string file)
    {
        using Stream? stream = typeof(KernelCatalog).Assembly.GetManifestResourceStream($"kernels/{file}");
        if (stream is null)
            return null;
        using StreamReader reader = new(stream);
        return reader.ReadToEnd();
    }

    private static string ReadResource(string file)
    {
        using Stream stream = typeof(KernelCatalog).Assembly.GetManifestResourceStream($"kernels/{file}")
            ?? throw new InvalidOperationException(
                $"The suite kernel '{file}' is not embedded; check Suite/Kernels and the project file.");
        using StreamReader reader = new(stream);
        return reader.ReadToEnd();
    }
}
