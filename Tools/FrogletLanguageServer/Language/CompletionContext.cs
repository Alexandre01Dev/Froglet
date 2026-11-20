using Froglet.Lexing;
using Froglet.Runtime;
using Froglet.Syntax;

namespace Froglet.LanguageServer.Language;

/// <summary>What the caret is in front of, as far as completion is concerned.</summary>
public enum CompletionPosition
{
    /// <summary>Inside an expression: values, calls, keywords.</summary>
    Expression,

    /// <summary>Where a statement or a member begins, which may be a type-first declaration (<c>Float x = 1</c>).</summary>
    StatementStart,

    /// <summary>Where only a type can be written: an annotation, a return type, a type argument.</summary>
    Type,

    /// <summary>After a dot: a member of the receiver.</summary>
    Member,
}

/// <summary>
/// Classifies a completion offset.
/// </summary>
/// <remarks>
/// <para>
/// Two sources again, each where it is reliable. The <b>tree</b> says whether a colon introduces a type, since the
/// same colon also separates a named argument from its value (<c>f(taille: 3)</c>) and a map key from its value,
/// and only the parser knows which. The <b>tokens</b> say what precedes the caret, which the tree cannot when the
/// user is halfway through a line the parser read as something else: <c>List&lt;Fl</c> at the start of a statement
/// parses as a comparison, not as a type.
/// </para>
/// <para>
/// Everything errs toward offering: a position that is not recognised falls back to <see cref="CompletionPosition.Expression"/>,
/// which is the list the server offered everywhere before it knew any better.
/// </para>
/// </remarks>
public static class CompletionContext
{
    /// <summary>Classifies <paramref name="offset"/> in <paramref name="tree"/>.</summary>
    public static CompletionPosition Classify(SyntaxTree tree, int offset)
    {
        IReadOnlyList<SyntaxNode> path = SyntaxNavigator.PathTo(tree.Root, offset);

        // After a dot, the only sensible answers are members. Offering keywords and locals there is what makes a
        // completion list feel like it is guessing.
        MemberAccessExpressionSyntax? access = SyntaxNavigator.NearestAncestor<MemberAccessExpressionSyntax>(path);
        if (access is not null && offset >= access.DotToken.Span.End)
            return CompletionPosition.Member;

        IReadOnlyList<SyntaxToken> tokens = new Lexer(tree.Text).LexAll();
        int wordIndex = WordAt(tokens, offset);
        int wordStart = wordIndex >= 0 ? tokens[wordIndex].Position : offset;

        if (IsTypePositionInTree(tree.Root, tokens, offset, wordStart) || IsInsideWrittenGeneric(tokens, wordStart))
            return CompletionPosition.Type;

        return IsStatementStart(tokens, wordStart) ? CompletionPosition.StatementStart : CompletionPosition.Expression;
    }

    // The word being typed: an identifier or keyword the caret is inside or just after. A keyword counts because
    // `in` is where `Int` starts.
    private static int WordAt(IReadOnlyList<SyntaxToken> tokens, int offset)
    {
        for (int index = 0; index < tokens.Count; index++)
        {
            SyntaxToken token = tokens[index];
            if (token.Position >= offset)
                break;

            if (token.Text.Length > 0 && offset <= token.Span.End && IsWord(token))
                return index;
        }

        return -1;
    }

    private static bool IsWord(SyntaxToken token) =>
        token.Kind == SyntaxKind.IdentifierToken ||
        token.Kind.ToString().EndsWith("Keyword", StringComparison.Ordinal);

