using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Hosting;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The native runtime's memory (Froglet/Native/froglet-rt-mem.h, Docs/froglet/memory.md): a world's heap and counters,
/// the collector's settings and reserve, the leak registry, and the leaks it exists to catch. Every test builds a
/// Froglet <c>kernel</c> natively with a C <c>main</c> of its own, on the C library's malloc under AddressSanitizer
/// (which also checks that every block the runtime frees is one it took: FROGLET_MEM_CHECK) and on mimalloc.
/// </summary>
public sealed class CMemoryTests
{
    internal static readonly FletHost Host = new FletHostBuilder()
        .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
        .Build();

    /// <summary>The two allocators a world can have.</summary>
    /// <summary>The C library's malloc under ASan and UBSan; mimalloc; the C library's malloc alone, for what a sanitizer
    /// build leaves out (malloc_trim: FROGLET_MEM_CHECK).</summary>
    public enum Allocator { SystemWithSanitizers, Mimalloc, System }

    // ---- leaks: every shape of cycle the collector exists for, on both allocators ------------------------------

    public static TheoryData<string, string, long, string> LeakPrograms() => new()
    {
        // Two objects holding each other: the simple cycle.
        { "simple cycle", """
            class Node { var value: Int = 0; var next: Node? = null; }
            fun kernel(iterations: Int): Int {
                Int total = 0;
                Int index = 0;
                while (index < iterations) {
                    Node a = Node();
                    Node b = Node();
                    a.value = index;
                    a.next = b;
                    b.next = a;
                    total += a.value;
                    index += 1;
                }
                return total;
            }
            """, 5000, "ok 12497500" },
        // Two rings sharing a node, each holding the other's head: crossed cycles.
        { "crossed cycles", """
            class Node { var value: Int = 0; var next: Node? = null; var other: Node? = null; }
            fun kernel(iterations: Int): Int {
                Int total = 0;
                Int index = 0;
                while (index < iterations) {
                    Node a = Node();
                    Node b = Node();
                    Node c = Node();
                    Node d = Node();
                    a.next = b; b.next = a;
                    c.next = d; d.next = c;
                    a.other = c; c.other = a;
                    b.other = d; d.other = b;
                    a.value = index;
                    total += a.value + 1;
                    index += 1;
                }
                return total;
            }
            """, 3000, "ok 4501500" },
        // A recursive local function: the closure's captured cell holds the closure.
        { "closure capturing itself", """
            fun depth(n: Int): Int {
                fun countdown(k: Int): Int {
                    if (k <= 0) { return 0; }
                    return 1 + countdown(k - 1);
                }
                return countdown(n);
            }
            fun kernel(iterations: Int): Int {
                Int total = 0;
                Int index = 0;
                while (index < iterations) {
                    total += depth(index % 5);
                    index += 1;
                }
                return total;
            }
            """, 3000, "ok 6000" },
        // Closures held by an object they capture: a cycle through an object, a closure and a capture cell.
        { "closure stored in what it captures", """
            class Holder { var callbacks: List<fun(): Int> = []; var value: Int = 0; }
            fun kernel(iterations: Int): Int {
                Int total = 0;
                Int index = 0;
                while (index < iterations) {
                    Holder holder = Holder();
                    holder.value = index;
                    holder.callbacks.add(fun(): Int => holder.value + 1);
                    var call = holder.callbacks[0];
                    total += call();
                    index += 1;
                }
                return total;
            }
            """, 3000, "ok 4501500" },
        // Mutable lists holding each other, and a list holding itself through Any.
        { "mutable lists", """
            class Bag { var items: List<Bag> = []; var value: Int = 0; }
            fun kernel(iterations: Int): Int {
                Int total = 0;
                Int index = 0;
                while (index < iterations) {
                    Bag a = Bag();
                    Bag b = Bag();
                    a.items.add(b);
                    b.items.add(a);
                    b.items.add(b);
                    List<Any> self = [];
                    self.add(self);
                    self.add(index);
                    a.value = index;
                    total += a.items.length + b.items.length + self.length + a.value;
                    index += 1;
                }
                return total;
            }
            """, 3000, "ok 4513500" },
    };

    // Shapes with no cycle, whose counts alone must leave the world empty: the collector need not run.
    public static TheoryData<string, string, long, string, Allocator> AcyclicPrograms()
    {
        TheoryData<string, string, long, string, Allocator> programs = new();
        foreach (Allocator allocator in new[] { Allocator.SystemWithSanitizers, Allocator.Mimalloc })
        foreach ((string shape, string source, long argument, string expected) in s_acyclic)
            programs.Add(shape, source, argument, expected, allocator);
        return programs;
    }

    private static readonly (string Shape, string Source, long Argument, string Expected)[] s_acyclic =
    [
        // Persistent versions written in place when the local held the only count (`x = x.set(...)`), shared
        // with versions saved along the way, with counted String elements replaced in place: not a cycle, but the
        // count of every node and element must stay exact for the world to end empty.
        ( "persistent versions reused in place", """
            // Reading by position flattens the map while its only count is the caller's; a later set in place must drop that order.
            fun keySum(map: PersistentMap<Int, String>): Int {
                Int sum = 0;
                for (k in map) { sum += k % 7; }
                return sum;
            }
            fun kernel(iterations: Int): Int {
                PersistentList<String> names = PersistentList<String>();
                PersistentMap<Int, String> byKey = PersistentMap<Int, String>();
                PersistentList<Int> numbers = PersistentList<Int>();
                PersistentList<String> savedNames = names;
                PersistentMap<Int, String> savedMap = byKey;
                PersistentList<Int> savedNumbers = numbers;
                // Three keys whose .NET hash is the same, in a map nothing else holds: absent keys looked for in its
                // collision node, set and removed in place, before and after that node shrinks.
                PersistentMap<Int, String> clash = PersistentMap<Int, String>();
                clash = clash.set(8 * 4294967297, "a");
                clash = clash.set(9 * 4294967297, "b");
                clash = clash.set(10 * 4294967297, "c");
                clash = clash.remove(13 * 4294967297);
                clash = clash.set(14 * 4294967297, "d");
                clash = clash.remove(9 * 4294967297);
                clash = clash.remove(15 * 4294967297);
                clash = clash.set(10 * 4294967297, "e");
                Int total = keySum(clash) + clash.length;
                Int index = 0;
                while (index < iterations) {
                    String name = "n" + str(index % 97);
                    if (names.length < 300) {
                        names = names.add(name);
                        numbers = numbers.add(index);
                    } else {
                        names = names.set((index * 31) % 300, name);
                        numbers = numbers.set((index * 17) % 300, index);
                    }
                    byKey = byKey.set(index % 211, name);
                    if (index % 3 == 0) { byKey = byKey.remove((index * 7) % 211); }
                    // Six keys with one hash (an Int key hashes as .NET hashes its double, and 8 to 15 times 4294967297 meet): a
                    // collision node, its entries replaced in place.
                    byKey = byKey.set((index % 6 + 8) * 4294967297, name);
                    if (index % 7 == 0) { byKey = byKey.remove((index % 6 + 8) * 4294967297); }
                    // Another of the six, present at any position or absent.
                    if (index % 7 == 3) { byKey = byKey.remove(((index + 2) % 6 + 8) * 4294967297); }
                    if (index % 100 == 37) {
                        total += keySum(byKey);
                        // A remove in place after a read by position must drop that order too.
                        byKey = byKey.remove(index % 211);
                        total += keySum(byKey);
                    }
                    if (index % 50 == 0) {
                        savedNames = names;
                        savedMap = byKey;
                        savedNumbers = numbers;
                    }
                    // Just saved: the map is shared, so remove must leave the saved version whole.
                    if (index % 100 == 50) {
                        byKey = byKey.remove(index % 211);
                        total += keySum(savedMap);
                    }
                    total += names[index % names.length].length + numbers[index % numbers.length] % 13 +
                        (byKey.get(index % 211) ?? "").length + savedNames.length + savedNumbers.length + savedMap.length;
                    index += 1;
                }
                return total;
            }
            """, 5000, "ok 3897072"),
        // Checked +, -, *, / and % failing inside a try: overflow, MIN % -1 and division by a zero variable, beside
        // divisions by a variable that succeed. The catch reads the variable the failing operation was to write,
        // so a failure noticed late (after the store) changes the answer, and the error leaves nothing behind.
        ("arithmetic overflow caught", """
            fun kernel(iterations: Int): Int {
                Int caught = 0;
                Int total = 0;
                Int index = 0;
                while (index < iterations) {
                    Int op = index % 6;
                    Int a = index;
                    Int b = 7 + index % 5;
                    if ((index / 6) % 3 == 0) {
                        a = 9223372036854775807 - (index / 6) % 2;
                        if (op == 1 || op == 3 || op == 5) { a = -9223372036854775807 - 1; }
                        b = 2;
                        if (op == 3) { b = 3; }
                        if (op == 3 && (index / 6) % 4 == 0) { b = -1; }
                        if (op >= 4) { b = 0; }
                        if (op == 4 && (index / 6) % 4 == 1) { a = -9223372036854775807 - 1; b = -1; }
                    }
                    Int r = index;
                    try {
                        if (op == 0) { r = a + b; }
                        else if (op == 1) { r = a - b; }
                        else if (op == 2) { r = a * b; }
                        else if (op == 3) { r = a % b; }
                        else if (op == 4) { r = a / b; }
                        else { r = a % b; }
                        total = (total + r % 1000) % 1000000;
                    } catch (e) {
                        caught += 1;
                        total = (total + r % 1000) % 1000000;
                    }
                    // Floating division and remainder by a zero held in a variable.
                    if (index % 20 == 1) {
                        Int k = (index / 20) % 2;
                        Float f = index * 1.5;
                        Float fz = k * 1.0;
                        try { Float fq = f / fz; if (fq > 0.0) { total = (total + 3) % 1000000; } } catch (e) { caught += 1; }
                        try { Float fr = f % fz; if (fr >= 0.0) { total = (total + 4) % 1000000; } } catch (e) { caught += 1; }
                    }
                    index += 1;
                }
                return caught * 1000000 + total;
            }
            """, 600, "ok 209126172"),
    ];

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void AnAcyclicShapeLeaksNothingWhenAnAllocationFails(int shape)
    {
        // Each shape run with allocations failing one at a time at a sample of points and at random from five seeds,
        // under ASan and UBSan: whatever the run's answer, nothing it built is left alive — an element handed to a
        // persistent collection whose copy failed included.
        (string name, string source, long argument, _) = s_acyclic[shape];
        if (Build(source, Allocator.SystemWithSanitizers, MainReporting) is not { } program)
            return;
        using (program)
        {
            long allocations = program.Run(argument).Value("allocations");
            List<Dictionary<string, string>> runs = [];
            for (long at = 1; at <= allocations; at += Math.Max(1, allocations / 40))
                runs.Add(new() { ["FROGLET_FAIL_ALLOC_AT"] = at.ToString(System.Globalization.CultureInfo.InvariantCulture) });
            for (int seed = 1; seed <= 5; seed++)
                runs.Add(new() { ["FROGLET_FAIL_ALLOC_ONE_IN"] = "50", ["FROGLET_FAIL_ALLOC_SEED"] = seed.ToString(System.Globalization.CultureInfo.InvariantCulture) });
            foreach (Dictionary<string, string> environment in runs)
            {
                string setting = string.Join(" ", environment.Select(pair => pair.Key + "=" + pair.Value));
                Report report = program.Run(argument, environment);
                Assert.DoesNotContain("AddressSanitizer", report.Output);
                Assert.DoesNotContain("runtime error:", report.Output);
                Assert.True(report.Leaked == 0, $"{name} with {setting} leaked:\n{report.Output}");
                Assert.True(report.Value("drained_live_blocks") == 0, $"{name} with {setting}:\n{report.Output}");
            }
        }
    }

