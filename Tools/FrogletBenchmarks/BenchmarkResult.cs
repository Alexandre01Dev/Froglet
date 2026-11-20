namespace FrogletBenchmarks;

public sealed record BenchmarkResult(
    string Runtime,
    long Checksum,
    IReadOnlyList<double> ElapsedMilliseconds,
    long? ExecutedInstructions = null,
    long? AllocatedBytes = null)
{
    public double Minimum => ElapsedMilliseconds.Min();

    public double Median
    {
        get
        {
            double[] ordered = ElapsedMilliseconds.Order().ToArray();
            int middle = ordered.Length / 2;
            return ordered.Length % 2 == 0
                ? (ordered[middle - 1] + ordered[middle]) / 2.0
                : ordered[middle];
        }
    }
}
