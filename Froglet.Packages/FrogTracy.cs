using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Froglet.Packages;

/// <summary>
/// The Tracy profiler as frog uses it (Docs/TRACY.md): one pinned release of the official repository, the flags an
/// instrumented native program is built with, and where its pieces are kept.
/// </summary>
/// <remarks>
/// Tracy (https://github.com/wolfpld/tracy) is under the 3-clause BSD license. frog never ships it: an instrumented
/// build fetches the pinned release from the official repository, or reads the checkout <c>FROG_TRACY_DIR</c> names.
/// The viewer that opens a capture, and the one that connects live, must be the same release: Tracy's protocol and
/// file format change between releases.
/// </remarks>
public static partial class FrogTracy
{
    /// <summary>The release every piece is built from.</summary>
    public const string Version = "0.14.1";

    /// <summary>The release's tag in the official repository.</summary>
    public const string Tag = "v" + Version;

    /// <summary>The commit the tag names: a tag can move, a commit cannot. FrogEngine's FROG_TRACY pins the same one.</summary>
    public const string Commit = "30997d5ca6bb632cc10807a1da8a6d3de0aeeb3c";

    /// <summary>The official repository, the only place frog fetches Tracy from.</summary>
    public const string Repository = "https://github.com/wolfpld/tracy.git";

    /// <summary>Tracy's license.</summary>
    public const string License = "BSD-3-Clause";

    /// <summary>A checkout of Tracy at <see cref="Tag"/> to use instead of fetching one.</summary>
    public const string DirectoryVariable = "FROG_TRACY_DIR";

    /// <summary>A <c>tracy-capture</c> of release <see cref="Version"/> to use instead of building one.</summary>
    public const string CaptureVariable = "FROG_TRACY_CAPTURE";

    /// <summary>A <c>frog-tracy-export</c> to use instead of building one.</summary>
    public const string ExportVariable = "FROG_TRACY_EXPORT";

    /// <summary>The port a Tracy client listens on, and a viewer connects to, by default.</summary>
    public const int DefaultPort = 8086;

    /// <summary>How many frames of call stack an allocation carries by default (<c>--stack-depth</c>).</summary>
    public const int DefaultStackDepth = 16;

    /// <summary>The deepest call stack Tracy collects.</summary>
    public const int MaxStackDepth = 62;

    /// <summary>The capture's file name in a diagnosis report folder.</summary>
    public const string CaptureFileName = "capture.tracy";

    /// <summary>The export's file name: the black box's own.</summary>
    public const string TraceFileName = "trace.json";

    /// <summary>The program's output in a report folder: the black box's own name.</summary>
    public const string LogsFileName = "logs.txt";

    /// <summary>
    /// What the Tracy client is compiled with, and so every unit that includes its header: enabled, reachable from
    /// this machine only, and not announcing itself on the network. A viewer connects to 127.0.0.1.
    /// </summary>
    public static IReadOnlyList<string> ClientDefines { get; } = ["-DTRACY_ENABLE", "-DTRACY_ONLY_LOCALHOST", "-DTRACY_NO_BROADCAST"];

    /// <summary>Where frog keeps what it fetched and built of this release, under its cache.</summary>
    public static string CacheDirectory(string cache) => Path.Combine(cache, "tracy", Tag);

    /// <summary>
    /// The release a checkout holds, read from its <c>public/common/TracyVersion.hpp</c>; null when the folder is
    /// not a checkout of Tracy.
    /// </summary>
    public static string? VersionOf(string directory)
    {
        string header = Path.Combine(directory, "public", "common", "TracyVersion.hpp");
        if (!File.Exists(header))
            return null;
        string text;
        try
        {
            text = File.ReadAllText(header);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        Match major = VersionPart("Major").Match(text);
        Match minor = VersionPart("Minor").Match(text);
        Match patch = VersionPart("Patch").Match(text);
        return major.Success && minor.Success && patch.Success
            ? $"{major.Groups[1].Value}.{minor.Groups[1].Value}.{patch.Groups[1].Value}"
            : null;
    }

    private static Regex VersionPart(string name) =>
        new(@"constexpr\s+int\s+" + name + @"\s*=\s*([0-9]+)\s*;", RegexOptions.CultureInvariant);

    /// <summary>
    /// What the linker needs after the program's objects to link Tracy's client, a C++ object, into a C program.
    /// </summary>
    /// <param name="clang">Whether the driver is clang on macOS, whose C++ library is libc++.</param>
    public static IReadOnlyList<string> LinkerArguments(bool clang)
    {
        if (OperatingSystem.IsWindows())
            return ["-lws2_32", "-ldbghelp", "-ladvapi32", "-luser32", "-lstdc++"];
        if (OperatingSystem.IsMacOS())
            return [clang ? "-lc++" : "-lstdc++", "-lpthread"];
        return ["-lstdc++", "-lpthread", "-ldl"];
    }

    /// <summary>A diagnosis report folder's name, as the engine names its own: <c>&lt;app&gt;-&lt;YYYYMMDD-HHMMSS&gt;</c>.</summary>
    public static string ReportName(string app, DateTime now) =>
        SafeName(app) + "-" + now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);

