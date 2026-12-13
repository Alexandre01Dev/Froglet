using System.Text.RegularExpressions;
using Froglet.Diagnostics;
using Froglet.Extensions;
using Froglet.Lexing;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Parsing;

internal sealed partial class Parser
{
    /// <summary>
    /// Parses <paramref name="generated"/> (the Froglet a <c>froglet</c> lowering answered) as statements of
    /// <paramref name="module"/>, every token placed at <paramref name="anchor"/>: what the compiler later says about
    /// them points at the construct the text came from, never past the end of the file. The text is lexed and parsed
    /// as any source is, with no extension syntax; its own lexing and parsing errors come back in
    /// <paramref name="diagnostics"/> at the anchor, each with its line and column in the generated text.
    /// </summary>
    /// <remarks>
    /// The tokens all sit on the anchor's line: a <c>{</c> after a call's <c>)</c> opens a trailing block even where
    /// the generated text puts it on the next line. A source marker <c>/*@N*/</c> in the generated text says that the
    /// text after it, up to the next marker (<c>/*@*/</c> ends one), was copied from offset N of the construct, which
    /// is <paramref name="constructLength"/> characters long: its tokens keep their place in the module, so what the
    /// compiler says about the user's own code points at it. <paramref name="syntax"/> is the extension syntax the text
    /// may use, the module's own, so that a construct nested in copied code is parsed and lowered too.
    /// </remarks>
    internal static IReadOnlyList<StatementSyntax>? ParseAnchored(
        SourceText module,
        string generated,
        int anchor,
        DiagnosticBag diagnostics,
        string origin,
        FletFreshNames? names,
        FletActiveSyntaxSet syntax,
        int constructLength,
        FletSourceMap? grammarMap)
    {
        object expansion = new();
        List<(int Start, int End, int Offset)> copied = grammarMap is null
            ? CopiedSegments(generated, constructLength)
            : grammarMap.Segments.Where(s => s.Verbatim)
                .Select(s => (s.Generated.Start, s.Generated.End, s.Source.Start)).ToList();
        // Positions never go back, so that every node's span has its end after its start: a generated token after
        // copied code sits where that code ended, and copied code written out of order sits after what precedes it.
        int last = anchor;
        int PositionOf(int position)
        {
            int placed = anchor;
            foreach ((int start, int end, int offset) in copied)
            {
                if (position >= start && position < end && offset + position - start < constructLength)
                {
                    placed = anchor + offset + position - start;
                    break;
                }
            }
            last = Math.Max(last, placed);
            return last;
        }

        SourceText text = SourceText.From(generated, module.FilePath);
        Lexer lexer = new(text);
        IReadOnlyList<SyntaxToken> lexed = lexer.LexAll();
        TextSpan at = new(Math.Min(anchor, Math.Max(0, module.Length - 1)), Math.Min(1, module.Length));
        foreach (Diagnostic diagnostic in lexer.Diagnostics)
            diagnostics.Report(diagnostic.Code, Locate(text, diagnostic, origin), module, at);
        if (lexer.Diagnostics.Count > 0)
            return null;

        List<SyntaxToken> tokens = new(lexed.Count);
        foreach (SyntaxToken token in lexed)
        {
            SyntaxToken generatedToken = names is not null && token.Kind == SyntaxKind.IdentifierToken &&
                token.Text.StartsWith("__local_", StringComparison.Ordinal) &&
                !copied.Any(s => token.Position >= s.Start && token.Position < s.End)
                ? new SyntaxToken(token.Kind, token.Position, names.Local(expansion, token.Text))
                : token;
            SyntaxToken? placed = Place(generatedToken, module.Length, PositionOf);
            if (placed is null)
            {
                diagnostics.Report(
                    FletPackageCodes.ExpansionBudget,
                    $"{origin} writes a token of {token.Text.Length} characters, longer than this file: write it shorter.",
                    module,
                    at);
                return null;
            }
            tokens.Add(placed);
        }

        Parser parser = new(module, tokens, syntax);
        parser.InitializeStates();
        CompilationUnitSyntax unit = parser.ParseCompilationUnit();
        // The parser's errors point at the anchor: the generated text's own position goes in the message.
        Parser located = new(text);
        located.ParseCompilationUnit();
        Diagnostic[] own = located.Diagnostics.ToArray();
        Diagnostic[] anchored = parser.Diagnostics.ToArray();
        for (int index = 0; index < anchored.Length; index++)
        {
            string message = index < own.Length && own[index].Code == anchored[index].Code
                ? Locate(text, own[index], origin)
                : $"{origin}: {anchored[index].Message}";
            diagnostics.Report(anchored[index].Code, message, module, at);
        }
        return anchored.Length > 0 ? null : unit.Statements;
    }

