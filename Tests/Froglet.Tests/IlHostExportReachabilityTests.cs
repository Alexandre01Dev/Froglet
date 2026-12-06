using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Compilation.Lowering;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The IL tier compiles every method of every exported class and what those methods reach. It used to walk the
/// call graph from scratch for each exported method, and each dynamic call site scanned every method of every
/// class for its candidates; a program exporting thousands of methods spent minutes there. The walk is now one
/// incremental pass over an index of candidates by name and arity, and must find the same functions, in the same
/// order, as the per-method walks did.
/// </summary>
public sealed class IlHostExportReachabilityTests
{
    // Several exported classes calling each other's methods through interface and object calls, an overload by
    // arity, the same method names on unrelated classes, value hooks, and a class only reached dynamically.
    private const string Source = """
        interface Shape {
            fun area(): Int
            fun scaled(factor: Int): Int
            fun describe(): String
        }

        class Helper {
            var base: Int = 3;
            fun scaled(factor: Int): Int { return this.base * factor; }
            fun scaled(factor: Int, offset: Int): Int { return this.scaled(factor) + offset; }
            fun toString(): String { return "helper"; }
        }

        class Unused {
            fun area(): Int { return 99; }
            fun scaled(factor: Int, offset: Int, extra: Int): Int { return factor + offset + extra; }
        }

        export class Square : Shape {
            var side: Int = 2;
            fun area(): Int { return this.side * this.side; }
            fun scaled(factor: Int): Int { return this.area() * factor; }
            fun scaled(factor: Int, offset: Int): Int { return this.scaled(factor) + offset; }
            fun describe(): String { return "square"; }
            fun equals(other: Square): Bool { return this.side == other.side; }
            fun hashCode(): Int { return this.side; }
        }

        export class Circle : Shape {
            var radius: Int = 1;
            fun area(): Int { return 3 * this.radius * this.radius; }
            fun scaled(factor: Int): Int { return this.area() * factor; }
            fun describe(): String { return "circle"; }
            fun equals(other: Circle): Bool { return this.radius == other.radius; }
            fun hashCode(): Int { return this.radius; }
        }

        export class Board {
            fun shapes(): List<Shape> {
                List<Shape> all = [];
                all.add(Square());
                all.add(Circle());
                return all;
            }
            fun total(): Int {
                var sum = 0;
                for (shape in this.shapes()) {
                    sum += shape.area();
                }
                return sum;
            }
            fun scaledTotal(factor: Int): Int {
                var sum = 0;
                for (shape in this.shapes()) {
                    sum += shape.scaled(factor);
                }
                return sum;
            }
            fun names(): String {
                var text = "";
                for (shape in this.shapes()) {
                    text += shape.describe();
                }
                return text;
            }
            fun helped(factor: Int): Int { return Helper().scaled(factor, 1); }
            static fun make(): Board { return Board(); }
        }

        export Board board = Board();
        """;

    [Fact]
    public void HostExportReachability_MatchesThePerMethodWalks_InTheSameOrder()
    {
        BytecodeModule module = Compile();
        Assert.Contains(module.Instructions, instruction => instruction.OpCode == OpCode.CallObjectMethod);
        FletLoweredModule lowered = FletLoweredModule.Create(module);
        FletFunction initializer = Initializer();

        // Each root alone: the indexed candidates give the walk the old scan gave.
        for (int functionId = 0; functionId < module.Functions.Count; functionId++)
        {
            Assert.Equal(
                ReferenceCollect(lowered, functionId).ToArray(),
                lowered.CollectReachableFunctionIds(functionId).ToArray());
        }
        Assert.Equal(
            ReferenceCollect(lowered, initializer).ToArray(),
            lowered.CollectReachableFunctionIds(initializer).ToArray());

        // The exported methods in the order the IL compiler takes them, one incremental walk against one walk
        // per method from scratch.
        int[] hostRoots = module.Classes
            .Where(definition => definition.IsExported)
            .SelectMany(definition => definition.Methods.Concat(definition.StaticMethods))
            .Where(method => !method.IsAbstract && method.FunctionId >= 0)
            .Select(method => method.FunctionId)
            .ToArray();
        Assert.True(hostRoots.Length >= 10, $"Only {hostRoots.Length} exported methods.");

        HashSet<int> expected = ReferenceCollect(lowered, initializer);
        foreach (int root in hostRoots)
            expected.UnionWith(ReferenceCollect(lowered, root));
        HashSet<int> actual = lowered.CollectReachableFunctionIds(initializer);
        lowered.AddReachableFunctionIds(actual, hostRoots);

        Assert.Equal(expected.ToArray(), actual.ToArray());

        // The candidates matched by name and arity, across classes, and nothing more.
        FletClass helper = Assert.Single(module.Classes, definition => definition.Name == "Helper");
        FletClass unused = Assert.Single(module.Classes, definition => definition.Name == "Unused");
        Assert.All(helper.Methods, method => Assert.Contains(method.FunctionId, actual));
        Assert.All(unused.Methods.Where(method => method.ParameterCount == 3),
            method => Assert.DoesNotContain(method.FunctionId, actual));

        // From an empty set the incremental walk is the walk from scratch.
        HashSet<int> fromEmpty = [];
        lowered.AddReachableFunctionIds(fromEmpty, [hostRoots[0]]);
        Assert.Equal(ReferenceCollect(lowered, hostRoots[0]).ToArray(), fromEmpty.ToArray());
    }

