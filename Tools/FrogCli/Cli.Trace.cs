using Froglet.Packages;

namespace Froglet.Cli;

internal sealed partial class Cli
{
    // ───────────────────────────── trace ─────────────────────────────

    /// <summary>
    /// <c>frog trace [app] [--list]</c>: the engine's black box reports (FrogTraceReports). Without an option, the
    /// newest report's <c>resume.md</c>, the file to read first; <c>--list</c> the five newest, name and time; an app's
    /// name keeps that app's reports only.
    /// </summary>
    private int Trace()
    {
        if (_args.Positionals.Count > 1)
            throw new CliUsageException($"one app at a time: frog trace {_args.Positionals[0]}");
        string? app = _args.Positionals.FirstOrDefault();
        string folder = FrogTraceReports.Folder();
        IReadOnlyList<FrogTraceReport> reports = FrogTraceReports.List(folder, app);
        if (reports.Count == 0)
        {
            Fail(FrogTraceReports.NoneMessage(folder, app),
                "Only folders holding " + FrogTraceReports.MarkerFileName + " count. The engine writes one on a slow frame,\n" +
                "a crash, Ctrl+Alt+F12 or trace.report(), unless the project says 'blackbox off'.",
                FrogTraceReports.FolderVariable + " sets the folder the engine writes to and frog trace reads.");
            return FailureExitCode;
        }

        if (_args.Flag("list"))
        {
            foreach (FrogTraceReport report in reports.Take(FrogTraceReports.ListCount))
                _out.Line(FrogTraceReports.ListLine(report));
            return 0;
        }

        FrogTraceReport newest = reports[0];
        _out.Line(_out.Dim(newest.Path));
        string summary;
        try
        {
            summary = File.ReadAllText(newest.SummaryPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Fail($"The report {newest.Name} has no readable {FrogTraceReports.SummaryFileName}",
                exception.Message, "Its logs.txt and trace.json are in " + newest.Path + ".");
            return FailureExitCode;
        }
        _out.Line(summary.TrimEnd('\r', '\n'));
        return 0;
    }
}
