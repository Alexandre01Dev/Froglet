using Froglet.Lexing;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.LanguageServer.Language;

/// <summary>
/// The token types this server emits, in the order the protocol legend fixes them.
/// </summary>
/// <remarks>
/// Named apart from the protocol's own <c>SemanticTokenType</c> on purpose: the two are
/// different things — this is a closed enum whose numeric value is the legend index, that one
/// is an open string wrapper — and letting them share a name invites using the wrong one.
/// </remarks>
public enum FrogletTokenType
{
    Keyword,
    String,
    Number,
    Operator,
    Function,
    Method,
    Class,
    Interface,
    Variable,
    Parameter,
    Property,
    Namespace,
}

/// <summary>One classified region of source, before delta encoding.</summary>
public readonly record struct SemanticToken(TextSpan Span, FrogletTokenType Type, bool IsDeclaration);

/// <summary>
/// Classifies a document for <c>textDocument/semanticTokens</c>.
/// </summary>
/// <remarks>
/// <para>
/// Two sources, and the split is the whole point. Keywords, strings, numbers and operators
/// come from the <b>lexer</b> — the compiler's own answer to "what is this word", which a
/// regular expression can only approximate. Identifiers are classified from the
/// <b>declaration index</b>, which is knowledge no highlighter can have: whether
/// <c>hauteur</c> is a parameter, a field or a class is not visible in its spelling.
/// </para>
/// <para>
/// Comments and whitespace never reach the parser's token stream, so they are left to the
/// editor's own syntax file. Semantic tokens are meant to augment that, not replace it.
/// </para>
/// </remarks>
public static class SemanticTokenBuilder
{
    /// <summary>The legend, whose order the encoded data refers to by index.</summary>
    public static IReadOnlyList<string> TokenTypeLegend { get; } =
    [
        "keyword", "string", "number", "operator", "function", "method",
        "class", "interface", "variable", "parameter", "property", "namespace",
    ];

    /// <summary>The single modifier this server uses.</summary>
    public static IReadOnlyList<string> TokenModifierLegend { get; } = ["declaration"];

    /// <summary>Classifies a document, in source order.</summary>
    public static IReadOnlyList<SemanticToken> Build(SourceText source, SyntaxTree tree)
    {
        Dictionary<int, (FrogletTokenType Type, bool IsDeclaration)> byIdentifier = ClassifyIdentifiers(tree);
        List<SemanticToken> tokens = [];

        Lexer lexer = new(source);
        while (true)
        {
            SyntaxToken token = lexer.Lex();
            if (token.Kind == SyntaxKind.EndOfFileToken)
                break;

            // Synthetic tokens inserted by error recovery have no text and no place on screen.
            if (token.Text.Length == 0)
                continue;

            if (token.Kind == SyntaxKind.IdentifierToken)
            {
                if (byIdentifier.TryGetValue(token.Position, out (FrogletTokenType Type, bool IsDeclaration) role))
                    tokens.Add(new SemanticToken(token.Span, role.Type, role.IsDeclaration));

                continue;
            }

            FrogletTokenType? type = Classify(token.Kind);
            if (type is not null)
                tokens.Add(new SemanticToken(token.Span, type.Value, IsDeclaration: false));
        }

        return tokens;
    }

    private static Dictionary<int, (FrogletTokenType, bool)> ClassifyIdentifiers(SyntaxTree tree)
    {
        Dictionary<int, (FrogletTokenType, bool)> roles = [];
        IReadOnlyList<Declaration> declarations = DeclarationIndex.Build(tree.Root);

        // Declarations first: their own name is the definition of the role.
        Dictionary<string, FrogletTokenType> byName = new(StringComparer.Ordinal);
        foreach (Declaration declaration in DeclarationIndex.Flatten(declarations))
        {
            FrogletTokenType type = ToTokenType(declaration.Kind);
            roles[declaration.NameSpan.Start] = (type, true);

            if (declaration.Name.Length > 0)
                byName.TryAdd(declaration.Name, type);
        }

        // Then every use, taking its role from the declaration that shares its name.
        foreach (SyntaxNode node in tree.Root.DescendantsAndSelf())
        {
            switch (node)
            {
                case NameExpressionSyntax name when name.IdentifierToken.Text.Length > 0:
                    roles.TryAdd(
                        name.IdentifierToken.Position,
                        (byName.GetValueOrDefault(name.IdentifierToken.Text, FrogletTokenType.Variable), false));
                    break;

                case AssignmentExpressionSyntax assignment when assignment.IdentifierToken.Text.Length > 0:
                    roles.TryAdd(
                        assignment.IdentifierToken.Position,
                        (byName.GetValueOrDefault(assignment.IdentifierToken.Text, FrogletTokenType.Variable), false));
                    break;

                case MemberAccessExpressionSyntax access when access.NameToken.Text.Length > 0:
                    roles.TryAdd(access.NameToken.Position, (FrogletTokenType.Property, false));
                    break;

                case TypeReferenceSyntax reference when reference.NameToken.Text.Length > 0:
                    roles.TryAdd(
                        reference.NameToken.Position,
                        (byName.GetValueOrDefault(reference.NameToken.Text, FrogletTokenType.Class), false));
                    break;
            }
        }

        return roles;
    }

    private static FrogletTokenType ToTokenType(DeclarationKind kind) => kind switch
    {
        DeclarationKind.Function => FrogletTokenType.Function,
        DeclarationKind.Method or DeclarationKind.Constructor or DeclarationKind.Event => FrogletTokenType.Method,
        DeclarationKind.Class or DeclarationKind.Struct or DeclarationKind.Record or DeclarationKind.Enum =>
            FrogletTokenType.Class,
        DeclarationKind.Interface => FrogletTokenType.Interface,
        DeclarationKind.Parameter => FrogletTokenType.Parameter,
        DeclarationKind.Field or DeclarationKind.EnumMember => FrogletTokenType.Property,
        DeclarationKind.Import => FrogletTokenType.Namespace,
        _ => FrogletTokenType.Variable,
    };

    private static FrogletTokenType? Classify(SyntaxKind kind)
    {
        if (kind is SyntaxKind.StringToken)
            return FrogletTokenType.String;
        if (kind is SyntaxKind.NumberToken)
            return FrogletTokenType.Number;
        if (kind is SyntaxKind.NewLineToken or SyntaxKind.BadToken)
            return null;

        // Everything the lexer recognised as a keyword: asking SyntaxFacts keeps this list from
        // drifting away from the compiler's own idea of what a keyword is.
        if (kind.ToString().EndsWith("Keyword", StringComparison.Ordinal))
            return FrogletTokenType.Keyword;

        return kind.ToString().EndsWith("Token", StringComparison.Ordinal)
            ? FrogletTokenType.Operator
            : null;
    }
}
