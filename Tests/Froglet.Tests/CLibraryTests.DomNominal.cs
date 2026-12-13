using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Hosting;
using Froglet.StandardLibrary.Dom;
using Xunit;

namespace Froglet.Tests;

public sealed partial class CLibraryTests
{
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
