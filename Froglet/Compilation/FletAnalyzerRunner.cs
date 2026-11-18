using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

internal sealed record FletAnalyzerRunResult(
    IReadOnlyList<Diagnostic> Diagnostics,
    IReadOnlyList<FletAppliedSuppression> AppliedSuppressions);

internal static class FletAnalyzerRunner
{
    public static FletAnalyzerRunResult Run(
        IReadOnlyList<IFletAnalyzer> analyzers,
        IReadOnlyList<SyntaxTree> sourceTrees,
        IReadOnlyList<FletAppliedSuppression> suppressions,
        Func<SyntaxTree, SyntaxTree> snapshotFactory,
        bool isLinkedSyntax)
    {
        List<Diagnostic> analyzerDiagnostics = [];
        foreach (SyntaxTree sourceTree in sourceTrees)
        {
            foreach (IFletAnalyzer analyzer in analyzers)
            {
                try
                {
                    SyntaxTree snapshot = snapshotFactory(sourceTree);
                    FletAnalyzerContext context = new(
                        snapshot,
                        BuildTypeFacts(snapshot),
                        isLinkedSyntax);
                    IReadOnlyList<FletAnalyzerDiagnostic> reported = analyzer.Analyze(context) ?? [];
                    foreach (FletAnalyzerDiagnostic item in reported)
                    {
                        if (item is null ||
                            string.IsNullOrWhiteSpace(item.Code) ||
                            string.IsNullOrWhiteSpace(item.Message))
                        {
                            continue;
                        }
                        TextSpan span = Clamp(item.Span, snapshot.Text.Length);
                        analyzerDiagnostics.Add(new Diagnostic(
                            item.Code,
                            item.Message,
                            snapshot.Text.FilePath,
                            span,
                            snapshot.Text.GetPosition(span.Start))
                        {
                            Severity = item.Severity,
                            Origin = FletDiagnosticOrigin.Analyzer,
                            Help = item.Help,
                            Notes = Array.AsReadOnly((item.Notes ?? []).ToArray()),
                            Fixes = Array.AsReadOnly((item.Fixes ?? [])
                                .Select(fix => new FletDiagnosticFix(
                                    fix.Title,
                                    Array.AsReadOnly(fix.Edits.ToArray())))
                                .ToArray())
                        });
                    }
                }
                catch (Exception exception)
                {
                    TextSpan span = new(0, 0);
                    analyzerDiagnostics.Add(new Diagnostic(
                        "FLET2700",
                        $"Analyzer '{analyzer.GetType().FullName}' failed: " +
                        $"{exception.GetType().Name}: {exception.Message}",
                        sourceTree.Text.FilePath,
                        span,
                        sourceTree.Text.GetPosition(0))
                    {
                        Severity = FletDiagnosticSeverity.Warning
                    });
                }
            }
        }

        HashSet<FletAppliedSuppression> applied = [];
        List<Diagnostic> visible = [];
        foreach (Diagnostic diagnostic in analyzerDiagnostics)
        {
            FletAppliedSuppression? matched = diagnostic.Origin != FletDiagnosticOrigin.Analyzer
                ? null
                : suppressions.FirstOrDefault(suppression =>
                string.Equals(suppression.FilePath, diagnostic.FilePath, StringComparison.Ordinal) &&
                string.Equals(suppression.Code, diagnostic.Code, StringComparison.Ordinal) &&
                IsInside(suppression.TargetSpan, diagnostic.Span));
            if (matched is null)
                visible.Add(diagnostic);
            else
                applied.Add(matched);
        }

        foreach (FletAppliedSuppression suppression in suppressions)
        {
            if (applied.Contains(suppression))
                continue;
            SourceText source = sourceTrees.FirstOrDefault(tree =>
                string.Equals(tree.Text.FilePath, suppression.FilePath, StringComparison.Ordinal))?.Text ??
                SourceText.From(string.Empty, suppression.FilePath);
            DiagnosticBag unused = new();
            unused.Report("FLET2720",
                $"@allow({suppression.Code}) did not suppress an analyzer diagnostic and is unused.",
                source,
                suppression.AnnotationSpan);
            visible.Add(unused.ToArray()[0] with { Severity = FletDiagnosticSeverity.Warning });
        }

        return new FletAnalyzerRunResult(
            Array.AsReadOnly(visible.ToArray()),
            Array.AsReadOnly(suppressions.Where(applied.Contains).ToArray()));
    }

    public static FletAnalyzerTypeFacts BuildTypeFacts(SyntaxTree tree)
    {
        List<FletAnalyzerTypeFact> facts = [];
        foreach (SyntaxNode node in tree.Root.DescendantsAndSelf())
        {
            switch (node)
            {
                case ClassDeclarationSyntax declaration:
                    facts.Add(new FletAnalyzerTypeFact(declaration.Identifier.Text, declaration.Identifier.Text,
                        declaration.IsStruct ? "struct" : "class", declaration.Span));
                    break;
                case InterfaceDeclarationSyntax declaration:
                    facts.Add(new FletAnalyzerTypeFact(declaration.Identifier.Text, declaration.Identifier.Text,
                        "interface", declaration.Span));
                    break;
                case FunctionDeclarationSyntax declaration when declaration.ReturnType is not null:
                    facts.Add(new FletAnalyzerTypeFact(declaration.Identifier.Text, declaration.ReturnType.Name,
                        "function-return", declaration.Span));
                    break;
                case ParameterSyntax parameter when parameter.Type is not null:
                    facts.Add(new FletAnalyzerTypeFact(parameter.Identifier.Text, parameter.Type.Name,
                        "parameter", parameter.Span));
                    break;
                case VariableDeclarationSyntax declaration when declaration.Type is not null:
                    facts.Add(new FletAnalyzerTypeFact(declaration.Identifier.Text, declaration.Type.Name,
                        "variable", declaration.Span));
                    break;
                case VariableDeclarationSyntax { Initializer: LiteralExpressionSyntax literal } declaration:
                    string? type = literal.Value switch
                    {
                        bool => "Bool",
                        int or long => "Int",
                        float or double => "Float",
                        string => "String",
                        _ => null
                    };
                    if (type is not null)
                    {
                        facts.Add(new FletAnalyzerTypeFact(declaration.Identifier.Text, type,
                            "inferred-variable", declaration.Span));
                    }
                    break;
            }
        }
        return new FletAnalyzerTypeFacts(Array.AsReadOnly(facts.ToArray()));
    }

    private static bool IsInside(TextSpan target, TextSpan diagnostic) =>
        diagnostic.Length == 0
            ? diagnostic.Start >= target.Start && diagnostic.Start <= target.End
            : diagnostic.Start < target.End && diagnostic.End > target.Start;

    private static TextSpan Clamp(TextSpan span, int length)
    {
        int start = Math.Clamp(span.Start, 0, length);
        int end = Math.Clamp(span.End, start, length);
        return TextSpan.FromBounds(start, end);
    }
}
