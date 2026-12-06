namespace FrogletBenchmarks;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        try
        {
            if (args.Length > 0 && args[0] == "structures")
                return Structures.StructureBenchmark.Run(args);
            if (args.Length > 0 && args[0] == "workers")
                return Workers.WorkerSpeedupBenchmark.Run(args);
            if (args.Length > 0 && args[0] == "native-threads")
                return Workers.NativeThreadsBenchmark.Run(args);
            if (args.Length > 0 && args[0] == "memory")
                return Memory.MemoryBenchmark.Run(args);
            if (args.Length > 0 && args[0] == "compile-times")
                return CompileTimes.CompileTimesCommand.Run(args);
            if (args.Length > 0 && args[0] == "selfhost-phases")
                return CompileTimes.SelfHostPhasesCommand.Run(args);
            if (args.Length > 0 && args[0] == "serialization")
                return Serialization.SerializationBenchmark.Run(args);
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
