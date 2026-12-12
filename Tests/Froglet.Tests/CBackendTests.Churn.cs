using System.Text.RegularExpressions;
using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Hosting;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Work the emitted C did on every call for nothing: a counted value assigned to its own slot after a contract check
/// (a retain, then a release that made the cell a cycle candidate), and a stack string buffer zeroed on entry although
/// the operation that builds a string in it writes it whole.
/// </summary>
public sealed partial class CBackendTests
{
    [Fact]
    public void AnInterfaceResultCheckedAgainstAnyIsNotAssignedToItsOwnSlot()
    {
        const string source = """
            interface Source {
                fun next(): Any?
            }

            class Counter : Source {
                var count: Int = 0;

                fun next(): Any? {
                    this.count += 1;
                    return this.count;
                }
            }

            fun pull(source: Source): Any {
                Any? value = source.next();
                return value ?? 0;
            }

            Counter counter = Counter();
            pull(counter);
            print(pull(counter));
            """;
        AssertVmAndNativeAgree(source, "2\nstatus ok");
        Assert.DoesNotMatch(new Regex(@"froglet_assign\(&(\w+), \1\);"), EmittedProgram(source));
    }

    [Fact]
    public void AStackStringBufferIsDeclaredWithoutBeingZeroed()
    {
        const string source = """
            fun shout(text: String): Int {
                String upper = text.toUpper();
                if (upper == "FROG") {
                    return 1;
                }
                return upper.length;
            }

            print(shout("frog"));
            print(shout("tadpole"));
            """;
        AssertVmAndNativeAgree(source, "1\n7\nstatus ok");
        string emitted = EmittedProgram(source);
        Assert.Matches(new Regex(@"froglet_text_buffer_value x\d+_buffer;"), emitted);
        Assert.DoesNotContain("_buffer = {0};", emitted);
    }

    private static string EmittedProgram(string source)
    {
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .Build();
        FletCompilationResult compilation = FletCompilation.Create(source, "program.flet").Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        BytecodeModule module = compilation.Module!;
        FletCCompilationResult emitted = new FletCCompiler(module, host).CompileProgram();
        Assert.True(emitted.IsSuccess, $"{emitted.FailureReason} at {emitted.FailureReason?.Where}");
        return emitted.Source;
    }
}
