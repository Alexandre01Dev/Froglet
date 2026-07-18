using System.Collections.Immutable;

using Froglet.Compilation;
using Froglet.Generators;
using Froglet.Hosting;
using Froglet.Runtime;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Locks the finalized value-method and real-time policies: equality hooks are final across a
/// hierarchy, interfaces cannot declare equality contracts, and the transitive real-time analysis
/// covers emitted source events, static method calls, and super calls.
/// </summary>
public sealed class ValueRealtimePolicyTests
{
    [Fact]
    public void Compile_RejectsInheritedEqualityHookRedeclaration()
    {
        const string source = """
            class Base {
                const id: Int = 0;
                fun equals(other: Base): Bool { return this.id == other.id; }
                fun hashCode(): Int { return this.id; }
            }

            class Child extends Base {
                fun equals(other: Child): Bool { return true; }
                fun hashCode(): Int { return 1; }
            }
            """;

        FletCompilationResult compilation = Compile(source);

        Assert.False(compilation.IsSuccess);
        Assert.Equal(2, compilation.Diagnostics.Count(diagnostic => diagnostic.Code == "FLET1439"));
        Assert.Contains(compilation.Diagnostics, diagnostic =>
            diagnostic.Code == "FLET1439" &&
            diagnostic.Message.Contains("'equals'", StringComparison.Ordinal) &&
            diagnostic.Message.Contains("base class 'Base'", StringComparison.Ordinal));
    }

    [Fact]
    public void Compile_AllowsToStringOverrideAndDispatchesTheDerivedHook()
    {
        const string source = """
            class Base {
                fun toString(): String { return "base"; }
            }

            class Child extends Base {
                override fun toString(): String { return "child"; }
            }

            print(Child());
            """;

        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new Froglet.StandardLibrary.StandardFletModule(output), exposeGlobally: true)
            .Build();
        FletCompilationResult compilation = FletCompilation.Create(source, "tostring.flet").Compile(host);

        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        Assert.DoesNotContain(compilation.Diagnostics, diagnostic => diagnostic.Code == "FLET1439");
        using FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        Assert.Equal($"child{Environment.NewLine}", output.ToString());
    }

    [Fact]
    public void Compile_RejectsInterfaceEqualityHookContracts()
    {
        const string source = """
            interface Comparable {
                fun equals(other: Comparable): Bool;
                fun hashCode(): Int;
                fun toString(): String;
            }
            """;

        FletCompilationResult compilation = Compile(source);

        Assert.False(compilation.IsSuccess);
        Assert.Equal(2, compilation.Diagnostics.Count(diagnostic => diagnostic.Code == "FLET1440"));
        Assert.DoesNotContain(compilation.Diagnostics, diagnostic =>
            diagnostic.Code == "FLET1440" &&
            diagnostic.Message.Contains("toString", StringComparison.Ordinal));
    }

    [Fact]
    public void Compile_ValidatesEmittedSourceEventHandlersInRealTimeCallbacks()
    {
        const string source = """
            event scored(points: Int);

            on scored(points) {
                var values = [points];
            }

            on test.update(dt) {
                emit scored(1);
            }
            """;

        FletCompilationResult compilation = CompileWithRealTimeHost(source);

        var diagnostic = Assert.Single(
            compilation.Diagnostics,
            candidate => candidate.Code == "FLET5004");
        Assert.Contains("List literals allocate", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Compile_ValidatesStaticMethodCallsInRealTimeCallbacks()
    {
        const string source = """
            class Telemetry {
                static fun record(): Void {
                    var values = [1];
                }
            }

            on test.update(dt) {
                Telemetry.record();
            }
            """;

        FletCompilationResult compilation = CompileWithRealTimeHost(source);

        var diagnostic = Assert.Single(
            compilation.Diagnostics,
            candidate => candidate.Code == "FLET5004");
        Assert.Contains("List literals allocate", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Compile_ValidatesSuperCallsInRealTimeCallbacks()
    {
        const string source = """
            class Base {
                fun tick(): Void {
                    var values = [1];
                }
            }

            class Child extends Base {
                override fun tick(): Void {
                    super.tick();
                }
            }

            Child worker = Child();

            on test.update(dt) {
                worker.tick();
            }
            """;

        FletCompilationResult compilation = CompileWithRealTimeHost(source);

        var diagnostic = Assert.Single(
            compilation.Diagnostics,
            candidate => candidate.Code == "FLET5004");
        Assert.Contains("List literals allocate", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Generator_ReportsContradictoryConstructorPolicies()
    {
        const string source = """
            using Froglet.Hosting;

            [FletModule("policy.diagnostics")]
            public static partial class PolicyModule
            {
                [FletType("Widget")]
                public static class Widget
                {
                    [FletConstructor(RealTimeSafe = true)]
                    public static long Create() => 1;
                }

                [FletType("Gadget")]
                public static class Gadget
                {
                    [FletConstructor(MayAllocate = false)]
                    public static long Create() => 1;
                }
            }
            """;

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [new FrogletNativeSourceGenerator().AsSourceGenerator()],
            parseOptions: new CSharpParseOptions(LanguageVersion.Preview));
        driver = driver.RunGeneratorsAndUpdateCompilation(CreateCompilation(source), out _, out _);
        ImmutableArray<Diagnostic> diagnostics = driver.GetRunResult().Diagnostics;

        Assert.Equal(2, diagnostics.Count(diagnostic => diagnostic.Id == "FROGGEN115"));
        Assert.Contains(diagnostics, diagnostic =>
            diagnostic.Id == "FROGGEN115" &&
            diagnostic.GetMessage().Contains("RealTimeSafe = true", StringComparison.Ordinal));
        Assert.Contains(diagnostics, diagnostic =>
            diagnostic.Id == "FROGGEN115" &&
            diagnostic.GetMessage().Contains("MayAllocate = true", StringComparison.Ordinal));
    }

    private static FletCompilationResult Compile(string source)
    {
        FletHost host = new FletHostBuilder().Build();
        return FletCompilation.Create(source, "policy-test.flet").Compile(host);
    }

    private static FletCompilationResult CompileWithRealTimeHost(string source)
    {
        FletHost host = new FletHostBuilder()
            .AddModule(new RealTimeTestModule(), exposeGlobally: true)
            .Build();
        return FletCompilation.Create(source, "policy-test.flet").Compile(host);
    }

    private static CSharpCompilation CreateCompilation(string source)
    {
        string trustedAssemblies = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ??
            throw new InvalidOperationException("The runtime did not expose trusted platform assemblies.");
        List<MetadataReference> references = trustedAssemblies
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToList();
        references.Add(MetadataReference.CreateFromFile(typeof(FletModuleAttribute).Assembly.Location));

        return CSharpCompilation.Create(
            "PolicyDiagnostics",
            [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Preview))],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    private sealed class RealTimeTestModule : IFletModule
    {
        public FletModuleInfo Info { get; } = new("realtimeTest", new Version(1, 0, 0), FletApiVersion.V1);

        public void Register(FletModuleBuilder module)
        {
            module.NativeEvent(
                "test.update",
                new FletNativeEventInterface(
                    "Updates the test module.",
                    [new FletNativeParameterInfo("dt", FletTypeFacts.Float)],
                    isRealTime: true,
                    mayAllocate: false));
        }
    }
}
