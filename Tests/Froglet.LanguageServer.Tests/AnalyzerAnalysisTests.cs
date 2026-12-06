using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.LanguageServer.Analysis;
using Froglet.LanguageServer.Documents;
using Froglet.LanguageServer.Tests.Harness;
using Xunit;

namespace Froglet.LanguageServer.Tests;

public sealed class AnalyzerAnalysisTests
{
    [Fact]
    public void Document_analysis_uses_host_registered_analyzers_and_preserves_severity_and_fixes()
    {
        string path = Path.Combine(Path.GetTempPath(), "froglet-analyzer-analysis.flet");
        const string source = "Int number = 1;";
        FrogletAnalyzer analyzer = new(builder => builder.AddAnalyzer(new TestAnalyzer()));
        TextDocumentState document = new(
            DocumentUri.FromPath(path), path, "froglet", 1, source, PositionEncoding.Utf16);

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
        string path = Path.Combine(Path.GetTempPath(), "froglet-analyzer-allow.flet");
        const string source = "@allow(FLET2801, reason: \"documented exception\")\nInt number = 1;";
        FrogletAnalyzer analyzer = new(builder => builder.AddAnalyzer(new TestAnalyzer()));
        TextDocumentState document = new(
            DocumentUri.FromPath(path), path, "froglet", 1, source, PositionEncoding.Utf16);

        AnalysisResult result = analyzer.Analyze(document, CancellationToken.None);

        Assert.Equal("FLET2801", Assert.Single(result.AppliedSuppressions).Code);
        Assert.DoesNotContain(result.DiagnosticsByFile[path], diagnostic => diagnostic.Code == "FLET2801");
    }

    [Fact]
    public void Document_analysis_reports_errors_after_indexed_coalescing_assignment()
    {
        string path = Path.Combine(Path.GetTempPath(), "froglet-analyzer-coalescing.flet");
        const string source = """
            Map<String, String>? greetings = null;
            greetings["world"] ??= "hello";
            List<Int> items = [1];
            items[0] ??= 2;
            fun test(value: Int) {}
            test(greetings["world"]);
            missing();
            """;
        TextDocumentState document = new(
            DocumentUri.FromPath(path), path, "froglet", 1, source, PositionEncoding.Utf16);

        IReadOnlyList<Diagnostic> diagnostics = new FrogletAnalyzer()
            .Analyze(document, CancellationToken.None).DiagnosticsByFile[path];

        Assert.Contains(diagnostics, diagnostic => diagnostic.Code == "FLET1236");
        Assert.Contains(diagnostics, diagnostic => diagnostic.Code == "FLET1245");
        Assert.Contains(diagnostics, diagnostic => diagnostic.Code == "FLET1216");
        Assert.Contains(diagnostics, diagnostic => diagnostic.Code == "FLET1204");
        Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.Code == "FROG2103");
    }

    [Fact]
    public void Document_analysis_surfaces_internal_failures_instead_of_reporting_a_clean_file()
    {
        string path = Path.Combine(Path.GetTempPath(), "froglet-analyzer-internal-failure.flet");
        TextDocumentState document = new(
            DocumentUri.FromPath(path), path, "froglet", 1, "Int number = 1;", PositionEncoding.Utf16);
        FrogletAnalyzer analyzer = new()
        {
            OptionsFor = _ => new FrogletAnalysisOptions(FletBuildTarget.Web),
            TargetSupport = new FailingTargetSupport(),
        };

        IReadOnlyList<Diagnostic> diagnostics = analyzer.Analyze(document, CancellationToken.None)
            .DiagnosticsByFile[path];

        Assert.Contains(diagnostics, diagnostic => diagnostic.Code == "FROG2103" &&
                                                  diagnostic.Severity == FletDiagnosticSeverity.Error);
    }

    private sealed class FailingTargetSupport : IFrogletTargetSupport
    {
        public void Configure(FletHostBuilder builder, FletBuildTarget target) {}

        public IReadOnlyList<Diagnostic> CheckBackend(string source, string filePath, FletHost host, FletBuildTarget target)
            => throw new InvalidOperationException("Test backend failure.");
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
