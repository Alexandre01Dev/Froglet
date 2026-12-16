using System.Reflection;
using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Compilation.Il;
using Froglet.Compilation.Lowering;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Regression tests for the gaps the core.ecs and native-collections work found in the native backend: each program
/// runs on the virtual machine, on typed IL and natively (ASan/UBSan, -Werror, every cell accounted for), and all
/// three must print the same lines and end the same way.
/// </summary>
public sealed partial class CBackendTests
{
    // ───────────── a discarded result, a local never read: -Werror must not reject correct Froglet ─────────────

    [Fact]
    public void ADiscardedBoolFromAMethodTableCallAndLocalsNeverReadBuildWithWerror() => AssertTiersAgree("""
        class Base {
            Int count;
            init() { this.count = 0; }
            fun grow(n: Int): Void { }
            fun attach(n: Int): Bool {
                if (n > 5) { return false; }
                this.count += n;
                this.grow(n);
                return n > 2;
            }
        }
        class Child extends Base {
            List<Int> items;
            init() { this.items = List<Int>(); }
            override fun grow(n: Int): Void { this.items.add(n); }
            // Every call below is a statement: the Bool each returns is dropped, through the method table.
            fun work(k: Int): Int {
                this.attach(3);
                this.attach(k);
                return this.count * 10 + this.items.length;
            }
        }
        fun unread(n: Int): Int {
            Int unused = n * 2;
            Int seen = 0;
            List<Int> values = [1, 2, 3];
            for (row in values) { seen += 1; }
            for (i in 0..n) { seen += 1; }
            values.removeAt(0);
            return seen;
        }
        var child = Child();
        print(child.work(4), unread(3));
        Base base = child;
        print(base.attach(1), child.count);
        """);

    // ───────────── a record holding a String: its Int, Bool and String fields keep their types ─────────────

    [Fact]
    public void FieldsOfARecordHeldUniformlyAreTypedByTheirContracts()
    {
        const string source = """
            record Road { to: String, minutes: Int, open: Bool }
            Map<String, List<Road>> roads = {
                home: [Road(to: "bakery", minutes: 4, open: true), Road(to: "park", minutes: 2, open: true)],
                park: [Road(to: "bakery", minutes: 1, open: false), Road(to: "school", minutes: 7, open: true)],
            };
            Map<String, Int> best = {home: 0};
            PriorityQueue<String> frontier = PriorityQueue<String>();
            Set<String> settled = Set<String>();
            frontier.push("home", 0);
            while (frontier.length > 0) {
                var place = frontier.pop();
                if (!settled.add(place) || !roads.containsKey(place)) { continue; }
                for (road in roads[place]) {
                    if (!road.open) { continue; }
                    var arrival = best[place] + road.minutes;
                    if (!best.containsKey(road.to) || arrival < best[road.to]) {
                        best[road.to] = arrival;
                        frontier.push(road.to, arrival);
                    }
                }
            }
            print(best);
            var slow = Road(to: "pond", minutes: 9, open: true) with { minutes: 11 };
            print(slow.minutes * 2, slow.to + "!", !slow.open);
            """;
        AssertTiersAgree(source);
        // The point of the fix: the store of an Int field read into a Map<String, Int> is emitted, not refused.
        Assert.True(new FletCCompiler(CompileProgram(source), Host).CompileProgram().IsSuccess);
    }

    // ───────────── T? ?? T is a T, on every tier ─────────────

    [Fact]
    public void ACoalescedOptionalIsItsValueTypeForTheTypeCheckerAndTheTypedTiers()
    {
        // The type checker: the result of `T? ?? T` is a T, assignable where a T is required.
        BytecodeModule module = CompileProgram("""
            fun pick(marks: SortedMap<Int, String>, at: Int): Int {
                var found = marks.floor(at) ?? -1;
                return found;
            }
            SortedMap<Int, String> marks = SortedMap<Int, String>();
            marks[10] = "ten";
            Int exact = pick(marks, 12);
            Float? ratio = null;
            Float widened = ratio ?? 2;
            String? name = null;
            String shown = name ?? "nobody";
            """);

        // The typed lowering, which IL and C share: the local holding the coalesced value is an Int, not an Int?.
        FletFunction pick = module.Functions.Single(function => function.Name == "pick");
        TypedBytecodeLowerer lowerer = new(FletLoweredModule.Create(module), Host, typedMaps: true);
        Assert.True(lowerer.TryLower(pick, out TypedFunction? typed, out FletIlFallbackReason? refused), refused?.ToString());
        IlValueType found = typed!.LocalTypes[2]!.Value;
        Assert.True(found.IsNumeric, $"`found` is {found.DisplayName}");

        // A fallback that may be null keeps the result optional, so `Int x = maybe ?? other` stays an error.
        FletCompilationResult nullable = FletCompilation.Create("""
            Int? a = null;
            Int? b = null;
            Int x = a ?? b;
            """, "program.flet").Compile(Host);
        Assert.Contains(nullable.Diagnostics, diagnostic => diagnostic.Code == "FLET1215");
    }

