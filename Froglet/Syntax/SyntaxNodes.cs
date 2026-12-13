using Froglet.Text;

namespace Froglet.Syntax;

public abstract class SyntaxNode
{
    public abstract SyntaxKind Kind { get; }

    public abstract TextSpan Span { get; }

    /// <summary>The child nodes of this node, in declaration order.</summary>
    /// <remarks>
    /// <para>
    /// Any tool that works on the tree rather than compiling it — go to definition, document
    /// symbols, semantic highlighting, "what is under the cursor" — needs to walk children
    /// generically. Without this, every such tool has to switch over every node type and gets
    /// silently wrong the day a node type is added.
    /// </para>
    /// <para>
    /// The traversal is derived by reflection over the public properties each node declares,
    /// cached per type on first use. Hand-written overrides on every node class would be
    /// faster to execute and slower to keep true: a new property would simply be forgotten,
    /// and nothing would fail. Here, adding a property adds a child.
    /// </para>
    /// </remarks>
    public virtual IEnumerable<SyntaxNode> GetChildren() => SyntaxNodeChildren.Of(this);

    /// <summary>This node and every node beneath it, parents before children.</summary>
    public IEnumerable<SyntaxNode> DescendantsAndSelf()
    {
        Stack<SyntaxNode> pending = new();
        pending.Push(this);

        while (pending.Count > 0)
        {
            SyntaxNode node = pending.Pop();
            yield return node;

            // Pushed in reverse so that siblings come back out in declaration order.
            foreach (SyntaxNode child in node.GetChildren().Reverse())
                pending.Push(child);
        }
    }
}

public abstract class StatementSyntax : SyntaxNode;

public abstract class ExpressionSyntax : SyntaxNode;

public sealed class UseDeclarationSyntax(
    SyntaxToken useKeyword,
    IReadOnlyList<SyntaxToken> pathSegments,
    IReadOnlyList<SyntaxToken> dotTokens) : StatementSyntax
{
    public override SyntaxKind Kind => SyntaxKind.UseDeclaration;

    public SyntaxToken UseKeyword { get; } = useKeyword;

    public IReadOnlyList<SyntaxToken> PathSegments { get; } = pathSegments;

    public IReadOnlyList<SyntaxToken> DotTokens { get; } = dotTokens;

    public string FeatureQualifiedName => string.Join('.', PathSegments.Select(segment => segment.Text));

    public override TextSpan Span => TextSpan.FromBounds(
        UseKeyword.Span.Start,
        PathSegments.Count == 0 ? UseKeyword.Span.End : PathSegments[^1].Span.End);
}

public sealed class IncludeDeclarationSyntax(
    SyntaxToken includeKeyword,
    IReadOnlyList<SyntaxToken> pathSegments,
    IReadOnlyList<SyntaxToken> dotTokens,
    SyntaxToken? asKeyword = null,
    SyntaxToken? alias = null,
    SyntaxToken? pathLiteral = null) : StatementSyntax
{
    public override SyntaxKind Kind => SyntaxKind.IncludeDeclaration;

    public SyntaxToken IncludeKeyword { get; } = includeKeyword;

    /// <summary>The dotted module name segments; empty for the string-path form.</summary>
    public IReadOnlyList<SyntaxToken> PathSegments { get; } = pathSegments;

    public IReadOnlyList<SyntaxToken> DotTokens { get; } = dotTokens;

    public SyntaxToken? AsKeyword { get; } = asKeyword;

    public SyntaxToken? Alias { get; } = alias;

    /// <summary>The string literal of <c>include "styles/main.fstyl" as s</c>, when that form is used.</summary>
    public SyntaxToken? PathLiteral { get; } = pathLiteral;

    /// <summary>An optional data language selected on this path include.</summary>
    public SyntaxToken? UsingKeyword { get; internal init; }
    public IReadOnlyList<SyntaxToken> ReaderTokens { get; internal init; } = [];
    public string? ReaderName => UsingKeyword is null ? null : string.Concat(ReaderTokens.Select(t => t.Text));

    /// <summary>True for <c>include "relative/path.ext"</c>.</summary>
    public bool IsPathInclude => PathLiteral is not null;

    /// <summary>The decoded relative path of a string-path include.</summary>
    public string? FilePath => PathLiteral?.Value as string;

    /// <summary>The dotted module name, or the relative path of a string-path include.</summary>
    public string ModuleQualifiedName => PathLiteral is not null
        ? FilePath ?? string.Empty
        : string.Join('.', PathSegments.Select(segment => segment.Text));

    public bool IsAliased => Alias is not null;

    /// <summary>The <c>with</c> of a trailing <c>with syntax</c> (FROGLET_SPEC.md §15.1, "Library syntax"), or null.</summary>
    public SyntaxToken? WithKeyword { get; internal set; }

    /// <summary>The <c>syntax</c> of a trailing <c>with syntax</c>: the file turns its library's syntax on.</summary>
    public SyntaxToken? SyntaxKeyword { get; internal set; }

    public override TextSpan Span => TextSpan.FromBounds(
        IncludeKeyword.Span.Start,
        (SyntaxKeyword ?? Alias ?? ReaderTokens.LastOrDefault() ?? PathLiteral ?? (PathSegments.Count > 0 ? PathSegments[^1] : IncludeKeyword)).Span.End);
}

public sealed class ImportDeclarationSyntax(
    SyntaxToken importKeyword,
    IReadOnlyList<SyntaxToken> pathSegments,
    IReadOnlyList<SyntaxToken> dotTokens,
    SyntaxToken? openBraceToken = null,
    IReadOnlyList<SyntaxToken>? importedNames = null,
    IReadOnlyList<SyntaxToken>? commaTokens = null,
    SyntaxToken? closeBraceToken = null,
    SyntaxToken? starToken = null) : StatementSyntax
{
    public override SyntaxKind Kind => SyntaxKind.ImportDeclaration;

    public SyntaxToken ImportKeyword { get; } = importKeyword;

    public IReadOnlyList<SyntaxToken> PathSegments { get; } = pathSegments;

    public IReadOnlyList<SyntaxToken> DotTokens { get; } = dotTokens;

    public SyntaxToken? OpenBraceToken { get; } = openBraceToken;

    public IReadOnlyList<SyntaxToken> ImportedNames { get; } = importedNames ?? [];

    public IReadOnlyList<SyntaxToken> CommaTokens { get; } = commaTokens ?? [];

    public SyntaxToken? CloseBraceToken { get; } = closeBraceToken;

    public SyntaxToken? StarToken { get; } = starToken;

    public bool IsGrouped => OpenBraceToken is not null;

    public bool IsWildcard => StarToken is not null;

    public string QualifiedName => string.Join('.', PathSegments.Select(segment => segment.Text));

    public string ModuleQualifiedName => IsGrouped || IsWildcard
        ? QualifiedName
        : string.Join('.', PathSegments.Take(Math.Max(0, PathSegments.Count - 1)).Select(segment => segment.Text));

    public string ImportedName => IsGrouped || IsWildcard || PathSegments.Count == 0
        ? string.Empty
        : PathSegments[^1].Text;

    /// <summary>The <c>with</c> of a trailing <c>with syntax</c> (FROGLET_SPEC.md §15.1, "Library syntax"), or null.</summary>
    public SyntaxToken? WithKeyword { get; internal set; }

    /// <summary>The <c>syntax</c> of a trailing <c>with syntax</c>: the file turns its library's syntax on.</summary>
    public SyntaxToken? SyntaxKeyword { get; internal set; }

    public override TextSpan Span
    {
        get
        {
            int end = SyntaxKeyword?.Span.End ?? CloseBraceToken?.Span.End ?? StarToken?.Span.End ??
                (PathSegments.Count == 0 ? ImportKeyword.Span.End : PathSegments[^1].Span.End);
            return TextSpan.FromBounds(ImportKeyword.Span.Start, end);
        }
    }
}

