using Froglet.Compilation;
using Froglet.Js.Web;
using Xunit;

namespace Froglet.Js.Tests;

/// <summary>
/// The <c>.fletx</c> examples (<c>Examples/Froglet/fletx/</c>) built and run as their README says: each folder's
/// <c>app.fletx</c> built for the web, its page generated, the steps of its <c>steps.json</c> played on the test DOM, and
/// what the page shows compared with its <c>expected.txt</c> (<c>expected-&lt;form&gt;.txt</c> for a device's form).
/// With FROGLET_UPDATE_EXAMPLES=1 the expected files are written instead, to be read before they are committed.
/// </summary>
public sealed class FletxExampleTests
{
    [Fact]
    public void ProjectSyntaxWorksInMarkupFiles()
    {
        string file = Path.Combine(ExamplesRoot(), "..", "..", "modular", "ribbit-module", "web", "app.fletx");
        var result = FletWebCompiler.CompileFile(Path.GetFullPath(file), FletWebCompiler.CreateHost());
        Assert.True(result.IsSuccess, string.Join("\n", result.Diagnostics));
        Assert.True(result.IsApplication);
        Assert.Contains("Checkout", result.JavaScript);
    }

    [Theory]
    [InlineData("counter", "")]
    [InlineData("shared-store", "")]
    [InlineData("form-variants", "")]
    [InlineData("form-variants", "mobile")]
    public Task AnExample_ShowsWhatItsExpectedFileSays(string name, string form) => Check(name, form, FletWebCompiler.CreateHost());

#if FROGLET_MOSS
    [Fact]
    public Task TheStylesExample_ShowsWhatItsExpectedFileSays() =>
        Check("styles", "", FletWebCompiler.CreateHost([new Froglet.Moss.MossSourceModuleProvider()]));
#endif

    private static async Task Check(string name, string form, Froglet.Hosting.FletHost host)
    {
        string folder = Path.Combine(ExamplesRoot(), name);
        FletWebCompilationResult result = FletWebCompiler.CompileFile(Path.Combine(folder, "app.fletx"), host);
        Assert.True(result.IsSuccess, string.Join("\n", result.Diagnostics));
        Assert.True(result.IsApplication);
        string page = FletPage.Generate("app", "app.fletx", result.StyleSheets.Keys, result.Templates);
        if (form.Length > 0)
            page = page.Replace("<html>", "<html data-form-factor=\"" + form + "\">", StringComparison.Ordinal);
        string run = Directory.CreateTempSubdirectory("froglet-fletx-example-").FullName;
        string shown;
        try
        {
            shown = Shown(await FletxTests.RunPage(run, page, result.JavaScript!, File.ReadAllText(Path.Combine(folder, "steps.json"))));
        }
        finally
        {
            Directory.Delete(run, recursive: true);
        }
        string expected = Path.Combine(folder, form.Length == 0 ? "expected.txt" : "expected-" + form + ".txt");
        if (Environment.GetEnvironmentVariable("FROGLET_UPDATE_EXAMPLES") == "1")
        {
            File.WriteAllText(expected, shown);
            return;
        }
        Assert.Equal(File.ReadAllText(expected).ReplaceLineEndings("\n"), shown);
    }

    /// <summary>
    /// What a run shows: the logs and each dump's body, without the page's head, its templates and its script and
    /// link tags (which say how the page is served, not what it shows).
    /// </summary>
    internal static string Shown(string output)
    {
        List<string> kept = [];
        int skipping = -1;
        foreach (string line in output.ReplaceLineEndings("\n").Split('\n'))
        {
            string trimmed = line.TrimStart();
            int indent = line.Length - trimmed.Length;
            if (skipping >= 0)
            {
                if (indent > skipping)
                    continue;
                skipping = -1;
            }
            if (trimmed.StartsWith("<template id=\"fx-", StringComparison.Ordinal) || trimmed == "<head>")
            {
                skipping = indent;
                continue;
            }
            if (trimmed.StartsWith("<link ", StringComparison.Ordinal) || trimmed.StartsWith("<script ", StringComparison.Ordinal))
                continue;
            kept.Add(line);
        }
        return string.Join('\n', kept);
    }

    private static string ExamplesRoot()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, "Examples", "Froglet", "fletx");
            if (Directory.Exists(candidate))
                return candidate;
        }
        throw new DirectoryNotFoundException("Examples/Froglet/fletx was not found above the test's folder.");
    }
}
