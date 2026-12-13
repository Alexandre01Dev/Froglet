using Froglet.Diagnostics;
using Froglet.Lexing;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Extensions;

/// <summary>One activated, conflict-checked syntax extension with its owning feature.</summary>
public sealed record FletActiveSyntax(string FeatureName, FletSyntaxExtension Definition);

/// <summary>One activated annotation with its owning feature.</summary>
public sealed record FletActiveAnnotation(string FeatureName, FletAnnotationExtension Definition);

/// <summary>
/// An installed syntax keyword that is off in one module, and what the parser reports when the module writes it:
/// FLET1709 with the ways to turn it on, or FLET1759 when the project's <c>syntax.deny</c> refuses it.
/// </summary>
public sealed record FletInactiveKeyword(
    string Keyword,
    string FeatureName,
    string Code,
    string Message,
    IReadOnlyList<FletSyntaxExtension> Definitions);

/// <summary>
/// The immutable, deterministic registry of syntax extensions and annotations active for one
/// source module. Patterns are indexed by leading keyword before parsing starts; the parser
/// performs one ordinal dictionary lookup per identifier statement head and contains no knowledge
/// of any specific keyword. Keyword conflicts between two active manifests are diagnosed here,
/// naming both features, and never resolved silently.
/// </summary>
public sealed class FletActiveSyntaxSet
{
    public static FletActiveSyntaxSet Empty { get; } = new([], [], new Dictionary<string, FletInactiveKeyword>());

    private readonly Dictionary<string, List<FletActiveSyntax>> _byKeyword;
    private readonly Dictionary<string, FletActiveAnnotation> _annotationsByName;
    private readonly IReadOnlyDictionary<string, FletInactiveKeyword> _inactiveKeywords;

    private FletActiveSyntaxSet(
        IReadOnlyList<FletActiveSyntax> syntaxes,
        IReadOnlyList<FletActiveAnnotation> annotations,
        IReadOnlyDictionary<string, FletInactiveKeyword> inactiveKeywords)
    {
        Syntaxes = syntaxes;
        Annotations = annotations;
        _inactiveKeywords = inactiveKeywords;
        _byKeyword = new Dictionary<string, List<FletActiveSyntax>>(StringComparer.Ordinal);
        foreach (FletActiveSyntax syntax in syntaxes)
        {
            string keyword = syntax.Definition.Pattern[0].Text!;
            if (!_byKeyword.TryGetValue(keyword, out List<FletActiveSyntax>? list))
            {
                list = [];
                _byKeyword.Add(keyword, list);
            }
            list.Add(syntax);
        }
        _annotationsByName = annotations.ToDictionary(
            annotation => annotation.Definition.Name,
            StringComparer.Ordinal);
    }

    public IReadOnlyList<FletActiveSyntax> Syntaxes { get; }

    public IReadOnlyList<FletActiveAnnotation> Annotations { get; }

    private FletPackageSet? Packages { get; init; }

    /// <summary>Resolve an inline grammar from the same package as the active syntax, as during lowering.</summary>
    public Workbench.LanguageDeclaration? EmbeddedGrammar(string featureName, FletDeclarationTemplate template)
    {
        if (Packages is null || template is not { Kind: "grammar", Module: { } module } ||
            !Syntaxes.Any(s => s.FeatureName == featureName && s.Definition.Lowering.Declarations.Contains(template)))
            return null;
        var grammar = FletFrogletLowering.For(Packages).Grammar(featureName, module);
        return grammar.Embedded ? grammar : null;
    }

    public bool IsEmpty => Syntaxes.Count == 0 && Annotations.Count == 0 && _inactiveKeywords.Count == 0;

    public bool TryGetSyntaxes(string keyword, out IReadOnlyList<FletActiveSyntax> syntaxes)
    {
        if (_byKeyword.TryGetValue(keyword, out List<FletActiveSyntax>? list))
        {
            syntaxes = list;
            return true;
        }
        syntaxes = [];
        return false;
    }

    public bool TryGetAnnotation(string name, out FletActiveAnnotation? annotation) =>
        _annotationsByName.TryGetValue(name, out annotation);

    /// <summary>Maps an installed-but-inactive extension keyword to its owning feature name.</summary>
    public bool TryGetInactiveKeywordFeature(string keyword, out string? featureName)
    {
        featureName = _inactiveKeywords.TryGetValue(keyword, out FletInactiveKeyword? inactive) ? inactive.FeatureName : null;
        return featureName is not null;
    }