public sealed class ExcludeDeclarationSyntax(
    SyntaxToken excludeKeyword,
    IReadOnlyList<SyntaxToken> pathSegments,
    IReadOnlyList<SyntaxToken> dotTokens) : StatementSyntax
{
    public override SyntaxKind Kind => SyntaxKind.ExcludeDeclaration;

    public SyntaxToken ExcludeKeyword { get; } = excludeKeyword;

    public IReadOnlyList<SyntaxToken> PathSegments { get; } = pathSegments;

    public IReadOnlyList<SyntaxToken> DotTokens { get; } = dotTokens;

    public string ModuleQualifiedName => string.Join('.', PathSegments.Select(segment => segment.Text));

    public override TextSpan Span => TextSpan.FromBounds(
        ExcludeKeyword.Span.Start,
        PathSegments.Count == 0 ? ExcludeKeyword.Span.End : PathSegments[^1].Span.End);
}

public sealed class ExportDeclarationSyntax(
    SyntaxToken exportKeyword,
    StatementSyntax declaration) : StatementSyntax
{
    public override SyntaxKind Kind => SyntaxKind.ExportDeclaration;

    public SyntaxToken ExportKeyword { get; } = exportKeyword;

    /// <summary>
    /// <c>internal fun f()</c>: the word <c>internal</c> stands where <c>export</c> does. The declaration is exported to
    /// the modules of its own package (or of the project, for the project's modules) and to no other (FROGLET_SPEC.md §15).
    /// </summary>
    public bool IsInternal => ExportKeyword.Kind == SyntaxKind.IdentifierToken && ExportKeyword.Text == InternalWord;

    /// <summary>The contextual word of an internal declaration.</summary>
    public const string InternalWord = "internal";

    public StatementSyntax Declaration { get; } = declaration;

    public override TextSpan Span => TextSpan.FromBounds(ExportKeyword.Span.Start, Declaration.Span.End);
}

public sealed class ClassDeclarationSyntax(
    SyntaxToken? abstractKeyword,
    SyntaxToken declarationKeyword,
    SyntaxToken identifier,
    SyntaxToken? extendsKeyword,
    TypeReferenceSyntax? baseType,
    SyntaxToken? interfaceColonToken,
    IReadOnlyList<TypeReferenceSyntax>? interfaceTypes,
    IReadOnlyList<SyntaxToken>? interfaceCommaTokens,
    SyntaxToken openBraceToken,
    IReadOnlyList<StatementSyntax> members,
    SyntaxToken closeBraceToken) : StatementSyntax
{
    public override SyntaxKind Kind => SyntaxKind.ClassDeclaration;

    public SyntaxToken? AbstractKeyword { get; } = abstractKeyword;

    public bool IsAbstract => AbstractKeyword is not null;

    public SyntaxToken ClassKeyword { get; } = declarationKeyword;

    public bool IsStruct => ClassKeyword.Kind == SyntaxKind.StructKeyword;

    public SyntaxToken Identifier { get; } = identifier;

    public SyntaxToken? ExtendsKeyword { get; } = extendsKeyword;

    public TypeReferenceSyntax? BaseType { get; } = baseType;

    public SyntaxToken? InterfaceColonToken { get; } = interfaceColonToken;

    public IReadOnlyList<TypeReferenceSyntax> InterfaceTypes { get; } = interfaceTypes ?? [];

    public IReadOnlyList<SyntaxToken> InterfaceCommaTokens { get; } = interfaceCommaTokens ?? [];

    public SyntaxToken OpenBraceToken { get; } = openBraceToken;

    public IReadOnlyList<StatementSyntax> Members { get; } = members;

    public SyntaxToken CloseBraceToken { get; } = closeBraceToken;

    public override TextSpan Span => TextSpan.FromBounds(ClassKeyword.Span.Start, CloseBraceToken.Span.End);
}

public sealed class InterfaceDeclarationSyntax(
    SyntaxToken interfaceKeyword,
    SyntaxToken identifier,
    SyntaxToken? interfaceColonToken,
    IReadOnlyList<TypeReferenceSyntax>? baseInterfaces,
    IReadOnlyList<SyntaxToken>? interfaceCommaTokens,
    SyntaxToken openBraceToken,
    IReadOnlyList<StatementSyntax> members,
    SyntaxToken closeBraceToken) : StatementSyntax
{
    public override SyntaxKind Kind => SyntaxKind.InterfaceDeclaration;

    public SyntaxToken InterfaceKeyword { get; } = interfaceKeyword;

    public SyntaxToken Identifier { get; } = identifier;

    public SyntaxToken? InterfaceColonToken { get; } = interfaceColonToken;

    public IReadOnlyList<TypeReferenceSyntax> BaseInterfaces { get; } = baseInterfaces ?? [];

    public IReadOnlyList<SyntaxToken> InterfaceCommaTokens { get; } = interfaceCommaTokens ?? [];

    public SyntaxToken OpenBraceToken { get; } = openBraceToken;

    public IReadOnlyList<StatementSyntax> Members { get; } = members;

    public SyntaxToken CloseBraceToken { get; } = closeBraceToken;

    public override TextSpan Span => TextSpan.FromBounds(InterfaceKeyword.Span.Start, CloseBraceToken.Span.End);
}

public sealed class CompilationUnitSyntax(
    IReadOnlyList<StatementSyntax> statements,
    SyntaxToken endOfFileToken,
    SyntaxToken? strictDirective = null,
    IReadOnlyList<FileSelectionHeader>? selectionHeaders = null) : SyntaxNode
{
    /// <summary>The file's <c>target</c> and <c>platform</c> header lines, in order (FROGLET_SPEC.md 15.4.16).</summary>
    public IReadOnlyList<FileSelectionHeader> SelectionHeaders { get; } = selectionHeaders ?? [];

    public override SyntaxKind Kind => SyntaxKind.CompilationUnit;

    public IReadOnlyList<StatementSyntax> Statements { get; } = statements;

    public SyntaxToken EndOfFileToken { get; } = endOfFileToken;

    /// <summary>The <c>strict</c> word of a <c>strict;</c> file header, when present.</summary>
    /// <remarks>Parsed and stored only: the strict edition has no semantics yet.</remarks>
    public SyntaxToken? StrictDirective { get; } = strictDirective;

    /// <summary>True when the file opts into the strict edition with a <c>strict;</c> header.</summary>
    public bool IsStrict => StrictDirective is not null;

    public override TextSpan Span => Statements.Count == 0
        ? EndOfFileToken.Span
        : TextSpan.FromBounds(Statements[0].Span.Start, EndOfFileToken.Span.End);
}

