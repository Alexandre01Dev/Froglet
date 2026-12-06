using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.Globalization;
using System.Text;
using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using FrogletBenchmarks.Suite;

namespace FrogletBenchmarks.Memory;

/// <summary>
/// <c>memory</c>: what values cost on the two managed tiers, the virtual machine and the typed IL tier.
/// </summary>
/// <remarks>
/// <para>
/// Three tables. <b>Bytes per list element</b> builds one <c>List&lt;T&gt;</c> of a million elements for every scalar
/// <c>T</c> and divides what stays reachable by the count; a run with no element is subtracted, so the program's own
/// fixed cost cancels. <b>Bytes per string</b> does the same for a list of strings, less the list's own slot.
/// <b>Allocations</b> runs every suite kernel and a few real programs once and reports the bytes taken from the heap
/// (<see cref="GC.GetAllocatedBytesForCurrentThread"/>), with the types that took most of them, from the runtime's
/// sampled allocation events (one event per ~100 kB, so a type's share is an estimate and small ones are absent).
/// </para>
/// <para>Usage: <c>memory [--elements N] [--scale X] [--kernel a,b] [--no-types] [--report path.md]</c>.</para>
/// </remarks>
internal static class MemoryBenchmark
{
    private static readonly string[] ElementTypes =
        ["Int", "UInt8", "Int8", "Int16", "UInt16", "Int32", "UInt32", "Float32", "Float", "Bool"];

    public static int Run(string[] args)
    {
        // By default a run stays within a minute: smaller inputs, and no row started once a minute has passed.
        // --full measures every row at the full sizes (a million elements, kernels at their suite iterations).
        bool full = args.Contains("--full");
        int elements = full ? 1_000_000 : 100_000;
        int literalLists = full ? 100_000 : 10_000;
        double scale = full ? 1 : 0.1;
        Stopwatch clock = Stopwatch.StartNew();
        bool OutOfTime() => !full && clock.Elapsed > TimeSpan.FromMinutes(1);
        string? report = null;
        bool types = true;
        HashSet<string>? only = null;
        for (int index = 1; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--elements":
                    elements = int.Parse(args[++index], CultureInfo.InvariantCulture);
                    break;
                case "--scale":
                    scale = double.Parse(args[++index], CultureInfo.InvariantCulture);
                    break;
                case "--report":
                    report = args[++index];
                    break;
                case "--full":
                    break;
                case "--no-types":
                    types = false;
                    break;
                case "--kernel":
                    only = [.. args[++index].Split(',', StringSplitOptions.RemoveEmptyEntries)];
                    break;
                default:
                    throw new ArgumentException($"memory: unknown option '{args[index]}'.");
            }
        }

        StringBuilder output = new();
        void Line(string text = "")
        {
            Console.WriteLine(text);
            output.AppendLine(text);
        }

        Line($"# Memory on the VM and the IL tier, {DateTime.Now:yyyy-MM-dd}");
        Line();
        Line($"Elements per list: {elements:N0}. Kernel scale: {scale}." +
            (full ? "" : " Limited to about a minute; --full measures every row at full size."));
        Line();
        if (only is null || only.Contains("elements"))
        {
            Line("## Bytes per list element (retained, `List<T>` built with `add`)");
            Line();
            Line("| T | VM | IL |");
            Line("|---|---|---|");
            foreach (string type in ElementTypes)
            {
                if (OutOfTime())
                    break;
                string source = ElementProgram(type);
                double vm = RetainedPerItem(source, elements, Tier.Vm);
                double il = RetainedPerItem(source, elements, Tier.Il);
                Line($"| {type} | {vm:F2} | {il:F2} |");
            }
            Line();
            Line($"## Bytes per list element (retained, list literal of 8 elements, {literalLists:N0} lists)");
            Line();
            Line("| T | VM | IL |");
            Line("|---|---|---|");
            foreach (string type in ElementTypes)
            {
                if (OutOfTime())
                    break;
                string source = LiteralProgram(type);
                double vm = RetainedPerItem(source, literalLists, Tier.Vm) / 8;
                double il = RetainedPerItem(source, literalLists, Tier.Il) / 8;
                Line($"| {type} | {vm:F2} | {il:F2} |");
            }
            Line();
        }