    private static bool IsTypePositionInTree(SyntaxNode root, IReadOnlyList<SyntaxToken> tokens, int offset, int wordStart)
    {
        foreach (SyntaxNode node in root.DescendantsAndSelf())
        {
            if (node is not TypeReferenceSyntax type)
                continue;

            if (type.IsFunction)
            {
                // `fun(Int, |): Bool` — between the parentheses of a function type, every slot is a type.
                if (type.FunctionOpenToken is { Text.Length: > 0 } open && type.FunctionCloseToken is { } close &&
                    open.Span.End <= offset && offset <= close.Position)
                {
                    return true;
                }

                continue;
            }

            // On a written name, or one of the segments of a qualified one.
            foreach (SyntaxToken segment in type.PathSegments)
            {
                if (segment.Text.Length > 0 && segment.Position <= offset && offset <= segment.Span.End)
                    return true;
            }

            // A name the parser expected and did not find, as after `value: ` with nothing typed yet. Error
            // recovery places the missing name where the next token starts, so the caret is in that slot when
            // nothing but line breaks separates the two.
            if (type.NameToken.Text.Length == 0 && OnlyLineBreaksBetween(tokens, wordStart, type.NameToken.Position))
                return true;

            // `Map<String, |>` — after the opening chevron or a comma, before the closing one.
            if (type.LessToken is { Text.Length: > 0 } less && type.GreaterToken is { } greater &&
                less.Span.End <= offset && offset <= greater.Position)
            {
                return true;
            }
        }

        return false;
    }

    private static bool OnlyLineBreaksBetween(IReadOnlyList<SyntaxToken> tokens, int start, int end)
    {
        if (end < start)
            return false;

        foreach (SyntaxToken token in tokens)
        {
            if (token.Position < start || token.Text.Length == 0)
                continue;
            if (token.Position >= end)
                break;
            if (token.Kind != SyntaxKind.NewLineToken)
                return false;
        }

        return true;
    }

    // `List<Fl`, `Map<String, ` — an open chevron after the name of a built-in generic, with nothing but type
    // syntax since. Read from tokens because at the start of a statement the parser takes this for a comparison
    // until the declaration is complete.
    private static bool IsInsideWrittenGeneric(IReadOnlyList<SyntaxToken> tokens, int wordStart)
    {
        int depth = 0;

        for (int index = LastIndexBefore(tokens, wordStart); index >= 0; index--)
        {
            SyntaxToken token = tokens[index];
            switch (token.Kind)
            {
                case SyntaxKind.IdentifierToken or SyntaxKind.CommaToken or SyntaxKind.DotToken or SyntaxKind.QuestionToken:
                    continue;
                case SyntaxKind.GreaterToken:
                    depth++;
                    continue;
                case SyntaxKind.LessToken when depth > 0:
                    depth--;
                    continue;
                case SyntaxKind.LessToken:
                    return index > 0 &&
                        tokens[index - 1].Kind == SyntaxKind.IdentifierToken &&
                        FletTypeFacts.GetTypeArgumentCount(tokens[index - 1].Text) > 0;
                default:
                    return false;
            }
        }

        return false;
    }

    private static bool IsStatementStart(IReadOnlyList<SyntaxToken> tokens, int wordStart)
    {
        int previous = LastIndexBefore(tokens, wordStart);
        if (previous < 0)
            return true;

        // A member's modifiers come before its type as well: `private Float vitesse`.
        return tokens[previous].Kind is
            SyntaxKind.NewLineToken or SyntaxKind.OpenBraceToken or SyntaxKind.CloseBraceToken or
            SyntaxKind.SemicolonToken or SyntaxKind.PrivateKeyword or SyntaxKind.ReadonlyKeyword or
            SyntaxKind.StaticKeyword or SyntaxKind.ExportKeyword;
    }

    // The last real token that ends at or before a position.
    private static int LastIndexBefore(IReadOnlyList<SyntaxToken> tokens, int position)
    {
        int found = -1;
        for (int index = 0; index < tokens.Count; index++)
        {
            SyntaxToken token = tokens[index];
            if (token.Kind == SyntaxKind.EndOfFileToken || token.Span.End > position)
                break;
            if (token.Text.Length > 0)
                found = index;
        }

        return found;
    }
}
