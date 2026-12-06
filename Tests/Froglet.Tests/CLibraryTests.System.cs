using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Hosting;
using Xunit;

namespace Froglet.Tests;

public sealed partial class CLibraryTests
{
    private const string SystemPageSource = """
        include std.system as system;

        export fun avail(): Bool { return system.available(); }

        export fun count(): Int { return system.processes().length; }

        export fun rssOf(pid: Int): Int {
            for (p in system.processes()) {
                if (p.pid == pid) { return p.rss ?? -1; }
            }
            return -2;
        }

        export fun memorySum(): Int {
            var total = 0;
            for (m in system.memory([7, 9], [9])) { total = total + m.footprint + (m.gpu ?? 0) + (m.resident ?? 0); }
            return total;
        }

        export fun keepTheme(): Bool {
            system.keep("theme", "dark");
            return system.setting("theme") == "dark";
        }

        export fun runningOf(pid: Int): Bool { return system.running(pid); }

        // (A refusal caught, then thrown again after another refusal: it still says its own reason.)
        export fun rethrowsTheFirst(): Bool {
            try { system.processes(); } catch (error) {
                try { system.processes(); } catch (other) { }
                throw error;
            }
            return false;
        }
        """;

    /// <summary>
    /// std.system natively: every verb is the page host's operation 190, the verb in <c>text</c> and its argument in
    /// <c>text2</c>, its answer the result's text, decoded by the module's records. Pid lists reach the host as it
    /// reads them. Without a host, and with a host that refuses (a page not granted <c>system</c>, a host older than
    /// std.system), a call fails with FLET3006 and the host's reason — cut to 480 bytes at a character's start, never
    /// past it — and <c>available()</c> is false. An answer that is not UTF-8 fails as a page's text does (FLET3305).
    /// Compiled under ASan and UBSan, as the other libraries are.
    /// </summary>
    [Fact]
    public void APageReadsTheSystemThroughItsHostOnly()
    {
        FletHost pageHost = new FletHostBuilder()
            .AddStandardLoweringHandlers()
            .AddModule(new Froglet.StandardLibrary.StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .AddModule(new Froglet.StandardLibrary.Dom.StandardDomModule())
            .AddModule(new Froglet.StandardLibrary.Dom.StandardJsonModule())
            .Build();
        // (An application requests the capability: a project of its own, as std.system's users have.)
        string project = Directory.CreateTempSubdirectory("froglet-system-page-").FullName;
        File.WriteAllText(Path.Combine(project, "froglet.fletproj"), "include std\nplatforms windows macos linux\ncapability system\n");
        string entry = Path.Combine(project, "page.flet");
        File.WriteAllText(entry, SystemPageSource);
        FletCLibraryResult library = FletCLibrary.CompileSource(SystemPageSource, entry, "page", pageHost,
            out FletCompilationResult compilation, "page.flet");
        Directory.Delete(project, recursive: true);
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        Assert.True(library.IsSuccess, string.Join("\n", library.Diagnostics));
        Assert.Contains("call.op = 190u;", library.Source);
        if (Need(CCompiler(), "C compiler") is not { } compiler)
            return;
        string main = CPrelude("page") + """
            static int mode = 0; /* 0 answers, 1 refuses with a reason, 2 refuses silently, 3 a long reason, 4 not UTF-8,
                                    5 refuses with a reason of its own each time */
            static int refusals = 0;
            static char long_reason[700];
            static char kept[64] = "";
            static void host(void *context, const FrogletDomCall *call, FrogletDomResult *result) {
                (void)context;
                memset(result, 0, sizeof *result);
                if (call->op != 190) {
                    result->status = 1;
                    return;
                }
                printf("[%.*s", (int)call->text_length, call->text);
                if (call->text2_length > 0)
                    printf(" '%.*s'", (int)call->text2_length, call->text2);
                printf("]");
                const char *answer = NULL;
                if (mode == 1) {
                    result->status = 1;
                    answer = "std.system: this page is not granted `system`";
                } else if (mode == 2) {
                    result->status = 1;
                } else if (mode == 3) {
                    result->status = 1;
                    answer = long_reason;
                } else if (mode == 4) {
                    answer = "\xff\xfe";
                } else if (mode == 5) {
                    result->status = 1;
                    answer = refusals++ == 0 ? "std.system: the first reason" : "std.system: the second reason";
                } else if (call->text_length == 9 && memcmp(call->text, "available", 9) == 0) {
                    answer = "true";
                } else if (call->text_length == 9 && memcmp(call->text, "processes", 9) == 0) {
                    answer = "[{\"pid\":1,\"ppid\":0,\"started\":null,\"cpuNs\":null,\"rss\":4096,\"privateBytes\":null,"
                             "\"threads\":1,\"name\":\"init\",\"executable\":\"\",\"command\":\"[init]\"},"
                             "{\"pid\":7,\"ppid\":1,\"started\":5,\"cpuNs\":6,\"rss\":null,\"privateBytes\":8,"
                             "\"threads\":2,\"name\":\"\\u00e9t\\u00e9\",\"executable\":\"/x\",\"command\":\"x\",\"privateWorkingSet\":3}]";
                } else if (call->text_length == 6 && memcmp(call->text, "memory", 6) == 0) {
                    answer = "[{\"pid\":7,\"footprint\":100,\"gpu\":null},{\"pid\":9,\"footprint\":200,\"gpu\":30,\"resident\":40}]";
                } else if (call->text_length == 12 && memcmp(call->text, "settings.put", 12) == 0) {
                    size_t name = 6; /* "theme\n" */
                    size_t length = call->text2_length - name < sizeof kept - 1 ? call->text2_length - name : sizeof kept - 1;
                    memcpy(kept, call->text2 + name, length);
                    kept[length] = '\0';
                    answer = "true";
                } else if (call->text_length == 12 && memcmp(call->text, "settings.get", 12) == 0) {
                    answer = kept;
                } else if (call->text_length == 7 && memcmp(call->text, "running", 7) == 0) {
                    answer = call->text2_length == 2 ? "true" : "false";
                } else {
                    result->status = 1;
                    answer = "std.system: no verb";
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
                const char *message = page_error_message(rt);
                printf("status %d %s|%s\n", (int)status, page_error_code(rt), message);
            }
            int main(void) {
                if (page_runtime_create(&rt) != PAGE_OK)
                    return 1;
                bool yes = true;
                int64_t number = 0;
                line("no host");
                if (report(page_avail(rt, &yes), 1)) print_bool(yes);
                line("no host count");
                says(page_count(rt, &number));
                if (page_dom_attach(rt, host, NULL) != PAGE_OK) return 1;
                line("available");
                if (report(page_avail(rt, &yes), 1)) print_bool(yes);
                line("count");
                if (report(page_count(rt, &number), 1)) print_i64(number);
                line("rss of 1");
                if (report(page_rssOf(rt, 1, &number), 1)) print_i64(number);
                line("rss of 7");
                if (report(page_rssOf(rt, 7, &number), 1)) print_i64(number);
                line("memory");
                if (report(page_memorySum(rt, &number), 1)) print_i64(number);
                line("setting");
                if (report(page_keepTheme(rt, &yes), 1)) print_bool(yes);
                line("running");
                if (report(page_runningOf(rt, 42, &yes), 1)) print_bool(yes);
                mode = 1;
                line("refused");
                says(page_count(rt, &number));
                line("refused available");
                if (report(page_avail(rt, &yes), 1)) print_bool(yes);
                mode = 2;
                line("refused silently");
                says(page_count(rt, &number));
                mode = 3;
                memset(long_reason, 'a', 479);
                memcpy(long_reason + 479, "\xc3\xa9", 2); /* an é across the 480th byte */
                memset(long_reason + 481, 'b', 200);
                long_reason[681] = '\0';
                line("long reason");
                page_status status = page_count(rt, &number);
                const char *message = page_error_message(rt);
                printf("status %d %s length %zu ends %02x\n", (int)status, page_error_code(rt), strlen(message),
                    (unsigned char)message[strlen(message) - 1]);
                mode = 4;
                line("not UTF-8");
                says(page_count(rt, &number));
                mode = 5;
                line("first reason kept");
                says(page_rethrowsTheFirst(rt, &yes));
                page_runtime_destroy(rt);
                return 0;
            }
            """;
        Assert.Equal("""
            no host: ok false
            no host count: status 2 FLET3006|std.system: this library is attached to no page host.
            available: [available]ok true
            count: [processes]ok 2
            rss of 1: [processes]ok 4096
            rss of 7: [processes]ok -1
            memory: [memory '7,9;9']ok 370
            setting: [settings.put 'theme
            dark'][settings.get 'theme']ok true
            running: [running '42']ok true
            refused: [processes]status 2 FLET3006|std.system: this page is not granted `system`
            refused available: [available]ok false
            refused silently: [processes]status 2 FLET3006|std.system: the page host refused (it is not granted `system`, or older than std.system).
            long reason: [processes]status 2 FLET3006 length 479 ends 61
            not UTF-8: [processes]status 2 FLET3305|The page answered text that is not UTF-8.
            first reason kept: [processes][processes]status 2 FLET3006|std.system: the first reason
            """.ReplaceLineEndings("\n"), BuildAndRun(compiler, library, main).ReplaceLineEndings("\n"));
    }
}
