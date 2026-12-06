using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Hosting;
using Xunit;

namespace Froglet.Tests;

public sealed partial class CLibraryTests
{
    /// <summary>
    /// json.encode&lt;T&gt; natively: <see cref="JsonEncodeTests.Program"/> through the C library answers what the virtual
    /// machine answers, byte for byte (the runtime's Float text is .NET's "G", the shortest that reads back), and
    /// fails past 256 levels with the same FLET2010.
    /// </summary>
    [Fact]
    public void JsonEncodeWritesAsTheVirtualMachine()
    {
        FletHost jsonHost = new FletHostBuilder()
            .AddStandardLoweringHandlers()
            .AddModule(new Froglet.StandardLibrary.StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .AddModule(new Froglet.StandardLibrary.Dom.StandardJsonModule())
            .Build();
        FletCLibraryResult library = FletCLibrary.CompileSource(JsonEncodeTests.Program, "<memory>", "enc", jsonHost,
            out FletCompilationResult compilation, "enc.flet");
        Assert.True(compilation.IsSuccess, string.Join("\n", compilation.Diagnostics));
        Assert.True(library.IsSuccess, string.Join("\n", library.Diagnostics));
        if (Need(CCompiler(), "C compiler") is not { } compiler)
            return;
        string main = CPrelude("enc") + """
            static void show(enc_status status, enc_string *text) {
                if (report(status, 1)) {
                    fwrite(text->utf8, 1, text->length, stdout);
                    printf("\n");
                    enc_string_free(text);
                }
            }
            int main(void) {
                if (enc_runtime_create(&rt) != ENC_OK)
                    return 1;
                enc_string text = {0};
                show(enc_report(rt, &text), &text);
                show(enc_nest(rt, 255, &text), &text);
                show(enc_nest(rt, 256, &text), &text);
                enc_runtime_destroy(rt);
                return 0;
            }
            """;
        Assert.Equal(("ok " + JsonEncodeTests.Report + "\nok 2554 same\nstatus 2 FLET2010|" +
                JsonEncodeTests.DeepMessage).Trim(),
            BuildAndRun(compiler, library, main).Replace("\r\n", "\n", StringComparison.Ordinal));
    }
}
