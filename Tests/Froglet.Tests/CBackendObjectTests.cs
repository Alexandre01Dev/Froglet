using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The native backend's classes, structs, closures and refs, and the cycle collector behind them, tested as the
/// rest of the backend is: the emitted C is built with ASan and UBSan, run, and its answer compared with the
/// virtual machine's, failures included. A cell still alive when the entry point returns fails the test.
/// </summary>
public sealed class CBackendObjectTests
{
    private static readonly FletHost Host = new FletHostBuilder()
        .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
        .Build();

    [Theory]
    [InlineData("closures", 400)]
    [InlineData("refs", 400)]
    [InlineData("methods", 4000)]
    [InlineData("objects", 400)]
    [InlineData("dispatch", 640)]
    [InlineData("structs", 400)]
    public void EverySuiteKernelOfThisPartCompilesNativelyAndAgrees(string kernel, long argument)
    {
        string source = File.ReadAllText(Path.Combine(RepositoryRoot(), "Tools", "FrogletBenchmarks", "Suite",
            "Kernels", kernel + ".flet"));
        // The suite drives the kernel from a global; the harness calls it directly.
        source = source.Replace("Int checksum = kernel(iterationCount);", string.Empty, StringComparison.Ordinal);
        AssertAgrees(source, argument);
    }