    /// <summary>An application's name as a folder name: letters, digits, '.', '_' and '-' kept, the rest '_'; never empty.</summary>
    public static string SafeName(string app)
    {
        StringBuilder safe = new();
        foreach (char c in app)
            safe.Append(char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' ? c : '_');
        string text = safe.ToString().Trim('.');
        return text.Length == 0 ? "program" : text.Length > 60 ? text[..60] : text;
    }
}

/// <summary>One line the diagnosed program wrote, with when and where.</summary>
/// <param name="Time">When frog read it (local time).</param>
/// <param name="Error">Whether it came from standard error.</param>
/// <param name="Text">The line.</param>
public sealed record FrogDiagnosisLine(DateTime Time, bool Error, string Text);

/// <summary>What a diagnosis run was, for its report.</summary>
/// <param name="App">The program's name.</param>
/// <param name="Program">The Froglet file.</param>
/// <param name="ExitCode">How the program ended.</param>
/// <param name="Duration">How long it ran.</param>
/// <param name="StackDepth">The call stack depth of memory events.</param>
/// <param name="Ended">When it ended (local time).</param>
public sealed record FrogDiagnosisRun(string App, string Program, int ExitCode, TimeSpan Duration, int StackDepth, DateTime Ended);

/// <summary>
/// The black box report of a diagnosis (<c>frog diagnose</c>): the folder the engine's own reports have —
/// <c>resume.md</c>, <c>trace.json</c>, <c>logs.txt</c> and the marker — with the Tracy capture beside them, so the
/// same run opens in Tracy's viewer, in Scalpel and with <c>frog trace</c>.
/// </summary>
public static class FrogDiagnosisReport
{
    /// <summary>The most lines <c>resume.md</c> has, as the engine's.</summary>
    public const int MaxSummaryLines = 60;

    /// <summary>The reason a run is reported for: how the program ended.</summary>
    public static string Reason(int exitCode) => exitCode == 0 ? "diagnosis" : "diagnosis: exit code " + exitCode.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// <c>logs.txt</c>: one line per line the program wrote, as the engine writes its own —
    /// <c>HH:MM:SS.mmm [level] [thread] [category] text</c>, here level I for standard output and E for standard
    /// error, thread 0, category stdout or stderr.
    /// </summary>
    public static string Logs(IReadOnlyList<FrogDiagnosisLine> lines)
    {
        if (lines.Count == 0)
            return "(the program wrote nothing)\n";
        StringBuilder text = new();
        foreach (FrogDiagnosisLine line in lines)
        {
            text.Append(line.Time.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture))
                .Append(line.Error ? " [E] [0] [stderr] " : " [I] [0] [stdout] ")
                .Append(OneLine(line.Text, 4000)).Append('\n');
        }
        return text.ToString();
    }

