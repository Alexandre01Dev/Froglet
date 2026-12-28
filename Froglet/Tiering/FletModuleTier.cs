using System.Globalization;
using System.Text;
using Froglet.Bytecode;
using Froglet.Compilation.C;
using Froglet.Hosting;

namespace Froglet.Tiering;

/// <summary>
/// The native tier of a whole module, for a host that is not .NET: FletVm, the virtual machine written in Froglet
/// (Docs/froglet/tiered-loading.md, "The native tier off .NET"). Every function tiered loading may move natively goes
/// into one shared library with one entry per function, emitted by the C backend as one translation unit and built by
/// an external C compiler. <c>frog tier</c> runs it; FletVm starts that command in the background and loads the result.
/// </summary>
/// <remarks>
/// <para>The library exports (<see cref="AbiVersion"/> 2):</para>
/// <code>
/// typedef int32_t (*FletTierEntry)(const int64_t *ints, const double *floats, int64_t *int_result,
///                                  double *float_result);
/// int32_t flet_tier_abi(void);                  // 2
/// int32_t flet_tier_count(void);
/// const FletTierEntry *flet_tier_entries(void);
/// void flet_tier_release(void);                 // before the library is unloaded
/// </code>
/// <para>
/// Argument k is <c>ints[k]</c> for an Int or a Bool (0 or 1) and <c>floats[k]</c> for a Float. An entry returns 0 with
/// its result written, or 1 when the function failed: the host runs the call again on its own machine, which reports
/// its own error. The function is pure, so the failed attempt changed nothing.
/// </para>
/// <para>
/// A recursive call graph is accepted: the unit then guards the C stack. Each function entry compares the frame
/// address with a floor the library's entry sets (<see cref="StackBytes"/> below its own frame); below it the
/// function fails as above and the machine, whose frames live in a growing array, runs the call. There is no fuel:
/// FletVm moves code only when it runs with no instruction budget.
/// </para>
/// <para>
/// The manifest, <see cref="ManifestFileName"/>, is written last, after the library: a host that finds it finds a
/// complete library. A build that fails writes <see cref="FailureFileName"/> with the reason instead.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// FletModuleTier.Plan plan = FletModuleTier.Prepare(module, host);
/// if (!FletModuleTier.TryBuild(plan, "/tmp/tier", null, out string? failure))
///     Console.Error.WriteLine(failure);
/// </code>
/// </example>
public static class FletModuleTier
{
    /// <summary>The version of the library's exports; the manifest's first line names it.</summary>
    public const int AbiVersion = 2;

    /// <summary>The manifest's name: what the library holds, one line per function.</summary>
    public const string ManifestFileName = "tier.txt";

    /// <summary>Written instead of the manifest when the build fails, with the reason.</summary>
    public const string FailureFileName = "tier.failed";

    /// <summary>How far below an entry's frame recursion may go before the call goes back to the machine.</summary>
    public const int StackBytes = 256 * 1024;

    /// <summary>The library's file name on this platform.</summary>
    public static string LibraryFileName =>
        "tier" + (OperatingSystem.IsWindows() ? ".dll" : OperatingSystem.IsMacOS() ? ".dylib" : ".so");

    /// <summary>One function the library holds, at <paramref name="Index"/> in its entries.</summary>
    public sealed record Entry(int Index, FletTierCandidate Candidate);

    /// <summary>A function that stays on the virtual machine, and why.</summary>
    public sealed record Refusal(int FunctionId, string Name, string Reason);

    /// <summary>What a module's library holds: its entries, the functions refused, and the C to build.</summary>
    /// <remarks>
    /// <see cref="TranslationUnit"/> holds the runtime, private to it, and builds alone. The build prefers
    /// <see cref="LinkedTranslationUnit"/>, the same unit without the runtime's body, linked with the runtime prebuilt
    /// once (<see cref="FletTierRuntime"/>).
    /// </remarks>
    public sealed record Plan(
        IReadOnlyList<Entry> Entries,
        IReadOnlyList<Refusal> Refused,
        string? TranslationUnit,
        IReadOnlyDictionary<string, string> SupportFiles)
    {
        /// <summary>
        /// The unit for the prebuilt runtime: <see cref="TranslationUnit"/> with the runtime's declarations public and
        /// its body left out. Null when the C backend's unit defines something before the runtime header, which the
        /// prebuilt runtime was compiled without.
        /// </summary>
        internal string? LinkedTranslationUnit { get; init; }
    }

