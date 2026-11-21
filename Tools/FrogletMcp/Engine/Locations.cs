using System.Text.Json.Nodes;
using Froglet.Diagnostics;
using Froglet.Text;

namespace Froglet.LanguageServer.Mcp.Engine;

/// <summary>
/// Turns spans into the positions an agent reads: absolute paths, 1-based lines and columns (columns count
/// UTF-16 code units, as the compiler and LSP do), and the text of the line for context.
/// </summary>
/// <remarks>One instance per call: it keeps each file's text so a hundred diagnostics read it once.</remarks>
internal sealed class Locations(FrogletWorkspace workspace)
{
    private readonly Dictionary<string, SourceText?> _texts = new(StringComparer.Ordinal);

    /// <summary>Uses <paramref name="text"/> for <paramref name="filePath"/> instead of the disk (an unsaved buffer).</summary>
    public void Remember(string filePath, SourceText text) => _texts[filePath] = text;

    public SourceText? TextOf(string filePath)
    {
        if (!_texts.TryGetValue(filePath, out SourceText? text))
        {
            string? content = workspace.ReadText(filePath);
            text = content is null ? null : SourceText.From(content, filePath);
            _texts[filePath] = text;
        }
        return text;
    }

    /// <summary>Writes <c>file</c>, <c>line</c>, <c>column</c>, <c>endLine</c>, <c>endColumn</c> (and <c>lineText</c>) into <paramref name="target"/>.</summary>
    public JsonObject Place(JsonObject target, string filePath, TextSpan span, bool withLineText = true)
    {
        target["file"] = filePath;
        SourceText? text = TextOf(filePath);
        if (text is null)
        {
            target["line"] = 1;
            target["column"] = 1;
            target["endLine"] = 1;
            target["endColumn"] = 1;
            return target;
        }

        int start = Math.Clamp(span.Start, 0, text.Length);
        int end = Math.Clamp(span.Start + Math.Max(0, span.Length), start, text.Length);
        TextPosition first = text.GetPosition(start);
        TextPosition last = text.GetPosition(end);
        target["line"] = first.Line;
        target["column"] = first.Column;
        target["endLine"] = last.Line;
        target["endColumn"] = last.Column;
        if (withLineText)
            target["lineText"] = LineText(text, first.Line);
        return target;
    }

    public static string LineText(SourceText text, int line)
    {
        int start = text.GetLineStart(line - 1);
        int end = text.GetLineEnd(line - 1);
        string content = text.GetText(new TextSpan(start, end - start)).TrimEnd('\r', '\n');
        return content.Length > 240 ? content[..240] + "…" : content;
    }

    public static string Severity(FletDiagnosticSeverity severity) => severity switch
    {
        FletDiagnosticSeverity.Error => "error",
        FletDiagnosticSeverity.Warning => "warning",
        FletDiagnosticSeverity.Information => "information",
        _ => "hint",
    };

    /// <summary>The JSON form of one diagnostic, its fixes included.</summary>
    public JsonObject Describe(PlacedDiagnostic placed)
    {
        Diagnostic diagnostic = placed.Diagnostic;
        JsonObject json = new()
        {
            ["code"] = diagnostic.Code,
            ["severity"] = Severity(diagnostic.Severity),
            ["message"] = diagnostic.Message,
        };
        Place(json, placed.FilePath, diagnostic.Span);
        if (!string.IsNullOrWhiteSpace(diagnostic.Help))
            json["help"] = diagnostic.Help;
        if (diagnostic.Notes.Count > 0)
            json["notes"] = new JsonArray(diagnostic.Notes.Select(note => (JsonNode)JsonValue.Create(note)).ToArray());
        if (diagnostic.Fixes.Count > 0)
        {
            json["fixes"] = new JsonArray(diagnostic.Fixes.Select(fix => (JsonNode)new JsonObject
            {
                ["title"] = fix.Title,
                ["edits"] = new JsonArray(fix.Edits.Select(edit => (JsonNode)DescribeEdit(placed.FilePath, edit)).ToArray()),
            }).ToArray());
        }
        return json;
    }

    public JsonObject DescribeEdit(string diagnosticFile, FletDiagnosticEdit edit)
    {
        string file = EditFile(diagnosticFile, edit);
        JsonObject json = Place(new JsonObject(), file, edit.Span, withLineText: false);
        json["newText"] = edit.NewText;
        return json;
    }

    /// <summary>The file an edit applies to: its own when it names a real one, the diagnostic's otherwise.</summary>
    public static string EditFile(string diagnosticFile, FletDiagnosticEdit edit)
    {
        if (string.IsNullOrEmpty(edit.FilePath) || edit.FilePath is ['<', .., '>'])
            return diagnosticFile;
        try
        {
            return Path.GetFullPath(edit.FilePath);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return diagnosticFile;
        }
    }
}
