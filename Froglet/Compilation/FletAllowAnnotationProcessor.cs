using System.Text.RegularExpressions;
using Froglet.Diagnostics;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Compilation;

internal sealed record FletAllowProcessingResult(
    IReadOnlyList<FletAppliedSuppression> Suppressions,
    IReadOnlyList<Diagnostic> Diagnostics);

/// <summary>Reads built-in allow annotations without granting them authority over compiler diagnostics.</summary>
internal static partial class FletAllowAnnotationProcessor
{
    [GeneratedRegex("^[A-Z][A-Z0-9]{1,31}$", RegexOptions.CultureInvariant)]
    private static partial Regex CodePattern();

    public static FletAllowProcessingResult Collect(SyntaxTree tree)
    {
        List<FletAppliedSuppression> suppressions = [];
        DiagnosticBag diagnostics = new();
        foreach (SyntaxNode node in tree.Root.DescendantsAndSelf())
        {
            IReadOnlyList<StatementSyntax>? statements = node switch
            {
                CompilationUnitSyntax unit => unit.Statements,
                BlockStatementSyntax block => block.Statements,
                ClassDeclarationSyntax declaration => declaration.Members,
                InterfaceDeclarationSyntax declaration => declaration.Members,
                _ => null
            };
            if (statements is null)
                continue;

            for (int index = 0; index < statements.Count; index++)
            {
                if (statements[index] is not AnnotationStatementSyntax annotation ||
                    !string.Equals(annotation.QualifiedName, "allow", StringComparison.Ordinal))
                {
                    continue;
                }

                int targetIndex = index + 1;
                while (targetIndex < statements.Count && statements[targetIndex] is AnnotationStatementSyntax)
                    targetIndex++;
                if (targetIndex >= statements.Count ||
                    !TryGetTarget(statements[targetIndex], out StatementSyntax? target, out string targetName))
                {
                    diagnostics.Report(
                        "FLET2722",
                        "@allow must immediately precede a class, function, or variable declaration.",
                        tree.Text,
                        annotation.Span);
                    continue;
                }

                if (!TryRead(annotation, out string? code, out string? reason, out string error))
                {
                    diagnostics.Report("FLET2721", error, tree.Text, annotation.Span);
                    continue;
                }

                suppressions.Add(new FletAppliedSuppression(
                    code!, reason!, tree.Text.FilePath, annotation.Span, target!.Span, targetName));
            }
        }

        return new FletAllowProcessingResult(Array.AsReadOnly(suppressions.ToArray()), diagnostics.ToArray());
    }

    public static IReadOnlyList<Diagnostic> ReportUnused(
        IReadOnlyList<FletAppliedSuppression> suppressions,
        IReadOnlySet<FletAppliedSuppression> applied,
        SourceText source)
    {
        DiagnosticBag diagnostics = new();
        foreach (FletAppliedSuppression suppression in suppressions)
        {
            if (!applied.Contains(suppression))
            {
                diagnostics.Report("FLET2720",
                    $"@allow({suppression.Code}) did not suppress an analyzer diagnostic and is unused.",
                    source, suppression.AnnotationSpan);
            }
        }
        return diagnostics.ToArray();
    }

    private static bool TryRead(
        AnnotationStatementSyntax annotation,
        out string? code,
        out string? reason,
        out string error)
    {
        code = null;
        reason = null;
        error = "@allow requires a diagnostic code and a nonempty string literal reason " +
            "(for example, @allow(CODE, reason: \"…\")).";
        if (annotation.Arguments.Count != 2)
            return false;

        AnnotationArgumentSyntax codeArgument = annotation.Arguments[0];
        AnnotationArgumentSyntax reasonArgument = annotation.Arguments[1];
        if (!string.Equals(codeArgument.NameToken.Text, "code", StringComparison.Ordinal) ||
            codeArgument.Value is not NameExpressionSyntax codeName ||
            !CodePattern().IsMatch(codeName.IdentifierToken.Text) ||
            !string.Equals(reasonArgument.NameToken.Text, "reason", StringComparison.Ordinal) ||
            reasonArgument.Value is not LiteralExpressionSyntax { Value: string reasonValue } ||
            string.IsNullOrWhiteSpace(reasonValue))
        {
            return false;
        }

        code = codeName.IdentifierToken.Text;
        reason = reasonValue;
        error = string.Empty;
        return true;
    }

    private static bool TryGetTarget(StatementSyntax statement, out StatementSyntax? target, out string name)
    {
        target = statement is ExportDeclarationSyntax export ? export.Declaration : statement;
        name = target switch
        {
            ClassDeclarationSyntax declaration => declaration.Identifier.Text,
            FunctionDeclarationSyntax declaration => declaration.Identifier.Text,
            VariableDeclarationSyntax declaration => declaration.Identifier.Text,
            _ => string.Empty
        };
        return name.Length > 0;
    }
}