    /// <summary>An installed-but-inactive keyword with the diagnostic its use gets.</summary>
    public bool TryGetInactiveKeyword(string keyword, out FletInactiveKeyword? inactive) =>
        _inactiveKeywords.TryGetValue(keyword, out inactive);

    /// <summary>
    /// Builds the registry for one module from its activated features. Keywords colliding with
    /// core Froglet words are rejected at build time (FLET1744); a keyword owned by two active features
    /// in the same category reports the conflict against both manifests.
    /// </summary>
    public static FletActiveSyntaxSet Create(
        IReadOnlyList<FletResolvedFeature> activeFeatures,
        FletPackageSet installedPackages,
        DiagnosticBag diagnostics,
        SourceText source,
        TextSpan span) =>
        Create(activeFeatures, installedPackages, diagnostics, source, span, deniedFeatures: null);

    /// <summary>
    /// Builds the registry as above; <paramref name="deniedFeatures"/> maps a feature the project's <c>syntax.deny</c>
    /// refuses to the line that refuses it, so its keywords report FLET1759 instead of the ways to enable them.
    /// </summary>
    internal static FletActiveSyntaxSet Create(
        IReadOnlyList<FletResolvedFeature> activeFeatures,
        FletPackageSet installedPackages,
        DiagnosticBag diagnostics,
        SourceText source,
        TextSpan span,
        IReadOnlyDictionary<string, ProjectSystem.FletSyntaxSetting>? deniedFeatures)
    {
        List<FletActiveSyntax> syntaxes = [];
        List<FletActiveAnnotation> annotations = [];
        Dictionary<(string Keyword, FletSyntaxCategory Category), FletActiveSyntax> owners = new();
        Dictionary<string, FletActiveAnnotation> annotationOwners = new(StringComparer.Ordinal);
        // Two packages claiming one keyword or annotation (FLET1745) is reported only where both are on: since a
        // library's syntax is off until enabled, installing both is no conflict until a file turns both on.
        Dictionary<string, FletResolvedFeature> keywordPackages = new(StringComparer.Ordinal);
        Dictionary<string, FletResolvedFeature> annotationPackages = new(StringComparer.Ordinal);
        HashSet<string> claimsReported = new(StringComparer.Ordinal);
        bool ClaimConflict(Dictionary<string, FletResolvedFeature> claims, string name, string what, FletResolvedFeature feature)
        {
            if (!claims.TryGetValue(name, out FletResolvedFeature? owner))
            {
                claims.Add(name, feature);
                return false;
            }
            if (string.Equals(owner.Package.Id, feature.Package.Id, StringComparison.Ordinal))
                return false;
            if (claimsReported.Add(what + "|" + feature.Feature.Name))
            {
                diagnostics.Report(
                    FletPackageCodes.ClaimConflict,
                    $"{what} is claimed by package '{owner.Package.Id}' (feature '{owner.Feature.Name}') and by package " +
                    $"'{feature.Package.Id}' (feature '{feature.Feature.Name}'), and both are on here; turn one of them off " +
                    "(drop its use, its 'with syntax' or its name in the project's syntax list, or deny it with syntax.deny).",
                    source,
                    span);
            }
            return true;
        }

        foreach (FletResolvedFeature feature in activeFeatures
                     .OrderBy(feature => feature.Feature.Name, StringComparer.Ordinal))
        {
            foreach (FletSyntaxExtension definition in feature.Feature.Syntaxes)
            {
                string keyword = definition.Pattern[0].Text!;
                // The reader refuses these already; a package a host builds in C# reaches this point unchecked.
                if (FletCoreKeywords.IsKeyword(keyword))
                {
                    diagnostics.Report(
                        FletPackageCodes.CoreKeyword,
                        $"Feature '{feature.Feature.Name}' cannot use the core Froglet keyword " +
                        $"'{keyword}' as an extension keyword: a package may not redefine or shadow it.",
                        source,
                        span);
                    continue;
                }

                if (ClaimConflict(keywordPackages, keyword, $"Syntax keyword '{keyword}'", feature))
                    continue;
                FletActiveSyntax active = new(feature.Feature.Name, definition);
                if (owners.TryGetValue((keyword, definition.Category), out FletActiveSyntax? owner) &&
                    !string.Equals(owner.FeatureName, feature.Feature.Name, StringComparison.Ordinal))
                {
                    diagnostics.Report(
                        "FLET1707",
                        $"Syntax keyword '{keyword}' is declared by both '{owner.FeatureName}' and " +
                        $"'{feature.Feature.Name}' in the same category; deactivate one of the " +
                        "conflicting manifests.",
                        source,
                        span);
                    continue;
                }
                owners[(keyword, definition.Category)] = active;
                syntaxes.Add(active);
            }

            foreach (FletAnnotationExtension annotation in feature.Feature.Annotations)
            {
                if (FletCoreKeywords.IsReservedAnnotation(annotation.Name))
                {
                    diagnostics.Report(
                        FletPackageCodes.CoreKeyword,
                        $"Feature '{feature.Feature.Name}' cannot declare the annotation '@{annotation.Name}': it would " +
                        "shadow a core Froglet keyword or built-in annotation.",
                        source,
                        span);
                    continue;
                }
                if (ClaimConflict(annotationPackages, annotation.Name, $"Annotation '@{annotation.Name}'", feature))
                    continue;
                FletActiveAnnotation active = new(feature.Feature.Name, annotation);
                if (annotationOwners.TryGetValue(annotation.Name, out FletActiveAnnotation? owner) &&
                    !string.Equals(owner.FeatureName, feature.Feature.Name, StringComparison.Ordinal))
                {
                    diagnostics.Report(
                        "FLET1707",
                        $"Annotation '@{annotation.Name}' is declared by both '{owner.FeatureName}' and " +
                        $"'{feature.Feature.Name}'; deactivate one of the conflicting manifests.",
                        source,
                        span);
                    continue;
                }
                annotationOwners[annotation.Name] = active;
                annotations.Add(active);
            }
        }

        SortedDictionary<string, FletInactiveKeyword> inactiveKeywords = new(StringComparer.Ordinal);
        HashSet<string> activeNames = activeFeatures
            .Select(feature => feature.Feature.Name)
            .ToHashSet(StringComparer.Ordinal);
        foreach (FletResolvedFeature installed in installedPackages.Features)
        {
            if (activeNames.Contains(installed.Feature.Name))
                continue;
            ProjectSystem.FletSyntaxSetting? deny = deniedFeatures?.GetValueOrDefault(installed.Feature.Name);
            foreach (FletSyntaxExtension definition in installed.Feature.Syntaxes)
            {
                string keyword = definition.Pattern[0].Text!;
                if (owners.Keys.Any(key => string.Equals(key.Keyword, keyword, StringComparison.Ordinal)))
                    continue;
                if (inactiveKeywords.TryGetValue(keyword, out FletInactiveKeyword? known))
                {
                    if (known.FeatureName == installed.Feature.Name)
                        inactiveKeywords[keyword] = known with { Definitions = [.. known.Definitions, definition] };
                    continue;
                }
                inactiveKeywords.Add(keyword, FletSyntaxPolicy.DescribeInactive(installed, keyword, deny, [definition]));
            }
        }

        return new FletActiveSyntaxSet(syntaxes, annotations, inactiveKeywords) { Packages = installedPackages };
    }
}