public sealed class VariableDeclarationSyntax(
    SyntaxToken? keyword,
    SyntaxToken identifier,
    SyntaxToken? colonToken,
    TypeReferenceSyntax? type,
    SyntaxToken? equalsToken,
    ExpressionSyntax? initializer,
    SyntaxToken? refKeyword = null,
    SyntaxToken? privateKeyword = null,
    SyntaxToken? readonlyKeyword = null,
    SyntaxToken? staticKeyword = null) : StatementSyntax
{
    public override SyntaxKind Kind => SyntaxKind.VariableDeclaration;

    public SyntaxToken? Keyword { get; } = keyword;

    public SyntaxToken? RefKeyword { get; } = refKeyword;

    public bool IsReference => RefKeyword is not null;

    public SyntaxToken? PrivateKeyword { get; } = privateKeyword;

    public SyntaxToken? ReadonlyKeyword { get; } = readonlyKeyword;

    public bool IsPrivate => PrivateKeyword is not null;

    public bool IsReadonly => ReadonlyKeyword is not null;

    public SyntaxToken? StaticKeyword { get; } = staticKeyword;

    public bool IsStatic => StaticKeyword is not null;

    public SyntaxToken Identifier { get; } = identifier;

    public SyntaxToken? ColonToken { get; } = colonToken;

    public TypeReferenceSyntax? Type { get; } = type;

    public bool IsTypeFirst => Type is not null && ColonToken is null;

    public SyntaxToken? EqualsToken { get; } = equalsToken;

    public ExpressionSyntax? Initializer { get; } = initializer;

    public bool HasInitializer => Initializer is not null;

    public override TextSpan Span => TextSpan.FromBounds(
        RefKeyword?.Span.Start ??
        PrivateKeyword?.Span.Start ??
        ReadonlyKeyword?.Span.Start ??
        Keyword?.Span.Start ??
        Type?.Span.Start ??
        Identifier.Span.Start,
        Initializer?.Span.End ?? Type?.Span.End ?? Identifier.Span.End);
}

public sealed class BlockStatementSyntax(
    SyntaxToken openBraceToken,
    IReadOnlyList<StatementSyntax> statements,
    SyntaxToken closeBraceToken) : StatementSyntax
{
    public override SyntaxKind Kind => SyntaxKind.BlockStatement;

    public SyntaxToken OpenBraceToken { get; } = openBraceToken;

    public IReadOnlyList<StatementSyntax> Statements { get; } = statements;

    public SyntaxToken CloseBraceToken { get; } = closeBraceToken;

    public override TextSpan Span => TextSpan.FromBounds(OpenBraceToken.Span.Start, CloseBraceToken.Span.End);
}

public sealed class IfStatementSyntax(
    SyntaxToken ifKeyword,
    ExpressionSyntax condition,
    BlockStatementSyntax thenStatement,
    SyntaxToken? elseKeyword,
    StatementSyntax? elseStatement) : StatementSyntax
{
    public override SyntaxKind Kind => SyntaxKind.IfStatement;

    public SyntaxToken IfKeyword { get; } = ifKeyword;

    public ExpressionSyntax Condition { get; } = condition;

    public BlockStatementSyntax ThenStatement { get; } = thenStatement;

    public SyntaxToken? ElseKeyword { get; } = elseKeyword;

    public StatementSyntax? ElseStatement { get; } = elseStatement;

    public override TextSpan Span => TextSpan.FromBounds(
        IfKeyword.Span.Start,
        ElseStatement?.Span.End ?? ThenStatement.Span.End);
}

public sealed class WhileStatementSyntax(
    SyntaxToken whileKeyword,
    ExpressionSyntax condition,
    BlockStatementSyntax body) : StatementSyntax
{
    public override SyntaxKind Kind => SyntaxKind.WhileStatement;

    public SyntaxToken WhileKeyword { get; } = whileKeyword;

    public ExpressionSyntax Condition { get; } = condition;

    public BlockStatementSyntax Body { get; } = body;

    public override TextSpan Span => TextSpan.FromBounds(WhileKeyword.Span.Start, Body.Span.End);
}

public sealed class ForStatementSyntax(
    SyntaxToken forKeyword,
    SyntaxToken openParenthesisToken,
    SyntaxToken identifier,
    SyntaxToken inKeyword,
    ExpressionSyntax collection,
    SyntaxToken closeParenthesisToken,
    BlockStatementSyntax body,
    SyntaxToken? awaitKeyword = null,
    IReadOnlyList<SyntaxToken>? commaTokens = null,
    IReadOnlyList<SyntaxToken>? additionalIdentifiers = null) : StatementSyntax
{
    public override SyntaxKind Kind => SyntaxKind.ForStatement;

    /// <summary>
    /// The contextual <c>await</c> of <c>for await (item in source)</c>, which awaits each item of an asynchronous
    /// source such as a std.sync Channel (A8).
    /// </summary>
    public SyntaxToken? AwaitKeyword { get; } = awaitKeyword;

    public SyntaxToken ForKeyword { get; } = forKeyword;

    public SyntaxToken OpenParenthesisToken { get; } = openParenthesisToken;

    /// <summary>The first (often the only) name the loop binds at each step.</summary>
    public SyntaxToken Identifier { get; } = identifier;

    /// <summary>
    /// The commas before each of <see cref="AdditionalIdentifiers"/>, in order: one per name after the first; empty
    /// when the loop names one variable.
    /// </summary>
    public IReadOnlyList<SyntaxToken> CommaTokens { get; } = commaTokens ?? [];

    /// <summary>
    /// The names after the first, in order: <c>for (a, b, c in source)</c> holds b and c. The header takes any count,
    /// so that destructuring a step's item by position plugs in here; the language accepts two names over a Map,
    /// SortedMap or PersistentMap (the key, then the value) and reports FLET1473 for anything else.
    /// </summary>
    public IReadOnlyList<SyntaxToken> AdditionalIdentifiers { get; } = additionalIdentifiers ?? [];

    public SyntaxToken InKeyword { get; } = inKeyword;

    public ExpressionSyntax Collection { get; } = collection;

    public SyntaxToken CloseParenthesisToken { get; } = closeParenthesisToken;

    public BlockStatementSyntax Body { get; } = body;

    public override TextSpan Span => TextSpan.FromBounds(ForKeyword.Span.Start, Body.Span.End);

    /// <summary>
    /// The value's name of <c>for (key, value in map)</c>: the second name when the loop names exactly two, null
    /// otherwise (one name, or a count the parser has already reported).
    /// </summary>
    public SyntaxToken? GetValueIdentifier() => AdditionalIdentifiers.Count == 1 ? AdditionalIdentifiers[0] : null;
}

public sealed class BreakStatementSyntax(SyntaxToken breakKeyword) : StatementSyntax
{
    public override SyntaxKind Kind => SyntaxKind.BreakStatement;

