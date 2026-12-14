using System.Reflection;
using System.Text;
using Froglet.Bytecode;
using Froglet.Compilation.Il;
using Froglet.Compilation.Lowering;
using Froglet.Hosting;

namespace Froglet.Compilation.C;

/// <summary>The C source for a function and the functions it calls, or why none could be emitted.</summary>
public sealed record FletCCompilationResult(string? Source, string? EntryPointName, FletCFallbackReason? FailureReason)
{
    /// <summary>Whether C was emitted.</summary>
    public bool IsSuccess => Source is not null;

    /// <summary>
    /// The extern functions the unit calls. Each is a direct call to its symbol, so the binary has to be linked
    /// against the libraries in <see cref="NativeLibraries"/>.
    /// </summary>
    public IReadOnlyList<FletExternFunction> Externs { get; init; } = [];

    /// <summary>
    /// The libraries the unit's externs come from, as their declarations name them, in first-use order.
    /// <see cref="Hosting.FletNativeLibraries.GetLinkerArguments"/> turns them into linker arguments: a missing
    /// library or symbol is then the linker's error, reported when the binary is built rather than when it runs.
    /// </summary>
    public IReadOnlyList<string> NativeLibraries =>
        // A Kotlin or Swift extern is no library to link: its glue is compiled into the library (FletForeignBindings).
        Externs.Where(declaration => declaration.ForeignLanguage is null)
            .Select(declaration => declaration.Library).Distinct(StringComparer.Ordinal).ToArray();

    /// <summary>
    /// For a program compiled with an entry function: that function's C name. It is static, like every
    /// function but the entry point, so the code that calls it after the top-level code belongs in the same
    /// translation unit.
    /// </summary>
    public string? EntryFunctionName { get; init; }

    /// <summary>
    /// Whether the program runs std.workers: its unit and the runtime are then compiled with
    /// <see cref="WorkerCompilerArguments"/>, which make the runtime's state and the program's globals per thread.
    /// </summary>
    public bool UsesWorkers { get; init; }

    /// <summary>What a C compiler is given for a program that <see cref="UsesWorkers"/>, the runtime included.</summary>
    public static IReadOnlyList<string> WorkerCompilerArguments { get; } = OperatingSystem.IsWindows()
        ? ["-DFROGLET_RT_WORKERS"]
        : ["-DFROGLET_RT_WORKERS", "-pthread"];

    /// <summary>The arguments this unit needs beyond the usual ones: <see cref="WorkerCompilerArguments"/>, or none.</summary>
    public IReadOnlyList<string> ExtraCompilerArguments => UsesWorkers ? WorkerCompilerArguments : [];

    internal static FletCCompilationResult Success(
        string source, string entryPointName, IReadOnlyList<FletExternFunction> externs) =>
        new(source, entryPointName, null) { Externs = externs };

    internal static FletCCompilationResult Unsupported(FletCFallbackReason reason) => new(null, null, reason);
}

/// <summary>
/// Emits C from a Froglet module: the native backend's front door, mirroring <see cref="FletIlCompiler"/>.
/// </summary>
/// <remarks>
/// <para>
/// This is the step that makes the native port real rather than planned, and it is deliberately the smallest
/// version of it that runs end to end. It emits the scalar subset — numbers, booleans, arithmetic,
/// comparisons, branches, calls — which is enough for a Froglet function to become a native binary that
/// produces the same answer as the interpreter, and no more. Records, enums, lists and strings arrive with the
/// reference-counted heap partition, which is where the native port's actual gain lives.
/// </para>
/// <para>
/// Why that order: the measured floor on .NET for a two-field record is 104 bytes against C#'s 32, and the
/// whole argument for a native backend is that the same record costs 24 bytes with a reference count and no
/// object header. But a memory model written before anything compiles and runs is a memory model nobody has
/// executed. A walking skeleton first, then the part that pays.
/// </para>
/// <para>
/// A function is emitted whole or not at all, and a caller whose callee cannot be emitted is refused too: a
/// function split between native code and the interpreter would require both to agree on the representation
/// of every live value at the boundary, which is a larger problem than either backend.
/// </para>
/// </remarks>
public sealed class FletCCompiler
{
    private readonly BytecodeModule _module;
    private readonly FletLoweredModule _loweredModule;
    private readonly FletHost? _host;

    /// <param name="module">The compiled module to emit from.</param>
    /// <param name="host">The host, for the type facts the lowering needs.</param>
    public FletCCompiler(BytecodeModule module, FletHost? host = null)
    {
        _module = module ?? throw new ArgumentNullException(nameof(module));
        _loweredModule = FletLoweredModule.Create(_module);
        _host = host;
    }

    /// <summary>
    /// Off by default. On, a host function the C backend has no C implementation of is called back through the
    /// host by name, when its arguments and result are null, Bool, Int, Float or String: the unit then calls
    /// <c>froglet_host_call</c>, <c>froglet_host_call_void</c> and <c>froglet_host_flush</c>, which the embedder
    /// defines (a game's mod runner, over the pipe of the mod's confined process). See
    /// CFunctionEmitter.HostCalls.cs.
    /// </summary>
    public bool HostCalls { get; init; }

    /// <summary>
    /// The compiler switch of a profiling build (<c>frog run --native --tracy</c>, <c>frog diagnose</c>): every Froglet
    /// function is emitted with a profiler zone that carries its Froglet file, line and name, and the unit includes
    /// <c>froglet-tracy.h</c>. Off by default, and then the unit has no zone and no include: the switch adds lines,
    /// it changes none (TracyInstrumentationTests), so a build without it compiles the same C as if it did not exist.
    /// </summary>
    /// <example>
    /// <c>fun fib(n: Int): Int { … }</c> declared on line 10 of <c>game.flet</c> is emitted as:
    /// <code>
    /// FROGLET_ZONE_DECLARE(flet_fib_0, "fib", "game.flet", 10)
    /// static int64_t flet_fib_0(int64_t v0, FrogletStatus *status)
    /// {
    ///     FROGLET_ZONE_ENTER(flet_fib_0);
    /// #line 11 "game.flet"
    ///     …
    /// flet_done:;
    ///     FROGLET_ZONE_LEAVE();
    ///     return result;
    /// }
    /// </code>
    /// </example>
    public bool InstrumentFunctions { get; init; }

    /// <summary>
    /// Hybrid mode (<c>frog build --native --hybrid</c>, Docs/froglet/hybrid.md): the module's JIT program, embedded in
    /// the unit, and the scalar functions with a loop hooked so that the runtime (froglet-hybrid.c) can swap them for
    /// JIT code measured faster. Null by default, and then the unit is the same as without it. Ignored by an
    /// instrumented unit and by a library.
    /// </summary>
    public FletCHybridPlan? Hybrid { get; init; }

    /// <summary>The header a hybrid unit includes (<see cref="Hybrid"/>).</summary>
    public static string HybridHeaderSource { get; } = ReadEmbedded("Froglet.Native.froglet-hybrid.h");

    /// <summary>The hybrid runtime, compiled beside the unit (<see cref="Hybrid"/>).</summary>
    public static string HybridRuntimeSource { get; } = ReadEmbedded("Froglet.Native.froglet-hybrid.c");

    /// <summary>The hybrid runtime's optional LLVM tier (froglet-llvmjit.c), compiled beside it with the LLVM tier.</summary>
    public static string LlvmJitRuntimeSource { get; } = ReadEmbedded("Froglet.Native.froglet-llvmjit.c");

    /// <summary>The header of <see cref="LlvmJitRuntimeSource"/>.</summary>
    public static string LlvmJitHeaderSource { get; } = ReadEmbedded("Froglet.Native.froglet-llvmjit.h");

