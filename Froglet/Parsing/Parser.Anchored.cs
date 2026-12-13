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
    /// the generated text puts it on the next line.
    /// </remarks>
    internal static IReadOnlyList<StatementSyntax>? ParseAnchored(
        SourceText module,
        string generated,
        int anchor,
        DiagnosticBag diagnostics,
        string origin,
        FletFreshNames? names,
        object expansion)
    {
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
                token.Text.StartsWith("__local_", StringComparison.Ordinal)
                ? new SyntaxToken(token.Kind, token.Position, names.Local(expansion, token.Text))
                : token;
            SyntaxToken? placed = Place(generatedToken, module.Length, anchor);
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

        Parser parser = new(module, tokens, FletActiveSyntaxSet.Empty);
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

    private static string Locate(SourceText text, Diagnostic diagnostic, string origin)
    {
        TextPosition position = text.GetPosition(Math.Min(diagnostic.Span.Start, text.Length));
        return $"{origin}, line {position.Line} column {position.Column}: {diagnostic.Message}";
    }

    private static SyntaxToken? Place(SyntaxToken token, int sourceLength, int anchor)
    {
        if (token.Text.Length > sourceLength)
            return null;
        int position = Math.Max(0, Math.Min(anchor, sourceLength - token.Text.Length));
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
                            SyntaxToken? placedInner = Place(innerToken, sourceLength, anchor);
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