    /// <summary>
    /// Written beside the library when the prebuilt runtime could not be used and the unit was built whole: why. The
    /// library is as good; only the build took longer.
    /// </summary>
    public const string PrebuiltFailureFileName = "tier.prebuilt-failed";

    /// <summary>
    /// The library's plan: every top-level function whose arguments and result are Int, Float or Bool (Void too for
    /// the result) and whose body, with all it reaches, touches nothing the machine shares
    /// (<see cref="FletTierEligibility.SharedStateUse"/>) and is accepted by the C backend, emitted as one unit with
    /// the entries appended. Objects, collections, strings and closures made inside live on the library's own heap.
    /// </summary>
    public static Plan Prepare(BytecodeModule module, FletHost host)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(host);
        List<FletTierCandidate> accepted = [];
        List<Refusal> refused = [];
        IReadOnlyList<FletTierCandidate> analysed = FletTierEligibility.Analyze(module);
        FletCCompiler probe = new(module, host);
        for (int id = 0; id < module.Functions.Count; id++)
        {
            FletFunction function = module.Functions[id];
            // Methods, lambdas and the module's glue are not candidates at all: not worth a line each.
            if (function.Name.StartsWith('$') || function.Name.Contains('.', StringComparison.Ordinal))
                continue;
            if (FletTierEligibility.ScalarSignature(function) is not { } signature)
            {
                refused.Add(new Refusal(id, function.Name,
                    "Its arguments and result are not all Int, Float or Bool (or it captures, or takes a ref)."));
                continue;
            }
            if (FletTierEligibility.SharedStateUse(module, probe.ReachableFunctionIds(id),
                    probe.NativeFunctionQualifiedName) is { } use)
            {
                refused.Add(new Refusal(id, function.Name, use));
                continue;
            }
            FletCCompilationResult alone = new FletCCompiler(module, host).CompileFunction(id);
            if (!alone.IsSuccess || alone.EntryPointName is null)
            {
                refused.Add(new Refusal(id, function.Name,
                    alone.FailureReason?.ToString() ?? "The C backend declined the function."));
                continue;
            }
            if (alone.Externs.Count != 0)
            {
                refused.Add(new Refusal(id, function.Name, "The function's unit calls extern functions."));
                continue;
            }
            accepted.Add(analysed[id] with
            {
                Parameters = signature.Parameters,
                Return = signature.Return,
                AllowsGuardedNative = true
            });
        }

        Dictionary<string, string> support = new(StringComparer.Ordinal)
        {
            ["froglet-rt.h"] = FletCCompiler.RuntimeHeaderSource,
            ["froglet-rt.c"] = FletCCompiler.RuntimeSource
        };
        if (accepted.Count == 0)
            return new Plan([], refused, null, support);

        FletCCompiler compiler = new(module, host);
        FletCCompilationResult unit = compiler.CompileFunctions(accepted.Select(candidate => candidate.FunctionId).ToList());
        if (!unit.IsSuccess || unit.Source is null)
        {
            string reason = "Together, the functions' unit was refused: " +
                (unit.FailureReason?.ToString() ?? "the C backend declined it.");
            refused.AddRange(accepted.Select(candidate => new Refusal(candidate.FunctionId, candidate.Name, reason)));
            return new Plan([], refused, null, support);
        }

