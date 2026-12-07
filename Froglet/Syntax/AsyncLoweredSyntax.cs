using Froglet.Text;

namespace Froglet.Syntax;

// Nodes the AsyncLowerer builds and the bytecode compiler consumes (BytecodeCompiler.Async.cs). None is ever
// produced by the parser, so a tool that walks a parsed tree never meets one.

/// <summary>
/// <c>future.then(continuation)</c> for one <c>await</c>: the compiler types the continuation's single parameter as
/// <c>Result&lt;T, Error&gt;</c> from the static type of <see cref="Future"/>, which the lowerer cannot know.
/// </summary>
internal sealed class LoweredAwaitStatementSyntax(
    ExpressionSyntax future,
    AnonymousFunctionExpressionSyntax continuation,
    string rawValueName,
    TextSpan awaitSpan) : StatementSyntax
{
    public override SyntaxKind Kind => SyntaxKind.LoweredAsyncNode;
    public ExpressionSyntax Future { get; } = future;
    public AnonymousFunctionExpressionSyntax Continuation { get; } = continuation;

    /// <summary>The name the continuation binds the awaited payload to; see LoweredAwaitedValueStatementSyntax.</summary>
    public string RawValueName { get; } = rawValueName;
    public TextSpan AwaitSpan { get; } = awaitSpan;
    public override TextSpan Span => AwaitSpan;
}

/// <summary>
/// A local declared with the static type of <see cref="TypeSource"/>, evaluated by the compiler where the
/// declaration stands. A temporary the lowerer introduces keeps the precise type of the value it holds.
/// </summary>
internal sealed class LoweredTypedDeclarationSyntax(
    SyntaxToken identifier,
    ExpressionSyntax typeSource,
    ExpressionSyntax? initializer) : StatementSyntax
{
    public override SyntaxKind Kind => SyntaxKind.LoweredAsyncNode;
    public SyntaxToken Identifier { get; } = identifier;

    // Internal so that a walk over the tree's children skips it: it may be the original expression, awaits
    // included, read only for its type.
    internal ExpressionSyntax TypeSource { get; } = typeSource;

    public ExpressionSyntax? Initializer { get; } = initializer;
    public override TextSpan Span => Initializer?.Span ?? TypeSource.Span;
}

/// <summary>
/// Postfix <c>?</c> inside an async function: on <c>Err</c> it binds the error result to <see cref="ErrorName"/> and
/// runs <see cref="ErrorBody"/>, which completes the function's Future and leaves, instead of returning it.
/// </summary>
internal sealed class LoweredPropagationExpressionSyntax(
    ExpressionSyntax operand,
    SyntaxToken questionToken,
    string errorName,
    BlockStatementSyntax errorBody,
    TypeReferenceSyntax? declaredReturnType) : ExpressionSyntax
{
    public override SyntaxKind Kind => SyntaxKind.LoweredAsyncNode;
    public ExpressionSyntax Operand { get; } = operand;
    public SyntaxToken QuestionToken { get; } = questionToken;
    public string ErrorName { get; } = errorName;
    public BlockStatementSyntax ErrorBody { get; } = errorBody;
    public TypeReferenceSyntax? DeclaredReturnType { get; } = declaredReturnType;
    public override TextSpan Span => TextSpan.FromBounds(Operand.Span.Start, QuestionToken.Span.End);
}

/// <summary>
/// The source of a <c>for (item in x?)</c> that awaits, in its async lowering. The compiler decides by the type of
/// <c>x</c>, which the lowering cannot know: a nullable <c>x</c> is the loop's collection, null included, and the loop
/// runs zero times when it is null; a Result propagates as <see cref="Propagation"/> does.
/// </summary>
internal sealed class LoweredOptionalSourceExpressionSyntax(
    LoweredPropagationExpressionSyntax propagation,
    string collectionName) : ExpressionSyntax
{
    public override SyntaxKind Kind => SyntaxKind.LoweredAsyncNode;
    public LoweredPropagationExpressionSyntax Propagation { get; } = propagation;

    /// <summary>The lowered local that holds the collection.</summary>
    public string CollectionName { get; } = collectionName;

    public override TextSpan Span => Propagation.Span;
}

/// <summary>
/// Completes the async function's Future: with <c>Ok(value)</c> for a return or the end of the body, checked against
/// the declared result type when <see cref="IsReturn"/>, or with <c>Err(value)</c> for an error.
/// </summary>
internal sealed class LoweredCompletionStatementSyntax(
    string futureName,
    ExpressionSyntax? value,
    bool isError,
    bool isReturn,
    TypeReferenceSyntax? declaredReturnType,
    string functionName,
    TextSpan span) : StatementSyntax
{
    public override SyntaxKind Kind => SyntaxKind.LoweredAsyncNode;
    public string FutureName { get; } = futureName;
    public ExpressionSyntax? Value { get; } = value;
    public bool IsError { get; } = isError;
    public bool IsReturn { get; } = isReturn;
    public TypeReferenceSyntax? DeclaredReturnType { get; } = declaredReturnType;
    public string FunctionName { get; } = functionName;
    public override TextSpan Span { get; } = span;
}

