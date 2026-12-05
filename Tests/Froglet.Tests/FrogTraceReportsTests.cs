using Froglet.Packages;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// <c>frog trace</c>'s reading of the black box folder: the newest report, an app's newest, the five newest for
/// <c>--list</c>, only folders holding the marker, and a clear message naming the folder when there is none.
/// </summary>
public sealed class FrogTraceReportsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "frog-traces-" + Guid.NewGuid().ToString("N"));

    public FrogTraceReportsTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private string Report(string name, string summary = "", bool marker = true)
    {
        string folder = Path.Combine(_root, name);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "resume.md"), summary.Length > 0 ? summary : "# " + name + "\n");
        File.WriteAllText(Path.Combine(folder, "trace.json"), "{}");
        if (marker)
            File.WriteAllText(Path.Combine(folder, FrogTraceReports.MarkerFileName), "");
        return folder;
    }

    [Fact]
    public void TheNewestReportIsTheLatestTimeInTheNames()
    {
        Report("EcoleAce-20261201-235959");
        Report("lilyframe-20261202-101500");
        string newest = Report("EcoleAce-20261202-101500-2", "# slow frame: 84 ms\n");
        Report("EcoleAce-20261202-101500");
        // Written later, but its name says it is older.
        Report("EcoleAce-20261130-080000");

        FrogTraceReport? report = FrogTraceReports.Newest(_root);

        Assert.NotNull(report);
        Assert.Equal(newest, report.Path);
        Assert.Equal("EcoleAce", report.App);
        Assert.Equal(2, report.Sequence);
        Assert.Equal(new DateTime(2026, 12, 2, 10, 15, 0), report.Time);
        Assert.Equal("# slow frame: 84 ms\n", File.ReadAllText(report.SummaryPath));
    }

    [Fact]
    public void AnAppsNameKeepsItsReportsOnly()
    {
        Report("EcoleAce-20261202-090000");
        Report("frog-light-20261202-100000");
        Report("frog-light-20261202-080000");
        Report("frog-20261202-110000");

        Assert.Equal("frog-light-20261202-100000", FrogTraceReports.Newest(_root, "frog-light")!.Name);
        Assert.Equal("frog-light-20261202-100000", FrogTraceReports.Newest(_root, "FROG-LIGHT")!.Name);
        Assert.Equal("frog-20261202-110000", FrogTraceReports.Newest(_root, "frog")!.Name);
        Assert.Equal(["frog-light-20261202-100000", "frog-light-20261202-080000"],
            FrogTraceReports.List(_root, "frog-light").Select(report => report.Name));
        Assert.Null(FrogTraceReports.Newest(_root, "nobody"));
    }

    [Fact]
    public void OnlyFoldersHoldingTheMarkerAreReports()
    {
        Report("EcoleAce-20261202-090000");
        Report("EcoleAce-20261202-230000", marker: false);
        Directory.CreateDirectory(Path.Combine(_root, "EcoleAce-20261203-010000"));
        File.WriteAllText(Path.Combine(_root, "EcoleAce-20261203-020000"), "a file, not a folder");

        Assert.Equal(["EcoleAce-20261202-090000"], FrogTraceReports.List(_root).Select(report => report.Name));
    }

    [Fact]
    public void TheListShowsTheFiveNewestWithTheirTime()
    {
        for (int hour = 1; hour <= 7; hour++)
            Report($"EcoleAce-20261202-{hour:00}0000");

        IReadOnlyList<FrogTraceReport> reports = FrogTraceReports.List(_root);

        Assert.Equal(7, reports.Count);
        Assert.Equal(
            [
                "EcoleAce-20261202-070000  2026-12-02 07:00:00",
                "EcoleAce-20261202-060000  2026-12-02 06:00:00",
                "EcoleAce-20261202-050000  2026-12-02 05:00:00",
                "EcoleAce-20261202-040000  2026-12-02 04:00:00",
                "EcoleAce-20261202-030000  2026-12-02 03:00:00"
            ],
            reports.Take(FrogTraceReports.ListCount).Select(FrogTraceReports.ListLine));
    }

    [Fact]
    public void AFolderNamedOtherwiseIsStillAReport()
    {
        string folder = Report("kept-by-hand");

        FrogTraceReport report = Assert.Single(FrogTraceReports.List(_root));

        Assert.Equal(folder, report.Path);
        Assert.Equal("kept-by-hand", report.App);
    }

    [Fact]
    public void NoReportGivesAMessageNamingTheFolder()
    {
        string missing = Path.Combine(_root, "does-not-exist");

        Assert.Empty(FrogTraceReports.List(_root));
        Assert.Null(FrogTraceReports.Newest(missing));
        Assert.Empty(FrogTraceReports.List(missing, "EcoleAce"));
        Assert.Equal($"No black box report in {_root}.", FrogTraceReports.NoneMessage(_root, null));
        Assert.Equal($"No black box report of 'EcoleAce' in {_root}.", FrogTraceReports.NoneMessage(_root, "EcoleAce"));
    }

    [Fact]
    public void TheFolderIsTheEnginesOwn()
    {
        Dictionary<string, string?> variables = new(StringComparer.Ordinal)
        {
            ["FROG_TRACE_DIR"] = "/tmp/frog-traces",
            ["HOME"] = "/home/frog",
            ["XDG_STATE_HOME"] = "/home/frog/.state",
            ["LOCALAPPDATA"] = @"C:\Users\frog\AppData\Local"
        };
        string? Read(string name) => variables.GetValueOrDefault(name);

        Assert.Equal("/tmp/frog-traces", FrogTraceReports.Folder(Read));
        variables["FROG_TRACE_DIR"] = "";
        string expected = OperatingSystem.IsWindows()
            ? Path.Combine(@"C:\Users\frog\AppData\Local", "FrogEngine", "traces")
            : OperatingSystem.IsMacOS()
                ? Path.Combine("/home/frog", "Library", "Logs", "FrogEngine", "traces")
                : Path.Combine("/home/frog/.state", "FrogEngine", "traces");
        Assert.Equal(expected, FrogTraceReports.Folder(Read));
        if (OperatingSystem.IsLinux())
        {
            variables["XDG_STATE_HOME"] = null;
            Assert.Equal(Path.Combine("/home/frog", ".local", "state", "FrogEngine", "traces"), FrogTraceReports.Folder(Read));
        }
    }
}