    /// <summary>
    /// <c>resume.md</c>, the file to read first: how the run ended, where the time went (the zones with the most
    /// time of their own, from the export's <c>summary</c>), memory, frames, the last lines the program wrote, and
    /// what each file of the folder is. <paramref name="traceJson"/> is the export's text, or null when the export
    /// failed (<paramref name="exportProblem"/> then says why).
    /// </summary>
    public static string Summary(FrogDiagnosisRun run, string? traceJson, IReadOnlyList<FrogDiagnosisLine> lines,
        string? exportProblem = null)
    {
        string reason = Reason(run.ExitCode);
        List<string> text =
        [
            "# Black box: " + OneLine(run.App, 60) + " — " + reason,
            "",
            "- Reason: " + reason + " — frog diagnose, an instrumented native build seen by Tracy " + FrogTracy.Version,
            "- Program: " + OneLine(run.Program, 160),
            "- Ended: " + run.Ended.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) +
                "; ran " + Seconds(run.Duration.TotalSeconds) + "; exit code " + run.ExitCode.ToString(CultureInfo.InvariantCulture)
        ];

        JsonElement summary = default;
        JsonDocument? document = null;
        string? problem = exportProblem;
        if (traceJson is not null)
        {
            try
            {
                document = JsonDocument.Parse(traceJson, new JsonDocumentOptions { MaxDepth = 32 });
                if (document.RootElement.ValueKind != JsonValueKind.Object ||
                    !document.RootElement.TryGetProperty("summary", out summary) || summary.ValueKind != JsonValueKind.Object)
                {
                    summary = default;
                    problem ??= "trace.json has no summary";
                }
            }
            catch (JsonException exception)
            {
                problem ??= "trace.json is not JSON: " + OneLine(exception.Message, 120);
            }
        }

