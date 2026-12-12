using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Froglet.Bytecode;
using Froglet.Compilation.C;
using Froglet.Hosting;
using Froglet.Runtime;

namespace Froglet.Tiering;

/// <summary>
/// The native tier: the function's unit from the C backend (<see cref="FletCCompiler.CompileFunction(int)"/>), one
/// wrapper with a uniform ABI, and CCMEL, compiled by an external C compiler into a shared library of their own, then
/// loaded with <see cref="NativeLibrary"/> (dlopen / LoadLibrary) and dropped with <see cref="NativeLibrary.Free"/>.
/// </summary>
/// <remarks>
/// <para>
/// The wrapper is the one entry point the library exports, whatever the function's signature, so a host calls every
/// tiered function through one unmanaged function pointer type:
/// </para>
/// <code>
/// int32_t flet_tier_call(const FletTierValue *args, FletTierValue *result, int64_t fuel,
///                        int64_t *spent, const char **code, const char **message);
/// </code>
/// <para>
/// <c>FletTierValue</c> is a union of an <c>int64_t</c> (Int, and Bool as 0 or 1) and a <c>double</c> (Float). The
/// unit is one translation unit with CCMEL private to it (<c>FROGLET_RT_PRIVATE</c>, as <c>frog build --lib</c>
/// builds one), so two tiered libraries in one process never share a pool, and it is built with
/// <c>-DFROGLET_FUEL</c>: the fuel is the virtual machine's budget left, charged as the IL tier's Safe mode charges.
/// </para>
/// <para>
/// Libraries are cached by the hash of their source, compiler and flags under
/// <c>$FROG_HOME/cache/native-tier/&lt;hash&gt;/</c> (<c>~/.frog</c> by default), beside <c>frog run --native</c>'s
/// <c>native/</c> folder: loading the same mod again costs no C compiler.
/// </para>
/// </remarks>
internal static class FletNativeTier
{
    /// <summary>The version of the wrapper's ABI; it is part of the cache key.</summary>
    internal const int AbiVersion = 1;

    internal const string CallSymbol = "flet_tier_call";
    internal const string ReleaseSymbol = "flet_tier_release";

    /// <summary>The C compiler: the given one, then FROGLET_CC, CC, and the first of clang, gcc, cc that runs.</summary>
    internal static string? FindCompiler(string? preferred) => FindCompiler(preferred, out _);

    /// <summary>The C compiler, as <see cref="FindCompiler(string?)"/> finds it, with what its <c>--version</c> printed.</summary>
    internal static string? FindCompiler(string? preferred, out string version)
    {
        version = "";
        IEnumerable<string?> candidates = preferred is not null
            ? [preferred]
            : [Environment.GetEnvironmentVariable("FROGLET_CC"), Environment.GetEnvironmentVariable("CC"), "clang", "gcc", "cc"];
        foreach (string? candidate in candidates)
        {
            if (string.IsNullOrWhiteSpace(candidate))
                continue;
            try
            {
                (int exitCode, string output, string error) = Run(candidate, ["--version"], Path.GetTempPath());
                if (exitCode == 0)
                {
                    version = output + error;
                    return candidate;
                }
            }
            catch (Exception exception) when (exception is System.ComponentModel.Win32Exception
                                                  or InvalidOperationException or FileNotFoundException)
            {
                // Not installed here; try the next one.
            }
        }
        return null;
    }