    [Theory]
    [MemberData(nameof(AcyclicPrograms))]
    public void NoAcyclicShapeLeaks(string shape, string source, long argument, string expected, Allocator allocator) =>
        AssertNoLeak(shape, source, argument, expected, allocator, cycles: false);

    [Theory]
    [MemberData(nameof(LeakPrograms))]
    public void NoCycleShapeLeaksOnTheCLibrarysMalloc(string shape, string source, long argument, string expected) =>
        AssertNoLeak(shape, source, argument, expected, Allocator.SystemWithSanitizers);

    [Theory]
    [MemberData(nameof(LeakPrograms))]
    public void NoCycleShapeLeaksOnMimalloc(string shape, string source, long argument, string expected) =>
        AssertNoLeak(shape, source, argument, expected, Allocator.Mimalloc);

    private static void AssertNoLeak(string shape, string source, long argument, string expected, Allocator allocator,
        bool cycles = true)
    {
        if (Build(source, allocator, MainReporting) is not { } program)
            return;
        using (program)
        {
            Report report = program.Run(argument);
            Assert.True(expected == report.Answer, $"{shape}: {report.Answer}\n{report.Output}");
            Assert.True(report.Leaked == 0, $"{shape} leaked:\n{report.Output}");
            if (cycles)
                Assert.True(report.Value("collections") > 0, $"{shape}: the collector never ran\n{report.Output}");
            // Every block of the world was given back: what is left once the pool is drained is nothing at all.
            Assert.True(report.Value("drained_live_blocks") == 0, $"{shape}:\n{report.Output}");
            Assert.Equal(0, report.Value("drained_bytes"));
        }
    }

    [Theory]
    [InlineData(Allocator.SystemWithSanitizers)]
    [InlineData(Allocator.Mimalloc)]
    public void ALongChainIsFreedWithoutRecursingOncePerLink(Allocator allocator)
    {
        // A chain of records through a field that is not the last one, and lists nested in lists, each 300 000 deep:
        // freeing them once took a stack frame per link and overflowed the stack natively (the VM printed the answer).
        // Dying children now go through the world's queue. Beside them, a chain through the last field (walked in a
        // loop) whose links hold computed strings, and a tree whose records lose two record fields at once.
        const string source = """
            record Node { next: Node?, value: Int }
            record Pair { left: Node?, right: Node? }
            record Link { value: Int, label: String, rest: Link? }
            record Tree { left: Tree?, right: Tree?, name: String }
            fun build(depth: Int): Tree? {
                if (depth == 0) { return null; }
                return Tree(left: build(depth - 1), right: build(depth - 1), name: "t" + str(depth));
            }
            fun kernel(iterations: Int): Int {
                Node? head = null;
                Int index = 0;
                while (index < iterations) {
                    head = Node(next: head, value: index);
                    index += 1;
                }
                Pair pair = Pair(left: head, right: head);
                List<Any> nested = [];
                index = 0;
                while (index < iterations) {
                    List<Any> outer = [nested, index];
                    nested = outer;
                    index += 1;
                }
                Link? chain = null;
                index = 0;
                while (index < iterations) {
                    chain = Link(value: index, label: "l" + str(index % 1000), rest: chain);
                    index += 1;
                }
                Tree? tree = build(14);
                Int labels = 0;
                if (chain != null) { labels = chain.label.length; }
                Int names = 0;
                if (tree != null) { names = tree.name.length; }
                return (pair.left?.value ?? -1) + nested.length + (chain?.value ?? -1) + labels + names;
            }
            """;
        if (Build(source, allocator, MainReporting) is not { } program)
            return;
        using (program)
        {
            Report report = program.Run(300000);
            Assert.Equal("ok 600007", report.Answer);
            Assert.Equal(0, report.Leaked);
            Assert.True(report.Value("drained_live_blocks") == 0, report.Output);
        }
    }

    [Theory]
    [InlineData(Allocator.SystemWithSanitizers)]
    [InlineData(Allocator.Mimalloc)]
    public void ALongRunningProgramsMemoryLevelsOff(Allocator allocator)
    {
        // A program that churns cycles, lists and strings for much longer than one collection: its peak must not
        // grow with how long it runs. Run once for N and once for 8N; the peak may differ by the pool and by the
        // collector's slack, never by eight times the garbage.
        const string source = """
            class Node { var value: Int = 0; var next: Node? = null; var label: String = ""; }
            fun kernel(iterations: Int): Int {
                Int total = 0;
                Int index = 0;
                while (index < iterations) {
                    Node a = Node();
                    Node b = Node();
                    a.next = b;
                    b.next = a;
                    a.label = "node " + str(index);
                    List<Int> numbers = [index, index + 1, index + 2];
                    total += numbers.length + a.label.length;
                    index += 1;
                }
                return total;
            }
            """;
        if (Build(source, allocator, MainReporting) is not { } program)
            return;
        using (program)
        {
            Report shortRun = program.Run(20000);
            Report longRun = program.Run(160000);
            Assert.Equal(0, shortRun.Leaked);
            Assert.Equal(0, longRun.Leaked);
            long shortPeak = shortRun.Value("peak");
            long longPeak = longRun.Value("peak");
            Assert.True(longPeak <= shortPeak * 3 / 2 + 64 * 1024,
                $"The peak grew with the run's length: {shortPeak} B for 20 000 iterations, {longPeak} B for 160 000.\n" +
                longRun.Output);
        }
    }