    /// <summary>
    /// A Float displays as its shortest decimal that reads back, on every tier: the VM and IL through .NET, the
    /// native tier through froglet_format_f64. Every power of two from the smallest subnormal to the largest
    /// normal (2^-958 and 2^-792 among them, which a formatter trusting the C library's strtod got wrong), the
    /// subnormal boundary, every power of ten and its reciprocal, integers around 2^53, and a few fractions; each
    /// value is built by exact operations, so every tier holds the same double.
    /// </summary>
    [Fact]
    public void FloatsDisplayTheirShortestRoundTripDecimalOnEveryTier() => AssertTiersAgree("""
        fun show(value: Float) {
            print(value);
            print(-value);
        }
        Float smallest = 1.0;
        Float minNormal = 1.0;
        for (i in 0..1074) {
            smallest = smallest / 2.0;
            if (i == 1021) {
                minNormal = smallest;
            }
            show(smallest);
        }
        Float power = 1.0;
        for (i in 0..1023) {
            power = power * 2.0;
            show(power);
        }
        show(minNormal - smallest);
        show(minNormal + smallest);
        show(smallest * 3.0);
        show(power * (2.0 - 2.0 / 4503599627370496.0));
        Float ten = 1.0;
        for (k in 0..308) {
            ten = ten * 10.0;
            show(ten);
            show(1.0 / ten);
        }
        show(9007199254740992.0);
        show(9007199254740992.0 - 1.0);
        show(9007199254740992.0 + 2.0);
        show(123456789.0);
        show(100000000000000000000.0);
        show(0.1 + 0.2);
        show(1.0 / 3.0);
        show(2.0 / 3.0);
        show(0.0);
        """, requireIl: true);

    /// <summary>
    /// toFixed writes as JavaScript's toFixed on every tier (froglet_text_to_fixed natively), and a dynamic number
    /// compares with an Int or a Float by its own kind: an Any holding 2.5 is greater than 2, never unboxed as an Int.
    /// </summary>
    [Fact]
    public void ToFixedAndDynamicNumberComparisonsGiveTheSameValuesOnEveryTier() => AssertTiersAgree("""
        Float a = 2.345;
        Float tiny = -0.001;
        Int seven = 7;
        Any any = 2.5;
        var big = 1.0;
        for (k in 0..25) { big = big * 10.0; }
        print(a.toFixed(2), tiny.toFixed(2), (1234.5678).toFixed(0), (0.5).toFixed(0), (1.005).toFixed(2));
        print(seven.toFixed(3), (-0.0).toFixed(1), big.toFixed(2), (0.1 + 0.2).toFixed(20));
        print(any > 2, 2 < any, any == 2, any >= 2.5, any < 3.0, any + 1 > 3);
        """);

    /// <summary>
    /// toFixed is a String on every tier: what it gives, and a concatenation with it, goes where only a String
    /// goes (a Map&lt;String, String&gt;, a List&lt;String&gt;, a typed local, a String parameter, a String method)
    /// natively too, where it was an Any the C backend refused to store (FLETC1512, Kassina's settings view).
    /// </summary>
    [Fact]
    public void ToFixedIsAStringInTypedPlacesOnEveryTier() => AssertTiersAgree("""
        fun width(f: Float): Float { return f * 2.0; }
        fun count(): Int { return 7; }
        fun px(text: String): String { return text + "px"; }
        Map<String, String> out = {};
        out.set("left", width(1.25).toFixed(4) + "px");
        out["top"] = count().toFixed(1);
        out.set("right", px(width(0.5).toFixed(2)));
        List<String> parts = [];
        parts.add(width(3.0).toFixed(0) + "%");
        String alone = count().toFixed(2);
        print(out["left"], out["top"], out["right"], parts[0], alone, width(1.0).toFixed(3).length);
        """);

