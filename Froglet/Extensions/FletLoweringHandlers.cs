using Froglet.Hosting;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Extensions;

/// <summary>
/// The limited, validated context a lowering handler receives. Handlers can inspect captures and
/// existing members, build standard Froglet nodes through the origin-anchored factory, and report
/// diagnostics. They cannot touch the parser, the backends, the type checker, or any assembly
/// loading facility: none of those are reachable from this surface.
/// </summary>
public sealed class FletLoweringHandlerContext(
    string featureName,
    string targetName,
    TextSpan originSpan,
    IReadOnlyList<FletSyntaxCapture> captures,
    IReadOnlyList<StatementSyntax> existingMembers,
    IReadOnlyDictionary<string, object?> annotationArguments,
    FletSyntaxFactory factory,
    Action<string, string> reportDiagnostic)
{
    public string FeatureName { get; } = featureName;

    /// <summary>The name of the class or struct receiving the generated members.</summary>
    public string TargetName { get; } = targetName;

    public TextSpan OriginSpan { get; } = originSpan;

    public IReadOnlyList<FletSyntaxCapture> Captures { get; } = captures;

    /// <summary>The target declaration's existing members, already lowered to standard nodes.</summary>
    public IReadOnlyList<StatementSyntax> ExistingMembers { get; } = existingMembers;

    /// <summary>Validated annotation arguments by name, when an annotation invoked the handler.</summary>
    public IReadOnlyDictionary<string, object?> AnnotationArguments { get; } = annotationArguments;

    public FletSyntaxFactory Factory { get; } = factory;

    /// <summary>Reports a source-mapped diagnostic against the originating external syntax.</summary>
    public Action<string, string> ReportDiagnostic { get; } = reportDiagnostic;
}

/// <summary>
/// A versioned member-generating lowering handler. Handlers are registered explicitly by id on
/// the host builder — never discovered by reflection or assembly scanning — and JSON manifests
/// may only reference an already registered, version-compatible id. Executing a handler requires
/// the referencing feature to hold <see cref="RequiredPermission"/> in the project authorization.
/// </summary>
public interface IFletLoweringHandler
{
    string Id { get; }

    Version Version { get; }

    FletFeaturePermission RequiredPermission { get; }

    /// <summary>Produces standard member declarations to inject into the target type.</summary>
    IReadOnlyList<StatementSyntax> GenerateMembers(FletLoweringHandlerContext context);
}

/// <summary>
/// The context a handler receives when its annotation targets a function: the function as written (already lowered
/// to standard nodes), its exact source text, and a diagnostic sink that points at any span inside it. The handler
/// returns a replacement body built from standard nodes; the signature, the name and the modifiers stay as written.
/// </summary>
public sealed class FletFunctionLoweringContext(
    string featureName,
    FunctionDeclarationSyntax function,
    string functionSource,
    TextSpan originSpan,
    IReadOnlyDictionary<string, object?> annotationArguments,
    FletSyntaxFactory factory,
    Action<string, string, TextSpan> reportDiagnostic)
{
    public string FeatureName { get; } = featureName;

    /// <summary>The annotated function.</summary>
    public FunctionDeclarationSyntax Function { get; } = function;

    /// <summary>The function's source text, from its first modifier or <c>fun</c> to its closing brace.</summary>
    public string FunctionSource { get; } = functionSource;

    /// <summary>The annotation's span.</summary>
    public TextSpan OriginSpan { get; } = originSpan;

    public IReadOnlyDictionary<string, object?> AnnotationArguments { get; } = annotationArguments;

    public FletSyntaxFactory Factory { get; } = factory;

    /// <summary>Reports a diagnostic at a span of the source file (a construct inside the function, typically).</summary>
    public Action<string, string, TextSpan> ReportDiagnostic { get; } = reportDiagnostic;
}

/// <summary>
/// A lowering handler that an annotation may also place on a function. It rewrites the function's body; a handler
/// that only implements <see cref="IFletLoweringHandler"/> still requires a class or struct target (FLET1713).
/// </summary>
public interface IFletFunctionLoweringHandler : IFletLoweringHandler
{
    /// <summary>Returns the function's new body, or null to keep it unchanged.</summary>
    BlockStatementSyntax? RewriteFunction(FletFunctionLoweringContext context);
}

