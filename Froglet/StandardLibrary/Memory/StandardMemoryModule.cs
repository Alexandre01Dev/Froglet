using Froglet.Hosting;
using Froglet.Runtime;

namespace Froglet.StandardLibrary.Memory;

/// <summary>
/// <c>std.memory</c>: what a program may ask of the memory it runs in, on every backend — collect the cycles it left
/// now, collect for a bounded time (a frame's end, an idle moment), how many bytes it holds, and whether its world has
/// passed its pressure mark. <c>include std.memory as memory;</c> then <c>memory.collect()</c>.
/// </summary>
/// <remarks>
/// <para>
/// It is the first, deliberately small part of the <c>Memory</c> namespace FROGLET_SPEC.md §2.7 plans (whose
/// <c>Memory.collect()</c> returns a Result and whose <c>Memory.stats()</c> reads nullable metrics): QUESTIONS-froglet-memory.md
/// asks the user which shape to settle on. Until then the numbers are plain Ints, and a backend that
/// cannot measure one says -1, never a plausible zero.
/// </para>
/// <para>
/// Natively (the C backend), every function is the runtime's: <c>collect()</c> runs the cycle collector and returns
/// the cells it freed; <c>collectFor(us)</c> collects in slices for about that many microseconds and returns the
/// candidates still waiting; <c>bytes()</c> is the world's counter; <c>underPressure()</c> is true once since the
/// world crossed its pressure mark. On the virtual machine and the IL tier (<see cref="NativeMemoryModule"/>) the .NET
/// collector reclaims on its own: <c>collect()</c> asks it to and returns 0, <c>bytes()</c> is the managed heap,
/// <c>underPressure()</c> is false. A web build has no host to ask: -1, 0 and false.
/// </para>
/// </remarks>
public sealed class StandardMemoryModule(FletBuildTarget target) : IFletGeneratedModuleProvider
{
    /// <summary>The qualified module name.</summary>
    public const string Name = "std.memory";

    /// <summary>The native module a native build's <c>std.memory</c> asks (<see cref="NativeMemoryModule"/>).</summary>
    public const string NativeHostModule = "nativememory";

    /// <summary>The target this module answers for.</summary>
    public FletBuildTarget Target { get; } = target;

    /// <inheritdoc />
    public string ModuleName => Name;

    /// <summary>The Froglet source of the module for <paramref name="target"/>.</summary>
    public static string TextFor(FletBuildTarget target)
    {
        bool web = target == FletBuildTarget.Web;
        string include = web ? string.Empty : $"include {NativeHostModule} as host;\n\n";
        return include + $$"""
            /// Collects now the cycles the program no longer reaches, and returns how many cells that freed. Natively,
            /// the cycle collector's count; on the virtual machine and typed IL, where .NET reclaims memory on its own,
            /// 0 after asking it to. A program must not read 0 as "nothing was garbage". After a level of 100 two-room
            /// cycles (Examples/Froglet/memory.flet), `Int freed = memory.collect();` is 200 natively, 0 on the VM.
            export fun collect(): Int { {{(web ? "return 0;" : "return host.collect();")}} }

            /// Collects for about `microseconds` at most — the end of a frame, an idle moment — and returns how many
            /// candidates are still waiting for the next call (0: none). 0 elsewhere than natively. At a frame's end:
            /// `Int waiting = memory.collectFor(2000);` (2 ms; 0 once everything was collected).
            export fun collectFor(microseconds: Int): Int { {{(web ? "return 0;" : "return host.collectFor(microseconds);")}} }

            /// The bytes the program holds now: natively its world's, on the virtual machine .NET's managed heap;
            /// -1 where it is not measured.
            export fun bytes(): Int { {{(web ? "return -1;" : "return host.bytes();")}} }

            /// Whether the program's world crossed its pressure mark (80 % of its quota by default) since the last
            /// time this was asked: the moment to drop caches. Always false without a quota.
            /// `if (memory.underPressure()) { cache.clear(); }`
            export fun underPressure(): Bool { {{(web ? "return false;" : "return host.underPressure();")}} }

            """;
    }

    /// <inheritdoc />
    public FletGeneratedModuleInputs GetInputs(FletGeneratedModuleContext context) =>
        new([], "std.memory:1:" + Target.Name());

    /// <inheritdoc />
    public FletGeneratedModuleResult Generate(FletGeneratedModuleContext context) =>
        FletGeneratedModuleResult.Success(TextFor(Target));
}

/// <summary>
/// The natives a native build's <c>std.memory</c> asks, as the virtual machine and the IL tier answer them: the .NET
/// collector stands in for the cycle collector. The C backend has its own (FletCMemory, in the runtime).
/// </summary>
public sealed class NativeMemoryModule : IFletModule
{
    /// <inheritdoc />
    public FletModuleInfo Info { get; } = new(StandardMemoryModule.NativeHostModule, new Version(1, 0, 0), FletApiVersion.V1);

    /// <inheritdoc />
    public void Register(FletModuleBuilder module)
    {
        module.NativeFunction("collect", 0, 0,
            (ref FletCallContext _, ReadOnlySpan<FletValue> _) =>
            {
                GC.Collect();
                return FletCallResult.Success(FletValue.FromInteger(0));
            },
            realTimeSafe: false, mayAllocate: false,
            new FletNativeFunctionInterface("Collects now; the cells freed (0 on .NET).", FletTypeFacts.Int, []));
        module.NativeFunction("collectFor", 1, 1,
            (ref FletCallContext _, ReadOnlySpan<FletValue> _) => FletCallResult.Success(FletValue.FromInteger(0)),
            realTimeSafe: false, mayAllocate: false,
            new FletNativeFunctionInterface("Collects for a bounded time; the candidates still waiting (0 on .NET).",
                FletTypeFacts.Int,
                [new FletNativeParameterInfo("microseconds", FletTypeFacts.Int, false, "How long at most.")]));
        module.NativeFunction("bytes", 0, 0,
            (ref FletCallContext _, ReadOnlySpan<FletValue> _) =>
                FletCallResult.Success(FletValue.FromInteger(GC.GetTotalMemory(forceFullCollection: false))),
            realTimeSafe: true, mayAllocate: false,
            new FletNativeFunctionInterface("The bytes held now.", FletTypeFacts.Int, []));
        module.NativeFunction("underPressure", 0, 0,
            (ref FletCallContext _, ReadOnlySpan<FletValue> _) => FletCallResult.Success(FletValue.FromBoolean(false)),
            realTimeSafe: true, mayAllocate: false,
            new FletNativeFunctionInterface("Whether the pressure mark was crossed (never on .NET).", FletTypeFacts.Bool, []));
    }
}