    /// <summary>
    /// A record made only of scalars crosses a call by value natively (its fields, unpacked), and a closure that
    /// captures such a parameter reads it from a cell: the cell is filled from the struct on every tier. It was filled
    /// from the local of the same slot, which a by-value parameter never fills, and the closure failed with FLET2005
    /// "Expected record 'P'" (Kassina's Lines view, a component given a record of Floats and Bools). Closures, nested
    /// ones, a function value's own parameter, a map lambda, a captured counter, two records, and a captured
    /// parameter read directly then reassigned.
    /// </summary>
    [Fact]
    public void ACapturedScalarRecordParameterIsTheRecordOnEveryTier() => AssertTiersAgree("""
        record P { w: Float, fold: Bool }
        record Q { x: Int, y: Float, lit: Bool }
        fun mark(lit: Bool): String {
            if (lit) { return "+"; }
            return "-";
        }
        fun label(g: P): fun(): String { return fun(): String => g.w.toFixed(1) + mark(g.fold); }
        fun nested(q: Q): fun(): fun(): String {
            return fun(): fun(): String => fun(): String => str(q.x) + "/" + q.y.toFixed(2) + mark(q.lit);
        }
        fun direct(g: P): String {
            var twice = fun(): Float => g.w * 2.0;
            return twice().toFixed(1);
        }
        fun scaled(g: P, items: List<Float>): List<String> { return items.map(i -> (g.w * i).toFixed(1)).toList(); }
        fun counter(g: P): fun(): Float {
            var total = 0.0;
            return fun(): Float {
                total = total + g.w;
                return total;
            };
        }
        fun both(a: P, b: Q): String {
            var f = fun(): String => a.w.toFixed(1) + "|" + str(b.x) + mark(a.fold && b.lit);
            return f();
        }
        fun mixed(g: P): String {
            var read = fun(): Float => g.w;
            var before = g.w;
            g = P(w: g.w + 1.0, fold: !g.fold);
            return before.toFixed(1) + "/" + read().toFixed(1) + "/" + str(g.fold);
        }
        var outer = fun(g: P): fun(): String => fun(): String => g.w.toFixed(1);
        print(label(P(w: 1.0, fold: false))());
        print(nested(Q(x: 7, y: 0.5, lit: true))()());
        print(direct(P(w: 2.25, fold: true)));
        print(scaled(P(w: 1.5, fold: false), [1.0, 2.0, 3.0]));
        var c = counter(P(w: 0.5, fold: true));
        c();
        print(c().toFixed(1));
        print(both(P(w: 3.0, fold: true), Q(x: 2, y: 1.0, lit: true)));
        print(outer(P(w: 4.5, fold: false))());
        print(mixed(P(w: 1.0, fold: false)));
        """);

    [Fact]
    public void CoalescingGivesTheSameValuesOnEveryTier() => AssertTiersAgree("""
        SortedMap<Int, String> checkpoints = SortedMap<Int, String>();
        checkpoints[1200] = "bridge";
        checkpoints[0] = "start";
        var respawn = checkpoints.floor(1530) ?? 0;
        var ahead = checkpoints.ceiling(1530) ?? -1;
        print(respawn, checkpoints[respawn], ahead, respawn * 2);
        Int? maybe = null;
        Float? ratio = null;
        String? name = null;
        Any? dynamicFallback = null;
        print(maybe ?? 7, ratio ?? 3, (ratio ?? 2.5) / 2, name ?? "none");
        // A dynamic fallback may be null: the result stays optional, and null it is.
        var still = maybe ?? dynamicFallback;
        print(still == null);
        Map<Int, Int> counts = {};
        counts[checkpoints.floor(5) ?? 99] = 1;
        print(counts);
        """);

    // ───────────── compound assignment through an index: m[k] += v ─────────────

    [Fact]
    public void CompoundAssignmentIntoMapsListsAndFieldsGivesTheSameValuesOnEveryTier()
    {
        const string source = """
            Map<String, String> names = {a: "x", b: "y"};
            names["a"] += "!";
            names["b"] += names["a"];
            Map<Int, String> byId = {1: "one"};
            byId[1] += "?";
            Map gradual = {k: "v"};
            gradual["k"] += "!";
            SortedMap<Int, String> sorted = SortedMap<Int, String>();
            sorted[3] = "c";
            sorted[3] += "++";
            Map<String, Int> counts = {a: 1};
            counts["a"] += 5;
            counts["a"] *= 3;
            List<String> words = ["frog", "toad"];
            words[1] += "s";
            class Label {
                String text;
                init(text: String) { this.text = text; }
                fun shout(): Void { this.text += "!"; }
            }
            var label = Label("hi");
            label.shout();
            print(names, byId, gradual, sorted, counts, words, label.text);
            try { names["missing"] += "?"; } catch (e: Error) { print(e.code); }
            """;
        AssertTiersAgree(source);
        Assert.True(new FletCCompiler(CompileProgram(source), Host).CompileProgram().IsSuccess);
    }

