using Froglet.Hosting;

namespace Froglet.Extensions;

/// <summary>The Froglet language version used for package compatibility checks.</summary>
public static class FletLanguageVersion
{
    public static Version Current { get; } = new(0, 1);

    internal static bool Supports(Version minimum) => Normalize(minimum) <= Normalize(Current);

    private static Version Normalize(Version version) => new(
        version.Major, version.Minor, Math.Max(0, version.Build), Math.Max(0, version.Revision));
}

/// <summary>The grammar category a JSON-declared syntax extension plugs into.</summary>
public enum FletSyntaxCategory
{
    TopLevelDeclaration,
    TypeDeclaration,
    MemberDeclaration,
    Modifier,
    Statement,
    ExpressionHead,
    Annotation
}

/// <summary>The contexts a syntax extension may appear in; enforced during lowering.</summary>
[Flags]
public enum FletSyntaxContexts
{
    None = 0,
    TopLevel = 1 << 0,
    ClassBody = 1 << 1,
    Block = 1 << 2,
    Expression = 1 << 3
}

/// <summary>The safe, versioned pattern element kinds a manifest may combine.</summary>
public enum FletPatternElementKind
{
    Keyword,
    Punctuation,
    Identifier,
    QualifiedName,
    TypeReference,
    ParameterList,
    Expression,
    Statement,
    Block,
    ClassBody,
    MemberDeclaration,
    Optional,
    Repeat,
    Choice,
    /// <summary>
    /// A brace-balanced run of tokens, kept as source text and never parsed as Froglet: the input of a
    /// <c>froglet</c> lowering (<see cref="FletDeclarationTemplate.Module"/>), which reads it with its own grammar.
    /// </summary>
    Tokens,
    /// <summary>
    /// A parenthesis-balanced run of tokens, <c>( … )</c>, kept as source text like <see cref="Tokens"/>. With words
    /// in <see cref="FletPatternElement.Text"/> (JSON <c>followedBy</c>), it only matches when one of them follows the
    /// closing parenthesis: as a pattern's second element, <c>pool(4) for</c> is the syntax and <c>pool(4)</c> a call.
    /// </summary>
    Parentheses
}

/// <summary>One element of a compiled-from-JSON syntax pattern.</summary>
public sealed record FletPatternElement(
    FletPatternElementKind Kind,
    string? Text = null,
    string? Capture = null,
    IReadOnlyList<FletPatternElement>? Elements = null,
    string? Separator = null,
    int MaxCount = 0);

/// <summary>A reference to an explicitly registered, versioned lowering handler.</summary>
public sealed record FletHandlerReference(string Id, Version Version);

/// <summary>A name or type source inside a lowering template: a capture or a literal template.</summary>
public sealed record FletTemplateValue(string? Capture = null, string? Template = null, bool Optional = false);

/// <summary>The declarative expression templates a lowering may build.</summary>
public sealed record FletExpressionTemplate(
    string Kind,
    string? Capture = null,
    string? Name = null,
    string? Operator = null,
    long IntegerValue = 0,
    string? StringTemplate = null,
    IReadOnlyList<FletExpressionTemplate>? Arguments = null,
    FletExpressionTemplate? Left = null,
    FletExpressionTemplate? Right = null);

/// <summary>
/// One generated field inside a lowered declaration. <see cref="ForEach"/> names a capture of a repeated pattern element:
/// the field is generated once per occurrence, each seeing that occurrence under the capture's name. A static field
/// whose <see cref="Default"/> is not a literal is declared without one and assigned when the module starts.
/// </summary>
public sealed record FletFieldTemplate(
    FletTemplateValue Type,
    FletTemplateValue Name,
    bool IsStatic = false,
    bool IsPrivate = false,
    FletExpressionTemplate? Default = null,
    string? ForEach = null);

/// <summary>
/// One declaration produced by a declarative lowering. <see cref="ForEach"/> repeats it once per occurrence of a
/// capture; <see cref="Cases"/> gives an <c>enum</c> one variant per occurrence of a capture; <see cref="Value"/> is a
/// <c>global</c>'s initializer built from an expression template rather than captured. A <c>froglet</c> declaration
/// runs <see cref="Function"/> of the package's <see cref="Module"/> on the construct's source text, and the Froglet it
/// answers is the lowering (FletFrogletLowering: off unless the project grants the feature <c>lowering-code</c>).
/// </summary>
public sealed record FletDeclarationTemplate(
    string Kind,
    FletTemplateValue? Name = null,
    FletTemplateValue? Type = null,
    FletTemplateValue? Body = null,
    FletTemplateValue? Initializer = null,
    FletTemplateValue? Parameters = null,
    IReadOnlyList<string>? Interfaces = null,
    IReadOnlyList<FletFieldTemplate>? Fields = null,
    IReadOnlyList<FletHandlerReference>? Handlers = null,
    FletExpressionTemplate? Expression = null,
    string? PassthroughCapture = null,
    IReadOnlyDictionary<string, string>? Metadata = null,
    string? ForEach = null,
    FletTemplateValue? Cases = null,
    FletExpressionTemplate? Value = null,
    string? Module = null,
    string? Function = null);

/// <summary>The complete declarative lowering of one syntax extension.</summary>
public sealed record FletLoweringTemplate(IReadOnlyList<FletDeclarationTemplate> Declarations);

/// <summary>One JSON-declared syntax extension owned by a feature manifest.</summary>
public sealed record FletSyntaxExtension(
    string Id,
    FletSyntaxCategory Category,
    FletSyntaxContexts Contexts,
    IReadOnlyList<FletPatternElement> Pattern,
    FletLoweringTemplate Lowering,
    string? Documentation = null,
    string? Snippet = null);