        if (only is null || only.Contains("strings"))
        {
            Line("## Bytes per string (retained, less the list slot)");
            Line();
            Line("| Strings | Average characters | VM | IL |");
            Line("|---|---|---|---|");
            foreach ((string label, string expression, double characters) in StringShapes(elements))
            {
                if (OutOfTime())
                    break;
                string source = StringProgram(expression);
                double vm = RetainedPerItem(source, elements, Tier.Vm) - ListSlotBytes;
                double il = RetainedPerItem(source, elements, Tier.Il) - ListSlotBytes;
                Line($"| {label} | {characters:F1} | {vm:F2} | {il:F2} |");
            }
            Line();
        }

        Line("## Allocations per run");
        Line();
        Line("Bytes allocated by one run (kernels: one call of `kernel(iterations)`; programs: the whole program). " +
            "Types: the largest sampled shares.");
        Line();
        Line("| Program | Iterations | VM bytes | VM per iteration | IL bytes | IL per iteration | VM types | IL types |");
        Line("|---|---|---|---|---|---|---|---|");
        foreach ((string name, string source, int iterations, bool kernel) in Programs(scale, only))
        {
            if (OutOfTime())
            {
                Line();
                Line("Stopped at the one-minute limit; `memory --full` measures every row.");
                break;
            }
            Measurement vm = MeasureAllocations(name, source, Tier.Vm, kernel, iterations, types);
            Measurement il = MeasureAllocations(name, source, Tier.Il, kernel, iterations, types);
            Line($"| {name} | {iterations:N0} | {vm.Bytes} | {vm.PerIteration(iterations)} | {il.Bytes} | " +
                $"{il.PerIteration(iterations)} | {vm.Types} | {il.Types} |");
        }