    // ---- the leak tools ---------------------------------------------------------------------------------------

    [Theory]
    [InlineData(Allocator.SystemWithSanitizers)]
    [InlineData(Allocator.Mimalloc)]
    public void TheLeakCheckNamesWhatABlockLeftAliveByType(Allocator allocator)
    {
        // "This block does not leak", failing on purpose: the program keeps what it made in a global, so the block
        // (the call) leaves three Nodes and a String alive. The check names them, most numerous first; once the
        // globals are released, a second check from the same mark finds nothing.
        const string source = """
            class Node { var value: Int = 0; var next: Node? = null; }
            var kept: List<Node> = [];
            var label: String = "";
            fun kernel(iterations: Int): Int {
                Int index = 0;
                while (index < iterations) {
                    Node node = Node();
                    node.value = index;
                    kept.add(node);
                    index += 1;
                }
                label = "kept " + str(kept.length);
                return kept.length;
            }
            """;
        if (BuildProgram(source, allocator, """
                uint64_t mark = froglet_leak_mark();
                kernel_entry(&status);
                int64_t answer = froglet_as_i64(flet_program_global(GLOBAL_RESULT));
                printf("ok %lld\n", (long long)answer);
                printf("first=%llu\n", (unsigned long long)froglet_leak_check(mark, line, NULL));
                flet_program_release();
                printf("second=%llu\n", (unsigned long long)froglet_leak_check(mark, line, NULL));
                """, "Int result = kernel(3);") is not { } program)
            return;
        using (program)
        {
            Report report = program.Run(0);
            Assert.Equal("ok 3", report.Answer);
            // Equal counts come in the order their first cell was born (the list, then the label), not in the
            // registry's order, which follows addresses: a rebuild of the same program once printed them swapped.
            Assert.Contains("leak 3 Node\nleak 1 List<Node>\nleak 1 String\n", report.Output.ReplaceLineEndings("\n"));
            Assert.Contains("first=5", report.Output); // three Nodes, the list, the label
            Assert.Contains("second=0", report.Output);
        }
    }

    [Theory]
    [InlineData(Allocator.SystemWithSanitizers)]
    [InlineData(Allocator.Mimalloc)]
    public void TheLeakCheckListsEqualCountsInTheOrderTheyWereBorn(Allocator allocator)
    {
        // Twelve types with one cell each: the registry holds them in an order that follows their addresses (a mixed
        // hash), which twelve cells almost never share with their order of birth. The report must not show it: the
        // same program prints the same lines on every build.
        const int types = 12;
        var source = new System.Text.StringBuilder();
        for (int index = 0; index < types; index++)
            source.Append($"class Kind{index} {{ var value: Int = {index}; }}\nvar kept{index}: Kind{index}? = null;\n");
        source.Append("fun kernel(iterations: Int): Int {\n");
        for (int index = 0; index < types; index++)
            source.Append($"    kept{index} = Kind{index}();\n");
        source.Append("    return iterations;\n}\n");
        if (BuildProgram(source.ToString(), allocator, """
                uint64_t mark = froglet_leak_mark();
                kernel_entry(&status);
                int64_t answer = froglet_as_i64(flet_program_global(GLOBAL_RESULT));
                printf("ok %lld\n", (long long)answer);
                printf("first=%llu\n", (unsigned long long)froglet_leak_check(mark, line, NULL));
                flet_program_release();
                """, $"Int result = kernel({types});") is not { } program)
            return;
        using (program)
        {
            Report report = program.Run(0);
            Assert.Equal($"ok {types}", report.Answer);
            string expected = string.Concat(Enumerable.Range(0, types).Select(index => $"leak 1 Kind{index}\n"));
            Assert.Contains(expected, report.Output.ReplaceLineEndings("\n"));
            Assert.Contains($"first={types}", report.Output);
        }
    }

    [Theory]
    [InlineData(Allocator.SystemWithSanitizers)]
    [InlineData(Allocator.Mimalloc)]
    public void ClosingAWorldReportsWhatIsStillAliveAndGivesItAllBack(Allocator allocator)
    {
        // A world closed while a global still holds a cycle: the close reports it as a leak, by type, and gives
        // the memory back (with mimalloc, the heap is destroyed whole; ASan would report a leak on malloc only if
        // the runtime lost track of a block — the report lines say it did not).
        const string source = """
            class Node { var value: Int = 0; var next: Node? = null; }
            var ring: Node? = null;
            fun kernel(iterations: Int): Int {
                Node a = Node();
                Node b = Node();
                a.next = b;
                b.next = a;
                ring = a;
                return iterations;
            }
            """;
        if (BuildProgram(source, allocator, """
                kernel_entry(&status);
                printf("ok %lld\n", (long long)froglet_as_i64(flet_program_global(GLOBAL_RESULT)));
                uint64_t alive = froglet_world_close(froglet_world_current(), line, NULL);
                printf("alive=%llu\n", (unsigned long long)alive);
                """, "Int result = kernel(7);") is not { } program)
            return;
        using (program)
        {
            Report report = program.Run(0);
            Assert.Equal("ok 7", report.Answer);
            Assert.Contains("still alive when the world closed", report.Output);
            Assert.Contains("leak 2 Node", report.Output);
            Assert.DoesNotContain("alive=0", report.Output);
        }
    }

    // ---- counters and settings --------------------------------------------------------------------------------

    [Theory]
    [InlineData(Allocator.SystemWithSanitizers)]
    [InlineData(Allocator.Mimalloc)]
    public void TheCountersFollowWhatTheWorldHolds(Allocator allocator)
    {
        // A list of a hundred thousand Ints is 800 000 bytes of storage at least: while it lives the world holds that
        // much, its peak says so afterwards, and once it is gone and the pool is drained the world holds nothing.
        const string source = """
            fun kernel(iterations: Int): Int {
                List<Int> numbers = [];
                Int index = 0;
                while (index < iterations) {
                    numbers.add(index);
                    index += 1;
                }
                return numbers.length;
            }
            """;
        if (Build(source, allocator, MainReporting) is not { } program)
            return;
        using (program)
        {
            Report report = program.Run(100000);
            Assert.Equal("ok 100000", report.Answer);
            Assert.InRange(report.Value("peak"), 800000, 8000000);
            Assert.True(report.Value("allocations") > 2, report.Output);
            Assert.Equal(allocator == Allocator.Mimalloc ? 1 : 0, report.Value("allocator"));
            Assert.Equal(0, report.Value("drained_bytes"));
            Assert.Equal(0, report.Value("failed"));
        }
    }

    [Theory]
    [InlineData(Allocator.SystemWithSanitizers)]
    [InlineData(Allocator.Mimalloc)]
    public void TheCollectorsThresholdAndThePoolsCapAreSetFromTheEnvironment(Allocator allocator)
    {
        const string source = """
            class Node { var value: Int = 0; var next: Node? = null; }
            fun kernel(iterations: Int): Int {
                Int total = 0;
                Int index = 0;
                while (index < iterations) {
                    Node a = Node();
                    Node b = Node();
                    a.next = b;
                    b.next = a;
                    total += 1;
                    index += 1;
                }
                return total;
            }
            """;
        if (Build(source, allocator, MainReporting) is not { } program)
            return;
        using (program)
        {
            Report byDefault = program.Run(20000);
            Report eager = program.Run(20000, new() { ["FROGLET_GC_THRESHOLD"] = "16" });
            Report unpooled = program.Run(20000, new() { ["FROGLET_POOL_CAPACITY"] = "0" });
            Assert.Equal(0, byDefault.Leaked);
            Assert.Equal(0, eager.Leaked);
            Assert.Equal(0, unpooled.Leaked);
            // 20 000 candidates: about 4 collections at 4096, more than a thousand at 16.
            Assert.InRange(byDefault.Value("collections"), 1, 10);
            Assert.True(eager.Value("collections") > 1000, eager.Output);
            Assert.True(eager.Value("peak") < byDefault.Value("peak"), $"{eager.Output}\n{byDefault.Output}");
            Assert.Equal(0, unpooled.Value("pooled"));
            Assert.True(byDefault.Value("pooled") > 0, byDefault.Output);
        }
    }

