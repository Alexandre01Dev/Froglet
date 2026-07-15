using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

public sealed class CSharpInteropTests
{
    [Fact]
    public void ExportedObject_ExposesCachedFieldsAndMethodsToCSharp()
    {
        const string source = """
            export class Player {
                const name: String = "frog";
                private var secret: Int = 42;
                readonly level: Int = 1;
                var health: Int = 100;

                fun damage(amount: Int): Int {
                    this.health = this.health - amount;
                    return this.health;
                }
            }

            export Player player = Player();
            Player hidden = Player();
            """;
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);

        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        Assert.True(Assert.Single(compilation.Module!.Classes).IsExported);
        Assert.Equal("Player", Assert.Single(compilation.Module.ExportedGlobals).TypeName);
        using FletVirtualMachine vm = new(compilation.Module, host);
        Assert.True(vm.Execute().IsSuccess);

        FletObjectHandle player = vm.GetExportedObject("player");
        FletFieldHandle health = player.GetField("health");
        FletMethodHandle damage = player.GetMethod("damage");

        Assert.True(player.IsValid);
        Assert.Equal(100, health.GetValue().AsInteger());
        health.SetValue(FletValue.FromInteger(80));
        FletValue[] arguments = [FletValue.FromInteger(15)];
        FletExecutionResult result = damage.Invoke(arguments);

        Assert.True(result.IsSuccess, result.Error?.ToString());
        Assert.Equal(65, result.Value.AsInteger());
        Assert.Equal(65, health.GetValue().AsInteger());
        Assert.Throws<InvalidOperationException>(() =>
            player.GetField("name").SetValue(FletValue.FromString("toad")));
        Assert.Throws<InvalidOperationException>(() =>
            player.GetField("level").SetValue(FletValue.FromInteger(2)));
        Assert.Throws<MissingMemberException>(() => player.GetField("secret"));
        Assert.False(vm.TryGetExportedValue("hidden", out _));
    }

    [Fact]
    public void ObjectHandles_AreInvalidatedByReexecutionAndDisposal()
    {
        const string source = """
            export class Counter {
                var value: Int = 0;
            }
            export Counter counter = Counter();
            """;
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        using FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        FletObjectHandle first = vm.GetExportedObject("counter");

        Assert.True(vm.Execute().IsSuccess);

        Assert.False(first.IsValid);
        Assert.Throws<InvalidOperationException>(() => first.GetField("value"));
        FletObjectHandle second = vm.GetExportedObject("counter");
        vm.Dispose();
        Assert.False(second.IsValid);
    }

    [Fact]
    public void ObjectHandles_PreserveStructCopiesAcrossCSharpBoundaries()
    {
        const string source = """
            export struct Point {
                Int x = 0;
                fun add(value: Int): Void { this.x += value; }
            }
            export class Holder {
                Point point;
                init(value: Point) { this.point = value; }
                fun inspect(value: Point): Void { value.add(10); }
            }

            export Point source = Point();
            source.add(2);
            export Holder holder = Holder(source);
            """;
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        using FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);

        FletObjectHandle sourceHandle = vm.GetExportedObject("source");
        FletObjectHandle holder = vm.GetExportedObject("holder");
        FletFieldHandle holderPoint = holder.GetField("point");
        FletValue[] inspectArguments = [sourceHandle.ToValue()];

        Assert.True(holder.GetMethod("inspect").Invoke(inspectArguments).IsSuccess);
        Assert.Equal(2, sourceHandle.GetField("x").GetValue().AsInteger());

        FletObjectHandle fieldCopy = holderPoint.GetObject();
        Assert.True(fieldCopy.GetMethod("add").Invoke([FletValue.FromInteger(5)]).IsSuccess);
        Assert.Equal(2, holderPoint.GetObject().GetField("x").GetValue().AsInteger());

        holderPoint.SetValue(sourceHandle.ToValue());
        Assert.True(sourceHandle.GetMethod("add").Invoke([FletValue.FromInteger(3)]).IsSuccess);
        Assert.Equal(5, sourceHandle.GetField("x").GetValue().AsInteger());
        Assert.Equal(2, holderPoint.GetObject().GetField("x").GetValue().AsInteger());
    }

    private static FletHost CreateHost() => new FletHostBuilder()
        .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
        .Build();

    private static string FormatDiagnostics(FletCompilationResult result) =>
        string.Join(Environment.NewLine, result.Diagnostics.Select(diagnostic => diagnostic.ToString()));
}
