using System.Diagnostics;
using System.Globalization;
using System.Text;
using Froglet.Bytecode;
using Froglet.Bytecode.Serialization;
using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;
using Xunit.Abstractions;

namespace Froglet.Tests.FletVm;

/// <summary>
/// The C# side of Tools/FletVm/bench (README there). Does nothing unless an environment variable names a folder:
/// <list type="bullet">
/// <item>FLETVM_BENCH_DIR: every <c>name.flet</c> of the folder is compiled and written as <c>name.fletbc</c>, its
/// output as <c>name.expected</c>, and the C# machine runs it FLETVM_BENCH_WARMUPS times (default 2), then
/// FLETVM_BENCH_REPEATS times (default 5), timing <see cref="FletVirtualMachine.Execute()"/> alone; the times go to
/// <c>name.csvm.txt</c>, one number of milliseconds a line. Run it in Release.</item>
/// <item>FLETVM_CORPUS_DIR: every corpus program is written as <c>id.fletbc</c> with the output the C# machine gives
/// as <c>id.expected</c> (FletVmParityTests' form), for run.sh's parity of the native FletVm.</item>
/// </list>
/// </summary>
[Trait("Category", "FletVmBench")]
public sealed class FletVmSpeedBenchTests(ITestOutputHelper log)
{
    [Fact]
    public void TimesTheCSharpMachineOnEveryBenchProgram()
    {
        string? folder = Environment.GetEnvironmentVariable("FLETVM_BENCH_DIR");
        if (string.IsNullOrEmpty(folder))
        {
            log.WriteLine("FLETVM_BENCH_DIR is not set: nothing timed.");
            return;
        }
        int warmups = ReadCount("FLETVM_BENCH_WARMUPS", 2);
        int repeats = ReadCount("FLETVM_BENCH_REPEATS", 5);
        foreach (string file in Directory.GetFiles(folder, "*.flet").Order(StringComparer.Ordinal))
        {
            StringWriter output = new();
            FletHost host = CreateHost(output);
            FletCompilationResult compilation = FletCompilation.Create(File.ReadAllText(file, Encoding.UTF8), file).Compile(host);
            Assert.True(compilation.IsSuccess, file + ": " + string.Join(Environment.NewLine, compilation.Diagnostics));
            BytecodeModule module = compilation.Module!;
            File.WriteAllBytes(Path.ChangeExtension(file, ".fletbc"),
                FletBytecodeFile.Write(module, host, new FletBytecodeWriteOptions { SourceRoot = Path.GetDirectoryName(file) }));

            using FletVirtualMachine machine = new(module, host);
            List<double> times = [];
            for (int run = 0; run < warmups + repeats; run++)
            {
                output.GetStringBuilder().Clear();
                long start = Stopwatch.GetTimestamp();
                FletExecutionResult result = machine.Execute(Unbounded);
                double milliseconds = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                Assert.True(result.Error is null, file + ": " + result.Error?.Code + " " + result.Error?.Message);
                if (run >= warmups)
                    times.Add(milliseconds);
            }
            File.WriteAllText(Path.ChangeExtension(file, ".expected"), output.ToString().ReplaceLineEndings("\n"));
            File.WriteAllLines(Path.ChangeExtension(file, ".csvm.txt"),
                times.Select(time => time.ToString("F3", CultureInfo.InvariantCulture)));
            times.Sort();
            log.WriteLine($"{Path.GetFileNameWithoutExtension(file),-16} C# VM median {times[times.Count / 2],9:F1} ms");
        }
    }

    [Fact]
    public void WritesTheCorpusForTheNativeParity()
    {
        string? folder = Environment.GetEnvironmentVariable("FLETVM_CORPUS_DIR");
        if (string.IsNullOrEmpty(folder))
        {
            log.WriteLine("FLETVM_CORPUS_DIR is not set: nothing written.");
            return;
        }
        Directory.CreateDirectory(folder);
        int written = 0;
        foreach ((string id, string path, _, _) in CorpusTests.Programs())
        {
            (string expected, string bytecodePath) = FletVmParityTests.PrepareSource(id, File.ReadAllText(path), path);
            File.Copy(bytecodePath, Path.Combine(folder, id + ".fletbc"), overwrite: true);
            File.Delete(bytecodePath);
            File.WriteAllText(Path.Combine(folder, id + ".expected"), expected);
            written++;
        }
        log.WriteLine($"{written} programs written to {folder}.");
    }

    /// <summary>No instruction budget, as <c>frog run</c> runs a program.</summary>
    private static readonly FletExecutionOptions Unbounded = new() { InstructionBudget = long.MaxValue };

    private static int ReadCount(string name, int fallback) =>
        int.TryParse(Environment.GetEnvironmentVariable(name), out int value) && value >= 0 ? value : fallback;

    private static FletHost CreateHost(TextWriter output) => new FletHostBuilder()
        .AddModule(new StandardFletModule(output), exposeGlobally: true)
        .Build();
}
