using Froglet.Compilation;
using Froglet.GeneratorIntegration.Generated;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

public sealed class GeneratedBindingRuntimeTests
{
    [Fact]
    public void GeneratedBinding_ReadsWritesAndInvokesAnExportedObject()
    {
        const string source = """
            export class Player {
                const name: String = "frog";
                var health: Int = 100;

                fun damage(amount: Int): Int {
                    this.health = this.health - amount;
                    return this.health;
                }

                fun move(x: Float, y: Float): Void {
                }
            }

            export Player player = Player();
            export const gameTitle: String = "Froglet";
            """;
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .Build();
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        using FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);

        PlayerFlet player = vm.GetPlayer();

        Assert.Equal(100, player.Health);
        player.Health = 80;
        FletInvocationResult<long> damage = player.Damage(15);

        Assert.True(damage.IsSuccess, damage.Error?.ToString());
        Assert.Equal(65, damage.Value);
        Assert.Equal(65, player.Health);
        Assert.Equal("frog", player.Name);
        Assert.Equal("Froglet", vm.GetGameTitle());
        Assert.True(player.Move(1.0, 2.0).IsSuccess);
    }

    [Fact]
    public void GeneratedBinding_CopiesRefParameterBackToCSharp()
    {
        const string source = """
            export class RefBox {
                var value: Int = 100;
            }

            export class RefApi {
                fun addTen(ref value: Int): Void {
                    value += 10;
                }

                fun replaceBox(ref box: RefBox): Void {
                    box = RefBox();
                }
            }

            export RefBox refBox = RefBox();
            export RefApi refApi = RefApi();
            """;
        FletHost host = new FletHostBuilder().Build();
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        using FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        RefApiFlet api = vm.GetRefApi();
        RefBoxFlet box = vm.GetRefBox();
        long value = 5;

        FletExecutionResult execution = api.AddTen(ref value);
        FletExecutionResult replacement = api.ReplaceBox(ref box);

        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.True(replacement.IsSuccess, replacement.Error?.ToString());
        Assert.Equal(15, value);
        Assert.Equal(100, box.Value);
    }

    private static string FormatDiagnostics(FletCompilationResult result) =>
        string.Join(Environment.NewLine, result.Diagnostics.Select(diagnostic => diagnostic.ToString()));
}
