using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.Lowering;
using Froglet.Hosting;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Structural coverage for the shared backend-neutral lowered model consumed by the VM and the
/// dynamic IL backend: function extents, event handler groups, and conservative reachability.
/// </summary>
public sealed class LoweredModuleTests
{
    [Fact]
    public void Create_ResolvesTheSameFunctionExtentsAsTheReferenceComputation()
    {
        BytecodeModule module = Compile(
            """
            fun first(): Int { return 1; }
            fun second(): Int { return first() + 1; }
            fun third(): Int { return second() + 1; }
            var total = third();
            """);

        FletLoweredModule lowered = FletLoweredModule.Create(module);

        Assert.Equal(module.Functions.Count, lowered.Functions.Count);
        for (int functionId = 0; functionId < module.Functions.Count; functionId++)
        {
            FletLoweredFunction function = lowered.Functions[functionId];
            Assert.Equal(functionId, function.FunctionId);
            Assert.Same(module.Functions[functionId], function.Function);
            Assert.Equal(ReferenceEndPoint(module, function.EntryPoint), function.EndPoint);
            Assert.True(function.EndPoint > function.EntryPoint);
        }
    }

    [Fact]
    public void Create_ProducesDisjointExtentsAndASyntheticInitializerExtent()
    {
        BytecodeModule module = Compile(
            """
            fun double(value: Int): Int { return value * 2; }
            var total = double(21);
            """);

        FletLoweredModule lowered = FletLoweredModule.Create(module);

        FletLoweredFunction[] ordered = lowered.Functions.OrderBy(function => function.EntryPoint).ToArray();
        for (int index = 1; index < ordered.Length; index++)
            Assert.True(ordered[index - 1].EndPoint <= ordered[index].EntryPoint);
        Assert.Equal(module.Instructions.Count, ordered[^1].EndPoint);

        // The module initializer owns the leading instructions without a function id.
        Assert.Equal(ReferenceEndPoint(module, 0), lowered.GetExtentEnd(0));
    }

    [Fact]
    public void Create_IsDeterministicForTheSameModule()
    {
        BytecodeModule module = Compile(
            """
            event scored(points: Int);
            on scored(points) { print(points); }
            fun helper(): Int { return 1; }
            var value = helper();
            """);

        FletLoweredModule first = FletLoweredModule.Create(module);
        FletLoweredModule second = FletLoweredModule.Create(module);

        Assert.Equal(first.Functions, second.Functions);
        Assert.Equal(
            first.EventGroups.Select(group => group.EventName),
            second.EventGroups.Select(group => group.EventName));
        for (int index = 0; index < first.EventGroups.Count; index++)
            Assert.Equal(first.EventGroups[index].Handlers, second.EventGroups[index].Handlers);
    }

    [Fact]
    public void EventGroups_PreserveDeclarationOrderPerEvent()
    {
        BytecodeModule module = Compile(
            """
            event alpha(value: Int);
            event beta(value: Int);
            on alpha(value) { print("alpha-1"); }
            on beta(value) { print("beta-1"); }
            on alpha(value) { print("alpha-2"); }
            """);

        FletLoweredModule lowered = FletLoweredModule.Create(module);

        Assert.Equal(["alpha", "beta"], lowered.EventGroups.Select(group => group.EventName));
        Assert.True(lowered.TryGetEventGroup("alpha", out FletLoweredEventGroup? alphaGroup));
        Assert.Equal(2, alphaGroup!.Handlers.Count);
        Assert.True(alphaGroup.Handlers[0].FunctionId != alphaGroup.Handlers[1].FunctionId);
        Assert.Equal(
            module.EventHandlers.Where(handler => handler.EventName == "alpha"),
            alphaGroup.Handlers);
        Assert.False(lowered.TryGetEventGroup("missing", out _));
    }

    [Fact]
    public void CollectReachableFunctionIds_FollowsDirectCallsOnly()
    {
        BytecodeModule module = Compile(
            """
            fun leaf(): Int { return 1; }
            fun caller(): Int { return leaf() + 1; }
            fun isolated(): Int { return 3; }
            var total = caller();
            """);

        FletLoweredModule lowered = FletLoweredModule.Create(module);
        int callerId = FunctionId(module, "caller");
        int leafId = FunctionId(module, "leaf");
        int isolatedId = FunctionId(module, "isolated");

        HashSet<int> reachable = lowered.CollectReachableFunctionIds(callerId);

        Assert.Contains(callerId, reachable);
        Assert.Contains(leafId, reachable);
        Assert.DoesNotContain(isolatedId, reachable);
    }

    [Fact]
    public void CollectReachableFunctionIds_FromExternalRootIncludesDynamicCandidatesAndHooks()
    {
        BytecodeModule module = Compile(
            """
            class Counter {
                var value: Int = 0;

                fun add(amount: Int): Int {
                    this.value += amount;
                    return this.value;
                }

                fun toString(): String {
                    return "counter";
                }
            }

            Counter counter = Counter();
            counter.add(2);
            """);

        FletLoweredModule lowered = FletLoweredModule.Create(module);
        FletFunction initializer = new(
            "$module",
            0,
            Array.Empty<FletParameterInfo>(),
            0,
            Froglet.Runtime.FletTypeFacts.Void);

        HashSet<int> reachable = lowered.CollectReachableFunctionIds(initializer);

        FletClass counter = Assert.Single(module.Classes, definition => definition.Name == "Counter");
        Assert.Contains(MethodFunctionId(counter, "add"), reachable);
        Assert.Contains(MethodFunctionId(counter, "toString"), reachable);
    }

    private static int MethodFunctionId(FletClass classDefinition, string methodName)
    {
        FletMethod? method = classDefinition.FindMethod(methodName);
        Assert.NotNull(method);
        Assert.True(method!.FunctionId >= 0);
        return method.FunctionId;
    }

    private static int ReferenceEndPoint(BytecodeModule module, int entryPoint)
    {
        int endPoint = module.Instructions.Count;
        foreach (FletFunction candidate in module.Functions)
        {
            if (candidate.EntryPoint > entryPoint && candidate.EntryPoint < endPoint)
                endPoint = candidate.EntryPoint;
        }
        return endPoint;
    }

    private static int FunctionId(BytecodeModule module, string name)
    {
        for (int functionId = 0; functionId < module.Functions.Count; functionId++)
        {
            if (string.Equals(module.Functions[functionId].Name, name, StringComparison.Ordinal))
                return functionId;
        }
        throw new InvalidOperationException($"Function '{name}' was not found in the module.");
    }

    private static BytecodeModule Compile(string source)
    {
        FletHost host = new FletHostBuilder()
            .AddModule(new Froglet.StandardLibrary.StandardFletModule(new StringWriter()), exposeGlobally: true)
            .Build();
        FletCompilationResult compilation = FletCompilation.Create(source, "lowered-test.flet").Compile(host);
        Assert.True(
            compilation.IsSuccess,
            string.Join(Environment.NewLine, compilation.Diagnostics.Select(diagnostic => diagnostic.ToString())));
        return compilation.Module!;
    }
}
