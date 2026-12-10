using Froglet.Diagnostics;
using Froglet.LanguageServer.Documents;
using Froglet.Text;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using FrogletDiagnostic = Froglet.Diagnostics.Diagnostic;
using LspDiagnostic = OmniSharp.Extensions.LanguageServer.Protocol.Models.Diagnostic;
using LspRange = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Froglet.LanguageServer.Analysis;

/// <summary>Converts Froglet diagnostics into the shape an editor draws.</summary>
public static class DiagnosticTranslator
{
    /// <summary>The <c>source</c> field editors show beside each squiggle.</summary>
    public const string Source = "froglet";

    /// <summary>
    /// Converts one diagnostic, using <paramref name="coordinates"/> for the file it belongs to.
    /// </summary>
    public static LspDiagnostic Translate(FrogletDiagnostic diagnostic, TextCoordinates coordinates)
    {
        ((int Line, int Character) start, (int Line, int Character) end) =
            coordinates.ToRange(EnsureVisible(diagnostic.Span, coordinates));

        return new LspDiagnostic
        {
            Range = new LspRange(
                new Position(start.Line, start.Character),
                new Position(end.Line, end.Character)),
            Severity = diagnostic.Severity switch
            {
                FletDiagnosticSeverity.Warning => DiagnosticSeverity.Warning,
                FletDiagnosticSeverity.Information => DiagnosticSeverity.Information,
                FletDiagnosticSeverity.Hint => DiagnosticSeverity.Hint,
                _ => DiagnosticSeverity.Error
            },
            Code = diagnostic.Code,
            Source = Source,
            Message = FormatMessage(diagnostic),
            Tags = diagnostic.Code == Language.AutoImportHelper.UnusedImportCode
                ? new Container<DiagnosticTag>(DiagnosticTag.Unnecessary)
                : null,
        };
    }

    /// <summary>
    /// Widens an empty span to one character.
    /// </summary>
    /// <remarks>
    /// A zero-width range draws nothing in most editors, so a diagnostic reported at a single
    /// point — "expected X here" — would be invisible. One character wide is the smallest
    /// thing a user can actually see and click.
    /// </remarks>
    private static string FormatMessage(FrogletDiagnostic diagnostic)
    {
        List<string> parts = [diagnostic.Message];
        if (!string.IsNullOrWhiteSpace(diagnostic.Help))
            parts.Add($"help: {diagnostic.Help}");
        parts.AddRange(diagnostic.Notes.Select(note => $"note: {note}"));
        return string.Join(Environment.NewLine, parts);
    }

    private static TextSpan EnsureVisible(TextSpan span, TextCoordinates coordinates)
    {
        if (span.Length > 0)
            return span;

        (int line, int character) = coordinates.ToPosition(span.Start);
        int lineEndOffset = coordinates.ToOffset(line, int.MaxValue);

        return span.Start < lineEndOffset
            ? new TextSpan(span.Start, 1)
            : new TextSpan(Math.Max(0, span.Start - 1), Math.Min(1, span.Start));
    }
}