/// <summary>
/// First-party handler generating a lazily initialized static accessor for singleton-style
/// declarations. The result is ordinary Froglet: a private nullable static field plus a static
/// `Instance()` method that constructs the type once and returns the same instance afterwards.
/// The constructor itself stays public; the accessor is the canonical entry point.
/// </summary>
public sealed class FletLazyInstanceLoweringHandler : IFletLoweringHandler
{
    public string Id => "froglet.lowering.lazyInstance";

    public Version Version { get; } = new(1, 0);

    public FletFeaturePermission RequiredPermission => FletFeaturePermission.Compiler;

    public IReadOnlyList<StatementSyntax> GenerateMembers(FletLoweringHandlerContext context)
    {
        FletSyntaxFactory factory = context.Factory;
        string target = context.TargetName;
        const string fieldName = "__froglet_singleton_instance";

        VariableDeclarationSyntax instanceField = factory.Field(
            target,
            fieldName,
            nullable: true,
            isStatic: true,
            isPrivate: true);

        BlockStatementSyntax body = factory.Block(
            factory.Local(target, "current", factory.Member(factory.Name(target), fieldName), nullable: true),
            factory.If(
                factory.Is(factory.Name("current"), target, "existing"),
                factory.Block(factory.Return(factory.Name("existing")))),
            factory.Local(target, "created", factory.Call(factory.Name(target))),
            factory.Statement(factory.AssignMember(factory.Name(target), fieldName, factory.Name("created"))),
            factory.Return(factory.Name("created")));

        FunctionDeclarationSyntax instanceMethod = factory.Method(
            "Instance",
            [],
            target,
            body,
            isStatic: true);

        return [instanceField, instanceMethod];
    }
}

/// <summary>
/// First-party handler generating structural `equals` and `hashCode` hooks over the target's
/// declared instance fields. Equality compares every field pairwise; the hash folds the Int
/// fields deterministically and falls back to a constant when none exist, which is valid (if
/// unselective) hashing. Generated hooks follow the standard pair rule and exact signatures.
/// </summary>
public sealed class FletGenerateEqualityLoweringHandler : IFletLoweringHandler
{
    public string Id => "froglet.lowering.generateEquality";

    public Version Version { get; } = new(1, 0);

    public FletFeaturePermission RequiredPermission => FletFeaturePermission.Compiler;

    public IReadOnlyList<StatementSyntax> GenerateMembers(FletLoweringHandlerContext context)
    {
        FletSyntaxFactory factory = context.Factory;
        string target = context.TargetName;
        List<VariableDeclarationSyntax> fields = context.ExistingMembers
            .OfType<VariableDeclarationSyntax>()
            .Where(field => !field.IsStatic)
            .ToList();
        if (context.ExistingMembers.OfType<FunctionDeclarationSyntax>()
                .Any(method => method.Identifier.Text is "equals" or "hashCode"))
        {
            context.ReportDiagnostic(
                "FLET1714",
                $"'{target}' already declares equals or hashCode; remove the handwritten hooks or " +
                "the generating annotation.");
            return [];
        }

        ExpressionSyntax equality = fields.Count == 0
            ? new LiteralExpressionSyntax(factory.Token(SyntaxKind.TrueKeyword, "true", true))
            : fields
                .Select(field => (ExpressionSyntax)factory.Binary(
                    factory.Member(factory.Name("this"), field.Identifier.Text),
                    SyntaxKind.EqualsEqualsToken,
                    factory.Member(factory.Name("other"), field.Identifier.Text)))
                .Aggregate((left, right) => factory.Binary(left, SyntaxKind.AmpersandAmpersandToken, right));

        FunctionDeclarationSyntax equals = factory.Method(
            "equals",
            [factory.Parameter("other", target)],
            "Bool",
            factory.Block(factory.Return(equality)));

        List<VariableDeclarationSyntax> hashFields = fields
            .Where(field => field.Type?.Name == "Int")
            .ToList();
        ExpressionSyntax hash = hashFields.Count == 0
            ? factory.IntLiteral(0)
            : hashFields
                .Select(field => (ExpressionSyntax)factory.Member(factory.Name("this"), field.Identifier.Text))
                .Aggregate((accumulated, field) => factory.Binary(
                    factory.Binary(accumulated, SyntaxKind.StarToken, factory.IntLiteral(31)),
                    SyntaxKind.PlusToken,
                    field));

        FunctionDeclarationSyntax hashCode = factory.Method(
            "hashCode",
            [],
            "Int",
            factory.Block(factory.Return(hash)));

        return [equals, hashCode];
    }
}