    [Theory]
    [InlineData(Allocator.SystemWithSanitizers)]
    [InlineData(Allocator.Mimalloc)]
    public void CollectionsThatFindNoGarbageRaiseTheThresholdUnlessOneIsGiven(Allocator allocator)
    {
        // 50 000 live nodes of a cyclic type, each read again and again: every read drops a count that does not
        // reach zero, so each is a candidate, and no collection finds garbage. With the threshold the world was
        // given (the environment's), the buffer fills every 4096 candidates; left to itself, the world doubles its
        // threshold after each fruitless collection (froglet_gc_adapt).
        const string source = """
            class Node { var value: Int = 1; var next: Node? = null; }
            fun kernel(iterations: Int): Int {
                List<Node> kept = [];
                for (i in 0..50000) {
                    Node node = Node();
                    node.next = node;
                    kept.add(node);
                }
                Int total = 0;
                Int index = 0;
                while (index < iterations) {
                    Node node = kept[index % 50000];
                    total += node.value;
                    index += 1;
                }
                for (node in kept) { node.next = null; }
                return total;
            }
            """;
        if (Build(source, allocator, MainReporting) is not { } program)
            return;
        using (program)
        {
            Report adaptive = program.Run(400000);
            Report given = program.Run(400000, new() { ["FROGLET_GC_THRESHOLD"] = "4096" });
            Assert.Equal(0, adaptive.Leaked);
            Assert.Equal(0, given.Leaked);
            Assert.True(given.Value("collections") >= 50, given.Output);
            Assert.True(adaptive.Value("collections") * 4 < given.Value("collections"),
                $"{adaptive.Output}\n{given.Output}");
        }
    }

    [Theory]
    [InlineData(Allocator.SystemWithSanitizers)]
    [InlineData(Allocator.Mimalloc)]
    public void ACollectionBoundedInTimeLeavesTheRestForTheNextCall(Allocator allocator)
    {
        // Cycles are made in a world that collects only when idle (gc_idle_only, and a threshold too high to reach),
        // so they are all still waiting when the call returns; then the host collects in slices of about a
        // nanosecond — one slice of FROGLET_GC_SLICE candidates per call — until none is left: each call leaves
        // fewer, and the last leaves the world without a leak.
        const string source = """
            class Node { var value: Int = 0; var next: Node? = null; }
            fun kernel(iterations: Int): Int {
                Int index = 0;
                while (index < iterations) {
                    Node a = Node();
                    Node b = Node();
                    a.next = b;
                    b.next = a;
                    index += 1;
                }
                return iterations;
            }
            """;
        if (Build(source, allocator, """
                uint64_t mark = froglet_leak_mark();
                int64_t answer = kernel(n, &status);
                printf("ok %lld\n", (long long)answer);
                printf("waiting=%llu\n", (unsigned long long)froglet_cycle_root_count);
                uint64_t calls = 0, previous = froglet_cycle_root_count, shrinking = 1;
                while (froglet_cycle_root_count != 0 && calls < 100000) {
                    uint64_t left = froglet_gc_step(1);
                    if (left >= previous) shrinking = 0;
                    previous = left;
                    calls++;
                }
                printf("calls=%llu shrinking=%llu\n", (unsigned long long)calls, (unsigned long long)shrinking);
                printf("leaked=%llu\n", (unsigned long long)froglet_leak_check(mark, line, NULL));
                """, config: "config.gc_threshold = 1000000u; config.gc_idle_only = 1u;") is not { } program)
            return;
        using (program)
        {
            Report report = program.Run(3000);
            Assert.Equal("ok 3000", report.Answer);
            Assert.InRange(report.Value("waiting"), 3000, 6000);
            Assert.True(report.Value("calls") >= 10, report.Output);
            Assert.Equal(1, report.Value("shrinking"));
            Assert.Equal(0, report.Leaked);
        }
    }

    [Theory]
    [InlineData(Allocator.SystemWithSanitizers)]
    [InlineData(Allocator.Mimalloc)]
    public void TrimmingAWorldGivesBackItsPoolAndItsCycles(Allocator allocator)
    {
        // The releaser a host's memory governor calls (frog-memory): in a world that collects only when idle, the
        // cycles a call left and the pool's cells are still held; trim gives them back and says how many bytes.
        const string source = """
            class Node { var value: Int = 0; var next: Node? = null; }
            fun kernel(iterations: Int): Int {
                Int index = 0;
                while (index < iterations) {
                    Node a = Node();
                    Node b = Node();
                    a.next = b;
                    b.next = a;
                    index += 1;
                }
                return iterations;
            }
            """;
        if (Build(source, allocator, """
                int64_t answer = kernel(n, &status);
                printf("ok %lld\n", (long long)answer);
                FrogletMemoryStats stats;
                stats.size = sizeof stats;
                froglet_world_stats(froglet_world_current(), &stats);
                uint64_t held = stats.bytes;
                uint64_t given = froglet_world_trim(froglet_world_current(), 0);
                froglet_world_stats(froglet_world_current(), &stats);
                printf("given_all=%d left=%llu\n", given == held - stats.bytes && given > 0, (unsigned long long)stats.bytes);
                """, config: "config.gc_threshold = 1000000u; config.gc_idle_only = 1u;") is not { } program)
            return;
        using (program)
        {
            Report report = program.Run(2000);
            Assert.Equal("ok 2000", report.Answer);
            Assert.Equal(1, report.Value("given_all"));
            Assert.Equal(0, report.Value("left"));
        }
    }

    [Theory]
    [InlineData(Allocator.SystemWithSanitizers)]
    [InlineData(Allocator.Mimalloc)]
    public void AWorldThatFreedABurstGivesItsPagesBackBeforeItGoesIdle(Allocator allocator)
    {
        // A call that builds and drops a list of 200 000 Ints frees well over the 1 MiB trim threshold: the safe point
        // at its return gives the free pages back (mimalloc's heap collection, malloc_trim on glibc), so a world that
        // goes idle after it does not keep them. With mimalloc, the pages the heap still holds are then a few KiB.
        // FROGLET_TRIM_THRESHOLD=0 turns it off.
        const string source = """
            fun kernel(iterations: Int): Int {
                List<Int> numbers = [];
                Int index = 0;
                while (index < iterations) { numbers.add(index); index += 1; }
                return numbers.length;
            }
            """;
        if (Build(source, allocator, MainReporting) is not { } program)
            return;
        using (program)
        {
            Report trimmed = program.Run(200000);
            Assert.Equal("ok 200000", trimmed.Answer);
            Assert.True(trimmed.Value("trims") >= 1, trimmed.Output);
            Assert.True(trimmed.Value("freed_since_trim") < 1024 * 1024, trimmed.Output);
            if (allocator == Allocator.Mimalloc)
                Assert.True(trimmed.Value("heap_committed") < 256 * 1024, trimmed.Output);
            Report untrimmed = program.Run(200000, new() { ["FROGLET_TRIM_THRESHOLD"] = "0" });
            Assert.Equal(0, untrimmed.Value("trims"));
        }
    }

    [Theory]
    [InlineData(Allocator.SystemWithSanitizers)]
    [InlineData(Allocator.Mimalloc)]
    public void TheAutomaticTrimWaitsItsIntervalBetweenTwoTrims(Allocator allocator)
    {
        // Two bursts in a row: the first call's return trims, the second's does not (less than 100 ms since), though
        // what it freed is over the threshold; a safe point once the interval has passed trims it. The rate limit is
        // only checked when both calls ran within 90 ms (a loaded machine may be slower), the later trim always.
        const string source = """
            fun kernel(iterations: Int): Int {
                List<Int> numbers = [];
                Int index = 0;
                while (index < iterations) { numbers.add(index); index += 1; }
                return numbers.length;
            }
            """;
        const string prologue = Clock + """
            /* Plain C11, on every compiler the tests use: waits by reading the clock. */
            static void pause_ms(long long ms) {
                long long until = now_ms() + ms;
                while (now_ms() < until) {
                }
            }
            static uint64_t trims_now(void) {
                FrogletMemoryStats stats;
                stats.size = sizeof stats;
                froglet_world_stats(froglet_world_current(), &stats);
                return stats.trims;
            }
            """;
        if (Build(source, allocator, """
                long long began = now_ms();
                kernel(n, &status);
                uint64_t first = trims_now();
                int64_t answer = kernel(n, &status);
                uint64_t second = trims_now();
                long long elapsed_ms = now_ms() - began;
                pause_ms(150);
                froglet_world_safe_point();
                uint64_t third = trims_now();
                printf("ok %lld\n", (long long)answer);
                printf("first=%llu second=%llu third=%llu quick=%d\n", (unsigned long long)first,
                    (unsigned long long)second, (unsigned long long)third, elapsed_ms < 90);
                """, config: "config.trim_threshold_bytes = 65536u;", prologue: prologue) is not { } program)
            return;
        using (program)
        {
            Report report = program.Run(40000);
            Assert.Equal("ok 40000", report.Answer);
            Assert.Equal(1, report.Value("first"));
            if (report.Value("quick") == 1)
                Assert.Equal(1, report.Value("second"));
            Assert.Equal(report.Value("second") + 1, report.Value("third"));
        }
    }