    public SyntaxToken BreakKeyword { get; } = breakKeyword;

    public override TextSpan Span => BreakKeyword.Span;
}

public sealed class ContinueStatementSyntax(SyntaxToken continueKeyword) : StatementSyntax
{
    public override SyntaxKind Kind => SyntaxKind.ContinueStatement;

    public SyntaxToken ContinueKeyword { get; } = continueKeyword;

    public override TextSpan Span => ContinueKeyword.Span;
}

public sealed class DeferStatementSyntax(
    SyntaxToken deferKeyword,
    ExpressionSyntax expression) : StatementSyntax
{
    public override SyntaxKind Kind => SyntaxKind.DeferStatement;

    public SyntaxToken DeferKeyword { get; } = deferKeyword;

    public ExpressionSyntax Expression { get; } = expression;

    public override TextSpan Span => TextSpan.FromBounds(DeferKeyword.Span.Start, Expression.Span.End);
}

public sealed class UsingStatementSyntax(
    SyntaxToken usingKeyword,
    VariableDeclarationSyntax declaration,
    BlockStatementSyntax body) : StatementSyntax
{
    public override SyntaxKind Kind => SyntaxKind.UsingStatement;

    public SyntaxToken UsingKeyword { get; } = usingKeyword;

    public VariableDeclarationSyntax Declaration { get; } = declaration;

    public BlockStatementSyntax Body { get; } = body;

    public override TextSpan Span => TextSpan.FromBounds(UsingKeyword.Span.Start, Body.Span.End);
}

public sealed class TryStatementSyntax(
    SyntaxToken tryKeyword,
    BlockStatementSyntax tryBody,
    IReadOnlyList<CatchClauseSyntax> catchClauses,
    FinallyClauseSyntax? finallyClause) : StatementSyntax
{
    public override SyntaxKind Kind => SyntaxKind.TryStatement;

    public SyntaxToken TryKeyword { get; } = tryKeyword;

    public BlockStatementSyntax TryBody { get; } = tryBody;

    public IReadOnlyList<CatchClauseSyntax> CatchClauses { get; } = catchClauses;

    public FinallyClauseSyntax? FinallyClause { get; } = finallyClause;

    public override TextSpan Span => TextSpan.FromBounds(
        TryKeyword.Span.Start,
        FinallyClause?.Span.End ?? CatchClauses[^1].Span.End);
}

public sealed class CatchClauseSyntax(
    SyntaxToken catchKeyword,
    SyntaxToken openParenthesisToken,
    ParameterSyntax errorParameter,
    SyntaxToken closeParenthesisToken,
    BlockStatementSyntax body) : SyntaxNode
{
    public override SyntaxKind Kind => SyntaxKind.CatchClause;

    public SyntaxToken CatchKeyword { get; } = catchKeyword;

    public SyntaxToken OpenParenthesisToken { get; } = openParenthesisToken;

    public ParameterSyntax ErrorParameter { get; } = errorParameter;

    public SyntaxToken CloseParenthesisToken { get; } = closeParenthesisToken;

    public BlockStatementSyntax Body { get; } = body;

    public override TextSpan Span => TextSpan.FromBounds(CatchKeyword.Span.Start, Body.Span.End);
}

public sealed class FinallyClauseSyntax(
    SyntaxToken finallyKeyword,
    BlockStatementSyntax body) : SyntaxNode
{
    public override SyntaxKind Kind => SyntaxKind.FinallyClause;

    public SyntaxToken FinallyKeyword { get; } = finallyKeyword;

    public BlockStatementSyntax Body { get; } = body;

    public override TextSpan Span => TextSpan.FromBounds(FinallyKeyword.Span.Start, Body.Span.End);
}

public sealed class ThrowStatementSyntax(
    SyntaxToken throwKeyword,
    ExpressionSyntax? expression) : StatementSyntax
{
    public override SyntaxKind Kind => SyntaxKind.ThrowStatement;

    public SyntaxToken ThrowKeyword { get; } = throwKeyword;

    public ExpressionSyntax? Expression { get; } = expression;

    public override TextSpan Span => TextSpan.FromBounds(ThrowKeyword.Span.Start, Expression?.Span.End ?? ThrowKeyword.Span.End);
}

public sealed class ThrowExpressionSyntax(
    SyntaxToken throwKeyword,
    ExpressionSyntax expression) : ExpressionSyntax
{
    public override SyntaxKind Kind => SyntaxKind.ThrowExpression;

    public SyntaxToken ThrowKeyword { get; } = throwKeyword;

    public ExpressionSyntax Expression { get; } = expression;

    public override TextSpan Span => TextSpan.FromBounds(ThrowKeyword.Span.Start, Expression.Span.End);
}

public sealed class IsExpressionSyntax(
    ExpressionSyntax expression,
    SyntaxToken isKeyword,
    TypeReferenceSyntax type,
    SyntaxToken? bindingIdentifier = null) : ExpressionSyntax
{
    public override SyntaxKind Kind => SyntaxKind.IsExpression;

    public ExpressionSyntax Expression { get; } = expression;

    public SyntaxToken IsKeyword { get; } = isKeyword;

    public TypeReferenceSyntax Type { get; } = type;

    public SyntaxToken? BindingIdentifier { get; } = bindingIdentifier;

    public override TextSpan Span => TextSpan.FromBounds(
        Expression.Span.Start,
        BindingIdentifier?.Span.End ?? Type.Span.End);
}

public sealed class RangeExpressionSyntax(
    ExpressionSyntax start,
    SyntaxToken dotDotToken,
    ExpressionSyntax end,
    SyntaxToken? stepToken,
    ExpressionSyntax? step) : ExpressionSyntax
{
    public override SyntaxKind Kind => SyntaxKind.RangeExpression;

    public ExpressionSyntax Start { get; } = start;

    public SyntaxToken DotDotToken { get; } = dotDotToken;

    public ExpressionSyntax End { get; } = end;

    public SyntaxToken? StepToken { get; } = stepToken;

    public ExpressionSyntax? Step { get; } = step;

    public override TextSpan Span => TextSpan.FromBounds(Start.Span.Start, Step?.Span.End ?? End.Span.End);
}

