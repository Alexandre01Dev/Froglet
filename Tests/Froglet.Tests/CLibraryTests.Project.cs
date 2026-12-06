using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Hosting;
using Xunit;

namespace Froglet.Tests;

public sealed partial class CLibraryTests
{
    private const string ProjectPageSource = """
        include std.project as project;
        include std.system as system;

        export fun avail(): Bool { return project.available(); }

        export fun mode(): String { return project.context().mode; }

        export fun created(spec: String): Int { return project.create(spec).exit; }

        export fun saidOf(spec: String): String { return project.create(spec).error; }

        // (std.system beside it: each module its own operation.)
        export fun machineAvail(): Bool { return system.available(); }
        """;

    /// <summary>
    /// std.project natively: every verb is the page host's operation 191 (never std.system's 190), the verb in
    /// <c>text</c> and its input in <c>text2</c>, its answer decoded by the module's records. Without a host, and with a
    /// host that refuses, a call fails with FLET3006 and the host's reason; <c>available()</c> is then false.
    /// </summary>
    [Fact]
    public void APageRunsFrogThroughItsHostOnly()
    {
        FletHost pageHost = new FletHostBuilder()
            .AddStandardLoweringHandlers()
            .AddModule(new Froglet.StandardLibrary.StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .AddModule(new Froglet.StandardLibrary.Dom.StandardDomModule())
            .AddModule(new Froglet.StandardLibrary.Dom.StandardJsonModule())
            .Build();
        string project = Directory.CreateTempSubdirectory("froglet-project-page-").FullName;
        File.WriteAllText(Path.Combine(project, "froglet.fletproj"), "include std\nplatforms desktop\ncapability process\ncapability system\n");
        string entry = Path.Combine(project, "page.flet");
        File.WriteAllText(entry, ProjectPageSource);
        FletCLibraryResult library = FletCLibrary.CompileSource(ProjectPageSource, entry, "page", pageHost,
            out FletCompilationResult compilation, "page.flet");
        Directory.Delete(project, recursive: true);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        Assert.True(library.IsSuccess, string.Join("\n", library.Diagnostics));
        Assert.Contains("call.op = 191u;", library.Source);
        Assert.Contains("call.op = 190u;", library.Source);
        if (Need(CCompiler(), "C compiler") is not { } compiler)
            return;
        string main = CPrelude("page") + """
            static int refuse = 0;
            static void host(void *context, const FrogletDomCall *call, FrogletDomResult *result) {
                (void)context;
                memset(result, 0, sizeof *result);
                if (call->op != 191) {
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
                    answer = "std.project: this page is not granted `project`";
                } else if (call->text_length == 9 && memcmp(call->text, "available", 9) == 0) {
                    answer = "true";
                } else if (call->text_length == 7 && memcmp(call->text, "context", 7) == 0) {
                    answer = "{\"mode\":\"new\",\"directory\":\"/w\",\"folder\":\"\",\"name\":\"\"}";
                } else if (call->text_length == 6 && memcmp(call->text, "create", 6) == 0) {
                    answer = "{\"exit\":1,\"output\":\"\",\"error\":\"The folder exists.\"}";
                } else {
                    result->status = 1;
                    answer = "std.project: no verb";
                }
                if (answer != NULL) {
                    result->has_text = 1;
                    result->text = answer;
                    result->text_length = strlen(answer);
                }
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
                int64_t number = 0;
                line("no host");
                if (report(page_avail(rt, &yes), 1)) print_bool(yes);
                if (page_dom_attach(rt, host, NULL) != PAGE_OK) return 1;
                line("available");
                if (report(page_avail(rt, &yes), 1)) print_bool(yes);
                line("system is not answered here");
                if (report(page_machineAvail(rt, &yes), 1)) print_bool(yes);
                line("created");
                if (report(page_created(rt, "{}", 2, &number), 1)) print_i64(number);
                refuse = 1;
                line("refused");
                says(page_created(rt, "{}", 2, &number));
                page_runtime_destroy(rt);
                return 0;
            }
            """;
        Assert.Equal("""
            no host: ok false
            available: [available]ok true
            system is not answered here: ok false
            created: [create '{}']ok 1
            refused: [create '{}']status 2 FLET3006|std.project: this page is not granted `project`
            """.ReplaceLineEndings("\n"), BuildAndRun(compiler, library, main).ReplaceLineEndings("\n"));
    }
}