        using (document)
        {
            if (summary.ValueKind == JsonValueKind.Object)
            {
                JsonElement other = document!.RootElement.TryGetProperty("otherData", out JsonElement data) ? data : default;
                string dropped = Text(other, "zones.dropped");
                text.Add("- Zones: " + Number(summary, "zone_count").ToString("N0", CultureInfo.InvariantCulture) +
                    (dropped is "" or "0" ? "" : " (the " + dropped + " shortest are not in trace.json; all are in the capture)") +
                    "; messages: " + Number(summary, "message_count").ToString("N0", CultureInfo.InvariantCulture) +
                    "; lock waits: " + Number(summary, "lock_wait_count").ToString("N0", CultureInfo.InvariantCulture));
                if (summary.TryGetProperty("frames", out JsonElement frames) && frames.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement set in frames.EnumerateArray().Take(4))
                    {
                        text.Add("- Frames (" + OneLine(Text(set, "name"), 40) + "): " +
                            Number(set, "count").ToString("N0", CultureInfo.InvariantCulture) + ", median " +
                            Milliseconds(Number(set, "median_us")) + ", p95 " + Milliseconds(Number(set, "p95_us")) +
                            ", max " + Milliseconds(Number(set, "max_us")));
                    }
                }
                if (summary.TryGetProperty("memory", out JsonElement memory) && memory.ValueKind == JsonValueKind.Object)
                {
                    text.Add("- Memory: " + Number(memory, "allocs").ToString("N0", CultureInfo.InvariantCulture) + " allocations (" +
                        Bytes(Number(memory, "bytes_allocated")) + "), peak " + Bytes(Number(memory, "peak_bytes")) + ", " +
                        Number(memory, "not_freed_count").ToString("N0", CultureInfo.InvariantCulture) + " not freed at the end (" +
                        Bytes(Number(memory, "not_freed_bytes")) + "); call stacks " +
                        (run.StackDepth == 0 ? "off" : run.StackDepth.ToString(CultureInfo.InvariantCulture) + " frames deep"));
                }
                if (summary.TryGetProperty("zones", out JsonElement zones) && zones.ValueKind == JsonValueKind.Array &&
                    zones.GetArrayLength() > 0)
                {
                    text.Add("");
                    text.Add("## Where the time went (time of their own, the calls they make left out)");
                    text.Add("");
                    text.Add("| Zone | Where | Calls | Own | Total | Longest |");
                    text.Add("|---|---|---:|---:|---:|---:|");
                    foreach (JsonElement zone in zones.EnumerateArray().Take(12))
                    {
                        double line = Number(zone, "line");
                        text.Add("| " + Cell(Text(zone, "name"), 48) + " | " + Cell(Path.GetFileName(Text(zone, "file")), 40) +
                            (line > 0 ? ":" + line.ToString("0", CultureInfo.InvariantCulture) : "") + " | " +
                            Number(zone, "count").ToString("N0", CultureInfo.InvariantCulture) + " | " +
                            Milliseconds(Number(zone, "self_us")) + " | " + Milliseconds(Number(zone, "total_us")) + " | " +
                            Milliseconds(Number(zone, "max_us")) + " |");
                    }
                }
            }
        }

        if (problem is not null)
            text.Add("- trace.json: not usable (" + OneLine(problem, 200) + "); the capture has everything");

        FrogDiagnosisLine[] last = lines.TakeLast(8).ToArray();
        if (last.Length > 0)
        {
            text.Add("");
            text.Add("## The last lines it wrote");
            text.Add("");
            foreach (FrogDiagnosisLine line in last)
                text.Add("    " + (line.Error ? "[stderr] " : "") + OneLine(line.Text, 160));
        }

        text.Add("");
        text.Add("## Files");
        text.Add("");
        text.Add("- `" + FrogTracy.CaptureFileName + "`: the whole run; open it in Tracy's viewer, release " + FrogTracy.Version +
            " (zones show the Froglet source, which the capture carries).");
        text.Add("- `" + FrogTracy.TraceFileName + "`: the same run as Chrome trace events, the black box's format, for Scalpel " +
            "and https://ui.perfetto.dev (Docs/TRACY.md says what each event is).");
        text.Add("- `" + FrogTracy.LogsFileName + "`: " + lines.Count.ToString("N0", CultureInfo.InvariantCulture) +
            " lines the program wrote (standard output and error).");
        if (text.Count > MaxSummaryLines)
            text.RemoveRange(MaxSummaryLines, text.Count - MaxSummaryLines);
        return string.Join('\n', text) + "\n";
    }

    /// <summary>
    /// Writes the report's text files into <paramref name="folder"/> (which holds the capture and the export
    /// already), the marker last, as the engine does: a folder without its marker is not a report.
    /// </summary>
    public static void Write(string folder, FrogDiagnosisRun run, IReadOnlyList<FrogDiagnosisLine> lines, string? exportProblem = null)
    {
        Directory.CreateDirectory(folder);
        string tracePath = Path.Combine(folder, FrogTracy.TraceFileName);
        string? trace = null;
        if (File.Exists(tracePath))
        {
            try
            {
                trace = File.ReadAllText(tracePath);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                exportProblem ??= exception.Message;
            }
        }
        else
        {
            exportProblem ??= "it was not written";
        }
        File.WriteAllText(Path.Combine(folder, FrogTracy.LogsFileName), Logs(lines));
        File.WriteAllText(Path.Combine(folder, FrogTraceReports.SummaryFileName), Summary(run, trace, lines, exportProblem));
        File.WriteAllText(Path.Combine(folder, FrogTraceReports.MarkerFileName), "frog-trace-report 1\n");
    }

    private static string Text(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out JsonElement value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

    private static double Number(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out JsonElement value) &&
        value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double number) && double.IsFinite(number)
            ? number
            : 0;

    private static string Milliseconds(double microseconds) =>
        (microseconds / 1000).ToString(microseconds >= 100_000 ? "N0" : microseconds >= 1000 ? "0.0" : "0.000",
            CultureInfo.InvariantCulture) + " ms";

    private static string Seconds(double seconds) => seconds.ToString("0.00", CultureInfo.InvariantCulture) + " s";

    private static string Bytes(double bytes) =>
        bytes >= 1024 * 1024 ? (bytes / (1024 * 1024)).ToString("0.0", CultureInfo.InvariantCulture) + " MiB"
        : bytes >= 1024 ? (bytes / 1024).ToString("0.0", CultureInfo.InvariantCulture) + " KiB"
        : bytes.ToString("0", CultureInfo.InvariantCulture) + " B";

    /// <summary>A table cell: one line, no pipe, cut.</summary>
    private static string Cell(string text, int limit) => OneLine(text, limit).Replace('|', '/');

    /// <summary>One line: control characters as spaces, cut at <paramref name="limit"/> characters with an ellipsis.</summary>
    internal static string OneLine(string text, int limit)
    {
        StringBuilder line = new(Math.Min(text.Length, limit + 1));
        foreach (char c in text)
        {
            if (line.Length == limit)
            {
                line.Append('…');
                break;
            }
            line.Append(char.IsControl(c) ? ' ' : c);
        }
        return line.ToString();
    }
}
