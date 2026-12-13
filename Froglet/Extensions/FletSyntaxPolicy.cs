using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.ProjectSystem;
using Froglet.Text;

namespace Froglet.Extensions;

/// <summary>Which features one module has on, and which the project denies.</summary>
internal sealed record FletSyntaxActivation(
    IReadOnlyList<FletResolvedFeature> Active,
    IReadOnlyDictionary<string, FletSyntaxSetting> Denied);

/// <summary>
/// The library syntax policy (FROGLET_SPEC.md §15.1, "Library syntax"): a library may offer its syntax, never impose it
/// silently, and the project has the last word. A syntax feature is on in a module when the module says <c>use</c> (as
/// before, held to the project's <c>features</c> line), when the project's <c>syntax</c> list names it, when the module
/// imports its library <c>with syntax</c>, when its library is <c>required</c> and the module imports it, or when it is
/// a bundled <c>recommended</c> one (the standard library's). The project's <c>syntax.deny</c> beats all of them.
/// </summary>
internal static class FletSyntaxPolicy
{
    public const string DeniedKeywordCode = "FLET1759";
    public const string DeniedDirectiveCode = "FLET1760";
    public const string NoSyntaxLibraryCode = "FLET1761";
    public const string UnknownEnableCode = "FLET1757";
    public const string UnknownDenyCode = "FLET1758";
    public const string EnabledAndDeniedCode = "FLET1762";

    /// <summary>
    /// Decides one module's features from its directives. <paramref name="useAuthorized"/> says whether a <c>use</c>
    /// activates on its own (the project's <c>features</c> line, or a host that authorizes its features); a
    /// <c>use</c> or a <c>with syntax</c> of a denied syntax, and a <c>with syntax</c> on a module no library brings
    /// syntax for, are reported into <paramref name="diagnostics"/>.
    /// </summary>
    public static FletSyntaxActivation Decide(
        FletPackageSet packages,
        FletSyntaxSettings settings,
        IReadOnlyList<FletModuleDirective> directives,
        Func<FletResolvedFeature, bool> useAuthorized,
        DiagnosticBag diagnostics,
        SourceText source)
    {
        List<FletResolvedFeature> active = [];
        Dictionary<string, FletSyntaxSetting> denied = new(StringComparer.Ordinal);
        HashSet<FletModuleDirective> reported = [];
        foreach (FletResolvedFeature feature in packages.Features)
        {
            if (!FletPackage.BringsSyntax(feature.Feature))
            {
                // A validation feature is project-wide (FletValidationPolicy); only its `use` reaches here, as before.
                if (directives.Any(directive => IsUseOf(directive, feature)) && useAuthorized(feature))
                    active.Add(feature);
                continue;
            }

            FletPackage package = feature.Package;
            if (settings.Denied.FirstOrDefault(entry => Matches(entry.Name, feature)) is { } deny)
            {
                denied[feature.Feature.Name] = deny;
                foreach (FletModuleDirective directive in directives)
                {
                    bool asks = IsUseOf(directive, feature) || (directive.WithSyntax && TouchesLibrary(directive, package));
                    if (asks && reported.Add(directive))
                    {
                        diagnostics.Report(
                            DeniedDirectiveCode,
                            $"The syntax of '{package.Id}' is denied by {deny.Origin}: the project refuses it in every " +
                            $"file, whatever a file asks. {(directive.Kind == FletModuleDirectiveKind.Use ? "Remove this use" : "Drop 'with syntax'")} " +
                            $"or remove '{deny.Name}' from {FletSyntaxSettings.DenyKey}.",
                            source,
                            directive.Span);
                    }
                }
                continue;
            }

            bool on =
                (directives.Any(directive => IsUseOf(directive, feature)) && useAuthorized(feature)) ||
                settings.Enabled.Any(entry => Matches(entry.Name, feature)) ||
                (package.IsBundled && package.SyntaxLevel == FletSyntaxLevel.Recommended) ||
                directives.Any(directive => directive.WithSyntax && TouchesLibrary(directive, package)) ||
                (package.SyntaxLevel == FletSyntaxLevel.Required && directives.Any(directive => TouchesLibrary(directive, package)));
            if (on)
                active.Add(feature);
        }

        foreach (FletModuleDirective directive in directives)
        {
            if (!directive.WithSyntax || reported.Contains(directive))
                continue;
            bool brought = packages.Features.Any(feature =>
                FletPackage.BringsSyntax(feature.Feature) && TouchesLibrary(directive, feature.Package));
            if (!brought)
            {
                diagnostics.Report(
                    NoSyntaxLibraryCode,
                    $"'{directive.Name}' belongs to no installed library that brings syntax, so 'with syntax' has nothing " +
                    "to turn on. Remove it, or install the library whose syntax you want.",
                    source,
                    directive.Span);
            }
        }

        return new FletSyntaxActivation(active, denied);
    }