public sealed class TypeReferenceSyntax(
    SyntaxToken nameToken,
    SyntaxToken? lessToken = null,
    IReadOnlyList<TypeReferenceSyntax>? typeArguments = null,
    IReadOnlyList<SyntaxToken>? commaTokens = null,
    SyntaxToken? greaterToken = null,
    SyntaxToken? questionToken = null,
    IReadOnlyList<SyntaxToken>? pathSegments = null,
    IReadOnlyList<SyntaxToken>? dotTokens = null,
    SyntaxToken? functionOpenToken = null,
    SyntaxToken? functionCloseToken = null,
    SyntaxToken? functionColonToken = null,
    TypeReferenceSyntax? functionReturnType = null,
    SyntaxToken? workerToken = null) : SyntaxNode
{
    public override SyntaxKind Kind => SyntaxKind.TypeReference;

    /// <summary>
    /// The contextual <c>worker</c> before a function type (<c>f: worker fun(Int): Int</c>): a function that may cross
    /// to another worker, checked where it is given (FROGLET_SPEC.md �10.6). <see cref="Name"/> leaves it out: to the
    /// type system it is the function type. Null otherwise.
    /// </summary>
    public SyntaxToken? WorkerToken { get; } = workerToken;

    public bool IsWorker => WorkerToken is not null;

    public SyntaxToken NameToken { get; } = nameToken;

    public IReadOnlyList<SyntaxToken> PathSegments { get; } = pathSegments ?? [nameToken];

    public IReadOnlyList<SyntaxToken> DotTokens { get; } = dotTokens ?? [];

    public SyntaxToken? LessToken { get; } = lessToken;

    public IReadOnlyList<TypeReferenceSyntax> TypeArguments { get; } = typeArguments ?? [];

    public IReadOnlyList<SyntaxToken> CommaTokens { get; } = commaTokens ?? [];

    public SyntaxToken? GreaterToken { get; } = greaterToken;

    public SyntaxToken? QuestionToken { get; } = questionToken;

    public SyntaxToken? FunctionOpenToken { get; } = functionOpenToken;
    public SyntaxToken? FunctionCloseToken { get; } = functionCloseToken;
    public SyntaxToken? FunctionColonToken { get; } = functionColonToken;
    public TypeReferenceSyntax? FunctionReturnType { get; } = functionReturnType;
    public bool IsFunction => FunctionOpenToken is not null;
    public bool IsNullable => QuestionToken is not null;

    public string BaseName => string.Join('.', PathSegments.Select(segment => segment.Text));

    public string Name => IsFunction
        ? $"fun({string.Join(", ", TypeArguments.Select(argument => argument.Name))}): {FunctionReturnType!.Name}"
        : (TypeArguments.Count == 0
            ? BaseName
            : $"{BaseName}<{string.Join(", ", TypeArguments.Select(argument => argument.Name))}>") +
            (IsNullable ? "?" : string.Empty);

    public override TextSpan Span => TextSpan.FromBounds(
        WorkerToken?.Span.Start ?? NameToken.Span.Start,
        FunctionReturnType?.Span.End ?? QuestionToken?.Span.End ?? GreaterToken?.Span.End ?? PathSegments[^1].Span.End);
}

public sealed class ParameterSyntax(
    SyntaxToken identifier,
    SyntaxToken? colonToken = null,
    TypeReferenceSyntax? type = null,
    SyntaxToken? refKeyword = null,
    SyntaxToken? equalsToken = null,
    ExpressionSyntax? defaultValue = null,
    SyntaxToken? countKeyword = null,
    TypeReferenceSyntax? countType = null,
    SyntaxToken? cloneKeyword = null,
    SyntaxToken? readonlyKeyword = null) : SyntaxNode
{
    public override SyntaxKind Kind => SyntaxKind.Parameter;

    /// <summary>
    /// The contextual <c>clone</c> before the name (<c>clone e: Entite</c>): the function receives its own shallow
    /// copy of the argument, <c>e = e.clone()</c> on entry (docs/froglet/copy-control.md §2). Null otherwise.
    /// </summary>
    public SyntaxToken? CloneKeyword { get; } = cloneKeyword;

    public bool IsClone => CloneKeyword is not null;

    /// <summary>
    /// The <c>readonly</c> before the name (<c>readonly e: Entite</c>), sugar for <c>e: Read&lt;Entite&gt;</c>: the
    /// parser has already wrapped <see cref="Type"/> in <c>Read</c>. Null otherwise.
    /// </summary>
    public SyntaxToken? ReadonlyKeyword { get; } = readonlyKeyword;

    public bool IsReadonly => ReadonlyKeyword is not null;

    public SyntaxToken Identifier { get; } = identifier;

    public SyntaxToken? RefKeyword { get; } = refKeyword;

    public bool IsReference => RefKeyword is not null;

    public SyntaxToken? ColonToken { get; } = colonToken;

    public TypeReferenceSyntax? Type { get; } = type;

    /// <summary>
    /// The contextual <c>count</c> after an extern list parameter's type (<c>bytes: List&lt;UInt8&gt; count
    /// UInt32</c>), naming the C integer its element count crosses as; null for any other parameter.
    /// </summary>
    public SyntaxToken? CountKeyword { get; } = countKeyword;

    /// <summary>The integer type after <c>count</c>, or null.</summary>
    public TypeReferenceSyntax? CountType { get; } = countType;

    /// <summary>The <c>=</c> introducing a default value, when the parameter declares one.</summary>
    public SyntaxToken? EqualsToken { get; } = equalsToken;

    /// <summary>The constant default value expression (<c>b: Int = 2</c>), or null for a required parameter.</summary>
    public ExpressionSyntax? DefaultValue { get; } = defaultValue;

    public bool HasDefault => DefaultValue is not null;

    public override TextSpan Span => TextSpan.FromBounds(
        Math.Min(RefKeyword?.Span.Start ?? int.MaxValue,
            Math.Min(CloneKeyword?.Span.Start ?? int.MaxValue,
                Math.Min(ReadonlyKeyword?.Span.Start ?? int.MaxValue, Identifier.Span.Start))),
        DefaultValue?.Span.End ?? CountType?.Span.End ?? Type?.Span.End ?? Identifier.Span.End);
}

