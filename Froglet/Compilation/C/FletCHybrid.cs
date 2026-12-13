using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Froglet.Bytecode;
using Froglet.Bytecode.Serialization;
using Froglet.Hosting;

namespace Froglet.Compilation.C;

/// <summary>One function of a module's JIT program (Tools/FletVm/Host/HybridExport.flet).</summary>
/// <param name="Id">Its bytecode function id, which is also its id in the JIT program.</param>
/// <param name="Name">Its Froglet name.</param>
/// <param name="Scalar">Whether its parameters and result are Ints, Floats and Bools only.</param>
/// <param name="Loop">Whether its code jumps backwards.</param>
public sealed record FletCHybridFunction(int Id, string Name, bool Scalar, bool Loop);

/// <summary>
/// What a native build in hybrid mode embeds (Docs/froglet/hybrid.md): the module's JIT program, as FletVm's
/// HybridExport.flet wrote it, and the functions it holds.
/// </summary>
/// <param name="Program">The program fletvm_jit_compile takes.</param>
/// <param name="Floats">Its Float constants.</param>
/// <param name="RecordWidth">The Ints of one record.</param>
/// <param name="Functions">The functions it holds.</param>
public sealed record FletCHybridPlan(
    IReadOnlyList<long> Program, IReadOnlyList<double> Floats, int RecordWidth, IReadOnlyList<FletCHybridFunction> Functions)
{
    /// <summary>
    /// Functions a profile of an earlier run (<c>FROGLET_HYBRID_PROFILE</c>) saw stay on their C: they are not
    /// hooked, so they do not even pay the counter.
    /// </summary>
    public IReadOnlySet<string> StayNative { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>Decisions for this exact module. Overloads may have different costs.</summary>
    public IReadOnlySet<int> StayNativeIds { get; init; } = new HashSet<int>();

    /// <summary>
    /// The optional LLVM tier (Docs/froglet/hybrid.md, "The LLVM tier"): per bytecode function id, FletLlvm's IR of it
    /// (Tools/FletLlvm, function mode), which the runtime compiles with LLVM in the background. Empty without the tier.
    /// </summary>
    public IReadOnlyDictionary<int, string> LlvmIr { get; init; } = new Dictionary<int, string>();

    /// <summary>
    /// The LLVM build (<c>frog run --native --llvm</c>, Docs/froglet/hybrid.md, "LLVM builds"): per bytecode function
    /// id, the symbol FletLlvm's library mode gave it. Each such function's C body becomes a call of that symbol, and
    /// the module (<see cref="LlvmLibrary"/>) is compiled and linked with the program. Empty without it.
    /// </summary>
    public IReadOnlyDictionary<int, string> LlvmAot { get; init; } = new Dictionary<int, string>();

    /// <summary>FletLlvm's library-mode module that defines the symbols of <see cref="LlvmAot"/>.</summary>
    public string? LlvmLibrary { get; init; }

    /// <summary>A plan with no JIT program: for an LLVM build without hybrid mode.</summary>
    public static FletCHybridPlan Empty { get; } = new([0, 0, 0], [], 8, []);

    /// <summary>
    /// FletLlvm's library mode on <paramref name="module"/>: the module text and, per function it compiled that has a
    /// loop, its symbol. A function without one keeps its C: called from C, it would cost a call clang cannot inline
    /// (without LTO), and called from FletLlvm's code, the library's own copy is inlined there anyway.
    /// Throws <see cref="InvalidOperationException"/> with the reason.
    /// </summary>
    public static (string Library, IReadOnlyDictionary<int, string> Symbols) ExportLlvmLibrary(BytecodeModule module,
        FletHost host, string fletllvm)
    {
        string text = RunFletLlvm(module, host, fletllvm, "library");
        Dictionary<int, string> symbols = [];
        foreach (string line in text.Replace("\r", "", StringComparison.Ordinal).Split('\n'))
        {
            Match match = AotLine.Match(line);
            if (!match.Success)
                continue;
            int id = int.Parse(match.Groups["id"].Value, CultureInfo.InvariantCulture);
            if (HasLoop(module, id))
                symbols[id] = match.Groups["symbol"].Value;
        }
        return (text, symbols);
    }

    /// <summary>Whether function <paramref name="id"/>'s code jumps backwards (up to the next function's entry).</summary>
    public static bool HasLoop(BytecodeModule module, int id)
    {
        if (id < 0 || id >= module.Functions.Count)
            return false;
        int start = module.Functions[id].EntryPoint;
        int end = module.Instructions.Count;
        foreach (FletFunction other in module.Functions)
        {
            if (other.EntryPoint > start && other.EntryPoint < end)
                end = other.EntryPoint;
        }
        for (int index = start; index < end; index++)
        {
            Instruction instruction = module.Instructions[index];
            if (instruction.OpCode is OpCode.Jump or OpCode.JumpIfFalse && instruction.Operand <= index)
                return true;
        }
        return false;
    }

    private static readonly Regex AotLine = new(@"^; fletllvm-aot id=(?<id>\d+) symbol=(?<symbol>\w+)$", RegexOptions.CultureInvariant);

    /// <summary>
    /// FletLlvm's IR of every function of <paramref name="module"/> it compiles in function mode, written by the
    /// FletLlvm binary <paramref name="fletllvm"/> (<c>frog run --native Tools/FletLlvm/main.flet</c> builds one).
    /// Throws <see cref="InvalidOperationException"/> with the reason.
    /// </summary>
    public static IReadOnlyDictionary<int, string> ExportLlvm(BytecodeModule module, FletHost host, string fletllvm) =>
        ParseLlvmFunctions(RunFletLlvm(module, host, fletllvm, "functions"));

    private static string RunFletLlvm(BytecodeModule module, FletHost host, string fletllvm, string mode)
    {
        if (!File.Exists(fletllvm))
            throw new InvalidOperationException($"there is no FletLlvm binary at {fletllvm}");
        string work = Directory.CreateTempSubdirectory("froglet-hybrid-llvm").FullName;
        try
        {
            string bytecode = Path.Combine(work, "module.fletbc");
            string exported = Path.Combine(work, "module.ll");
            File.WriteAllBytes(bytecode, FletBytecodeFile.Write(module, host, new FletBytecodeWriteOptions()));
            ProcessStartInfo info = new(fletllvm)
            {
                WorkingDirectory = work,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            info.Environment["FLETLLVM_FILE"] = bytecode;
            info.Environment["FLETLLVM_OUT"] = exported;
            info.Environment["FLETLLVM_MODE"] = mode;
            using Process process = Process.Start(info) ?? throw new InvalidOperationException("FletLlvm did not start");
            Task<string> errors = process.StandardError.ReadToEndAsync();
            string output = process.StandardOutput.ReadToEnd();
            if (!process.WaitForExit(120_000))
            {
                process.Kill(entireProcessTree: true);
                throw new InvalidOperationException("FletLlvm took more than two minutes to write the IR");
            }
            if (process.ExitCode != 0 || !File.Exists(exported))
                throw new InvalidOperationException($"FletLlvm could not write the IR (exit {process.ExitCode}): {(output + errors.Result).Trim()}");
            return File.ReadAllText(exported);
        }
        catch (Exception exception) when (exception is IOException or FletBytecodeFormatException
            or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
        {
            throw new InvalidOperationException(exception.Message, exception);
        }
        finally
        {
            try
            {
                Directory.Delete(work, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    /// <summary>
    /// The sections of FletLlvm's function mode: each <c>; fletllvm-function id=K root=...</c> line, up to its
    /// <c>; fletllvm-end</c>, is the whole module of function K (the header line included: the runtime reads the root
    /// from it). Refused functions (<c>; fletllvm-refused</c>) have none.
    /// </summary>
    public static IReadOnlyDictionary<int, string> ParseLlvmFunctions(string text)
    {
        Dictionary<int, string> sections = [];
        string[] lines = text.Replace("\r", "", StringComparison.Ordinal).Split('\n');
        for (int at = 0; at < lines.Length; at++)
        {
            const string header = "; fletllvm-function id=";
            if (!lines[at].StartsWith(header, StringComparison.Ordinal))
                continue;
            string rest = lines[at][header.Length..];
            int space = rest.IndexOf(' ', StringComparison.Ordinal);
            if (space <= 0 || !int.TryParse(rest[..space], NumberStyles.None, CultureInfo.InvariantCulture, out int id))
                continue;
            StringBuilder section = new();
            int end = at;
            for (; end < lines.Length && lines[end] != "; fletllvm-end"; end++)
                section.Append(lines[end]).Append('\n');
            if (end < lines.Length)
                sections[id] = section.ToString();
            at = end;
        }
        return sections;
    }

    /// <summary>
    /// The JIT program of <paramref name="module"/>, written by the FletVm binary <paramref name="fletvm"/>
    /// (FLETVM_JIT_EXPORT, Tools/FletVm/Host/HybridExport.flet): FletVm computes it because the JIT's front end
    /// (TierFlow, JitTier's flattening) is Froglet code. Throws <see cref="InvalidOperationException"/> with the reason.
    /// </summary>
    public static FletCHybridPlan Export(BytecodeModule module, FletHost host, string fletvm)
    {
        if (!File.Exists(fletvm))
            throw new InvalidOperationException($"there is no FletVm binary at {fletvm}");
        string work = Directory.CreateTempSubdirectory("froglet-hybrid").FullName;
        try
        {
            string bytecode = Path.Combine(work, "module.fletbc");
            string exported = Path.Combine(work, "module.jit");
            File.WriteAllBytes(bytecode, FletBytecodeFile.Write(module, host, new FletBytecodeWriteOptions()));
            ProcessStartInfo info = new(fletvm)
            {
                WorkingDirectory = work,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            info.Environment["FLETVM_FILE"] = bytecode;
            info.Environment["FLETVM_JIT_EXPORT"] = exported;
            using Process process = Process.Start(info) ?? throw new InvalidOperationException("FletVm did not start");
            Task<string> errors = process.StandardError.ReadToEndAsync();
            string output = process.StandardOutput.ReadToEnd();
            if (!process.WaitForExit(120_000))
            {
                process.Kill(entireProcessTree: true);
                throw new InvalidOperationException("FletVm took more than two minutes to write the JIT program");
            }
            if (process.ExitCode != 0 || !File.Exists(exported))
                throw new InvalidOperationException($"FletVm could not write the JIT program (exit {process.ExitCode}): {(output + errors.Result).Trim()}");
            return Parse(File.ReadAllText(exported));
        }
        catch (Exception exception) when (exception is IOException or FormatException or FletBytecodeFormatException
            or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
        {
            throw new InvalidOperationException(exception.Message, exception);
        }
        finally
        {
            try
            {
                Directory.Delete(work, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    /// <summary>The folder of FletVm's fletvm_jit.c: FROGLET_HYBRID_JIT_DIR, else found above <paramref name="start"/>.</summary>
    public static string? JitDirectory(string start)
    {
        string? configured = Environment.GetEnvironmentVariable("FROGLET_HYBRID_JIT_DIR");
        if (!string.IsNullOrEmpty(configured))
            return File.Exists(Path.Combine(configured, "fletvm_jit.c")) ? configured : null;
        for (DirectoryInfo? folder = new(start); folder is not null; folder = folder.Parent)
        {
            string candidate = Path.Combine(folder.FullName, "Tools", "FletVm", "Host", "native");
            if (File.Exists(Path.Combine(candidate, "fletvm_jit.c")))
                return candidate;
        }
        return null;
    }

    /// <summary>
    /// The extra C units of a hybrid build, the runtime written into <paramref name="work"/> beside its header and the
    /// JIT, and the compiler arguments that build them.
    /// </summary>
    public static IReadOnlyList<string> Sources(string work, string jitDirectory, bool llvm = false)
    {
        Directory.CreateDirectory(work);
        WriteIfChanged(Path.Combine(work, "froglet-hybrid.c"), FletCCompiler.HybridRuntimeSource);
        WriteIfChanged(Path.Combine(work, "froglet-hybrid.h"), FletCCompiler.HybridHeaderSource);
        if (!llvm)
            return [Path.Combine(work, "froglet-hybrid.c"), Path.Combine(jitDirectory, "fletvm_jit.c")];
        WriteIfChanged(Path.Combine(work, "froglet-llvmjit.c"), FletCCompiler.LlvmJitRuntimeSource);
        WriteIfChanged(Path.Combine(work, "froglet-llvmjit.h"), FletCCompiler.LlvmJitHeaderSource);
        return [Path.Combine(work, "froglet-hybrid.c"), Path.Combine(jitDirectory, "fletvm_jit.c"),
            Path.Combine(work, "froglet-llvmjit.c")];
    }

    /// <summary>The compiler flag that builds the LLVM tier into the hybrid runtime.</summary>
    public const string LlvmTierDefine = "-DFROGLET_HYBRID_LLVM_TIER";

    private static void WriteIfChanged(string path, string text)
    {
        if (!File.Exists(path) || File.ReadAllText(path) != text)
            File.WriteAllText(path, text);
    }

    /// <summary>Reads HybridExport.flet's text; throws <see cref="FormatException"/> on anything else.</summary>
    public static FletCHybridPlan Parse(string text)
    {
        string[] lines = text.Replace("\r", "", StringComparison.Ordinal).Split('\n');
        if (lines.Length < 2 || lines[0].Trim() != "fletjit 1")
            throw new FormatException("not a JIT program (fletjit 1)");
        int width = 0;
        List<FletCHybridFunction> functions = [];
        List<long> program = [];
        List<double> floats = [];
        int at = 1;
        for (; at < lines.Length; at++)
        {
            string[] parts = lines[at].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
                continue;
            if (parts[0] == "record" && parts.Length == 2)
                width = int.Parse(parts[1], CultureInfo.InvariantCulture);
            else if (parts[0] == "fn" && parts.Length == 5)
                functions.Add(new FletCHybridFunction(int.Parse(parts[1], CultureInfo.InvariantCulture), parts[2],
                    parts[3] == "1", parts[4] == "1"));
            else if (parts[0] == "program" && parts.Length == 2)
            {
                long length = long.Parse(parts[1], CultureInfo.InvariantCulture);
                at++;
                for (; at < lines.Length && program.Count < length; at++)
                {
                    foreach (string value in lines[at].Split(' ', StringSplitOptions.RemoveEmptyEntries))
                        program.Add(long.Parse(value, CultureInfo.InvariantCulture));
                }
                if (program.Count != length)
                    throw new FormatException($"the program has {program.Count} Ints, not {length}");
                at--;
            }
            else if (parts[0] == "floats" && parts.Length == 2)
            {
                int count = int.Parse(parts[1], CultureInfo.InvariantCulture);
                for (int k = 0; k < count; k++)
                    floats.Add(ParseFloat(lines[++at].Trim()));
            }
            else
                throw new FormatException($"line {at + 1}: '{lines[at]}'");
        }
        if (program.Count < 3 || (functions.Count > 0 && width < 8))
            throw new FormatException("the program is missing or its records are too narrow");
        return new FletCHybridPlan(program, floats, width, functions);
    }

    /// <summary>The names a hybrid profile says stayed native (<c>fn name symbol native ...</c>).</summary>
    public static HashSet<string> NativeInProfile(string profile)
    {
        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (string line in profile.Split('\n'))
        {
            string[] parts = line.Trim().Split(' ');
            if (parts.Length >= 4 && parts[0] == "fn" && parts[3] == "native")
                names.Add(parts[1]);
        }
        return names;
    }

    private static double ParseFloat(string text) => text.ToLowerInvariant() switch
    {
        "nan" or "-nan" => double.NaN,
        "inf" or "infinity" or "+inf" => double.PositiveInfinity,
        "-inf" or "-infinity" => double.NegativeInfinity,
        _ => double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture)
    };
}

/// <summary>
/// Hooks a unit's functions for hybrid mode (Froglet/Native/froglet-hybrid.h): the functions of the JIT program
/// that are scalar and have a loop get a wrapper under their name, their body moves to <c>name__native</c>, and a
/// thunk lets the runtime call that body with packed arguments. Works on the emitted signatures and definitions
/// after every body is written, so the emitter itself is unchanged.
/// </summary>
internal static class FletCHybridEmitter
{
    private static readonly Regex Signature = new(
        @"^(?<prefix>[^()]*?)(?<ret>int64_t|double|bool) (?<name>\w+)\((?<params>[^()]*)\)$", RegexOptions.CultureInvariant);

    private static readonly Regex Parameter = new(@"^(?<type>int64_t|double|bool) (?<name>\w+)$", RegexOptions.CultureInvariant);

    private sealed record Hooked(int Index, FletCHybridFunction Function, string Name, string Prefix, string Return,
        IReadOnlyList<(string Type, string Name)> Parameters);

    /// <summary>
    /// Rewrites <paramref name="signatures"/> and <paramref name="definitions"/> in place and returns the data the
    /// unit needs before its signatures (the counters, the function table, the JIT program), or null when no function
    /// qualified (the unit is then unchanged).
    /// </summary>
    public static string? Apply(FletCHybridPlan plan, IReadOnlyDictionary<int, string> names, List<string> signatures,
        List<string> definitions)
    {
        int replaced = ReplaceWithLlvm(plan, names, signatures, definitions);
        List<Hooked> hooked = [];
        foreach (FletCHybridFunction function in plan.Functions)
        {
            if (!function.Scalar || !function.Loop || plan.StayNative.Contains(function.Name) || plan.StayNativeIds.Contains(function.Id) ||
                !names.TryGetValue(function.Id, out string? name) ||
                name != CTypeNames.FunctionName(function.Name, function.Id))
                continue;
            int signatureIndex = signatures.FindIndex(text => text.Contains(" " + name + "(", StringComparison.Ordinal));
            int definitionIndex = definitions.FindIndex(text => text.Contains(" " + name + "(", StringComparison.Ordinal));
            if (signatureIndex < 0 || definitionIndex < 0)
                continue;
            Match match = Signature.Match(signatures[signatureIndex].Trim());
            if (!match.Success || match.Groups["name"].Value != name)
                continue;
            string[] parameterTexts = match.Groups["params"].Value.Split(',', StringSplitOptions.TrimEntries);
            if (parameterTexts.Length == 0 || parameterTexts[^1] != "FrogletStatus *status" ||
                parameterTexts.Length - 1 > 16)
                continue;
            List<(string, string)> parameters = [];
            bool ok = true;
            for (int k = 0; k < parameterTexts.Length - 1 && ok; k++)
            {
                Match parameter = Parameter.Match(parameterTexts[k]);
                ok = parameter.Success;
                if (ok)
                    parameters.Add((parameter.Groups["type"].Value, parameter.Groups["name"].Value));
            }
            // The body's own header only: a recursive call inside it keeps calling the wrapper.
            string definition = definitions[definitionIndex];
            int header = definition.IndexOf(" " + name + "(", StringComparison.Ordinal);
            int brace = definition.IndexOf('{', StringComparison.Ordinal);
            if (!ok || header < 0 || (brace >= 0 && header > brace))
                continue;
            Hooked hook = new(hooked.Count, function, name, match.Groups["prefix"].Value, match.Groups["ret"].Value, parameters);
            hooked.Add(hook);
            definitions[definitionIndex] = definition[..header] + " " + name + "__native(" + definition[(header + name.Length + 2)..];
            signatures[signatureIndex] = NativeSignature(hook);
            signatures.Add(ThunkSignature(hook));
            signatures.Add(WrapperSignature(hook));
            definitions.Add(Thunk(hook));
            definitions.Add(Wrapper(hook));
        }
        if (hooked.Count == 0 && replaced == 0)
            return null;
        string data = hooked.Count == 0 ? "" : Data(plan, hooked);
        return replaced == 0 ? data : LlvmFail + data;
    }

    /// <summary>
    /// An LLVM build: the C body of every function FletLlvm's library mode compiled becomes a call of FletLlvm's code
    /// (<see cref="FletCHybridPlan.LlvmAot"/>), which the linker (and clang's optimiser, under LTO) joins to the C.
    /// Returns how many functions it replaced.
    /// </summary>
    private static int ReplaceWithLlvm(FletCHybridPlan plan, IReadOnlyDictionary<int, string> names, List<string> signatures,
        List<string> definitions)
    {
        int replaced = 0;
        foreach ((int id, string symbol) in plan.LlvmAot.OrderBy(pair => pair.Key))
        {
            if (!names.TryGetValue(id, out string? name))
                continue;
            int signatureIndex = signatures.FindIndex(text => text.Contains(" " + name + "(", StringComparison.Ordinal));
            int definitionIndex = definitions.FindIndex(text => text.Contains(" " + name + "(", StringComparison.Ordinal));
            if (signatureIndex < 0 || definitionIndex < 0)
                continue;
            Match match = Signature.Match(signatures[signatureIndex].Trim());
            if (!match.Success || match.Groups["name"].Value != name)
                continue;
            string[] parameterTexts = match.Groups["params"].Value.Split(',', StringSplitOptions.TrimEntries);
            if (parameterTexts.Length == 0 || parameterTexts[^1] != "FrogletStatus *status")
                continue;
            List<string> arguments = [];
            bool ok = true;
            for (int k = 0; k < parameterTexts.Length - 1 && ok; k++)
            {
                Match parameter = Parameter.Match(parameterTexts[k]);
                ok = parameter.Success;
                if (ok)
                    arguments.Add(parameter.Groups["name"].Value);
            }
            if (!ok)
                continue;
            arguments.Add("status");
            string parameters = match.Groups["params"].Value;
            string result = match.Groups["ret"].Value;
            // The prototype stays inside the body: the unit splitter (FletCUnitSplitter) then moves nothing new.
            definitions[definitionIndex] =
                $"{match.Groups["prefix"].Value}{result} {name}({parameters})\n{{\n" +
                $"    extern {result} {symbol}({parameters});\n" +
                $"    return {symbol}({string.Join(", ", arguments)});\n}}\n";
            replaced++;
        }
        return replaced;
    }

    /// <summary>What FletLlvm's code calls on a failure: froglet-rt's codes and messages, as the C would report them.</summary>
    private const string LlvmFail =
        "/* An LLVM build (FletCHybrid.cs): FletLlvm's code reports its failures through this. */\n" +
        "void fletllvm_fail(FrogletStatus *status, int32_t kind)\n{\n" +
        "    if (kind == 1)\n        froglet_fail(status, FROGLET_OVERFLOW, \"Integer arithmetic overflow.\");\n" +
        "    else if (kind == 2)\n        froglet_fail(status, FROGLET_DIVIDE_BY_ZERO, \"Division by zero.\");\n" +
        "    else\n        froglet_fail(status, \"FLET2505\", \"A range step cannot be zero.\");\n}\n\n";

    private static string Params(Hooked hook) =>
        string.Join(", ", hook.Parameters.Select(parameter => parameter.Type + " " + parameter.Name).Append("FrogletStatus *status"));

    private static string NativeSignature(Hooked hook) =>
        $"FROGLET_MAYBE_UNUSED static {hook.Return} {hook.Name}__native({Params(hook)})";

    private static string ThunkSignature(Hooked hook) =>
        $"FROGLET_MAYBE_UNUSED static void {hook.Name}__hythunk(const int64_t *hy_i, const double *hy_f, int64_t *hy_ri, double *hy_rf, FrogletStatus *status)";

    private static string WrapperSignature(Hooked hook) =>
        $"{hook.Prefix}{hook.Return} {hook.Name}({Params(hook)})";

    private static string Thunk(Hooked hook)
    {
        StringBuilder text = new();
        text.Append(ThunkSignature(hook)).Append("\n{\n");
        text.Append("    (void)hy_i;\n    (void)hy_f;\n    (void)hy_ri;\n    (void)hy_rf;\n");
        List<string> arguments = [];
        for (int k = 0; k < hook.Parameters.Count; k++)
        {
            arguments.Add(hook.Parameters[k].Type switch
            {
                "double" => $"hy_f[{k}]",
                "bool" => $"hy_i[{k}] != 0",
                _ => $"hy_i[{k}]"
            });
        }
        arguments.Add("status");
        string call = $"{hook.Name}__native({string.Join(", ", arguments)})";
        text.Append(hook.Return switch
        {
            "double" => $"    *hy_rf = {call};\n",
            "bool" => $"    *hy_ri = {call} ? 1 : 0;\n",
            _ => $"    *hy_ri = {call};\n"
        });
        text.Append("}\n");
        return text.ToString();
    }

    private static string Wrapper(Hooked hook)
    {
        int slots = Math.Max(1, hook.Parameters.Count);
        StringBuilder text = new();
        text.Append(WrapperSignature(hook)).Append("\n{\n");
        text.Append($"    if (FROGLET_HYBRID_UNLIKELY(--froglet_hybrid_state[{hook.Index}] < 0)) {{\n");
        text.Append($"        int64_t hy_i[{slots}];\n        double hy_f[{slots}];\n        int64_t hy_ri = 0;\n        double hy_rf = 0.0;\n");
        for (int k = 0; k < hook.Parameters.Count; k++)
        {
            (string type, string name) = hook.Parameters[k];
            text.Append(type == "double"
                ? $"        hy_i[{k}] = 0;\n        hy_f[{k}] = {name};\n"
                : $"        hy_i[{k}] = (int64_t){name};\n        hy_f[{k}] = 0.0;\n");
        }
        if (hook.Parameters.Count == 0)
            text.Append("        hy_i[0] = 0;\n        hy_f[0] = 0.0;\n");
        text.Append($"        froglet_hybrid_call(&froglet_hybrid_module, {hook.Index}, hy_i, hy_f, &hy_ri, &hy_rf, {hook.Name}__hythunk, (struct FrogletStatus *)status);\n");
        text.Append(hook.Return switch
        {
            "double" => "        return hy_rf;\n",
            "bool" => "        return hy_ri != 0;\n",
            _ => "        return hy_ri;\n"
        });
        text.Append("    }\n");
        text.Append($"    return {hook.Name}__native({string.Join(", ", hook.Parameters.Select(parameter => parameter.Name).Append("status"))});\n");
        text.Append("}\n");
        return text.ToString();
    }

    private static int KindOf(string type) => type switch
    {
        "bool" => 1,
        "double" => 3,
        _ => 2
    };

    private static string Data(FletCHybridPlan plan, IReadOnlyList<Hooked> hooked)
    {
        StringBuilder text = new();
        text.Append("/* Hybrid mode (froglet-hybrid.h): the hooked functions' counters, their table and the JIT program. */\n");
        text.Append($"FROGLET_MAYBE_UNUSED static int32_t froglet_hybrid_state[{hooked.Count}];\n");
        text.Append("FROGLET_MAYBE_UNUSED static const FrogletHybridFunction froglet_hybrid_functions[] = {\n");
        foreach (Hooked hook in hooked)
        {
            string kinds = string.Join(", ", hook.Parameters.Select(parameter => KindOf(parameter.Type).ToString(CultureInfo.InvariantCulture)));
            text.Append("    {").Append(CFunctionEmitter.CStringLiteral(hook.Function.Name)).Append(", ")
                .Append(CFunctionEmitter.CStringLiteral(hook.Name + "__native")).Append(", ")
                .Append(hook.Function.Id.ToString(CultureInfo.InvariantCulture)).Append(", ")
                .Append(hook.Parameters.Count.ToString(CultureInfo.InvariantCulture)).Append(", {")
                .Append(kinds.Length == 0 ? "0" : kinds).Append("}, ")
                .Append(KindOf(hook.Return).ToString(CultureInfo.InvariantCulture)).Append("},\n");
        }
        text.Append("};\n");
        text.Append($"FROGLET_MAYBE_UNUSED static const int64_t froglet_hybrid_program[{plan.Program.Count}] = {{\n");
        for (int k = 0; k < plan.Program.Count; k += 16)
        {
            text.Append("    ");
            text.Append(string.Join(", ", plan.Program.Skip(k).Take(16).Select(value =>
                value == long.MinValue ? "INT64_MIN" : value.ToString(CultureInfo.InvariantCulture) + "LL")));
            text.Append(",\n");
        }
        text.Append("};\n");
        int floatCount = Math.Max(1, plan.Floats.Count);
        text.Append($"FROGLET_MAYBE_UNUSED static const double froglet_hybrid_floats[{floatCount}] = {{");
        text.Append(plan.Floats.Count == 0 ? "0.0" : string.Join(", ", plan.Floats.Select(FloatLiteral)));
        text.Append("};\n");
        bool llvm = hooked.Any(hook => plan.LlvmIr.ContainsKey(hook.Function.Id));
        if (llvm)
        {
            // The LLVM tier's IR, per hooked function (FletLlvm's function mode), NULL where FletLlvm refused it.
            text.Append($"FROGLET_MAYBE_UNUSED static const char *const froglet_hybrid_llvm[{hooked.Count}] = {{\n");
            foreach (Hooked hook in hooked)
            {
                text.Append("    ").Append(plan.LlvmIr.TryGetValue(hook.Function.Id, out string? ir)
                    ? CFunctionEmitter.CStringLiteral(ir) : "NULL").Append(",\n");
            }
            text.Append("};\n");
        }
        text.Append("FROGLET_MAYBE_UNUSED static FrogletHybridModule froglet_hybrid_module = {")
            .Append("FROGLET_HYBRID_VERSION, ").Append(hooked.Count.ToString(CultureInfo.InvariantCulture))
            .Append(", froglet_hybrid_functions, froglet_hybrid_state, froglet_hybrid_program, ")
            .Append(plan.Program.Count.ToString(CultureInfo.InvariantCulture)).Append(", froglet_hybrid_floats, ")
            .Append(plan.Floats.Count.ToString(CultureInfo.InvariantCulture)).Append(", ")
            .Append(plan.RecordWidth.ToString(CultureInfo.InvariantCulture)).Append(", NULL, ")
            .Append(llvm ? "froglet_hybrid_llvm" : "NULL").Append("};\n\n");
        return text.ToString();
    }

    private static string FloatLiteral(double value)
    {
        if (double.IsNaN(value))
            return "__builtin_nan(\"\")";
        if (double.IsPositiveInfinity(value))
            return "__builtin_inf()";
        if (double.IsNegativeInfinity(value))
            return "(-__builtin_inf())";
        string text = value.ToString("R", CultureInfo.InvariantCulture);
        return text.Contains('.') || text.Contains('E') || text.Contains('e') ? text : text + ".0";
    }
}
