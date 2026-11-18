using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Syntax;
using Froglet.Text;
using Xunit;

namespace Froglet.Tests;

public sealed class FletAnalyzerTests
{
    private const string Source = "Int number = 1;";

    [Fact]
    public void Host_runs_registered_analyzers_in_registration_order_with_fixes_and_type_facts()
    {
        List<string> order = [];
        FletHost host = new FletHostBuilder()
            .AddAnalyzer(new RecordingAnalyzer("first", order))
            .AddAnalyzer(new RecordingAnalyzer("second", order))
            .Build();

        FletCompilationResult result = FletCompilation.Create(Source).Compile(host);

        Assert.Equal(["first", "second"], order);
        Diagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal("FLET2801", diagnostic.Code);
        Assert.Equal(FletDiagnosticOrigin.Analyzer, diagnostic.Origin);
        Assert.Equal(FletDiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.Equal("Review this declaration.", diagnostic.Help);
        Assert.Single(diagnostic.Fixes);
        Assert.True(result.IsSuccess, "A warning from an analyzer must not block compilation.");
    }

    [Fact]
    public void Analyzer_diagnostics_are_available_from_compilation_and_syntax_analysis()
    {
        FletHost host = new FletHostBuilder().AddAnalyzer(new ReportingAnalyzer()).Build();

        FletCompilationResult compilation = FletCompilation.Create(Source).Compile(host);
        FletParseResult syntax = FletSyntaxAnalysis.Parse(Source, "<analysis>", host);

        Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET2801");
        Assert.Contains(syntax.Diagnostics, diagnostic => diagnostic.Code == "FLET2801");
    }

    [Fact]
    public void Valid_allow_suppresses_analyzer_finding_and_is_exposed_as_applied()
    {
        const string source = "@allow(FLET2801, reason: \"documented exception\")\nInt number = 1;";
        FletHost host = new FletHostBuilder().AddAnalyzer(new ReportingAnalyzer()).Build();

        FletCompilationResult result = FletCompilation.Create(source).Compile(host);
        FletParseResult syntax = FletSyntaxAnalysis.Parse(source, "<allow>", host);

        Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Code == "FLET2801");
        Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Code == "FLET2720");
        Assert.Equal("FLET2801", Assert.Single(result.AppliedSuppressions).Code);
        Assert.Equal("FLET2801", Assert.Single(syntax.AppliedSuppressions).Code);
    }

    [Fact]
    public void Missing_allow_reason_is_reported_and_does_not_suppress()
    {
        const string source = "@allow(FLET2801)\nInt number = 1;";
        FletHost host = new FletHostBuilder().AddAnalyzer(new ReportingAnalyzer()).Build();

        FletCompilationResult result = FletCompilation.Create(source).Compile(host);

        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "FLET2721");
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "FLET2801");
        Assert.Empty(result.AppliedSuppressions);
    }

    [Fact]
    public void Allow_never_suppresses_core_compiler_errors_even_when_codes_match()
    {
        const string source = "@allow(FLET1215, reason: \"not applicable to core errors\")\nString number = 1;";
        FletHost host = new FletHostBuilder().AddAnalyzer(new ReportingAnalyzer("FLET1215")).Build();

        FletCompilationResult result = FletCompilation.Create(source).Compile(host);

        Assert.Contains(result.Diagnostics, diagnostic =>
            diagnostic.Code == "FLET1215" && diagnostic.Origin == FletDiagnosticOrigin.Compiler);
        Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Code == "FLET2720");
        Assert.Equal("FLET1215", Assert.Single(result.AppliedSuppressions).Code);
    }

    [Fact]
    public void Unused_allow_is_reported()
    {
        const string source = "@allow(FLET2801, reason: \"not needed\")\nInt number = 1;";
        FletHost host = new FletHostBuilder().AddAnalyzer(new ReportingAnalyzer("FLET2802")).Build();

        FletCompilationResult result = FletCompilation.Create(source).Compile(host);

        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "FLET2720");
        Assert.Empty(result.AppliedSuppressions);
    }

    [Fact]
    public void Analyzer_can_only_mutate_a_detached_syntax_snapshot()
    {
        FletHost host = new FletHostBuilder().AddAnalyzer(new MutatingAnalyzer()).Build();

        FletCompilationResult result = FletCompilation.Create(Source).Compile(host);

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public void Analyzer_registration_rejects_null_and_duplicate_instances()
    {
        FletHostBuilder builder = new();
        RecordingAnalyzer analyzer = new("one", []);
        builder.AddAnalyzer(analyzer);

        Assert.Throws<ArgumentNullException>(() => builder.AddAnalyzer(null!));
        Assert.Throws<InvalidOperationException>(() => builder.AddAnalyzer(analyzer));
    }

    private sealed class ReportingAnalyzer(string code = "FLET2801") : IFletAnalyzer
    {
        public IReadOnlyList<FletAnalyzerDiagnostic> Analyze(FletAnalyzerContext context)
        {
            VariableDeclarationSyntax variable = context.SyntaxTree.Root.DescendantsAndSelf()
                .OfType<VariableDeclarationSyntax>().First();
            return [new FletAnalyzerDiagnostic(
                code,
                "Review this declaration.",
                variable.Span,
                FletDiagnosticSeverity.Warning,
                "Review this declaration.",
                ["Analyzer advice."],
                [new FletDiagnosticFix("Remove declaration", [
                    new FletDiagnosticEdit(context.SyntaxTree.Text.FilePath, variable.Span, string.Empty)])])];
        }
    }

    private sealed class RecordingAnalyzer(string name, List<string> order) : IFletAnalyzer
    {
        public IReadOnlyList<FletAnalyzerDiagnostic> Analyze(FletAnalyzerContext context)
        {
            order.Add(name);
            Assert.Contains(context.TypeFacts.Declarations, fact => fact.Name == "number" && fact.TypeName == "Int");
            return name == "first" ? new ReportingAnalyzer().Analyze(context) : [];
        }
    }

    private sealed class MutatingAnalyzer : IFletAnalyzer
    {
        public IReadOnlyList<FletAnalyzerDiagnostic> Analyze(FletAnalyzerContext context)
        {
            List<StatementSyntax> statements = Assert.IsType<List<StatementSyntax>>(context.SyntaxTree.Root.Statements);
            statements.Clear();
            return [];
        }
    }
}
