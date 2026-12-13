namespace FrogletBenchmarks.Suite;

/// <summary>Which column of a kernel's table a measurement belongs to.</summary>
internal enum BackendKind
{
    CSharp,
    FrogletVm,
    FrogletIl,
    FrogletNativeC,
    HandWrittenC,

    /// <summary>The Rust counterpart built with <c>-C overflow-checks=on</c>: checked arithmetic, as Froglet's.</summary>
    RustChecked,

    /// <summary>The same Rust built with <c>-C overflow-checks=off</c>: wrapping arithmetic.</summary>
    RustUnchecked,

    /// <summary>The C++ counterpart on the standard library's containers.</summary>
    CppStl
}

/// <summary>What became of one backend on one kernel.</summary>
internal enum MeasurementState
{
    /// <summary>It ran, agreed with C# on every run, and has a figure.</summary>
    Measured,

    /// <summary>
    /// The backend declined the kernel at compile time with a stable code (FLETIL…, FLETC…). Expected, and
    /// itself a result: the list of refusals is what the backend does not cover yet.
    /// </summary>
    Refused,

    /// <summary>
    /// It compiled but did not produce a figure the suite can stand behind: it threw, disagreed with C#, or
    /// (natively) left a live cell. Never expected, and the suite exits non-zero when one occurs.
    /// </summary>
    Failed,

    /// <summary>The machine cannot run it at all — no C compiler, no rustc, no C++ compiler.</summary>
    Unavailable
}

/// <summary>One backend's measurements on one kernel, across every run.</summary>
internal sealed class BackendMeasurement(string runtime, BackendKind kind, CStyle? style = null)
{
    public string Runtime { get; } = runtime;

    public BackendKind Kind { get; } = kind;

    /// <summary>For a hand-written C counterpart, how it was written.</summary>
    public CStyle? Style { get; } = style;

    public MeasurementState State { get; private set; } = MeasurementState.Measured;

    /// <summary>The refusal or failure code, such as <c>FLETC1501</c>.</summary>
    public string? Code { get; private set; }

    /// <summary>The refusal or failure, in the words of whoever reported it.</summary>
    public string? Reason { get; private set; }

    /// <summary>The samples of each run, in milliseconds; one list per run.</summary>
    public List<IReadOnlyList<double>> Runs { get; } = [];

    /// <summary>Bytes allocated by one pass, or null when this column's allocation is not measured.</summary>
    public long? AllocatedBytes { get; set; }

    /// <summary>The checksum the backend produced (on its last successful run).</summary>
    public long? Checksum { get; set; }

    /// <summary>Bytecode instructions per pass, for the VM.</summary>
    public long? Instructions { get; set; }

    /// <summary>Cells the native pool handed back instead of allocating, for the emitted C.</summary>
    public long? ReusedCells { get; set; }

    /// <summary>Native C: blocks the counted pass took from the allocator, pool reuse apart.</summary>
    public long? Blocks { get; set; }

    /// <summary>Reference counts raised, dropped, and cells born in the counted run: what a profile of the kernel weighs.</summary>
    public long? Retains { get; set; }

    public long? Releases { get; set; }

    public long? Born { get; set; }

    public bool IsMeasured => State == MeasurementState.Measured && Runs.Count > 0;

    /// <summary>The median of each run's samples.</summary>
    public IReadOnlyList<double> RunMedians => Runs.Select(Statistics.Median).ToArray();

    /// <summary>The central figure: the median of the run medians.</summary>
    public double Median => Statistics.Median(RunMedians);

    public double LowestRunMedian => RunMedians.Min();

    public double HighestRunMedian => RunMedians.Max();

    public void Refuse(string code, string reason)
    {
        State = MeasurementState.Refused;
        Code = code;
        Reason = reason;
    }

    public void Fail(string code, string reason)
    {
        State = MeasurementState.Failed;
        Code = code;
        Reason = reason;
    }

    public void MarkUnavailable(string reason)
    {
        State = MeasurementState.Unavailable;
        Reason = reason;
    }
}

/// <summary>One kernel's results: every backend, and the checksum they agreed on.</summary>
internal sealed record KernelResult(
    SuiteKernel Kernel,
    int Iterations,
    IReadOnlyList<BackendMeasurement> Backends,
    long? Checksum)
{
    public BackendMeasurement CSharp => Backends.Single(backend => backend.Kind == BackendKind.CSharp);

    public BackendMeasurement Backend(BackendKind kind) => Backends.First(backend => backend.Kind == kind);

    /// <summary>The column of this kind, or null for a kind this kernel has no counterpart in.</summary>
    public BackendMeasurement? BackendOrNull(BackendKind kind) => Backends.FirstOrDefault(backend => backend.Kind == kind);

    /// <summary>The measured hand-written C row that "vs C" is computed against, if any.</summary>
    public BackendMeasurement? ReferenceC => Kernel.ReferenceC is { } reference
        ? Backends.FirstOrDefault(backend =>
            backend.Kind == BackendKind.HandWrittenC && backend.Runtime == reference.Label && backend.IsMeasured)
        : null;

    public bool HasFailure => Backends.Any(backend => backend.State == MeasurementState.Failed);
}

/// <summary>Medians, ratios and geometric means, defined once.</summary>
internal static class Statistics
{
    public static double Median(IReadOnlyList<double> values)
    {
        if (values.Count == 0)
            return double.NaN;
        double[] ordered = values.Order().ToArray();
        int middle = ordered.Length / 2;
        return ordered.Length % 2 == 0 ? (ordered[middle - 1] + ordered[middle]) / 2.0 : ordered[middle];
    }

    /// <summary>
    /// A row against a baseline, run by run: run <c>r</c> of the row is divided by run <c>r</c> of the baseline,
    /// because both were measured in the same pass over the machine and drift together. The central ratio is
    /// the median of those, and the range is their spread.
    /// </summary>
    public static (double Central, double Low, double High) Ratio(BackendMeasurement row, BackendMeasurement baseline)
    {
        IReadOnlyList<double> rows = row.RunMedians;
        IReadOnlyList<double> baselines = baseline.RunMedians;
        int count = Math.Min(rows.Count, baselines.Count);
        double[] ratios = Enumerable.Range(0, count).Select(index => rows[index] / baselines[index]).ToArray();
        return (Median(ratios), ratios.Min(), ratios.Max());
    }

    public static double GeometricMean(IReadOnlyList<double> values) =>
        values.Count == 0 ? double.NaN : Math.Exp(values.Average(Math.Log));
}
