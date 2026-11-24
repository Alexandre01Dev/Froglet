using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.LanguageServer.Language;

/// <summary>Why a rename was refused.</summary>
public sealed record RenameRefusal(string Reason);

/// <summary>
/// Finds every mention of a name, and renames them.
/// </summary>
/// <remarks>
/// The matching is by name within the file, which is the same resolution the rest of this
/// server uses. Its limits are stated rather than hidden: see the handoff's honesty section
/// for what a name-based rename cannot promise.
/// </remarks>
public static class ReferenceFinder
{
    /// <summary>Every occurrence of the name at an offset, declaration included.</summary>
    public static IReadOnlyList<TextSpan> FindAll(SyntaxTree tree, int offset)
    {
        SyntaxToken? identifier = SyntaxNavigator.IdentifierAt(tree.Root, offset);
        if (identifier is null)
            return [];

        return FindByName(tree, identifier.Text);
    }

    /// <summary>Every occurrence of a given name.</summary>
    public static IReadOnlyList<TextSpan> FindByName(SyntaxTree tree, string name)
    {
        if (name.Length == 0)
            return [];

        List<TextSpan> spans = [];

        foreach (SyntaxNode node in tree.Root.DescendantsAndSelf())
        {
            foreach (SyntaxToken token in NameTokensOf(node))
            {
                if (string.Equals(token.Text, name, StringComparison.Ordinal))
                    spans.Add(token.Span);
            }
        }

        return spans.DistinctBy(span => span.Start).OrderBy(span => span.Start).ToArray();
    }

    /// <summary>
    /// Checks that a proposed new name is usable, returning <see langword="null"/> when it is.
    /// </summary>
    /// <remarks>
    /// Refusing early, with a reason the user reads, beats renaming into a keyword and leaving
    /// them with a file that no longer parses and no explanation.
    /// </remarks>
    public static RenameRefusal? Validate(string newName)
    {
        if (string.IsNullOrWhiteSpace(newName))
            return new RenameRefusal("Le nouveau nom ne peut pas être vide.");

        if (SyntaxFacts.GetKeywordKind(newName) != SyntaxKind.IdentifierToken)
            return new RenameRefusal($"« {newName} » est un mot-clé de Froglet.");

        if (!char.IsLetter(newName[0]) && newName[0] != '_')
            return new RenameRefusal($"« {newName} » ne commence pas par une lettre ou un souligné.");

        foreach (char character in newName)
        {
            if (!char.IsLetterOrDigit(character) && character != '_')
                return new RenameRefusal($"« {newName} » contient le caractère « {character} », interdit dans un nom.");
        }

        return null;
    }

    private static IEnumerable<SyntaxToken> NameTokensOf(SyntaxNode node)
    {
        switch (node)
        {
            case NameExpressionSyntax name:
                yield return name.IdentifierToken;
                break;
            // The left-hand side of `x = ...` is a bare token on the assignment node, not a
            // NameExpression. Missing it made rename leave `x = nouveau + y` behind — the
            // assignment still writing to the old name, and the file no longer meaning what
            // the user asked for.
            case AssignmentExpressionSyntax assignment:
                yield return assignment.IdentifierToken;
                break;
            case MemberAccessExpressionSyntax access:
                yield return access.NameToken;
                break;
            case FunctionDeclarationSyntax function:
                yield return function.Identifier;
                break;
            case ClassDeclarationSyntax type:
                yield return type.Identifier;
                break;
            case InterfaceDeclarationSyntax contract:
                yield return contract.Identifier;
                break;
            case VariableDeclarationSyntax variable:
                yield return variable.Identifier;
                break;
            case ParameterSyntax parameter:
                yield return parameter.Identifier;
                break;
            case TypeReferenceSyntax reference:
                yield return reference.NameToken;
                break;
        }
    }
}

/// <summary>Produces signature help for a call being typed.</summary>
public static class SignatureHelper
{
    /// <summary>One callable's signature, with its parameters split out.</summary>
    public sealed record Signature(string Label, IReadOnlyList<string> Parameters, string? Documentation);

    /// <summary>
    /// Signature help at an offset, plus which argument the caret sits in.
    /// </summary>
    /// <remarks>
    /// The active parameter is counted from the commas between the opening parenthesis and the
    /// caret, which is what stays correct while the arguments themselves are half-written.
    /// </remarks>
    public static (Signature Signature, int ActiveParameter)? Help(
        SyntaxTree tree,
        int offset,
        StandardLibraryIndex library)
    {
        if (HelpAll(tree, offset, library) is not { } help)
            return null;
        return (help.Signatures[help.ActiveSignature], help.ActiveParameter);
    }

    /// <summary>
    /// Every signature the call at an offset can reach — all the overloads of its name — with the one the
    /// arguments written so far select, and the argument the caret is in.
    /// </summary>
    public static (IReadOnlyList<Signature> Signatures, int ActiveSignature, int ActiveParameter)? HelpAll(
        SyntaxTree tree,
        int offset,
        StandardLibraryIndex library)
    {
        IReadOnlyList<SyntaxNode> path = SyntaxNavigator.PathTo(tree.Root, offset);
        CallExpressionSyntax? call = SyntaxNavigator.NearestAncestor<CallExpressionSyntax>(path);

        if (call is null || offset < call.OpenParenthesisToken.Span.End)
            return null;

        string? name = call.Target switch
        {
            NameExpressionSyntax callee => callee.IdentifierToken.Text,
            MemberAccessExpressionSyntax member => member.NameToken.Text,
            _ => null,
        };

        if (string.IsNullOrEmpty(name))
            return null;

        int argumentIndex = call.Arguments
            .Count(argument => argument.Span.End < offset && argument.Span.Length > 0);

        IReadOnlyList<OverloadPicker.Callable> callables = OverloadPicker.CandidatesFor(tree, call);
        if (callables.Count > 0)
        {
            Signature[] signatures = callables
                .Select(callable => new Signature(
                    callable.Label,
                    callable.Parameters.Select(OverloadPicker.FormatParameter).ToList(),
                    callables.Count > 1 ? $"Overload {callables.ToList().IndexOf(callable) + 1} of {callables.Count}." : null))
                .ToArray();
            int active = OverloadPicker.Pick(tree, call, callables);
            return (signatures, active,
                Math.Min(argumentIndex, Math.Max(0, signatures[active].Parameters.Count - 1)));
        }

        Signature? signature = FromLibrary(library, name);
        if (signature is null)
            return null;

        return ([signature], 0, Math.Min(argumentIndex, Math.Max(0, signature.Parameters.Count - 1)));
    }

    private static Signature? FromLibrary(StandardLibraryIndex library, string name)
    {
        LibraryEntry? entry = library.FindGlobal(name) ?? library.FindAnyMember(name);
        if (entry is null)
            return null;

        // The signature string is the host's own formatting; splitting it is enough to let an
        // editor highlight the argument being typed.
        int open = entry.Signature.IndexOf('(');
        int close = entry.Signature.LastIndexOf(')');

        List<string> parameters = open >= 0 && close > open
            ? entry.Signature[(open + 1)..close]
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToList()
            : [];

        return new Signature(entry.Signature, parameters, entry.Summary);
    }
}