    /// <summary>The header an instrumented unit includes (<see cref="InstrumentFunctions"/>): Tracy's side of the program.</summary>
    public static string TracyHeaderSource { get; } = ReadEmbedded("Froglet.Native.froglet-tracy.h");

    /// <summary>The line an instrumented unit starts with, before the runtime header.</summary>
    internal const string TracyInclude = "#include \"froglet-tracy.h\"";

    /// <summary>
    /// Where a function is in the Froglet source, for its zone: the file and the line of its declaration when the
    /// source shows it just before the body (its name, then a parenthesis), else of its first instruction. Null for
    /// what the compiler wrote itself (std.trace's measure, whose zone is the measure's own).
    /// </summary>
    private CFunctionEmitter.ZoneSite? ZoneOf(FletFunction function, bool isInitializer)
    {
        if (!InstrumentFunctions || function.Name.StartsWith("__", StringComparison.Ordinal))
            return null;
        // The top-level code is the file itself: its first line.
        if (isInitializer)
            return new CFunctionEmitter.ZoneSite("<top level>", _module.Source.FilePath, 1);
        string display = function.Name;
        if ((uint)function.EntryPoint >= (uint)_module.Instructions.Count)
            return new CFunctionEmitter.ZoneSite(display, _module.Source.FilePath, 0);
        Instruction first = _module.Instructions[function.EntryPoint];
        Text.SourceText source = (uint)first.SourceIndex < (uint)_module.Sources.Count
            ? _module.Sources[first.SourceIndex]
            : _module.Source;
        int offset = Math.Clamp(first.Span.Start, 0, source.Length);
        // The declaration: the nearest "name(" before the body, within the few lines a signature takes.
        string simple = function.Name[(function.Name.LastIndexOf('.') + 1)..];
        int from = Math.Max(0, offset - 2000);
        int found = simple.Length == 0 || offset == from
            ? -1
            : source.ToString().LastIndexOf(simple + "(", offset - 1, offset - from, StringComparison.Ordinal);
        if (found >= 0)
            offset = found;
        return new CFunctionEmitter.ZoneSite(display, source.FilePath, source.GetPosition(offset).Line);
    }

    /// <summary>
    /// The native runtime header, read from the assembly so the emitted C and the shipped
    /// <c>froglet-rt.h</c> cannot drift apart.
    /// </summary>
    /// <remarks>
    /// Strings, maps and slices live in their own file, <c>froglet-rt-text.h</c>, which <c>froglet-rt.h</c>
    /// includes, and the other collections in <c>froglet-rt-collections.h</c>, which it includes in turn; both are
    /// spliced in here, so every consumer still writes one header beside the unit.
    /// </remarks>
    public static string RuntimeHeaderSource { get; } = ReadEmbedded("Froglet.Native.froglet-rt.h").Replace(
        "#include \"froglet-rt-mem.h\"", ReadEmbedded("Froglet.Native.froglet-rt-mem.h"), StringComparison.Ordinal).Replace(
        "#include \"froglet-rt-text.h\"",
        ReadEmbedded("Froglet.Native.froglet-rt-text.h").Replace(
            "#include \"froglet-rt-collections.h\"", ReadEmbedded("Froglet.Native.froglet-rt-collections.h"),
            StringComparison.Ordinal),
        StringComparison.Ordinal).Replace(
        "#include \"froglet-rt-workers.h\"", ReadEmbedded("Froglet.Native.froglet-rt-workers.h"), StringComparison.Ordinal);

    /// <summary>
    /// The native runtime's translation unit. Nearly all of the runtime is <c>static inline</c> in the
    /// header, because a retain should not be a function call; this holds what must exist exactly once.
    /// </summary>
    public static string RuntimeSource { get; } = ReadEmbedded("Froglet.Native.froglet-rt.c");

    private static readonly bool ProfileEmission = Environment.GetEnvironmentVariable("FROGLET_PHASE_TIMES") == "1";

    /// <summary>froglet-rt-mem.h alone: what a world is, which a library's public header partly repeats.</summary>
    internal static string RuntimeMemorySource { get; } = ReadEmbedded("Froglet.Native.froglet-rt-mem.h");

    /// <summary>
    /// A unit definition without the guarded blocks (<c>#ifndef X</c> then <c>#define X</c>, to its <c>#endif</c>) an
    /// earlier definition already wrote. Every page function carries the whole page runtime so that any one of them
    /// brings it; written once per function, the guards made the copies no-ops for the compiler, but Tadpole's unit
    /// held eighteen of them, which the preprocessor still read and FletCUnitSplitter refused (one name, many
    /// definitions), leaving a 19 MB unit to one compiler process.
    /// </summary>
    internal static string WithoutRepeatedGuards(string definition, HashSet<string> guards)
    {
        if (!definition.Contains("#ifndef ", StringComparison.Ordinal))
            return definition;
        string[] lines = definition.Split('\n');
        StringBuilder kept = new(definition.Length);
        for (int index = 0; index < lines.Length; index++)
        {
            string line = lines[index].TrimEnd('\r');
            if (line.StartsWith("#ifndef ", StringComparison.Ordinal) && index + 1 < lines.Length &&
                lines[index + 1].TrimEnd('\r').StartsWith("#define " + line[8..].Trim(), StringComparison.Ordinal) &&
                !guards.Add(line[8..].Trim()))
            {
                // Already written: skip to the #endif that closes this #ifndef.
                int depth = 0;
                for (; index < lines.Length; index++)
                {
                    string inner = lines[index].TrimStart();
                    if (inner.StartsWith("#if", StringComparison.Ordinal))
                        depth++;
                    else if (inner.StartsWith("#endif", StringComparison.Ordinal) && --depth == 0)
                        break;
                }
                continue;
            }
            kept.Append(lines[index]);
            if (index + 1 < lines.Length)
                kept.Append('\n');
        }
        return kept.ToString();
    }

    /// <summary>
    /// The boundary of a library built by <c>frog build --lib</c>: its runtime handle, errors, opaque handles and
    /// UTF-8 strings (<see cref="FletCLibrary"/>). A library's one translation unit includes it.
    /// </summary>
    public static string RuntimeLibrarySource { get; } = ReadEmbedded("Froglet.Native.froglet-rt-lib.h");

    /// <summary>Emits a translation unit for one function and everything it calls.</summary>
    public FletCCompilationResult CompileFunction(string functionName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(functionName);

        int rootFunctionId = -1;
        for (int index = 0; index < _module.Functions.Count; index++)
        {
            if (!string.Equals(_module.Functions[index].Name, functionName, StringComparison.Ordinal))
                continue;
            if (rootFunctionId >= 0)
            {
                return FletCCompilationResult.Unsupported(new FletCFallbackReason(
                    "FLETC1506", $"Froglet function name '{functionName}' is ambiguous."));
            }
            rootFunctionId = index;
        }

        if (rootFunctionId < 0)
        {
            return FletCCompilationResult.Unsupported(new FletCFallbackReason(
                "FLETC1507", $"Froglet function '{functionName}' was not found."));
        }

        return CompileFunction(rootFunctionId);
    }

