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

    /// <summary>
    /// The platforms whose program the diagnostic holds on, when it holds on some of the targeted platforms only
    /// (FROGLET_SPEC.md §15.4.3); empty when it does not depend on the platform. The message then ends with
    /// <c>(on linux)</c>.
    /// </summary>
    public IReadOnlyList<string> Platforms { get; init; } = Array.Empty<string>();

    public override string ToString() =>
        $"{FilePath}:{Position.Line}:{Position.Column} {Code}: {Message}";
}
