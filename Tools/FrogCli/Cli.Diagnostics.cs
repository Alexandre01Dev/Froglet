using System.Text;
using Froglet.Diagnostics;
using Froglet.Runtime;
using Froglet.Text;

namespace Froglet.Cli;

internal sealed partial class Cli
{
    // ───────────────────────────── diagnostics ─────────────────────────────

    private readonly Dictionary<string, string[]?> _sourceLines = new(StringComparer.Ordinal);

    /// <summary>Whether a problem was printed already: the next one is separated from it by a blank line.</summary>
    private bool _problemPrinted;

    /// <summary>
    /// Prints compiler diagnostics on standard error, each with the source line it points at:
    /// <code>
    /// error FLET1102: Expected an expression, found ';'.
    ///   --> main.flet:1:9
    ///    |
    ///  1 | var x = ;
    ///    |         ^
    /// </code>
    /// </summary>
    /// <returns>How many are errors.</returns>
    private int PrintDiagnostics(IEnumerable<Diagnostic> diagnostics)
    {
        int errors = 0;
        foreach (Diagnostic diagnostic in diagnostics)
        {
            if (diagnostic.Severity == FletDiagnosticSeverity.Error)
                errors++;
            string label = diagnostic.Severity switch
            {
                FletDiagnosticSeverity.Error => _out.Bold(_out.Red("error")),
                FletDiagnosticSeverity.Warning => _out.Bold(_out.Yellow("warning")),
                FletDiagnosticSeverity.Information => _out.Bold(_out.Cyan("info")),
                _ => _out.Bold(_out.Cyan("hint"))
            };
            PrintProblem(label, diagnostic.Code, diagnostic.Message, diagnostic.FilePath, diagnostic.Position,
                diagnostic.Span, diagnostic.Severity == FletDiagnosticSeverity.Error);
            if (diagnostic.Help is { Length: > 0 } help)
                _out.Error("  " + _out.Cyan("= ") + "help: " + help);
            foreach (string note in diagnostic.Notes)
                _out.Error("  " + _out.Cyan("= ") + "note: " + note);
        }
        return errors;
    }

    /// <summary>A runtime error (a failed test, a crashed program) in the same shape as a diagnostic.</summary>
    private void PrintRuntimeError(FletRuntimeError error, string indent = "")
    {
        PrintProblem(_out.Bold(_out.Red("error")), error.Code, error.Message, error.FilePath, error.Position, error.Span,
            isError: true, indent);
    }

    private void PrintProblem(string label, string code, string message, string filePath, TextPosition position,
        TextSpan span, bool isError, string indent = "")
    {
        if (_problemPrinted && indent.Length == 0)
            _out.Error();
        _problemPrinted = true;
        _out.Error(indent + label + " " + _out.Dim(code) + ": " + _out.Bold(message));
        if (string.IsNullOrEmpty(filePath))
            return;
        string location = $"{RelativePath(filePath)}:{position.Line}:{position.Column}";
        string? line = SourceLine(filePath, position.Line);
        int width = position.Line.ToString(System.Globalization.CultureInfo.InvariantCulture).Length;
        _out.Error(indent + new string(' ', width + 1) + _out.Cyan("--> ") + location);
        if (line is null || position.Line <= 0)
            return;

        // Tabs become one space each so the caret lands under the right column.
        string shown = line.Replace('\t', ' ').TrimEnd();
        int column = Math.Clamp(position.Column - 1, 0, shown.Length);
        int length = Math.Clamp(span.Length, 1, Math.Max(1, shown.Length - column));
        string caret = new string(' ', column) + new string('^', length);
        _out.Error(indent + new string(' ', width + 1) + _out.Cyan("|"));
        _out.Error(indent + _out.Cyan(position.Line.ToString(System.Globalization.CultureInfo.InvariantCulture) + " | ") + shown);
        _out.Error(indent + Gutter(width) + (isError ? _out.Red(caret) : _out.Yellow(caret)));
    }

    private string Gutter(int width) => new string(' ', width + 1) + _out.Cyan("| ");

    private string? SourceLine(string path, int line)
    {
        if (!_sourceLines.TryGetValue(path, out string[]? lines))
        {
            try
            {
                lines = File.ReadAllText(path, Encoding.UTF8).Replace("\r\n", "\n").Split('\n');
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                lines = null;
            }
            _sourceLines[path] = lines;
        }
        return lines is not null && line >= 1 && line <= lines.Length ? lines[line - 1] : null;
    }

    /// <summary>A path relative to the current folder when it is below it, else shortened under ~.</summary>
    private static string RelativePath(string path)
    {
        string full = Path.GetFullPath(path);
        string relative = Path.GetRelativePath(Environment.CurrentDirectory, full);
        return relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative)
            ? DisplayPath(full)
            : relative;
    }
}
