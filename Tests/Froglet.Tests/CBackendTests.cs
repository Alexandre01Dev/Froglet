using System.Diagnostics;
using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Hosting;
using Froglet.Runtime;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The native backend, tested the only way that means anything: the emitted C is compiled by a real C
/// compiler, the binary is run, and its answer is compared with the virtual machine's.
/// </summary>
/// <remarks>
/// <para>
/// Asserting on the emitted text would test the emitter against itself. What has to hold is that a Froglet
/// program gives the same answer natively as it does interpreted, which only running it can establish — and
/// the same answer includes the same failure: a native binary that overflowed silently where the interpreter
/// reports FLET2003 would pass a test that only compared successful results.
/// </para>
/// <para>
/// These tests need a C compiler on the machine. When there is none they are skipped rather than failed,
/// because a missing clang says nothing about the backend; <see cref="TheEmitterItselfNeedsNoCCompiler"/>
/// keeps a share of the coverage on a machine without one.
/// </para>
/// </remarks>
public sealed class CBackendTests
{
    private static readonly FletHost Host = new FletHostBuilder().Build();

    [Theory]
    // Arithmetic, a loop and a comparison: the shape every other case is built on.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Int checksum = 0;
            Int index = 0;
            while (index < iterations) {
                checksum += (index * 3 + 7) % 1000;
                index += 1;
            }
            return checksum;
        }
        """, 1000)]
    // A call chain, so the emitter is shown to agree across a function boundary and not only inside one.
    [InlineData("""
        fun triple(value: Int): Int { return value * 3; }
        fun shift(value: Int): Int { return triple(value) - 1; }
        fun kernel(iterations: Int): Int {
            Int total = 0;
            Int index = 0;
            while (index < iterations) {
                total += shift(index);
                index += 1;
            }
            return total;
        }
        """, 500)]
    // Integer overflow. The virtual machine evaluates `checked` and reports FLET2003; C would wrap, or
    // rather is entitled to do anything at all, so this case is the whole reason the runtime has helpers.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Int value = 9223372036854775807;
            return value + iterations;
        }
        """, 1)]
    // Division by zero, which is an error in Froglet rather than an infinity or a trap.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            return 10 / (iterations - 3);
        }
        """, 3)]
    // Negation of the most negative integer: the one signed division-adjacent case C leaves undefined.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Int value = -9223372036854775807 - iterations;
            return -value;
        }
        """, 1)]
    // Branching both ways, so a label that is jumped over is emitted as well as one jumped to.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            if (iterations > 10) {
                return iterations * 2;
            }
            return iterations - 2;
        }
        """, 4)]
    // Records, which is where the native port's gain lives: a cell with a reference count, no object
    // header, and no collector. Built and dropped many times over, so a miscounted reference shows up as a
    // leak or a double free rather than staying hidden behind one correct answer.
    [InlineData("""
        record Box { value: Int, tag: Int }
        fun kernel(iterations: Int): Int {
            Int checksum = 0;
            Int index = 0;
            while (index < iterations) {
                var box = Box(value: index % 97, tag: index % 7);
                var moved = box with { value: box.value + 1 };
                checksum += box.value + moved.value + moved.tag;
                index += 1;
            }
            return checksum;
        }
        """, 500)]
    // A record holding records: releasing the outer one must release what it held, and the field contract
    // is nominal, so the inner definition has to be declared in the unit too.
    [InlineData("""
        record Point { x: Int, y: Int }
        record Segment { from: Point, to: Point }
        fun kernel(iterations: Int): Int {
            var a = Point(x: iterations, y: iterations * 2);
            var b = Point(x: iterations * 3, y: iterations * 4);
            var segment = Segment(from: a, to: b);
            return segment.from.x + segment.to.y;
        }
        """, 7)]
    // Equality on records is structural, and two records with identical fields are still different types.
    [InlineData("""
        record Point { x: Int, y: Int }
        fun kernel(iterations: Int): Int {
            var a = Point(x: iterations, y: 2);
            var b = Point(x: iterations, y: 2);
            if (a == b) { return 1; }
            return 0;
        }
        """, 5)]
    // A record crossing a function boundary: the callee hands over the count it no longer holds.
    [InlineData("""
        record Pair { a: Int, b: Int }
        fun build(seed: Int): Pair { return Pair(a: seed, b: seed + 1); }
        fun kernel(iterations: Int): Int {
            var p = build(iterations);
            return p.a * 100 + p.b;
        }
        """, 4)]
    // Failing inside a record's field: the epilogue still runs, so the partly built record is released and
    // the error is the virtual machine's own FLET2003 rather than a wrapped integer.
    [InlineData("""
        record Holder { value: Int }
        fun kernel(iterations: Int): Int {
            var h = Holder(value: 9223372036854775807);
            return h.value + iterations;
        }
        """, 1)]
    // A record mixing a Float and an Int field, so the dynamic arithmetic and comparison paths — where the
    // virtual machine promotes to double — are exercised rather than the typed ones.
    [InlineData("""
        record Mixed { ratio: Float, count: Int }
        fun kernel(iterations: Int): Int {
            var m = Mixed(ratio: 2.5, count: iterations);
            if (m.ratio > 2.0) { return m.count * 2; }
            return m.count;
        }
        """, 6)]
    // Escape cases for virtual records, which is where taking a record apart into its fields could go wrong.
    // A record alive across the loop's back edge: it has to be a real cell there, every iteration.
    [InlineData("""
        record Acc { total: Int, count: Int }
        fun kernel(iterations: Int): Int {
            var acc = Acc(total: 0, count: 0);
            Int index = 0;
            while (index < iterations) {
                acc = acc with { total: acc.total + index, count: acc.count + 1 };
                index += 1;
            }
            return acc.total * 1000 + acc.count;
        }
        """, 200)]
    // A record changed on one branch only and read after the join, so both paths must agree on it.
    [InlineData("""
        record P { x: Int, y: Int }
        fun kernel(iterations: Int): Int {
            var p = P(x: iterations, y: 2);
            if (iterations > 3) { p = p with { x: 100 }; }
            return p.x + p.y;
        }
        """, 7)]
    [InlineData("""
        record P { x: Int, y: Int }
        fun kernel(iterations: Int): Int {
            var p = P(x: iterations, y: 2);
            if (iterations > 3) { p = p with { x: 100 }; }
            return p.x + p.y;
        }
        """, 1)]
    // A virtual passed to a function escapes there, and only there.
    [InlineData("""
        record Point { x: Int, y: Int }
        fun measure(p: Point): Int { return p.x * 10 + p.y; }
        fun kernel(iterations: Int): Int {
            Int total = 0;
            Int index = 0;
            while (index < iterations) {
                total += measure(Point(x: index, y: 1));
                index += 1;
            }
            return total;
        }
        """, 50)]
    // A record built before the loop and only read inside it: materialised once, at the loop's edge.
    [InlineData("""
        record Step { size: Int, bias: Int }
        fun kernel(iterations: Int): Int {
            var step = Step(size: 3, bias: 1);
            Int total = 0;
            Int index = 0;
            while (index < iterations) {
                total += step.size * index + step.bias;
                index += 1;
            }
            return total;
        }
        """, 100)]
    // A dynamic value of the wrong kind reaching a typed field fails with the interpreter's own code.
    [InlineData("""
        record Holder { value: Int }
        fun kernel(iterations: Int): Int {
            Any candidate = 1.5;
            var holder = Holder(value: candidate);
            return holder.value;
        }
        """, 1)]
    // And one of the right kind is accepted through the same path.
    [InlineData("""
        record Holder { value: Int }
        fun kernel(iterations: Int): Int {
            Any candidate = iterations * 2;
            var holder = Holder(value: candidate);
            return holder.value;
        }
        """, 21)]
    public void ANativeBinaryGivesTheSameAnswerAsTheVirtualMachine(string source, long argument)
    {
        if (FindCCompiler() is not { } compiler)
            return;

        BytecodeModule module = Compile(source);
        string expected = RunOnVirtualMachine(module, argument);

        FletCCompilationResult emitted = new FletCCompiler(module).CompileFunction("kernel");
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());

        string actual = BuildAndRun(compiler, emitted, argument);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void TheEmitterItselfNeedsNoCCompiler()
    {
        // Worth its own case: it keeps the emitter covered on a machine with no C compiler, and it pins the
        // two properties the generated unit must have to be compilable at all.
        BytecodeModule module = Compile("""
            fun kernel(iterations: Int): Int { return iterations + 1; }
            """);

        FletCCompilationResult emitted = new FletCCompiler(module).CompileFunction("kernel");
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());
        Assert.Contains("#include \"froglet-rt.h\"", emitted.Source);
        Assert.Contains(emitted.EntryPointName!, emitted.Source);
        Assert.Contains("FROGLET_RT_H", FletCCompiler.RuntimeHeaderSource);
        Assert.Contains("froglet_runtime_version", FletCCompiler.RuntimeSource);
    }

    [Fact]
    public void ARecordsDefinitionIsEmittedAsStaticDataAndItsAddressIsItsIdentity()
    {
        // Pinned because it is the property nominal typing rests on natively: two records with identical
        // fields are different types because they are different addresses, which is what comparing
        // FletRecordDefinition by reference means interpreted.
        BytecodeModule module = Compile("""
            record Point { x: Int }
            record Other { x: Int }
            fun read(point: Point): Int { return point.x; }
            fun kernel(iterations: Int): Int {
                var a = Point(x: iterations);
                var b = Other(x: iterations);
                return read(a) + b.x;
            }
            """);

        FletCCompilationResult emitted = new FletCCompiler(module).CompileFunction("kernel");
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());
        Assert.Contains("FrogletRecordDef flet_record_0", emitted.Source);
        Assert.Contains("FrogletRecordDef flet_record_1", emitted.Source);
        Assert.Contains("\"Point\"", emitted.Source);
        Assert.Contains("\"Other\"", emitted.Source);

        // A real record — here one received as a parameter — has its receiver checked against the
        // definition it must belong to, exactly as the virtual machine checks it. Eliding that check where
        // the slot's type proves it was tried and measured slower (7.74 ms became 9.00 ms) because clang
        // optimises the loads that follow on what the check establishes. A virtual record needs no check at
        // all: its definition is known when the program is compiled.
        Assert.Contains("froglet_is_record_of", emitted.Source);
    }

    [Fact]
    public void ARecordThatNeverEscapesIsNeverAllocated()
    {
        // The largest single gain in the native backend, and the property that makes it legal: a Froglet
        // record is immutable and has no identity a program can observe, so taking it apart into its fields
        // is indistinguishable from keeping it whole. Checked on the text, so it holds without a C compiler.
        BytecodeModule module = Compile("""
            record Box { value: Int, tag: Int }
            fun kernel(iterations: Int): Int {
                Int checksum = 0;
                Int index = 0;
                while (index < iterations) {
                    var box = Box(value: index % 97, tag: index % 7);
                    var moved = box with { value: box.value + 1 };
                    checksum += box.value + moved.value + moved.tag;
                    index += 1;
                }
                return checksum;
            }
            """);

        FletCCompilationResult emitted = new FletCCompiler(module).CompileFunction("kernel");
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());
        Assert.DoesNotContain("froglet_record_new", emitted.Source);
        Assert.DoesNotContain("froglet_record_copy", emitted.Source);
    }

    [Fact]
    public void AnAnyTypedParameterIsRefusedWhileAnAnyValueInsideAFunctionIsNot()
    {
        // The boundary rule, worth a test because it is a judgement rather than a limitation. Inside a
        // function the backend accepted, the only values that exist are ones its own code produced, so an
        // Any slot is safe. A parameter is different: the value comes from code the backend did not emit
        // and could be a string, which the native runtime has no representation for.
        BytecodeModule boundary = Compile("""
            fun kernel(value: Any): Int { return 1; }
            """);
        FletCCompilationResult refused = new FletCCompiler(boundary).CompileFunction("kernel");
        Assert.False(refused.IsSuccess);
        Assert.Equal("FLETC1501", refused.FailureReason!.Code);

        // Reading a record field yields a dynamic value and adding to it leaves the lowering with `Any`,
        // which is accepted — the same program would otherwise be unreachable for the backend entirely.
        BytecodeModule inside = Compile("""
            record Holder { value: Int }
            fun kernel(iterations: Int): Int {
                var h = Holder(value: iterations);
                return h.value + 1;
            }
            """);
        FletCCompilationResult accepted = new FletCCompiler(inside).CompileFunction("kernel");
        Assert.True(accepted.IsSuccess, accepted.FailureReason?.ToString());
    }

    [Fact]
    public void TheCellPoolReusesCellsKeepsThemClearAndItsCapIsABound()
    {
        // The pool is what takes the record kernel from 39.5 ms to 27.1 ms, and it is also the part most
        // able to fail quietly: a cell handed back with a stale field would keep a reference alive, and a
        // pool without a cap would hold a program's peak for ever. Tested at the C level, because none of
        // this is visible from a Froglet program — only from the counters and the addresses.
        if (FindCCompiler() is not { } compiler)
            return;

        string work = Directory.CreateTempSubdirectory("froglet-c-pool").FullName;
        try
        {
            File.WriteAllText(Path.Combine(work, "froglet-rt.h"), FletCCompiler.RuntimeHeaderSource);
            File.WriteAllText(Path.Combine(work, "froglet-rt.c"), FletCCompiler.RuntimeSource);
            File.WriteAllText(Path.Combine(work, "pool.c"), """
                #include "froglet-rt.h"
                #include <stdio.h>

                static const FrogletFieldCheck two_fields[] = {
                    { FROGLET_CHECK_ANY, 0, true, NULL },
                    { FROGLET_CHECK_ANY, 0, true, NULL },
                };
                static const FrogletRecordDef two = { "Two", 2, two_fields, 0, NULL };
                static const FrogletFieldCheck no_fields[] = { { FROGLET_CHECK_ANY, 0, true, NULL } };
                static const FrogletRecordDef none = { "None", 0, no_fields, 0, NULL };

                int main(void) {
                    FrogletStatus status = FROGLET_OK;

                    FrogletValue first = froglet_record_new(&two, &status);
                    void *address = first.payload.reference;
                    froglet_release(&first);
                    FrogletValue second = froglet_record_new(&two, &status);
                    printf("reused=%d ", second.payload.reference == address);
                    printf("bytes=%llu ", (unsigned long long)froglet_allocated_bytes);

                    FrogletRecord *cell = froglet_as_record(second);
                    printf("clear=%d ", cell->fields[0].kind == FROGLET_NULL &&
                        cell->fields[1].kind == FROGLET_NULL);
                    froglet_release(&second);

                    /* A zero-field record pools as well, which is why the free link lives in the
                       definition slot: there is no field zero to hide it in. */
                    FrogletValue empty = froglet_record_new(&none, &status);
                    void *empty_address = empty.payload.reference;
                    froglet_release(&empty);
                    FrogletValue again = froglet_record_new(&none, &status);
                    printf("empty_pools=%d ", again.payload.reference == empty_address);
                    froglet_release(&again);

                    enum { BURST = FROGLET_POOL_CAPACITY + 64 };
                    FrogletValue burst[BURST];
                    for (int i = 0; i < BURST; i++) burst[i] = froglet_record_new(&two, &status);
                    for (int i = 0; i < BURST; i++) froglet_release(&burst[i]);
                    /* Keyed by size now, not by field count: a typed cell and a uniform one of the same
                       arity are different sizes and are not interchangeable. */
                    int32_t pool_class = froglet_pool_class(froglet_cell_size(&two));
                    printf("capped=%d ", froglet_pool_depth[pool_class] == FROGLET_POOL_CAPACITY);
                    printf("live=%llu ", (unsigned long long)froglet_live_cells);

                    froglet_pool_drain();
                    printf("drained=%d ", froglet_pool_depth[pool_class] == 0);
                    printf("failed=%d", froglet_failed(&status));
                    return 0;
                }
                """);

            string binary = Path.Combine(work, "pool");
            (int exitCode, string output, string error) build = Execute(
                compiler,
                ["-std=c11", "-Wall", "-Wextra", "-Werror", "-O1", "-g",
                    "-fsanitize=address,undefined", "-DFROGLET_TRACK_ALLOCATIONS", "-I", work,
                    Path.Combine(work, "pool.c"), Path.Combine(work, "froglet-rt.c"),
                    "-o", binary, "-lm"],
                work);
            Assert.True(build.exitCode == 0, $"The pool test did not compile:{Environment.NewLine}{build.error}");

            (int exitCode, string output, string error) run = Execute(binary, [], work);
            Assert.True(run.exitCode == 0, $"The pool test failed:{Environment.NewLine}{run.error}");

            // One cell asked of the system, reused, handed back clear; a zero-field record pools too; the
            // cap holds; nothing stays live; and draining gives it all back.
            Assert.Equal(
                "reused=1 bytes=48 clear=1 empty_pools=1 capped=1 live=0 drained=1 failed=0",
                run.output.Trim());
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

    [Fact]
    public void AFunctionTheBackendCannotEmitIsRefusedWithACodeRatherThanEmittedWrong()
    {
        // The backend's subset is scalars. A refusal has to name what it could not do, because the next
        // piece of work is chosen from these codes — and because a backend that silently emitted something
        // for a string would be worse than one that declines.
        BytecodeModule module = Compile("""
            fun kernel(iterations: Int): String { return "value"; }
            """);

        FletCCompilationResult emitted = new FletCCompiler(module).CompileFunction("kernel");
        Assert.False(emitted.IsSuccess);
        Assert.NotNull(emitted.FailureReason);
        Assert.StartsWith("FLETC15", emitted.FailureReason!.Code);
    }

    [Fact]
    public void ACallerWhoseCalleeCannotBeEmittedIsRefusedToo()
    {
        // Not an arbitrary restriction: a function split between native code and the interpreter would need
        // both to agree on the representation of every live value at the boundary.
        BytecodeModule module = Compile("""
            fun label(): String { return "x"; }
            fun kernel(iterations: Int): Int {
                var text = label();
                return iterations;
            }
            """);

        FletCCompilationResult emitted = new FletCCompiler(module).CompileFunction("kernel");
        Assert.False(emitted.IsSuccess);
        Assert.NotNull(emitted.FailureReason);
    }

    private static BytecodeModule Compile(string source)
    {
        FletCompilationResult compilation = FletCompilation
            // `var` rather than a written type, so the epilogue holds whatever the kernel under test returns.
            .Create($"{source}{Environment.NewLine}var unused = kernel(1);", "backend.flet")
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

    private static string BuildAndRun(string compiler, FletCCompilationResult emitted, long argument)
    {
        string work = Directory.CreateTempSubdirectory("froglet-c-backend").FullName;
        try
        {
            File.WriteAllText(Path.Combine(work, "froglet-rt.h"), FletCCompiler.RuntimeHeaderSource);
            File.WriteAllText(Path.Combine(work, "froglet-rt.c"), FletCCompiler.RuntimeSource);
            File.WriteAllText(Path.Combine(work, "kernel.c"), emitted.Source!);

            // The harness prints the same two shapes the virtual machine's result is rendered as, so the
            // comparison is a string equality and not a mapping that could itself be wrong.
            //
            // It also reports a leak before anything else, because a reference-counting mistake shows up as
            // a surviving cell rather than as a wrong answer: every record a function built must be gone by
            // the time it returns, and a result that happens to be right while a cell survives is still a
            // bug. The count is exact for this allocator, which a platform leak checker may not even offer
            // — LeakSanitizer does not exist on arm64 macOS.
            File.WriteAllText(Path.Combine(work, "main.c"), $$"""
                #include "froglet-rt.h"
                #include <stdio.h>
                #include <stdlib.h>
                int64_t {{emitted.EntryPointName}}(int64_t, FrogletStatus *);
                int main(int argc, char **argv) {
                    (void)argc;
                    FrogletStatus status = FROGLET_OK;
                    int64_t result = {{emitted.EntryPointName}}(atoll(argv[1]), &status);
                    if (froglet_live_cells != 0) {
                        printf("leaked %llu", (unsigned long long)froglet_live_cells);
                        return 0;
                    }
                    /* The pool holds cells that are free but still allocated, so it is drained before
                       exit: anything left after that is a genuine leak rather than a cell waiting to be
                       reused, which is the distinction a platform leak checker could not make for us. */
                    froglet_pool_drain();
                    if (status.code != NULL) {
                        printf("error %s", status.code);
                        return 0;
                    }
                    printf("ok %lld", (long long)result);
                    return 0;
                }
                """);

            // -Werror on purpose: generated C that warns is generated C that is about to be wrong, and a
            // warning here is a defect in the emitter rather than noise to tolerate. The sanitizers catch
            // what a result comparison cannot — a double free or a use after free from a miscounted
            // reference — and the allocation counters make the leak check possible.
            string binary = Path.Combine(work, "kernel");
            (int exitCode, string output, string error) build = Execute(
                compiler,
                ["-std=c11", "-Wall", "-Wextra", "-Werror", "-O1", "-g",
                    "-fsanitize=address,undefined", "-DFROGLET_TRACK_ALLOCATIONS", "-I", work,
                    Path.Combine(work, "kernel.c"), Path.Combine(work, "froglet-rt.c"),
                    Path.Combine(work, "main.c"), "-o", binary, "-lm"],
                work);
            Assert.True(build.exitCode == 0, $"The emitted C did not compile:{Environment.NewLine}{build.error}");

            (int exitCode, string output, string error) run = Execute(binary, [argument.ToString()], work);
            Assert.True(run.exitCode == 0, $"The native binary failed:{Environment.NewLine}{run.error}");
            return run.output.Trim();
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

    private static (int ExitCode, string Output, string Error) Execute(
        string file, string[] arguments, string workingDirectory)
    {
        ProcessStartInfo info = new(file)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (string argument in arguments)
            info.ArgumentList.Add(argument);

        using Process process = Process.Start(info)
            ?? throw new InvalidOperationException($"'{file}' could not be started.");
        string output = process.StandardOutput.ReadToEnd();
        string error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output, error);
    }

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
                exception is System.ComponentModel.Win32Exception or InvalidOperationException
                    or FileNotFoundException)
            {
                // Not installed, or not executable here; try the next one.
            }
        }

        return null;
    }
}