/// <summary>
/// Scans a token stream for module-scope <c>use</c> directives without parsing, so activated
/// syntax extensions are known before the module is parsed. The scan is purely lexical: it reads
/// `use` at a statement start followed by a dotted qualified name.
/// </summary>
public static class FletUseScanner
{
    public static IReadOnlyList<string> ScanUseDirectives(SourceText source)
    {
        ArgumentNullException.ThrowIfNull(source);
        Lexer lexer = new(source);
        SyntaxToken[] tokens = lexer.LexAll()
            .Where(token => token.Kind != SyntaxKind.BadToken)
            .ToArray();

        List<string> features = [];
        bool atStatementStart = true;
        for (int index = 0; index < tokens.Length; index++)
        {
            SyntaxToken token = tokens[index];
            if (token.Kind is SyntaxKind.NewLineToken or SyntaxKind.SemicolonToken or
                SyntaxKind.OpenBraceToken or SyntaxKind.CloseBraceToken)
            {
                atStatementStart = true;
                continue;
            }
            if (atStatementStart && token.Kind == SyntaxKind.UseKeyword)
            {
                List<string> segments = [];
                int cursor = index + 1;
                while (cursor < tokens.Length && tokens[cursor].Kind == SyntaxKind.IdentifierToken)
                {
                    segments.Add(tokens[cursor].Text);
                    if (cursor + 1 < tokens.Length && tokens[cursor + 1].Kind == SyntaxKind.DotToken)
                        cursor += 2;
                    else
                        break;
                }
                if (segments.Count > 0)
                    features.Add(string.Join('.', segments));
            }
            atStatementStart = false;
        }
        return features;
    }