        if (report is not null)
            File.WriteAllText(report, output.ToString());
        return 0;
    }

    /// <summary>A FletValue slot in the general form of a list, which a list of strings uses.</summary>
    private const int ListSlotBytes = 24;

    private enum Tier
    {
        Vm,
        Il
    }

    private static string Value(string type) => type switch
    {
        "Int" => "i * 7919",
        "Float" => "Float(i) * 0.5",
        "Float32" => "Float(i % 1000) * 0.5",
        "Bool" => "i % 3 == 0",
        "Int8" => "i % 100",
        "Int16" or "UInt16" => "i % 30000",
        "Int32" or "UInt32" => "i * 3",
        _ => "i % 256"
    };

    private static string ElementProgram(string type) =>
        $$"""
        List<{{type}}> kept = List<{{type}}>();
        fun build(count: Int) {
            for (i in 0..count) {
                {{type}} value = {{Value(type)}};
                kept.add(value);
            }
        }
        build(iterationCount);
        """;

    private static string LiteralProgram(string type) =>
        $$"""
        List<List<{{type}}>> kept = List<List<{{type}}>>();
        fun build(count: Int) {
            for (i in 0..count) {
                {{type}} a = {{Value(type)}};
                List<{{type}}> small = [a, a, a, a, a, a, a, a];
                kept.add(small);
            }
        }
        build(iterationCount);
        """;

    private static IEnumerable<(string Label, string Expression, double Characters)> StringShapes(int count)
    {
        double digits = Enumerable.Range(0, Math.Min(count, 100_000)).Average(value =>
            (double)value.ToString(CultureInfo.InvariantCulture).Length);
        yield return ("short ASCII, `\"k\" + str(i)`", "\"k\" + str(i)", 1 + digits);
        yield return ("40-character ASCII line", "\"the quick brown frog jumps over \" + str(i % 10000000 + 10000000)",
            40);
        yield return ("short non-Latin-1, `\"ж\" + str(i)`", "\"ж\" + str(i)", 1 + digits);
    }

    private static string StringProgram(string expression) =>
        $$"""
        List<String> kept = List<String>();
        fun build(count: Int) {
            for (i in 0..count) {
                kept.add({{expression}});
            }
        }
        build(iterationCount);
        """;

    private static FletHost CreateHost() =>
        new FletHostBuilder().AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true).Build();

    private static BytecodeModule Compile(string source, int iterations, FletHost host)
    {
        string text = $"Int iterationCount = {iterations};{Environment.NewLine}{source}";
        FletCompilationResult compilation = FletCompilation.Create(text, "memory.flet").Compile(host);
        if (!compilation.IsSuccess)
        {
            throw new InvalidOperationException("A memory program does not compile:" + Environment.NewLine +
                string.Join(Environment.NewLine, compilation.Diagnostics.Select(diagnostic => diagnostic.ToString())));
        }
        return compilation.Module!;
    }

    /// <summary>What stays reachable after the program ran with <paramref name="count"/>, less a run with none.</summary>
    private static double RetainedPerItem(string source, int count, Tier tier) =>
        (double)(Retained(source, count, tier) - Retained(source, 0, tier)) / count;

    private static long Retained(string source, int count, Tier tier)
    {
        FletHost host = CreateHost();
        BytecodeModule module = Compile(source, count, host);
        object keep;
        long before;
        if (tier == Tier.Vm)
        {
            FletVirtualMachine vm = new(module, host);
            before = Settle();
            FletExecutionResult result = vm.Execute(new FletExecutionOptions { InstructionBudget = 1L << 60 });
            if (!result.IsSuccess)
                throw new InvalidOperationException(result.Error!.ToString());
            keep = vm;
        }
        else
        {
            FletIlModuleCompilationResult il = new FletIlCompiler(module, host).CompileModule(null);
            if (!il.IsSuccess)
                throw new InvalidOperationException(il.FailureReason);
            FletIlCompiledModule compiled = il.Module!;
            before = Settle();
            compiled.Initialize();
            keep = compiled;
        }
        long after = Settle();
        GC.KeepAlive(keep);
        GC.KeepAlive(host);
        return after - before;
    }

    private static long Settle()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        return GC.GetTotalMemory(forceFullCollection: true);
    }

    private sealed record Measurement(long? Allocated, string Types)
    {
        public string Bytes => Allocated is { } value ? value.ToString("N0", CultureInfo.InvariantCulture) : "—";

        public string PerIteration(int iterations) => Allocated is { } value && iterations > 0
            ? ((double)value / iterations).ToString("F1", CultureInfo.InvariantCulture)
            : "—";
    }

    private static IEnumerable<(string Name, string Source, int Iterations, bool Kernel)> Programs(
        double scale, HashSet<string>? only)
    {
        foreach (SuiteKernel kernel in KernelCatalog.All)
        {
            if (only is not null && !only.Contains(kernel.Name))
                continue;
            int iterations = Math.Max(1, (int)(kernel.SuiteIterations * scale));
            yield return (kernel.Name, kernel.FrogletSource, iterations, true);
        }
        foreach ((string name, string source, int iterations) in RealPrograms.All(scale))
        {
            if (only is not null && !only.Contains(name))
                continue;
            yield return (name, source, iterations, false);
        }
    }

    private static Measurement MeasureAllocations(string name, string source, Tier tier, bool kernel, int iterations,
        bool types)
    {
        FletHost host = CreateHost();
        BytecodeModule module = Compile(source, iterations, host);
        Action run;
        if (tier == Tier.Vm)
        {
            FletVirtualMachine vm = new(module, host);
            run = () =>
            {
                FletExecutionResult result = vm.Execute(new FletExecutionOptions { InstructionBudget = 1L << 60 });
                if (!result.IsSuccess)
                    throw new InvalidOperationException($"{name} on the VM: {result.Error}");
            };
        }
        else if (kernel)
        {
            FletIlCompilationResult compilation = new FletIlCompiler(module, host).CompileFunction("kernel");
            if (!compilation.IsSuccess)
                return new Measurement(null, "refused: " + compilation.Reason!.Id);
            Func<long, long>? integer = compilation.Function!.ReturnType == typeof(double)
                ? null
                : compilation.Function.CreateDelegate<Func<long, long>>();
            Func<long, double>? floating = integer is null
                ? compilation.Function.CreateDelegate<Func<long, double>>()
                : null;
            // One call first, so what is measured is not the JIT's first compilation of the method.
            run = () =>
            {
                if (integer is not null)
                    integer(iterations);
                else
                    floating!(iterations);
            };
        }
        else
        {
            FletIlModuleCompilationResult compilation = new FletIlCompiler(module, host).CompileModule(null);
            if (!compilation.IsSuccess)
                return new Measurement(null, "refused: " + compilation.Reason!.Id);
            FletIlCompiledModule compiled = compilation.Module!;
            run = () => compiled.Initialize();
        }

        // A kernel is warmed once, so what is measured is the steady state, not the JIT or the first call's caches.
        // A program's top-level code runs once by definition, so it is measured cold, as it runs.
        if (kernel)
            run();
        AllocationSampler? sampler = types ? new AllocationSampler() : null;
        long before = GC.GetAllocatedBytesForCurrentThread();
        run();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        string summary = sampler?.Finish(allocated) ?? "";
        GC.KeepAlive(host);
        return new Measurement(allocated, summary);
    }

    /// <summary>The runtime's sampled allocation events, by type, while it is alive.</summary>
    private sealed class AllocationSampler : EventListener
    {
        private readonly Dictionary<string, long> _bytes = new(StringComparer.Ordinal);
        private readonly int _thread = Environment.CurrentManagedThreadId;
        private volatile bool _on = true;

        protected override void OnEventSourceCreated(EventSource source)
        {
            if (source.Name == "Microsoft-Windows-DotNETRuntime")
                EnableEvents(source, EventLevel.Verbose, (EventKeywords)0x1 /* GC */);
        }

        protected override void OnEventWritten(EventWrittenEventArgs data)
        {
            if (!_on || data.EventName is null || !data.EventName.StartsWith("GCAllocationTick", StringComparison.Ordinal))
                return;
            int typeIndex = data.PayloadNames!.IndexOf("TypeName");
            int amountIndex = data.PayloadNames.IndexOf("AllocationAmount64");
            if (typeIndex < 0 || amountIndex < 0)
                return;
            string type = data.Payload![typeIndex] as string ?? "?";
            long amount = Convert.ToInt64(data.Payload[amountIndex], CultureInfo.InvariantCulture);
            lock (_bytes)
                _bytes[type] = _bytes.GetValueOrDefault(type) + amount;
        }

        public string Finish(long allocated)
        {
            // Events reach a listener through a dispatch thread a moment later.
            Thread.Sleep(1500);
            _on = false;
            Dispose();
            _ = _thread;
            KeyValuePair<string, long>[] entries;
            lock (_bytes)
                entries = [.. _bytes];
            long sampled = entries.Sum(entry => entry.Value);
            if (sampled == 0 || allocated < 1_000_000)
                return "";
            return string.Join("; ", entries.OrderByDescending(entry => entry.Value).Take(4).Select(entry =>
                $"{Shorten(entry.Key)} {100.0 * entry.Value / sampled:F0}%"));
        }

        private static string Shorten(string type)
        {
            int generic = type.IndexOf('`');
            string name = generic >= 0 ? type[..generic] : type;
            int dot = name.LastIndexOf('.');
            string shortName = dot >= 0 ? name[(dot + 1)..] : name;
            return type.EndsWith("[]", StringComparison.Ordinal) && !shortName.EndsWith("[]", StringComparison.Ordinal)
                ? shortName + "[]"
                : shortName;
        }
    }
}
