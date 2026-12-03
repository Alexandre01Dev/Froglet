using Froglet.Packages;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// frog's side of a Tracy diagnosis that needs no Tracy: the pinned release, and the black box report folder written
/// around a capture — <c>resume.md</c> from the export's summary, <c>logs.txt</c> from what the program wrote.
/// </summary>
public sealed class FrogTracyTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("frog-tracy").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); }
        catch (IOException) { }
    }

    private static readonly DateTime When = new(2026, 12, 3, 14, 5, 9, 250, DateTimeKind.Local);

    private static readonly FrogDiagnosisRun Run = new("pond", "/work/pond.flet", 0, TimeSpan.FromSeconds(1.234), 16, When);

    private const string Trace = """
        {"displayTimeUnit":"ms","otherData":{"reason":"diagnosis","source":"tracy","zones":"1200","zones.dropped":"200"},
        "traceEvents":[],
        "stackFrames":{},
        "summary":{"duration_us":1234000.5,"zone_count":1200,"message_count":7,"lock_wait_count":2,
          "zones":[
            {"name":"fib","file":"/work/pond.flet","line":5,"count":1000,"total_us":900000.0,"self_us":250000.0,"max_us":1500.25},
            {"name":"a|b","file":"","line":0,"count":1,"total_us":12.75,"self_us":12.75,"max_us":12.75}],
          "memory":{"allocs":321,"frees":300,"bytes_allocated":3145728,"peak_bytes":2048,"not_freed_count":21,"not_freed_bytes":512},
          "frames":[{"name":"frame","count":40,"median_us":16000.0,"p95_us":17500.0,"max_us":120000.0}],
          "sources":["/work/pond.flet"]}}
        """;

    // ───────────────────────────── the pinned release ─────────────────────────────

    [Fact]
    public void ThePinnedReleaseIsOneTagOneCommitOfTheOfficialRepository()
    {
        Assert.Equal("v" + FrogTracy.Version, FrogTracy.Tag);
        Assert.Equal(40, FrogTracy.Commit.Length);
        Assert.All(FrogTracy.Commit, c => Assert.True(char.IsAsciiHexDigitLower(c)));
        Assert.Equal("https://github.com/wolfpld/tracy.git", FrogTracy.Repository);
        Assert.Equal("BSD-3-Clause", FrogTracy.License);
        // Reachable from this machine only, and not announced on the network.
        Assert.Equal(["-DTRACY_ENABLE", "-DTRACY_ONLY_LOCALHOST", "-DTRACY_NO_BROADCAST"], FrogTracy.ClientDefines);
        Assert.Equal(Path.Combine("cache", "tracy", "v" + FrogTracy.Version), FrogTracy.CacheDirectory("cache"));
    }

    [Fact]
    public void VersionOf_ReadsACheckoutsVersionHeader_AndRefusesAnythingElse()
    {
        Assert.Null(FrogTracy.VersionOf(_root));
        string common = Path.Combine(_root, "public", "common");
        Directory.CreateDirectory(common);
        File.WriteAllText(Path.Combine(common, "TracyVersion.hpp"), """
            namespace tracy::Version
            {
            constexpr int Major = 0;
            constexpr int Minor = 14;
            constexpr int Patch = 1;
            }
            """);
        Assert.Equal("0.14.1", FrogTracy.VersionOf(_root));
        File.WriteAllText(Path.Combine(common, "TracyVersion.hpp"), "constexpr int Major = 0;\nconstexpr int Minor = 14;\n");
        Assert.Null(FrogTracy.VersionOf(_root));
    }

    [Fact]
    public void LinkerArguments_BringTheCppLibraryAfterTheClient()
    {
        IReadOnlyList<string> arguments = FrogTracy.LinkerArguments(clang: false);
        Assert.Contains("-lstdc++", arguments);
        if (OperatingSystem.IsLinux())
            Assert.Equal(["-lstdc++", "-lpthread", "-ldl"], arguments);
        if (OperatingSystem.IsMacOS())
            Assert.Equal(["-lc++", "-lpthread"], FrogTracy.LinkerArguments(clang: true));
    }

    [Theory]
    [InlineData("pond", "pond")]
    [InlineData("my game/v2", "my_game_v2")]
    [InlineData("..", "program")]
    [InlineData("", "program")]
    [InlineData("étang", "_tang")]
    public void SafeName_KeepsWhatAFolderNameTakes(string app, string safe) => Assert.Equal(safe, FrogTracy.SafeName(app));

    [Fact]
    public void SafeName_CutsAtSixtyCharacters() => Assert.Equal(new string('a', 60), FrogTracy.SafeName(new string('a', 80)));

    /// <summary>A diagnosis folder is named as the engine names its reports, so frog trace lists it among them.</summary>
    [Fact]
    public void ReportName_IsTheEnginesNaming_AndFrogTraceFindsTheFolder()
    {
        string name = FrogTracy.ReportName("pond", When);
        Assert.Equal("pond-20261203-140509", name);
        string folder = Path.Combine(_root, name);
        FrogDiagnosisReport.Write(folder, Run, []);
        FrogTraceReport report = Assert.Single(FrogTraceReports.List(_root));
        Assert.Equal("pond", report.App);
        Assert.Equal(new DateTime(2026, 12, 3, 14, 5, 9, DateTimeKind.Local), report.Time);
        Assert.True(File.Exists(report.SummaryPath));
    }

    // ───────────────────────────── logs.txt ─────────────────────────────

    [Fact]
    public void Logs_OneLinePerLineInTheEnginesShape()
    {
        string logs = FrogDiagnosisReport.Logs(
        [
            new FrogDiagnosisLine(When, false, "frame 0"),
            new FrogDiagnosisLine(When.AddMilliseconds(5), true, "FLET2501: out\tof range")
        ]);
        Assert.Equal("14:05:09.250 [I] [0] [stdout] frame 0\n14:05:09.255 [E] [0] [stderr] FLET2501: out of range\n", logs);
        Assert.Equal("(the program wrote nothing)\n", FrogDiagnosisReport.Logs([]));
    }

    // ───────────────────────────── resume.md ─────────────────────────────

    [Fact]
    public void Summary_SaysHowItEndedWhereTheTimeWentAndWhatTheFilesAre()
    {
        string summary = FrogDiagnosisReport.Summary(Run, Trace,
            [new FrogDiagnosisLine(When, false, "frame 0"), new FrogDiagnosisLine(When, true, "careful")]);
        string[] lines = summary.Split('\n');
        Assert.Equal("# Black box: pond — diagnosis", lines[0]);
        Assert.Contains($"- Reason: diagnosis — frog diagnose, an instrumented native build seen by Tracy {FrogTracy.Version}", lines);
        Assert.Contains("- Program: /work/pond.flet", lines);
        Assert.Contains("- Ended: 2026-12-03 14:05:09; ran 1.23 s; exit code 0", lines);
        Assert.Contains("- Zones: 1,200 (the 200 shortest are not in trace.json; all are in the capture); messages: 7; lock waits: 2", lines);
        Assert.Contains("- Frames (frame): 40, median 16.0 ms, p95 17.5 ms, max 120 ms", lines);
        Assert.Contains("- Memory: 321 allocations (3.0 MiB), peak 2.0 KiB, 21 not freed at the end (512 B); call stacks 16 frames deep", lines);
        Assert.Contains("| fib | pond.flet:5 | 1,000 | 250 ms | 900 ms | 1.5 ms |", lines);
        // A pipe in a name would break the table; a zone without a file has no line.
        Assert.Contains("| a/b |  | 1 | 0.013 ms | 0.013 ms | 0.013 ms |", lines);
        Assert.Contains("    frame 0", lines);
        Assert.Contains("    [stderr] careful", lines);
        Assert.Contains(lines, line => line.StartsWith("- `capture.tracy`: ", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.StartsWith("- `trace.json`: ", StringComparison.Ordinal));
        Assert.Contains("- `logs.txt`: 2 lines the program wrote (standard output and error).", lines);
        Assert.EndsWith("\n", summary);
    }

    [Fact]
    public void Summary_AFailedRunSaysItsExitCode_AndStacksOffSaysSo()
    {
        FrogDiagnosisRun failed = Run with { ExitCode = 2, StackDepth = 0 };
        Assert.Equal("diagnosis: exit code 2", FrogDiagnosisReport.Reason(2));
        Assert.Equal("diagnosis", FrogDiagnosisReport.Reason(0));
        string summary = FrogDiagnosisReport.Summary(failed, Trace, []);
        Assert.StartsWith("# Black box: pond — diagnosis: exit code 2\n", summary);
        Assert.Contains("; exit code 2\n", summary);
        Assert.Contains("call stacks off\n", summary);
        Assert.DoesNotContain("The last lines it wrote", summary);
    }

    [Theory]
    [InlineData(null, "it was not exported", "it was not exported")]
    [InlineData("{ not json", null, "trace.json is not JSON")]
    [InlineData("[1, 2]", null, "trace.json has no summary")]
    [InlineData("{\"summary\": 3}", null, "trace.json has no summary")]
    public void Summary_WithoutAUsableExport_StillSaysHowTheRunEnded(string? trace, string? problem, string said)
    {
        string summary = FrogDiagnosisReport.Summary(Run, trace, [], problem);
        Assert.Contains("- trace.json: not usable (" + said, summary);
        Assert.Contains("the capture has everything", summary);
        Assert.Contains("- Ended: 2026-12-03 14:05:09; ran 1.23 s; exit code 0", summary);
        Assert.DoesNotContain("## Where the time went", summary);
    }

    /// <summary>Numbers of the wrong type or missing read as 0, and nothing throws: the export is another program's output.</summary>
    [Fact]
    public void Summary_ReadsAHostileExportWithoutFailing()
    {
        string summary = FrogDiagnosisReport.Summary(Run, """
            {"otherData":7,"summary":{"zone_count":"many","zones":[{"name":5,"file":null,"line":"x","count":1e999}],
             "memory":{"allocs":[]},"frames":[{},{},{},{},{},{}]}}
            """, []);
        Assert.Contains("- Zones: 0; messages: 0; lock waits: 0", summary);
        Assert.Contains("|  |  | 0 | 0.000 ms | 0.000 ms | 0.000 ms |", summary);
        // Four frame sets at most.
        Assert.Equal(4, summary.Split('\n').Count(line => line.StartsWith("- Frames (", StringComparison.Ordinal)));
    }

    [Fact]
    public void Summary_IsSixtyLinesAtMost_AndShowsTwelveZonesAndTheLastEightLines()
    {
        string zones = string.Join(",", Enumerable.Range(0, 50).Select(index =>
            "{\"name\":\"zone" + index + "\",\"file\":\"a.flet\",\"line\":" + (index + 1) + ",\"count\":1,\"total_us\":1,\"self_us\":1,\"max_us\":1}"));
        string trace = "{\"summary\":{\"zone_count\":50,\"zones\":[" + zones + "],\"frames\":[],\"memory\":{}}}";
        FrogDiagnosisLine[] lines = Enumerable.Range(0, 30).Select(index => new FrogDiagnosisLine(When, false, "line " + index)).ToArray();
        string summary = FrogDiagnosisReport.Summary(Run, trace, lines);
        string[] text = summary.TrimEnd('\n').Split('\n');
        Assert.True(text.Length <= FrogDiagnosisReport.MaxSummaryLines, text.Length.ToString());
        Assert.Contains(text, line => line.StartsWith("| zone11 |", StringComparison.Ordinal));
        Assert.DoesNotContain(text, line => line.StartsWith("| zone12 |", StringComparison.Ordinal));
        Assert.Contains("    line 22", text);
        Assert.DoesNotContain("    line 21", text);
        Assert.Contains("    line 29", text);
    }

    [Fact]
    public void OneLine_ReplacesControlCharactersAndCutsWithAnEllipsis()
    {
        Assert.Equal("a b", FrogDiagnosisReport.OneLine("a\nb", 10));
        Assert.Equal("abc", FrogDiagnosisReport.OneLine("abc", 3));
        Assert.Equal("abc…", FrogDiagnosisReport.OneLine("abcd", 3));
    }

    // ───────────────────────────── the folder ─────────────────────────────

    [Fact]
    public void Write_ReadsTheExportBesideIt_AndWritesTheMarkerLast()
    {
        string folder = Path.Combine(_root, "report");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, FrogTracy.TraceFileName), Trace);
        FrogDiagnosisReport.Write(folder, Run, [new FrogDiagnosisLine(When, false, "hello")]);
        Assert.Equal("frog-trace-report 1\n", File.ReadAllText(Path.Combine(folder, FrogTraceReports.MarkerFileName)));
        Assert.Equal("14:05:09.250 [I] [0] [stdout] hello\n", File.ReadAllText(Path.Combine(folder, FrogTracy.LogsFileName)));
        string summary = File.ReadAllText(Path.Combine(folder, FrogTraceReports.SummaryFileName));
        Assert.Contains("| fib | pond.flet:5 |", summary);
        Assert.DoesNotContain("not usable", summary);
    }

    [Fact]
    public void Write_WithoutAnExport_SaysSoInTheSummary_AndIsStillAReport()
    {
        string folder = Path.Combine(_root, "no-export");
        FrogDiagnosisReport.Write(folder, Run, []);
        Assert.Contains("- trace.json: not usable (it was not written)", File.ReadAllText(Path.Combine(folder, FrogTraceReports.SummaryFileName)));
        Assert.True(File.Exists(Path.Combine(folder, FrogTraceReports.MarkerFileName)));

        string failed = Path.Combine(_root, "failed-export");
        FrogDiagnosisReport.Write(failed, Run, [], "frog-tracy-export failed: bad file");
        Assert.Contains("- trace.json: not usable (frog-tracy-export failed: bad file)", File.ReadAllText(Path.Combine(failed, FrogTraceReports.SummaryFileName)));
    }
}
