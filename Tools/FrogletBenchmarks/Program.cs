namespace FrogletBenchmarks;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        try
        {
            BenchmarkOptions options = BenchmarkOptions.Parse(args);
            if (options.SuiteKernels is { } suiteKernels)
                return Suite.SuiteCommand.Run(options, suiteKernels, args);
            return await new RuntimeComparisonBenchmark(options).RunAsync();
        }
        catch (ArgumentException exception)
        {
            Console.Error.WriteLine(exception.Message);
            Console.Error.WriteLine(BenchmarkOptions.Usage);
            return 2;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            return 1;
        }
    }
}