    /// <summary>
    /// Emits a translation unit for the function with this id and everything it calls. Names are not unique:
    /// every handler of one event is called <c>&lt;event name&gt;</c>, so a host emitting one handler — the
    /// module's <see cref="BytecodeModule.EventHandlers"/> give each one's function id — names it by id.
    /// </summary>
    public FletCCompilationResult CompileFunction(int rootFunctionId)
    {
        if ((uint)rootFunctionId >= (uint)_module.Functions.Count)
        {
            return FletCCompilationResult.Unsupported(new FletCFallbackReason(
                "FLETC1507", $"Froglet function id {rootFunctionId} is outside the module."));
        }

        HashSet<int> reachable = _loweredModule.CollectReachableFunctionIds(rootFunctionId);
        if (RefuseWorkers(reachable, topLevel: false) is { } workers)
            return FletCCompilationResult.Unsupported(workers);
        // Typed map reads: the C backend holds a map's values by type, so `m[k]` is the value type.
        TypedBytecodeLowerer lowerer = new(_loweredModule, _host, typedMaps: true, typedCells: true);
        Dictionary<int, TypedFunction> typedFunctions = [];
        foreach (int functionId in reachable)
        {
            if (!lowerer.TryLower(_module.Functions[functionId], out TypedFunction? typed,
                    out FletIlFallbackReason? reason))
            {
                return FletCCompilationResult.Unsupported(
                    FletCFallbackReason.LoweringRefused(reason!.ToString()) with { FunctionName = reason.FunctionName });
            }
            typedFunctions.Add(functionId, typed!);
        }

        return EmitUnit(typedFunctions, rootFunctionId, program: false);
    }

    /// <summary>
    /// Emits one translation unit for several functions and everything they call: the native tier of a whole module,
    /// which a host that is not .NET (FletVm, Docs/froglet/tiered-loading.md) loads as one library. The first root is
    /// the unit's entry point; every other function has internal linkage, so the code that calls the roots is appended
    /// to the same unit. A root's C name is <see cref="FunctionCName"/>.
    /// </summary>
    internal FletCCompilationResult CompileFunctions(IReadOnlyList<int> rootFunctionIds)
    {
        if (rootFunctionIds.Count == 0)
            return FletCCompilationResult.Unsupported(new FletCFallbackReason("FLETC1507", "No Froglet function to emit."));
        HashSet<int> reachable = [];
        foreach (int rootFunctionId in rootFunctionIds)
        {
            if ((uint)rootFunctionId >= (uint)_module.Functions.Count)
            {
                return FletCCompilationResult.Unsupported(new FletCFallbackReason(
                    "FLETC1507", $"Froglet function id {rootFunctionId} is outside the module."));
            }
            reachable.UnionWith(_loweredModule.CollectReachableFunctionIds(rootFunctionId));
        }
        if (RefuseWorkers(reachable, topLevel: false) is { } workers)
            return FletCCompilationResult.Unsupported(workers);
        TypedBytecodeLowerer lowerer = new(_loweredModule, _host, typedMaps: true, typedCells: true);
        Dictionary<int, TypedFunction> typedFunctions = [];
        foreach (int functionId in reachable.Order())
        {
            if (!lowerer.TryLower(_module.Functions[functionId], out TypedFunction? typed,
                    out FletIlFallbackReason? reason))
            {
                return FletCCompilationResult.Unsupported(
                    FletCFallbackReason.LoweringRefused(reason!.ToString()) with { FunctionName = reason.FunctionName });
            }
            typedFunctions.Add(functionId, typed!);
        }

        return EmitUnit(typedFunctions, rootFunctionIds[0], program: false, entryless: true);
    }

    /// <summary>The C name the unit gives the function with this id.</summary>
    /// <summary>The functions a unit rooted at <paramref name="rootFunctionId"/> holds: the root and all it reaches.</summary>
    internal IReadOnlySet<int> ReachableFunctionIds(int rootFunctionId) =>
        _loweredModule.CollectReachableFunctionIds(rootFunctionId);

    /// <summary>A native function's name as "module.name", or null when the host has none of that id.</summary>
    internal string? NativeFunctionQualifiedName(int id) => NativeFunctionName(id);

    internal string FunctionCName(int functionId) => CTypeNames.FunctionName(_module.Functions[functionId].Name, functionId);

    /// <summary>The event the virtual machine raises with an unhandled failure.</summary>
    internal const string RuntimeErrorEvent = "runtime.error";

    /// <summary>
    /// Emits a whole program: its top-level code as one function the host calls once, every function that
    /// code reaches, and its globals as C variables. With <paramref name="entryFunction"/>, that function and
    /// everything it reaches are emitted too, for a host that calls it once the top-level code has run (as
    /// <c>frog run --native</c> calls <c>main</c>); its C name is <see cref="FletCCompilationResult.EntryFunctionName"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A function alone cannot read a global natively, because the values come from the module's top-level
    /// code, which only the program runs. So the top-level code is lowered first, as the IL tier does it, and
    /// the types it establishes for each global are what every function is lowered against.
    /// </para>
    /// <para>
    /// Each global is a uniform value, null until the program stores into it, exactly as the virtual machine's
    /// global slots are: a function called before a global's initialiser has run reads null natively too, and
    /// fails the same way, instead of reading a zero that the interpreter never had. A read is unboxed to the
    /// type the lowering proved, so a global used as an Int costs a kind check and a load.
    /// </para>
    /// <para>
    /// The unit exports <c>flet_program_global(index)</c> to read a global after the program has run, and
    /// <c>flet_program_release()</c> to drop what the globals hold, so a host or a test can check that no
    /// cell outlives the program.
    /// </para>
    /// </remarks>
    public FletCCompilationResult CompileProgram(string? entryFunction = null)
    {
        int entryFunctionId = -1;
        if (entryFunction is not null)
        {
            for (int index = 0; index < _module.Functions.Count; index++)
            {
                if (!string.Equals(_module.Functions[index].Name, entryFunction, StringComparison.Ordinal))
                    continue;
                if (entryFunctionId >= 0)
                {
                    return FletCCompilationResult.Unsupported(new FletCFallbackReason(
                        "FLETC1506", $"Froglet function name '{entryFunction}' is ambiguous."));
                }
                entryFunctionId = index;
            }
            if (entryFunctionId < 0)
            {
                return FletCCompilationResult.Unsupported(new FletCFallbackReason(
                    "FLETC1507", $"Froglet function '{entryFunction}' was not found."));
            }
        }

        FletCCompilationResult result = CompileWhole(entryFunctionId >= 0 ? [entryFunctionId] : [], library: null);
        return result.IsSuccess && entryFunctionId >= 0
            ? result with { EntryFunctionName = CTypeNames.FunctionName(_module.Functions[entryFunctionId].Name, entryFunctionId) }
            : result;
    }

    /// <summary>
    /// Every refusal of the whole program, function by function, instead of the first: each function of the module
    /// is lowered and emitted, and one that is refused is set aside while the others go on. A function that
    /// only calls a refused one is reported with FLETC1505. For the native coverage census
    /// (Tools/FrogletNativeCoverage --functions); nothing is rendered.
    /// </summary>
    public IReadOnlyList<FletCCensusEntry> CensusProgram()
    {
        _census = [];
        _censusFunctions = [];
        try
        {
            // Every function is a root, not only what the top-level code reaches: a test file's tests, a library's
            // exports and an event's handlers are called from outside.
            FletCCompilationResult result = CompileWhole(Enumerable.Range(0, _module.Functions.Count), library: null);
            if (!result.IsSuccess && _census.Count == 0 && result.FailureReason!.Code != CensusDone)
                return [new FletCCensusEntry(-1, null, result.FailureReason, null)];
            Dictionary<int, FletCFallbackReason> refused = [];
            foreach ((int id, FletCFallbackReason reason) in _census)
                refused.TryAdd(id, reason);
            List<FletCCensusEntry> entries = [];
            // The top-level code (its id is past the module's functions) is the program itself.
            foreach ((int id, FletCFallbackReason reason) in _census.Where(refusal => !_censusFunctions.Contains(refusal.FunctionId)))
                entries.Add(new FletCCensusEntry(-1, null, reason, null));
            foreach (int id in _censusFunctions.Order())
            {
                string name = _module.Functions[id].Name;
                if (refused.TryGetValue(id, out FletCFallbackReason? own))
                {
                    entries.Add(new FletCCensusEntry(id, name, own, null));
                    continue;
                }
                // A function emitted whole with its callees or not at all: the first refused callee blocks it.
                int blocker = _loweredModule.CollectReachableFunctionIds(id).Where(refused.ContainsKey)
                    .Where(callee => callee != id).DefaultIfEmpty(-1).Min();
                entries.Add(new FletCCensusEntry(id, name, null, blocker >= 0 ? blocker : null));
            }
            return entries;
        }
        finally
        {
            _census = null;
            _censusFunctions = null;
        }
    }

