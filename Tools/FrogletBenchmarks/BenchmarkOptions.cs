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

public sealed record BenchmarkOptions(
    int Iterations,
    int WarmupCount,
    int RepeatCount,
    string? PythonExecutable,
    BenchmarkKernel Kernel = BenchmarkKernel.Integer,
    string? CCompiler = null)
{
    public const string Usage =
        "Usage: dotnet run -c Release --project Tools/FrogletBenchmarks -- " +
        "[--iterations N] [--warmups N] [--repeats N] [--python PATH] " +
        "[--kernel integer|allocation|record|state|step|list|particles] [--cc PATH]";

    public static BenchmarkOptions Parse(string[] args)
    {
        int iterations = 250_000;
        int warmups = 3;
        int repeats = 7;
        string? python = Environment.GetEnvironmentVariable("FROGLET_PYTHON");
        BenchmarkKernel kernel = BenchmarkKernel.Integer;
        string? compiler = Environment.GetEnvironmentVariable("FROGLET_CC");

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
                    break;
                case "--warmups":
                    warmups = ParseNonNegative(value, argument);
                    break;
                case "--repeats":
                    repeats = ParsePositive(value, argument);
                    break;
                case "--python":
                    python = value;
                    break;
                case "--cc":
                    compiler = value;
                    break;
                case "--kernel":
                    kernel = value switch
                    {
                        "integer" => BenchmarkKernel.Integer,
                        "allocation" => BenchmarkKernel.Allocation,
                        "record" => BenchmarkKernel.Record,
                        "state" => BenchmarkKernel.State,
                        "step" => BenchmarkKernel.Step,
                        "list" => BenchmarkKernel.List,
                        "particles" => BenchmarkKernel.Particles,
                        _ => throw new ArgumentException(
                            "'--kernel' expects 'integer', 'allocation', 'record', 'state', 'step', 'list' or " +
                            "'particles', " +
                            $"found '{value}'.")
                    };
                    break;
                default:
                    throw new ArgumentException($"Unknown option '{argument}'.");
            }
        }

        return new BenchmarkOptions(iterations, warmups, repeats, python, kernel, compiler);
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
