namespace Froglet.LanguageServer.Mcp.Explain;

/// <summary>A paragraph of the language specification that cites a code.</summary>
public sealed record SpecificationExcerpt(string Section, string Text);

/// <summary>
/// What <c>frog_explain</c> says about one diagnostic code. The fields follow the A17 catalogue's shape
/// (reason, help, a failing and a fixed example) so that catalogue can be plugged in once it is merged.
/// </summary>
/// <param name="Code">The code, such as <c>FLET1202</c>.</param>
/// <param name="Cause">What the code means.</param>
/// <param name="Help">How to fix it; null when no general advice exists.</param>
/// <param name="FailingExample">A complete program that reports the code; null when none is catalogued.</param>
/// <param name="FixedExample">The same program, fixed; null with <paramref name="FailingExample"/>.</param>
/// <param name="Specification">The specification's paragraphs that cite the code.</param>
/// <param name="Source">Where the explanation comes from, for example <c>catalogue</c> or <c>specification</c>.</param>
public sealed record FrogletExplanation(
    string Code,
    string Cause,
    string? Help,
    string? FailingExample,
    string? FixedExample,
    IReadOnlyList<SpecificationExcerpt> Specification,
    string Source);

/// <summary>Where <c>frog_explain</c> reads explanations from.</summary>
/// <remarks>
/// A seam on purpose: the built-in source is derived from the compiler; the A17 catalogue
/// (<c>FletDiagnosticCatalog</c>) or the one-CLI catalogue (<c>FrogDiagnosticCatalog</c>) can replace it
/// with an adapter once either branch is merged, without touching the tool.
/// </remarks>
public interface IFrogletExplanationSource
{
    /// <summary>Every code Froglet can report, sorted.</summary>
    IReadOnlyList<string> KnownCodes { get; }

    /// <summary>The explanation of <paramref name="code"/> (already normalised), or null when Froglet never reports it.</summary>
    FrogletExplanation? Explain(string code);
}