    private const string CensusDone = "CENSUS";

    private HashSet<int>? _censusFunctions;

    /// <summary>Set while <see cref="CensusProgram"/> runs: where refusals go instead of ending the compilation.</summary>
    private List<(int FunctionId, FletCFallbackReason Reason)>? _census;

    /// <summary>Set by <see cref="CompileWhole"/> for a program that spawns workers or makes channels.</summary>
    private bool _usesWorkers;

    /// <summary>
    /// frog build --lib: the module as a library unit — its top-level code, which the library runs once when its
    /// runtime is created, every exported function and all they reach — with private linkage throughout, and how
    /// each exported function is called (<see cref="CLibraryUnit.Signatures"/>). The public ABI around it is
    /// <see cref="FletCLibrary"/>'s.
    /// </summary>
    internal FletCCompilationResult CompileLibrary(CLibraryUnit library) =>
        CompileWhole(library.Exported.Order(), library);

    /// <summary>The top-level code, the runtime.error handlers, <paramref name="roots"/>, and all they reach.</summary>
    private FletCCompilationResult CompileWhole(IEnumerable<int> roots, CLibraryUnit? library)
    {
        long profileLowering = System.Diagnostics.Stopwatch.GetTimestamp();
        FletFunction initializer = new("$module", 0, Array.Empty<FletParameterInfo>(), 0, Froglet.Runtime.FletTypeFacts.Void);
        TypedBytecodeLowerer initializerLowerer = new(_loweredModule, _host, typedMaps: true, typedCells: true);
        if (!initializerLowerer.TryLower(initializer, out TypedFunction? typedInitializer,
                out FletIlFallbackReason? initializerFailure))
        {
            return FletCCompilationResult.Unsupported(
                FletCFallbackReason.LoweringRefused(initializerFailure!.ToString()) with { FunctionName = initializerFailure.FunctionName });
        }

        int initializerId = _module.Functions.Count;
        Dictionary<int, TypedFunction> typedFunctions = new() { [initializerId] = typedInitializer! };
        TypedBytecodeLowerer functionLowerer = new(_loweredModule, _host,
            GlobalTypesForFunctions(_module, typedInitializer!.GlobalTypes, _loweredModule.GetExtentEnd(0)), typedMaps: true, typedCells: true);
        // native-objects: the `runtime.error` handlers the virtual machine runs after an unhandled failure,
        // and what they call; the program's entry point dispatches to them (CFunctionEmitter.Closures).
        HashSet<int> programFunctions = _loweredModule.CollectReachableFunctionIds(initializer);
        foreach (Bytecode.FletEventHandler handler in _module.EventHandlers)
        {
            if (handler.EventName == RuntimeErrorEvent && handler.ParameterCount == 1)
                programFunctions.UnionWith(_loweredModule.CollectReachableFunctionIds(handler.FunctionId));
        }
        // frog run --native: the function the command line names is compiled with what it calls; frog build --lib:
        // every exported function.
        foreach (int root in roots)
            programFunctions.UnionWith(_loweredModule.CollectReachableFunctionIds(root));
        _usesWorkers = false;
        if (RefuseWorkers(programFunctions, topLevel: true, allowed: library is null) is { } workers)
            return FletCCompilationResult.Unsupported(workers);
        _censusFunctions?.UnionWith(programFunctions);
        foreach (int functionId in programFunctions)
        {
            if (!functionLowerer.TryLower(_module.Functions[functionId], out TypedFunction? typed,
                    out FletIlFallbackReason? reason))
            {
                if (_census is not null)
                {
                    _census.Add((functionId, FletCFallbackReason.LoweringRefused(reason!.ToString()) with
                    {
                        FunctionName = _module.Functions[functionId].Name
                    }));
                    continue;
                }
                return FletCCompilationResult.Unsupported(
                    FletCFallbackReason.LoweringRefused(reason!.ToString()) with { FunctionName = reason.FunctionName });
            }
            typedFunctions.Add(functionId, typed!);
        }

        if (ProfileEmission)
            Console.Error.WriteLine($"phase C lowering: {System.Diagnostics.Stopwatch.GetElapsedTime(profileLowering).TotalMilliseconds:F0} ms");
        return EmitUnit(typedFunctions, initializerId, program: true, library);
    }