    /// <summary>The default cache folder: <c>$FROG_HOME/cache/native-tier</c>, <c>~/.frog/cache/native-tier</c>.</summary>
    internal static string DefaultCacheDirectory()
    {
        string? home = Environment.GetEnvironmentVariable("FROG_HOME");
        if (string.IsNullOrWhiteSpace(home))
            home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".frog");
        return Path.Combine(home, "cache", "native-tier");
    }

    /// <summary>
    /// Builds <paramref name="artifact"/> into a shared library (or finds it in the cache) and loads it, whatever
    /// compiler wrote the unit.
    /// </summary>
    public static FletTierCode? TryLoad(
        FletNativeTierArtifact artifact,
        FletTierCandidate candidate,
        string? compilerPreference,
        string cacheDirectory,
        out string? failure)
    {
        failure = null;
        string? compiler = FindCompiler(compilerPreference);
        if (compiler is null)
        {
            failure = "No C compiler was found (FROGLET_CC, CC, clang, gcc, cc).";
            return null;
        }

        string? library = BuildOrReuse(compiler, artifact, cacheDirectory, out failure);
        if (library is null)
            return null;

        nint handle;
        try
        {
            handle = NativeLibrary.Load(library);
        }
        catch (Exception exception) when (exception is DllNotFoundException or BadImageFormatException)
        {
            failure = $"The tiered library '{library}' did not load: {exception.Message}";
            return null;
        }
        if (!NativeLibrary.TryGetExport(handle, CallSymbol, out nint call) ||
            !NativeLibrary.TryGetExport(handle, ReleaseSymbol, out nint release))
        {
            NativeLibrary.Free(handle);
            failure = $"The tiered library '{library}' does not export {CallSymbol} and {ReleaseSymbol}.";
            return null;
        }
        return new NativeCode(candidate, library, handle, call, release);
    }

    /// <summary>The library's one translation unit: CCMEL private, the function's unit, the wrapper, CCMEL's body.</summary>
    internal static string BuildTranslationUnit(string unit, string entryPoint, FletTierCandidate candidate)
    {
        StringBuilder c = new();
        c.AppendLine("/* A function tiered loading moved off the virtual machine (FletNativeTier.cs). Generated. */");
        c.AppendLine("#define FROGLET_RT_PRIVATE 1");
        c.AppendLine("#define FROGLET_STANDALONE 1");
        c.AppendLine(unit);
        c.AppendLine("/* ───── The uniform entry point (FletNativeTier.cs). ───── */");
        c.AppendLine("#if defined(_WIN32)");
        c.AppendLine("#define FLET_TIER_EXPORT __declspec(dllexport)");
        c.AppendLine("#else");
        c.AppendLine("#define FLET_TIER_EXPORT __attribute__((visibility(\"default\")))");
        c.AppendLine("#endif");
        c.AppendLine("typedef union FletTierValue { int64_t i; double f; } FletTierValue;");
        c.AppendLine();
        c.Append("FLET_TIER_EXPORT int32_t ").Append(CallSymbol)
            .AppendLine("(const FletTierValue *args, FletTierValue *result, int64_t fuel, int64_t *spent,")
            .AppendLine("        const char **code, const char **message) {");
        c.AppendLine("    FrogletStatus status = FROGLET_OK;");
        c.AppendLine("    (void)args;");
        // The entry starts its own tick (froglet_fuel_begin_tick), which takes the budget from the world: the fuel is
        // set there, and what the tick spent is read back from the world.
        c.AppendLine("    FrogletWorld *world = froglet_world_current();");
        c.AppendLine("    if (world == NULL)");
        c.AppendLine("        return 2;");
        c.AppendLine("    FrogletWorldConfig config = { .size = sizeof config, .fuel_per_tick = (uint64_t)fuel };");
        c.AppendLine("    froglet_world_configure(world, &config);");
        StringBuilder call = new();
        call.Append(entryPoint).Append('(');
        for (int index = 0; index < candidate.Parameters.Count; index++)
        {
            string slot = $"args[{index.ToString(CultureInfo.InvariantCulture)}]";
            call.Append(candidate.Parameters[index] switch
            {
                FletTierValueKind.Int => slot + ".i",
                FletTierValueKind.Float => slot + ".f",
                FletTierValueKind.Bool => $"({slot}.i != 0)",
                _ => throw new InvalidOperationException("Only Int, Float and Bool cross the native tier.")
            }).Append(", ");
        }
        call.Append("&status)");
        switch (candidate.Return)
        {
            case FletTierValueKind.Void:
                c.Append("    ").Append(call).AppendLine(";");
                break;
            case FletTierValueKind.Int:
                c.Append("    int64_t value = ").Append(call).AppendLine(";");
                break;
            case FletTierValueKind.Float:
                c.Append("    double value = ").Append(call).AppendLine(";");
                break;
            case FletTierValueKind.Bool:
                c.Append("    bool value = ").Append(call).AppendLine(";");
                break;
            default:
                throw new InvalidOperationException("Only Int, Float, Bool and Void cross the native tier.");
        }
        c.AppendLine("    FrogletMemoryStats stats = { .size = sizeof stats };");
        c.AppendLine("    *spent = froglet_world_stats(world, &stats) ? (int64_t)stats.fuel_spent : 0;");
        c.AppendLine("    if (status.code != NULL) {");
        c.AppendLine("        *code = status.code;");
        c.AppendLine("        *message = status.message;");
        c.AppendLine("        return 1;");
        c.AppendLine("    }");
        c.AppendLine(candidate.Return switch
        {
            FletTierValueKind.Void => "    result->i = 0;",
            FletTierValueKind.Float => "    result->f = value;",
            FletTierValueKind.Bool => "    result->i = value ? 1 : 0;",
            _ => "    result->i = value;"
        });
        c.AppendLine("    return 0;");
        c.AppendLine("}");
        c.AppendLine();
        c.AppendLine("/* Called before the library is unloaded: the world closes, its collector runs, its memory goes back. */");
        c.Append("FLET_TIER_EXPORT void ").Append(ReleaseSymbol).AppendLine("(void) {");
        c.AppendLine("    froglet_world_close(froglet_world_current(), NULL, NULL);");
        c.AppendLine("}");
        c.AppendLine();
        c.AppendLine("#include \"froglet-rt.c\"");
        return c.ToString();
    }

    private static string? BuildOrReuse(
        string compiler, FletNativeTierArtifact artifact, string cacheDirectory, out string? failure)
    {
        failure = null;
        string extension = OperatingSystem.IsWindows() ? ".dll" : OperatingSystem.IsMacOS() ? ".dylib" : ".so";
        string[] flags =
        [
            "-std=c11", "-O2", "-shared", "-fvisibility=hidden", "-DFROGLET_FUEL",
            // clang for MSVC refuses -fPIC; a DLL needs none. MinGW links its runtime in, as frog build --lib does.
            .. OperatingSystem.IsWindows()
                ? IsMinGw(compiler) ? (string[])["-static"] : []
                : (string[])["-fPIC"]
        ];

        string key = CacheKey(compiler, flags, artifact);
        string directory = Path.Combine(cacheDirectory, key);
        string library = Path.Combine(directory, "tier" + extension);
        if (File.Exists(library))
            return library;

        Directory.CreateDirectory(directory);
        foreach ((string name, string text) in artifact.SupportFiles)
        {
            if (name != Path.GetFileName(name) || name == "tier.c")
            {
                failure = $"The native artifact names a support file '{name}' outside its own folder.";
                return null;
            }
            File.WriteAllText(Path.Combine(directory, name), text);
        }
        string unit = Path.Combine(directory, "tier.c");
        File.WriteAllText(unit, artifact.TranslationUnit);
        // Built under a name of its own, then moved: a library that exists is a library that is complete, even when
        // two processes load the same mod at once.
        string partial = Path.Combine(directory, $"tier-{Environment.ProcessId}-{Guid.NewGuid():N}{extension}");
        (int exitCode, string output, string error) = Run(compiler,
            // libm is a library of its own on Linux; elsewhere the maths are in the C runtime (MSVC has no m.lib).
            [.. flags, "-I", directory, unit, "-o", partial, .. OperatingSystem.IsWindows() ? [] : (string[])["-lm"]], directory);
        if (exitCode != 0 || !File.Exists(partial))
        {
            failure = $"The C compiler rejected the tiered unit ({Path.GetFileName(compiler)}, exit code " +
                $"{exitCode.ToString(CultureInfo.InvariantCulture)}): {(error + output).Trim()}" +
                (FletMsvcEnvironment.HintFor(error + output) is { } hint ? Environment.NewLine + hint : "");
            TryDelete(partial);
            return null;
        }
        try
        {
            File.Move(partial, library, overwrite: false);
        }
        catch (IOException) when (File.Exists(library))
        {
            // Another process finished first: its library is the same bytes.
            TryDelete(partial);
        }
        return library;
    }

    /// <summary>The cache key: the wrapper ABI, the compiler and flags, the unit and every support file.</summary>
    private static string CacheKey(string compiler, string[] flags, FletNativeTierArtifact artifact)
    {
        StringBuilder key = new();
        key.Append("abi ").Append(AbiVersion).Append('\0').Append(compiler).Append('\0')
            .Append(string.Join(' ', flags)).Append('\0').Append(artifact.TranslationUnit).Append('\0');
        foreach ((string name, string text) in artifact.SupportFiles.OrderBy(file => file.Key, StringComparer.Ordinal))
        {
            key.Append(name).Append('\0')
                .Append(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))).Append('\0');
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key.ToString())))[..32].ToLowerInvariant();
    }

    internal static bool IsMinGw(string compiler)
    {
        try
        {
            string target = Run(compiler, ["-dumpmachine"], Path.GetTempPath()).Output;
            return target.Contains("mingw", StringComparison.OrdinalIgnoreCase) ||
                target.Contains("windows-gnu", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception
                                              or InvalidOperationException)
        {
            return false;
        }
    }

    internal static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A leftover partial build is harmless: it is never loaded.
        }
    }

    internal static (int ExitCode, string Output, string Error) Run(string file, string[] arguments, string directory)
    {
        FletMsvcEnvironment.Ensure();
        ProcessStartInfo info = new(file)
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        foreach (string argument in arguments)
            info.ArgumentList.Add(argument);
        // A compiler named by its path finds its own helpers (cc1, as, ld) and their DLLs beside it, as it would from
        // its own shell: MinGW's cc1.exe fails to start, silently, when its bin folder is not on PATH.
        if (Path.IsPathRooted(file) && Path.GetDirectoryName(file) is { Length: > 0 } toolDirectory)
        {
            string path = info.Environment.TryGetValue("PATH", out string? current) ? current ?? "" : "";
            info.Environment["PATH"] = toolDirectory + Path.PathSeparator + path;
        }
        using Process process = Process.Start(info)
            ?? throw new InvalidOperationException($"'{file}' could not be started.");
        Task<string> error = process.StandardError.ReadToEndAsync();
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output, error.GetAwaiter().GetResult());
    }

    /// <summary>The shared library behind native tier code, or null for other code: for the unloading tests.</summary>
    internal static string? LibraryPathOf(FletTierCode? code) => (code as NativeCode)?.LibraryPath;

    [StructLayout(LayoutKind.Explicit, Size = 8)]
    private struct TierValue
    {
        [FieldOffset(0)] public long Integer;
        [FieldOffset(0)] public double Float;
    }

    private sealed unsafe class NativeCode : FletTierCode
    {
        private nint _handle;
        private readonly delegate* unmanaged[Cdecl]<TierValue*, TierValue*, long, long*, nint*, nint*, int> _call;
        private readonly delegate* unmanaged[Cdecl]<void> _release;

        public NativeCode(FletTierCandidate candidate, string library, nint handle, nint call, nint release)
            : base(candidate)
        {
            LibraryPath = library;
            _handle = handle;
            _call = (delegate* unmanaged[Cdecl]<TierValue*, TierValue*, long, long*, nint*, nint*, int>)call;
            _release = (delegate* unmanaged[Cdecl]<void>)release;
        }

        public override FletTier Tier => FletTier.Native;

        /// <summary>The shared library this code was loaded from.</summary>
        internal string LibraryPath { get; }

        public override bool TryInvoke(
            ReadOnlySpan<FletValue> arguments, long instructionsLeft, out FletValue result, out long instructionsSpent)
        {
            result = FletValue.Null;
            instructionsSpent = 0;
            if (_handle == 0 || instructionsLeft <= 0)
                return false;

            int count = Candidate.Parameters.Count;
            TierValue* values = stackalloc TierValue[Math.Max(1, count)];
            for (int index = 0; index < count; index++)
            {
                FletValue argument = arguments[index];
                if (!FletTierValues.TryNormalize(argument, Candidate.Parameters[index], out argument))
                    return false;
                switch (Candidate.Parameters[index])
                {
                    case FletTierValueKind.Int:
                        values[index].Integer = argument.AsInteger();
                        break;
                    case FletTierValueKind.Float:
                        values[index].Float = argument.AsFloat();
                        break;
                    case FletTierValueKind.Bool:
                        values[index].Integer = argument.AsBoolean() ? 1 : 0;
                        break;
                    default:
                        return false;
                }
            }

            TierValue returned = default;
            long spent = 0;
            nint code = 0;
            nint message = 0;
            int status = _call(values, &returned, instructionsLeft, &spent, &code, &message);
            if (status != 0)
                return false; // A runtime error or the fuel: the virtual machine runs the call and reports its own.

            instructionsSpent = spent;
            result = Candidate.Return switch
            {
                FletTierValueKind.Int => FletValue.FromInteger(returned.Integer),
                FletTierValueKind.Float => FletValue.FromFloat(returned.Float),
                FletTierValueKind.Bool => FletValue.FromBoolean(returned.Integer != 0),
                _ => FletValue.Null
            };
            return true;
        }

        public override void Dispose()
        {
            nint handle = Interlocked.Exchange(ref _handle, 0);
            if (handle == 0)
                return;
            _release();
            NativeLibrary.Free(handle);
        }
    }
}

