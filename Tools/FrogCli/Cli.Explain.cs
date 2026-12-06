using System.Text.Json;
using Froglet.Packages;

namespace Froglet.Cli;

internal sealed partial class Cli
{
    // ───────────────────────────── explain ─────────────────────────────

    /// <summary>
    /// <c>frog explain &lt;CODE&gt; [--json]</c>: what a diagnostic means, how to fix it, and — for the common
    /// codes — a program that reports it next to the same program fixed. Without a code, the codes explained.
    /// </summary>
    private int Explain()
    {
        bool json = _args.Flag("json");
        if (_args.Positionals.Count == 0)
            return json ? ExplainAllJson() : ExplainList();
        if (_args.Positionals.Count > 1)
            throw new CliUsageException($"one code at a time: frog explain {_args.Positionals[0]}");

        string argument = _args.Positionals[0];
        string code = FrogDiagnosticCatalog.Normalize(argument) ?? throw new CliUsageException(
            $"'{argument}' is not a diagnostic code. Codes look like FLET1202 (or just 1202).");
        FrogDiagnosticExplanation? explanation = FrogDiagnosticCatalog.Find(code);
        if (explanation is null)
        {
            IReadOnlyList<string> near = FrogDiagnosticCatalog.Near(code);
            if (json)
            {
                WriteJson(writer =>
                {
                    writer.WriteStartObject();
                    writer.WriteString("code", code);
                    writer.WriteString("error", "unknown code");
                    writer.WriteStartArray("near");
                    foreach (string candidate in near)
                        writer.WriteStringValue(candidate);
                    writer.WriteEndArray();
                    writer.WriteEndObject();
                });
                return FailureExitCode;
            }
            Fail($"{code} is not a code Froglet emits",
                near.Count == 0 ? null : "Did you mean " + string.Join(", ", near) + "?",
                "frog explain lists the codes that come with examples.");
            return FailureExitCode;
        }

        if (json)
        {
            WriteJson(writer => WriteExplanation(writer, explanation));
            return 0;
        }

        string stage = explanation.Stage == FrogDiagnosticStage.Runtime ? "reported while the program runs" : "reported while compiling";
        _out.Line();
        _out.Line(_out.Bold(_out.Yellow(explanation.Code)) + "  " + _out.Bold(explanation.Family) + _out.Dim(" · " + stage));
        _out.Line();
        int width = Math.Clamp(_out.Width - 6, 40, 96);
        _out.Line(Indent(Wrap(explanation.Reason, width), "  "));
        _out.Line();
        _out.Line("  " + _out.Bold(_out.Green("How to fix")));
        _out.Line(Indent(Wrap(explanation.Help, width - 2), "    "));
        if (explanation.HasExamples)
        {
            ShowExample("Fails", explanation.Bad!, _out.Red);
            ShowExample("Works", explanation.Good!, _out.Green);
        }
        else
        {
            _out.Line();
            _out.Line(_out.Dim("  No worked example for this code yet: the compiler's message describes the case."));
        }
        _out.Line();
        return 0;
    }

    private void ShowExample(string title, string example, Func<string, string> paint)
    {
        _out.Line();
        _out.Line("  " + _out.Bold(paint(title)));
        foreach ((string? file, string source) in SplitExample(example))
        {
            if (file is not null)
                _out.Line("    " + _out.Dim(file));
            string[] lines = source.TrimEnd('\n').Split('\n');
            int numberWidth = lines.Length.ToString(System.Globalization.CultureInfo.InvariantCulture).Length;
            for (int index = 0; index < lines.Length; index++)
            {
                string number = (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture).PadLeft(numberWidth);
                _out.Line("    " + _out.Dim(number + (_out.Interactive ? " │ " : " | ")) + lines[index]);
            }
        }
    }

    /// <summary>The files of an example: <c>(null, source)</c> for a single file, else one pair per file.</summary>
    internal static IReadOnlyList<(string? File, string Source)> SplitExample(string example)
    {
        if (!example.StartsWith(FrogDiagnosticCatalog.FileMarker, StringComparison.Ordinal))
            return [(null, example)];
        List<(string?, string)> files = [];
        foreach (string chunk in example.Split(FrogDiagnosticCatalog.FileMarker, StringSplitOptions.RemoveEmptyEntries))
        {
            int newline = chunk.IndexOf('\n');
            files.Add((chunk[..newline].Trim(), chunk[(newline + 1)..]));
        }
        return files;
    }

    private int ExplainList()
    {
        _out.Line();
        _out.Line(_out.Bold("Codes explained by hand") + _out.Dim(" · frog explain <code> for one of them"));
        foreach (IGrouping<string, FrogDiagnosticExplanation> family in FrogDiagnosticCatalog.Documented.GroupBy(entry => entry.Family))
        {
            _out.Line();
            _out.Line("  " + _out.Bold(_out.Green(family.Key)));
            foreach (FrogDiagnosticExplanation entry in family)
            {
                string summary = Terminal.Truncate(entry.Reason, Math.Max(30, _out.Width - 16));
                _out.Line("    " + _out.Yellow(entry.Code) + "  " + summary);
            }
        }
        _out.Line();
        int withExamples = FrogDiagnosticCatalog.Documented.Count(entry => entry.HasExamples);
        _out.Line(_out.Dim($"  {FrogDiagnosticCatalog.Documented.Count} codes explained by hand, {withExamples} with examples; " +
            $"every one of the {FrogDiagnosticCatalog.KnownCodes.Count} codes Froglet emits has an explanation."));
        _out.Line();
        return 0;
    }

    private static int ExplainAllJson()
    {
        WriteJson(writer =>
        {
            writer.WriteStartArray();
            foreach (string code in FrogDiagnosticCatalog.KnownCodes)
                WriteExplanation(writer, FrogDiagnosticCatalog.Find(code)!);
            writer.WriteEndArray();
        });
        return 0;
    }

    private static void WriteExplanation(Utf8JsonWriter writer, FrogDiagnosticExplanation explanation)
    {
        writer.WriteStartObject();
        writer.WriteString("code", explanation.Code);
        writer.WriteString("family", explanation.Family);
        writer.WriteString("stage", explanation.Stage == FrogDiagnosticStage.Runtime ? "runtime" : "compile");
        writer.WriteString("reason", explanation.Reason);
        writer.WriteString("help", explanation.Help);
        if (explanation.HasExamples)
        {
            writer.WriteString("failing", explanation.Bad);
            writer.WriteString("fixed", explanation.Good);
        }
        else
        {
            writer.WriteNull("failing");
            writer.WriteNull("fixed");
        }
        writer.WriteEndObject();
    }

    private static void WriteJson(Action<Utf8JsonWriter> write)
    {
        using MemoryStream buffer = new();
        using (Utf8JsonWriter writer = new(buffer, new JsonWriterOptions
               {
                   Indented = true,
                   Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
               }))
        {
            write(writer);
        }
        Console.Out.Write(System.Text.Encoding.UTF8.GetString(buffer.ToArray()) + "\n");
    }

    /// <summary>The hint after a failed compilation: frog explain for the first error that has an example.</summary>
    private static string? ExplainHint(IEnumerable<Froglet.Diagnostics.Diagnostic> diagnostics) =>
        diagnostics
            .Where(diagnostic => diagnostic.Severity == Froglet.Diagnostics.FletDiagnosticSeverity.Error)
            .Select(diagnostic => FrogDiagnosticCatalog.Find(diagnostic.Code))
            .FirstOrDefault(explanation => explanation is { HasExamples: true }) is { } found
            ? $"frog explain {found.Code} shows why, with an example and its fix."
            : null;
}
