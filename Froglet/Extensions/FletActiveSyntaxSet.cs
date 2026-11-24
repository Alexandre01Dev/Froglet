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
/// The immutable, deterministic registry of syntax extensions and annotations active for one
/// source module. Patterns are indexed by leading keyword before parsing starts; the parser
/// performs one ordinal dictionary lookup per identifier statement head and contains no knowledge
/// of any specific keyword. Keyword conflicts between two active manifests are diagnosed here,
/// naming both features, and never resolved silently.
/// </summary>
public sealed class FletActiveSyntaxSet
{
    public static FletActiveSyntaxSet Empty { get; } = new([], [], new Dictionary<string, string>());

    private readonly Dictionary<string, List<FletActiveSyntax>> _byKeyword;
    private readonly Dictionary<string, FletActiveAnnotation> _annotationsByName;
    private readonly IReadOnlyDictionary<string, string> _inactiveKeywords;

    private FletActiveSyntaxSet(
        IReadOnlyList<FletActiveSyntax> syntaxes,
        IReadOnlyList<FletActiveAnnotation> annotations,
        IReadOnlyDictionary<string, string> inactiveKeywords)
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
    public bool TryGetInactiveKeywordFeature(string keyword, out string? featureName) =>
        _inactiveKeywords.TryGetValue(keyword, out featureName);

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
        TextSpan span)
    {
        List<FletActiveSyntax> syntaxes = [];
        List<FletActiveAnnotation> annotations = [];
        Dictionary<(string Keyword, FletSyntaxCategory Category), FletActiveSyntax> owners = new();
        Dictionary<string, FletActiveAnnotation> annotationOwners = new(StringComparer.Ordinal);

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

        SortedDictionary<string, string> inactiveKeywords = new(StringComparer.Ordinal);
        HashSet<string> activeNames = activeFeatures
            .Select(feature => feature.Feature.Name)
            .ToHashSet(StringComparer.Ordinal);
        foreach (FletResolvedFeature installed in installedPackages.Features)
        {
            if (activeNames.Contains(installed.Feature.Name))
                continue;
            foreach (FletSyntaxExtension definition in installed.Feature.Syntaxes)
            {
                string keyword = definition.Pattern[0].Text!;
                if (!owners.Keys.Any(key => string.Equals(key.Keyword, keyword, StringComparison.Ordinal)))
                    inactiveKeywords.TryAdd(keyword, installed.Feature.Name);
            }
        }

        return new FletActiveSyntaxSet(syntaxes, annotations, inactiveKeywords);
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
}