    [Theory]
    [InlineData(Allocator.SystemWithSanitizers)]
    [InlineData(Allocator.Mimalloc)]
    public void AStatsReadingFillsWhatTheCallersStructureHasRoomFor(Allocator allocator)
    {
        // froglet_world_stats refuses no world, no structure and one under 8 bytes (the size and the allocator); it
        // fills 8 bytes of a structure of 8, and the whole of a larger one from a later header, saying how much it
        // wrote. The collector's own bytes are counted once it has collected.
        const string source = """
            class Node { var value: Int = 0; var next: Node? = null; }
            fun kernel(iterations: Int): Int {
                Int index = 0;
                while (index < iterations) {
                    Node a = Node();
                    Node b = Node();
                    a.next = b;
                    b.next = a;
                    index += 1;
                }
                return iterations;
            }
            """;
        if (Build(source, allocator, """
                int64_t answer = kernel(n, &status);
                froglet_gc_collect();
                printf("ok %lld\n", (long long)answer);
                FrogletMemoryStats stats;
                stats.size = sizeof stats;
                int no_world = froglet_world_stats(NULL, &stats);
                int no_stats = froglet_world_stats(froglet_world_current(), NULL);
                stats.size = 4;
                int tiny = froglet_world_stats(froglet_world_current(), &stats);
                stats.size = 8;
                int eight = froglet_world_stats(froglet_world_current(), &stats);
                unsigned eight_size = stats.size;
                struct { FrogletMemoryStats stats; unsigned char later[64]; } large;
                memset(&large, 0, sizeof large);
                large.stats.size = (uint32_t)sizeof large;
                int whole = froglet_world_stats(froglet_world_current(), &large.stats);
                printf("no_world=%d no_stats=%d tiny=%d eight=%d eight_size=%u whole=%d whole_size=%d collector=%d\n",
                    no_world, no_stats, tiny, eight, eight_size, whole, large.stats.size == sizeof(FrogletMemoryStats),
                    large.stats.collector_bytes > 0);
                """, prologue: "#include <string.h>") is not { } program)
            return;
        using (program)
        {
            Report report = program.Run(1000);
            Assert.Equal("ok 1000", report.Answer);
            Assert.Contains("no_world=0 no_stats=0 tiny=0 eight=1 eight_size=8 whole=1 whole_size=1 collector=1", report.Output);
        }
    }

    // ---- what the collector frees, and what it gives back --------------------------------------------------------

    internal const string StatsNow = """
        FROGLET_MAYBE_UNUSED static FrogletMemoryStats stats_now(void) {
            FrogletMemoryStats stats;
            stats.size = sizeof stats;
            froglet_world_stats(froglet_world_current(), &stats);
            return stats;
        }
        """;

    internal const string Rings = """
        class Node { var value: Int = 0; var next: Node? = null; }
        fun kernel(iterations: Int): Int {
            Int index = 0;
            while (index < iterations) {
                Node a = Node();
                Node b = Node();
                a.next = b;
                b.next = a;
                index += 1;
            }
            return iterations;
        }
        """;

    internal const string IdleCollector = "config.gc_threshold = 1000000u; config.gc_idle_only = 1u;";

    [Theory]
    [InlineData(Allocator.SystemWithSanitizers)]
    [InlineData(Allocator.Mimalloc)]
    public void ACollectionFreesWhatWasReleasedWhileListedAndCountsEveryCellItFrees(Allocator allocator)
    {
        // Each turn leaves a two-object ring, and an object that became a candidate (a global let go of it) and
        // then died while still listed: the collector keeps such a cell until its turn, then frees it. One
        // collection frees all three a turn, and says so: three cells freed, two of them in cycles.
        const string source = """
            class Node { var value: Int = 0; var next: Node? = null; }
            var held: Node? = null;
            fun kernel(iterations: Int): Int {
                Int index = 0;
                while (index < iterations) {
                    Node listed = Node();
                    held = listed;
                    held = null;
                    Node a = Node();
                    Node b = Node();
                    a.next = b;
                    b.next = a;
                    index += 1;
                }
                return iterations;
            }
            """;
        if (BuildProgram(source, allocator, """
                uint64_t mark = froglet_leak_mark();
                kernel_entry(&status);
                int64_t answer = froglet_as_i64(flet_program_global(GLOBAL_RESULT));
                printf("ok %lld\n", (long long)answer);
                uint64_t freed = froglet_gc_collect();
                FrogletMemoryStats stats = stats_now();
                printf("freed=%llu cycle_freed=%llu collections=%llu counted=%d\n", (unsigned long long)freed,
                    (unsigned long long)stats.cycle_cells_freed, (unsigned long long)stats.collections,
                    froglet_cycle_collections == stats.collections);
                printf("leaked=%llu\n", (unsigned long long)froglet_leak_check(mark, line, NULL));
                """, "Int result = kernel(1000);", config: IdleCollector, prologue: StatsNow) is not { } program)
            return;
        using (program)
        {
            Report report = program.Run(0);
            Assert.Equal("ok 1000", report.Answer);
            Assert.Equal(3000, report.Value("freed"));
            Assert.Equal(2000, report.Value("cycle_freed"));
            Assert.Equal(1, report.Value("collections"));
            Assert.Equal(1, report.Value("counted"));
            Assert.Equal(0, report.Leaked);
        }
    }

    [Theory]
    [InlineData(Allocator.SystemWithSanitizers)]
    [InlineData(Allocator.Mimalloc)]
    public void ARingCutByTheEdgeOfASliceIsCollectedWhole(Allocator allocator)
    {
        // Three-object rings give three candidates each, and a slice takes 256 (FROGLET_GC_SLICE), which three does
        // not divide: some rings have one candidate in the slice and two still waiting. Tracing from the one finds
        // the waiting two white; they leave the buffer and are freed with their ring, or the ring leaks and the
        // buffer keeps freed cells.
        const string source = """
            class Node { var value: Int = 0; var next: Node? = null; }
            fun kernel(iterations: Int): Int {
                Int index = 0;
                while (index < iterations) {
                    Node a = Node();
                    Node b = Node();
                    Node c = Node();
                    a.next = b;
                    b.next = c;
                    c.next = a;
                    index += 1;
                }
                return iterations;
            }
            """;
        if (Build(source, allocator, """
                uint64_t mark = froglet_leak_mark();
                int64_t answer = kernel(n, &status);
                printf("ok %lld\n", (long long)answer);
                printf("waiting=%llu\n", (unsigned long long)froglet_cycle_root_count);
                uint64_t calls = 0;
                while (froglet_cycle_root_count != 0 && calls < 100000) {
                    froglet_gc_step(1);
                    calls++;
                }
                printf("calls=%llu cycle_freed=%llu\n", (unsigned long long)calls,
                    (unsigned long long)stats_now().cycle_cells_freed);
                printf("leaked=%llu\n", (unsigned long long)froglet_leak_check(mark, line, NULL));
                """, config: IdleCollector, prologue: StatsNow) is not { } program)
            return;
        using (program)
        {
            Report report = program.Run(1000);
            Assert.Equal("ok 1000", report.Answer);
            Assert.Equal(3000, report.Value("waiting"));
            Assert.True(report.Value("calls") >= 2, report.Output);
            Assert.Equal(3000, report.Value("cycle_freed"));
            Assert.Equal(0, report.Leaked);
        }
    }

    [Theory]
    [InlineData(Allocator.SystemWithSanitizers)]
    [InlineData(Allocator.Mimalloc)]
    public void AfterASpikeTheCollectorGivesItsListsBack(Allocator allocator)
    {
        // One hub held by 20 000 children, each a candidate: the buffer, the marking stack (the hub's list pushes
        // every child), the garbage list and the dying queue (the hub's 20 000 leaves, released once it is freed)
        // all grow far past their reserve. Once the collection is over each goes back to its reserve, so the
        // collector holds what it held before the spike.
        const string source = """
            class Leaf { var value: Int = 0; }
            class Hub { var children: List<Child> = []; var leaves: List<Leaf> = []; }
            class Child { var hub: Hub? = null; }
            fun kernel(count: Int): Int {
                Hub hub = Hub();
                Int index = 0;
                while (index < count) {
                    Child child = Child();
                    child.hub = hub;
                    hub.children.add(child);
                    Leaf leaf = Leaf();
                    leaf.value = index;
                    hub.leaves.add(leaf);
                    index += 1;
                }
                return hub.children.length;
            }
            """;
        if (Build(source, allocator, """
                uint64_t before = stats_now().collector_bytes;
                int64_t answer = kernel(n, &status);
                printf("ok %lld\n", (long long)answer);
                uint64_t freed = froglet_gc_collect();
                uint64_t after = stats_now().collector_bytes;
                printf("freed_all=%d extra_kib=%lld\n", freed >= (uint64_t)n,
                    ((long long)after - (long long)before) / 1024);
                """, config: IdleCollector, prologue: StatsNow) is not { } program)
            return;
        using (program)
        {
            Report report = program.Run(20000);
            Assert.Equal("ok 20000", report.Answer);
            Assert.Equal(1, report.Value("freed_all"));
            Assert.InRange(report.Value("extra_kib"), -1, 64);
        }
    }