    // ───────────── payloads read by a match or a `?` keep their static type ─────────────

    [Fact]
    public void MatchBindingsAndPropagatedValuesKeepTheirPayloadTypesOnEveryTier()
    {
        const string source = """
            fun parse(value: Int): Result<Int, String> {
                if (value % 10 == 0) { return Err("multiple of ten"); }
                return Ok(value * 2);
            }
            fun combine(a: Int, b: Int): Result<Int, String> {
                var left = parse(a)?;
                var right = parse(b)?;
                return Ok(left + right);
            }
            fun total(count: Int): Int {
                Int checksum = 0;
                Int index = 0;
                while (index < count) {
                    match (combine(index % 97, index % 89)) {
                        Ok(value) => { checksum += value; },
                        Err(message) => { checksum += message.length; }
                    }
                    index += 1;
                }
                return checksum;
            }
            enum Shape { Circle(Float), Label(String, Int) }
            fun describe(shape: Shape): String {
                return match (shape) {
                    Shape.Circle(radius) => "circle ${radius * 2.0}",
                    Shape.Label(text, size) => "${text} x${size + 1}"
                };
            }
            print(total(1000), describe(Shape.Circle(1.5)), describe(Shape.Label("frog", 3)));
            """;
        AssertTiersAgree(source);

        // The typed lowering, which IL and C share, holds the bindings as numbers rather than dynamic values.
        BytecodeModule module = CompileProgram(source);
        TypedBytecodeLowerer lowerer = new(FletLoweredModule.Create(module), Host, typedMaps: true);
        foreach (string name in (string[])["combine", "total"])
        {
            FletFunction function = module.Functions.Single(candidate => candidate.Name == name);
            Assert.True(lowerer.TryLower(function, out TypedFunction? typed, out FletIlFallbackReason? refused),
                refused?.ToString());
            Assert.DoesNotContain(typed!.LocalTypes, type => type is { IsDynamic: true, DynamicTypeName: "Any" });
        }
    }

    // ───────────── the standard-library globals of FROGLET_SPEC.md §13 ─────────────

    [Fact]
    public void TheStandardGlobalsGiveTheVirtualMachinesAnswersNaNSignedZerosAndOverflowIncluded() => AssertTiersAgree("""
        Float big = 100000000000000000000.0;
        Float infinity = big * big * big * big * big * big * big * big * big * big * big * big * big * big * big * big;
        Float nan = infinity - infinity;
        Float negativeZero = 0.0 * -1.0;
        Int8 small = -7;
        UInt32 word = 4000000000;
        Float32 single = 2.5;
        print(Int(2.7), Int(-2.7), Int(-0.9), Int(small), Int(word), Int(single), Int(-9223372036854775808.0));
        print(Int(9223372036854774784.0), Float(3), Float(9007199254740993), Float(single), Float(small));
        try { print(Int(nan)); } catch (e: Error) { print(e.code, e.message); }
        try { print(Int(infinity)); } catch (e: Error) { print(e.code, e.message); }
        try { print(Int(-infinity)); } catch (e: Error) { print(e.code, e.message); }
        try { print(Int(9223372036854775807.0)); } catch (e: Error) { print(e.code); }
        print(min(3, 7), max(3, 7), min(1, 2.5), max(1, 2.5), min(0.0, negativeZero), max(negativeZero, 0.0));
        print(min(nan, 1.0), max(2.0, nan), min(small, word), max(single, 1.0), min(-9223372036854775807, 5));
        print(clamp(15, 0, 10), clamp(-3, 0, 10), clamp(2.5, 0.0, 1.0), clamp(negativeZero, 0.0, 1.0), clamp(nan, 0.0, 1.0));
        try { print(clamp(1, 10, 0)); } catch (e: Error) { print(e.code); }
        try { print(clamp(1.0, nan, 2.0)); } catch (e: Error) { print(e.code); }
        List<Int> ints = [4, -2, 9];
        List<Float> floats = [1.5, negativeZero, 0.0];
        List<Int> none = [];
        print(min(ints), max(ints), min(floats), max(floats));
        try { print(min(none)); } catch (e: Error) { print(e.code, e.message); }
        Any boxed = 7;
        Any boxedFloat = 2.5;
        Any text = "frog";
        print(Int(boxed), Int(boxedFloat), Float(boxed), min(boxed, boxedFloat), max(boxed, 3), clamp(boxed, 0, 5));
        try { print(Int(text)); } catch (e: Error) { print(e.code); }
        try { print(min(text, 1)); } catch (e: Error) { print(e.code); }
        print(len("héllo"), len(ints), len({a: 1, b: 2}), len(text), len(Set<Int>()));
        try { print(len(boxed)); } catch (e: Error) { print(e.code); }
        record Point { x: Int, y: Int }
        class Frog { init() { } }
        print(typeOf(1), typeOf(2.5), typeOf(true), typeOf("s"), typeOf(ints), typeOf(boxed), typeOf(text), typeOf(null));
        print(typeOf(small), typeOf(single), typeOf({a: 1}), typeOf(Frog()), typeOf(Deque<Int>()));
        print(range(0, 5), range(5, 0), range(0, -5, -2), range(9223372036854775806, 9223372036854775807), len(range(0, 1000, 7)));
        Int floor = -9223372036854775807 - 1;
        Int ceiling = 9223372036854775807;
        print(range(ceiling, floor, floor), range(floor, ceiling, ceiling), range(floor, ceiling, floor));
        try { print(range(floor, ceiling, 1)); } catch (e: Error) { print(e.code); }
        Int zeroStep = len(none);
        try { print(range(0, 5, zeroStep)); } catch (e: Error) { print(e.code, e.message); }
        print(String(42), String(negativeZero), String(true), String(nan), String(infinity));
        """);

