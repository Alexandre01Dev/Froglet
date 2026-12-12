using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.ProjectSystem;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Extensions;

/// <summary>Declarative, project-wide checks. Packages select rules but never supply executable validators.</summary>
public sealed class FletValidationPolicy
{
    public static FletValidationPolicy Empty { get; } = new([], []);

    public static IReadOnlyList<string> SupportedRules { get; } = Array.AsReadOnly(new[]
    {
        "explicit-types", "no-any", "explicit-mutability", "no-ref",
        "unused-imports", "must-use-result", "no-implicit-numeric-conversions",
    });

    public static IReadOnlyList<string> SupportedSyntax { get; } = Array.AsReadOnly(new[]
    {
        "class", "inheritance", "async", "throw", "try", "lambda", "wildcard-import",
        "type-first-declaration", "name-first-declaration", "nullable-loop", "safe-access", "cast",
        "fat-arrow-lambda",
    });

    private readonly HashSet<string> _rules;
    private readonly HashSet<string> _syntax;

    private FletValidationPolicy(IEnumerable<string> rules, IEnumerable<string> syntax)
    {
        _rules = new(rules, StringComparer.Ordinal);
        _syntax = new(syntax, StringComparer.Ordinal);
    }

    public bool Has(string rule) => _rules.Contains(rule);
    public bool Forbids(string syntax) => _syntax.Contains(syntax);
    public bool IsEmpty => _rules.Count == 0 && _syntax.Count == 0;
    public static bool IsRule(string rule) => SupportedRules.Contains(rule, StringComparer.Ordinal);
    public static bool IsSyntax(string syntax) => SupportedSyntax.Contains(syntax, StringComparer.Ordinal);

    internal static FletValidationPolicy Resolve(
        FletPackageSet packages, FletProjectSettings settings, DiagnosticBag diagnostics)
    {
        List<FletPackageFeature> active = [];
        // Authorization is deliberately explicit even for embedded hosts: installing a package alone changes nothing.
        foreach (FletProjectFeatureAuthorization authorization in settings.AuthorizedFeatures)
        {
            if (!packages.TryGetFeature(authorization.Name, out FletResolvedFeature? resolved))
                continue;
            FletPackageFeature feature = resolved!.Feature;
            if (feature.ValidationRules.Count == 0 && feature.ForbiddenSyntax.Count == 0)
                continue;
            if (feature.ValidationRules.Any(rule => !IsRule(rule)) ||
                feature.ForbiddenSyntax.Any(syntax => !IsSyntax(syntax)) ||
                feature.Syntaxes.Count > 0 || feature.Annotations.Count > 0)
            {
                diagnostics.Report("FLET1701", $"Validation feature '{feature.Name}' has an invalid rule definition.",
                    authorization.Source, authorization.Span);
                continue;
            }
            if ((authorization.Permissions & feature.Permissions) != feature.Permissions)
            {
                diagnostics.Report("FLET1603", $"Validation feature '{feature.Name}' lacks its required permissions.",
                    authorization.Source, authorization.Span);
                continue;
            }
            active.Add(feature);
        }
        return active.Count == 0 ? Empty : new(
            active.SelectMany(feature => feature.ValidationRules), active.SelectMany(feature => feature.ForbiddenSyntax));
    }

    public IReadOnlyList<Diagnostic> CheckSyntax(SyntaxTree tree)
    {
        if (IsEmpty)
            return [];
        List<Diagnostic> diagnostics = [];
        foreach (SyntaxNode node in tree.Root.DescendantsAndSelf())
        {
            if (Has("explicit-types"))
            {
                if (node is VariableDeclarationSyntax { Type: null } variable)
                    Report("FLINT1001", "An explicit variable type is required.", variable.Identifier.Span);
                if (node is ParameterSyntax { Type: null } parameter)
                    Report("FLINT1001", "An explicit parameter type is required.", parameter.Identifier.Span);
                if (node is FunctionDeclarationSyntax { ReturnType: null } function)
                    Report("FLINT1001", "An explicit function return type is required (Void included).", function.Identifier.Span);
            }
            if (Has("no-any") && node is TypeReferenceSyntax type &&
                (type.BaseName == "Any" || type.BaseName is "List" or "Map" && type.TypeArguments.Count == 0))
                Report("FLINT1002", "Any and untyped collections are forbidden by this profile.", type.Span);
            if (Has("explicit-mutability") && node is VariableDeclarationSyntax { Keyword: null } mutable &&
                !mutable.IsReadonly)
                Report("FLINT1003", "Declare mutability explicitly with var, const or readonly.", mutable.Identifier.Span);
            if (Has("no-ref") && node is ReferenceExpressionSyntax or VariableDeclarationSyntax { IsReference: true } or
                ParameterSyntax { IsReference: true })
                Report("FLINT1004", "References are forbidden by this profile.", node.Span);

            string? syntax = node switch
            {
                ClassDeclarationSyntax => "class",
                TryStatementSyntax => "try",
                ThrowExpressionSyntax or ThrowStatementSyntax => "throw",
                AnonymousFunctionExpressionSyntax => "lambda",
                ImportDeclarationSyntax { IsWildcard: true } => "wildcard-import",
                VariableDeclarationSyntax { IsTypeFirst: true } => "type-first-declaration",
                VariableDeclarationSyntax => "name-first-declaration",
                MemberAccessExpressionSyntax { IsSafe: true } or IndexExpressionSyntax { IsSafe: true } => "safe-access",
                CastExpressionSyntax => "cast",
                _ => null,
            };
            if (syntax is not null && Forbids(syntax))
                Report("FLINT1005", $"Syntax '{syntax}' is forbidden by this profile.", node.Span);
            // `->` is the lambda arrow; `=>` stays an alias for older code (FROGLET_SPEC.md §10). Match and
            // `when platform` arms keep `=>` and are other nodes, so only a function value's arrow is checked.
            if (Forbids("fat-arrow-lambda") && node is AnonymousFunctionExpressionSyntax { ArrowToken: { Text: "=>" } fatArrow })
                Report("FLINT1005", "Write the lambda arrow as '->': the '=>' alias is forbidden by this profile.",
                    fatArrow.Span);
            if (Forbids("inheritance") && node is ClassDeclarationSyntax { BaseType: not null } inherited)
                Report("FLINT1005", "Inheritance is forbidden by this profile.", inherited.BaseType.Span);
            if (Forbids("async") && (node is AwaitExpressionSyntax ||
                node is FunctionDeclarationSyntax { IsAsync: true } || node is ForStatementSyntax { AwaitKeyword: not null }))
                Report("FLINT1005", "Async syntax is forbidden by this profile.", node.Span);
        }
        if (Has("unused-imports"))
            diagnostics.AddRange(FletImportUsage.FindUnusedImports(tree, FletDiagnosticSeverity.Error));
        return diagnostics.DistinctBy(diagnostic => (diagnostic.Code, diagnostic.Span)).ToArray();

        void Report(string code, string message, TextSpan span) =>
            diagnostics.Add(new Diagnostic(code, message, tree.Text.FilePath, span, tree.Text.GetPosition(span.Start)));
    }
}