    /// <summary>
    /// Every module-scope <c>use</c>, <c>import</c> and <c>include</c> of <paramref name="source"/>, read lexically, with
    /// whether it ends in <c>with syntax</c>: what decides, before parsing, which library syntaxes a file has on.
    /// </summary>
    /// <example>
    /// <c>import units.* with syntax</c> gives <c>(Import, "units", WithSyntax: true)</c>; <c>use acme.units;</c> gives
    /// <c>(Use, "acme.units", false)</c>.
    /// </example>
    public static IReadOnlyList<FletModuleDirective> ScanDirectives(SourceText source)
    {
        ArgumentNullException.ThrowIfNull(source);
        Lexer lexer = new(source);
        SyntaxToken[] tokens = lexer.LexAll()
            .Where(token => token.Kind != SyntaxKind.BadToken)
            .ToArray();

        List<FletModuleDirective> directives = [];
        bool atStatementStart = true;
        for (int index = 0; index < tokens.Length; index++)
        {
            SyntaxToken token = tokens[index];
            if (token.Kind is SyntaxKind.NewLineToken or SyntaxKind.SemicolonToken or
                SyntaxKind.OpenBraceToken or SyntaxKind.CloseBraceToken)
            {
                atStatementStart = true;
                continue;
            }
            if (!atStatementStart || token.Kind is not (SyntaxKind.UseKeyword or SyntaxKind.ImportKeyword or SyntaxKind.IncludeKeyword))
            {
                atStatementStart = false;
                continue;
            }
            atStatementStart = false;

            FletModuleDirectiveKind kind = token.Kind switch
            {
                SyntaxKind.UseKeyword => FletModuleDirectiveKind.Use,
                SyntaxKind.ImportKeyword => FletModuleDirectiveKind.Import,
                _ => FletModuleDirectiveKind.Include
            };
            List<string> segments = [];
            int cursor = index + 1;
            int end = token.Span.End;
            while (cursor < tokens.Length && tokens[cursor].Kind == SyntaxKind.IdentifierToken)
            {
                segments.Add(tokens[cursor].Text);
                end = tokens[cursor].Span.End;
                cursor++;
                if (cursor < tokens.Length && tokens[cursor].Kind == SyntaxKind.DotToken)
                    cursor++;
                else
                    break;
            }
            if (segments.Count == 0)
                continue;
            // The rest of an import's path (`.*`, `.{a, b}`) or an include's `as alias`, up to the end of the statement.
            while (cursor < tokens.Length && tokens[cursor].Kind is SyntaxKind.StarToken or SyntaxKind.OpenBraceToken)
            {
                if (tokens[cursor].Kind == SyntaxKind.StarToken)
                {
                    end = tokens[cursor++].Span.End;
                    break;
                }
                while (cursor < tokens.Length && tokens[cursor].Kind != SyntaxKind.CloseBraceToken)
                    cursor++;
                if (cursor < tokens.Length)
                    end = tokens[cursor++].Span.End;
                break;
            }
            if (cursor + 1 < tokens.Length && tokens[cursor].Kind == SyntaxKind.AsKeyword)
                cursor += 2;
            bool withSyntax = cursor + 1 < tokens.Length &&
                IsWord(tokens[cursor], "with") && IsWord(tokens[cursor + 1], "syntax");
            if (withSyntax)
                end = tokens[cursor + 1].Span.End;
            directives.Add(new FletModuleDirective(kind, string.Join('.', segments), withSyntax,
                TextSpan.FromBounds(token.Span.Start, end)));
            index = withSyntax ? cursor + 1 : cursor - 1;
        }
        return directives;
    }

    private static bool IsWord(SyntaxToken token, string text) =>
        token.Kind == SyntaxKind.IdentifierToken && string.Equals(token.Text, text, StringComparison.Ordinal);
}

/// <summary>What a module-scope directive found by <see cref="FletUseScanner.ScanDirectives"/> is.</summary>
public enum FletModuleDirectiveKind
{
    Use,
    Import,
    Include
}

/// <summary>
/// One module-scope <c>use</c>, <c>import</c> or <c>include</c>: <see cref="Name"/> is the feature, or the dotted
/// path as written up to <c>.*</c> or <c>.{</c> (an import's path ends with the imported name).
/// </summary>
public sealed record FletModuleDirective(FletModuleDirectiveKind Kind, string Name, bool WithSyntax, TextSpan Span)
{
    /// <summary>Whether the directive reaches <paramref name="library"/>: the same path, or a path under it.</summary>
    /// <example><c>import units.si.meter</c> touches <c>units</c> and <c>units.si</c>, not <c>unit</c>.</example>
    public bool Touches(string library) =>
        Kind != FletModuleDirectiveKind.Use &&
        (string.Equals(Name, library, StringComparison.Ordinal) ||
         Name.StartsWith(library + ".", StringComparison.Ordinal));
}