        List<Entry> entries = accepted.Select((candidate, index) => new Entry(index, candidate)).ToList();
        // Every unit guards the C stack: a body that reaches a method or a closure may recurse through it unseen.
        string? translationUnit = BuildTranslationUnit(unit.Source, entries, compiler.FunctionCName, guardStack: true);
        if (translationUnit is null)
        {
            refused.AddRange(accepted.Select(candidate => new Refusal(candidate.FunctionId, candidate.Name,
                "The C backend's unit does not include froglet-rt.h where the stack guard goes.")));
            return new Plan([], refused, null, support);
        }
        return new Plan(entries, refused, translationUnit, support)
        {
            LinkedTranslationUnit = BuildTranslationUnit(unit.Source, entries, compiler.FunctionCName, guardStack: true,
                linkedRuntime: true)
        };
    }

    /// <summary>
    /// The manifest: <c>fletvm-tier 2</c>, then <c>entry &lt;index&gt; &lt;function id&gt; &lt;kinds&gt;
    /// &lt;name&gt;</c> per entry and <c>refused &lt;function id&gt; &lt;name&gt;: &lt;reason&gt;</c> per refusal.
    /// Kinds are one letter per parameter, <c>&gt;</c>, and one for the result: <c>I</c> Int, <c>F</c> Float,
    /// <c>B</c> Bool, <c>V</c> no value.
    /// </summary>
    public static string RenderManifest(Plan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        StringBuilder text = new();
        text.Append("fletvm-tier ").Append(AbiVersion.ToString(CultureInfo.InvariantCulture)).Append('\n');
        foreach (Entry entry in plan.Entries)
        {
            text.Append("entry ").Append(entry.Index.ToString(CultureInfo.InvariantCulture)).Append(' ')
                .Append(entry.Candidate.FunctionId.ToString(CultureInfo.InvariantCulture)).Append(' ')
                .Append(Kinds(entry.Candidate)).Append(' ').Append(entry.Candidate.Name).Append('\n');
        }
        foreach (Refusal refusal in plan.Refused)
        {
            text.Append("refused ").Append(refusal.FunctionId.ToString(CultureInfo.InvariantCulture)).Append(' ')
                .Append(refusal.Name).Append(": ").Append(OneLine(refusal.Reason)).Append('\n');
        }
        return text.ToString();
    }

    /// <summary>
    /// Builds the plan's library into <paramref name="directory"/>, then writes the manifest; on failure writes
    /// <see cref="FailureFileName"/> and returns false. A plan with no entry writes the manifest alone.
    /// </summary>
    /// <remarks>
    /// The library links in the runtime prebuilt once per compiler (<see cref="FletTierRuntime"/>, under
    /// <c>$FROG_HOME/cache/tier-runtime</c>) rather than compiling it again; <c>FROGLET_TIER_PREBUILT=0</c> builds the
    /// unit whole, the runtime private to it.
    /// </remarks>
    public static bool TryBuild(Plan plan, string directory, string? compilerPreference, out string? failure) =>
        TryBuild(plan, directory, compilerPreference, FletTierRuntime.DefaultDirectory(), out failure);

    /// <summary>
    /// <see cref="TryBuild(Plan, string, string?, out string?)"/> with the prebuilt runtime's cache in
    /// <paramref name="runtimeCache"/>, or none: null builds the unit whole.
    /// </summary>
    internal static bool TryBuild(Plan plan, string directory, string? compilerPreference, string? runtimeCache,
        out string? failure)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        failure = null;
        Directory.CreateDirectory(directory);
        string manifest = Path.Combine(directory, ManifestFileName);
        string failed = Path.Combine(directory, FailureFileName);
        FletNativeTier.TryDelete(failed);

        if (plan.TranslationUnit is not null && !TryCompile(plan, directory, compilerPreference, runtimeCache, out failure))
        {
            WriteAtomically(failed, (failure ?? "The library was not built.") + "\n");
            return false;
        }
        WriteAtomically(manifest, RenderManifest(plan));
        return true;
    }

    private static bool TryCompile(Plan plan, string directory, string? compilerPreference, string? runtimeCache,
        out string? failure)
    {
        failure = null;
        string? compiler = FletNativeTier.FindCompiler(compilerPreference, out string version);
        if (compiler is null)
        {
            failure = "No C compiler was found (FROGLET_CC, CC, clang, gcc, cc).";
            return false;
        }
        foreach ((string name, string text) in plan.SupportFiles)
            File.WriteAllText(Path.Combine(directory, name), text);
        string unit = Path.Combine(directory, "tier.c");
        string prebuiltFailed = Path.Combine(directory, PrebuiltFailureFileName);
        FletNativeTier.TryDelete(prebuiltFailed);

        // The prebuilt runtime is compiled with these, and the precompiled header must be: -shared only links.
        // clang for MSVC refuses -fPIC; a DLL needs none.
        string[] compileFlags =
            ["-std=c11", "-O2", "-fvisibility=hidden", .. OperatingSystem.IsWindows() ? [] : (string[])["-fPIC"]];
        // MinGW links its runtime in, as frog build --lib does.
        string[] linkFlags =
            ["-shared", .. OperatingSystem.IsWindows() && FletNativeTier.IsMinGw(compiler) ? (string[])["-static"] : []];

        if (runtimeCache is not null && plan.LinkedTranslationUnit is not null)
        {
            FletTierRuntime.Prebuilt? runtime =
                FletTierRuntime.Get(runtimeCache, compiler, version, compileFlags, out string? why);
            if (runtime is not null)
            {
                File.WriteAllText(unit, plan.LinkedTranslationUnit);
                if (runtime.PrecompiledHeader is { } header &&
                    TryLink(compiler, [.. compileFlags, .. linkFlags, "-include-pch", header], directory, unit,
                        runtime.Object, out why))
                    return true;
                if (TryLink(compiler, [.. compileFlags, .. linkFlags], directory, unit, runtime.Object, out string? plain))
                {
                    // Only the precompiled header was refused (a header it was made from changed): made again next time.
                    if (runtime.PrecompiledHeader is not null)
                        FletTierRuntime.Forget(runtime.PrecompiledHeader);
                    return true;
                }
                why = plain;
            }
            // The whole unit, as before; the reason stays beside it for whoever wonders why this build was slower.
            TryWriteText(prebuiltFailed, (why ?? "The prebuilt runtime was not used.") + "\n");
        }
        File.WriteAllText(unit, plan.TranslationUnit);
        return TryLink(compiler, [.. compileFlags, .. linkFlags], directory, unit, null, out failure);
    }

    /// <summary>
    /// Compiles <paramref name="unit"/> (and links <paramref name="runtimeObject"/> in) into the library, under a name
    /// of its own first and then in place.
    /// </summary>
    private static bool TryLink(string compiler, string[] flags, string directory, string unit, string? runtimeObject,
        out string? failure)
    {
        failure = null;
        string extension = Path.GetExtension(LibraryFileName);
        string library = Path.Combine(directory, LibraryFileName);
        string partial = Path.Combine(directory, $"tier-{Environment.ProcessId}-{Guid.NewGuid():N}{extension}");
        (int exitCode, string output, string error) = FletNativeTier.Run(compiler,
            [
                .. flags, "-I", directory, unit, .. runtimeObject is null ? [] : (string[])[runtimeObject],
                "-o", partial, .. OperatingSystem.IsWindows() ? [] : (string[])["-lm"]
            ],
            directory);
        // The linker's import library and exports file of the DLL: nothing links against the tier.
        FletNativeTier.TryDelete(Path.ChangeExtension(partial, ".lib"));
        FletNativeTier.TryDelete(Path.ChangeExtension(partial, ".exp"));
        if (exitCode != 0 || !File.Exists(partial))
        {
            failure = $"The C compiler rejected the tier's unit ({Path.GetFileName(compiler)}, exit code " +
                $"{exitCode.ToString(CultureInfo.InvariantCulture)}): {(error + output).Trim()}" +
                (FletMsvcEnvironment.HintFor(error + output) is { } hint ? Environment.NewLine + hint : "");
            FletNativeTier.TryDelete(partial);
            return false;
        }
        try
        {
            File.Move(partial, library, overwrite: true);
        }
        catch (IOException exception)
        {
            // A library already loaded by a host cannot be replaced on Windows: the bytes are the same.
            FletNativeTier.TryDelete(partial);
            if (!File.Exists(library))
            {
                failure = $"The library could not be put in place: {exception.Message}";
                return false;
            }
        }
        catch (UnauthorizedAccessException) when (File.Exists(library))
        {
            FletNativeTier.TryDelete(partial);
        }
        return true;
    }

    /// <summary>
    /// The library's one translation unit: CCMEL private to it, the C backend's unit (with the stack guard after its
    /// runtime header when a function recurses), one entry per function, the exports, CCMEL's body. Null when the
    /// unit has no runtime header include to put the guard after.
    /// </summary>
    /// <param name="unit">C backend source.</param>
    /// <param name="entries">Functions to expose to the runtime.</param>
    /// <param name="cName">Maps function IDs to C names.</param>
    /// <param name="guardStack">Enables stack guards.</param>
    /// <param name="linkedRuntime">
    /// The unit for the prebuilt runtime (<see cref="FletTierRuntime"/>) instead: CCMEL's declarations public and its
    /// body left out, to be linked in. It starts with <see cref="FletTierRuntime.Prefix"/>, what the precompiled header
    /// holds; null when the C backend's unit has a directive of its own before the runtime header, which the prebuilt
    /// runtime would not have seen.
    /// </param>
    internal static string? BuildTranslationUnit(
        string unit, IReadOnlyList<Entry> entries, Func<int, string> cName, bool guardStack, bool linkedRuntime = false)
    {
        const string RuntimeInclude = "#include \"froglet-rt.h\"";
        int include = unit.IndexOf(RuntimeInclude, StringComparison.Ordinal);
        if (include < 0)
            return null;
        int afterInclude = include + RuntimeInclude.Length;
        if (linkedRuntime && unit.AsSpan(0, include).Contains('#'))
            return null;

        StringBuilder c = new();
        c.AppendLine("/* FletVm's native tier for one module (Froglet/Tiering/FletModuleTier.cs). Generated. */");
        if (!linkedRuntime)
            c.AppendLine("#define FROGLET_RT_PRIVATE 1");
        c.AppendLine("#define FROGLET_STANDALONE 1");
        c.Append(unit, 0, afterInclude).AppendLine();
        if (guardStack)
        {
            c.AppendLine("/* The stack guard: a function entry below the floor fails, and FletVm runs the call on its own stack. */");
            c.AppendLine("static char *flet_tier_stack_floor;");
            c.AppendLine("static bool flet_tier_stack_out(FrogletStatus *status) {");
            c.AppendLine("    froglet_fail(status, \"FLET2003\", \"The native tier ran out of stack.\");");
            c.AppendLine("    return true;");
            c.AppendLine("}");
            // Entries charge 1, back edges the length of their loop (2 or more): only entries are guarded.
            c.AppendLine("#undef FROGLET_FUEL_SPENT");
            c.AppendLine("#define FROGLET_FUEL_SPENT(COST) ((COST) == 1 && " +
                "FROGLET_UNLIKELY((char *)__builtin_frame_address(0) < flet_tier_stack_floor))");
            c.AppendLine("#define froglet_fuel_out(status) flet_tier_stack_out(status)");
        }
        c.Append(unit, afterInclude, unit.Length - afterInclude).AppendLine();

        c.AppendLine("/* ───── The entries (FletModuleTier.cs, ABI 2). ───── */");
        c.AppendLine("#if defined(_WIN32)");
        c.AppendLine("#define FLET_TIER_EXPORT __declspec(dllexport)");
        c.AppendLine("#else");
        c.AppendLine("#define FLET_TIER_EXPORT __attribute__((visibility(\"default\")))");
        c.AppendLine("#endif");
        c.AppendLine("typedef int32_t (*FletTierEntry)(const int64_t *ints, const double *floats, int64_t *int_result,");
        c.AppendLine("                                 double *float_result);");
        foreach (Entry entry in entries)
        {
            FletTierCandidate candidate = entry.Candidate;
            c.Append("static int32_t flet_tier_entry_").Append(entry.Index.ToString(CultureInfo.InvariantCulture))
                .AppendLine("(const int64_t *ints, const double *floats, int64_t *int_result, double *float_result) {");
            c.AppendLine("    FrogletStatus status = FROGLET_OK;");
            c.AppendLine("    (void)ints;");
            c.AppendLine("    (void)floats;");
            c.AppendLine("    (void)int_result;");
            c.AppendLine("    (void)float_result;");
            if (guardStack)
            {
                c.Append("    flet_tier_stack_floor = (char *)__builtin_frame_address(0) - ")
                    .Append(StackBytes.ToString(CultureInfo.InvariantCulture)).AppendLine(";");
            }
            StringBuilder call = new();
            call.Append(cName(candidate.FunctionId)).Append('(');
            for (int index = 0; index < candidate.Parameters.Count; index++)
            {
                string slot = index.ToString(CultureInfo.InvariantCulture);
                call.Append(candidate.Parameters[index] switch
                {
                    FletTierValueKind.Int => $"ints[{slot}]",
                    FletTierValueKind.Float => $"floats[{slot}]",
                    FletTierValueKind.Bool => $"(ints[{slot}] != 0)",
                    _ => throw new InvalidOperationException("Only Int, Float and Bool cross FletVm's native tier.")
                }).Append(", ");
            }
            call.Append("&status)");
            c.Append(candidate.Return switch
            {
                FletTierValueKind.Void => "    ",
                FletTierValueKind.Int => "    int64_t value = ",
                FletTierValueKind.Float => "    double value = ",
                FletTierValueKind.Bool => "    bool value = ",
                _ => throw new InvalidOperationException("Only Int, Float, Bool and Void cross FletVm's native tier.")
            }).Append(call).AppendLine(";");
            // What the C backend's entry point does when it returns, once per call here: the unit is entryless.
            c.AppendLine("    if (froglet_error_objects != NULL) froglet_error_objects_release();");
            c.AppendLine("    if (froglet_cycle_root_count != 0) froglet_gc_at_return();");
            c.AppendLine("    froglet_world_safe_point();");
            c.AppendLine("    if (status.code != NULL)");
            c.AppendLine("        return 1;");
            c.AppendLine(candidate.Return switch
            {
                FletTierValueKind.Void => "    *int_result = 0;",
                FletTierValueKind.Float => "    *float_result = value;",
                FletTierValueKind.Bool => "    *int_result = value ? 1 : 0;",
                _ => "    *int_result = value;"
            });
            c.AppendLine("    return 0;");
            c.AppendLine("}");
        }
        c.AppendLine("static const FletTierEntry flet_tier_table[] = {");
        foreach (Entry entry in entries)
            c.Append("    flet_tier_entry_").Append(entry.Index.ToString(CultureInfo.InvariantCulture)).AppendLine(",");
        c.AppendLine("};");
        c.Append("FLET_TIER_EXPORT int32_t flet_tier_abi(void) { return ")
            .Append(AbiVersion.ToString(CultureInfo.InvariantCulture)).AppendLine("; }");
        c.Append("FLET_TIER_EXPORT int32_t flet_tier_count(void) { return ")
            .Append(entries.Count.ToString(CultureInfo.InvariantCulture)).AppendLine("; }");
        c.AppendLine("FLET_TIER_EXPORT const FletTierEntry *flet_tier_entries(void) { return flet_tier_table; }");
        c.AppendLine("/* Called before the library is unloaded: the world closes, its collector runs, its memory goes back. */");
        c.AppendLine("FLET_TIER_EXPORT void flet_tier_release(void) {");
        c.AppendLine("    froglet_world_close(froglet_world_current(), NULL, NULL);");
        c.AppendLine("}");
        c.AppendLine();
        if (linkedRuntime)
            return c.ToString();
        if (guardStack)
            c.AppendLine("#undef froglet_fuel_out"); // the runtime defines the real one
        c.AppendLine("#include \"froglet-rt.c\"");
        return c.ToString();
    }

    private static void TryWriteText(string path, string text)
    {
        try
        {
            File.WriteAllText(path, text);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A note only.
        }
    }

    private static string Kinds(FletTierCandidate candidate)
    {
        StringBuilder kinds = new();
        foreach (FletTierValueKind kind in candidate.Parameters)
            kinds.Append(Letter(kind));
        return kinds.Append('>').Append(Letter(candidate.Return)).ToString();
    }

    private static char Letter(FletTierValueKind kind) => kind switch
    {
        FletTierValueKind.Int => 'I',
        FletTierValueKind.Float => 'F',
        FletTierValueKind.Bool => 'B',
        FletTierValueKind.Void => 'V',
        _ => throw new InvalidOperationException("Only Int, Float, Bool and Void cross FletVm's native tier.")
    };

    private static string OneLine(string text) => text.ReplaceLineEndings(" ").Trim();

    /// <summary>Writes under a name of its own, then moves into place: a file that exists is a file that is complete.</summary>
    private static void WriteAtomically(string path, string text)
    {
        string partial = path + $".{Environment.ProcessId}-{Guid.NewGuid():N}.partial";
        File.WriteAllText(partial, text, new UTF8Encoding(false));
        File.Move(partial, path, overwrite: true);
    }
}