    /// <summary>
    /// Checks the project's <c>syntax</c> and <c>syntax.deny</c> names against what is installed: an enabled name that
    /// matches nothing is an error (FLET1757), a denied one a warning (FLET1758: a project may refuse a syntax before any
    /// library brings it), and a name in both lists a warning that the deny wins (FLET1762).
    /// </summary>
    public static void CheckProjectSettings(
        FletPackageSet packages,
        FletSyntaxSettings settings,
        DiagnosticBag errors,
        List<Diagnostic> warnings)
    {
        if (settings.IsEmpty || settings.Source is not { } source)
            return;
        foreach (FletSyntaxSetting entry in settings.Entries)
        {
            bool known = packages.Features.Any(feature => FletPackage.BringsSyntax(feature.Feature) && Matches(entry.Name, feature));
            if (!entry.Deny && !known)
            {
                errors.Report(
                    UnknownEnableCode,
                    $"'{entry.Name}' in {FletSyntaxSettings.EnableKey} names no installed syntax: write a library, package, " +
                    $"feature or keyword name ({Installed(packages)}).",
                    source,
                    entry.Span);
            }
            else if (entry.Deny && !known && !FletCoreKeywords.IsKeyword(entry.Name) &&
                     entry.Name is not ("allocation" or "recursion"))
            {
                warnings.Add(Warning(UnknownDenyCode,
                    $"'{entry.Name}' in {FletSyntaxSettings.DenyKey} names no installed syntax yet; it will refuse one " +
                    "that a library brings under this name.",
                    source, entry.Span));
            }
            else if (!entry.Deny && settings.Denied.Any(deny => deny.Name == entry.Name))
            {
                warnings.Add(Warning(EnabledAndDeniedCode,
                    $"'{entry.Name}' is both enabled and denied; {FletSyntaxSettings.DenyKey} wins, so it stays off.",
                    source, entry.Span));
            }
        }
    }

    /// <summary>What the parser says when a module writes the keyword of a syntax that is off there.</summary>
    public static FletInactiveKeyword DescribeInactive(
        FletResolvedFeature feature,
        string keyword,
        FletSyntaxSetting? deny,
        IReadOnlyList<FletSyntaxExtension> definitions)
    {
        string name = feature.Feature.Name;
        FletPackage package = feature.Package;
        if (deny is not null)
        {
            return new FletInactiveKeyword(keyword, name, DeniedKeywordCode,
                $"Syntax '{keyword}' of '{package.Id}' is denied by {deny.Origin}: the project refuses it in every file. " +
                $"Write it in plain Froglet, or remove '{deny.Name}' from {FletSyntaxSettings.DenyKey}.",
                definitions);
        }

        List<string> ways = [$"'{FletSyntaxSettings.EnableKey} = [{package.Id}]' in {FletProjectManifest.DefaultFileName} (the whole project)"];
        if (package.Libraries.Count > 0)
            ways.Add($"'import {package.Libraries[0]}.* with syntax' (this file)");
        ways.Add($"'use {name};' (this file, long form)");
        return new FletInactiveKeyword(keyword, name, "FLET1709",
            $"Syntax '{keyword}' is provided by the installed feature '{name}' and is not enabled here " +
            $"(its library offers it as {FletPackageJsonReader.SyntaxLevelName(package.SyntaxLevel)}). " +
            $"Enable it with {string.Join(", or ", ways)}.",
            definitions);
    }

    /// <summary>
    /// Whether a name of the <c>syntax</c> lists means <paramref name="feature"/>: its package id, its name, one of its
    /// library's modules, one of its keywords or annotations.
    /// </summary>
    public static bool Matches(string name, FletResolvedFeature feature) =>
        string.Equals(name, feature.Package.Id, StringComparison.Ordinal) ||
        string.Equals(name, feature.Feature.Name, StringComparison.Ordinal) ||
        feature.Package.Libraries.Contains(name, StringComparer.Ordinal) ||
        feature.Feature.Syntaxes.Any(syntax => string.Equals(syntax.Pattern[0].Text, name, StringComparison.Ordinal)) ||
        feature.Feature.Annotations.Any(annotation => string.Equals(annotation.Name, name, StringComparison.Ordinal));

    /// <summary>
    /// The permissions a feature turned on by the policy gets: what the project's <c>features</c> line grants it (none
    /// without one) plus <c>declarative</c>; a bundled package's feature gets all it declares, since it ships with the
    /// toolchain that runs it.
    /// </summary>
    public static FletFeaturePermission Grant(FletResolvedFeature feature, FletFeaturePermission authorized) =>
        feature.Package.IsBundled
            ? authorized | feature.Manifest.Permissions
            : authorized | FletFeaturePermission.Declarative;

    private static bool IsUseOf(FletModuleDirective directive, FletResolvedFeature feature) =>
        directive.Kind == FletModuleDirectiveKind.Use &&
        string.Equals(directive.Name, feature.Feature.Name, StringComparison.Ordinal);

    private static bool TouchesLibrary(FletModuleDirective directive, FletPackage package) =>
        package.Libraries.Any(directive.Touches);

    private static string Installed(FletPackageSet packages)
    {
        string[] ids = packages.Packages
            .Where(package => package.Features.Any(FletPackage.BringsSyntax))
            .Select(package => package.Id)
            .ToArray();
        return ids.Length == 0 ? "no library with syntax is installed" : "installed: " + string.Join(", ", ids);
    }

    private static Diagnostic Warning(string code, string message, SourceText source, TextSpan span) =>
        new(code, message, source.FilePath, span, source.GetPosition(span.Start))
        {
            Severity = FletDiagnosticSeverity.Warning
        };
}
