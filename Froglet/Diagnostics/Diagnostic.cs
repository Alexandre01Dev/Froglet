using Froglet.Text;

namespace Froglet.Diagnostics;

public sealed record Diagnostic(
    string Code,
    string Message,
    string FilePath,
    TextSpan Span,
    TextPosition Position)
{
    /// <summary>Compiler diagnostics are errors; analyzers may choose a quieter severity.</summary>
    public FletDiagnosticSeverity Severity { get; init; } = FletDiagnosticSeverity.Error;

    /// <summary>Only diagnostics with analyzer provenance may be suppressed by <c>@allow</c>.</summary>
    public FletDiagnosticOrigin Origin { get; init; } = FletDiagnosticOrigin.Compiler;

    public string? Help { get; init; }

    public IReadOnlyList<string> Notes { get; init; } = Array.Empty<string>();

    public IReadOnlyList<FletDiagnosticFix> Fixes { get; init; } = Array.Empty<FletDiagnosticFix>();

    public override string ToString() =>
        $"{FilePath}:{Position.Line}:{Position.Column} {Code}: {Message}";
}
