using System.Globalization;
using System.Text.RegularExpressions;

namespace Froglet.Packages;

/// <summary>One black box report: a folder holding <c>resume.md</c>, <c>logs.txt</c> and <c>trace.json</c>.</summary>
/// <param name="Path">The report's folder.</param>
/// <param name="Name">The folder's name, <c>&lt;app&gt;-&lt;YYYYMMDD-HHMMSS&gt;[-n]</c>.</param>
/// <param name="App">The application that wrote it.</param>
/// <param name="Time">When, from the name (the engine's local time), else the folder's last write.</param>
/// <param name="Sequence">The <c>-n</c> of a second report in the same second, 0 without one.</param>
public sealed record FrogTraceReport(string Path, string Name, string App, DateTime Time, int Sequence)
{
    /// <summary>The report's summary, the file to read first.</summary>
    public string SummaryPath => System.IO.Path.Combine(Path, FrogTraceReports.SummaryFileName);
}

/// <summary>
/// The black box reports FrogEngine writes (engine_trace.cpp) and <c>frog trace</c> reads: folders named
/// <c>&lt;app&gt;-&lt;YYYYMMDD-HHMMSS&gt;[-n]</c> in <c>$FROG_TRACE_DIR</c>, else <c>%LOCALAPPDATA%\FrogEngine\traces</c>
/// (Windows), <c>~/Library/Logs/FrogEngine/traces</c> (macOS), <c>$XDG_STATE_HOME/FrogEngine/traces</c> or
/// <c>~/.local/state/FrogEngine/traces</c> (Linux). Only a folder holding the marker file <c>.frog-trace-report</c> is
/// a report, so that nothing else in the folder is taken for one.
/// </summary>
public static partial class FrogTraceReports
{
    /// <summary>The file the engine writes last in every report folder.</summary>
    public const string MarkerFileName = ".frog-trace-report";

    /// <summary>The report's summary.</summary>
    public const string SummaryFileName = "resume.md";

    /// <summary>The environment variable that moves the reports.</summary>
    public const string FolderVariable = "FROG_TRACE_DIR";

    /// <summary>How many reports <c>frog trace --list</c> shows.</summary>
    public const int ListCount = 5;

    /// <summary>Where the engine writes its reports on this machine, as it decides it.</summary>
    /// <param name="environment">Reads an environment variable (tests pass their own).</param>
    public static string Folder(Func<string, string?>? environment = null)
    {
        environment ??= Environment.GetEnvironmentVariable;
        if (environment(FolderVariable) is { Length: > 0 } configured)
            return configured;
        string home = environment("HOME") is { Length: > 0 } fromEnvironment
            ? fromEnvironment
            : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (OperatingSystem.IsWindows())
        {
            string local = environment("LOCALAPPDATA") is { Length: > 0 } fromWindows
                ? fromWindows
                : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return System.IO.Path.Combine(local, "FrogEngine", "traces");
        }
        if (OperatingSystem.IsMacOS())
            return System.IO.Path.Combine(home, "Library", "Logs", "FrogEngine", "traces");
        if (environment("XDG_STATE_HOME") is { Length: > 0 } state)
            return System.IO.Path.Combine(state, "FrogEngine", "traces");
        return System.IO.Path.Combine(home, ".local", "state", "FrogEngine", "traces");
    }

    /// <summary>
    /// The reports in <paramref name="folder"/>, newest first (by the time in their names, then their <c>-n</c>);
    /// only those of <paramref name="app"/> when it is given (its case ignored). Empty when the folder does not exist.
    /// </summary>
    public static IReadOnlyList<FrogTraceReport> List(string folder, string? app = null)
    {
        if (!Directory.Exists(folder))
            return [];
        List<FrogTraceReport> reports = [];
        IEnumerable<string> directories;
        try
        {
            directories = Directory.EnumerateDirectories(folder).ToArray();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return [];
        }
        foreach (string directory in directories)
        {
            if (!File.Exists(System.IO.Path.Combine(directory, MarkerFileName)))
                continue;
            FrogTraceReport report = Describe(directory);
            if (app is null || string.Equals(report.App, app, StringComparison.OrdinalIgnoreCase))
                reports.Add(report);
        }
        return reports
            .OrderByDescending(report => report.Time)
            .ThenByDescending(report => report.Sequence)
            .ThenByDescending(report => report.Name, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>The newest report (of <paramref name="app"/> when it is given), or null when there is none.</summary>
    public static FrogTraceReport? Newest(string folder, string? app = null) => List(folder, app).FirstOrDefault();

    /// <summary>What <c>frog trace</c> says when it finds no report.</summary>
    public static string NoneMessage(string folder, string? app) =>
        (app is null ? "No black box report" : $"No black box report of '{app}'") + $" in {folder}.";

    /// <summary>One line of <c>frog trace --list</c>: the name, then the time.</summary>
    public static string ListLine(FrogTraceReport report) =>
        report.Name + "  " + report.Time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    private static FrogTraceReport Describe(string directory)
    {
        string name = System.IO.Path.GetFileName(directory);
        Match match = ReportName().Match(name);
        if (match.Success &&
            DateTime.TryParseExact(match.Groups["date"].Value + match.Groups["time"].Value, "yyyyMMddHHmmss",
                CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out DateTime time))
        {
            int sequence = match.Groups["n"].Success &&
                int.TryParse(match.Groups["n"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : 0;
            return new FrogTraceReport(directory, name, match.Groups["app"].Value, time, sequence);
        }
        // A report folder named otherwise (renamed by hand): its whole name is its app, its time the folder's.
        return new FrogTraceReport(directory, name, name, Directory.GetLastWriteTime(directory), 0);
    }

    [GeneratedRegex(@"^(?<app>.+)-(?<date>[0-9]{8})-(?<time>[0-9]{6})(?:-(?<n>[0-9]{1,9}))?$", RegexOptions.CultureInvariant)]
    private static partial Regex ReportName();
}