    [Theory]
    // Virtual dispatch through an overridden method, called from the base class's own method.
    [InlineData("""
        class Base {
            var a: Int = 1;
            fun get(): Int { return this.a; }
            fun twice(): Int { return this.get() * 2; }
        }
        class Derived extends Base {
            var b: Int = 2;
            override fun get(): Int { return this.a + this.b; }
        }
        fun kernel(iterations: Int): Int {
            Base x = Derived();
            Base y = Base();
            x.a = iterations;
            return x.twice() * 1000 + y.twice();
        }
        """, 7)]
    // A struct copied on assignment, mutated through a method, passed and returned by value.
    [InlineData("""
        struct P {
            Int x = 0;
            fun bump(by: Int): Void { this.x += by; }
        }
        fun twiceBumped(p: P): P { p.bump(2); p.bump(3); return p; }
        fun kernel(iterations: Int): Int {
            P a = P();
            P b = a;
            b.bump(iterations);
            P c = twiceBumped(b);
            a.x = 100;
            return a.x * 1000000 + b.x * 1000 + c.x;
        }
        """, 9)]
    // A ref to a local, to an object's field and to a struct's field.
    [InlineData("""
        class Box { var value: Int = 0; }
        struct Pair { Int left = 0; Int right = 0; }
        fun add(ref target: Int, amount: Int): Void { target += amount; }
        fun kernel(iterations: Int): Int {
            Int local = 1;
            Box box = Box();
            Pair pair = Pair();
            add(ref local, iterations);
            add(ref box.value, iterations * 2);
            add(ref pair.right, iterations * 3);
            return local * 1000000 + box.value * 1000 + pair.right;
        }
        """, 11)]
    // Each iteration's closure keeps its own variable; a closure writes a variable its maker reads.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            List<fun(): Int> makers = [];
            Int counter = 0;
            var tick = fun(): Int { counter += 1; return counter; };
            Int index = 0;
            while (index < iterations) {
                Int captured = index * 10;
                makers.add(fun(): Int => captured + tick());
                index += 1;
            }
            Int total = 0;
            for (maker in makers) { total += maker(); }
            return total * 100 + counter;
        }
        """, 6)]
    // A recursive local function declared in a loop body: a fresh cell per iteration, holding its closure.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Int total = 0;
            Int index = 0;
            while (index < iterations) {
                fun countdown(n: Int): Int {
                    if (n <= 0) { return 0; }
                    return 1 + countdown(n - 1);
                }
                total += countdown(index % 5);
                index += 1;
            }
            return total;
        }
        """, 300)]
    // A function value the wrong way round: FLET2005 on the contract, as on entering the frame.
    [InlineData("""
        fun apply(f: fun(Int): Int, value: Int): Int { return f(value); }
        fun kernel(iterations: Int): Int {
            Any wrong = fun(x: Float): Int => 1;
            return apply(wrong, iterations);
        }
        """, 3)]
    // Calling something that is not a function, and calling with the wrong number of arguments.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Any f = fun(a: Int, b: Int): Int => a + b;
            if (iterations > 5) { f = 3; }
            var call = f;
            return call(iterations);
        }
        """, 2)]
    // A field contract: an Any value of the wrong type stored into an Int field is FLET2403.
    [InlineData("""
        class Holder { var count: Int = 0; }
        fun kernel(iterations: Int): Int {
            Holder holder = Holder();
            Any value = 1.5;
            if (iterations > 100) { value = 2; }
            holder.count = value;
            return holder.count;
        }
        """, 4)]
    // Interface dispatch over a list of objects of two classes, and an object stored in another's field.
    [InlineData("""
        interface Named { fun code(): Int }
        class A : Named { var n: Int = 1; fun code(): Int { return this.n; } }
        class B : Named { var other: A? = null; fun code(): Int { return 100; } }
        fun kernel(iterations: Int): Int {
            List<Named> all = [];
            Int index = 0;
            B last = B();
            while (index < iterations) {
                A a = A();
                a.n = index;
                B b = B();
                b.other = a;
                all.add(a);
                all.add(b);
                last = b;
                index += 1;
            }
            Int total = 0;
            for (item in all) { total += item.code(); }
            return total;
        }
        """, 12)]
    // The `equals` hook (§16): two instances of one class compare through the left one's hook, also when
    // they sit in records; without a hook, an instance equals only itself.
    [InlineData("""
        class Key {
            var value: Int = 0;
            init(value: Int) { this.value = value; }
            fun equals(other: Key): Bool { return this.value % 10 == other.value % 10; }
            fun hashCode(): Int { return this.value % 10; }
        }
        class Plain { var value: Int = 0; }
        record Holder { key: Any, tag: Int }
        fun kernel(iterations: Int): Int {
            Int matches = 0;
            Int index = 0;
            while (index < iterations) {
                Key a = Key(index);
                Key b = Key(index + 10);
                Key c = Key(index + 1);
                if (a == b) { matches += 1; }
                if (a != c) { matches += 10; }
                if (Holder(key: a, tag: 1) == Holder(key: b, tag: 1)) { matches += 100; }
                if (Plain() == Plain()) { matches += 1000; }
                index += 1;
            }
            return matches;
        }
        """, 7)]
    // A struct's hook, and a hook comparing its own receiver again: FLET2601.
    [InlineData("""
        struct Money {
            Int cents = 0;
            fun equals(other: Money): Bool { return this.cents / 100 == other.cents / 100; }
            fun hashCode(): Int { return this.cents / 100; }
        }
        class Loop {
            var value: Int = 0;
            fun equals(other: Loop): Bool { return this == other; }
            fun hashCode(): Int { return 0; }
        }
        fun kernel(iterations: Int): Int {
            Money a = Money();
            Money b = Money();
            a.cents = 120;
            b.cents = 180;
            Int result = 0;
            if (a == b) { result += 1; }
            if (iterations > 3) {
                Loop x = Loop();
                Loop y = Loop();
                if (x == y) { result += 10; }
            }
            return result;
        }
        """, 5)]
    // Events: `emit` calls every handler in declaration order, and a handler sees the object it is given.
    [InlineData("""
        class Tally { var count: Int = 0; var weighted: Int = 0; }
        event scored(target: Tally, points: Int);
        on scored(target, points) { target.count += 1; }
        on scored(target, points) { target.weighted += points * target.count; }
        fun kernel(iterations: Int): Int {
            Tally tally = Tally();
            Int index = 0;
            while (index < iterations) {
                emit scored(tally, index);
                index += 1;
            }
            return tally.count * 100000 + tally.weighted;
        }
        """, 25)]
    // A method name two unrelated classes declare with different arities (block_storage's `read(name, offset,
    // count)` and append_log's `read(position)`): each call dispatches among the classes of its own arity.
    [InlineData("""
        interface Source { fun read(at: Int, count: Int): Int }
        class Disk : Source {
            var base: Int = 3;
            fun read(at: Int, count: Int): Int { return this.base + at * count; }
        }
        class Memory : Source {
            var scale: Int = 2;
            fun read(at: Int, count: Int): Int { return at * this.scale - count; }
        }
        class Log {
            var last: Int = 0;
            fun read(position: Int): Int { this.last = position; return position + 1; }
        }
        fun total(source: Source, rounds: Int): Int {
            Int sum = 0;
            Int index = 0;
            while (index < rounds) { sum += source.read(index, 2); index += 1; }
            return sum;
        }
        fun kernel(iterations: Int): Int {
            Log log = Log();
            return total(Disk(), iterations) * 10000 + total(Memory(), iterations) * 100 + log.read(iterations);
        }
        """, 6)]
    public void ObjectSemanticsAgreeWithTheVirtualMachine(string source, long argument) =>
        AssertAgrees(source, argument);

    [Fact]
    public void AnEventHandlerIsCompiledByItsFunctionId()
    {
        // Every handler of one event has the same name, so a handler is named by id; by name it is ambiguous.
        BytecodeModule module = Compile("""
            class Tally { var count: Int = 0; }
            fun tally(amount: Int): Int { Tally t = Tally(); t.count += amount; return t.count; }
            event bumped(amount: Int);
            on bumped(amount) { tally(amount); }
            on bumped(amount) { tally(amount * 10); }
            fun kernel(iterations: Int): Int { return iterations; }
            """);
        FletCompilerAssert.Ambiguous(new FletCCompiler(module, Host).CompileFunction("<event bumped>"));
        foreach (FletEventHandler handler in module.EventHandlers)
        {
            FletCCompilationResult emitted = new FletCCompiler(module, Host).CompileFunction(handler.FunctionId);
            Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());
            Assert.Contains($"_{handler.FunctionId}(", emitted.Source);
        }
    }

    private static class FletCompilerAssert
    {
        internal static void Ambiguous(FletCCompilationResult result)
        {
            Assert.False(result.IsSuccess);
            Assert.Equal("FLETC1506", result.FailureReason!.Code);
        }
    }

    [Theory]
    // A static field: a global the class names, read and written through a ref by `+=`.
    [InlineData("""
        class Sequence {
            private static Int value = 0;
            static fun next(): Int {
                Sequence.value += 1;
                return Sequence.value;
            }
        }
        Int total = 0;
        Int index = 0;
        while (index < 5) {
            total += Sequence.next() * 10;
            index += 1;
        }
        Int result = total;
        """)]
    // Objects and a closure at the top level of a whole program.
    [InlineData("""
        class Box { var value: Int = 0; fun add(by: Int): Int { this.value += by; return this.value; } }
        Box box = Box();
        var double = fun(x: Int): Int => x * 2;
        Int index = 0;
        while (index < 4) { box.add(double(index)); index += 1; }
        Int result = box.value;
        """)]
    public void AProgramWithObjectsAgreesWithTheVirtualMachine(string source)
    {
        FletCompilationResult compilation = FletCompilation.Create(source, "program.flet").Compile(Host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        BytecodeModule module = compilation.Module!;
        FletVirtualMachine machine = new(module, Host);
        FletExecutionResult execution = machine.Execute();
        string expected = !execution.IsSuccess
            ? $"error {execution.Error?.Code}"
            : machine.TryGetGlobal("result", out FletValue value) ? $"ok {value.AsInteger()}" : "missing";
        FletCCompilationResult emitted = new FletCCompiler(module, Host).CompileProgram();
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());
        if (FindCCompiler() is not { } compiler)
            return;
        int global = module.GlobalNames.ToList().IndexOf("result");
        string work = Directory.CreateTempSubdirectory("froglet-c-objects-program").FullName;
        try
        {
            File.WriteAllText(Path.Combine(work, "froglet-rt.h"), FletCCompiler.RuntimeHeaderSource);
            File.WriteAllText(Path.Combine(work, "froglet-rt.c"), FletCCompiler.RuntimeSource);
            File.WriteAllText(Path.Combine(work, "program.c"), emitted.Source!);
            File.WriteAllText(Path.Combine(work, "main.c"), $$"""
                #include "froglet-rt.h"
                #include <stdio.h>
                void {{emitted.EntryPointName}}(FrogletStatus *);
                FrogletValue flet_program_global(int32_t);
                void flet_program_release(void);
                int main(void) {
                    FrogletStatus status = FROGLET_OK;
                    {{emitted.EntryPointName}}(&status);
                    if (status.code != NULL) printf("error %s\n", status.code);
                    else printf("ok %lld\n", (long long)froglet_as_i64(flet_program_global({{global}})));
                    flet_program_release();
                    froglet_collect_cycles();
                    printf("live=%llu\n", (unsigned long long)froglet_live_cells);
                    froglet_pool_drain();
                    return 0;
                }
                """);
            string binary = Path.Combine(work, "program");
            (int exitCode, string output, string error) build = Execute(compiler,
                ["-std=c11", "-Wall", "-Wextra", "-Werror", "-O1", "-g", .. CSanitizers.For(compiler, CSanitizers.AddressAndUndefined),
                    "-DFROGLET_TRACK_ALLOCATIONS", "-I", work, Path.Combine(work, "program.c"),
                    Path.Combine(work, "froglet-rt.c"), Path.Combine(work, "main.c"), "-o", binary, "-lm"], work);
            Assert.True(build.exitCode == 0, $"The emitted C did not compile:{Environment.NewLine}{build.error}");
            (int exitCode, string output, string error) run = Execute(binary, [], work);
            Assert.True(run.exitCode == 0, $"The native binary failed:{Environment.NewLine}{run.error}");
            string[] lines = run.output.Trim().Split('\n');
            Assert.Equal(expected, lines[0].Trim());
            Assert.Equal("live=0", lines[1].Trim());
        }
        finally
        {
            try { Directory.Delete(work, recursive: true); }
            catch (IOException) { }
        }
    }

    [Theory]
    // A list of strings: stored, iterated, searched by content, overwritten, removed, displayed and cleared.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            if (iterations < 5) {
                return 0;
            }
            List<String> words = [];
            Int index = 0;
            while (index < iterations) {
                words.add("w" + str(index));
                index += 1;
            }
            Int total = 0;
            for (word in words) {
                total += word.length;
            }
            if (words.contains("w3")) {
                total += 1000;
            }
            if (words.contains("absent")) {
                total += 7;
            }
            words.removeAt(0);
            words[0] = "replaced";
            total += words[0].length + words.length * 10;
            total += str(words).length * 100000;
            words.clear();
            return total + words.length;
        }
        """, 12)]
    // Lists of lists: each row is a list the outer list holds a count on.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            if (iterations < 5) {
                return 0;
            }
            List<List<Int>> rows = [];
            Int index = 0;
            while (index < iterations) {
                List<Int> row = [];
                row.add(index);
                row.add(index * 2);
                rows.add(row);
                index += 1;
            }
            Int total = 0;
            for (row in rows) {
                total += row[0] + row[1];
            }
            rows[0].add(5);
            total += rows[0].length * 100;
            rows.removeAt(1);
            return total + rows.length + str(rows).length * 10000;
        }
        """, 9)]
    // A list of function values, one closure per iteration, each over its own capture.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            List<fun(Int): Int> steps = [];
            Int index = 0;
            while (index < 4) {
                Int k = index;
                steps.add(fun(x: Int): Int => x * k + 1);
                index += 1;
            }
            Int total = 0;
            for (step in steps) {
                total += step(iterations);
            }
            return total + str(steps[0]).length * 1000;
        }
        """, 21)]
    // Strings in object fields, and objects in a map and a list at once.
    [InlineData("""
        class Node {
            var name: String = "";
            var weight: Int = 0;
        }
        fun kernel(iterations: Int): Int {
            Map<String, Node> byName = Map<String, Node>();
            List<Node> nodes = [];
            Int index = 0;
            while (index < iterations) {
                Node node = Node();
                node.name = "n" + str(index % 7);
                node.weight = index;
                byName[node.name] = node;
                nodes.add(node);
                index += 1;
            }
            Int total = 0;
            for (node in nodes) {
                total += byName[node.name].weight + node.name.length;
            }
            return total + byName.length * 1000;
        }
        """, 30)]
    // removeAt, pop and last hand the element back, from a local's list and from a list inside a list; pop
    // on an empty list is FLET2507.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            if (iterations < 5) {
                return 0;
            }
            List<String> words = [];
            List<List<String>> groups = [];
            Int index = 0;
            while (index < iterations) {
                words.add("w" + str(index));
                List<String> group = [];
                group.add("g" + str(index));
                group.add("h" + str(index * 10));
                groups.add(group);
                index += 1;
            }
            String removed = words.removeAt(1);
            String popped = words.pop();
            String last = words.last;
            Int total = removed.length * 1000 + popped.length * 100 + last.length * 10 + words.length;
            String inner = groups[2].pop();
            String first = groups[3].removeAt(0);
            total += inner.length * 100000 + first.length * 1000000;
            for (group in groups) {
                total += group.length;
            }
            List<Int> numbers = [];
            numbers.add(4);
            total += numbers.pop();
            if (iterations > 100) {
                numbers.pop();
            }
            return total + groups.last.length;
        }
        """, 12)]
    [InlineData("""
        fun kernel(iterations: Int): Int {
            if (iterations < 5) {
                return 0;
            }
            List<String> words = [];
            List<List<String>> groups = [];
            Int index = 0;
            while (index < iterations) {
                words.add("w" + str(index));
                List<String> group = [];
                group.add("g" + str(index));
                group.add("h" + str(index * 10));
                groups.add(group);
                index += 1;
            }
            String removed = words.removeAt(1);
            String popped = words.pop();
            String last = words.last;
            Int total = removed.length * 1000 + popped.length * 100 + last.length * 10 + words.length;
            String inner = groups[2].pop();
            String first = groups[3].removeAt(0);
            total += inner.length * 100000 + first.length * 1000000;
            for (group in groups) {
                total += group.length;
            }
            List<Int> numbers = [];
            numbers.add(4);
            total += numbers.pop();
            if (iterations > 100) {
                numbers.pop();
            }
            return total + groups.last.length;
        }
        """, 120)]
    // Slices of lists of references: a copy kept past its source, and a view only read in a loop.
    [InlineData("""
        class Node { var weight: Int = 0; }
        fun kernel(iterations: Int): Int {
            if (iterations < 5) {
                return 0;
            }
            List<String> words = [];
            List<Node> nodes = [];
            Int index = 0;
            while (index < iterations) {
                words.add("w" + str(index));
                Node node = Node();
                node.weight = index;
                nodes.add(node);
                index += 1;
            }
            List<String> kept = words[1:4];
            List<Node> everyOther = nodes[::2];
            words.clear();
            nodes.clear();
            Int total = kept.length * 100 + kept[0].length;
            for (node in everyOther) {
                total += node.weight;
            }
            Int seen = 0;
            for (word in kept[1:]) {
                seen += word.length;
            }
            return total + seen * 1000;
        }
        """, 11)]
    // contains and indexOf run the elements' `equals` hook, each element the receiver, as FletList does.
    [InlineData("""
        class Point {
            var x: Int = 0;
            fun equals(other: Point): Bool { return this.x == other.x; }
            fun hashCode(): Int { return this.x; }
        }
        fun kernel(iterations: Int): Int {
            List<Point> points = [];
            Int index = 0;
            while (index < iterations) {
                Point p = Point();
                p.x = index * 2;
                points.add(p);
                index += 1;
            }
            Point probe = Point();
            probe.x = 6;
            Int total = points.indexOf(probe) * 10;
            probe.x = 7;
            if (points.contains(probe)) {
                total += 1000;
            }
            return total;
        }
        """, 8)]
    // A map stored in a map of dynamic values, and a map displayed while it holds itself: the cycle
    // collector frees what counts could not, and the display shows FletValueDisplayContext's markers.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Map m = { a: 1 };
            Map inner = { b: 2 };
            m["inner"] = inner;
            Map<String, Any> loop = Map<String, Any>();
            loop["self"] = loop;
            loop["n"] = iterations;
            Map<String, Any> outer = Map<String, Any>();
            outer["loop"] = loop;
            outer["again"] = loop;
            return m.length + iterations + str(loop).length * 1000 + str(outer).length * 1000000;
        }
        """, 3)]
    public void ListsOfReferencesAgreeWithTheVirtualMachine(string source, long argument) =>
        AssertAgrees(source, argument);

    [Fact]
    public void ACycleThroughAMapIsReclaimed()
    {
        // Two objects holding each other through the maps in their fields, and a map holding itself: maps
        // are on the cyclic partition once they can hold an object or any value.
        (string answer, string? counters) = Run("""
            class Node {
                var value: Int = 0;
                var children: Map<String, Node>? = null;
            }
            fun kernel(iterations: Int): Int {
                Int total = 0;
                Int index = 0;
                while (index < iterations) {
                    Node a = Node();
                    Node b = Node();
                    Map<String, Node> fromA = Map<String, Node>();
                    Map<String, Node> fromB = Map<String, Node>();
                    fromA["b"] = b;
                    fromB["a"] = a;
                    a.children = fromA;
                    b.children = fromB;
                    a.value = index;
                    Map<String, Any> loop = Map<String, Any>();
                    loop["self"] = loop;
                    loop["value"] = index;
                    total += a.value + loop.length;
                    index += 1;
                }
                return total;
            }
            """, 6000);
        Assert.Equal("ok 18009000", answer);
        AssertCyclesReclaimed(counters);
    }

    [Theory]
    // The virtual machine displays a class instance with its identity number, which C does not keep.
    [InlineData("""
        class Box { var value: Int = 0; }
        fun kernel(iterations: Int): Int {
            Box box = Box();
            return str(box).length + iterations;
        }
        """)]
    // native-strings-maps: a map of keys of any kind under `equals` and `hashCode` hooks is now emitted and
    // runs the hooks as the virtual machine does; this case is a differential test in CBackendTests.Hooks.cs.
    public void WhatTheRuntimeCannotDoExactlyIsRefused(string source)
    {
        FletCCompilationResult emitted = new FletCCompiler(Compile(source), Host).CompileFunction("kernel");
        Assert.False(emitted.IsSuccess);
        Assert.Equal("FLETC1511", emitted.FailureReason?.Code);
    }

    [Theory]
    // Corpus programs the error classes, `Void` checks, `toString` hooks, list fields and type tests free, run
    // whole: every line they print and the way they end, with no cell left alive.
    [InlineData("compilation-l500.flet")]
    [InlineData("compilation-l631.flet")]
    [InlineData("compilation-l665.flet")]
    [InlineData("compilation-l695.flet")]
    [InlineData("compilation-l723.flet")]
    [InlineData("compilation-l759.flet")]
    [InlineData("example-error-handling.flet")]
    [InlineData("example-nullability-defaults.flet")]
    [InlineData("example-source-events.flet")]
    [InlineData("il-compilation-l265.flet")]
    [InlineData("il-compilation-l631.flet")]
    [InlineData("type-annotation-l80.flet")]
    [InlineData("value-realtime-policy-l49.flet")]
    public void ACorpusProgramOfThisPartGivesTheVirtualMachinesOutputNatively(string program)
    {
        string source = File.ReadAllText(Path.Combine(RepositoryRoot(), "Tests", "Froglet.Corpus", "programs", program));
        CBackendSumTypeTests.AssertProgramAgrees(source, program);
    }

    [Theory]
    // A `toString` hook that displays its own receiver again: the inner display shows the cycle marker.
    [InlineData("""
        class Loop {
            fun toString(): String { return "loop " + str(this); }
        }
        try {
            print(Loop());
        }
        catch (failure: Error) {
            print("caught", failure.code);
        }
        """)]
    // An instance without a hook, displayed through an Any: the virtual machine prints its identity number,
    // which the native runtime does not keep, so the program stops there with FLET9032 instead of differing.
    [InlineData("""
        class Box { var value: Int = 1; }
        Any held = Box();
        print("before");
        print(held);
        print("after");
        """)]
    // A `runtime.error` handler receives the thrown instance itself.
    [InlineData("""
        class QuotaError extends Error {
            Int limit;
        }
        on runtime.error(failure: Error) {
            print("handler", failure is QuotaError, failure.code);
        }
        print("start");
        throw QuotaError(3);
        """)]
    // An error-class instance passed where an Error is expected, rethrown, and caught by its class.
    [InlineData("""
        class SaveError extends Error {
            String savePath;
        }
        fun fail(error: Error): Void {
            throw error;
        }
        try {
            fail(SaveError("slot.json"));
        }
        catch (error: SaveError) {
            print("save", error.savePath, error.code, error.message);
        }
        try {
            try {
                throw SaveError("inner.json");
            }
            catch (error: Error) {
                print("rethrowing", error.code);
                throw;
            }
        }
        catch (error: SaveError) {
            print("outer", error.savePath);
        }
        """)]
    public void ErrorClassesAndDisplayHooksGiveTheVirtualMachinesOutput(string source) =>
        CBackendSumTypeTests.AssertProgramAgrees(source, "program.flet");

    [Fact]
    public void ATwoObjectCycleIsReclaimed()
    {
        // The cycle the collector exists for: each object is the only thing holding the other once the
        // locals let go, so reference counting alone would leave both alive for ever.
        (string answer, string? counters) = Run("""
            class Node {
                var value: Int = 0;
                var next: Node? = null;
            }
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
            """, 10000);
        Assert.Equal("ok 49995000", answer);
        AssertCyclesReclaimed(counters);
    }

    [Fact]
    public void AClosureCapturingItselfIsReclaimed()
    {
        // A recursive local function is a closure whose captured cell holds the closure: a cycle through a
        // capture cell, the third member of the cyclic partition.
        (string answer, string? counters) = Run("""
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
            """, 3000);
        Assert.Equal("ok 6000", answer);
        AssertCyclesReclaimed(counters);
    }

    [Theory]
    [InlineData("objects", 700)]
    [InlineData("methods", 700)]
    [InlineData("dispatch", 640)]
    [InlineData("closures", 700)]
    [InlineData("structs", 700)]
    public void AcyclicCodeNeverReachesTheCollector(string kernel, long argument)
    {
        // The collector's cost to code that cannot form a cycle: no cell is ever remembered as a possible root
        // and no collection runs, so the only thing it adds is the never-taken branch in the release path.
        // Without a C compiler there are no counters to read (Run's stand-in ones are for the cyclic cases).
        if (FindCCompiler() is null)
            return;
        string source = File.ReadAllText(Path.Combine(RepositoryRoot(), "Tools", "FrogletBenchmarks", "Suite",
            "Kernels", kernel + ".flet"));
        source = source.Replace("Int checksum = kernel(iterationCount);", string.Empty, StringComparison.Ordinal);
        (_, string? counters) = Run(source, argument);
        if (counters is null)
            return; // No C compiler: the kernel was emitted, the collector never ran.
        Assert.Contains("candidates=0 collections=0", counters);
        Assert.Contains("live=0", counters);
    }

    // ---------------------------------------------------------------------------------------------------

    private static void AssertAgrees(string source, long argument)
    {
        BytecodeModule module = Compile(source);
        string expected = RunOnVirtualMachine(module, argument);
        FletCCompilationResult emitted = new FletCCompiler(module, Host).CompileFunction("kernel");
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());
        if (FindCCompiler() is not { } compiler)
            return;
        (string actual, string counters) = BuildAndRun(compiler, emitted, argument);
        Assert.Equal(expected, actual);
        Assert.Contains("live=0", counters);
    }

    /// <summary>
    /// Runs <c>kernel(argument)</c> on the virtual machine and natively, and returns the answer and the native
    /// collector's counters. Without a C compiler only the virtual machine runs, the kernel is still emitted, and
    /// there are no counters (<c>null</c>): none are made up, since no single value suits both the cyclic and the
    /// acyclic tests.
    /// </summary>
    private static (string Answer, string? Counters) Run(string source, long argument)
    {
        BytecodeModule module = Compile(source);
        string expected = RunOnVirtualMachine(module, argument);
        FletCCompilationResult emitted = new FletCCompiler(module, Host).CompileFunction("kernel");
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());
        if (FindCCompiler() is not { } compiler)
            return (expected, null);
        (string actual, string counters) = BuildAndRun(compiler, emitted, argument);
        Assert.Equal(expected, actual);
        return (actual, counters);
    }

    /// <summary>Every cell was freed and the collector ran: the program's cycles were reclaimed.</summary>
    private static void AssertCyclesReclaimed(string? counters)
    {
        if (counters is null)
            return; // No C compiler: the virtual machine's answer was checked, the collector never ran.
        Assert.Contains("live=0", counters);
        Assert.DoesNotContain("collections=0", counters);
    }

    private static BytecodeModule Compile(string source)
    {
        FletCompilationResult compilation = FletCompilation
            .Create($"{source}{Environment.NewLine}var unused = kernel(1);", "objects.flet")
            .Compile(Host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        return compilation.Module!;
    }

    private static string RunOnVirtualMachine(BytecodeModule module, long argument)
    {
        FletVirtualMachine machine = new(module, Host);
        FletExecutionResult initialization = machine.Execute();
        if (!initialization.IsSuccess)
            return $"error {initialization.Error?.Code}";
        FletExecutionResult call = machine.InvokeFunction("kernel", new[] { FletValue.FromInteger(argument) });
        return call.IsSuccess ? $"ok {call.Value.AsInteger()}" : $"error {call.Error?.Code}";
    }

    private static (string Answer, string Counters) BuildAndRun(string compiler, FletCCompilationResult emitted, long argument)
    {
        string work = Directory.CreateTempSubdirectory("froglet-c-objects").FullName;
        try
        {
            File.WriteAllText(Path.Combine(work, "froglet-rt.h"), FletCCompiler.RuntimeHeaderSource);
            File.WriteAllText(Path.Combine(work, "froglet-rt.c"), FletCCompiler.RuntimeSource);
            File.WriteAllText(Path.Combine(work, "kernel.c"), emitted.Source!);
            // The answer on the first line, as the virtual machine's is rendered; the collector's counters on
            // the second, read after the entry point returned — when no cell may still be alive.
            File.WriteAllText(Path.Combine(work, "main.c"), $$"""
                #include "froglet-rt.h"
                #include <stdio.h>
                #include <stdlib.h>
                int64_t {{emitted.EntryPointName}}(int64_t, FrogletStatus *);
                int main(int argc, char **argv) {
                    (void)argc;
                    FrogletStatus status = FROGLET_OK;
                    /* The module initialiser calls kernel(1) first, as the virtual machine's does. */
                    {{emitted.EntryPointName}}(1, &status);
                    status = FROGLET_OK;
                    int64_t result = {{emitted.EntryPointName}}(atoll(argv[1]), &status);
                    unsigned long long live = (unsigned long long)froglet_live_cells;
                    froglet_pool_drain();
                    if (status.code != NULL)
                        printf("error %s\n", status.code);
                    else
                        printf("ok %lld\n", (long long)result);
                    printf("live=%llu candidates=%llu collections=%llu\n", live,
                        (unsigned long long)froglet_cycle_candidates, (unsigned long long)froglet_cycle_collections);
                    return 0;
                }
                """);
            string binary = Path.Combine(work, "kernel");
            (int exitCode, string output, string error) build = Execute(
                compiler,
                ["-std=c11", "-Wall", "-Wextra", "-Werror", "-O1", "-g",
                    .. CSanitizers.For(compiler, CSanitizers.AddressAndUndefined), "-DFROGLET_TRACK_ALLOCATIONS", "-I", work,
                    Path.Combine(work, "kernel.c"), Path.Combine(work, "froglet-rt.c"),
                    Path.Combine(work, "main.c"), "-o", binary, "-lm"],
                work);
            Assert.True(build.exitCode == 0,
                $"The emitted C did not compile:{Environment.NewLine}{build.error}{Environment.NewLine}{emitted.Source}");
            (int exitCode, string output, string error) run = Execute(binary, [argument.ToString()], work);
            Assert.True(run.exitCode == 0, $"The native binary failed:{Environment.NewLine}{run.error}");
            string[] lines = run.output.Trim().Split('\n');
            return (lines[0].Trim(), lines.Length > 1 ? lines[1].Trim() : string.Empty);
        }
        finally
        {
            try
            {
                Directory.Delete(work, recursive: true);
            }
            catch (IOException)
            {
                // A leftover temporary directory is not a test failure.
            }
        }
    }

    private static (int ExitCode, string Output, string Error) Execute(string file, string[] arguments, string directory) =>
        BoundedProcess.Run(file, arguments, directory);

    private static string? FindCCompiler()
    {
        foreach (string candidate in (string[])["clang", "gcc", "cc"])
        {
            try
            {
                if (Execute(candidate, ["--version"], Path.GetTempPath()).ExitCode == 0)
                    return candidate;
            }
            catch (Exception exception) when (
                exception is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException)
            {
                // Not installed; try the next one.
            }
        }
        return null;
    }

    private static string RepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Froglet.sln")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("The repository root was not found.");
    }
}