    [Theory]
    [InlineData(Allocator.SystemWithSanitizers)]
    [InlineData(Allocator.Mimalloc)]
    public void CollectingForATimeCollectsAndAnEmptyBufferReturnsAtOnce(Allocator allocator)
    {
        // froglet_memory_collect_for (std.memory's collectFor): two seconds are plenty to collect every ring, and
        // the call says none is left; a second of budget on an empty buffer is not spent waiting.
        if (Build(Rings, allocator, """
                int64_t answer = kernel(n, &status);
                printf("ok %lld\n", (long long)answer);
                int64_t left = froglet_memory_collect_for(2000000);
                uint64_t freed = stats_now().cycle_cells_freed;
                long long started = now_ms();
                int64_t empty = froglet_memory_collect_for(1000000);
                long long spent = now_ms() - started;
                printf("left=%lld cycle_freed=%llu empty_left=%lld empty_quick=%d\n", (long long)left,
                    (unsigned long long)freed, (long long)empty, spent < 500);
                """, config: IdleCollector, prologue: StatsNow + "\n" + Clock) is not { } program)
            return;
        using (program)
        {
            Report report = program.Run(1000);
            Assert.Equal("ok 1000", report.Answer);
            Assert.Equal(0, report.Value("left"));
            Assert.Equal(2000, report.Value("cycle_freed"));
            Assert.Equal(0, report.Value("empty_left"));
            Assert.Equal(1, report.Value("empty_quick"));
        }
    }

    [Theory]
    [InlineData(Allocator.SystemWithSanitizers)]
    [InlineData(Allocator.Mimalloc)]
    public void ABudgetAtReturnCollectsInSlicesBeforeTheCallReturns(Allocator allocator)
    {
        // A world with a time budget per return (gc_budget_ns) and a threshold out of reach: the entry point's
        // return collects in slices within the budget, here enough for every ring, so nothing waits after it.
        if (Build(Rings, allocator, """
                int64_t answer = kernel(n, &status);
                printf("ok %lld\n", (long long)answer);
                printf("waiting=%llu cycle_freed=%llu\n", (unsigned long long)froglet_cycle_root_count,
                    (unsigned long long)stats_now().cycle_cells_freed);
                """, config: "config.gc_threshold = 1000000u; config.gc_budget_ns = 500000000u;", prologue: StatsNow)
            is not { } program)
            return;
        using (program)
        {
            Report report = program.Run(500);
            Assert.Equal("ok 500", report.Answer);
            Assert.Equal(0, report.Value("waiting"));
            Assert.Equal(1000, report.Value("cycle_freed"));
        }
    }

    [Theory]
    [InlineData(Allocator.SystemWithSanitizers)]
    [InlineData(Allocator.Mimalloc)]
    public void ATrimForAFewBytesStopsAtThePoolAndEveryTrimIsCounted(Allocator allocator)
    {
        // froglet_world_trim with a target: the pool alone gives more than one byte, so the cycles stay for a later
        // call; with no target, they are collected too. Each trim gives pages back to the system and counts.
        const string source = """
            class Node { var value: Int = 0; var next: Node? = null; }
            class Leaf { var value: Int = 0; }
            var last: Leaf? = null;
            fun kernel(iterations: Int): Int {
                Int index = 0;
                while (index < iterations) {
                    Node a = Node();
                    Node b = Node();
                    a.next = b;
                    b.next = a;
                    Leaf leaf = Leaf();
                    leaf.value = index;
                    last = leaf;
                    index += 1;
                }
                return iterations;
            }
            """;
        if (BuildProgram(source, allocator, """
                kernel_entry(&status);
                int64_t answer = froglet_as_i64(flet_program_global(GLOBAL_RESULT));
                printf("ok %lld\n", (long long)answer);
                FrogletMemoryStats start = stats_now();
                uint64_t given = froglet_world_trim(froglet_world_current(), 1);
                FrogletMemoryStats partial = stats_now();
                uint64_t rest = froglet_world_trim(froglet_world_current(), 0);
                FrogletMemoryStats full = stats_now();
                printf("pooled=%d partial_given=%d partial_collections=%llu partial_trims=%llu pooled_after=%llu\n",
                    start.pooled_cells > 0, given > 0, (unsigned long long)(partial.collections - start.collections),
                    (unsigned long long)(partial.trims - start.trims), (unsigned long long)partial.pooled_cells);
                printf("full_given=%d full_collections=%llu full_trims=%llu\n", rest > 0,
                    (unsigned long long)(full.collections - partial.collections),
                    (unsigned long long)(full.trims - partial.trims));
                """, "Int result = kernel(1000);", config: IdleCollector, prologue: StatsNow) is not { } program)
            return;
        using (program)
        {
            Report report = program.Run(0);
            Assert.Equal("ok 1000", report.Answer);
            Assert.Contains("pooled=1 partial_given=1 partial_collections=0 partial_trims=1 pooled_after=0", report.Output);
            Assert.Contains("full_given=1 full_collections=1 full_trims=1", report.Output);
        }
    }

    [Fact]
    public void ATrimGivesTheFreeSmallBlocksBackToTheSystem()
    {
        // glibc keeps small freed blocks in its bins, unconsolidated, so a world that built and dropped 200 000
        // Strings still holds megabytes once its pool is drained; malloc_trim, which a trim calls, gives them
        // back. Only a build without sanitizers calls it (theirs is their own allocator), and only Linux says how
        // much is resident this simply; the automatic trim at return is off, so the trim here is the only one.
        const string source = """
            fun kernel(iterations: Int): Int {
                List<String> words = [];
                Int index = 0;
                while (index < iterations) {
                    words.add("word " + str(index));
                    index += 1;
                }
                return words.length;
            }
            """;
        const string prologue = """
            #include <string.h>
            static long resident_kib(void) {
                FILE *file = fopen("/proc/self/status", "r");
                if (file == NULL)
                    return -1;
                char text[256];
                long kib = -1;
                while (fgets(text, sizeof text, file) != NULL)
                    if (strncmp(text, "VmRSS:", 6) == 0 && sscanf(text + 6, "%ld", &kib) != 1)
                        kib = -1;
                fclose(file);
                return kib;
            }
            """;
        if (!OperatingSystem.IsLinux())
            return;
        if (Build(source, Allocator.System, """
                int64_t answer = kernel(n, &status);
                printf("ok %lld\n", (long long)answer);
                froglet_pool_drain();
                long held = resident_kib();
                froglet_world_trim(froglet_world_current(), 0);
                long trimmed = resident_kib();
                printf("gave_back=%d\n", held < 0 || trimmed < 0 ? -1 : held - trimmed > 4096);
                """, prologue: prologue) is not { } program)
            return;
        using (program)
        {
            Report report = program.Run(200000, new() { ["FROGLET_TRIM_THRESHOLD"] = "0" });
            Assert.Equal("ok 200000", report.Answer);
            if (report.Value("gave_back") == -1)
                return; // glibc is not the C library here, or /proc is not mounted
            Assert.Equal(1, report.Value("gave_back"));
        }
    }