/// <summary>One parameter of a JSON-declared annotation.</summary>
public sealed record FletAnnotationParameter(
    string Name,
    string TypeName,
    bool Required = false,
    object? DefaultValue = null);

/// <summary>The distinct annotation target kinds a manifest may declare.</summary>
[Flags]
public enum FletAnnotationTargets
{
    None = 0,
    Class = 1 << 0,
    Struct = 1 << 1,
    Global = 1 << 2,
    Function = 1 << 3
}

/// <summary>One JSON-declared annotation owned by a feature manifest.</summary>
public sealed record FletAnnotationExtension(
    string Name,
    FletAnnotationTargets Targets,
    IReadOnlyList<FletAnnotationParameter> Parameters,
    bool Repeatable,
    FletHandlerReference? Handler = null,
    IReadOnlyDictionary<string, string>? Metadata = null,
    string? Documentation = null);

/// <summary>One independently activatable feature declared by a package.</summary>
public sealed record FletPackageFeature(
    string Name,
    FletFeaturePermission Permissions,
    IReadOnlyList<string> RequiredModules,
    IReadOnlyList<string> IncompatibleFeatures,
    IReadOnlyList<FletSyntaxExtension> Syntaxes,
    IReadOnlyList<FletAnnotationExtension> Annotations,
    string? Documentation = null)
{
    /// <summary>Project-wide validation rules enabled when this feature is explicitly authorized.</summary>
    public IReadOnlyList<string> ValidationRules { get; init; } = [];

    /// <summary>Core syntax constructs this validation feature disallows.</summary>
    public IReadOnlyList<string> ForbiddenSyntax { get; init; } = [];

    /// <summary>The equivalent installed manifest used by the ordinary activation pipeline.</summary>
    public FletFeatureManifest ToManifest(Version packageVersion) => new(
        Name,
        packageVersion,
        FletApiVersion.V1,
        Permissions,
        RequiredModules,
        IncompatibleFeatures,
        Documentation);
}

/// <summary>One declared dependency on another installed package.</summary>
public sealed record FletPackageDependency(string Id, Version MinimumVersion)
{
    /// <summary>Optional SemVer constraint; absent means the legacy inclusive minimum.</summary>
    public string? Constraint { get; init; }

    internal string EffectiveConstraint => Constraint ?? $">={MinimumVersion}";
}

/// <summary>
/// How a library offers its syntax to the projects that use it (FROGLET_SPEC.md §15.1, "Library syntax"). A library
/// may offer its syntax, never impose it silently; the project's <c>syntax.deny</c> always wins.
/// </summary>
/// <example>
/// In <c>froglet-package.json</c>: <c>"syntaxLevel": "recommended"</c>.
/// </example>
public enum FletSyntaxLevel
{
    /// <summary>Off until the project enables it (<c>syntax = [lib]</c>, <c>import lib.* with syntax</c>, <c>use</c>).</summary>
    Optional,

    /// <summary><c>frog add</c> asks and writes the answer into <c>project.pad</c>; a bundled <c>std</c> one is on everywhere.</summary>
    Recommended,

    /// <summary>On in each file that imports or includes the library, and only there.</summary>
    Required
}

/// <summary>
/// One installed JSON language-extension package. Instances are immutable, carry a stable content
/// hash for deterministic caching, and never reference executable code: behavior beyond the
/// declarative lowering model is reached only through registered handler identifiers.
/// </summary>
public sealed record FletPackage(
    string Id,
    Version Version,
    Version MinimumFrogletVersion,
    IReadOnlyList<FletPackageDependency> Dependencies,
    IReadOnlyList<FletPackageFeature> Features,
    string SourcePath,
    string ContentHash,
    string? Documentation = null)
{
    /// <summary>Full SemVer text; the existing Version property remains available to hosts.</summary>
    public string SemanticVersion { get; init; } = Version.ToString();

    /// <summary>How the package offers its syntax (<c>"syntaxLevel"</c>); <see cref="FletSyntaxLevel.Optional"/> when unsaid.</summary>
    public FletSyntaxLevel SyntaxLevel { get; init; } = FletSyntaxLevel.Optional;

    /// <summary>
    /// The modules whose import brings this syntax along: a library package's name, a bundled package's modules. A
    /// file importing one of them (or a module under it) may write <c>with syntax</c>, and a
    /// <see cref="FletSyntaxLevel.Required"/> syntax turns on there by itself. Empty for a package with no module.
    /// </summary>
    /// <example><c>package with { Libraries = ["units"] }</c>: <c>import units.* with syntax</c> enables it.</example>
    public IReadOnlyList<string> Libraries { get; init; } = [];

    /// <summary>
    /// Whether the package ships with the toolchain (<c>Bundled/</c>, owner <c>std</c> or <c>froglet</c>): its features get
    /// the permissions they declare, and a <see cref="FletSyntaxLevel.Recommended"/> syntax is on in every project.
    /// </summary>
    public bool IsBundled { get; init; }

    /// <summary>Reads a file beside the package's document when it is not on disk (a bundled package), or null.</summary>
    internal Func<string, string?>? ReadFile { get; init; }

    /// <summary>The leading keywords of every syntax the package declares, in ordinal order.</summary>
    public IReadOnlyList<string> SyntaxKeywords => Features
        .SelectMany(feature => feature.Syntaxes)
        .Select(syntax => syntax.Pattern[0].Text!)
        .Distinct(StringComparer.Ordinal)
        .Order(StringComparer.Ordinal)
        .ToArray();

    /// <summary>Whether a feature brings syntax or annotations (a validation-only feature is project-wide and is not).</summary>
    internal static bool BringsSyntax(FletPackageFeature feature) =>
        feature.Syntaxes.Count > 0 || feature.Annotations.Count > 0;
}
