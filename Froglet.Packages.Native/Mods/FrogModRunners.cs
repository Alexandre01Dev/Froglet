using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Froglet.Compilation.C;
using Froglet.Hosting;
using Froglet.Packages.Mods;
using Froglet.Runtime;

namespace Froglet.Packages.Native.Mods;

/// <summary>Where a mod runs: the game's server or one of its clients, each with its own runner (<c>mods run</c>).</summary>
public enum FrogModSide
{
    Server,
    Client
}

/// <summary>What the embedder chooses beyond the policy: where native builds are cached, which compiler, where output goes.</summary>
public sealed record FrogModRunOptions
{
    /// <summary>Where a mod's native build is kept, by key; default <c>~/.frog/cache/mods</c>.</summary>
    public string? CacheDirectory { get; init; }

    /// <summary>The C compiler; default as every frog command finds one (FROGLET_CC, CC, clang, gcc, cc).</summary>
    public string? Compiler { get; init; }

    /// <summary>
    /// Where a native mod's printed output goes; default the console. On the VM a mod prints through the game's own
    /// standard module, wherever the game sent it.
    /// </summary>
    public TextWriter? Output { get; init; }
}

/// <summary>How a run went, and on which runner.</summary>
/// <param name="Asked">The runner the policy chose for this side.</param>
/// <param name="Ran">The runner that ran the mod: <paramref name="Asked"/>, or the VM after a fallback.</param>
/// <param name="FallbackReason">Why the asked runner could not take the mod, when it fell back to the VM.</param>
/// <param name="ErrorCode">The code the mod's run failed with, or null when it succeeded.</param>
/// <param name="ErrorMessage">The message of that failure.</param>
/// <param name="FromCache">Whether a native build was reused.</param>
public sealed record FrogModRunResult(
    FrogModRunner Asked,
    FrogModRunner Ran,
    string? FallbackReason,
    string? ErrorCode,
    string? ErrorMessage,
    bool FromCache = false)
{
    public bool IsSuccess => ErrorCode is null;
}

/// <summary>
/// Runs a loaded mod (FrogModLoader) on the runner the game's policy names for a side (Docs/MODS.md, "Runners"):
/// the VM, with its instruction budget; native code, which the game compiles itself from the verified bytecode
/// through the C backend and caches by the mod's digest, the compiler and its version, the target and the flags;
/// or WebAssembly, not available yet. A mod the asked runner cannot take falls back to the VM when the policy allows,
/// and is refused (<see cref="UnavailableCode"/>) otherwise. A mod that fails while running never runs again elsewhere:
/// what it did is not done twice.
/// </summary>
public static class FrogModRunners
{
    /// <summary>The runner the policy asks for cannot take this mod and the policy says <c>fallback=none</c>.</summary>
    public const string UnavailableCode = "FLET6029";

    /// <summary>A mod compiled natively ran past the policy's time limit and was ended.</summary>
    public const string TimeLimitCode = "FLET6030";

    /// <summary>
    /// The flags every native build of a mod is compiled with. <c>-ffp-contract=off</c> keeps the compiler from fusing
    /// a multiply and an add, which rounds once where the VM rounds twice: the same mod gives the same floats.
    /// </summary>
    public static IReadOnlyList<string> NativeFlags { get; } = ["-std=c11", "-O2", "-ffp-contract=off", "-fno-fast-math"];

