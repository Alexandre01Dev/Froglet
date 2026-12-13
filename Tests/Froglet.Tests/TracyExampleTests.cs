using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.StandardLibrary.Trace;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The example of <c>Examples/Froglet/tracy</c>: a program to diagnose (<c>diagnose.flet</c>), a trace captured from
/// it (<c>sample-trace.json</c>, what <c>frog diagnose</c> wrote, cut to 400 events) and the script that reads a trace
/// back (<c>read_trace.py</c>). Capturing needs Tracy, which a test run does not have (<c>scripts/tracy-check.sh</c>
/// does it for real); what is checked here is that the three still fit each other.
/// </summary>
public sealed class TracyExampleTests
{
    private const string ProgramFile = "Examples/Froglet/tracy/diagnose.flet";

    private sealed class CountingSink : IFletTraceSink
    {
        public List<string> Events { get; } = [];
        public void Mark(string name, string detail) => Events.Add($"mark {name}|{detail}");
        public void BeginMeasure(string name) => Events.Add($"begin {name}");
        public void EndMeasure() => Events.Add("end");
        public bool Report(string reason) => true;
        public void Plot(string name, double value) => Events.Add($"plot {name}");
        public void Frame(string name) => Events.Add($"frame {name}");
    }

    private static string ExampleDirectory
    {
        get
        {
            DirectoryInfo? directory = new(AppContext.BaseDirectory);
            while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Froglet.sln")))
                directory = directory.Parent;
            Assert.NotNull(directory);
            return Path.Combine(directory.FullName, "Examples", "Froglet", "tracy");
        }
    }

    private static FletHost CreateHost(TextWriter output, IFletTraceSink? sink) => new FletHostBuilder()
        .AddStandardLoweringHandlers()
        .AddModule(new StandardFletModule(output), exposeGlobally: true)
        .AddModule(new StandardTraceModule(sink))
        .Build();

    /// <summary>The program runs as it is, and tells std.trace what the sample trace shows.</summary>
    [Fact]
    public void TheProgramRunsAndTracesWhatTheSampleShows()
    {
        CountingSink sink = new();
        StringWriter output = new();
        FletHost host = CreateHost(output, sink);
        string source = File.ReadAllText(Path.Combine(ExampleDirectory, "diagnose.flet")) + "\nprint(main());\n";
        FletCompilationResult compilation = FletCompilation.Create(source, ProgramFile).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        using FletVirtualMachine machine = new(compilation.Module!, host);
        FletExecutionResult result = machine.Execute();
        Assert.True(result.IsSuccess, result.Error?.Code);

        string[] printed = output.ToString().ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(["frame 0 labels 50", "frame 10 labels 50", "frame 20 labels 50", "frame 30 labels 50", "5760"], printed);
        Assert.Equal("mark start|40 frames of 200 particles", sink.Events[0]);
        Assert.Equal("mark done|", sink.Events[^1]);
        Assert.Equal(40, sink.Events.Count(line => line == "begin simulate"));
        Assert.Equal(40, sink.Events.Count(line => line == "begin think"));
        Assert.Equal(80, sink.Events.Count(line => line == "end"));
        Assert.Equal(40, sink.Events.Count(line => line == "plot farthest"));
        Assert.Equal(40, sink.Events.Count(line => line == "frame "));

        // The sample trace says the same: the printed lines and marks as messages, the counts in its summary.
        using JsonDocument sample = JsonDocument.Parse(File.ReadAllText(Path.Combine(ExampleDirectory, "sample-trace.json")));
        string[] messages = sample.RootElement.GetProperty("traceEvents").EnumerateArray()
            .Where(item => item.GetProperty("ph").GetString() == "i" && item.GetProperty("cat").GetString() == "log" &&
                item.GetProperty("args").GetProperty("level").GetString() != "debug")
            .Select(item => item.GetProperty("args").GetProperty("text").GetString()!).ToArray();
        Assert.Equal(["start: 40 frames of 200 particles", .. printed[..4], "done", "5760"], messages);
        JsonElement summary = sample.RootElement.GetProperty("summary");
        foreach (string measure in (string[])["simulate", "think"])
        {
            Assert.Equal(40, summary.GetProperty("zones").EnumerateArray()
                .Single(zone => zone.GetProperty("cat").GetString() == "measure" && zone.GetProperty("name").GetString() == measure)
                .GetProperty("count").GetInt32());
        }
        Assert.Equal(40, summary.GetProperty("frames")[0].GetProperty("count").GetInt32());
    }