/// <summary>Leaves the async function's own frame with its Future, whatever kind of function it is.</summary>
internal sealed class LoweredRootReturnStatementSyntax(string futureName, TextSpan span) : StatementSyntax
{
    public override SyntaxKind Kind => SyntaxKind.LoweredAsyncNode;
    public string FutureName { get; } = futureName;
    public override TextSpan Span { get; } = span;
}

/// <summary>A new pending Future: the one an async function hands its caller.</summary>
internal sealed class LoweredFutureCreationExpressionSyntax(TextSpan span) : ExpressionSyntax
{
    public override SyntaxKind Kind => SyntaxKind.LoweredAsyncNode;
    public override TextSpan Span { get; } = span;
}

/// <summary>What a lowered <c>for … in</c> asks of its collection, through the opcodes the ordinary loop uses.</summary>
internal enum LoweredIterationPart
{
    /// <summary>The collection's version, so a change during iteration fails as it does synchronously.</summary>
    Version,

    /// <summary>How many items there are, checked against the version.</summary>
    Count,

    /// <summary>The item at the index, typed like the loop variable of an ordinary loop.</summary>
    Item,

    /// <summary>The value of the map entry at the index: the second name of <c>for (key, value in map)</c>.</summary>
    Value
}

/// <summary>One step of a <c>for … in</c> loop that awaits, lowered onto the iteration opcodes.</summary>
internal sealed class LoweredIterationExpressionSyntax(
    LoweredIterationPart part,
    string collectionName,
    string? indexName,
    string? versionName,
    TextSpan collectionSpan,
    TextSpan identifierSpan) : ExpressionSyntax
{
    public override SyntaxKind Kind => SyntaxKind.LoweredAsyncNode;
    public LoweredIterationPart Part { get; } = part;
    public string CollectionName { get; } = collectionName;
    public string? IndexName { get; } = indexName;
    public string? VersionName { get; } = versionName;
    public TextSpan CollectionSpan { get; } = collectionSpan;
    public TextSpan IdentifierSpan { get; } = identifierSpan;
    public override TextSpan Span =>
        Part is LoweredIterationPart.Item or LoweredIterationPart.Value ? IdentifierSpan : CollectionSpan;
}

/// <summary>
/// A range bound or step of a <c>for</c> that awaits, checked as the ordinary loop checks it: an Int, and for the
/// step, not zero. A missing step is 1.
/// </summary>
internal sealed class LoweredRangeValueExpressionSyntax(
    ExpressionSyntax? value,
    string role,
    TextSpan span) : ExpressionSyntax
{
    public override SyntaxKind Kind => SyntaxKind.LoweredAsyncNode;
    public ExpressionSyntax? Value { get; } = value;
    public string Role { get; } = role;
    public bool IsStep => Role == "step";
    public override TextSpan Span { get; } = span;
}

/// <summary>
/// The checks a <c>using</c> or a <c>catch</c> makes on its own, kept when its body is lowered: the resource must be
/// Disposable, the catch parameter an Error that is not a reference.
/// </summary>
internal sealed class LoweredCheckStatementSyntax(
    SyntaxToken? resource,
    ParameterSyntax? catchParameter,
    TextSpan span) : StatementSyntax
{
    public override SyntaxKind Kind => SyntaxKind.LoweredAsyncNode;
    public SyntaxToken? Resource { get; } = resource;
    public ParameterSyntax? CatchParameter { get; } = catchParameter;
    public override TextSpan Span { get; } = span;
}

/// <summary>
/// Declares an awaited value with the static type of what the Future carries, from the payload bound to
/// <see cref="RawName"/> in the continuation. The continuation's parameter accepts <c>Any?</c> where the Future
/// carries <c>Any</c>, because an async function that falls off its end completes with null; the value itself keeps
/// the type <c>Any</c>, like the result of a call to an unannotated function.
/// </summary>
internal sealed class LoweredAwaitedValueStatementSyntax(string name, string rawName, TextSpan span)
    : StatementSyntax
{
    public override SyntaxKind Kind => SyntaxKind.LoweredAsyncNode;
    public string Name { get; } = name;
    public string RawName { get; } = rawName;
    public override TextSpan Span { get; } = span;
}
