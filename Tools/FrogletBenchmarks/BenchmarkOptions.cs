using System.Globalization;

namespace FrogletBenchmarks;

/// <summary>Which workload to measure. They answer different questions and are never merged into one table.</summary>
public enum BenchmarkKernel
{
    /// <summary>Integer arithmetic in a loop. Allocates nothing, so it says nothing about the collector.</summary>
    Integer,

    /// <summary>Records, copy-with updates and a list per iteration: the shape of a frame that allocates.</summary>
    Allocation,

    /// <summary>
    /// Records and copy-with updates, with no list. The only kernel the native C backend can also run, so
    /// it is the one that compares all four runtimes on the same program rather than on similar ones.
    /// </summary>
    Record,

    /// <summary>
    /// State carried around a loop and updated with `with` on every iteration, with branches. The shape of
    /// any simulation step written inline, and the one where a record is alive across the back edge.
    /// </summary>
    State,

    /// <summary>
    /// `state = step(state)`: the same state, updated by a function. The game-loop shape, where a record
    /// crosses a call boundary both ways on every iteration.
    /// </summary>
    Step,

    /// <summary>A List&lt;Int&gt; built with add, rewritten through its indices, then iterated.</summary>
    List,

    /// <summary>
    /// A List of records updated in place through an index, many times over: the array of structs a vertex
    /// or particle buffer is.
    /// </summary>
    Particles
}

/// <param name="SuiteKernels">
/// The kernels to run through the suite runner, or null for the single-kernel comparison of
/// <see cref="Kernel"/>. Set by <c>--kernel all</c>, by a comma-separated list, or by any kernel that is
/// only in the suite.
/// </param>
/// <param name="IterationsSpecified">Whether <c>--iterations</c> was given, which overrides the suite's own counts.</param>
/// <param name="Runs">How many times the suite repeats the whole comparison.</param>
/// <param name="Scale">Multiplies every suite kernel's iteration count.</param>
/// <param name="ReportPath">Where the suite writes its Markdown report.</param>
/// <param name="Rustc">The rustc for the suite's Rust columns, or null to look for one.</param>
/// <param name="CppCompiler">The C++ compiler for the suite's C++ column, or null to look for one.</param>
/// <param name="Columns">The suite's columns to run beside C#, or null for all of them.</param>
public sealed record BenchmarkOptions(
    int Iterations,
    int WarmupCount,
    int RepeatCount,
    string? PythonExecutable,
    BenchmarkKernel Kernel = BenchmarkKernel.Integer,
    string? CCompiler = null,
    IReadOnlyList<string>? SuiteKernels = null,
    bool IterationsSpecified = false,
    int Runs = 3,
    double Scale = 1.0,
    string? ReportPath = null,
    string? Rustc = null,
    string? CppCompiler = null,
    IReadOnlySet<string>? Columns = null)
{
    public const string Usage =
        "Usage: dotnet run -c Release --project Tools/FrogletBenchmarks -- " +
        "[--kernel integer|allocation|record|state|step|list|particles|all|NAME[,NAME...]] " +
        "[--iterations N] [--warmups N] [--repeats N] [--runs N] [--scale X] [--report PATH] " +
        "[--python PATH] [--cc PATH] [--rustc PATH] [--cxx PATH] [--columns vm,il,c,hand,rust,cpp]";

    /// <summary>The kernels with a single-kernel table of their own, which the README's figures come from.</summary>
    private static readonly Dictionary<string, BenchmarkKernel> SingleKernels = new(StringComparer.Ordinal)
    {
        ["integer"] = BenchmarkKernel.Integer,
        ["allocation"] = BenchmarkKernel.Allocation,
        ["record"] = BenchmarkKernel.Record,
        ["state"] = BenchmarkKernel.State,
        ["step"] = BenchmarkKernel.Step,
        ["list"] = BenchmarkKernel.List,
        ["particles"] = BenchmarkKernel.Particles
    };

    public static BenchmarkOptions Parse(string[] args)
    {
        int iterations = 250_000;
        bool iterationsSpecified = false;
        int warmups = 3;
        int repeats = 7;
        int runs = 3;
        double scale = 1.0;
        string? report = null;
        string? python = Environment.GetEnvironmentVariable("FROGLET_PYTHON");
        BenchmarkKernel kernel = BenchmarkKernel.Integer;
        IReadOnlyList<string>? suiteKernels = null;
        string? compiler = Environment.GetEnvironmentVariable("FROGLET_CC");
        string? rustc = Environment.GetEnvironmentVariable("FROGLET_RUSTC");
        string? cxx = Environment.GetEnvironmentVariable("FROGLET_CXX");
        HashSet<string>? columns = null;

        for (int index = 0; index < args.Length; index++)
        {
            string argument = args[index];
            if (argument is "--help" or "-h")
                throw new ArgumentException(Usage);
            if (index + 1 >= args.Length)
                throw new ArgumentException($"Missing value after '{argument}'.");

            string value = args[++index];
            switch (argument)
            {
                case "--iterations":
                    iterations = ParsePositive(value, argument);
                    iterationsSpecified = true;
                    break;
                case "--warmups":
                    warmups = ParseNonNegative(value, argument);
                    break;
                case "--repeats":
                    repeats = ParsePositive(value, argument);
                    break;
                case "--runs":
                    runs = ParsePositive(value, argument);
                    break;
                case "--scale":
                    if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out scale) ||
                        !(scale > 0))
                    {
                        throw new ArgumentException("'--scale' expects a positive number.");
                    }
                    break;
                case "--report":
                    report = value;
                    break;
                case "--python":
                    python = value;
                    break;
                case "--cc":
                    compiler = value;
                    break;
                case "--rustc":
                    rustc = value;
                    break;
                case "--cxx":
                    cxx = value;
                    break;
                case "--columns":
                    columns = value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .ToHashSet(StringComparer.Ordinal);
                    if (columns.Except(["vm", "il", "c", "hand", "rust", "cpp"]).FirstOrDefault() is { } unknown)
                        throw new ArgumentException($"Unknown column '{unknown}' after '--columns'.");
                    break;
                case "--kernel":
                    if (SingleKernels.TryGetValue(value, out BenchmarkKernel single))
                    {
                        kernel = single;
                        suiteKernels = null;
                    }
                    else
                    {
                        suiteKernels = ParseSuiteKernels(value);
                    }
                    break;
                default:
                    throw new ArgumentException($"Unknown option '{argument}'.");
            }
        }

        return new BenchmarkOptions(
            iterations, warmups, repeats, python, kernel, compiler, suiteKernels, iterationsSpecified, runs, scale,
            report, rustc, cxx, columns);
    }

    private static string[] ParseSuiteKernels(string value)
    {
        if (value == "all")
            return Suite.KernelCatalog.All.Select(kernel => kernel.Name).ToArray();

        string[] names = value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (string name in names)
        {
            if (Suite.KernelCatalog.Find(name) is null)
            {
                throw new ArgumentException(
                    $"'--kernel' found '{name}', which is not a kernel. Known kernels: all, " +
                    string.Join(", ", Suite.KernelCatalog.All.Select(kernel => kernel.Name)) + ".");
            }
        }

        return names;
    }

    private static int ParsePositive(string value, string option)
    {
        int result = ParseNonNegative(value, option);
        return result > 0
            ? result
            : throw new ArgumentException($"'{option}' must be greater than zero.");
    }

    private static int ParseNonNegative(string value, string option)
    {
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int result) || result < 0)
            throw new ArgumentException($"'{option}' expects a non-negative integer.");
        return result;
    }
}
