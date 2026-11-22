using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.LanguageServer.Language;

/// <summary>Locates nodes in a tree by position.</summary>
/// <remarks>
/// The Froglet tree carries no parent links, so an ancestor chain is produced by descending
/// from the root and remembering the path rather than by walking upward. That is cheap at
/// these tree sizes and keeps the compiler free of a back-pointer it does not need.
/// </remarks>
public static class SyntaxNavigator
{
    /// <summary>
    /// The chain of nodes containing <paramref name="offset"/>, outermost first.
    /// </summary>
    /// <remarks>
    /// The span test is inclusive of the end, deliberately: with the caret just after
    /// <c>joueur.</c> the offset equals the end of the member access, and an exclusive test
    /// would find nothing exactly where completion is wanted.
    /// </remarks>
    public static IReadOnlyList<SyntaxNode> PathTo(SyntaxNode root, int offset)
    {
        List<SyntaxNode> path = [root];
        SyntaxNode current = root;

        while (true)
        {
            SyntaxNode? next = null;

            foreach (SyntaxNode child in current.GetChildren())
            {
                if (!Contains(child.Span, offset))
                    continue;

                // Prefer the tightest child, so a zero-width synthetic node nested inside a
                // wider one still wins.
                if (next is null || child.Span.Length <= next.Span.Length)
                    next = child;
            }

            if (next is null)
                return path;

            path.Add(next);
            current = next;
        }
    }

    /// <summary>The innermost node containing <paramref name="offset"/>.</summary>
    public static SyntaxNode NodeAt(SyntaxNode root, int offset) => PathTo(root, offset)[^1];

    /// <summary>The nearest ancestor of the given type, innermost first.</summary>
    public static T? NearestAncestor<T>(IReadOnlyList<SyntaxNode> path) where T : SyntaxNode
    {
        for (int index = path.Count - 1; index >= 0; index--)
        {
            if (path[index] is T match)
                return match;
        }

        return null;
    }

    /// <summary>Whether a span contains an offset, counting the position just past its end.</summary>
    public static bool Contains(TextSpan span, int offset) => offset >= span.Start && offset <= span.End;

    /// <summary>
    /// The identifier token the caret is on or immediately after, if any.
    /// </summary>
    /// <remarks>
    /// Editors send the position of the caret, which after typing a name sits just past its
    /// last character. Looking one character back is what makes hover work on the name the
    /// user is pointing at rather than on nothing.
    /// </remarks>
    public static SyntaxToken? IdentifierAt(SyntaxNode root, int offset)
    {
        foreach (SyntaxNode node in root.DescendantsAndSelf())
        {
            // Both uses and declarations: hovering the name in `fun accueillir(...)` must
            // describe the function, not nothing. Point at a name, get an answer.
            SyntaxToken? token = node switch
            {
                NameExpressionSyntax name => name.IdentifierToken,
                MemberAccessExpressionSyntax access => access.NameToken,
                AssignmentExpressionSyntax assignment => assignment.IdentifierToken,
                FunctionDeclarationSyntax function => function.Identifier,
                ClassDeclarationSyntax type => type.Identifier,
                InterfaceDeclarationSyntax contract => contract.Identifier,
                VariableDeclarationSyntax variable => variable.Identifier,
                ParameterSyntax parameter => parameter.Identifier,
                TypePatternSyntax pattern => pattern.Identifier,
                IsExpressionSyntax { BindingIdentifier: { } binding } => binding,
                TypeReferenceSyntax reference => reference.NameToken,
                _ => null,
            };

            if (token is not null && token.Text.Length > 0 && Contains(token.Span, offset))
                return token;
        }

        return null;
    }
}