    /// <summary>
    /// Each Froglet function of the sample trace is a zone the compiler declares for the program as it is now, with
    /// the same name and the same line: the sample was captured from this source.
    /// </summary>
    [Fact]
    public void TheSampleTracesZonesAreTheProgramsFunctionsAtTheirLines()
    {
        FletHost host = CreateHost(TextWriter.Null, null);
        string source = File.ReadAllText(Path.Combine(ExampleDirectory, "diagnose.flet"));
        FletCompilationResult compilation = FletCompilation.Create(source, ProgramFile).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        FletCCompilationResult emitted = new FletCCompiler(compilation.Module!, host) { InstrumentFunctions = true }.CompileProgram("main");
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());
        HashSet<(string Name, int Line)> declared = [];
        foreach (Match match in Regex.Matches(emitted.Source!, "^FROGLET_ZONE_DECLARE\\(\\w+, \"([^\"]*)\", \"([^\"]*)\", (\\d+)\\)\r?$", RegexOptions.Multiline))
        {
            Assert.Equal(ProgramFile, match.Groups[2].Value);
            declared.Add((match.Groups[1].Value, int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture)));
        }

        using JsonDocument sample = JsonDocument.Parse(File.ReadAllText(Path.Combine(ExampleDirectory, "sample-trace.json")));
        (string, int)[] traced = sample.RootElement.GetProperty("summary").GetProperty("zones").EnumerateArray()
            .Where(zone => zone.GetProperty("cat").GetString() == "froglet")
            .Select(zone =>
            {
                Assert.Equal(ProgramFile, zone.GetProperty("file").GetString());
                return (zone.GetProperty("name").GetString()!, zone.GetProperty("line").GetInt32());
            }).ToArray();
        Assert.Contains(("fib", 10), traced);
        Assert.Contains(("main", 42), traced);
        Assert.Equal(declared.Order(), traced.Order());
    }

    /// <summary>The reader prints, for the sample trace, the text kept next to it (and shown in the example's README).</summary>
    [Fact]
    public void TheReaderPrintsTheSampleTraceAsTheExampleSays()
    {
        // A Windows Store python3.exe alias can exist even with no Store Python installed.
        // Prefer the Python launcher in that case, and request a Python 3 interpreter.
        string[] names = OperatingSystem.IsWindows() ? ["py.exe", "python3.exe", "python.exe"] : ["python3"];
        string[] folders = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        string? python = names.SelectMany(name => folders.Select(folder => Path.Combine(folder, name))).FirstOrDefault(File.Exists);
        if (python is null)
            return;   // no Python on this machine: the reader is not run
        ProcessStartInfo start = new(python) { RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = ExampleDirectory };
        if (Path.GetFileName(python) == "py.exe")
            start.ArgumentList.Add("-3");
        foreach (string argument in (string[])["-I", "read_trace.py", "sample-trace.json"])
            start.ArgumentList.Add(argument);
        using Process process = Process.Start(start)!;
        Task<string> error = process.StandardError.ReadToEndAsync();
        string printed = process.StandardOutput.ReadToEnd();
        Assert.True(process.WaitForExit(60_000), "read_trace.py did not finish");
        Assert.True(process.ExitCode == 0, error.Result);
        string expected = File.ReadAllText(Path.Combine(ExampleDirectory, "sample-trace.txt"));
        Assert.Equal(expected.ReplaceLineEndings("\n"), printed.ReplaceLineEndings("\n"));
        Assert.Contains("fib        Examples/Froglet/tracy/diagnose.flet:10   18600 calls", printed);
    }
}