    [Fact]
    public void ExportedMethods_ReturnTheSameValuesOnIlAsOnTheVm()
    {
        FletHost vmHost = CreateHost();
        FletCompilationResult vmCompilation = FletCompilation.Create(Source).Compile(vmHost);
        Assert.True(vmCompilation.IsSuccess, string.Join(Environment.NewLine, vmCompilation.Diagnostics));
        using FletVirtualMachine vm = new(vmCompilation.Module!, vmHost);
        Assert.True(vm.Execute().IsSuccess);

        FletHost ilHost = CreateHost();
        FletCompilationResult ilCompilation = FletCompilation.Create(Source).Compile(ilHost);
        Assert.True(ilCompilation.IsSuccess, string.Join(Environment.NewLine, ilCompilation.Diagnostics));
        FletIlModuleCompilationResult il = new FletIlCompiler(ilCompilation.Module!, ilHost).CompileModule();
        Assert.True(il.IsSuccess, il.FailureReason);
        using FletIlCompiledModule compiled = il.Module!;
        compiled.Initialize();

        foreach ((string method, FletValue[] arguments) in new (string, FletValue[])[]
                 {
                     ("total", []),
                     ("scaledTotal", [FletValue.FromInteger(5)]),
                     ("names", []),
                     ("helped", [FletValue.FromInteger(4)]),
                 })
        {
            FletExecutionResult onVm = vm.GetExportedObject("board").GetMethod(method).Invoke(arguments);
            FletExecutionResult onIl = compiled.GetExportedObject("board").GetMethod(method).Invoke(arguments);
            Assert.True(onVm.IsSuccess, onVm.Error?.ToString());
            Assert.True(onIl.IsSuccess, onIl.Error?.ToString());
            Assert.Equal(onVm.Value.ToString(), onIl.Value.ToString());
        }
    }

    /// <summary>The walk as it was before the index: every dynamic call site scans every method of every class.</summary>
    private static HashSet<int> ReferenceCollect(FletLoweredModule lowered, int rootFunctionId)
    {
        HashSet<int> reachable = [];
        Stack<int> pending = new();
        pending.Push(rootFunctionId);
        ReferenceAddObjectHooks(lowered.Module, pending);
        ReferenceDrain(lowered, reachable, pending);
        return reachable;
    }

    private static HashSet<int> ReferenceCollect(FletLoweredModule lowered, FletFunction externalRoot)
    {
        HashSet<int> reachable = [];
        Stack<int> pending = new();
        ReferenceAddCalls(lowered.Module, externalRoot.EntryPoint, lowered.GetExtentEnd(externalRoot.EntryPoint),
            pending);
        ReferenceAddObjectHooks(lowered.Module, pending);
        ReferenceDrain(lowered, reachable, pending);
        return reachable;
    }

    private static void ReferenceDrain(FletLoweredModule lowered, HashSet<int> reachable, Stack<int> pending)
    {
        while (pending.Count > 0)
        {
            int functionId = pending.Pop();
            if (!reachable.Add(functionId))
                continue;
            FletLoweredFunction function = lowered.Functions[functionId];
            ReferenceAddCalls(lowered.Module, function.EntryPoint, function.EndPoint, pending);
        }
    }

    private static void ReferenceAddCalls(BytecodeModule module, int entryPoint, int endPoint, Stack<int> pending)
    {
        for (int index = entryPoint; index < endPoint; index++)
        {
            Instruction instruction = module.Instructions[index];
            if (instruction.OpCode is OpCode.CallFlet or OpCode.MakeClosure &&
                (uint)instruction.Operand < (uint)module.Functions.Count)
            {
                pending.Push(instruction.Operand);
            }
            else if (instruction.OpCode == OpCode.CallObjectMethod &&
                     (uint)instruction.Operand < (uint)module.Constants.Count &&
                     module.Constants[instruction.Operand].Kind == FletValueKind.String)
            {
                string methodName = module.Constants[instruction.Operand].AsString();
                foreach (FletMethod method in module.Classes
                             .SelectMany(classDefinition => classDefinition.Methods)
                             .Where(method => method.FunctionId >= 0 &&
                                              method.ParameterCount == instruction.Operand2 &&
                                              string.Equals(method.Name, methodName, StringComparison.Ordinal)))
                {
                    pending.Push(method.FunctionId);
                }
            }
        }
    }

    private static void ReferenceAddObjectHooks(BytecodeModule module, Stack<int> pending)
    {
        foreach (FletClass classDefinition in module.Classes)
        {
            foreach (FletMethod method in classDefinition.Methods.Where(method =>
                         method.Name is "equals" or "hashCode" or "toString" && method.FunctionId >= 0))
            {
                pending.Push(method.FunctionId);
            }
        }
    }

    private static FletFunction Initializer() => new(
        "$module",
        0,
        Array.Empty<FletParameterInfo>(),
        0,
        FletTypeFacts.Void);

    private static BytecodeModule Compile()
    {
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(Source, "il-host-export-reachability.flet")
            .Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        return compilation.Module!;
    }

    private static FletHost CreateHost() => new FletHostBuilder()
        .AddModule(new StandardFletModule(new StringWriter()), exposeGlobally: true)
        .Build();
}