    /// <summary>
    /// A program that starts a worker or makes a channel between workers (std.workers, FROGLET_SPEC.md §10.6) runs
    /// natively as a whole program (<paramref name="allowed"/>): each worker is a thread with a runtime of its own,
    /// built with FROGLET_RT_WORKERS. FLETC1530 refuses it anywhere else — one function, a module's native tier, a
    /// library — since a worker needs the program's entry point to start its runtime.
    /// </summary>
    private FletCFallbackReason? RefuseWorkers(IEnumerable<int> functionIds, bool topLevel, bool allowed = false)
    {
        if (_host is null)
            return null;
        List<(int Start, int End, string Name)> ranges = [.. functionIds.Select(id =>
            (_module.Functions[id].EntryPoint, _loweredModule.Functions[id].EndPoint, _module.Functions[id].Name))];
        if (topLevel)
            ranges.Add((0, _loweredModule.GetExtentEnd(0), "the top-level code"));
        foreach ((int start, int end, string name) in ranges)
        {
            for (int index = start; index < end; index++)
            {
                Instruction instruction = _module.Instructions[index];
                if (instruction.OpCode != OpCode.CallNative ||
                    (uint)instruction.Operand >= (uint)_host.GetFunctionCount() ||
                    _host.GetFunction(instruction.Operand) is not { ModuleName: "std" } native ||
                    native.Name is not (Runtime.FletTypeFacts.Worker or Runtime.FletTypeFacts.WorkerChannel))
                {
                    continue;
                }
                if (allowed)
                {
                    _usesWorkers = true;
                    return null;
                }
                return new FletCFallbackReason("FLETC1530",
                    $"The C backend runs std.workers in a whole program only ({(native.Name == Runtime.FletTypeFacts.Worker
                        ? "Worker.spawn" : "WorkerChannel")} in {name}): a worker's runtime is started by the " +
                    "program's entry point, which a single function, a module's native tier or a library does not " +
                    "have. Build the whole program natively, or run it on the VM (frog run --vm).")
                {
                    FunctionName = name,
                    SourceOffset = instruction.Span.Start,
                    SourceIndex = instruction.SourceIndex
                };
            }
        }
        return null;
    }

    /// <summary>
    /// The global types the functions are lowered against. A global keeps the type the top-level code gave
    /// it only if that code stores into it before anything could read it — before the first call and the
    /// first branch, so on every path. Any other global may still be null when a function reads it, as it is
    /// in the virtual machine, so it is read as a dynamic value: then `late + 1` on a global not yet
    /// initialised fails in the runtime's dynamic arithmetic with the interpreter's own FLET2001, instead of
    /// failing an unbox with a code the interpreter never reports.
    /// </summary>
    /// <remarks>The web build lowers its functions against the same globals (<c>FletWebCompiler</c>).</remarks>
    internal static IlValueType?[] GlobalTypesForFunctions(
        BytecodeModule module, IlValueType?[] established, int initializerEnd)
    {
        IlValueType?[] types = (IlValueType?[])established.Clone();
        HashSet<int> initialisedEarly = [];
        HashSet<int> targets = [];
        for (int index = 0; index < initializerEnd; index++)
        {
            if (module.Instructions[index] is { OpCode: OpCode.Jump or OpCode.JumpIfFalse } jump)
                targets.Add(jump.Operand);
        }
        for (int index = 0; index < initializerEnd; index++)
        {
            Instruction instruction = module.Instructions[index];
            if (targets.Contains(index) ||
                instruction.OpCode is OpCode.Jump or OpCode.JumpIfFalse or OpCode.CallFlet or OpCode.CallValue
                    or OpCode.CallObjectMethod or OpCode.EnterTry)
                break;
            if (instruction.OpCode == OpCode.StoreGlobal)
                initialisedEarly.Add(instruction.Operand);
        }
        for (int global = 0; global < types.Length; global++)
        {
            if (!initialisedEarly.Contains(global))
                types[global] = IlValueType.Dynamic;
        }
        return types;
    }

    private FletCCompilationResult EmitUnit(Dictionary<int, TypedFunction> typedFunctions, int rootFunctionId, bool program,
        CLibraryUnit? library = null, bool entryless = false)
    {
        // Names are resolved before any body is emitted, so a call can be written without knowing yet
        // whether the callee's body will emit; if one fails, the whole unit is refused anyway.
        Dictionary<int, string> names = typedFunctions.ToDictionary(
            entry => entry.Key,
            entry => CTypeNames.FunctionName(entry.Value.Function.Name, entry.Key));

        // native-objects: classes, structs and closures are module-wide facts the functions share. A captured
        // variable's cell is guessed to hold one scalar type; a store of another proves the guess wrong, and
        // the whole unit is emitted again with that cell holding any value. Each round only drops guesses.
        long profileObjects = System.Diagnostics.Stopwatch.GetTimestamp();
        CObjectModel objects = new(_module, _loweredModule, typedFunctions);
        if (ProfileEmission)
            Console.Error.WriteLine($"phase C object model: {System.Diagnostics.Stopwatch.GetElapsedTime(profileObjects).TotalMilliseconds:F0} ms");
        List<string> signatures;
        List<string> definitions;
        HashSet<int> usedRecords;
        SortedSet<int> usedExterns;
        Dictionary<string, CValueModel.ListElement> usedLists;
        HashSet<string> usedSums;
        bool usesFutures;
        // String literals, map definitions and case tables: one definition per name for the whole unit.
        SortedDictionary<string, string> unitDefinitions;
        CValueModel.CheckRegistry checks;
        long profileStart = System.Diagnostics.Stopwatch.GetTimestamp();
        int profileRounds = 0, profileEmitters = 0;
        Dictionary<string, double> profileSlowest = new(StringComparer.Ordinal);
        while (true)
        {
        profileRounds++;
        signatures = [];
        definitions = [];
        usedRecords = [];
        usedExterns = [];
        usedLists = new(StringComparer.Ordinal);
        HashSet<int> recordsOfThisRound = usedRecords;
        checks = new(_module, recordId => recordsOfThisRound.Add(recordId)) { Objects = objects };
        HashSet<(int Function, int Slot)> cellFailures = [];
        usedSums = new(StringComparer.Ordinal);
        usesFutures = false;
        if (library is not null)
            usedSums.UnionWith(library.SumUses);
        unitDefinitions = new(StringComparer.Ordinal);
        // native-objects: one function, or a copy of it specialised on closures its caller knows; a copy's own
        // calls can ask for more copies, so they are emitted from a queue until none is new.
        HashSet<string> specialised = new(StringComparer.Ordinal);
        Queue<(int Callee, SortedDictionary<int, int> Known, string Name)> specialisations = new();
        FletCFallbackReason? EmitOne(int functionId, TypedFunction typed, IReadOnlyDictionary<int, int>? known, string? name)
        {
            // Records carried across labels as join variables are found optimistically: assume every
            // candidate qualifies, emit, drop the pairs some path contradicted, and emit again until none
            // is. Each round only removes pairs, so it ends, and a function rarely needs more than two.
            HashSet<(int Label, int Local)> carried = CFunctionEmitter.CarriedCandidates(_module, typed);
            CFunctionEmitter emitter;
            string? definition;
            while (true)
            {
                profileEmitters++;
                emitter = new CFunctionEmitter(
                    _module, typed, functionId,
                    callee => names.TryGetValue(callee, out string? calleeName) ? calleeName : null,
                    callee => typedFunctions.TryGetValue(callee, out TypedFunction? target)
                        ? target.ParameterTypes
                        : null,
                    checks.TryRegister,
                    carried,
                    callee => typedFunctions.TryGetValue(callee, out TypedFunction? target)
                        ? target.ReturnType
                        : null,
                    // entryless: every function is static and none ends with the entry point's collection;
                    // the caller's own entries do that once per call (FletModuleTier).
                    entryless ? int.MaxValue : rootFunctionId,
                    program,
                    NativeFunctionName,
                    objects)
                {
                    NativeFunction = NativeFunction,
                    HostCalls = HostCalls,
                    KnownParameterClosures = known,
                    Name = name ?? CTypeNames.FunctionName(typed.Function.Name, functionId),
                    Zone = ZoneOf(typed.Function, program && functionId == rootFunctionId),
                    PrivateLinkage = library is not null,
                    WorkersEnabled = _usesWorkers && program && library is null
                };
                if (!emitter.TryEmit(out definition, out FletCFallbackReason? bodyReason))
                    return bodyReason!;
                if (emitter.CarriedFailures.Count == 0)
                    break;
                carried.ExceptWith(emitter.CarriedFailures);
            }

            if (!emitter.TryEmitSignature(out string? signature, out FletCFallbackReason? signatureReason))
                return signatureReason!;
            // frog build --lib: how each exported function is called, for the wrapper the library exports.
            if (library is not null && known is null && library.Exported.Contains(functionId))
            {
                if (emitter.DescribeSignature() is not { } described)
                {
                    return new FletCFallbackReason("FLETC1515",
                        $"The exported function '{typed.Function.Name}' has no C signature a library can wrap.");
                }
                library.Signatures[functionId] = described;
            }

            signatures.Add(signature!);
            definitions.Add(definition!);
            usedRecords.UnionWith(emitter.UsedRecords);
            usedExterns.UnionWith(emitter.UsedExterns);
            usedSums.UnionWith(emitter.UsedSumTypes);
            usesFutures |= emitter.UsesFutures;
            foreach ((string listName, CValueModel.ListElement element) in emitter.UsedLists)
                usedLists[listName] = element;
            foreach ((string definitionName, string text) in emitter.UnitDefinitions)
                unitDefinitions[definitionName] = text;
            cellFailures.UnionWith(emitter.CellFailures);
            foreach ((int Callee, SortedDictionary<int, int> Known, string Name) request in emitter.RequestedSpecialisations)
            {
                if (specialised.Add(request.Name))
                    specialisations.Enqueue(request);
            }
            return null;
        }

        // CensusProgram: the refusals of this round only, after the lowering's.
        List<(int, FletCFallbackReason)> roundRefusals = [];
        foreach ((int functionId, TypedFunction typed) in typedFunctions.OrderBy(entry => entry.Key))
        {
            long profileOne = System.Diagnostics.Stopwatch.GetTimestamp();
            FletCFallbackReason? emitted = EmitOne(functionId, typed, null, null);
            if (ProfileEmission)
            {
                string profileName = typed.Function.Name;
                profileSlowest[profileName] = profileSlowest.GetValueOrDefault(profileName) +
                    System.Diagnostics.Stopwatch.GetElapsedTime(profileOne).TotalMilliseconds;
            }
            if (emitted is { } failure)
            {
                if (_census is null)
                    return FletCCompilationResult.Unsupported(failure);
                roundRefusals.Add((functionId, failure with { FunctionName = failure.FunctionName ?? typed.Function.Name }));
            }
        }
        while (specialisations.Count > 0)
        {
            (int callee, SortedDictionary<int, int> known, string specialisedName) = specialisations.Dequeue();
            if (EmitOne(callee, typedFunctions[callee], known, specialisedName) is { } failure)
            {
                if (_census is null)
                    return FletCCompilationResult.Unsupported(failure);
                roundRefusals.Add((callee, failure with { FunctionName = failure.FunctionName ?? typedFunctions[callee].Function.Name }));
            }
        }
        if (_census is not null && (cellFailures.Count == 0 || !objects.DropCellTypes(cellFailures)))
        {
            _census.AddRange(roundRefusals);
            return FletCCompilationResult.Unsupported(roundRefusals.Count > 0
                ? roundRefusals[0].Item2
                : new FletCFallbackReason(CensusDone, "Every function emitted."));
        }
        if (_census is not null)
            continue;
        if (cellFailures.Count == 0 || !objects.DropCellTypes(cellFailures))
            break;
        }

        if (ProfileEmission)
        {
            Console.Error.WriteLine($"phase C functions: {System.Diagnostics.Stopwatch.GetElapsedTime(profileStart).TotalMilliseconds:F0} ms, " +
                $"{profileRounds} rounds, {profileEmitters} function emissions for {typedFunctions.Count} functions");
            foreach ((string slowName, double slowMs) in profileSlowest.OrderByDescending(pair => pair.Value).Take(12))
                Console.Error.WriteLine($"  {slowMs,8:F0} ms  {slowName}");
            profileStart = System.Diagnostics.Stopwatch.GetTimestamp();
        }
        // Futures: the boxed Result variants the runtime makes a Future's results of (RenderFutureHooks). A program
        // with workers settles always: its entry point returns once every worker it spawned has ended.
        usesFutures |= _usesWorkers && program;
        if (usesFutures && CValueModel.IndexOfEnum(_module, Froglet.Runtime.FletTypeFacts.Result) is int futureResults and >= 0)
            usedSums.Add(CValueModel.VariantTableUse(futureResults));
        // Every function has emitted by now, so the set of records the unit mentions is complete — but a
        // record typed by another one brings that one in, so the closure is taken before anything renders.
        CValueModel.ExpandRecordClosure(_module, usedRecords);
        string? tables;
        while (true)
        {
            if (!CValueModel.TryEmitRecordTables(_module, usedRecords, out tables,
                    out FletCFallbackReason? tableReason, objects))
                return FletCCompilationResult.Unsupported(tableReason!);
            CValueModel.PrepareSumTypes(_module, usedSums, usedRecords, objects);
            // A field typed with a collection of records names that record's value struct through the
            // collection's element definition, so the record needs a table even if nothing else mentions it.
            int known = usedRecords.Count;
            int knownSums = usedSums.Count;
            foreach (CValueModel.CollectionLayout layout in objects.UsedCollections)
            {
                if (layout.Element is { IsRecord: true } element)
                    usedRecords.Add(element.RecordId);
            }
            foreach (CValueModel.ListElement element in objects.CheckedLists)
            {
                if (element.IsRecord)
                    usedRecords.Add(element.RecordId);
            }
            // An enum a check names: the records its variants' payload checks name.
            foreach (int enumId in objects.CheckedEnums.ToList())
            {
                usedSums.Add(CValueModel.VariantTableUse(enumId));
                usedRecords.UnionWith(CValueModel.RecordsOfEnum(_module, enumId, objects));
            }
            if (usedRecords.Count == known && usedSums.Count == knownSums)
                break;
            CValueModel.ExpandRecordClosure(_module, usedRecords);
        }
        // The collections the check tables name: their definitions, declared before the tables that point at them.
        foreach (CValueModel.CollectionLayout layout in objects.UsedCollections)
        {
            if (layout.Element is { } element)
                usedLists[element.DefinitionName] = element;
            foreach ((string definitionName, string text) in CValueModel.RenderCollectionDefinitions(layout))
                unitDefinitions.TryAdd(definitionName, text);
        }
        // native-objects: method tables, class definitions and function values' entries name emitted
        // functions, so they render once every body has; their declarations go first in the unit.
        if (!objects.TryRenderTables(callee => names.TryGetValue(callee, out string? name) ? name : null, checks,
                out string? objectTables, out FletCFallbackReason? objectReason))
            return FletCCompilationResult.Unsupported(objectReason!);
        string objectDeclarations = objects.RenderDeclarations();

        if (!TryRenderExternPrototypes(usedExterns, names.Values, out string? prototypes,
                out FletExternFunction[]? externs, out FletCFallbackReason? externReason))
            return FletCCompilationResult.Unsupported(externReason!);

        string? hybridData = Hybrid is not null && library is null && !InstrumentFunctions
            ? FletCHybridEmitter.Apply(Hybrid, names, signatures, definitions)
            : null;

        StringBuilder source = new();
        source.AppendLine("/* Generated by the Froglet C backend. Do not edit. */");
        if (InstrumentFunctions)
        {
            // Before the runtime header, whose allocations the profiler's header routes through itself.
            source.AppendLine(TracyInclude)
                .Append("#define FROGLET_TRACY_PROGRAM_FILE ").AppendLine(CFunctionEmitter.CStringLiteral(_module.Source.FilePath));
        }
        source.AppendLine("#include \"froglet-rt.h\"");
        if (hybridData is not null)
            source.AppendLine("#include \"froglet-hybrid.h\"");
        source.AppendLine();
        source.Append(objectDeclarations);
        source.Append(CValueModel.RenderCollectionForwardDeclarations(objects.UsedCollections));
        // The typed lists and maps record fields' checks name (List<String>, Map<String, Int>): declared before the
        // tables, defined with the unit's other lists and maps.
        foreach (CValueModel.ListElement element in objects.CheckedLists.OrderBy(element => element.DefinitionName, StringComparer.Ordinal))
        {
            source.Append("static const FrogletListDef ").Append(element.DefinitionName).AppendLine(";");
            usedLists[element.DefinitionName] = element;
        }
        foreach (CValueModel.MapLayout map in objects.CheckedMaps.OrderBy(map => map.DefinitionName, StringComparer.Ordinal))
        {
            source.Append("static const FrogletMapDef ").Append(map.DefinitionName).AppendLine(";");
            unitDefinitions.TryAdd(map.DefinitionName, CValueModel.RenderMapDefinition(map));
        }
        // The enums checks name (a record field of an enum type): their variant tables declared before the tables
        // that point at them, defined with the unit's sum types.
        foreach (int enumId in objects.CheckedEnums)
        {
            source.Append("static const FrogletRecordDef ").Append(CValueModel.VariantTableName(enumId)).Append('[')
                .Append(_module.Enums[enumId].Variants.Count).AppendLine("];");
            usedSums.Add(CValueModel.VariantTableUse(enumId));
        }
        if (tables!.Length > 0)
            source.Append(tables);
        source.Append(checks.Render());
        // Enums and Result as value structs, which signatures and every later definition may name.
        source.Append(CValueModel.RenderSumTypes(_module, usedSums, objects));

        // List element definitions come after the record tables: a list of records names its record's
        // definition and sizes its elements by the record's value struct.
        foreach (CValueModel.ListElement element in usedLists.Values.OrderBy(element => element.DefinitionName, StringComparer.Ordinal))
            source.AppendLine(CValueModel.RenderListDefinition(_module, element with
            {
                Cyclic = element.HoldsReferences && objects.IsCyclicType($"List<{element.ElementType.DisplayName}>")
            }));
        if (usedLists.Count > 0)
            source.AppendLine();
        HashSet<string> guards = new(StringComparer.Ordinal);
        foreach (string definition in unitDefinitions.Values)
            source.AppendLine(WithoutRepeatedGuards(definition, guards));
        if (unitDefinitions.Count > 0)
            source.AppendLine();
        // After the record tables, since a record crossing by value is declared with its value struct.
        source.Append(prototypes);
        if (program)
            source.Append(FutureHooksDeclarations);
        if (program)
            source.Append(RenderGlobals());
        if (hybridData is not null)
            source.Append(hybridData);
        foreach (string signature in signatures)
            source.Append(signature).AppendLine(";");
        source.AppendLine();
        source.Append(objectTables);
        foreach (string definition in definitions)
            source.AppendLine(definition);
        if (program)
            source.Append(RenderGlobalAccess(library is not null));
        if (program)
            source.Append(RenderFutureHooks(usesFutures));

        if (ProfileEmission)
            Console.Error.WriteLine($"phase C assembly: {System.Diagnostics.Stopwatch.GetElapsedTime(profileStart).TotalMilliseconds:F0} ms");
        return FletCCompilationResult.Success(
            InstrumentFunctions ? RestoreGeneratedLines(source.ToString()) : source.ToString(), names[rootFunctionId], externs!)
            with { UsesWorkers = _usesWorkers && program };
    }

    /// <summary>
    /// An instrumented unit maps each Froglet statement's C to its Froglet line (<c>#line</c>); after each function
    /// the generated C is itself again, at its real line in the unit.
    /// </summary>
    private static string RestoreGeneratedLines(string source)
    {
        string[] lines = source.Split('\n');
        for (int index = 0; index < lines.Length; index++)
        {
            if (lines[index].TrimEnd('\r') == CFunctionEmitter.LineResetMarker)
                lines[index] = "#line " + (index + 2).ToString(System.Globalization.CultureInfo.InvariantCulture) + " \"froglet generated C\"";
        }
        return string.Join('\n', lines);
    }

    private const string FutureHooksDeclarations =
        "FROGLET_MAYBE_UNUSED static void flet_futures_start(void);\n" +
        "FROGLET_MAYBE_UNUSED static void flet_futures_settle(FrogletStatus *status);\n\n";

    /// <summary>
    /// The two hooks the entry point calls (CFunctionEmitter.Futures.cs): on entry, the runtime is given the unit's
    /// boxed Result variants, which a Future's results are made of; as a whole program returns, its queue and timers
    /// are run to the end, or dropped when the program failed, as the virtual machine settles only a run that
    /// succeeded. A library's host runs the queue itself. Both are empty in a unit without Futures.
    /// </summary>
    private string RenderFutureHooks(bool usesFutures)
    {
        StringBuilder builder = new();
        int resultId = CValueModel.IndexOfEnum(_module, Froglet.Runtime.FletTypeFacts.Result);
        if (_usesWorkers)
            builder.Append(RenderWorkerProgram());
        builder.AppendLine("FROGLET_MAYBE_UNUSED static void flet_futures_start(void) {");
        if (usesFutures && resultId >= 0)
        {
            IReadOnlyList<FletEnumVariantDefinition> variants = _module.Enums[resultId].Variants;
            int ok = variants.ToList().FindIndex(variant => variant.Name == "Ok");
            int err = variants.ToList().FindIndex(variant => variant.Name == "Err");
            builder.Append("    froglet_futures_bind(").Append(CValueModel.VariantTableUse(resultId)).Append(", ")
                .Append(ok).Append(", ").Append(err).AppendLine(");");
        }
        if (_usesWorkers)
            builder.AppendLine("    froglet_workers_program(&flet_worker_program);");
        builder.AppendLine("}");
        builder.AppendLine();
        builder.AppendLine("FROGLET_MAYBE_UNUSED static void flet_futures_settle(FrogletStatus *status) {");
        if (usesFutures)
        {
            builder.AppendLine("    if (status->code == NULL)");
            builder.AppendLine("        froglet_futures_settle(status);");
            builder.AppendLine("    else");
            builder.AppendLine("        froglet_futures_release();");
        }
        else
        {
            builder.AppendLine("    (void)status;");
        }
        builder.AppendLine("}");
        return builder.ToString();
    }

    /// <summary>
    /// What a worker's thread needs from the program (froglet-rt-workers.h): its start, which binds the Result
    /// variants as the entry point does; the statics it copies in, as the virtual machine copies every shareable
    /// global into a worker; and, as the worker ends, the release of its globals and of its kept Errors.
    /// </summary>
    private string RenderWorkerProgram()
    {
        IReadOnlySet<int> capturedGlobals = TypedBytecodeLowerer.GetCapturedGlobalSlots(_module);
        StringBuilder builder = new();
        builder.AppendLine("static void flet_worker_start(void);");
        builder.AppendLine();
        builder.AppendLine("static void flet_worker_export(FrogletParcel *parcel) {");
        if (_module.GlobalNames.Count == 0)
            builder.AppendLine("    (void)parcel;");
        for (int index = 0; index < _module.GlobalNames.Count; index++)
        {
            builder.Append("    froglet_parcel_put_global(parcel, ").Append(index).Append(", ")
                .Append(capturedGlobals.Contains(index)
                    ? $"froglet_global_cell_value({CTypeNames.GlobalCellName(index)})"
                    : CTypeNames.GlobalName(index))
                .AppendLine(");");
        }
        builder.AppendLine("}");
        builder.AppendLine();
        builder.AppendLine("static void flet_worker_import(int32_t index, FrogletValue value, FrogletStatus *status) {");
        builder.AppendLine("    (void)status;");
        builder.AppendLine("    switch (index) {");
        for (int index = 0; index < _module.GlobalNames.Count; index++)
        {
            builder.Append("        case ").Append(index).Append(": ")
                .Append(capturedGlobals.Contains(index)
                    ? $"froglet_global_cell_assign(&{CTypeNames.GlobalCellName(index)}, value, status)"
                    : $"froglet_assign(&{CTypeNames.GlobalName(index)}, value)")
                .AppendLine("; break;");
        }
        builder.AppendLine("        default: (void)value; break;");
        builder.AppendLine("    }");
        builder.AppendLine("}");
        builder.AppendLine();
        builder.AppendLine("static void flet_worker_release(void) {");
        builder.AppendLine("    flet_program_release();");
        // Twice: the first gives the kept instances back, the second frees the entries the first retired.
        builder.AppendLine("    froglet_error_objects_release();");
        builder.AppendLine("    froglet_error_objects_release();");
        builder.AppendLine("}");
        builder.AppendLine();
        builder.AppendLine("static const FrogletWorkerProgram flet_worker_program = {");
        builder.AppendLine("    flet_worker_start, flet_worker_export, flet_worker_import, flet_worker_release");
        builder.AppendLine("};");
        builder.AppendLine();
        builder.AppendLine("static void flet_worker_start(void) {");
        builder.AppendLine("    flet_futures_start();");
        builder.AppendLine("}");
        builder.AppendLine();
        return builder.ToString();
    }

    /// <summary>
    /// The program's globals: zero-initialised, which for a uniform value is null. With workers each thread has its
    /// own (FROGLET_RT_TLS), and the unit refuses to compile without the runtime built for them.
    /// </summary>
    private string RenderGlobals()
    {
        StringBuilder builder = new();
        string threadLocal = _usesWorkers ? "FROGLET_RT_TLS " : "";
        if (_usesWorkers)
        {
            builder.AppendLine("#ifndef FROGLET_RT_WORKERS");
            builder.AppendLine("#error \"This program runs std.workers: compile it and froglet-rt.c with -DFROGLET_RT_WORKERS.\"");
            builder.AppendLine("#endif");
        }
        builder.AppendLine("/* The program's globals, null until its top-level code stores into them. */");
        for (int index = 0; index < _module.GlobalNames.Count; index++)
        {
            builder.Append("FROGLET_MAYBE_UNUSED static ").Append(threadLocal).Append("FrogletValue ").Append(CTypeNames.GlobalName(index))
                .Append("; /* ").Append(_module.GlobalNames[index].Replace("*/", "* /", StringComparison.Ordinal))
                .AppendLine(" */");
        }
        // A global a closure captures lives in a cell, made the first time anything stores into it or captures
        // it, and given a fresh one by FreshGlobalCell (a top-level loop variable).
        foreach (int captured in TypedBytecodeLowerer.GetCapturedGlobalSlots(_module).Order())
            builder.Append("static ").Append(threadLocal).Append("FrogletCell *").Append(CTypeNames.GlobalCellName(captured)).AppendLine(";");
        builder.AppendLine();
        return builder.ToString();
    }

    private string RenderGlobalAccess(bool privateLinkage = false)
    {
        // frog build --lib: a library exports its wrappers only, so these two are static there.
        string linkage = privateLinkage ? "FROGLET_MAYBE_UNUSED static " : "";
        StringBuilder builder = new();
        builder.AppendLine("/* A global's value once the program has run, by index; borrowed, so not to be released. */");
        builder.Append(linkage).AppendLine("FrogletValue flet_program_global(int32_t index) {");
        builder.AppendLine("    switch (index) {");
        IReadOnlySet<int> capturedGlobals = TypedBytecodeLowerer.GetCapturedGlobalSlots(_module);
        for (int index = 0; index < _module.GlobalNames.Count; index++)
        {
            builder.Append("        case ").Append(index).Append(": return ")
                .Append(capturedGlobals.Contains(index)
                    ? $"froglet_global_cell_value({CTypeNames.GlobalCellName(index)})"
                    : CTypeNames.GlobalName(index))
                .AppendLine(";");
        }
        builder.AppendLine("        default: return froglet_null();");
        builder.AppendLine("    }");
        builder.AppendLine("}");
        builder.AppendLine();
        builder.AppendLine("/* Drops what the globals hold, so that no cell outlives the program. */");
        builder.Append(linkage).AppendLine("void flet_program_release(void) {");
        for (int index = 0; index < _module.GlobalNames.Count; index++)
            builder.Append("    froglet_release(&").Append(CTypeNames.GlobalName(index)).AppendLine(");");
        foreach (int captured in capturedGlobals.Order())
            builder.Append("    froglet_cell_release(&").Append(CTypeNames.GlobalCellName(captured)).AppendLine(");");
        // native-strings-maps: a cell that can be on a cycle and whose count fell without reaching zero waits in
        // the collector's buffer, and one released here may be among them: only a collection frees it.
        builder.AppendLine("    if (froglet_cycle_root_count != 0)");
        builder.AppendLine("        froglet_collect_cycles();");
        builder.AppendLine("}");
        return builder.ToString();
    }

    /// <summary>
    /// The prototype of every extern the unit calls, written as the library's own header would declare it, so
    /// each call is an ordinary C call the compiler checks and the linker resolves. One symbol is one
    /// prototype: the compiler has already refused two declarations that disagree on its signature (FLET1856).
    /// </summary>
    private bool TryRenderExternPrototypes(
        IEnumerable<int> used,
        IEnumerable<string> emittedNames,
        out string? prototypes,
        out FletExternFunction[]? externs,
        out FletCFallbackReason? reason)
    {
        prototypes = null;
        externs = used.Select(id => _module.Externs[id]).ToArray();
        reason = null;
        if (externs.Length == 0)
        {
            prototypes = string.Empty;
            return true;
        }

        HashSet<string> taken = new(emittedNames, StringComparer.Ordinal);
        // The unit's own names for native functions are flet_extern_<symbol>, which no emitted name takes.
        StringBuilder builder = new();
        builder.AppendLine("/* Native functions declared with extern; each call below is a direct C call. */");
        HashSet<string> declared = new(StringComparer.Ordinal);
        foreach (FletExternFunction declaration in externs)
        {
            foreach (string? symbol in (string?[])[declaration.Symbol, declaration.FreeSymbol])
            {
                if (symbol is null)
                    continue;
                if (taken.Contains(symbol) ||
                    symbol.StartsWith("froglet_", StringComparison.Ordinal) ||
                    symbol.StartsWith("FROGLET_", StringComparison.Ordinal))
                {
                    reason = new FletCFallbackReason(
                        "FLETC1509",
                        $"Extern function '{declaration.Name}' binds to '{symbol}', a name this unit or the " +
                        "native runtime already uses; give the declaration an 'as' symbol that does not collide.");
                    return false;
                }
            }
            if (declared.Add(declaration.Symbol))
                builder.Append(RenderPrototype(declaration)).AppendLine(";");
            // The release function's prototype is `void release(void *)`, which an extern binding the same
            // symbol renders identically; the compiler refused any other declaration of it (FLET1856).
            if (declaration.FreeSymbol is { } release && declared.Add(release))
            {
                builder.Append("void ").Append(CTypeNames.ExternName(release)).Append("(void *) FROGLET_EXTERN_SYMBOL(")
                    .Append(release).AppendLine(");");
            }
        }

        if (externs.Any(declaration => declaration.ForeignLanguage is not null))
        {
            builder.AppendLine("/* The generated Kotlin and Swift glue's error channel (FletForeignBindings). */");
            builder.AppendLine("void fletforeign_raise(FrogletStatus *status);");
        }

        prototypes = builder.AppendLine().ToString();
        return true;
    }

    /// <summary>
    /// An extern's C prototype in this unit's terms: a record is its value struct, which has the layout of the
    /// struct the library declares for it, and a list is its element pointer and a <c>size_t</c>.
    /// </summary>
    private static string RenderPrototype(FletExternFunction declaration)
    {
        static string Render(FletExternType type) =>
            type.IsRecord ? CValueModel.RecordValueName(type.RecordId) : type.ToString();

        string parameters = declaration.Parameters.Count == 0
            ? "void"
            : string.Join(", ", declaration.Parameters.Select(Render));
        string result = declaration.ReturnType.IsRecord
            ? CValueModel.RecordValueName(declaration.ReturnType.RecordId)
            : declaration.CReturnTypeName;
        return $"{result} {CTypeNames.ExternName(declaration.Symbol)}({parameters}) " +
            $"FROGLET_EXTERN_SYMBOL({declaration.Symbol})";
    }

    /// <summary>
    /// A native function's name as "module.name", for the emitter to recognise the standard library's own —
    /// <c>str</c> and <c>print</c> — rather than whatever a host registered under the same short name.
    /// </summary>
    private string? NativeFunctionName(int id)
    {
        if (_host is null)
            return null;
        try
        {
            NativeFunctionDescriptor descriptor = _host.GetFunction(id);
            return $"{descriptor.ModuleName}.{descriptor.Name}";
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    /// <summary>The host's descriptor of a native function, for the standard library's tag (§13 globals).</summary>
    private NativeFunctionDescriptor? NativeFunction(int id)
    {
        if (_host is null)
            return null;
        try
        {
            return _host.GetFunction(id);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private static string ReadEmbedded(string resourceName)
    {
        using Stream stream = typeof(FletCCompiler).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException(
                $"'{resourceName}' is missing from the Froglet assembly; the C backend cannot emit without it.");
        using StreamReader reader = new(stream);
        return reader.ReadToEnd();
    }
}

/// <summary>
/// One function of <see cref="FletCCompiler.CensusProgram"/>: native when <paramref name="Refused"/> and
/// <paramref name="BlockedBy"/> are both null, refused in itself, or blocked by the callee it names. An entry with id
/// -1 is a refusal of the whole program (its top-level code, or a worker).
/// </summary>
public sealed record FletCCensusEntry(int FunctionId, string? Name, FletCFallbackReason? Refused, int? BlockedBy);