public sealed class FunctionDeclarationSyntax(
    SyntaxToken? overrideKeyword,
    SyntaxToken? abstractKeyword,
    SyntaxToken? staticKeyword,
    SyntaxToken funKeyword,
    SyntaxToken identifier,
    SyntaxToken openParenthesisToken,
    IReadOnlyList<ParameterSyntax> parameters,
    SyntaxToken closeParenthesisToken,
    SyntaxToken? returnTypeColonToken,
    TypeReferenceSyntax? returnType,
    BlockStatementSyntax? body,
    SyntaxToken? externKeyword = null,
    SyntaxToken? externLibrary = null,
    SyntaxToken? externAsKeyword = null,
    SyntaxToken? externSymbol = null,
    TypeParameterListSyntax? typeParameters = null,
    SyntaxToken? asyncKeyword = null,
    SyntaxToken? externFreeKeyword = null,
    SyntaxToken? externFreeSymbol = null) : StatementSyntax
{
    public override SyntaxKind Kind => SyntaxKind.FunctionDeclaration;

    /// <summary>The contextual <c>async</c> modifier. A function that awaits is async without it (A8).</summary>
    public SyntaxToken? AsyncKeyword { get; } = asyncKeyword;

    /// <summary>Whether the declaration is marked <c>async</c>.</summary>
    public bool IsAsync => AsyncKeyword is not null;

    /// <summary>The contextual <c>extern</c> keyword of <c>extern "lib" fun name(...): T</c>.</summary>
    public SyntaxToken? ExternKeyword { get; } = externKeyword;

    /// <summary>The string literal naming the native library an extern function comes from.</summary>
    public SyntaxToken? ExternLibrary { get; } = externLibrary;

    /// <summary>The <c>as</c> of <c>... as "symbol"</c>, when the C symbol differs from the Froglet name.</summary>
    public SyntaxToken? ExternAsKeyword { get; } = externAsKeyword;

    /// <summary>The string literal naming the exported C symbol, when it differs from the Froglet name.</summary>
    public SyntaxToken? ExternSymbol { get; } = externSymbol;

    /// <summary>The contextual <c>free</c> of <c>... : String free "release"</c>: the result is the caller's.</summary>
    public SyntaxToken? ExternFreeKeyword { get; } = externFreeKeyword;

    /// <summary>The string literal naming the library function that releases an owned result.</summary>
    public SyntaxToken? ExternFreeSymbol { get; } = externFreeSymbol;

    /// <summary>The decoded symbol of the release function, or null when the library keeps the result.</summary>
    public string? ExternFreeSymbolName => ExternFreeSymbol?.Value as string;

    /// <summary>Whether this declares a function implemented by a native library rather than by a body.</summary>
    public bool IsExtern => ExternKeyword is not null;

    /// <summary>
    /// Whether this extern is a member of an <c>extern "library" { ... }</c> block: its library literal is the
    /// block's, written before it, and its extern keyword an empty token where its <c>fun</c> starts.
    /// </summary>
    public bool IsExternBlockMember =>
        ExternKeyword is not null && ExternLibrary is not null && ExternLibrary.Span.Start < ExternKeyword.Span.Start;

    /// <summary>
    /// Where a diagnostic about the extern's library points: <c>extern "library"</c> of a one-line extern, the
    /// block's library literal for a block member.
    /// </summary>
    public TextSpan ExternHeaderSpan => ExternKeyword is null
        ? Identifier.Span
        : ExternLibrary is null
            ? ExternKeyword.Span
            : IsExternBlockMember
                ? ExternLibrary.Span
                : TextSpan.FromBounds(ExternKeyword.Span.Start, ExternLibrary.Span.End);

    /// <summary>The decoded library name of an extern function.</summary>
    public string? ExternLibraryName => ExternLibrary?.Value as string;

    /// <summary>The C symbol an extern function binds to: the <c>as</c> literal, or the Froglet name.</summary>
    public string? ExternSymbolName => IsExtern ? ExternSymbol?.Value as string ?? Identifier.Text : null;

    public SyntaxToken? OverrideKeyword { get; } = overrideKeyword;

    public bool IsOverride => OverrideKeyword is not null;

    public SyntaxToken? AbstractKeyword { get; } = abstractKeyword;

    public bool IsAbstract => AbstractKeyword is not null;

    public SyntaxToken? StaticKeyword { get; } = staticKeyword;

    public bool IsStatic => StaticKeyword is not null;

    public SyntaxToken FunKeyword { get; } = funKeyword;

    public SyntaxToken Identifier { get; } = identifier;

    /// <summary>The <c>&lt;T, U&gt;</c> list of a generic function, or null.</summary>
    public TypeParameterListSyntax? TypeParameters { get; } = typeParameters;

    public SyntaxToken OpenParenthesisToken { get; } = openParenthesisToken;

    public IReadOnlyList<ParameterSyntax> Parameters { get; } = parameters;

    public SyntaxToken CloseParenthesisToken { get; } = closeParenthesisToken;

    public SyntaxToken? ReturnTypeColonToken { get; } = returnTypeColonToken;

    public TypeReferenceSyntax? ReturnType { get; } = returnType;

    public BlockStatementSyntax? Body { get; } = body;

    public bool HasBody => Body is not null;

    public override TextSpan Span => TextSpan.FromBounds(
        Math.Min(AsyncKeyword?.Span.Start ?? int.MaxValue,
            ExternKeyword?.Span.Start ?? OverrideKeyword?.Span.Start ?? AbstractKeyword?.Span.Start ??
            StaticKeyword?.Span.Start ?? FunKeyword.Span.Start),
        Body?.Span.End ?? ExternFreeSymbol?.Span.End ?? ExternSymbol?.Span.End ?? ReturnType?.Span.End ??
        CloseParenthesisToken.Span.End);
}

public sealed class ConstructorDeclarationSyntax(
    SyntaxToken initKeyword,
    SyntaxToken openParenthesisToken,
    IReadOnlyList<ParameterSyntax> parameters,
    SyntaxToken closeParenthesisToken,
    BlockStatementSyntax body,
    SyntaxToken? nameToken = null) : StatementSyntax
{
    public override SyntaxKind Kind => SyntaxKind.ConstructorDeclaration;

    public SyntaxToken InitKeyword { get; } = initKeyword;

    /// <summary>The name of a named constructor (<c>init polar(...)</c>), or null for the unnamed one.</summary>
    public SyntaxToken? NameToken { get; } = nameToken;

    public SyntaxToken OpenParenthesisToken { get; } = openParenthesisToken;

    public IReadOnlyList<ParameterSyntax> Parameters { get; } = parameters;

    public SyntaxToken CloseParenthesisToken { get; } = closeParenthesisToken;

    public BlockStatementSyntax Body { get; } = body;

    public override TextSpan Span => TextSpan.FromBounds(InitKeyword.Span.Start, Body.Span.End);
}

public sealed class ReturnStatementSyntax(
    SyntaxToken returnKeyword,
    ExpressionSyntax? expression) : StatementSyntax
{
    public override SyntaxKind Kind => SyntaxKind.ReturnStatement;

    public SyntaxToken ReturnKeyword { get; } = returnKeyword;

    public ExpressionSyntax? Expression { get; } = expression;

    public override TextSpan Span => Expression is null
        ? ReturnKeyword.Span
        : TextSpan.FromBounds(ReturnKeyword.Span.Start, Expression.Span.End);
}

public sealed class EventDeclarationSyntax(
    SyntaxToken onKeyword,
    IReadOnlyList<SyntaxToken> pathSegments,
    IReadOnlyList<ParameterSyntax> parameters,
    BlockStatementSyntax body,
    SyntaxToken? asyncKeyword = null) : StatementSyntax
{
    public override SyntaxKind Kind => SyntaxKind.EventDeclaration;

    /// <summary>The contextual <c>async</c> written before the body; a handler that awaits requires it (A8).</summary>
    public SyntaxToken? AsyncKeyword { get; } = asyncKeyword;

    /// <summary>Whether the handler is declared <c>async</c>.</summary>
    public bool IsAsync => AsyncKeyword is not null;

    public SyntaxToken OnKeyword { get; } = onKeyword;

    public IReadOnlyList<SyntaxToken> PathSegments { get; } = pathSegments;

    public IReadOnlyList<ParameterSyntax> Parameters { get; } = parameters;

    public BlockStatementSyntax Body { get; } = body;

    public string EventName => string.Join('.', PathSegments.Select(segment => segment.Text));

    public override TextSpan Span => TextSpan.FromBounds(OnKeyword.Span.Start, Body.Span.End);
}

