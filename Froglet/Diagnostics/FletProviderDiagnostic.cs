using Froglet.Text;

namespace Froglet.Diagnostics;

/// <summary>
/// A diagnostic produced by a host-registered provider (source module, generated module, or
/// manifest directive provider).
/// </summary>
/// <remarks>
/// Providers own their diagnostic codes (for example <c>LF1xxx</c> for a style language). The span
/// is relative to <see cref="FilePath"/> when it is set; otherwise it is relative to the file the
/// provider was given: the provider's own source file, the project manifest, or — for generated
/// modules — the declaration that requested the module.
/// </remarks>
public sealed record FletProviderDiagnostic(
    string Code,
    string Message,
    TextSpan Span,
    string? FilePath = null);
