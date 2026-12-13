using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Hosting;
using Froglet.StandardLibrary;
using Froglet.StandardLibrary.Trace;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The instrumented native build (<c>frog run --native --tracy</c>, <c>frog diagnose</c>): what the compiler switch
/// emits, that it costs nothing when it is off (the generated C is the same text), and what the program then tells
/// a profiler. The profiler here is a stand-in for Tracy's C header that writes each call on standard error, so the
/// whole path — the C backend's zones, std.trace, the allocator's wrappers, the tee of standard output — runs with
/// a C compiler alone, under the address sanitizer.
/// </summary>
public sealed class TracyInstrumentationTests
{
    private const string FileName = "/work/games/pond.flet";

    private const string Program = """
        include std.trace as trace;

        record Frog { name: String, jumps: Int }

        fun fib(n: Int): Int {
            if (n < 2) { return n; }
            return fib(n - 1) + fib(n - 2);
        }

        fun names(count: Int): List<String> {
            List<String> all = [];
            for (i in 0..count) {
                all.add("frog " + str(i));
            }
            return all;
        }

        fun fails(index: Int): Int {
            List<Int> items = [1];
            return items[index];
        }

        fun main(): Int {
            trace.mark("start", "3 frogs");
            var total = 0;
            trace.measure("think", fun() {
                total = fib(5);
            });
            var all = names(3);
            trace.plot("frogs", all.length);
            trace.plot("ratio", 0.25);
            print("named", all.length);
            trace.frame();
            trace.frame("pond");
            try {
                total = total + fails(4);
            } catch (error) {
                trace.mark("caught");
            }
            return total;
        }
        """;

    private static readonly FletHost Host = new FletHostBuilder()
        .AddStandardLoweringHandlers()
        .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
        .AddModule(new StandardTraceModule())
        .Build();

    private static BytecodeModule Compile(string source, string fileName = FileName)
    {
        FletCompilationResult compilation = FletCompilation.Create(source, fileName).Compile(Host);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        return compilation.Module!;
    }

