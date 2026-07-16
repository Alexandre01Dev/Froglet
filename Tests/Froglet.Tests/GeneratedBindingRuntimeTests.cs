using Froglet.Compilation;
using Froglet.Compilation.Il;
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

    [Fact]
    public void GeneratedBinding_ExposesStaticMembersWithoutAnInstance()
    {
        const string source = """
            export class StaticApi {
                private static Int calls = 0;
                static Int visible = 10;
                static Coordinates origin;

                static fun next(): Int {
                    StaticApi.calls += 1;
                    return StaticApi.calls;
                }
            }

            export struct Coordinates {
                Float x = 0.0;
                Float y = 0.0;
            }
            """;
        FletHost host = new FletHostBuilder().Build();
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        using FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);

        StaticApiFletType api = vm.GetStaticApiType();

        Assert.Equal(10, api.Visible);
        api.Visible = 25;
        CoordinatesFlet origin = api.Origin;
        origin.X = 5.0;
        Assert.Equal(0.0, api.Origin.X);
        api.Origin = origin;
        origin.X = 7.0;
        FletInvocationResult<long> first = api.Next();
        FletInvocationResult<long> second = api.Next();

        Assert.Equal(25, api.Visible);
        Assert.Equal(5.0, api.Origin.X);
        Assert.True(first.IsSuccess, first.Error?.ToString());
        Assert.Equal(1, first.Value);
        Assert.Equal(2, second.Value);
    }

    [Fact]
    public void GeneratedBinding_UsesTheSameExportsWithGeneratedIl()
    {
        const string source = """
            export class Player {
                const name: String = "frog";
                var health: Int = 100;

                fun damage(amount: Int): Int {
                    this.health -= amount;
                    return this.health;
                }

                fun move(x: Float, y: Float): Void {
                }
            }

            export struct Coordinates {
                Float x = 0.0;
                Float y = 0.0;
            }

            export class StaticApi {
                private static Int calls = 0;
                static Int visible = 10;
                static Coordinates origin;

                static fun next(): Int {
                    StaticApi.calls += 1;
                    return StaticApi.calls;
                }
            }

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

            export Player player = Player();
            export const gameTitle: String = "Froglet";
            export RefBox refBox = RefBox();
            export RefApi refApi = RefApi();
            """;
        FletHost host = new FletHostBuilder().Build();
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        FletIlModuleCompilationResult ilCompilation = new FletIlCompiler(compilation.Module!, host).CompileModule();
        Assert.True(ilCompilation.IsSuccess, ilCompilation.FailureReason);
        using FletIlCompiledModule module = ilCompilation.Module!;
        Assert.Throws<InvalidOperationException>(() => module.GetPlayer());

        module.Initialize();
        PlayerFlet player = module.GetPlayer();
        StaticApiFletType staticApi = module.GetStaticApiType();
        RefApiFlet refApi = module.GetRefApi();
        RefBoxFlet refBox = module.GetRefBox();

        Assert.Equal("Froglet", module.GetGameTitle());
        Assert.Equal(100, player.Health);
        player.Health = 80;
        FletInvocationResult<long> damage = player.Damage(15);
        Assert.True(damage.IsSuccess, damage.Error?.ToString());
        Assert.Equal(65, damage.Value);
        Assert.Equal(65, player.Health);
        Assert.Equal("FLET4013", player.Damage(1, new FletExecutionOptions()).Error?.Code);

        staticApi.Visible = 25;
        CoordinatesFlet origin = staticApi.Origin;
        origin.X = 5.0;
        Assert.Equal(0.0, staticApi.Origin.X);
        staticApi.Origin = origin;
        origin.X = 7.0;
        Assert.Equal(5.0, staticApi.Origin.X);
        Assert.Equal(1, staticApi.Next().Value);
        Assert.Equal(2, staticApi.Next().Value);

        long value = 5;
        FletExecutionResult addTen = refApi.AddTen(ref value);
        Assert.True(addTen.IsSuccess, addTen.Error?.ToString());
        Assert.Equal(15, value);
        FletExecutionResult replaceBox = refApi.ReplaceBox(ref refBox);
        Assert.True(replaceBox.IsSuccess, replaceBox.Error?.ToString());
        Assert.Equal(100, refBox.Value);

        FletObjectHandle staleObject = player.Handle;
        FletTypeHandle staleType = staticApi.Handle;
        module.Initialize();
        Assert.False(staleObject.IsValid);
        Assert.False(staleType.IsValid);
        Assert.Equal(100, module.GetPlayer().Health);
        Assert.Equal(10, module.GetStaticApiType().Visible);
        FletTypeHandle activeType = module.GetStaticApiType().Handle;
        module.Dispose();
        Assert.False(activeType.IsValid);
    }

    private static string FormatDiagnostics(FletCompilationResult result) =>
        string.Join(Environment.NewLine, result.Diagnostics.Select(diagnostic => diagnostic.ToString()));
}
