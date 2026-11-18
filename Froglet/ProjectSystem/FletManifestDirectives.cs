using Froglet.Diagnostics;
using Froglet.Text;

namespace Froglet.ProjectSystem;

/// <summary>The Froglet edition a project or file is written in.</summary>
public enum FletEdition
{
    /// <summary>Froglet 0.1 semantics with gradual typing; the default.</summary>
    Gradual,

    /// <summary>The strict edition (no semantics yet: reserved for the strict rule set).</summary>
    Strict
}

/// <summary>
/// Claims manifest lines starting with one word (for example <c>web</c>, <c>server</c>, <c>db</c>) and turns
/// them into a typed configuration object.
/// </summary>
/// <remarks>
/// Registered with <see cref="Froglet.Hosting.FletHostBuilder.AddManifestDirectiveProvider"/>. A line whose
/// first word no provider claims is still rejected with <c>FLET1501</c>. Built-in words (<c>include</c>,
/// <c>feature</c>, <c>package</c>, <c>startup</c>, <c>edition</c>) cannot be claimed.
/// </remarks>
public interface IFletManifestDirectiveProvider
{
    /// <summary>The first word this provider claims; a Froglet identifier.</summary>
    string Keyword { get; }

    /// <summary>
    /// Parses every claimed line of one manifest, in order. Called once per manifest, also when no line is
    /// claimed (with an empty list), so a provider can supply defaults.
    /// </summary>
    FletManifestDirectiveResult Parse(FletManifestDirectiveContext context, IReadOnlyList<FletManifestDirective> directives);
}

/// <summary>The manifest being parsed.</summary>
/// <param name="FilePath">The manifest path.</param>
/// <param name="ProjectDirectory">The manifest directory, or <see langword="null"/> for an in-memory path.</param>
public sealed record FletManifestDirectiveContext(string FilePath, string? ProjectDirectory);

/// <summary>One whitespace-separated word of a manifest line, with its absolute span in the manifest.</summary>
public sealed record FletManifestToken(string Text, TextSpan Span);

/// <summary>One claimed manifest line: comment and trailing semicolon removed, split on whitespace.</summary>
/// <param name="Keyword">The first word.</param>
/// <param name="Line">The one-based line number.</param>
/// <param name="Tokens">Every word, the keyword included.</param>
/// <param name="Span">The declaration span in the manifest text.</param>
public sealed record FletManifestDirective(
    string Keyword,
    int Line,
    IReadOnlyList<FletManifestToken> Tokens,
    TextSpan Span)
{
    /// <summary>The words after the keyword.</summary>
    public IReadOnlyList<FletManifestToken> Arguments => Tokens.Skip(1).ToArray();
}

/// <summary>The outcome of <see cref="IFletManifestDirectiveProvider.Parse"/>.</summary>
public sealed class FletManifestDirectiveResult
{
    public FletManifestDirectiveResult(object? value, IEnumerable<FletProviderDiagnostic>? diagnostics = null)
    {
        Value = value;
        Diagnostics = diagnostics?.ToArray() ?? Array.Empty<FletProviderDiagnostic>();
    }

    /// <summary>The typed configuration, retrievable with <see cref="FletProjectManifest.TryGetDirective{T}"/>.</summary>
    public object? Value { get; }

    /// <summary>Errors; spans are relative to the manifest text.</summary>
    public IReadOnlyList<FletProviderDiagnostic> Diagnostics { get; }
}
