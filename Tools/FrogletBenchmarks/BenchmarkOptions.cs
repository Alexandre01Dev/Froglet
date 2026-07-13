using System.Globalization;

namespace FrogletBenchmarks;

public sealed record BenchmarkOptions(
    int Iterations,
    int WarmupCount,
    int RepeatCount,
    string? PythonExecutable)
{
    public const string Usage =
        "Usage: dotnet run -c Release --project Tools/FrogletBenchmarks -- " +
        "[--iterations N] [--warmups N] [--repeats N] [--python PATH]";

    public static BenchmarkOptions Parse(string[] args)
    {
        int iterations = 250_000;
        int warmups = 3;
        int repeats = 7;
        string? python = Environment.GetEnvironmentVariable("FROGLET_PYTHON");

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
                default:
                    throw new ArgumentException($"Unknown option '{argument}'.");
            }
        }

        return new BenchmarkOptions(iterations, warmups, repeats, python);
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