    private static FletCCompilationResult Emit(BytecodeModule module, bool instrument)
    {
        FletCCompilationResult emitted = new FletCCompiler(module, Host) { InstrumentFunctions = instrument }.CompileProgram("main");
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());
        return emitted;
    }

    private static bool IsInstrumentationLine(string line) =>
        line == FletCCompiler.TracyInclude ||
        line == "#define FROGLET_TRACY_PROGRAM_FILE \"" + FileName + "\"" ||
        line.StartsWith("FROGLET_ZONE_DECLARE(", StringComparison.Ordinal) ||
        line.StartsWith("    froglet_trace_measure_site(", StringComparison.Ordinal) ||
        line.StartsWith("    FROGLET_ZONE_ENTER(", StringComparison.Ordinal) ||
        line == "    FROGLET_ZONE_LEAVE();" ||
        line.StartsWith("#line ", StringComparison.Ordinal);

    // ───────────────────────────── the switch: off costs nothing ─────────────────────────────

    /// <summary>
    /// Off, the generated C has no include of the profiler's header and no zone, and a program that does not use
    /// std.trace does not mention the profiler at all. A program that uses std.trace carries its natives, whose
    /// profiler half is under <c>#ifdef FROGLET_TRACY</c> — a macro only the profiler's header defines — so the C
    /// compiler is given the same code either way. That is the whole proof that the switch costs nothing when it is
    /// off: there is no other code path.
    /// </summary>
    [Fact]
    public void Off_TheGeneratedCHasNoZoneAndNoProfilerHeader()
    {
        BytecodeModule module = Compile(Program);
        string off = Emit(module, instrument: false).Source!;
        Assert.DoesNotContain("#include \"froglet-tracy.h\"", off);
        Assert.DoesNotContain("FROGLET_ZONE_", off);
        Assert.DoesNotContain("#line ", off);
        Assert.DoesNotContain("#define FROGLET_TRACY ", off);
        Assert.DoesNotContain("#define FROGLET_TRACY_PROGRAM_FILE \"" + FileName, off);
        // Off is the default.
        Assert.Equal(off, new FletCCompiler(module, Host).CompileProgram("main").Source);
        // Every profiler call the unit has is inside an #ifdef FROGLET_TRACY block.
        int depth = 0;
        foreach (string line in off.Split('\n').Select(line => line.Trim()))
        {
            if (line == "#ifdef FROGLET_TRACY")
                depth++;
            else if (depth > 0 && line.StartsWith("#if", StringComparison.Ordinal))
                depth++;
            else if (depth > 0 && line == "#endif")
                depth--;
            else if (depth > 0 && line == "#else" && depth == 1)
                depth = -1;
            else if (depth == -1 && line == "#endif")
                depth = 0;
            else if (depth == 0)
                Assert.DoesNotContain("froglet_tracy_", line);
        }
        Assert.Equal(0, depth);

        string plain = Emit(Compile("""
            fun main(): Int {
                List<Int> items = [1, 2];
                return items.length;
            }
            """), instrument: false).Source!;
        Assert.DoesNotContain("tracy", plain, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// On, the switch only adds lines: removing the include, the program file and the zone lines from the
    /// instrumented unit gives back the uninstrumented one, byte for byte. Nothing else of the code changes.
    /// </summary>
    [Fact]
    public void On_TheSwitchOnlyAddsLines()
    {
        BytecodeModule module = Compile(Program);
        string off = Emit(module, instrument: false).Source!;
        string on = Emit(module, instrument: true).Source!;
        Assert.NotEqual(off, on);
        string[] kept = on.Split('\n').Where(line => !IsInstrumentationLine(line.TrimEnd('\r'))).ToArray();
        Assert.Equal(off, string.Join('\n', kept));
    }

    [Fact]
    public void NamedMeasuresCarryTheCallSiteEvenWhenTheBodyStartsLater()
    {
        BytecodeModule module = Compile("""
            include std.trace as trace;
            fun main(): Int {
                trace.measure("first",
                    fun() { });
                trace.measure("second", fun() { });
                return 0;
            }
            """);
        string source = Emit(module, instrument: true).Source!;
        Assert.Contains($"    froglet_trace_measure_site(\"{FileName}\", 3);", source);
        Assert.Contains($"    froglet_trace_measure_site(\"{FileName}\", 5);", source);
        Assert.DoesNotContain("    froglet_trace_measure_site(", Emit(module, instrument: false).Source!);
    }

    // ───────────────────────────── the zones ─────────────────────────────

    [Fact]
    public void On_EveryFunctionIsAZoneWithItsFrogletNameFileAndDeclarationLine()
    {
        string on = Emit(Compile(Program), instrument: true).Source!;
        string[] lines = on.Split('\n').Select(line => line.TrimEnd('\r')).ToArray();
        Assert.Equal("#include \"froglet-tracy.h\"", lines[1]);
        Assert.Equal("#define FROGLET_TRACY_PROGRAM_FILE \"" + FileName + "\"", lines[2]);
        Assert.Equal("#include \"froglet-rt.h\"", lines[3]);

        Dictionary<string, (string Id, int Line)> zones = [];
        foreach (string line in lines)
        {
            Match match = Regex.Match(line, "^FROGLET_ZONE_DECLARE\\((\\w+), \"([^\"]*)\", \"([^\"]*)\", (\\d+)\\)$");
            if (!match.Success)
                continue;
            Assert.Equal(FileName, match.Groups[3].Value);
            zones.Add(match.Groups[2].Value, (match.Groups[1].Value, int.Parse(match.Groups[4].Value, CultureInfo.InvariantCulture)));
        }
        // The lines of the declarations in Program (from 1).
        Assert.Equal(5, zones["fib"].Line);
        Assert.Equal(10, zones["names"].Line);
        Assert.Equal(18, zones["fails"].Line);
        Assert.Equal(23, zones["main"].Line);
        Assert.Equal(1, zones["<top level>"].Line);
        // std.trace's measure is a function the compiler wrote: its zone is the measure's own, by its name.
        Assert.DoesNotContain(zones.Keys, name => name.StartsWith("__", StringComparison.Ordinal));

        // Each declared zone is entered once and left once, in the function declared right after it.
        foreach ((string id, int _) in zones.Values)
        {
            int declared = Array.FindIndex(lines, line => line.StartsWith($"FROGLET_ZONE_DECLARE({id}, ", StringComparison.Ordinal));
            int entered = Array.FindIndex(lines, declared, line => line == $"    FROGLET_ZONE_ENTER({id});");
            int left = Array.FindIndex(lines, declared, line => line == "    FROGLET_ZONE_LEAVE();");
            int closed = Array.FindIndex(lines, declared, line => line == "}");
            Assert.True(declared >= 0 && entered > declared && left > entered && closed > left, id);
            // Left at the function's one way out: right before its return.
            Assert.StartsWith("    return", lines[left + 1]);
            Assert.Equal("}", lines[left + 2]);
            // After the function the generated C is itself again, at its own line (from 1) in the unit.
            Assert.Equal($"#line {left + 5} \"froglet generated C\"", lines[left + 3]);
        }
        // Each Froglet statement's C is mapped to its Froglet line: fib's two statements, lines 6 and 7.
        int fibStart = Array.FindIndex(lines, line => line == $"    FROGLET_ZONE_ENTER({zones["fib"].Id});");
        int fibEnd = Array.FindIndex(lines, fibStart, line => line == "    FROGLET_ZONE_LEAVE();");
        Assert.Equal([$"#line 6 \"{FileName}\"", $"#line 7 \"{FileName}\""],
            lines[fibStart..fibEnd].Where(line => line.StartsWith("#line ", StringComparison.Ordinal)).Distinct());
        Assert.Equal(zones.Count, lines.Count(line => line.StartsWith("    FROGLET_ZONE_ENTER(", StringComparison.Ordinal)));
        Assert.Equal(zones.Count, lines.Count(line => line == "    FROGLET_ZONE_LEAVE();"));
    }

    [Theory]
    [InlineData("plain", "\"plain\"")]
    [InlineData("a\"b\\c", "\"a\\\"b\\\\c\"")]
    [InlineData("C:\\jeux\\étang.flet", "\"C:\\\\jeux\\\\\\303\\251tang.flet\"")]
    [InlineData("what??/", "\"what\\077\\077/\"")]
    [InlineData("line\nbreak\t", "\"line\\012break\\011\"")]
    [InlineData("", "\"\"")]
    [InlineData("a\u007Fb~", "\"a\\177b~\"")]
    public void CStringLiteral_EscapesWhatCWouldRead(string text, string literal) =>
        Assert.Equal(literal, CFunctionEmitter.CStringLiteral(text));

    // ───────────────────────────── the program, seen by a stand-in profiler ─────────────────────────────

    /// <summary>Tracy's C header, as far as froglet-tracy.h uses it: every call is a line on standard error.</summary>
    private const string StubHeader = """
        #ifndef TRACY_STUB_H
        #define TRACY_STUB_H
        #include <stdint.h>
        #include <stddef.h>
        #include <stdio.h>
        struct ___tracy_source_location_data { const char *name; const char *function; const char *file; uint32_t line; uint32_t color; };
        typedef struct { uint32_t id; int32_t active; } TracyCZoneCtx;
        enum { TracyMessageSeverityInfo = 2 };
        static inline TracyCZoneCtx ___tracy_emit_zone_begin(const struct ___tracy_source_location_data *location, int32_t active) {
            fprintf(stderr, "T zone+ %s|%s|%s:%u\n", location->name ? location->name : "", location->function, location->file, location->line);
            return (TracyCZoneCtx){ location->line, active };
        }
        static inline uint64_t ___tracy_alloc_srcloc_name(uint32_t line, const char *source, size_t source_size,
            const char *function, size_t function_size, const char *name, size_t name_size, uint32_t color) {
            (void)color;
            fprintf(stderr, "T zone+ %.*s|%.*s|%.*s:%u\n", (int)name_size, name, (int)function_size, function, (int)source_size, source, line);
            return 7;
        }
        static inline TracyCZoneCtx ___tracy_emit_zone_begin_alloc(uint64_t location, int32_t active) {
            return (TracyCZoneCtx){ (uint32_t)location, active };
        }
        static inline void ___tracy_emit_zone_end(TracyCZoneCtx context) { (void)context; fprintf(stderr, "T zone-\n"); }
        static inline void ___tracy_emit_memory_alloc_callstack(const void *pointer, size_t size, int32_t depth) {
            fprintf(stderr, "T alloc %p %zu %d\n", pointer, size, depth);
        }
        static inline void ___tracy_emit_memory_alloc(const void *pointer, size_t size) { fprintf(stderr, "T alloc %p %zu -\n", pointer, size); }
        static inline void ___tracy_emit_memory_free_callstack(const void *pointer, int32_t depth) { fprintf(stderr, "T free %p %d\n", pointer, depth); }
        static inline void ___tracy_emit_memory_free(const void *pointer) { fprintf(stderr, "T free %p -\n", pointer); }
        static inline void ___tracy_emit_logString(int8_t severity, int32_t color, int32_t depth, size_t size, const char *text) {
            (void)color; (void)depth;
            fprintf(stderr, "T message %d %.*s\n", (int)severity, (int)size, text);
        }
        static inline void ___tracy_emit_plot(const char *name, double value) { fprintf(stderr, "T plot %s %g\n", name, value); }
        static inline void ___tracy_emit_plot_int(const char *name, int64_t value) { fprintf(stderr, "T plot %s %lld\n", name, (long long)value); }
        static inline void ___tracy_emit_frame_mark(const char *name) { fprintf(stderr, "T frame %s\n", name ? name : ""); }
        #endif
        """;

    private static (string Output, string[] Events) BuildAndRun(string source, int stackDepth = 3,
        IReadOnlyDictionary<string, string>? environment = null)
    {
        string compiler = CBackendTests.FindCCompiler()!;
        FletCCompilationResult emitted = Emit(Compile(source), instrument: true);
        string work = Directory.CreateTempSubdirectory("froglet-tracy").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(work, "tracy"));
            File.WriteAllText(Path.Combine(work, "tracy", "TracyC.h"), StubHeader);
            File.WriteAllText(Path.Combine(work, "froglet-tracy.h"), FletCCompiler.TracyHeaderSource);
            File.WriteAllText(Path.Combine(work, "froglet-rt.h"), FletCCompiler.RuntimeHeaderSource);
            File.WriteAllText(Path.Combine(work, "froglet-rt.c"), FletCCompiler.RuntimeSource);
            File.WriteAllText(Path.Combine(work, "program.c"), emitted.Source! + $$"""

                void flet_program_release(void);
                int main(void) {
                    froglet_tracy_program_start();
                    FrogletStatus status = FROGLET_OK;
                    {{emitted.EntryPointName}}(&status);
                    if (status.code == NULL)
                        printf("result %lld\n", (long long){{emitted.EntryFunctionName}}(&status));
                    if (status.code != NULL)
                        printf("error %s\n", status.code);
                    flet_program_release();
                    froglet_tracy_program_end();
                    return 0;
                }
                """);
            string binary = Path.Combine(work, "program");
            (int exitCode, string _, string error) build = Execute(compiler,
                ["-std=c11", "-Wall", "-Wextra", "-Werror", "-O1", "-g", .. CSanitizers.For(compiler, CSanitizers.AddressAndUndefined),
                    "-DTRACY_ENABLE", "-DFROGLET_STANDALONE=1", "-DFROGLET_TRACY_STACK_DEPTH=" + stackDepth.ToString(CultureInfo.InvariantCulture),
                    "-I", work, "-include", "froglet-tracy.h",
                    Path.Combine(work, "program.c"), Path.Combine(work, "froglet-rt.c"), "-o", binary, "-lm"],
                work);
            Assert.True(build.exitCode == 0, $"The instrumented C did not compile:{Environment.NewLine}{build.error}");
            (int exitCode, string output, string error) run = Execute(binary, [], work, environment);
            Assert.True(run.exitCode == 0, $"The instrumented binary failed:{Environment.NewLine}{run.error}");
            string[] events = run.error.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.TrimEnd('\r')).ToArray();
            Assert.All(events, line => Assert.StartsWith("T ", line));
            return (run.output.ReplaceLineEndings("\n"), events.Select(line => line[2..]).ToArray());
        }
        finally
        {
            try { Directory.Delete(work, recursive: true); }
            catch (IOException) { }
        }
    }

    private static (int ExitCode, string Output, string Error) Execute(string file, string[] arguments, string directory,
        IReadOnlyDictionary<string, string>? environment = null)
    {
        ProcessStartInfo info = new(file)
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8
        };
        foreach (string argument in Froglet.Tiering.FletMsvcEnvironment.ArgumentsFor(file, arguments))
            info.ArgumentList.Add(argument);
        foreach ((string name, string value) in environment ?? new Dictionary<string, string>())
            info.Environment[name] = value;
        using Process process = Process.Start(info) ?? throw new InvalidOperationException($"'{file}' could not be started.");
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        string error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output.Result, error);
    }

    /// <summary>
    /// The instrumented program, built with every warning an error and run under the sanitizers: it answers what
    /// the uninstrumented one answers, and the profiler is told of each function as a balanced zone carrying its
    /// Froglet name, file and line — a failure's way out included —, of std.trace's measure, marks, plots and
    /// frames.
    /// </summary>
    [ForeignFact]
    public void TheProgramTellsTheProfilerItsZonesMarksPlotsAndFrames()
    {
        (string output, string[] events) = BuildAndRun(Program);
        Assert.Equal("named 3\nresult 5\n", output);

        string[] timeline = events.Where(line => !line.StartsWith("alloc ", StringComparison.Ordinal) &&
            !line.StartsWith("free ", StringComparison.Ordinal)).ToArray();
        // fib(5) is 15 calls; each is a zone of its own.
        string fib = $"zone+ |fib|{FileName}:5";
        List<string> expected =
        [
            $"zone+ |<top level>|{FileName}:1",
            "zone-",
            $"zone+ |main|{FileName}:23",
            "message 2 start: 3 frogs",
            $"zone+ think|trace.measure|{FileName}:26"
        ];
        int at = Array.IndexOf(timeline, fib);
        // The measure's block is a function too (a lambda), with the line it is written on: a zone inside the measure's.
        Assert.Matches("^zone\\+ \\|\\$lambda:\\d+\\|" + Regex.Escape(FileName) + ":27$", timeline[at - 1]);
        Assert.Equal(expected, timeline[..(at - 1)]);
        int afterFib = Array.IndexOf(timeline, $"zone+ |names|{FileName}:10");
        string[] thinking = timeline[at..afterFib];
        Assert.Equal(15, thinking.Count(line => line == fib));
        // 15 ends for fib, one for the block, one for the measure.
        Assert.Equal(17, thinking.Count(line => line == "zone-"));
        Assert.Equal("zone-", thinking[^1]);

        List<string> rest = [.. timeline[afterFib..]];
        Assert.Equal(
        [
            $"zone+ |names|{FileName}:10",
            "zone-",
            "plot frogs 3",
            "plot ratio 0.25",
            .. OperatingSystem.IsLinux() ? (string[])["message 2 named 3"] : [],
            "frame ",
            "frame pond",
            $"zone+ |fails|{FileName}:18",
            // The failure leaves fails through its epilogue: its zone ends before the catch runs.
            "zone-",
            "message 2 caught",
            "zone-",
            .. OperatingSystem.IsLinux() ? (string[])["message 2 result 5"] : []
        ], rest);

        // Balanced overall, never below zero.
        int depth = 0;
        foreach (string line in timeline)
        {
            depth += line.StartsWith("zone+", StringComparison.Ordinal) ? 1 : line == "zone-" ? -1 : 0;
            Assert.True(depth >= 0);
        }
        Assert.Equal(0, depth);
    }

    /// <summary>
    /// Memory: the profiler is told of every allocation and free of both units in an order it accepts — never an
    /// address allocated twice without a free between, never a free of an address it was not given (either one ends
    /// a Tracy session) — with the call stack depth the build asked for, and what the program releases is freed.
    /// </summary>
    [ForeignTheory]
    [InlineData(3)]
    [InlineData(0)]
    public void TheProfilerSeesEveryAllocationAndFreeInAnOrderItAccepts(int stackDepth)
    {
        (string _, string[] events) = BuildAndRun(Program, stackDepth);
        // Without call stacks the profiler is not asked for one of depth 0: it is told the plain event ("-").
        string depth = stackDepth > 0 ? stackDepth.ToString(CultureInfo.InvariantCulture) : "-";
        Dictionary<string, long> live = [];
        int allocations = 0, frees = 0;
        foreach (string line in events)
        {
            string[] parts = line.Split(' ');
            if (parts[0] == "alloc")
            {
                Assert.True(live.TryAdd(parts[1], long.Parse(parts[2], CultureInfo.InvariantCulture)), "allocated twice: " + line);
                Assert.Equal(depth, parts[3]);
                allocations++;
            }
            else if (parts[0] == "free")
            {
                Assert.True(live.Remove(parts[1]), "freed but never allocated: " + line);
                Assert.Equal(depth, parts[2]);
                frees++;
            }
        }
        // The list, its growth and its three strings at least.
        Assert.True(allocations >= 5, $"{allocations} allocations");
        Assert.True(frees >= 1, $"{frees} frees");
        Assert.All(live.Values, size => Assert.True(size > 0));
    }

    /// <summary>
    /// Names and details are bounded as LilyFrame's host bounds them — 120 bytes of name, 1000 of detail — and cut on
    /// a code point, never inside one; a pair of surrogates is one code point of four bytes.
    /// </summary>
    [ForeignFact]
    public void NamesAndDetailsAreCutOnACodePoint()
    {
        (string _, string[] events) = BuildAndRun("""
            include std.trace as trace;

            fun repeat(text: String, count: Int): String {
                var all = "";
                for (i in 0..count) { all = all + text; }
                return all;
            }

            fun main(): Int {
                trace.mark(repeat("é", 100));
                trace.mark("d", repeat("€", 400));
                trace.plot(repeat("a", 130), 1);
                trace.mark(repeat("a", 118) + "😀😀");
                trace.frame(repeat("f", 125));
                return 0;
            }
            """);
        string[] messages = events.Where(line => line.StartsWith("message 2 ", StringComparison.Ordinal))
            .Select(line => line["message 2 ".Length..]).Where(line => !line.StartsWith("result", StringComparison.Ordinal)).ToArray();
        Assert.Equal(new string('é', 60), messages[0]);
        // 1000 bytes of detail: 333 euro signs of three bytes, the 334th would not fit.
        Assert.Equal("d: " + new string('€', 333), messages[1]);
        // 118 bytes, then one emoji of four bytes would make 122: it is left out whole.
        Assert.Equal(new string('a', 118), messages[2]);
        Assert.Contains("plot " + new string('a', 120) + " 1", events);
        Assert.Contains("frame " + new string('f', 120), events);
    }

    /// <summary>
    /// A plot's name is one address for the program's life however often it is plotted (Tracy tells plots apart by
    /// address), and measures nested deeper than the 64 Tracy is given still end the right ones.
    /// </summary>
    [ForeignFact]
    public void RepeatedPlotsAndDeepMeasuresStayConsistent()
    {
        (string output, string[] events) = BuildAndRun("""
            include std.trace as trace;

            fun nest(depth: Int) {
                if (depth == 0) { return; }
                trace.measure("level", fun() { nest(depth - 1); });
            }

            fun main(): Int {
                for (i in 0..3) { trace.plot("speed", i); }
                trace.measure("outer", fun() { nest(70); });
                trace.measure("after", fun() { });
                return 7;
            }
            """);
        Assert.Equal("result 7\n", output);
        Assert.Equal(3, events.Count(line => line.StartsWith("plot speed ", StringComparison.Ordinal)));
        // "outer" and 63 levels are given to the profiler; the 7 deepest are not, and their ends are not either.
        Assert.Equal(63, events.Count(line => line.StartsWith("zone+ level|trace.measure|", StringComparison.Ordinal)));
        int depth = 0, deepest = 0;
        foreach (string line in events)
        {
            depth += line.StartsWith("zone+", StringComparison.Ordinal) ? 1 : line == "zone-" ? -1 : 0;
            deepest = Math.Max(deepest, depth);
            Assert.True(depth >= 0);
        }
        Assert.Equal(0, depth);
        Assert.Contains($"zone+ outer|trace.measure|{FileName}:10", events);
        Assert.Contains($"zone+ level|trace.measure|{FileName}:5", events);
        Assert.Contains($"zone+ after|trace.measure|{FileName}:11", events);
    }

    /// <summary>
    /// The header alone, called as the runtime and std.trace call it: a block that grows is freed then allocated, a
    /// zeroed block has its whole size, an end without a begin ends nothing, and a last line without its line break
    /// is still a message.
    /// </summary>
    [ForeignFact]
    public void TheHeaderAlone_ReallocCallocAStrayEndAndAnUnfinishedLine()
    {
        string compiler = CBackendTests.FindCCompiler()!;
        string work = Directory.CreateTempSubdirectory("froglet-tracy").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(work, "tracy"));
            File.WriteAllText(Path.Combine(work, "tracy", "TracyC.h"), StubHeader);
            File.WriteAllText(Path.Combine(work, "froglet-tracy.h"), FletCCompiler.TracyHeaderSource);
            File.WriteAllText(Path.Combine(work, "program.c"), """
                #include "froglet-tracy.h"
                int main(void) {
                    froglet_tracy_program_start();
                    froglet_tracy_measure_end();
                    froglet_tracy_measure_begin("only", "p.flet", 17);
                    froglet_tracy_measure_end();
                    froglet_tracy_measure_end();
                    char *block = malloc(8);
                    block = realloc(block, 4u << 20);
                    block[0] = 1;
                    block = realloc(block, 16);
                    free(block);
                    int *zeroed = calloc(3, 5);
                    free(zeroed);
                    printf("first\nno line break");
                    froglet_tracy_program_end();
                    return 0;
                }
                """);
            string binary = Path.Combine(work, "program");
            (int exitCode, string _, string error) build = Execute(compiler,
                ["-std=c11", "-Wall", "-Wextra", "-Werror", "-O1", "-g", .. CSanitizers.For(compiler, CSanitizers.AddressAndUndefined),
                    "-DTRACY_ENABLE", "-DFROGLET_TRACY_STACK_DEPTH=2", "-I", work,
                    Path.Combine(work, "program.c"), "-o", binary],
                work);
            Assert.True(build.exitCode == 0, build.error);
            (int exitCode, string output, string error) run = Execute(binary, [], work);
            Assert.True(run.exitCode == 0, run.error);
            Assert.Equal("first\nno line break", run.output.ReplaceLineEndings("\n"));
            string[] events = run.error.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line[2..]).ToArray();

            Assert.Equal(["zone+ only|trace.measure|p.flet:17", "zone-"], events.Where(line => line.StartsWith("zone", StringComparison.Ordinal)));
            string[] messages = OperatingSystem.IsLinux() ? ["message 2 first", "message 2 no line break"] : [];
            Assert.Equal(messages, events.Where(line => line.StartsWith("message ", StringComparison.Ordinal)));

            string[][] memory = events.Where(line => line.StartsWith("alloc ", StringComparison.Ordinal) || line.StartsWith("free ", StringComparison.Ordinal))
                .Select(line => line.Split(' ')).ToArray();
            Assert.Equal(["alloc", "free", "alloc", "free", "alloc", "free", "alloc", "free"], memory.Select(parts => parts[0]));
            Assert.Equal(["8", "4194304", "16", "15"], memory.Where(parts => parts[0] == "alloc").Select(parts => parts[2]));
            // Each free is of the block allocated just before it.
            for (int index = 0; index < memory.Length; index += 2)
                Assert.Equal(memory[index][1], memory[index + 1][1]);
        }
        finally
        {
            try { Directory.Delete(work, recursive: true); }
            catch (IOException) { }
        }
    }

    /// <summary>
    /// The cycle collector is a zone of the runtime, with the roots it was given as a plot before it, and the cells it
    /// frees are freed inside it. The pool is off for this run (FROGLET_POOL_CAPACITY=0, Docs/froglet/memory.md):
    /// with it, a collected cell goes back to the pool, which the profiler is not told of.
    /// </summary>
    [ForeignFact]
    public void ACollectionIsAZoneOfTheRuntime()
    {
        (string output, string[] events) = BuildAndRun("""
            class Node {
                Node? next = null;
            }

            fun main(): Int {
                var a = Node();
                var b = Node();
                a.next = b;
                b.next = a;
                return 1;
            }
            """, environment: new Dictionary<string, string> { ["FROGLET_POOL_CAPACITY"] = "0" });
        Assert.Equal("result 1\n", output);
        int plot = Array.FindIndex(events, line => line.StartsWith("plot froglet cycle roots ", StringComparison.Ordinal));
        Assert.True(plot >= 0, string.Join('\n', events));
        Assert.True(long.Parse(events[plot].Split(' ')[^1], CultureInfo.InvariantCulture) > 0);
        Assert.Equal("zone+ collect cycles|froglet_collect_cycles|froglet-rt.c:0", events[plot + 1]);
        // The two nodes of the cycle, allocated while main ran, are freed inside the collection's zone.
        int end = Array.IndexOf(events, "zone-", plot);
        int mainStart = Array.FindIndex(events, line => line.StartsWith("zone+ |main|", StringComparison.Ordinal));
        HashSet<string> allocatedInMain = events[mainStart..plot]
            .Where(line => line.StartsWith("alloc ", StringComparison.Ordinal)).Select(line => line.Split(' ')[1]).ToHashSet();
        string[] freedInZone = events[(plot + 2)..end].Where(line => line.StartsWith("free ", StringComparison.Ordinal))
            .Select(line => line.Split(' ')[1]).Where(allocatedInMain.Contains).ToArray();
        Assert.True(freedInZone.Length >= 2, string.Join('\n', events));
    }

    /// <summary>A build without the profiler: std.trace's natives compile for a program on its own and do nothing.</summary>
    [ForeignFact]
    public void WithoutTheSwitch_AStandaloneProgramsTraceCallsDoNothing()
    {
        string compiler = CBackendTests.FindCCompiler()!;
        FletCCompilationResult emitted = Emit(Compile(Program), instrument: false);
        string work = Directory.CreateTempSubdirectory("froglet-tracy-off").FullName;
        try
        {
            File.WriteAllText(Path.Combine(work, "froglet-rt.h"), FletCCompiler.RuntimeHeaderSource);
            File.WriteAllText(Path.Combine(work, "froglet-rt.c"), FletCCompiler.RuntimeSource);
            File.WriteAllText(Path.Combine(work, "program.c"), emitted.Source! + $$"""

                #include <stdio.h>
                void flet_program_release(void);
                int main(void) {
                    FrogletStatus status = FROGLET_OK;
                    {{emitted.EntryPointName}}(&status);
                    printf("result %lld\n", (long long){{emitted.EntryFunctionName}}(&status));
                    flet_program_release();
                    return status.code != NULL;
                }
                """);
            string binary = Path.Combine(work, "program");
            (int exitCode, string _, string error) build = Execute(compiler,
                ["-std=c11", "-Wall", "-Wextra", "-Werror", "-O1", "-g", .. CSanitizers.For(compiler, CSanitizers.AddressAndUndefined), "-DFROGLET_STANDALONE=1",
                    "-I", work, Path.Combine(work, "program.c"), Path.Combine(work, "froglet-rt.c"), "-o", binary, "-lm"],
                work);
            Assert.True(build.exitCode == 0, build.error);
            (int exitCode, string output, string error) run = Execute(binary, [], work);
            Assert.True(run.exitCode == 0, run.error);
            Assert.Equal("named 3\nresult 5\n", run.output.ReplaceLineEndings("\n"));
            Assert.Equal("", run.error);
        }
        finally
        {
            try { Directory.Delete(work, recursive: true); }
            catch (IOException) { }
        }
    }
}
