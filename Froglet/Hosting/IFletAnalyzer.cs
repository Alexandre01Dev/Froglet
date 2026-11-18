using Froglet.Diagnostics;
using Froglet.Syntax;
using Froglet.Text;

namespace Froglet.Hosting;

/// <summary>One immutable syntactic fact that is safe to consume without compiler internals.</summary>
public sealed record FletAnalyzerTypeFact(string Name, string TypeName, string Kind, TextSpan Span);

/// <summary>Read-only facts available to an analyzer for one source module.</summary>
public sealed class FletAnalyzerTypeFacts(IReadOnlyList<FletAnalyzerTypeFact> declarations)
{
    /// <summary>Explicitly declared types and straightforward literal-inferred global types.</summary>
    public IReadOnlyList<FletAnalyzerTypeFact> Declarations { get; } = declarations;
}

/// <summary>Detached syntax and public type facts presented to a host-registered analyzer.</summary>
public sealed class FletAnalyzerContext(
    SyntaxTree syntaxTree,
    FletAnalyzerTypeFacts typeFacts,
    bool isLinkedSyntax)
{
    /// <summary>
    /// A per-analyzer syntax snapshot. It is not the tree consumed by the backend, so even a
    /// hostile analyzer that downcasts a collection and changes it cannot alter compilation.
    /// </summary>
    public SyntaxTree SyntaxTree { get; } = syntaxTree;

    /// <summary>Conservative declaration type facts; unknown semantic details are omitted.</summary>
    public FletAnalyzerTypeFacts TypeFacts { get; } = typeFacts;

    /// <summary>True when the snapshot was produced from the linked compilation module graph.</summary>
    public bool IsLinkedSyntax { get; } = isLinkedSyntax;
}

/// <summary>
/// A host-registered, deterministic diagnostic pass. Implementations should be pure: the syntax
/// is detached from compilation and diagnostics/fixes are descriptions, never AST or backend edits.
/// </summary>
public interface IFletAnalyzer
{
    /// <summary>Runs this analyzer against one source-module snapshot.</summary>
    IReadOnlyList<FletAnalyzerDiagnostic> Analyze(FletAnalyzerContext context);
}
