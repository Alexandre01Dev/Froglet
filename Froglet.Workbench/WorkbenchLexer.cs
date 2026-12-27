using System.Text.RegularExpressions;
using Froglet.Syntax;
using Froglet.Text;
using FrogletLexer = Froglet.Lexing.Lexer;

namespace Froglet.Workbench;

/// <summary>What a token of a source file is.</summary>
public enum WorkbenchTokenKind
{
    /// <summary>A token a mode declares.</summary>
    Declared,

    /// <summary>Froglet handed to Froglet's own lexer (<c>froglet.expression</c>…): copied verbatim when lowered.</summary>
    Froglet,

    /// <summary>The end of the file.</summary>
    EndOfFile,
}

/// <summary>A token of a source file.</summary>
/// <param name="Kind">Token category.</param>
/// <param name="Span">Range in the source file.</param>
/// <param name="Text">Original spelling.</param>
/// <param name="SemanticType">Semantic token class when declared.</param>
/// <param name="Name">The declared name, <c>froglet.expression</c> and the like, or <c>EOF</c>.</param>
public sealed record WorkbenchToken(string Name, WorkbenchTokenKind Kind, TextSpan Span, string Text, string? SemanticType)
{
    public override string ToString() => $"{Name} '{Text}' @{Span.Start}";
}

/// <summary>A diagnostic of the workbench, in the source file.</summary>
public sealed record WorkbenchDiagnostic(string Code, string Message, TextSpan Span);

/// <summary>The diagnostic codes of the workbench.</summary>
public static class WorkbenchCodes
{
    /// <summary>The language declaration could not be read.</summary>
    public const string Declaration = "FLW1000";

    /// <summary>A character no token of the current mode reads, or Froglet that is not closed.</summary>
    public const string Lexical = "FLW1001";

    /// <summary>The text does not match the grammar.</summary>
    public const string Syntax = "FLW1002";

    /// <summary>A reference names nothing of its kind in scope.</summary>
    public const string Unresolved = "FLW1101";

    /// <summary>A second definition of a unique name.</summary>
    public const string Duplicate = "FLW1102";

    /// <summary>A name the lowering would put where Froglet expects an identifier, and Froglet cannot take it.</summary>
    public const string BadName = "FLW1103";

    /// <summary>The lowering produced more than its cap.</summary>
    public const string Output = "FLW1201";
}

/// <summary>
/// Turns a source file into tokens with the modes of its declaration (§3.3): longest match, a literal before a pattern
/// of the same length, then declaration order; a mode stack; Froglet handed to Froglet's lexer up to its closing text.
/// </summary>
public static class WorkbenchLexer
{
    public const int MaximumModeDepth = 64;

    public static (IReadOnlyList<WorkbenchToken> Tokens, IReadOnlyList<WorkbenchToken> Trivia) Lex(
        LanguageDeclaration language, SourceText source, List<WorkbenchDiagnostic> diagnostics)
    {
        string text = source.ToString();
        List<WorkbenchToken> tokens = [];
        List<WorkbenchToken> trivia = [];
        Stack<string> modes = new();
        modes.Push(LanguageDeclaration.DefaultMode);
        int position = 0;
        int badStart = -1;
        int ignoredPushes = 0;

        void FlushBad(int end)
        {
            if (badStart < 0)
                return;
            diagnostics.Add(new WorkbenchDiagnostic(WorkbenchCodes.Lexical,
                $"'{Shorten(text[badStart..end])}' is not a token of this language here (mode {modes.Peek()})",
                TextSpan.FromBounds(badStart, end)));
            badStart = -1;
        }

        while (position < text.Length)
        {
            ModeDeclaration mode = language.Modes[modes.Peek()];
            (TokenDeclaration? best, int bestLength) = Longest(mode, text, position);
            if (best is null)
            {
                if (badStart < 0)
                    badStart = position;
                position++;
                continue;
            }
            FlushBad(position);

            TextSpan span = new(position, bestLength);
            WorkbenchToken read = new(best.Name, WorkbenchTokenKind.Declared, span, text.Substring(position, bestLength), best.SemanticType);
            position += bestLength;
            if (best.Skip)
            {
                if (best.SemanticType is not null)
                    trivia.Add(read);
                continue;
            }
            tokens.Add(read);

            switch (best.Action)
            {
                case ModeAction.Push:
                    // Past the cap the mode stays as it is, and the pop that answers the push is ignored: the rest is
                    // still lexed, and the tokens still end with EOF.
                    if (modes.Count >= MaximumModeDepth)
                    {
                        if (ignoredPushes == 0)
                        {
                            diagnostics.Add(new WorkbenchDiagnostic(WorkbenchCodes.Lexical,
                                $"modes nest deeper than {MaximumModeDepth}", span));
                        }
                        ignoredPushes++;
                        break;
                    }
                    modes.Push(best.Target!);
                    break;
                case ModeAction.Pop:
                    if (ignoredPushes > 0)
                        ignoredPushes--;
                    else if (modes.Count > 1)
                        modes.Pop();
                    break;
                case ModeAction.PushFroglet:
                    position = ReadFroglet(best, source, text, position, tokens, diagnostics);
                    break;
            }
        }
        FlushBad(position);
        tokens.Add(new WorkbenchToken("EOF", WorkbenchTokenKind.EndOfFile, new TextSpan(text.Length, 0), "", null));
        return (tokens, trivia);
    }