    /// <summary>Runs <paramref name="mod"/>'s top-level code on the runner the policy names for <paramref name="side"/>.</summary>
    public static async Task<FrogModRunResult> RunAsync(FrogLoadedMod mod, FletHost game, FrogModPolicy policy,
        FrogModSide side, FrogModRunOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(mod);
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(policy);
        options ??= new FrogModRunOptions();
        FrogModRunner asked = side == FrogModSide.Server ? policy.Server : policy.Client;
        if (asked == FrogModRunner.Vm)
            return RunOnVm(mod, game, policy, asked, null);

        string? unavailable;
        NativeBuild? build = null;
        if (asked == FrogModRunner.Native)
            (build, unavailable) = await PrepareNativeAsync(mod, game, options, cancellationToken).ConfigureAwait(false);
        else
            unavailable = WasmUnavailableReason;

        if (build is null)
        {
            if (!policy.FallbackToVm)
            {
                throw new FrogModException(UnavailableCode,
                    $"{mod.Manifest.Name} {mod.Manifest.Version} cannot run as {Name(asked)}: {unavailable}",
                    "The game's 'mods run' line says fallback=none; with fallback=vm the mod would run on the VM.");
            }
            return RunOnVm(mod, game, policy, asked, unavailable);
        }
        return await RunNativeAsync(build, policy, asked, options, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Why WebAssembly does not run mods yet. The route is the native one with another target: the C backend's
    /// output compiled by clang for <c>wasm32-wasi</c> against a WASI sysroot (wasi-sdk), run by wasmtime with fuel
    /// for a budget and no directory, variable or socket granted.
    /// </summary>
    public const string WasmUnavailableReason =
        "WebAssembly mods are not available yet (they need wasi-sdk and wasmtime, Docs/MODS.md, \"Runners\")";

    private static string Name(FrogModRunner runner) => runner switch
    {
        FrogModRunner.Native => "native code",
        FrogModRunner.Wasm => "WebAssembly",
        _ => "bytecode on the VM"
    };

    private static FrogModRunResult RunOnVm(FrogLoadedMod mod, FletHost game, FrogModPolicy policy, FrogModRunner asked,
        string? fallbackReason)
    {
        using FletVirtualMachine vm = new(mod.Module, game);
        FletExecutionResult run = vm.Execute(new FletExecutionOptions { InstructionBudget = policy.InstructionBudget });
        return new FrogModRunResult(asked, FrogModRunner.Vm, fallbackReason, run.IsSuccess ? null : run.Error?.Code ?? "FLET9001",
            run.IsSuccess ? null : run.Error?.Message);
    }

    private sealed record NativeBuild(string Binary, bool FromCache);

    /// <summary>The mod's native build, from the cache or compiled now, or why there is none.</summary>
    private static async Task<(NativeBuild? Build, string? Reason)> PrepareNativeAsync(FrogLoadedMod mod, FletHost game,
        FrogModRunOptions options, CancellationToken cancellationToken)
    {
        FletCCompilationResult emitted = new FletCCompiler(mod.Module, game).CompileProgram();
        if (!emitted.IsSuccess)
            return (null, $"the C backend does not compile it ({emitted.FailureReason!.Code}: {emitted.FailureReason.Message})");
        FrogTool? compiler;
        try
        {
            compiler = FrogNativeTools.FindCCompiler(options.Compiler);
        }
        catch (FrogPackageException exception)
        {
            return (null, exception.Message);
        }
        if (compiler is null)
            return (null, "no C compiler was found (clang, gcc or cc; FROGLET_CC or CC names one)");

        string version = await FrogNativeTools.VersionAsync(compiler, cancellationToken).ConfigureAwait(false);
        string? target = await FrogNativeTools.TargetAsync(compiler.Path, cancellationToken).ConfigureAwait(false);
        string source = emitted.Source + MainSource(emitted.EntryPointName!);
        IReadOnlyList<string> link = FrogNativeTools.LinkArguments(target, []);
        string key = CacheKey(mod.Digest, compiler.Path, version, target, link, source);
        string directory = Path.Combine(options.CacheDirectory ?? Path.Combine(FrogPaths.Cache, "mods"), key);
        string binary = Path.Combine(directory, OperatingSystem.IsWindows() ? "mod.exe" : "mod");
        if (File.Exists(binary))
            return (new NativeBuild(binary, FromCache: true), null);

        // Built in a sibling folder and moved into place: an interrupted build never leaves half a binary in the cache.
        string staging = directory + "." + Guid.NewGuid().ToString("N") + ".tmp";
        Directory.CreateDirectory(staging);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(staging, "froglet-rt.h"), FletCCompiler.RuntimeHeaderSource, cancellationToken)
                .ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(staging, "froglet-rt.c"), FletCCompiler.RuntimeSource, cancellationToken)
                .ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(staging, "mod.c"), source, cancellationToken).ConfigureAwait(false);
            List<string> arguments = [.. NativeFlags, "-I", staging, Path.Combine(staging, "mod.c"),
                Path.Combine(staging, "froglet-rt.c"), "-o", Path.Combine(staging, Path.GetFileName(binary)), .. link];
            if (!OperatingSystem.IsWindows())
                arguments.Add("-lm");
            FrogProcessResult built = await FrogProcess.RunAsync(compiler.Path, arguments, staging, TimeSpan.FromMinutes(5),
                null, cancellationToken).ConfigureAwait(false);
            if (built.ExitCode != 0)
            {
                string error = (built.Error + built.Output).Trim();
                return (null, $"{Path.GetFileName(compiler.Path)} rejected the generated C: " +
                    (error.Length > 600 ? error[..600] + "…" : error));
            }
            Directory.CreateDirectory(Path.GetDirectoryName(directory)!);
            if (!Directory.Exists(directory))
                Directory.Move(staging, directory);
            return (new NativeBuild(binary, FromCache: false), null);
        }
        finally
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, recursive: true);
        }
    }

    /// <summary>
    /// Runs the native build in an empty folder, with no variable but what the C runtime needs to start and no input,
    /// ended past the policy's time limit. A Froglet error arrives on standard error as "CODE: message" (exit code 2).
    /// </summary>
    private static async Task<FrogModRunResult> RunNativeAsync(NativeBuild build, FrogModPolicy policy, FrogModRunner asked,
        FrogModRunOptions options, CancellationToken cancellationToken)
    {
        string folder = Path.Combine(Path.GetTempPath(), "frog-mod-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            ProcessStartInfo info = new(build.Binary)
            {
                WorkingDirectory = folder,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = new UTF8Encoding(false),
                StandardErrorEncoding = new UTF8Encoding(false)
            };
            info.Environment.Clear();
            if (OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("SystemRoot") is { } systemRoot)
                info.Environment["SystemRoot"] = systemRoot;

            using Process process = Process.Start(info) ?? throw new FrogPackageException($"Cannot start {build.Binary}.");
            process.StandardInput.Close();
            Task<string> output = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
            Task<string> error = process.StandardError.ReadToEndAsync(CancellationToken.None);
            using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(policy.TimeLimit);
            try
            {
                await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
                await (options.Output ?? Console.Out).WriteAsync(await output.ConfigureAwait(false)).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                return new FrogModRunResult(asked, asked, null, TimeLimitCode,
                    $"the mod ran past this game's time limit ({policy.TimeLimit.TotalSeconds:0.###} s) and was ended", build.FromCache);
            }
            await (options.Output ?? Console.Out).WriteAsync(await output.ConfigureAwait(false)).ConfigureAwait(false);
            string errorText = await error.ConfigureAwait(false);
            if (process.ExitCode == 0)
                return new FrogModRunResult(asked, asked, null, null, null, build.FromCache);
            Match failure = Regex.Match(errorText, @"^(?<code>FLET[A-Z]*\d+): (?<message>.*)$", RegexOptions.Multiline);
            return failure.Success && process.ExitCode == 2
                ? new FrogModRunResult(asked, asked, null, failure.Groups["code"].Value, failure.Groups["message"].Value.TrimEnd(),
                    build.FromCache)
                : new FrogModRunResult(asked, asked, null, "FLET9001",
                    $"the native mod stopped with exit code {process.ExitCode}: {errorText.Trim()}", build.FromCache);
        }
        finally
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (IOException)
            {
                // A process that was ended may hold the folder a moment longer; the temp folder is cleaned eventually.
            }
        }
    }

    /// <summary>The program's main, appended to the emitted unit: the top-level code, then its error if any.</summary>
    private static string MainSource(string program) => $$"""

        /* ───── Added by the mod runner: the mod's main. ───── */
        #include <stdio.h>

        int main(void) {
            FrogletStatus status = FROGLET_OK;
            {{program}}(&status);
            int exit_code = 0;
            if (status.code != NULL) {
                fflush(stdout);
                fprintf(stderr, "%s: %s\n", status.code, status.message != NULL ? status.message : "");
                exit_code = 2;
            }
            flet_program_release();
            return exit_code;
        }

        """;

    /// <summary>
    /// The cache key of a native build: the mod's digest, the compiler, its version and target, the flags, the
    /// runtime and the emitted C (which changes when the C backend does).
    /// </summary>
    public static string CacheKey(string modDigest, string compiler, string version, string? target,
        IReadOnlyList<string> link, string source)
    {
        StringBuilder material = new();
        material.Append("fletmod-native-v1\0").Append(modDigest).Append('\0').Append(compiler).Append('\0')
            .Append(version).Append('\0').Append(target ?? "").Append('\0').AppendJoin(' ', NativeFlags).Append('\0')
            .AppendJoin(' ', link).Append('\0').Append(FletCCompiler.RuntimeHeaderSource).Append('\0')
            .Append(FletCCompiler.RuntimeSource).Append('\0').Append(source);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(material.ToString())))[..32].ToLowerInvariant();
    }
}
