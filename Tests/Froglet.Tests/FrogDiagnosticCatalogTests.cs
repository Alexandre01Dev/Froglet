using System.Text;
using System.Text.RegularExpressions;
using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Packages;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.StandardLibrary.Http;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// <c>frog explain</c> must never lie: each failing example really reports its code, each fixed example really
/// compiles and runs, and the list of codes keeps up with the compiler.
/// </summary>
public sealed partial class FrogDiagnosticCatalogTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "frog-explain-" + Guid.NewGuid().ToString("N"));

    public FrogDiagnosticCatalogTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    /// <summary>The hand-written entries that carry a failing and a fixed example (a few, such as FLET1740, cannot).</summary>
    public static TheoryData<string> DocumentedCodes =>
        new(FrogDiagnosticCatalog.Documented.Where(entry => entry.HasExamples).Select(entry => entry.Code));

    [Fact]
    public void EveryPackageRuleHasAHandWrittenExplanation()
    {
        foreach (string code in new[] { "FLET1740", "FLET1741", "FLET1742", "FLET1743", "FLET1744", "FLET1745", "FLET1746" })
        {
            FrogDiagnosticExplanation? entry = FrogDiagnosticCatalog.Documented.SingleOrDefault(candidate => candidate.Code == code);
            Assert.NotNull(entry);
            Assert.Equal("Packages and language extensions", entry.Family);
            Assert.True(entry.HasExamples || code == "FLET1740", $"{code} should come with a failing and a fixed example");
        }
    }

    [Theory]
    [MemberData(nameof(DocumentedCodes))]
    public void TheFailingExampleReportsItsCode(string code)
    {
        FrogDiagnosticExplanation entry = FrogDiagnosticCatalog.Find(code)!;

        (FletCompilationResult compilation, FletExecutionResult? run) = CompileAndRun(entry.Bad!, "bad");

        if (entry.Stage == FrogDiagnosticStage.Compile)
        {
            Assert.Contains(compilation.Diagnostics, diagnostic => diagnostic.Code == code);
        }
        else
        {
            Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
            Assert.Equal(code, run?.Error?.Code);
        }
    }

    [Theory]
    [MemberData(nameof(DocumentedCodes))]
    public void TheFixedExampleCompilesWithoutADiagnosticAndRuns(string code)
    {
        FrogDiagnosticExplanation entry = FrogDiagnosticCatalog.Find(code)!;

        (FletCompilationResult compilation, FletExecutionResult? run) = CompileAndRun(entry.Good!, "good");

        Assert.Empty(compilation.Diagnostics);
        Assert.True(run?.IsSuccess, run?.Error?.ToString());
    }

    [Fact]
    public void TheCodeListMatchesEveryCodeTheFrogletSourcesEmit()
    {
        string sources = Path.Combine(RepositoryRoot(), "Froglet");
        SortedSet<string> emitted = new(StringComparer.Ordinal);
        foreach (string file in Directory.EnumerateFiles(sources, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") ||
                file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            {
                continue;
            }
            foreach (Match match in QuotedCode().Matches(File.ReadAllText(file)))
                emitted.Add(match.Groups[1].Value);
        }
        SortedSet<string> listed = new(FrogDiagnosticCatalog.KnownCodes.Where(code => !code.StartsWith("FLETIL", StringComparison.Ordinal)),
            StringComparer.Ordinal);

        // When this fails, regenerate Froglet.Packages/FrogDiagnosticCodes.cs from the same scan: every
        // "FLET…" / "FLETC…" string literal of the Froglet/ sources.
        Assert.Empty(emitted.Except(listed));
        Assert.Empty(listed.Except(emitted));
    }

    [Fact]
    public void EveryKnownCodeHasAnExplanationFromAFamily()
    {
        Assert.Contains("FLETIL1401", FrogDiagnosticCatalog.KnownCodes);
        Assert.All(FrogDiagnosticCatalog.KnownCodes, code =>
        {
            FrogDiagnosticExplanation? explanation = FrogDiagnosticCatalog.Find(code);
            Assert.NotNull(explanation);
            Assert.NotEqual("Other", explanation.Family);
            Assert.False(string.IsNullOrWhiteSpace(explanation.Reason), code);
            Assert.False(string.IsNullOrWhiteSpace(explanation.Help), code);
        });
        Assert.All(FrogDiagnosticCatalog.Documented, entry => Assert.Contains(entry.Code, FrogDiagnosticCatalog.KnownCodes));
    }

    [Theory]
    [InlineData("FLET1202", "FLET1202")]
    [InlineData("flet1202", "FLET1202")]
    [InlineData(" 1202 ", "FLET1202")]
    [InlineData("il1401", "FLETIL1401")]
    [InlineData("C1501", "FLETC1501")]
    [InlineData("hello", null)]
    [InlineData("FLET12", null)]
    public void CodesAreNormalized(string text, string? expected) => Assert.Equal(expected, FrogDiagnosticCatalog.Normalize(text));

    [Fact]
    public void AnUnknownCodeHasNoExplanationButNearCodes()
    {
        Assert.Null(FrogDiagnosticCatalog.Find("FLET1999"));
        Assert.Contains("FLET1202", FrogDiagnosticCatalog.Near("FLET1203"));
        Assert.All(FrogDiagnosticCatalog.Near("FLET1999"), code => Assert.Equal(1, code.Zip("FLET1999").Count(pair => pair.First != pair.Second)));
    }

    private (FletCompilationResult Compilation, FletExecutionResult? Run) CompileAndRun(string example, string folder)
    {
        string directory = Path.Combine(_root, folder + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(directory);
        string entry = Path.Combine(directory, "main.flet");
        if (example.StartsWith(FrogDiagnosticCatalog.FileMarker, StringComparison.Ordinal))
        {
            foreach (string chunk in example.Split(FrogDiagnosticCatalog.FileMarker, StringSplitOptions.RemoveEmptyEntries))
            {
                int newline = chunk.IndexOf('\n');
                entry = Path.Combine(directory, chunk[..newline].Trim());
                File.WriteAllText(entry, chunk[(newline + 1)..], new UTF8Encoding(false));
            }
        }
        else
        {
            File.WriteAllText(entry, example, new UTF8Encoding(false));
        }

        using HttpFletModule http = new(new FletEventLoop());
        FletHost host = new FletHostBuilder()
            .AddStandardLoweringHandlers()
            .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .AddModule(http)
            .Build();
        FletCompilationResult compilation = FletCompilation.Create(File.ReadAllText(entry), entry).Compile(host);
        if (!compilation.IsSuccess)
            return (compilation, null);
        using FletVirtualMachine machine = new(compilation.Module!, host);
        return (compilation, machine.Execute(new FletExecutionOptions { InstructionBudget = 100_000 }));
    }

    private static string RepositoryRoot()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Froglet.sln")))
                return directory.FullName;
        }
        throw new InvalidOperationException("The repository root (Froglet.sln) was not found above the test binaries.");
    }

    [GeneratedRegex("\"(FLETC?\\d{4})\"")]
    private static partial Regex QuotedCode();
}
