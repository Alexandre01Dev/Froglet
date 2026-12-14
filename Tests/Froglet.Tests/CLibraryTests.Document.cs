using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Hosting;
using Froglet.StandardLibrary.Dom;
using Xunit;

namespace Froglet.Tests;

public sealed partial class CLibraryTests
{
    [Fact]
    public void DocumentReadsShareOneHandleOnlyWithinTheCurrentPageCall()
    {
        FletHost host = new FletHostBuilder()
            .AddStandardLoweringHandlers()
            .AddModule(new Froglet.StandardLibrary.StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .AddModule(new StandardDomModule())
            .Build();
        const string source = """
            include std.dom;

            export fun draw() {
                document.createElement("section");
                document.createElement("button");
                document.createElement("span");
            }
            """;
        FletCLibraryResult library = FletCLibrary.CompileSource(source, "<memory>", "page", host,
            out FletCompilationResult compilation, "page.flet");
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        Assert.True(library.IsSuccess, string.Join("\n", library.Diagnostics));
        if (Need(CCompiler(), "C compiler") is not { } compiler)
            return;
        const string main = """
            static int reads, writes, wrong;
            static int64_t document;
            static void host(void *context, const FrogletDomCall *call, FrogletDomResult *result) {
                (void)context;
                memset(result, 0, sizeof *result);
                if (call->op == 1) {
                    reads++;
                    result->value = document;
                    if (document < 0) result->status = 1;
                } else if (call->op == 13) {
                    writes++;
                    if (call->node != document) wrong++;
                    result->value = 100 + writes;
                }
            }
            int main(void) {
                if (page_runtime_create(&rt) != PAGE_OK || page_dom_attach(rt, host, NULL) != PAGE_OK)
                    return 1;
                document = 42;
                if (page_draw(rt) != PAGE_OK) return 2;
                document = -1;
                if (page_draw(rt) == PAGE_OK) return 3;
                document = 72;
                if (page_draw(rt) != PAGE_OK) return 4;
                if (page_dom_attach(rt, NULL, NULL) != PAGE_OK || page_draw(rt) == PAGE_OK) return 5;
                page_runtime_destroy(rt);
                printf("documents %d elements %d stale %d\n", reads, writes, wrong);
                return 0;
            }
            """;
        Assert.Equal("documents 3 elements 6 stale 0", BuildAndRun(compiler, library, CPrelude("page") + main));
    }
}
