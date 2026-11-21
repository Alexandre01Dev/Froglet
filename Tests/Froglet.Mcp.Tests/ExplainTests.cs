using System.Text.Json.Nodes;
using Froglet.Diagnostics;
using Froglet.LanguageServer.Mcp;
using Froglet.LanguageServer.Mcp.Engine;
using Froglet.LanguageServer.Mcp.Explain;
using Froglet.Mcp.Tests.Harness;
using Xunit;

namespace Froglet.Mcp.Tests;

/// <summary>frog_explain: every catalogued example is proven against the compiler.</summary>
public sealed class ExplainTests
{
    public static TheoryData<string> CataloguedCodes()
    {
        TheoryData<string> codes = [];
        foreach (CompilerExplanationSource.Entry entry in CompilerExplanationSource.Entries)
            codes.Add(entry.Code);
        return codes;
    }

    [Theory]
    [MemberData(nameof(CataloguedCodes))]
    public void TheFailingExampleReportsItsCodeAndTheFixedOneRunsCleanly(string code)
    {
        CompilerExplanationSource.Entry entry = CompilerExplanationSource.Entries.Single(candidate => candidate.Code == code);

        SnippetOutcome failing = ProgramRunner.RunSnippet(entry.Failing, 1_000_000, null, 4096);
        IEnumerable<string> reported = failing.Diagnostics.Select(diagnostic => diagnostic.Code)
            .Concat(failing.Run?.Error is { } error ? [error.Code] : []);
        Assert.Contains(code, reported);

        SnippetOutcome fixedProgram = ProgramRunner.RunSnippet(entry.Fixed, 1_000_000, null, 4096);
        Assert.DoesNotContain(fixedProgram.Diagnostics, diagnostic => diagnostic.Severity == FletDiagnosticSeverity.Error);
        Assert.NotNull(fixedProgram.Run);
        Assert.True(fixedProgram.Run!.Succeeded, fixedProgram.Run.Error?.ToString());
    }

    [Fact]
    public void TheCompilerCodesAreReadFromTheCompilerItself()
    {
        IReadOnlyList<string> codes = CompilerCodeIndex.All;
        Assert.True(codes.Count > 300, $"only {codes.Count} codes found");
        Assert.Contains("FLET1202", codes);
        Assert.Contains("FLET2005", codes);   // only ever written as $"FLET2005: …"
        Assert.Contains("FLETC1501", codes);
        Assert.Contains("FROG2001", codes);   // the language server's own
        Assert.Contains(codes, code => code.StartsWith("FLETIL", StringComparison.Ordinal));
        Assert.Equal(codes.Order(StringComparer.Ordinal), codes);
        foreach (CompilerExplanationSource.Entry entry in CompilerExplanationSource.Entries)
            Assert.Contains(entry.Code, codes);
    }

    [Theory]
    [InlineData("FLET1202", "FLET1202")]
    [InlineData("flet1202", "FLET1202")]
    [InlineData(" 1202 ", "FLET1202")]
    [InlineData("c1501", "FLETC1501")]
    [InlineData("hello", null)]
    public void CodesAreNormalized(string text, string? expected) =>
        Assert.Equal(expected, CompilerCodeIndex.Normalize(text));

    [Fact]
    public void TheSpecificationIsQuotedForTheCodesItCites()
    {
        IReadOnlyList<SpecificationExcerpt> excerpts = SpecificationIndex.Excerpts("FLET1509");
        SpecificationExcerpt editions = Assert.Single(excerpts, excerpt => excerpt.Text.Contains("edition strict"));
        Assert.Contains("FLET1509", editions.Text);
        Assert.False(string.IsNullOrWhiteSpace(editions.Section));
    }

    [Fact]
    public async Task TheToolExplainsAKnownCodeWithExamples()
    {
        await using McpTestClient client = McpTestClient.InProcess(FrogletMcpServer.Create(new FrogletMcpOptions()));
        await client.InitializeAsync();

        JsonObject result = await client.CallToolStructuredAsync("frog_explain", new JsonObject { ["code"] = "1254" });
        Assert.Equal("FLET1254", result["code"]!.GetValue<string>());
        Assert.True(result["known"]!.GetValue<bool>());
        Assert.Contains("match", result["cause"]!.GetValue<string>());
        Assert.Contains("Square(side)", result["fixedExample"]!.GetValue<string>());
        Assert.Equal("catalogue", result["source"]!.GetValue<string>());
        Assert.NotEmpty(result["specification"]!.AsArray());
    }

    [Fact]
    public async Task TheToolExplainsAnUncataloguedCodeFromTheSpecification()
    {
        await using McpTestClient client = McpTestClient.InProcess(FrogletMcpServer.Create(new FrogletMcpOptions()));
        await client.InitializeAsync();

        JsonObject result = await client.CallToolStructuredAsync("frog_explain", new JsonObject { ["code"] = "FLET1509" });
        Assert.True(result["known"]!.GetValue<bool>());
        Assert.Equal("specification", result["source"]!.GetValue<string>());
        Assert.Null(result["failingExample"]);
    }

    [Fact]
    public async Task AnUnknownCodeIsNotAnErrorButSaysSoAndSuggests()
    {
        await using McpTestClient client = McpTestClient.InProcess(FrogletMcpServer.Create(new FrogletMcpOptions()));
        await client.InitializeAsync();

        // A free number among the type-checking codes: one digit away from codes that exist.
        string unused = Enumerable.Range(1201, 98).Select(number => $"FLET{number}")
            .First(code => !CompilerCodeIndex.All.Contains(code));
        JsonObject result = await client.CallToolStructuredAsync("frog_explain", new JsonObject { ["code"] = unused });
        Assert.False(result["known"]!.GetValue<bool>());
        Assert.Contains("never reports", result["cause"]!.GetValue<string>());
        Assert.NotEmpty(result["suggestions"]!.AsArray());
        Assert.All(result["suggestions"]!.AsArray(), code => Assert.Contains(code!.GetValue<string>(), CompilerCodeIndex.All));

        JsonObject garbage = await client.CallToolAsync("frog_explain", new JsonObject { ["code"] = "banana" });
        Assert.True(garbage["isError"]!.GetValue<bool>());
    }
}
