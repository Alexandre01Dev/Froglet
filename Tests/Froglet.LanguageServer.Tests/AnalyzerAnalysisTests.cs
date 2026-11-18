using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.LanguageServer.Analysis;
using Froglet.LanguageServer.Documents;
using Xunit;

namespace Froglet.LanguageServer.Tests;

public sealed class AnalyzerAnalysisTests
{
    [Fact]
    public void Document_analysis_uses_host_registered_analyzers_and_preserves_severity_and_fixes()
    {
        const string path = "/tmp/froglet-analyzer-analysis.flet";
        const string source = "Int number = 1;";
        FrogletAnalyzer analyzer = new(builder => builder.AddAnalyzer(new TestAnalyzer()));
        TextDocumentState document = new(
            new Uri(path).AbsoluteUri, path, "froglet", 1, source, PositionEncoding.Utf16);

        IReadOnlyList<Diagnostic> diagnostics = analyzer.Analyze(document, CancellationToken.None)
            .DiagnosticsByFile[path];

        Diagnostic diagnostic = Assert.Single(diagnostics);
        Assert.Equal("FLET2801", diagnostic.Code);
        Assert.Equal(FletDiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.Single(diagnostic.Fixes);
    }

    [Fact]
    public void Document_analysis_exposes_applied_allow_suppressions()
    {
        const string path = "/tmp/froglet-analyzer-allow.flet";
        const string source = "@allow(FLET2801, reason: \"documented exception\")\nInt number = 1;";
        FrogletAnalyzer analyzer = new(builder => builder.AddAnalyzer(new TestAnalyzer()));
        TextDocumentState document = new(
            new Uri(path).AbsoluteUri, path, "froglet", 1, source, PositionEncoding.Utf16);

        AnalysisResult result = analyzer.Analyze(document, CancellationToken.None);

        Assert.Equal("FLET2801", Assert.Single(result.AppliedSuppressions).Code);
        Assert.DoesNotContain(result.DiagnosticsByFile[path], diagnostic => diagnostic.Code == "FLET2801");
    }

    private sealed class TestAnalyzer : IFletAnalyzer
    {
        public IReadOnlyList<FletAnalyzerDiagnostic> Analyze(FletAnalyzerContext context)
        {
            Froglet.Syntax.VariableDeclarationSyntax variable = context.SyntaxTree.Root.DescendantsAndSelf()
                .OfType<Froglet.Syntax.VariableDeclarationSyntax>().First();
            return [new FletAnalyzerDiagnostic(
                "FLET2801",
                "Test analyzer finding.",
                variable.Span,
                FletDiagnosticSeverity.Warning,
                Fixes: [new FletDiagnosticFix("No-op", [])])];
        }
    }
}