    [Fact]
    public void PanicAndAssertFailWithTheProgramsOwnMessage() =>
        AssertTiersAgree(File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Tests", "Froglet.Corpus", "programs",
            "stdlib-assert-panic.flet")));

    [Fact]
    public void AHostFunctionNamedLikeAStandardGlobalIsNotTakenForIt()
    {
        // Recognised by the standard module's tag, not by its name: a host's own `clamp` is a host function the C
        // backend has no implementation of, and says so, rather than being emitted as the standard one.
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: false)
            .AddModule(new LookalikeModule(), exposeGlobally: true)
            .Build();
        FletCompilationResult compilation = FletCompilation.Create("var picked = clamp(5, 1, 3);", "program.flet")
            .Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        FletCCompilationResult emitted = new FletCCompiler(compilation.Module!, host).CompileProgram();
        Assert.False(emitted.IsSuccess);
        Assert.Equal("FLETC1502", emitted.FailureReason!.Code);
        Assert.Contains("lookalike.clamp", emitted.FailureReason.Message);
    }

    private sealed class LookalikeModule : IFletModule
    {
        public FletModuleInfo Info { get; } = new("lookalike", new Version(1, 0, 0), FletApiVersion.V1);

        public void Register(FletModuleBuilder module) =>
            module.NativeFunction("clamp", 3, 3, (ref FletCallContext _, ReadOnlySpan<FletValue> arguments) =>
                    FletCallResult.Success(arguments[0]), realTimeSafe: true, mayAllocate: false,
                functionInterface: new FletNativeFunctionInterface("Not the standard clamp.", "Int",
                    [new FletNativeParameterInfo("value", "Int", false, "A value."),
                        new FletNativeParameterInfo("low", "Int", false, "Ignored."),
                        new FletNativeParameterInfo("high", "Int", false, "Ignored.")]));
    }

    // ───────────── Float keys in sorted collections ─────────────

    [Fact]
    public void FloatKeysOrderAndRefuseNaNAsTheVirtualMachineDoes() => AssertTiersAgree("""
        SortedMap<Float, String> laps = SortedMap<Float, String>();
        SortedSet<Float> levels = SortedSet<Float>();
        Float big = 100000000000000000000.0;
        Float infinity = big * big * big * big * big * big * big * big * big * big * big * big * big * big * big * big;
        Float nan = infinity - infinity;
        laps[83.4] = "toad";
        laps[79.9] = "frog";
        laps[-0.0] = "minus zero";
        laps[0.0] = "zero replaces the value, not the key";
        laps[1] = "an Int key";
        laps[infinity] = "never";
        levels.add(3.25);
        levels.add(-1);
        levels.add(-infinity);
        try { laps[nan] = "x"; } catch (e: Error) { print(e.code, e.message); }
        try { laps.set(nan, "x"); } catch (e: Error) { print(e.code, e.message); }
        try { levels.add(nan); } catch (e: Error) { print(e.code, e.message); }
        try { print(laps.range(nan, 3.0)); } catch (e: Error) { print(e.code, e.message); }
        try { print(levels.range(0.0, nan)); } catch (e: Error) { print(e.code, e.message); }
        try { print(laps[nan]); } catch (e: Error) { print(e.code); }
        print(laps.get(nan) ?? "none", laps.containsKey(nan), laps.floor(nan) ?? 9.0, laps.ceiling(nan) ?? 9.0,
            laps.remove(nan), levels.contains(nan), levels.floor(nan) ?? 9.0, levels.ceiling(nan) ?? 9.0);
        print(laps, levels, laps.first, laps.last, levels.first, levels.last);
        print(laps.floor(80.0) ?? 0.0, laps.ceiling(0.5) ?? 0.0, laps.range(-1.0, 80.0), levels.range(-2.0, 4.0));
        Int rank = 1;
        for (time in laps) {
            // `time * 2`, not `time / 2`: the virtual machine keeps the Int key 1 an Int, where typed IL and C hold a
            // Float-typed value as a double (a known divergence of the VM's, not of this backend).
            print("#${rank}", laps[time], time, time * 2);
            rank += 1;
        }
        laps.remove(79.9);
        print(laps.get(79.9, "gone"), laps.length, levels.length);
        """);

    // ───────────── the data-structure examples, the acceptance programs ─────────────

    [Theory]
    [InlineData("01_list_undo_redo.flet")]
    [InlineData("02_deque_maze_bfs.flet")]
    [InlineData("03_map_set_words.flet")]
    [InlineData("04_priority_queue_routes.flet")]
    [InlineData("05_sorted_map_race.flet")]
    [InlineData("06_slot_map_entities.flet")]
    [InlineData("07_persistent_history.flet")]
    public void TheDataStructureExamplesRunNativelyAndMatchTheVirtualMachine(string file) =>
        AssertTiersAgree(File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Examples", "Froglet", "data_structures",
            file)));

    // ───────────── a List<T>? narrowed to List<T>: the check is only the null test ─────────────

    [Fact]
    public void ANullableListNarrowedToItsListTypeIsCheckedForNullOnly() => AssertTiersAgree("""
        record Diag { message: String, line: Int }
        record Graph { name: String, diagnostics: List<Diag>? }
        fun diagnostics(g: Graph): List<Diag> {
            const some = g.diagnostics;
            const empty: List<Diag> = [];
            if (some == null) { return empty; }
            const all: List<Diag> = some;
            return all;
        }
        fun counted(xs: List<Int>?): Int {
            if (xs == null) { return -1; }
            const all: List<Int> = xs;
            return all.length;
        }
        var g = Graph(name: "a", diagnostics: [Diag(message: "x", line: 3), Diag(message: "y", line: 5)]);
        var none = Graph(name: "b", diagnostics: null);
        print(diagnostics(g).length, diagnostics(none).length, counted([1, 2, 3]), counted(null));
        for (d in diagnostics(g)) { print(d.message, d.line); }
        """);

    // ───────────── a record field List<T>? or Map<K, V>? takes null, natively too ─────────────

    [Fact]
    public void ANullableListOrMapRecordFieldTakesNull() => AssertTiersAgree("""
        record Diag { message: String, line: Int }
        record Graph { name: String, diagnostics: List<Diag>?, counts: List<Int>?, tags: Map<String, Int>?,
            names: Map<String, Diag>? }
        fun counted(xs: List<Int>?): Int {
            if (xs == null) { return -1; }
            const all: List<Int> = xs;
            return all.length;
        }
        fun tagged(t: Map<String, Int>?): Int {
            if (t == null) { return -1; }
            const all: Map<String, Int> = t;
            return all.length;
        }
        fun named(t: Map<String, Diag>?): Int {
            if (t == null) { return -1; }
            const all: Map<String, Diag> = t;
            return all.length;
        }
        var none = Graph(name: "b", diagnostics: null, counts: null, tags: null, names: null);
        // Declared first: a map literal typed by its context only is a gradual Map natively (c-abi.md, Not yet).
        Map<String, Int> tags = {"k": 1};
        Map<String, Diag> names = {"d": Diag(message: "y", line: 4)};
        var some = Graph(name: "a", diagnostics: [Diag(message: "x", line: 3)], counts: [1, 2], tags: tags,
            names: names);
        print(none.name, none.diagnostics == null, counted(none.counts), tagged(none.tags), named(none.names));
        print(some.name, some.diagnostics == null, counted(some.counts), tagged(some.tags), named(some.names));
        """);

    // ───────────── a record field Map<String, Record>: checked by its layout, values held as dynamic values ─────────────

    [Fact]
    public void ARecordFieldMappingStringsToRecordsCompilesNatively() => AssertTiersAgree("""
        record WNode { id: String, label: String, detail: String, line: Int }
        record Side { order: List<String>, boxes: Map<String, WNode> }
        fun side(): Side {
            var order: List<String> = [];
            var boxes: Map<String, WNode> = {};
            return Side(order: order, boxes: boxes);
        }
        fun put(s: Side, b: WNode) {
            if (s.boxes.containsKey(b.id)) {
                const a = s.boxes[b.id];
                var detail = a.detail;
                if (b.detail != "" && !detail.contains(b.detail)) {
                    if (detail != "") { detail = detail + " · "; }
                    detail = detail + b.detail;
                }
                s.boxes.set(b.id, WNode(id: a.id, label: a.label, detail: detail, line: a.line));
                return;
            }
            s.order.add(b.id);
            s.boxes.set(b.id, b);
        }
        fun listOf(s: Side): List<WNode> {
            var out: List<WNode> = [];
            for (id in s.order) { out.add(s.boxes[id]); }
            return out;
        }
        var s = side();
        put(s, WNode(id: "a", label: "A", detail: "one", line: 1));
        put(s, WNode(id: "b", label: "B", detail: "", line: 2));
        put(s, WNode(id: "a", label: "C", detail: "two", line: 3));
        for (n in listOf(s)) { print(n.id, n.label, n.detail, n.line); }
        print(s.boxes.length, s.order.length);
        """);

    // ───────────── a new map stored into a typed field: built in the field's layout ─────────────

    [Fact]
    public void ANewMapStoredIntoATypedFieldIsBuiltInTheFieldsLayout() => AssertTiersAgree("""
        class Slots {
            var counts: Map<Int, Int>;
            var names: Map<String, Int>;
            var scores: Map<Int, Float>;
            init() {
                this.counts = Map<Int, Int>();
                this.names = Map<String, Int>();
                this.scores = Map<Int, Float>();
            }
            fun reset() { this.counts = Map<Int, Int>(); }
        }
        var s = Slots();
        s.counts[3] = 4;
        s.names["a"] = 1;
        s.scores[2] = 0.5;
        print(s.counts, s.names, s.scores);
        s.reset();
        s.counts[5] = 6;
        s.names = {"b": 2, "c": 3};
        print(s.counts, s.counts.length, s.names);
        """);

    [Fact]
    public void ANewMapPassedToATypedParameterIsBuiltInItsLayout() => AssertTiersAgree("""
        record Tally { counts: Map<Int, Int> }
        fun total(counts: Map<Int, Int>): Int {
            var sum = 0;
            for (key in counts) { sum = sum + key + counts[key]; }
            return sum;
        }
        fun fresh(): Map<Int, Int> { return Map<Int, Int>(); }
        fun named(): Map<String, Int> { return {"a": 1, "b": 2}; }
        var t = Tally(counts: Map<Int, Int>());
        t.counts[1] = 2;
        var f = fresh();
        f[3] = 4;
        print(total(Map<Int, Int>()), total(t.counts), total(f), total({5: 6}), named());
        """);

    // ───────────── an enum parameter a closure captures: boxed into its cell ─────────────

    [Fact]
    public void AnEnumParameterCapturedByAClosureIsBoxedIntoItsCell() => AssertTiersAgree("""
        enum Tint { s1, s2, abi }
        fun maker(tint: Tint, text: String): fun(): String {
            return fun(): String {
                if (tint == Tint.abi) { return text + "!"; }
                return text;
            };
        }
        fun applied(tint: Tint, n: Int): Int {
            var f = fun(k: Int): Int {
                if (tint == Tint.s2) { return k * 2; }
                return k;
            };
            return f(n) + f(1);
        }
        var a = maker(Tint.s1, "calls");
        var b = maker(Tint.abi, "C ABI");
        print(a(), b(), applied(Tint.s2, 5), applied(Tint.s1, 5));
        """);

    // ───────────── the harness ─────────────

    private static BytecodeModule CompileProgram(string source)
    {
        FletCompilationResult compilation = FletCompilation.Create(source, "program.flet").Compile(Host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        return compilation.Module!;
    }

    /// <summary>
    /// Runs a whole program on the virtual machine, as typed IL when the IL tier compiles it, and natively, and
    /// asserts that each printed the same lines and ended the same way. Natively the globals are then released and
    /// the collector run, and no cell may be left. Every compiler and binary run is bounded in time.
    /// </summary>
    private static void AssertTiersAgree(string source, bool requireIl = false)
    {
        string expected = RunWholeProgramOnVm(source, out BytecodeModule module);

        StringWriter ilOutput = new();
        FletHost ilHost = new FletHostBuilder().AddModule(new StandardFletModule(ilOutput), exposeGlobally: true).Build();
        BytecodeModule ilModule = FletCompilation.Create(source, "program.flet").Compile(ilHost).Module!;
        FletIlModuleCompilationResult il = new FletIlCompiler(ilModule, ilHost).CompileModule();
        Assert.True(il.IsSuccess || !requireIl, $"The IL tier refused the program: {il.FailureReason}");
        if (il.IsSuccess)
        {
            string ending = "status ok";
            try
            {
                using FletIlCompiledModule compiled = il.Module!;
                compiled.Initialize();
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                while (exception is TargetInvocationException { InnerException: { } inner })
                    exception = inner;
                ending = $"status {IlDynamicOperations.GetExceptionValue(exception).AsError().Code}";
            }
            Assert.Equal(expected, ilOutput.ToString().ReplaceLineEndings("\n") + ending);
        }

        FletCCompilationResult emitted = new FletCCompiler(module, Host).CompileProgram();
        Assert.True(emitted.IsSuccess, $"{emitted.FailureReason} at {emitted.FailureReason?.Where}");
        if (FindCCompiler() is not { } compiler)
            return;
        Assert.Equal(expected, BuildAndRunWholeProgram(compiler, emitted));
    }

    private static string RunWholeProgramOnVm(string source, out BytecodeModule module, bool fastPath = true)
    {
        StringWriter output = new();
        FletHost host = new FletHostBuilder().AddModule(new StandardFletModule(output), exposeGlobally: true).Build();
        FletCompilationResult compilation = FletCompilation.Create(source, "program.flet").Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        module = compilation.Module!;
        FletVirtualMachine machine = new(module, host) { IsFastPathEnabled = fastPath };
        FletExecutionResult execution = machine.Execute(new FletExecutionOptions { InstructionBudget = 100_000_000 });
        return output.ToString().ReplaceLineEndings("\n") +
            (execution.IsSuccess ? "status ok" : $"status {execution.Error?.Code}");
    }

    private static string BuildAndRunWholeProgram(string compiler, FletCCompilationResult emitted)
    {
        string work = Directory.CreateTempSubdirectory("froglet-c-gaps").FullName;
        try
        {
            File.WriteAllText(Path.Combine(work, "froglet-rt.h"), FletCCompiler.RuntimeHeaderSource);
            File.WriteAllText(Path.Combine(work, "froglet-rt.c"), FletCCompiler.RuntimeSource);
            File.WriteAllText(Path.Combine(work, "program.c"), emitted.Source!);
            File.WriteAllText(Path.Combine(work, "main.c"), $$"""
                #include "froglet-rt.h"
                #include <stdio.h>
                void {{emitted.EntryPointName}}(FrogletStatus *);
                void flet_program_release(void);
                int main(void) {
                    FrogletStatus status = FROGLET_OK;
                    {{emitted.EntryPointName}}(&status);
                    fflush(stdout);
                    flet_program_release();
                    froglet_collect_cycles();
                    if (status.code != NULL)
                        printf("status %s", status.code);
                    else
                        printf("status ok");
                    if (froglet_live_cells != 0)
                        printf(" leaked %llu", (unsigned long long)froglet_live_cells);
                    froglet_pool_drain();
                    return 0;
                }
                """);
            string binary = Path.Combine(work, "program");
            (int exitCode, string _, string error) build = BoundedProcess.Run(compiler,
                ["-std=c11", "-Wall", "-Wextra", "-Werror", "-O1", "-g", .. CSanitizers.For(compiler, "-fsanitize=address,undefined",
                    "-fno-sanitize-recover=undefined"), "-DFROGLET_TRACK_ALLOCATIONS", "-I", work,
                    Path.Combine(work, "program.c"), Path.Combine(work, "froglet-rt.c"), Path.Combine(work, "main.c"),
                    "-o", binary, "-lm"], work);
            Assert.True(build.exitCode == 0, $"The emitted C did not compile:{Environment.NewLine}{build.error}");
            (int exitCode, string output, string error) run = BoundedProcess.Run(binary, [], work,
                TimeSpan.FromSeconds(60));
            Assert.True(run.exitCode == 0 && run.error.Length == 0,
                $"The native binary failed:{Environment.NewLine}{run.error}");
            return run.output.ReplaceLineEndings("\n");
        }
        finally
        {
            try { Directory.Delete(work, recursive: true); }
            catch (IOException) { }
        }
    }
}
