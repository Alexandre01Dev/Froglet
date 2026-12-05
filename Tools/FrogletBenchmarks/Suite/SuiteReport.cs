using System.Globalization;
using System.Text;

namespace FrogletBenchmarks.Suite;

/// <summary>Renders a suite run as Markdown: a summary, the refusals, then one table per kernel.</summary>
internal sealed class SuiteReport(
    IReadOnlyList<KernelResult> results,
    SuiteSettings settings,
    MachineInfo machine,
    DateTimeOffset startedAt,
    TimeSpan duration,
    string commandLine,
    string reportDirectory,
    string? repositoryRoot)
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    private static readonly BackendKind[] FrogletTiers =
        [BackendKind.FrogletVm, BackendKind.FrogletIl, BackendKind.FrogletNativeC];

    public string Render()
    {
        StringBuilder markdown = new();
        WriteHeader(markdown);
        WriteHowToRead(markdown);
        WriteSummary(markdown);
        WriteForeign(markdown);
        WriteOverview(markdown);
        WriteRefusals(markdown);
        WriteKernels(markdown);
        return markdown.ToString();
    }

    private void WriteHeader(StringBuilder markdown)
    {
        markdown.AppendLine($"# Froglet benchmark suite, {startedAt:yyyy-MM-dd}")
            .AppendLine()
            .AppendLine($"Every kernel below is one Froglet program run on the three Froglet tiers — the bytecode VM, the " +
                "typed IL tier and the native C backend — against a same-program C# counterpart and one or more " +
                "hand-written C counterparts. Every column that has a figure returned the same checksum as C# on " +
                "every run; a column that did not is shown without a figure, with the reason.")
            .AppendLine()
            .AppendLine("| | |")
            .AppendLine("|---|---|")
            .AppendLine($"| Date | {startedAt:yyyy-MM-dd HH:mm} (UTC{startedAt:zzz}) |")
            .AppendLine($"| Machine | {machine.Processor}, {machine.LogicalCores} logical cores, {machine.Memory} |")
            .AppendLine($"| Operating system | {machine.OperatingSystem}, {machine.Architecture} |")
            .AppendLine($"| .NET | {machine.DotNet}, {machine.BuildConfiguration} build, {machine.GarbageCollector} |")
            .AppendLine($"| C compiler | {machine.CCompiler}, `-std=c11 -O2` |")
            .Append(machine.RustCompiler is { } rust ? $"| Rust compiler | {rust} |{Environment.NewLine}" : "")
            .Append(machine.CppCompiler is { } cpp ? $"| C++ compiler | {cpp} |{Environment.NewLine}" : "")
            .AppendLine($"| Commit | {machine.Commit} |")
            .AppendLine($"| Settings | {settings.Runs} runs × ({Plural(settings.Warmups, "warm-up")} + " +
                $"{Plural(settings.Repeats, "sample")}), iteration scale {Format(settings.Scale)} |")
            .AppendLine($"| Duration | {duration.TotalMinutes:F1} min |")
            .AppendLine()
            .AppendLine("Reproduce with:")
            .AppendLine()
            .AppendLine("```bash")
            .AppendLine(commandLine)
            .AppendLine("```")
            .AppendLine();
    }

    private static void WriteHowToRead(StringBuilder markdown)
    {
        markdown.AppendLine("## How to read it")
            .AppendLine()
            .AppendLine("- **Time** is the median of the run medians; the range in parentheses is the lowest and highest " +
                "run median. Each run measures every column once in the same order, after its own warm-ups, so the " +
                "spread is what one figure would hide.")
            .AppendLine("- **vs C#** divides a column by C# run by run — both saw the same machine at the same moment — and " +
                "gives the median of those ratios with their range. **vs C** does the same against the kernel's " +
                "reference hand-written C: its optimised counterpart when it has one, otherwise its idiomatic one.")
            .AppendLine("- **Allocated** is what one pass took from the heap, measured once because it is exact: " +
                "`GC.GetAllocatedBytesForCurrentThread` for the .NET columns, the runtime's own counters in a " +
                "separately built binary for the emitted C (so the timed binary carries no counters). Hand-written C " +
                "allocates with `malloc`, which those counters never see, so it is *unmeasured*, not zero.")
            .AppendLine("- A native figure is refused outright if the counted binary ended with a live cell.")
            .AppendLine($"- The .NET columns run in one process. On the first run each one keeps warming up for at least " +
                $"{SuiteRunner.MinimumFirstWarmup.TotalMilliseconds:F0} ms, so tiered compilation has promoted the C# kernel " +
                "and the runtime's own helpers to optimised code before the first sample; a fixed handful of sub-millisecond " +
                "warm-ups would end before that and measure tier-0 code. The C binaries need no such warm-up beyond their own.")
            .AppendLine("- **Absent** columns say why: *refused* is a backend declining the kernel at compile time with " +
                "its stable code (`FLETIL…`, `FLETC…`); *failed* is a column that ran but cannot be believed.")
            .AppendLine("- Hand-written C is labelled by how it was written. *Runtime-shaped* keeps the representation " +
                "the Froglet program implies — heap records, heap strings, heap environments. *Idiomatic* is what a C " +
                "programmer writes for this program. *Optimised* is the same program after a C programmer removed " +
                "something it does not need, and is the floor. All of them use the runtime's checked arithmetic, " +
                "so overflow is reported as Froglet reports it rather than wrapped.")
            .AppendLine("- **Rust** counterparts, where a kernel has one, are idiomatic Rust — `Vec`, `HashMap`/`HashSet` " +
                "with the default hasher, `Box<dyn Trait>`, `Rc` for the shared nodes of the persistent structures — " +
                "built twice: with `-C overflow-checks=on`, so every `+`, `-` and `*` is checked as Froglet's are, and " +
                "with `=off`, where they wrap. Indexing is bounds-checked in both, as in Froglet. **C++ (STL)** is on " +
                "the collection and object kernels only: the standard library's containers, the arithmetic checked " +
                "through `__builtin_*_overflow`. Both time themselves with the same protocol as the C binaries " +
                "(warm-ups, then one sample per repeat, inside the program); their allocation is unmeasured.")
            .AppendLine("- The C# counterparts allocate where Froglet allocates — a record, a class instance, an enum " +
                "value, a string — because a struct-only C# version would be a different program. They are " +
                "otherwise idiomatic and untuned.")
            .AppendLine("- The machine was a developer machine with other work running: read the absolute times as an " +
                "order of magnitude and the ratios, with their ranges, as the result.")
            .AppendLine();
    }

    private void WriteSummary(StringBuilder markdown)
    {
        markdown.AppendLine("## Summary").AppendLine();

        markdown.AppendLine("Geometric means of the per-kernel ratios. Each row covers only the kernels that column ran, " +
                "so rows with different counts cover different programs; the second table compares the tiers on " +
                "common ground.")
            .AppendLine()
            .AppendLine("| Column | Kernels | vs C# | vs C |")
            .AppendLine("|---|---|---|---|");
        foreach ((string label, Func<KernelResult, BackendMeasurement?> select) in SummaryColumns())
            WriteGeometricRow(markdown, label, select, results);
        markdown.AppendLine();

        KernelResult[] common = results
            .Where(result => FrogletTiers.All(kind => result.Backend(kind).IsMeasured) && result.ReferenceC is not null)
            .ToArray();
        markdown.AppendLine($"### The three tiers on the kernels all of them ran ({common.Length})").AppendLine();
        if (common.Length == 0)
        {
            markdown.AppendLine("No kernel ran on all three Froglet tiers.").AppendLine();
        }
        else
        {
            markdown.AppendLine(string.Join(", ", common.Select(result => $"`{result.Kernel.Name}`")) + ".")
                .AppendLine()
                .AppendLine("| Column | vs C# | vs C |")
                .AppendLine("|---|---|---|");
            foreach ((string label, Func<KernelResult, BackendMeasurement?> select) in SummaryColumns())
                WriteGeometricRow(markdown, label, select, common, includeCount: false);
            markdown.AppendLine();
        }

        markdown.AppendLine("### Between the tiers").AppendLine()
            .AppendLine("| Ratio | Kernels | Geometric mean | Range of kernels |")
            .AppendLine("|---|---|---|---|");
        WriteTierRatio(markdown, "VM ÷ IL", BackendKind.FrogletVm, BackendKind.FrogletIl);
        WriteTierRatio(markdown, "IL ÷ native C", BackendKind.FrogletIl, BackendKind.FrogletNativeC);
        WriteTierRatio(markdown, "VM ÷ native C", BackendKind.FrogletVm, BackendKind.FrogletNativeC);
        markdown.AppendLine();

        markdown.AppendLine("### By aspect, against C#").AppendLine()
            .AppendLine("| Aspect | Kernels | Froglet VM | Froglet IL | Froglet native C | C by hand (reference) |")
            .AppendLine("|---|---|---|---|---|---|");
        foreach (string aspect in KernelCatalog.Aspects)
        {
            KernelResult[] inAspect = results.Where(result => result.Kernel.Aspect == aspect).ToArray();
            if (inAspect.Length == 0)
                continue;
            markdown.Append($"| {aspect} | {inAspect.Length} ");
            foreach (BackendKind kind in FrogletTiers)
                markdown.Append($"| {AspectCell(inAspect, result => result.Backend(kind))} ");
            markdown.AppendLine($"| {AspectCell(inAspect, result => result.ReferenceC)} |");
        }

        markdown.AppendLine()
            .AppendLine("A cell is the geometric mean over the kernels that column ran, with their count when it is not " +
                "all of them.")
            .AppendLine();
    }

    private static IEnumerable<(string Label, Func<KernelResult, BackendMeasurement?> Select)> SummaryColumns() =>
    [
        ("C#", result => result.CSharp),
        ("Froglet VM", result => result.Backend(BackendKind.FrogletVm)),
        ("Froglet IL", result => result.Backend(BackendKind.FrogletIl)),
        ("Froglet native C", result => result.Backend(BackendKind.FrogletNativeC)),
        ("C by hand, reference (optimised, else idiomatic)", result => result.ReferenceC),
        ("C by hand, idiomatic", result => BestOfStyle(result, CStyle.Idiomatic)),
        ("C by hand, runtime-shaped", result => BestOfStyle(result, CStyle.RuntimeShaped)),
        (SuiteRunner.ForeignLabel(BackendKind.RustChecked), result => result.BackendOrNull(BackendKind.RustChecked)),
        (SuiteRunner.ForeignLabel(BackendKind.RustUnchecked), result => result.BackendOrNull(BackendKind.RustUnchecked)),
        (SuiteRunner.ForeignLabel(BackendKind.CppStl), result => result.BackendOrNull(BackendKind.CppStl))
    ];

    private static BackendMeasurement? BestOfStyle(KernelResult result, CStyle style) => result.Backends
        .Where(backend => backend.Kind == BackendKind.HandWrittenC && backend.Style == style && backend.IsMeasured)
        .OrderBy(backend => backend.Median)
        .FirstOrDefault();

    private static void WriteGeometricRow(
        StringBuilder markdown,
        string label,
        Func<KernelResult, BackendMeasurement?> select,
        IReadOnlyList<KernelResult> over,
        bool includeCount = true)
    {
        List<double> againstCSharp = [];
        List<double> againstC = [];
        foreach (KernelResult result in over)
        {
            if (select(result) is not { IsMeasured: true } row)
                continue;
            if (result.CSharp.IsMeasured)
                againstCSharp.Add(Statistics.Ratio(row, result.CSharp).Central);
            if (result.ReferenceC is { } reference)
                againstC.Add(Statistics.Ratio(row, reference).Central);
        }

        string count = includeCount ? $" {againstCSharp.Count} of {over.Count} |" : "";
        markdown.AppendLine(
            $"| {label} |{count} {FormatGeometric(againstCSharp)} | {FormatGeometric(againstC)} |");
    }

    private void WriteTierRatio(StringBuilder markdown, string label, BackendKind numerator, BackendKind denominator) =>
        WriteRatio(markdown, label, result => result.BackendOrNull(numerator), result => result.BackendOrNull(denominator));

    private void WriteRatio(
        StringBuilder markdown,
        string label,
        Func<KernelResult, BackendMeasurement?> numerator,
        Func<KernelResult, BackendMeasurement?> denominator)
    {
        List<(string Kernel, double Ratio)> ratios = [];
        foreach (KernelResult result in results)
        {
            if (numerator(result) is { IsMeasured: true } top &&
                denominator(result) is { IsMeasured: true } bottom)
            {
                ratios.Add((result.Kernel.Name, Statistics.Ratio(top, bottom).Central));
            }
        }

        if (ratios.Count == 0)
        {
            markdown.AppendLine($"| {label} | 0 | — | — |");
            return;
        }

        (string Kernel, double Ratio) lowest = ratios.MinBy(entry => entry.Ratio);
        (string Kernel, double Ratio) highest = ratios.MaxBy(entry => entry.Ratio);
        markdown.AppendLine(
            $"| {label} | {ratios.Count} | **{FormatRatio(Statistics.GeometricMean(ratios.Select(entry => entry.Ratio).ToArray()))}** | " +
            $"{FormatRatio(lowest.Ratio)} (`{lowest.Kernel}`) to {FormatRatio(highest.Ratio)} (`{highest.Kernel}`) |");
    }

    private static string AspectCell(IReadOnlyList<KernelResult> inAspect, Func<KernelResult, BackendMeasurement?> select)
    {
        double[] ratios = inAspect
            .Where(result => result.CSharp.IsMeasured && select(result) is { IsMeasured: true })
            .Select(result => Statistics.Ratio(select(result)!, result.CSharp).Central)
            .ToArray();
        if (ratios.Length == 0)
            return "—";
        string value = FormatRatio(Statistics.GeometricMean(ratios));
        return ratios.Length == inAspect.Count ? value : $"{value} ({ratios.Length})";
    }

    /// <summary>
    /// Native Froglet beside Rust, with and without its overflow checks, and the C++ standard library, on the
    /// kernels that have those counterparts: the comparison with languages that pay, or can be made to pay, the
    /// same price for checked arithmetic.
    /// </summary>
    private void WriteForeign(StringBuilder markdown)
    {
        BackendKind[] foreign = [BackendKind.RustChecked, BackendKind.RustUnchecked, BackendKind.CppStl];
        KernelResult[] covered = Ordered()
            .Where(result => foreign.Any(kind => result.BackendOrNull(kind) is not null))
            .ToArray();
        if (covered.Length == 0)
            return;

        markdown.AppendLine("## Against Rust and C++").AppendLine()
            .AppendLine("Milliseconds per pass (median of the run medians) on the kernels with a Rust or C++ counterpart. " +
                "The last column divides native Froglet by Rust with overflow checks on, run by run: below 1 is " +
                "Froglet faster.")
            .AppendLine()
            .AppendLine("| Kernel | Froglet native C | Rust, checks on | Rust, checks off | C++ (STL) | C by hand (reference) | " +
                "Native ÷ Rust on |")
            .AppendLine("|---|---|---|---|---|---|---|");
        foreach (KernelResult result in covered)
        {
            BackendMeasurement native = result.Backend(BackendKind.FrogletNativeC);
            BackendMeasurement? rustChecked = result.BackendOrNull(BackendKind.RustChecked);
            markdown.Append($"| [`{result.Kernel.Name}`](#{Anchor(result.Kernel.Name)}) | {TimeCell(native)}");
            foreach (BackendKind kind in foreign)
                markdown.Append($" | {TimeCell(result.BackendOrNull(kind))}");
            markdown.Append($" | {TimeCell(result.ReferenceC)} | ")
                .Append(native.IsMeasured && rustChecked is { IsMeasured: true }
                    ? FormatRatioRange(Statistics.Ratio(native, rustChecked))
                    : "—")
                .AppendLine(" |");
        }

        markdown.AppendLine()
            .AppendLine("| Ratio | Kernels | Geometric mean | Range of kernels |")
            .AppendLine("|---|---|---|---|");
        Func<KernelResult, BackendMeasurement?> nativeC = result => result.BackendOrNull(BackendKind.FrogletNativeC);
        Func<KernelResult, BackendMeasurement?> rustOn = result => result.BackendOrNull(BackendKind.RustChecked);
        Func<KernelResult, BackendMeasurement?> rustOff = result => result.BackendOrNull(BackendKind.RustUnchecked);
        Func<KernelResult, BackendMeasurement?> cpp = result => result.BackendOrNull(BackendKind.CppStl);
        Func<KernelResult, BackendMeasurement?> referenceC = result => result.ReferenceC;
        WriteRatio(markdown, "Froglet native C ÷ Rust, checks on", nativeC, rustOn);
        WriteRatio(markdown, "Froglet native C ÷ Rust, checks off", nativeC, rustOff);
        WriteRatio(markdown, "Rust, checks on ÷ Rust, checks off (what Rust's checks cost)", rustOn, rustOff);
        WriteRatio(markdown, "Rust, checks on ÷ C by hand (reference)", rustOn, referenceC);
        WriteRatio(markdown, "Froglet native C ÷ C by hand (reference)", nativeC, referenceC);
        WriteRatio(markdown, "Froglet native C ÷ C++ (STL)", nativeC, cpp);
        WriteRatio(markdown, "C++ (STL) ÷ Rust, checks on", cpp, rustOn);
        markdown.AppendLine()
            .AppendLine("Each row covers the kernels where both of its columns have a figure, so rows with different " +
                "counts cover different programs.")
            .AppendLine();
    }

    private static string TimeCell(BackendMeasurement? row) => row switch
    {
        null => "—",
        { IsMeasured: true } => FormatTime(row.Median),
        _ => AbsentShort(row)
    };

    private void WriteOverview(StringBuilder markdown)
    {
        markdown.AppendLine("## Every kernel at a glance").AppendLine()
            .AppendLine("Ratios against C#; C# itself in milliseconds. A code is a refusal, with its message under " +
                "[Refusals](#refusals).")
            .AppendLine()
            .AppendLine("| Kernel | Aspect | C# | Froglet VM | Froglet IL | Froglet native C | C by hand (reference) |")
            .AppendLine("|---|---|---|---|---|---|---|");
        foreach (KernelResult result in Ordered())
        {
            BackendMeasurement csharp = result.CSharp;
            markdown.Append($"| [`{result.Kernel.Name}`](#{Anchor(result.Kernel.Name)}) | {result.Kernel.Aspect} | ")
                .Append(csharp.IsMeasured ? $"{FormatTime(csharp.Median)} ms" : AbsentShort(csharp));
            foreach (BackendKind kind in FrogletTiers)
                markdown.Append(" | ").Append(OverviewCell(result, result.Backend(kind)));
            markdown.Append(" | ").Append(result.ReferenceC is { } reference ? OverviewCell(result, reference) : "—")
                .AppendLine(" |");
        }

        markdown.AppendLine();
    }

    private static string OverviewCell(KernelResult result, BackendMeasurement row) =>
        row.IsMeasured && result.CSharp.IsMeasured
            ? FormatRatio(Statistics.Ratio(row, result.CSharp).Central)
            : AbsentShort(row);

    private void WriteRefusals(StringBuilder markdown)
    {
        markdown.AppendLine("## Refusals").AppendLine()
            .AppendLine("What each backend declined, in its own words. This list is the coverage gap of each tier, " +
                "kernel by kernel; the VM and C# run everything.")
            .AppendLine();

        BackendMeasurement[] refused = results
            .SelectMany(result => result.Backends)
            .Where(backend => backend.State == MeasurementState.Refused)
            .ToArray();
        if (refused.Length == 0)
        {
            markdown.AppendLine("Nothing was refused.").AppendLine();
        }
        else
        {
            markdown.AppendLine("| Kernel | Column | Code | Reason |").AppendLine("|---|---|---|---|");
            foreach (KernelResult result in Ordered())
            {
                foreach (BackendMeasurement backend in result.Backends.Where(b => b.State == MeasurementState.Refused))
                {
                    markdown.AppendLine(
                        $"| `{result.Kernel.Name}` | {backend.Runtime} | `{backend.Code}` | {Escape(backend.Reason!)} |");
                }
            }

            markdown.AppendLine()
                .AppendLine("By code:")
                .AppendLine();
            foreach (IGrouping<string, (string Code, string Runtime, string Kernel)> group in results
                         .SelectMany(result => result.Backends
                             .Where(backend => backend.State == MeasurementState.Refused)
                             .Select(backend => (Code: backend.Code!, backend.Runtime, Kernel: result.Kernel.Name)))
                         .GroupBy(entry => $"{entry.Runtime}: `{entry.Code}`")
                         .OrderBy(group => group.Key, StringComparer.Ordinal))
            {
                markdown.AppendLine(
                    $"- {group.Key} — {group.Count()}: {string.Join(", ", group.Select(entry => $"`{entry.Kernel}`"))}");
            }

            markdown.AppendLine();
        }

        BackendMeasurement[] failed = results
            .SelectMany(result => result.Backends)
            .Where(backend => backend.State is MeasurementState.Failed or MeasurementState.Unavailable)
            .ToArray();
        markdown.AppendLine("### Failures").AppendLine();
        if (failed.Length == 0)
        {
            markdown.AppendLine("None: every column that compiled ran, agreed with C# on every run, and the emitted C left " +
                "no live cell.").AppendLine();
            return;
        }

        markdown.AppendLine("| Kernel | Column | Code | Reason |").AppendLine("|---|---|---|---|");
        foreach (KernelResult result in Ordered())
        {
            foreach (BackendMeasurement backend in result.Backends.Where(b =>
                         b.State is MeasurementState.Failed or MeasurementState.Unavailable))
            {
                markdown.AppendLine(
                    $"| `{result.Kernel.Name}` | {backend.Runtime} | `{backend.Code ?? "—"}` | {Escape(backend.Reason!)} |");
            }
        }

        markdown.AppendLine();
    }

    private void WriteKernels(StringBuilder markdown)
    {
        markdown.AppendLine("## Kernels").AppendLine();
        foreach (string aspect in KernelCatalog.Aspects)
        {
            KernelResult[] inAspect = Ordered().Where(result => result.Kernel.Aspect == aspect).ToArray();
            if (inAspect.Length == 0)
                continue;
            markdown.AppendLine($"### {aspect}").AppendLine();
            foreach (KernelResult result in inAspect)
                WriteKernel(markdown, result);
        }
    }

    private void WriteKernel(StringBuilder markdown, KernelResult result)
    {
        SuiteKernel kernel = result.Kernel;
        markdown.AppendLine($"#### {kernel.Name}").AppendLine()
            .AppendLine(kernel.Description)
            .AppendLine()
            .AppendLine($"[Froglet source]({Link(kernel.FrogletLocation)}) · {FormatBytes(result.Iterations)} iterations · checksum " +
                $"`{(result.Checksum is { } checksum ? kernel.FormatChecksum(checksum) : "none: C# did not run")}`")
            .AppendLine()
            .AppendLine($"| Column | Time, ms ({settings.Runs} runs) | vs C# | vs C | Allocated / pass | Bytes / iteration |")
            .AppendLine("|---|---|---|---|---|---|");

        BackendMeasurement? referenceC = result.ReferenceC;
        foreach (BackendMeasurement row in result.Backends)
        {
            string label = row.Kind == BackendKind.HandWrittenC &&
                           !row.Runtime.EndsWith(StyleName(row.Style!.Value), StringComparison.Ordinal)
                ? $"{row.Runtime} *({StyleName(row.Style!.Value)})*"
                : row.Runtime;
            if (!row.IsMeasured)
            {
                markdown.AppendLine($"| {label} | {AbsentLong(row)} | | | | |");
                continue;
            }

            string time = $"{FormatTime(row.Median)} ({FormatTime(row.LowestRunMedian)}–{FormatTime(row.HighestRunMedian)})";
            string againstCSharp = result.CSharp.IsMeasured ? FormatRatioRange(Statistics.Ratio(row, result.CSharp)) : "—";
            string againstC = referenceC is not null ? FormatRatioRange(Statistics.Ratio(row, referenceC)) : "—";
            string allocated = row.AllocatedBytes is long bytes ? $"{FormatBytes(bytes)} B" : "unmeasured";
            string perIteration = row.AllocatedBytes is long total
                ? FormatPerIteration(total / (double)result.Iterations)
                : "—";
            markdown.AppendLine($"| {label} | {time} | {againstCSharp} | {againstC} | {allocated} | {perIteration} |");
        }

        markdown.AppendLine()
            .AppendLine($"- **C#**: {kernel.CSharpDescription}");
        foreach (HandWrittenC counterpart in kernel.HandWritten)
        {
            string style = counterpart.Label.EndsWith(StyleName(counterpart.Style), StringComparison.Ordinal)
                ? ""
                : $" ({StyleName(counterpart.Style)})";
            markdown.AppendLine($"- **{counterpart.Label}**{style}: {counterpart.Description}");
        }

        if (kernel.Rust is { } rustSource)
            markdown.AppendLine($"- **Rust** (checks on and off): {ForeignToolchain.SourceDescription(rustSource)}");
        if (kernel.Cpp is { } cppSource)
            markdown.AppendLine($"- **C++ (STL)**: {ForeignToolchain.SourceDescription(cppSource)}");

        if (result.Backend(BackendKind.FrogletVm) is { IsMeasured: true, Instructions: long instructions } vm &&
            instructions > 0)
        {
            markdown.AppendLine(
                $"- **Froglet VM**: {FormatBytes(instructions)} bytecode instructions per pass, " +
                $"{vm.Median * 1_000_000.0 / instructions:F2} ns each.");
        }

        BackendMeasurement vmRow = result.Backend(BackendKind.FrogletVm);
        BackendMeasurement ilRow = result.Backend(BackendKind.FrogletIl);
        BackendMeasurement nativeRow = result.Backend(BackendKind.FrogletNativeC);
        List<string> tiers = [];
        if (vmRow.IsMeasured && ilRow.IsMeasured)
            tiers.Add($"the VM takes {FormatRatio(Statistics.Ratio(vmRow, ilRow).Central)} the IL tier's time");
        if (ilRow.IsMeasured && nativeRow.IsMeasured)
            tiers.Add($"the IL tier {FormatRatio(Statistics.Ratio(ilRow, nativeRow).Central)} native C's");
        if (tiers.Count > 0)
            markdown.AppendLine($"- **Between the tiers**: {string.Join("; ", tiers)}.");

        if (result.Backend(BackendKind.FrogletNativeC) is { IsMeasured: true } native &&
            ((native.ReusedCells ?? 0) > 0 || (native.Blocks ?? 0) > 0))
        {
            long reused = native.ReusedCells ?? 0, blocks = native.Blocks ?? 0;
            markdown.AppendLine(
                $"- **Froglet native C**: {FormatBytes(blocks)} {(blocks == 1 ? "block" : "blocks")} taken from the allocator " +
                $"and {FormatBytes(reused)} {(reused == 1 ? "cell" : "cells")} reused from the pool per pass.");
        }

        markdown.AppendLine();
    }

    private IEnumerable<KernelResult> Ordered() => KernelCatalog.Aspects
        .SelectMany(aspect => results.Where(result => result.Kernel.Aspect == aspect));

    private string Link(string repositoryPath)
    {
        if (repositoryRoot is null)
            return repositoryPath;
        string relative = Path.GetRelativePath(reportDirectory, Path.Combine(repositoryRoot, repositoryPath));
        return relative.Replace(Path.DirectorySeparatorChar, '/');
    }

    private static string Anchor(string name) => name.ToLowerInvariant();

    private static string StyleName(CStyle style) => style switch
    {
        CStyle.RuntimeShaped => "runtime-shaped",
        CStyle.Idiomatic => "idiomatic",
        _ => "optimised"
    };

    private static string AbsentShort(BackendMeasurement row) => row.State switch
    {
        MeasurementState.Refused => $"`{row.Code}`",
        MeasurementState.Failed => $"**failed** `{row.Code}`",
        MeasurementState.Unavailable => "unavailable",
        _ => "—"
    };

    private static string AbsentLong(BackendMeasurement row) => row.State switch
    {
        MeasurementState.Refused => $"absent — refused `{row.Code}`: {Escape(Shorten(row.Reason!))}",
        MeasurementState.Failed => $"**absent — failed `{row.Code}`**: {Escape(Shorten(row.Reason!))}",
        MeasurementState.Unavailable => $"absent — {Escape(row.Reason!)}",
        _ => "absent"
    };

    private static string Shorten(string reason) => reason.Length <= 160 ? reason : reason[..157] + "…";

    private static string Escape(string text) => text.Replace("|", "\\|").ReplaceLineEndings(" ");

    private static string FormatGeometric(IReadOnlyList<double> ratios) =>
        ratios.Count == 0 ? "—" : $"**{FormatRatio(Statistics.GeometricMean(ratios))}**";

    private static string FormatRatioRange((double Central, double Low, double High) ratio) =>
        $"{FormatRatio(ratio.Central)} ({FormatRatio(ratio.Low)}–{FormatRatio(ratio.High)})";

    internal static string FormatRatio(double ratio) => ratio switch
    {
        >= 100 => $"{ratio.ToString("F0", Invariant)}x",
        >= 10 => $"{ratio.ToString("F1", Invariant)}x",
        >= 0.1 => $"{ratio.ToString("F2", Invariant)}x",
        _ => $"{ratio.ToString("F3", Invariant)}x"
    };

    internal static string FormatTime(double milliseconds) => milliseconds switch
    {
        >= 100 => milliseconds.ToString("F1", Invariant),
        >= 1 => milliseconds.ToString("F2", Invariant),
        _ => milliseconds.ToString("F3", Invariant)
    };

    private static string FormatBytes(long bytes) => bytes.ToString("N0", Invariant).Replace(',', ' ');

    private static string FormatPerIteration(double bytes) => bytes switch
    {
        0 => "0",
        >= 10 => bytes.ToString("F0", Invariant),
        _ => bytes.ToString("F2", Invariant)
    };

    private static string Format(double value) => value.ToString("0.###", Invariant);

    private static string Plural(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count} {noun}s";
}