public sealed class EventContractDeclarationSyntax(
    SyntaxToken eventKeyword,
    SyntaxToken identifier,
    SyntaxToken openParenthesisToken,
    IReadOnlyList<ParameterSyntax> parameters,
    SyntaxToken closeParenthesisToken) : StatementSyntax
{
    public override SyntaxKind Kind => SyntaxKind.EventContractDeclaration;

    public SyntaxToken EventKeyword { get; } = eventKeyword;

    public SyntaxToken Identifier { get; } = identifier;

    public SyntaxToken OpenParenthesisToken { get; } = openParenthesisToken;

    public IReadOnlyList<ParameterSyntax> Parameters { get; } = parameters;

    public SyntaxToken CloseParenthesisToken { get; } = closeParenthesisToken;

    public override TextSpan Span => TextSpan.FromBounds(EventKeyword.Span.Start, CloseParenthesisToken.Span.End);
}

public sealed class EmitStatementSyntax(
    SyntaxToken emitKeyword,
    IReadOnlyList<SyntaxToken> pathSegments,
    SyntaxToken openParenthesisToken,
    IReadOnlyList<ExpressionSyntax> arguments,
    SyntaxToken closeParenthesisToken) : StatementSyntax
{
    public override SyntaxKind Kind => SyntaxKind.EmitStatement;

    public SyntaxToken EmitKeyword { get; } = emitKeyword;

    public IReadOnlyList<SyntaxToken> PathSegments { get; } = pathSegments;

    public SyntaxToken OpenParenthesisToken { get; } = openParenthesisToken;

    public IReadOnlyList<ExpressionSyntax> Arguments { get; } = arguments;

    public SyntaxToken CloseParenthesisToken { get; } = closeParenthesisToken;

    public string EventName => string.Join('.', PathSegments.Select(segment => segment.Text));

    public override TextSpan Span => TextSpan.FromBounds(EmitKeyword.Span.Start, CloseParenthesisToken.Span.End);
}

public sealed class ExpressionStatementSyntax(ExpressionSyntax expression) : StatementSyntax
{
    public override SyntaxKind Kind => SyntaxKind.ExpressionStatement;

    public ExpressionSyntax Expression { get; } = expression;

    public override TextSpan Span => Expression.Span;
}

public sealed class LiteralExpressionSyntax(SyntaxToken literalToken) : ExpressionSyntax
{
    public override SyntaxKind Kind => SyntaxKind.LiteralExpression;

    public SyntaxToken LiteralToken { get; } = literalToken;

    public object? Value => LiteralToken.Value;

    public override TextSpan Span => LiteralToken.Span;
}

public abstract class InterpolatedStringPartSyntax : SyntaxNode;

public sealed class InterpolatedStringTextPartSyntax(string value, TextSpan span) : InterpolatedStringPartSyntax
{
    public override SyntaxKind Kind => SyntaxKind.InterpolatedStringTextPart;

    public string Value { get; } = value;

    public override TextSpan Span { get; } = span;
}

public sealed class InterpolatedStringExpressionPartSyntax(
    ExpressionSyntax expression,
    TextSpan span) : InterpolatedStringPartSyntax
{
    public override SyntaxKind Kind => SyntaxKind.InterpolatedStringExpressionPart;

    public ExpressionSyntax Expression { get; } = expression;

    public override TextSpan Span { get; } = span;
}

public sealed class InterpolatedStringExpressionSyntax(
    SyntaxToken interpolatedStringToken,
    IReadOnlyList<InterpolatedStringPartSyntax> parts) : ExpressionSyntax
{
    public override SyntaxKind Kind => SyntaxKind.InterpolatedStringExpression;

    public SyntaxToken InterpolatedStringToken { get; } = interpolatedStringToken;

    public IReadOnlyList<InterpolatedStringPartSyntax> Parts { get; } = parts;

    public override TextSpan Span => InterpolatedStringToken.Span;
}

public sealed class NameExpressionSyntax(SyntaxToken identifierToken) : ExpressionSyntax
{
    public override SyntaxKind Kind => SyntaxKind.NameExpression;

    public SyntaxToken IdentifierToken { get; } = identifierToken;

    public override TextSpan Span => IdentifierToken.Span;
}

public sealed class ReferenceExpressionSyntax(
    SyntaxToken refKeyword,
    ExpressionSyntax target) : ExpressionSyntax
{
    public override SyntaxKind Kind => SyntaxKind.ReferenceExpression;

    public SyntaxToken RefKeyword { get; } = refKeyword;

    public ExpressionSyntax Target { get; } = target;

    public override TextSpan Span => TextSpan.FromBounds(RefKeyword.Span.Start, Target.Span.End);
}

public sealed class AssignmentExpressionSyntax(
    SyntaxToken identifierToken,
    SyntaxToken operatorToken,
    ExpressionSyntax expression) : ExpressionSyntax
{
    public override SyntaxKind Kind => SyntaxKind.AssignmentExpression;

    public SyntaxToken IdentifierToken { get; } = identifierToken;

    public SyntaxToken OperatorToken { get; } = operatorToken;

    public SyntaxToken EqualsToken => OperatorToken;

    public ExpressionSyntax Expression { get; } = expression;

    public override TextSpan Span => TextSpan.FromBounds(IdentifierToken.Span.Start, Expression.Span.End);
}

public sealed class MemberAssignmentExpressionSyntax(
    MemberAccessExpressionSyntax target,
    SyntaxToken operatorToken,
    ExpressionSyntax expression) : ExpressionSyntax
{
    public override SyntaxKind Kind => SyntaxKind.MemberAssignmentExpression;

    public MemberAccessExpressionSyntax Target { get; } = target;

    public SyntaxToken OperatorToken { get; } = operatorToken;

    public SyntaxToken EqualsToken => OperatorToken;

    public ExpressionSyntax Expression { get; } = expression;

    public override TextSpan Span => TextSpan.FromBounds(Target.Span.Start, Expression.Span.End);
}

public sealed class IndexAssignmentExpressionSyntax(
    IndexExpressionSyntax target,
    SyntaxToken operatorToken,
    ExpressionSyntax expression) : ExpressionSyntax
{
    public override SyntaxKind Kind => SyntaxKind.IndexAssignmentExpression;

    public IndexExpressionSyntax Target { get; } = target;

    public SyntaxToken OperatorToken { get; } = operatorToken;

    public SyntaxToken EqualsToken => OperatorToken;

    public ExpressionSyntax Expression { get; } = expression;

    public override TextSpan Span => TextSpan.FromBounds(Target.Span.Start, Expression.Span.End);
}

public sealed class UnaryExpressionSyntax(
    SyntaxToken operatorToken,
    ExpressionSyntax operand) : ExpressionSyntax
{
    public override SyntaxKind Kind => SyntaxKind.UnaryExpression;

    public SyntaxToken OperatorToken { get; } = operatorToken;

    public ExpressionSyntax Operand { get; } = operand;

    public override TextSpan Span => TextSpan.FromBounds(OperatorToken.Span.Start, Operand.Span.End);
}

public sealed class BinaryExpressionSyntax(
    ExpressionSyntax left,
    SyntaxToken operatorToken,
    ExpressionSyntax right) : ExpressionSyntax
{
    public override SyntaxKind Kind => SyntaxKind.BinaryExpression;

    public ExpressionSyntax Left { get; } = left;

    public SyntaxToken OperatorToken { get; } = operatorToken;

    public ExpressionSyntax Right { get; } = right;

    public override TextSpan Span => TextSpan.FromBounds(Left.Span.Start, Right.Span.End);
}