    /// <summary>
    /// The token a mode reads at <paramref name="position"/>: the longest match; at equal length a quoted text wins over
    /// a pattern, else the first declared. Null when none matches.
    /// </summary>
    internal static (TokenDeclaration? Token, int Length) Longest(ModeDeclaration mode, string text, int position)
    {
        TokenDeclaration? best = null;
        int bestLength = 0;
        foreach (TokenDeclaration token in mode.Tokens)
        {
            int length = MatchLength(token, text, position);
            if (length <= 0)
                continue;
            bool better = length > bestLength ||
                          (length == bestLength && token.Literal is not null && best!.Literal is null);
            if (better)
            {
                best = token;
                bestLength = length;
            }
        }
        return (best, bestLength);
    }

    private static int MatchLength(TokenDeclaration token, string text, int position)
    {
        if (token.Literal is { } literal)
            return string.CompareOrdinal(text, position, literal, 0, literal.Length) == 0 ? literal.Length : 0;
        Match match = token.Pattern!.Match(text, position, text.Length - position);
        return match.Success ? match.Length : 0;
    }

    /// <summary>
    /// Froglet from <paramref name="start"/> up to the declared closing text at nesting depth zero, read with
    /// Froglet's own lexer so that strings, interpolation and comments inside it are Froglet's.
    /// </summary>
    private static int ReadFroglet(TokenDeclaration opener, SourceText source, string text, int start,
        List<WorkbenchToken> tokens, List<WorkbenchDiagnostic> diagnostics)
    {
        string until = opener.Until!;
        // Lexed in place: a copy of the rest of the file for each hole would make a file of many holes quadratic.
        FrogletLexer lexer = new(source, start, source.Length);
        int depth = 0;
        int end = text.Length;
        bool closed = false;
        while (true)
        {
            SyntaxToken token = lexer.Lex();
            if (token.Kind == SyntaxKind.EndOfFileToken)
                break;
            string tokenText = token.Text;
            if (depth == 0 && tokenText == until)
            {
                end = token.Position;
                closed = true;
                break;
            }
            switch (token.Kind)
            {
                case SyntaxKind.OpenParenthesisToken or SyntaxKind.OpenBraceToken or SyntaxKind.OpenBracketToken:
                    depth++;
                    break;
                case SyntaxKind.CloseParenthesisToken or SyntaxKind.CloseBraceToken or SyntaxKind.CloseBracketToken:
                    depth--;
                    break;
            }
            if (depth < 0)
            {
                end = token.Position;
                break;
            }
        }

        // The Froglet is the text between the opener and the closing text, without the spaces around it.
        int contentStart = start;
        int contentEnd = end;
        while (contentStart < contentEnd && char.IsWhiteSpace(text[contentStart]))
            contentStart++;
        while (contentEnd > contentStart && char.IsWhiteSpace(text[contentEnd - 1]))
            contentEnd--;
        TextSpan span = TextSpan.FromBounds(contentStart, contentEnd);
        tokens.Add(new WorkbenchToken(opener.Target!, WorkbenchTokenKind.Froglet, span, text[contentStart..contentEnd], null));
        if (!closed)
        {
            diagnostics.Add(new WorkbenchDiagnostic(WorkbenchCodes.Lexical,
                $"the Froglet opened by '{opener.Literal ?? opener.Name}' is not closed by '{until}'",
                new TextSpan(Math.Max(0, start - 1), 1)));
        }
        else if (span.Length == 0 && opener.Target == "froglet.expression")
        {
            diagnostics.Add(new WorkbenchDiagnostic(WorkbenchCodes.Lexical,
                "a Froglet expression is expected here", new TextSpan(Math.Max(0, start - 1), 1)));
        }
        return end;
    }

    private static string Shorten(string text) =>
        (text.Length > 24 ? text[..24] + "…" : text).ReplaceLineEndings(" ");
}