    // The editor keeps user-facing names. Only keyword aliases and erased directives change this token stream.
    internal static SyntaxTree ParseProjectBuffer(SourceText prepared, FletSourceMap map, FletActiveSyntaxSet syntax)
    {
        SourceText original = map.Source;
        Lexer lexer = new(prepared);
        List<SyntaxToken> tokens = [];
        int Anchor(int position) => map.TryMapToSource(new(position, 0), out var span) ? span.Start : original.Length;
        foreach (var token in lexer.LexAll())
        {
            if (token.Kind != SyntaxKind.IdentifierToken && map.TryMapToSource(token.Span, out var span) &&
                span.Length != token.Span.Length)
                tokens.Add(new SyntaxToken(token.Kind, span.Start, original.GetText(span), token.Value));
            else
                tokens.Add(Place(token, original.Length, Anchor) ?? new SyntaxToken(token.Kind, Anchor(token.Position), ""));
        }
        Parser parser = new(original, tokens, syntax);
        parser.InitializeStates();
        CompilationUnitSyntax root = parser.ParseCompilationUnit();
        return SyntaxTree.FromLoweredRoot(original, root, [.. lexer.Diagnostics.Select(map.Remap), .. parser.Diagnostics]);
    }

    private static string Locate(SourceText text, Diagnostic diagnostic, string origin)
    {
        TextPosition position = text.GetPosition(Math.Min(diagnostic.Span.Start, text.Length));
        return $"{origin}, line {position.Line} column {position.Column}: {diagnostic.Message}";
    }

    /// <summary>The segments of <paramref name="generated"/> that source markers say were copied, with their offset.</summary>
    private static List<(int Start, int End, int Offset)> CopiedSegments(string generated, int constructLength)
    {
        List<(int Start, int End, int Offset)> segments = [];
        if (constructLength == 0)
            return segments;
        MatchCollection markers = SourceMarker().Matches(generated);
        for (int index = 0; index < markers.Count; index++)
        {
            Match marker = markers[index];
            if (marker.Groups[1].Length == 0 || !int.TryParse(marker.Groups[1].Value, out int offset))
                continue;
            int end = index + 1 < markers.Count ? markers[index + 1].Index : generated.Length;
            segments.Add((marker.Index + marker.Length, end, offset));
        }
        return segments;
    }

    [GeneratedRegex(@"/\*@([0-9]{0,9})\*/")]
    private static partial Regex SourceMarker();

    private static SyntaxToken? Place(SyntaxToken token, int sourceLength, Func<int, int> anchorOf)
    {
        if (token.Text.Length > sourceLength)
            return null;
        int position = Math.Max(0, Math.Min(anchorOf(token.Position), sourceLength - token.Text.Length));
        object? value = token.Value;
        if (value is InterpolatedStringTokenValue interpolated)
        {
            List<InterpolatedStringTokenPart> parts = new(interpolated.Parts.Count);
            foreach (InterpolatedStringTokenPart part in interpolated.Parts)
            {
                switch (part)
                {
                    case InterpolatedStringTextTokenPart textPart:
                        parts.Add(textPart with { Span = new TextSpan(position, 0) });
                        break;
                    case InterpolatedStringExpressionTokenPart expression:
                        List<SyntaxToken> inner = new(expression.Tokens.Count);
                        foreach (SyntaxToken innerToken in expression.Tokens)
                        {
                            SyntaxToken? placedInner = Place(innerToken, sourceLength, anchorOf);
                            if (placedInner is null)
                                return null;
                            inner.Add(placedInner);
                        }
                        parts.Add(new InterpolatedStringExpressionTokenPart(
                            inner,
                            new TextSpan(position, 0),
                            new TextSpan(position, 0)));
                        break;
                }
            }
            value = new InterpolatedStringTokenValue(parts);
        }
        return new SyntaxToken(token.Kind, position, token.Text, value);
    }
}
