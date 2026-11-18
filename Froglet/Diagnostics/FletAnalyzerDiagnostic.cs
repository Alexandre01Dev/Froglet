using Froglet.Hosting;
using Froglet.Text;

namespace Froglet.Diagnostics;

/// <summary>Severity assigned to a diagnostic produced by a host analyzer.</summary>
public enum FletDiagnosticSeverity
{
    Error,
    Warning,
    Information,
    Hint
}

/// <summary>One source edit offered as a diagnostic fix.</summary>
public sealed record FletDiagnosticEdit(string FilePath, TextSpan Span, string NewText);

/// <summary>A named, potentially multi-file fix for an analyzer diagnostic.</summary>
public sealed record FletDiagnosticFix(string Title, IReadOnlyList<FletDiagnosticEdit> Edits);

/// <summary>A structured diagnostic returned by a registered <see cref="IFletAnalyzer"/>.</summary>
public sealed record FletAnalyzerDiagnostic(
    string Code,
    string Message,
    TextSpan Span,
    FletDiagnosticSeverity Severity = FletDiagnosticSeverity.Warning,
    string? Help = null,
    IReadOnlyList<string>? Notes = null,
    IReadOnlyList<FletDiagnosticFix>? Fixes = null);

/// <summary>Provenance distinguishes suppressible host-analyzer findings from compiler errors.</summary>
public enum FletDiagnosticOrigin
{
    Compiler,
    Analyzer
}

/// <summary>A valid <c>@allow(CODE, reason: "…")</c> attached to a declaration.</summary>
public sealed record FletAppliedSuppression(
    string Code,
    string Reason,
    string FilePath,
    TextSpan AnnotationSpan,
    TextSpan TargetSpan,
    string TargetName);
