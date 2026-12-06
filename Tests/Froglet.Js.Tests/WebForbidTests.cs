using Froglet.Hosting;
using Froglet.Js.Web;
using Froglet.StandardLibrary;
using Froglet.StandardLibrary.Http;
using Froglet.Runtime;
using Xunit;

namespace Froglet.Js.Tests;

/// <summary>A project's <c>forbid</c> lines hold on the web backend too: it compiles through the same module graph.</summary>
public sealed class WebForbidTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "frog-web-forbid-" + Guid.NewGuid().ToString("N"));

    public WebForbidTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    [Theory]
    [InlineData("forbid net\n")]
    [InlineData("forbid module http\n")]
    public void TheWebBackendRefusesForbiddenCode(string forbid)
    {
        File.WriteAllText(Path.Combine(_root, "froglet.fletproj"), "include std\n" + forbid);
        string entry = Path.Combine(_root, "main.flet");
        File.WriteAllText(entry, "include http;\nprint(escapeHtml(\"<a>\"));\n");
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(new StringWriter()), exposeGlobally: true)
            .AddModule(new HttpFletModule(new FletEventLoop()))
            .Build();

        FletWebCompilationResult result = FletWebCompiler.CompileFile(entry, host);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "FLET1739");
    }
}
