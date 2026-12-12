using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Hosting;
using Xunit;

namespace Froglet.Tests;

public sealed partial class CLibraryTests
{
    private const string UnboundPageSource = """
        include std.unbound as unbound;
        include std.project as project;

        export fun avail(): Bool { return unbound.available(); }

        export fun probed(bundle: String): String { return unbound.probe(bundle); }

        export fun polled(): String { return unbound.poll(); }

        export fun stopRun(id: Int): Bool { unbound.stop(id); return true; }

        // (std.project beside it: each module its own operation.)
        export fun projectAvail(): Bool { return project.available(); }
        """;

    /// <summary>
    /// std.unbound natively: every verb is the page host's operation 192 (never std.project's 191), the verb in
    /// <c>text</c> and its input in <c>text2</c>, its answer passed through as text; <c>stop</c> sends the id as its
    /// decimal text. Without a host, and with a host that refuses, a call fails with FLET3006 and the host's reason;
    /// <c>available()</c> is then false.
    /// </summary>
    [Fact]
    public void APageRunsUnboundThroughItsHostOnly()
    {
        FletHost pageHost = new FletHostBuilder()
            .AddStandardLoweringHandlers()
            .AddModule(new Froglet.StandardLibrary.StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .AddModule(new Froglet.StandardLibrary.Dom.StandardDomModule())
            .AddModule(new Froglet.StandardLibrary.Dom.StandardJsonModule())
            .Build();
        string project = Directory.CreateTempSubdirectory("froglet-unbound-page-").FullName;
        File.WriteAllText(Path.Combine(project, "froglet.fletproj"), "include std\nplatforms desktop\ncapability process\n");
        string entry = Path.Combine(project, "page.flet");
        File.WriteAllText(entry, UnboundPageSource);
        FletCLibraryResult library = FletCLibrary.CompileSource(UnboundPageSource, entry, "page", pageHost,
            out FletCompilationResult compilation, "page.flet");
        Directory.Delete(project, recursive: true);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        Assert.True(library.IsSuccess, string.Join("\n", library.Diagnostics));
        Assert.Contains("call.op = 192u;", library.Source);
        Assert.Contains("call.op = 191u;", library.Source);
        Assert.Contains("froglet_unbound_ask", library.Source);
        if (Need(CCompiler(), "C compiler") is not { } compiler)
            return;
        string main = CPrelude("page") + """
            static int refuse = 0;
            static void host(void *context, const FrogletDomCall *call, FrogletDomResult *result) {
                (void)context;
                memset(result, 0, sizeof *result);
                if (call->op != 192) {
                    result->status = 1;
                    return;
                }
                printf("[%.*s", (int)call->text_length, call->text);
                if (call->text2_length > 0)
                    printf(" '%.*s'", (int)call->text2_length, call->text2);
                printf("]");
                const char *answer = NULL;
                if (refuse) {
                    result->status = 1;
                    answer = "std.unbound: this app is not granted `unbound`";
                } else if (call->text_length == 9 && memcmp(call->text, "available", 9) == 0) {
                    answer = "true";
                } else if (call->text_length == 5 && memcmp(call->text, "probe", 5) == 0) {
                    answer = "{\"problem\":\"no such folder\"}";
                } else if (call->text_length == 4 && memcmp(call->text, "poll", 4) == 0) {
                    answer = "[]";
                } else if (call->text_length == 4 && memcmp(call->text, "stop", 4) == 0) {
                    answer = "ok";
                } else {
                    result->status = 1;
                    answer = "std.unbound: no verb";
                }
                if (answer != NULL) {
                    result->has_text = 1;
                    result->text = answer;
                    result->text_length = strlen(answer);
                }
            }
            static void print_str(page_string *text) {
                printf("%.*s\n", (int)text->length, text->utf8);
                page_string_free(text);
            }
            static void says(page_status status) {
                if (status == 0) {
                    printf("ok\n");
                    return;
                }
                printf("status %d %s|%s\n", (int)status, page_error_code(rt), page_error_message(rt));
            }
            int main(void) {
                if (page_runtime_create(&rt) != PAGE_OK)
                    return 1;
                bool yes = true;
                page_string text = {0};
                line("no host");
                if (report(page_avail(rt, &yes), 1)) print_bool(yes);
                if (page_dom_attach(rt, host, NULL) != PAGE_OK) return 1;
                line("available");
                if (report(page_avail(rt, &yes), 1)) print_bool(yes);
                line("project is not answered here");
                if (report(page_projectAvail(rt, &yes), 1)) print_bool(yes);
                line("probed");
                if (report(page_probed(rt, "C:/x", 4, &text), 1)) print_str(&text);
                line("polled");
                if (report(page_polled(rt, &text), 1)) print_str(&text);
                line("stopped");
                if (report(page_stopRun(rt, 42, &yes), 1)) print_bool(yes);
                refuse = 1;
                line("refused");
                says(page_polled(rt, &text));
                page_runtime_destroy(rt);
                return 0;
            }
            """;
        Assert.Equal("""
            no host: ok false
            available: [available]ok true
            project is not answered here: ok false
            probed: [probe 'C:/x']ok {"problem":"no such folder"}
            polled: [poll]ok []
            stopped: [stop '42']ok true
            refused: [poll]status 2 FLET3006|std.unbound: this app is not granted `unbound`
            """.ReplaceLineEndings("\n"), BuildAndRun(compiler, library, main).ReplaceLineEndings("\n"));
    }
}
