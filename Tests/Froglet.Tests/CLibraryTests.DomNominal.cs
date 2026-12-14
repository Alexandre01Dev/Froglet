using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary.Dom;
using Xunit;

namespace Froglet.Tests;

public sealed partial class CLibraryTests
{
    [Fact]
    public void CallbackIdentityKeepsNominalKeysAndNullableWrappers()
    {
        const string left = "\u001Frecord:7:3\u001ENode";
        const string alias = "\u001Frecord:7:3\u001Eg.Node";
        const string unrelated = "\u001Frecord:9:4\u001ENode";
        static string Signature(string item) =>
            FletTypeFacts.CallbackIdentity($"fun({item}, List<{item}>): fun(): {item}?");
        Assert.Equal(Signature(left), Signature(alias));
        Assert.NotEqual(Signature(left), Signature(unrelated));
        Assert.NotEqual(Signature(left), Signature(alias + "?"));
        Assert.NotEqual(Signature(left), Signature("Node"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CallbackRecordIdentitySurvivesItsImportAlias(bool native)
    {
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddStandardLoweringHandlers()
            .AddModule(new Froglet.StandardLibrary.StandardFletModule(output), exposeGlobally: true)
            .Build();
        const string source = """
            include graph as g;
            export fun readWeight(): Int {
                return g.fromList(fun(n: Int): List<g.Node> { return [g.node(n)]; });
            }
            """;
        string path = Path.Combine(RepositoryRoot(), "Tests", "Froglet.Tests", "Fixtures", "DomNominal", "caller.flet");
        if (!native)
        {
            var compiled = FletCompilation.Create(source + "\nprint(readWeight());", path).Compile(host);
            Assert.True(compiled.IsSuccess, string.Join("\n", compiled.Diagnostics));
            var run = new FletVirtualMachine(compiled.Module!, host).Execute();
            Assert.True(run.IsSuccess, run.Error?.Message);
            Assert.Equal("42", output.ToString().Trim());
            return;
        }
        var library = FletCLibrary.CompileSource(source, path, "page", host, out var compilation, "caller.flet");
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        Assert.True(library.IsSuccess, string.Join("\n", library.Diagnostics));
        if (Need(CCompiler(), "C compiler") is not { } compiler)
            return;
        const string main = """
            int main(void) {
                int64_t weight = 0;
                if (page_runtime_create(&rt) != PAGE_OK)
                    return 1;
                if (page_readWeight(rt, &weight) != PAGE_OK)
                    printf("error %s", page_error_message(rt));
                else
                    printf("weight %lld", (long long)weight);
                page_runtime_destroy(rt);
                return 0;
            }
            """;
        Assert.Equal("weight 42", BuildAndRun(compiler, library, CPrelude("page") + main));
    }

    [Fact]
    public void PageNodeAndImportedGraphNodeKeepTheirOwnContracts()
    {
        FletHost host = new FletHostBuilder()
            .AddStandardLoweringHandlers()
            .AddModule(new Froglet.StandardLibrary.StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .AddModule(new StandardDomModule())
            .Build();
        const string source = """
            include std.dom;
            include graph as g;

            fun identity(node: Node): Node { return node; }
            fun maybe(node: Node?): Node? { return node; }
            fun make(): Node { return document.createElement("section"); }
            fun render(factory: fun(): Node): Node {
                const element: Node = factory();
                return element;
            }
            export fun draw(): Int {
                const child = identity(render(make));
                if (maybe(child) == null || maybe(null) != null) { return -1; }
                return g.weigh(g.node(42));
            }
            """;
        string path = Path.Combine(RepositoryRoot(), "Tests", "Froglet.Tests", "Fixtures", "DomNominal", "page.flet");
        FletCLibraryResult library = FletCLibrary.CompileSource(source, path, "page", host,
            out FletCompilationResult compilation, "page.flet");
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        Assert.True(library.IsSuccess, string.Join("\n", library.Diagnostics));
        if (Need(CCompiler(), "C compiler") is not { } compiler)
            return;
        const string main = """
            static void host(void *context, const FrogletDomCall *call, FrogletDomResult *result) {
                (void)context;
                memset(result, 0, sizeof *result);
                result->value = call->op == 1 ? 1 : 2;
            }
            int main(void) {
                int64_t weight = 0;
                if (page_runtime_create(&rt) != PAGE_OK || page_dom_attach(rt, host, NULL) != PAGE_OK)
                    return 1;
                if (page_draw(rt, &weight) != PAGE_OK)
                    printf("error %s", page_error_message(rt));
                else
                    printf("weight %lld", (long long)weight);
                page_runtime_destroy(rt);
                return 0;
            }
            """;
        Assert.Equal("weight 42", BuildAndRun(compiler, library, CPrelude("page") + main));
    }
}