/// <summary>
/// The C# compiler standing behind the native tier (the bootstrap, until the self-hosted compiler emits C): the C
/// backend's unit for the function (<see cref="FletCCompiler.CompileFunction(int)"/>), wrapped with the uniform entry
/// points, with CCMEL as its support files.
/// </summary>
internal sealed class FletCSharpNativeTierCompiler : IFletTierCompiler
{
    public FletTier Tier => FletTier.Native;

    public FletTierArtifact? TryCompile(FletTierRequest request, out string? failure)
    {
        failure = null;
        FletCCompilationResult emitted = new FletCCompiler(request.Module, request.Host)
            .CompileFunction(request.Candidate.FunctionId);
        if (!emitted.IsSuccess || emitted.EntryPointName is null)
        {
            failure = emitted.FailureReason?.ToString() ?? "The C backend declined the function.";
            return null;
        }
        if (emitted.Externs.Count != 0)
        {
            failure = "The function's unit calls extern functions.";
            return null;
        }
        return new FletNativeTierArtifact(
            FletNativeTier.BuildTranslationUnit(emitted.Source!, emitted.EntryPointName, request.Candidate),
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["froglet-rt.h"] = FletCCompiler.RuntimeHeaderSource,
                ["froglet-rt.c"] = FletCCompiler.RuntimeSource
            });
    }
}

/// <summary>The tier compilers a process holds by default.</summary>
public static class FletTierCompilers
{
    /// <summary>
    /// The C# compiler for <paramref name="tier"/>: the bootstrap. A host that holds the self-hosted compiler passes
    /// its own <see cref="IFletTierCompiler"/> in <see cref="FletTieringOptions.Compiler"/> instead.
    /// </summary>
    public static IFletTierCompiler Bootstrap(FletTier tier) => tier switch
    {
        FletTier.Il => new FletCSharpIlTierCompiler(),
        FletTier.Native => new FletCSharpNativeTierCompiler(),
        _ => throw new ArgumentOutOfRangeException(nameof(tier), tier, "Only the IL and native tiers are compiled.")
    };
}
