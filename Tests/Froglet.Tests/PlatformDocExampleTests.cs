using System.Text.RegularExpressions;
using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.StandardLibrary.Process;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The runnable examples of the platform docs, in frogpkg's format (a <c>froglet run</c> block, then the
/// <c>output</c> block it prints): <c>Examples/FrogletPlatforms/README.md</c>, run against its project, and
/// <c>Docs/froglet/platforms.md</c>. They call the system (its C library, its commands), so they run on Linux, the
/// machine their outputs were written for; elsewhere they are only compiled.
/// </summary>
public sealed class PlatformDocExampleTests
{
    private static readonly Regex Block = new(
        "```(?:froglet|flet) run[^\\n]*\\n(?<code>.*?)```\\s*```output\\n(?<output>.*?)```",
        RegexOptions.Singleline | RegexOptions.CultureInvariant);

    public static TheoryData<string, int> Examples()
    {
        TheoryData<string, int> data = new();
        foreach (string page in Pages())
        {
            int count = Block.Matches(ReadPage(RepositoryRoot(), page)).Count;
            for (int index = 0; index < count; index++)
                data.Add(page, index);
        }
        return data;
    }

    private static IEnumerable<string> Pages() => ["Examples/FrogletPlatforms/README.md", "Docs/froglet/platforms.md"];

    /// <summary>A page with LF line endings, whatever the checkout wrote (CRLF under core.autocrlf on Windows).</summary>
    private static string ReadPage(string root, string page) =>
        File.ReadAllText(Path.Combine(root, page)).ReplaceLineEndings("\n");

    [Theory]
    [MemberData(nameof(Examples))]
    public void Example_PrintsTheOutputItsPageShows(string page, int index)
    {
        string root = RepositoryRoot();
        Match example = Block.Matches(ReadPage(root, page))[index];
        // An example of a project's README runs against the project: in a copy of it, as frogpkg runs a package's.
        string directory = Directory.CreateTempSubdirectory("froglet-doc-example").FullName;
        try
        {
            string projectDirectory = Path.GetDirectoryName(Path.Combine(root, page))!;
            if (File.Exists(Path.Combine(projectDirectory, "froglet.fletproj")))
            {
                foreach (string file in Directory.EnumerateFiles(projectDirectory))
                    File.Copy(file, Path.Combine(directory, Path.GetFileName(file)));
            }
            string entry = Path.Combine(directory, "example.flet");
            string code = example.Groups["code"].Value;
            File.WriteAllText(entry, code);
            StringWriter output = new();
            FletHost host = new FletHostBuilder()
                .ForPlatform("linux")
                .AddModule(new StandardFletModule(output), exposeGlobally: true)
                .AddModule(new StandardProcessModule())
                .AllowNativeLibraries()
                .Build();
            FletCompilationResult result = FletCompilation.Create(code, entry).Compile(host);
            Assert.True(result.IsSuccess,
                $"{page} example {index + 1}: " + string.Join("; ", result.Diagnostics.Select(diagnostic => diagnostic.ToString())));
            Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Severity == FletDiagnosticSeverity.Error);
            if (!OperatingSystem.IsLinux())
                return;
            using (FletVirtualMachine vm = new(result.Module!, host))
            {
                FletExecutionResult run = vm.Execute();
                Assert.True(run.IsSuccess, $"{page} example {index + 1}: {run.Error}");
            }
            Assert.Equal(Normalize(example.Groups["output"].Value), Normalize(output.ToString()));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData("windows")]
    [InlineData("macos")]
    [InlineData("linux")]
    [InlineData("android")]
    [InlineData("ios")]
    public void TheExampleProject_ChecksCleanFromEveryPlatform(string platform)
    {
        string root = RepositoryRoot();
        string entry = Path.Combine(root, "Examples", "FrogletPlatforms", "system.flet");
        FletHost host = new FletHostBuilder()
            .ForPlatform(platform)
            .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .AddModule(new StandardProcessModule())
            .AllowNativeLibraries()
            .Build();
        FletCompilationResult result = FletCompilation.Create(File.ReadAllText(entry), entry).Compile(host);
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics.Select(diagnostic => diagnostic.ToString())));
        Assert.Empty(result.Diagnostics);
    }

    private static string Normalize(string text) =>
        string.Join('\n', text.ReplaceLineEndings("\n").Split('\n').Select(line => line.TrimEnd())).TrimEnd('\n');

    private static string RepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Froglet.sln")))
                return directory.FullName;
            directory = directory.Parent;
        }
        throw new DirectoryNotFoundException("Froglet.sln was not found above the test output.");
    }
}