public sealed class ParenthesizedExpressionSyntax(
    SyntaxToken openParenthesisToken,
    ExpressionSyntax expression,
    SyntaxToken closeParenthesisToken) : ExpressionSyntax
{
    public override SyntaxKind Kind => SyntaxKind.ParenthesizedExpression;

    public SyntaxToken OpenParenthesisToken { get; } = openParenthesisToken;

    public ExpressionSyntax Expression { get; } = expression;

    public SyntaxToken CloseParenthesisToken { get; } = closeParenthesisToken;

    public override TextSpan Span =>
        TextSpan.FromBounds(OpenParenthesisToken.Span.Start, CloseParenthesisToken.Span.End);
}

public sealed class MemberAccessExpressionSyntax(
    ExpressionSyntax receiver,
    SyntaxToken dotToken,
    SyntaxToken nameToken) : ExpressionSyntax
{
    public override SyntaxKind Kind => SyntaxKind.MemberAccessExpression;

    public ExpressionSyntax Receiver { get; } = receiver;

    public SyntaxToken DotToken { get; } = dotToken;

    public bool IsSafe => DotToken.Kind == SyntaxKind.QuestionDotToken;

    public SyntaxToken NameToken { get; } = nameToken;

    public override TextSpan Span => TextSpan.FromBounds(Receiver.Span.Start, NameToken.Span.End);
}

public sealed class IndexExpressionSyntax(
    ExpressionSyntax receiver,
    SyntaxToken openBracketToken,
    ExpressionSyntax index,
    SyntaxToken closeBracketToken) : ExpressionSyntax
{
    public override SyntaxKind Kind => SyntaxKind.IndexExpression;

    public ExpressionSyntax Receiver { get; } = receiver;

    public SyntaxToken OpenBracketToken { get; } = openBracketToken;

    public bool IsSafe => OpenBracketToken.Kind == SyntaxKind.QuestionOpenBracketToken;

    public ExpressionSyntax Index { get; } = index;

    public SyntaxToken CloseBracketToken { get; } = closeBracketToken;

    public override TextSpan Span => TextSpan.FromBounds(Receiver.Span.Start, CloseBracketToken.Span.End);
}

public sealed class SliceExpressionSyntax(
    ExpressionSyntax receiver,
    SyntaxToken openBracketToken,
    ExpressionSyntax? start,
    SyntaxToken firstColonToken,
    ExpressionSyntax? end,
    SyntaxToken? secondColonToken,
    ExpressionSyntax? step,
    SyntaxToken closeBracketToken) : ExpressionSyntax
{
    public override SyntaxKind Kind => SyntaxKind.SliceExpression;

    public ExpressionSyntax Receiver { get; } = receiver;

    public SyntaxToken OpenBracketToken { get; } = openBracketToken;

    public ExpressionSyntax? Start { get; } = start;

    public SyntaxToken FirstColonToken { get; } = firstColonToken;

    public ExpressionSyntax? End { get; } = end;

    public SyntaxToken? SecondColonToken { get; } = secondColonToken;

    public ExpressionSyntax? Step { get; } = step;

    public SyntaxToken CloseBracketToken { get; } = closeBracketToken;

    public override TextSpan Span => TextSpan.FromBounds(Receiver.Span.Start, CloseBracketToken.Span.End);
}

public sealed class CallExpressionSyntax(
    ExpressionSyntax target,
    SyntaxToken openParenthesisToken,
    IReadOnlyList<ExpressionSyntax> arguments,
    SyntaxToken closeParenthesisToken) : ExpressionSyntax
{
    public override SyntaxKind Kind => SyntaxKind.CallExpression;

    public ExpressionSyntax Target { get; } = target;

    public SyntaxToken OpenParenthesisToken { get; } = openParenthesisToken;

    public IReadOnlyList<ExpressionSyntax> Arguments { get; } = arguments;

    public SyntaxToken CloseParenthesisToken { get; } = closeParenthesisToken;

    public override TextSpan Span => TextSpan.FromBounds(
        Target.Span.Start,
        Arguments.Select(argument => argument switch
        {
            NamedArgumentSyntax { Expression: ChildBlockSyntax child } => child.Span.End,
            ChildBlockSyntax child => child.Span.End,
            _ => CloseParenthesisToken.Span.End
        }).DefaultIfEmpty(CloseParenthesisToken.Span.End).Max());
}

public sealed class GenericConstructionExpressionSyntax(
    TypeReferenceSyntax type,
    SyntaxToken openParenthesisToken,
    IReadOnlyList<ExpressionSyntax> arguments,
    SyntaxToken closeParenthesisToken) : ExpressionSyntax
{
    public override SyntaxKind Kind => SyntaxKind.GenericConstructionExpression;

    public TypeReferenceSyntax Type { get; } = type;

    public SyntaxToken OpenParenthesisToken { get; } = openParenthesisToken;

    public IReadOnlyList<ExpressionSyntax> Arguments { get; } = arguments;

    public SyntaxToken CloseParenthesisToken { get; } = closeParenthesisToken;

    public override TextSpan Span => TextSpan.FromBounds(Type.Span.Start, CloseParenthesisToken.Span.End);
}

public sealed class ListExpressionSyntax(
    SyntaxToken openBracketToken,
    IReadOnlyList<ExpressionSyntax> elements,
    SyntaxToken closeBracketToken) : ExpressionSyntax
{
    public override SyntaxKind Kind => SyntaxKind.ListExpression;

    public SyntaxToken OpenBracketToken { get; } = openBracketToken;

    public IReadOnlyList<ExpressionSyntax> Elements { get; } = elements;

    public SyntaxToken CloseBracketToken { get; } = closeBracketToken;

    public override TextSpan Span => TextSpan.FromBounds(OpenBracketToken.Span.Start, CloseBracketToken.Span.End);
}

public sealed class MapEntrySyntax(
    ExpressionSyntax key,
    SyntaxToken colonToken,
    ExpressionSyntax value) : SyntaxNode
{
    public override SyntaxKind Kind => SyntaxKind.MapEntry;

    public ExpressionSyntax Key { get; } = key;

    public SyntaxToken ColonToken { get; } = colonToken;

    public ExpressionSyntax Value { get; } = value;

    public override TextSpan Span => TextSpan.FromBounds(Key.Span.Start, Value.Span.End);
}

public sealed class MapExpressionSyntax(
    SyntaxToken openBraceToken,
    IReadOnlyList<MapEntrySyntax> entries,
    SyntaxToken closeBraceToken) : ExpressionSyntax
{
    public override SyntaxKind Kind => SyntaxKind.MapExpression;

    public SyntaxToken OpenBraceToken { get; } = openBraceToken;

    public IReadOnlyList<MapEntrySyntax> Entries { get; } = entries;

    public SyntaxToken CloseBraceToken { get; } = closeBraceToken;

    public override TextSpan Span => TextSpan.FromBounds(OpenBraceToken.Span.Start, CloseBraceToken.Span.End);
}