    [Theory]
    [InlineData(Allocator.SystemWithSanitizers)]
    [InlineData(Allocator.Mimalloc)]
    public void WhenItsGarbageListCannotGrowACollectionGivesUpAndDropsEveryCandidate(Allocator allocator)
    {
        // 400 rings, 800 white cells, and a garbage list held to its reserve of 256 (FROGLET_GC_NO_GROWTH): the
        // collection gives up before freeing anything and restores what it traced. Both cells of a ring are
        // candidates, but tracing from the first turns the second gray, so it leaves the buffer untraced: the
        // 400 traced roots leave it counted as dropped, every one of them.
        if (Build(Rings, allocator, """
                int64_t answer = kernel(n, &status);
                printf("ok %lld\n", (long long)answer);
                uint64_t candidates = froglet_cycle_root_count;
                uint64_t freed = froglet_gc_collect();
                uint64_t dropped = stats_now().candidates_dropped;
                printf("candidates=%llu freed=%llu dropped=%llu waiting=%llu\n", (unsigned long long)candidates,
                    (unsigned long long)freed, (unsigned long long)dropped, (unsigned long long)froglet_cycle_root_count);
                """, extraFlags: ["-DFROGLET_GC_NO_GROWTH"], config: IdleCollector, prologue: StatsNow) is not { } program)
            return;
        using (program)
        {
            Report report = program.Run(400);
            Assert.Equal("ok 400", report.Answer);
            Assert.Contains("candidates=800 freed=0 dropped=400 waiting=0", report.Output);
        }
    }

    [Theory]
    [InlineData(Allocator.SystemWithSanitizers)]
    [InlineData(Allocator.Mimalloc)]
    public void TheMemoryExampleRunsNativelyAsItsCommentsSay(Allocator allocator)
    {
        // Examples/Froglet/memory.flet built natively: collect() frees the 200 rooms of its 100 cycles (on the
        // virtual machine it answers 0: ExampleFileTests), and nothing is left for collectFor or leaks.
        string source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Examples", "memory.flet"));
        if (BuildProgram(source, allocator, """
                uint64_t mark = froglet_leak_mark();
                kernel_entry(&status);
                if (status.code != NULL) printf("error %s %s\n", status.code, status.message);
                flet_program_release();
                printf("leaked=%llu\n", (unsigned long long)froglet_leak_check(mark, line, NULL));
                """, "") is not { } program)
            return;
        using (program)
        {
            Report report = program.Run(0);
            Assert.Equal("rooms built 200\ncollected now 200\nwaiting for the next frame 0\nno pressure\nholds memory true\n" +
                "leaked=0\n", report.Output.ReplaceLineEndings("\n"));
        }
    }

    // C11's timespec_get, except on a MinGW whose C library predates it (CLion's gcc on Windows has no
    // TIME_UTC): there, the system's millisecond tick count, which is what the tests need from a clock.
    private const string Clock = """
        #include <time.h>
        #if defined(_WIN32) && !defined(TIME_UTC)
        __declspec(dllimport) unsigned long long __stdcall GetTickCount64(void);
        static long long now_ms(void) {
            return (long long)GetTickCount64();
        }
        #else
        static long long now_ms(void) {
            struct timespec now;
            timespec_get(&now, TIME_UTC);
            return (long long)now.tv_sec * 1000 + now.tv_nsec / 1000000;
        }
        #endif
        """;

    // ---- the collector's reserve: no room, and still no stop ---------------------------------------------------

    [Fact]
    public void TheCollectorFinishesByRecursionWhenItsStackCannotGrow()
    {
        // A ring of thousands of objects, collected with a marking stack of four entries that may never grow
        // (FROGLET_GC_NO_GROWTH): every cell past the fourth is marked by recursion instead. With room for only one
        // garbage cell, the first collections are given up cleanly — counts restored, nothing freed, the roots
        // dropped — and the data a program still holds stays intact; AddressSanitizer checks that nothing is read
        // after it was freed.
        const string source = """
            class Node { var value: Int = 0; var next: Node? = null; }
            fun ring(size: Int): Node {
                Node first = Node();
                Node last = first;
                Int index = 1;
                while (index < size) {
                    Node node = Node();
                    node.value = index;
                    last.next = node;
                    last = node;
                    index += 1;
                }
                last.next = first;
                return first;
            }
            fun kernel(iterations: Int): Int {
                Node kept = ring(iterations);
                Int round = 0;
                while (round < 50) {
                    Node dropped = ring(iterations);
                    round += 1;
                }
                Int total = 0;
                Node cursor = kept;
                Int index = 0;
                while (index < iterations) {
                    total += cursor.value;
                    cursor = cursor.next ?? cursor;
                    index += 1;
                }
                return total;
            }
            """;
        if (Build(source, Allocator.SystemWithSanitizers, MainReporting,
                extraFlags: ["-DFROGLET_GC_NO_GROWTH", "-DFROGLET_GC_RESERVE_ENTRIES=4"], config: "config.gc_threshold = 16u;") is not { } program)
            return;
        using (program)
        {
            Report report = program.Run(2000);
            Assert.Equal("ok 1999000", report.Answer);
            Assert.True(report.Value("collections") > 0, report.Output);
            Assert.True(report.Value("dropped") > 0, report.Output);
            Assert.Equal(0, report.Value("failed"));
        }
    }

    // ---- the harness -------------------------------------------------------------------------------------------

    /// <summary>The usual main: runs the kernel once, then the leak check, the counters, and the counters after the
    /// pool is drained.</summary>
    internal const string MainReporting = """
        uint64_t mark = froglet_leak_mark();
        int64_t answer = kernel(n, &status);
        if (status.code != NULL) printf("error %s %s\n", status.code, status.message);
        else printf("ok %lld\n", (long long)answer);
        printf("leaked=%llu\n", (unsigned long long)froglet_leak_check(mark, line, NULL));
        report_stats("");
        froglet_pool_drain();
        report_stats("drained_");
        """;

    /// <summary>What one run printed: the first line (the answer) and every <c>name=value</c> pair.</summary>
    internal sealed record Report(string Answer, string Output, IReadOnlyDictionary<string, long> Values)
    {
        public long Value(string name) => Values.TryGetValue(name, out long value) ? value
            : throw new Xunit.Sdk.XunitException($"No '{name}=' in the output:\n{Output}");

        public long Leaked => Value("leaked");
    }

    /// <summary>A native program built once and run as many times as a test needs, each time with its own
    /// environment.</summary>
    internal sealed class NativeProgram(string work, string binary, string[] compileArguments) : IDisposable
    {
        /// <summary>
        /// With FROGLET_MEMORY_TEST_KEEP=&lt;folder&gt;, each program is kept there with its compile command and every run
        /// (arguments, environment, output): the mutation runner (Tools/FrogletMutants) rebuilds them on a mutated
        /// runtime and compares.
        /// </summary>
        private static readonly string? s_keep = Environment.GetEnvironmentVariable("FROGLET_MEMORY_TEST_KEEP");

        private int _runs;

        public Report Run(long argument, Dictionary<string, string>? environment = null)
        {
            Dictionary<string, string> variables = environment ?? [];
            // ASan's own leak checker would see the blocks a test leaves on purpose; the runtime's report is the
            // one under test.
            variables.TryAdd("ASAN_OPTIONS", "detect_leaks=0");
            (int exitCode, string output, string error) = BoundedProcess.Run(binary,
                [argument.ToString(System.Globalization.CultureInfo.InvariantCulture)], work, environment: variables);
            Assert.True(exitCode == 0, $"The native program failed ({exitCode}):\n{output}\n{error}");
            Dictionary<string, long> values = new(StringComparer.Ordinal);
            foreach (string token in output.Split([' ', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries))
            {
                int equals = token.IndexOf('=', StringComparison.Ordinal);
                if (equals > 0 && long.TryParse(token[(equals + 1)..], System.Globalization.CultureInfo.InvariantCulture,
                        out long value))
                    values[token[..equals]] = value;
            }
            string answer = output.Split('\n')[0].Trim();
            if (s_keep is not null)
            {
                string run = Path.Combine(work, $"run{_runs++}");
                File.WriteAllLines(run + ".env", variables.Select(pair => pair.Key + "=" + pair.Value));
                File.WriteAllText(run + ".arg", argument.ToString(System.Globalization.CultureInfo.InvariantCulture));
                File.WriteAllText(run + ".out", output);
            }
            return new Report(answer, output + error, values);
        }

        public void Dispose()
        {
            try
            {
                if (s_keep is not null)
                {
                    // Copied, not moved: the temporary folder and the kept one are often on different file systems.
                    string kept = Path.Combine(s_keep, Path.GetFileName(work));
                    Directory.CreateDirectory(kept);
                    foreach (string file in Directory.GetFiles(work))
                        File.Copy(file, Path.Combine(kept, Path.GetFileName(file)), overwrite: true);
                    // An object built outside the program's folder (mimalloc's, once per test run, in the temporary
                    // folder) is kept beside it and named by its file name: the temporary one does not outlive a reboot.
                    List<string> arguments = [];
                    foreach (string argument in compileArguments)
                    {
                        if (argument.EndsWith(".o", StringComparison.Ordinal) && Path.IsPathRooted(argument) && File.Exists(argument))
                        {
                            File.Copy(argument, Path.Combine(kept, Path.GetFileName(argument)), overwrite: true);
                            arguments.Add(Path.GetFileName(argument));
                        }
                        else
                        {
                            arguments.Add(argument);
                        }
                    }
                    File.WriteAllLines(Path.Combine(kept, "compile.args"), arguments);
                }
                Directory.Delete(work, recursive: true);
            }
            catch (IOException)
            {
                // A leftover temporary directory is not a test failure.
            }
        }
    }

    private const string MainPrologue = """
        #include "froglet-rt.h"
        #include <stdio.h>
        #include <stdlib.h>

        FROGLET_MAYBE_UNUSED static void line(void *context, const char *text) { (void)context; printf("leak %s\n", text); }

        FROGLET_MAYBE_UNUSED static void report_stats(const char *prefix) {
            FrogletMemoryStats stats;
            stats.size = sizeof stats;
            froglet_world_stats(froglet_world_current(), &stats);
            printf("%sallocator=%u %sbytes=%llu %speak=%llu %sallocations=%llu %slive_blocks=%llu %sfailed=%llu "
                "%scollections=%llu %sfreed=%llu %sdropped=%llu %spooled=%llu %spressure=%llu %squota=%llu "
                "%sfuel_spent=%llu %sexhausted=%llu %scollector=%llu %sheap_committed=%llu %strims=%llu %sfreed_since_trim=%llu\n",
                prefix, stats.allocator, prefix, (unsigned long long)stats.bytes,
                prefix, (unsigned long long)stats.peak_bytes, prefix, (unsigned long long)stats.allocations,
                prefix, (unsigned long long)stats.live_blocks, prefix, (unsigned long long)stats.failed_allocations,
                prefix, (unsigned long long)stats.collections, prefix, (unsigned long long)stats.cycle_cells_freed,
                prefix, (unsigned long long)stats.candidates_dropped, prefix, (unsigned long long)stats.pooled_cells,
                prefix, (unsigned long long)stats.pressure_events, prefix, (unsigned long long)stats.quota_bytes,
                prefix, (unsigned long long)stats.fuel_spent, prefix, (unsigned long long)stats.fuel_exhausted,
                prefix, (unsigned long long)stats.collector_bytes, prefix, (unsigned long long)stats.heap_committed_bytes,
                prefix, (unsigned long long)stats.trims, prefix, (unsigned long long)stats.freed_since_trim);
        }
        """;

    /// <summary>
    /// Builds a module's <c>kernel(Int): Int</c> natively, with a main that reads the argument into <c>n</c>, sets up
    /// <c>status</c>, and runs <paramref name="body"/>. Null where no C compiler (or, for mimalloc, no source) is found.
    /// </summary>
    internal static NativeProgram? Build(string source, Allocator allocator, string body, string[]? extraFlags = null,
        string? config = null, string prologue = "")
    {
        BytecodeModule module = Compile(source);
        FletCCompilationResult emitted = new FletCCompiler(module, Host).CompileFunction("kernel");
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());
        string main = MainPrologue + "\n" + prologue + $$"""

            int64_t {{emitted.EntryPointName}}(int64_t, FrogletStatus *);
            #define kernel {{emitted.EntryPointName}}

            int main(int argc, char **argv) {
                long long n = argc > 1 ? atoll(argv[1]) : 0;
                (void)n;
                FrogletStatus status = FROGLET_OK;
                {{ConfigSetup(config)}}
                {{body}}
                return 0;
            }
            """;
        return BuildC(emitted.Source!, main, allocator, extraFlags ?? []);
    }

    /// <summary>
    /// Builds a whole program (its top-level code is <paramref name="topLevel"/> after <paramref name="source"/>), with
    /// <c>kernel_entry</c> running it, <c>flet_program_global</c> and <c>GLOBAL_RESULT</c>, the index of
    /// <c>result</c>.
    /// </summary>
    internal static NativeProgram? BuildProgram(string source, Allocator allocator, string body, string topLevel,
        string[]? extraFlags = null, string? config = null, string prologue = "")
    {
        BytecodeModule module = Compile(source + "\n" + topLevel);
        FletCCompilationResult emitted = new FletCCompiler(module, Host).CompileProgram();
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());
        return BuildEmitted(emitted, allocator, body, extraFlags, module.GlobalNames.ToList().IndexOf("result"), config,
            prologue);
    }

    /// <summary>A whole program already emitted, with the same main as <see cref="BuildProgram"/>.</summary>
    internal static NativeProgram? BuildEmitted(FletCCompilationResult emitted, Allocator allocator, string body,
        string[]? extraFlags = null, int global = -1, string? config = null, string prologue = "")
    {
        string main = MainPrologue + "\n" + prologue + $$"""

            void {{emitted.EntryPointName}}(FrogletStatus *);
            FrogletValue flet_program_global(int32_t);
            void flet_program_release(void);
            #define kernel_entry {{emitted.EntryPointName}}
            #define GLOBAL_RESULT {{global}}

            int main(int argc, char **argv) {
                long long n = argc > 1 ? atoll(argv[1]) : 0;
                (void)n;
                FrogletStatus status = FROGLET_OK;
                {{ConfigSetup(config)}}
                {{body}}
                return 0;
            }
            """;
        return BuildC(emitted.Source!, main, allocator, extraFlags ?? []);
    }

    /// <summary>Opens the world before anything allocates, with the fields <paramref name="config"/> sets on
    /// <c>config</c> (C statements), when there are any.</summary>
    private static string ConfigSetup(string? config) => config is null ? string.Empty : $$"""
        {
                    FrogletWorldConfig config;
                    memset(&config, 0, sizeof config);
                    config.size = sizeof config;
                    {{config}}
                    froglet_world_open(&config);
                }
        """;

    private static readonly Lazy<string?> s_mimallocObject = new(CompileMimalloc);

    private static string? CompileMimalloc()
    {
        if (CBackendTests.FindCCompiler() is not { } compiler || FletCMimalloc.SourceDirectory is not { } directory)
            return null;
        string work = Directory.CreateTempSubdirectory("froglet-test-mimalloc").FullName;
        string objectFile = Path.Combine(work, "mimalloc.o");
        (int exitCode, _, string error) = BoundedProcess.Run(compiler,
            ["-std=c11", "-O1", "-DMI_BUILD_RELEASE", "-Dmi_decl_export=", "-I", Path.Combine(directory, "include"), "-c",
                Path.Combine(directory, "src", "static.c"), "-o", objectFile], work);
        Assert.True(exitCode == 0, "mimalloc did not compile:\n" + error);
        return objectFile;
    }

    private static NativeProgram? BuildC(string unit, string main, Allocator allocator, string[] extraFlags)
    {
        if (CBackendTests.FindCCompiler() is not { } compiler)
            return null;
        List<string> allocatorArguments = [];
        if (allocator == Allocator.Mimalloc)
        {
            if (s_mimallocObject.Value is not { } mimalloc)
                return null;
            allocatorArguments.AddRange(["-DFROGLET_MIMALLOC", "-I", Path.Combine(FletCMimalloc.SourceDirectory!, "include"),
                mimalloc]);
        }
        else if (allocator == Allocator.SystemWithSanitizers)
        {
            allocatorArguments.AddRange(CSanitizers.For(compiler, CSanitizers.AddressAndUndefined));
        }
        string work = Directory.CreateTempSubdirectory("froglet-c-memory").FullName;
        File.WriteAllText(Path.Combine(work, "froglet-rt.h"), FletCCompiler.RuntimeHeaderSource);
        File.WriteAllText(Path.Combine(work, "froglet-rt.c"), FletCCompiler.RuntimeSource);
        File.WriteAllText(Path.Combine(work, "unit.c"), unit);
        File.WriteAllText(Path.Combine(work, "main.c"), main);
        string binary = Path.Combine(work, "program");
        string[] arguments = ["-std=c11", "-Wall", "-Wextra", "-Werror", "-O1", "-g", "-DFROGLET_TRACK_ALLOCATIONS",
            .. extraFlags, "-I", ".", "unit.c", "froglet-rt.c", "main.c", .. allocatorArguments, "-o", "program", "-lm"];
        (int exitCode, _, string error) = BoundedProcess.Run(compiler, arguments, work);
        Assert.True(exitCode == 0, $"The C did not compile:\n{error}");
        return new NativeProgram(work, binary, [compiler, .. arguments]);
    }

    internal static BytecodeModule Compile(string source)
    {
        FletCompilationResult compilation = FletCompilation.Create(source, "memory.flet").Compile(Host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        return compilation.Module!;
    }
}
