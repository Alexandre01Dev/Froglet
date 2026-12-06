using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;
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

    /// <summary>A native mod: how many game functions it called.</summary>
    public long GameCalls { get; init; }

    /// <summary>
    /// A native mod: how many times it sent its calls and waited, once per batch of calls that return nothing
    /// (<c>limit batch=</c>) and once per call that returns a value.
    /// </summary>
    public long RoundTrips { get; init; }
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
            (build, unavailable) = await PrepareNativeAsync(mod, game, policy, options, cancellationToken).ConfigureAwait(false);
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
        return await RunNativeAsync(build, game, policy, asked, options, cancellationToken).ConfigureAwait(false);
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
        FrogModPolicy policy,
        FrogModRunOptions options, CancellationToken cancellationToken)
    {
        FletCCompilationResult emitted = new FletCCompiler(mod.Module, game) { HostCalls = true }.CompileProgram();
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
        string source = emitted.Source + MainSource(emitted.EntryPointName!, policy.MaxMemoryBytes, policy.HostCallBatch);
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
    /// Runs the native build in an empty folder, with no variable but what the C runtime needs to start, ended past
    /// the policy's time limit, serving its calls into the game meanwhile (<see cref="HostSource"/>). A Froglet error
    /// arrives on standard error, after the frames, as "CODE: message" (exit code 2).
    /// </summary>
    private static async Task<FrogModRunResult> RunNativeAsync(NativeBuild build, FletHost game, FrogModPolicy policy,
        FrogModRunner asked, FrogModRunOptions options, CancellationToken cancellationToken)
    {
        string folder = Path.Combine(Path.GetTempPath(), "frog-mod-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            IModProcess process;
            try
            {
                process = StartNative(build.Binary, folder, policy.MaxMemoryBytes);
            }
            catch (Win32Exception refused)
            {
                return new FrogModRunResult(asked, asked, null, ConfinementCode,
                    $"this system refused to confine the mod's process ({refused.Message})", build.FromCache);
            }
            using IModProcess started = process;
            Task<string> output = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
            FrogModHostChannel channel = new(game, process.StandardError.BaseStream, process.StandardInput, process.Kill);
            Task<string> error = Task.Run(channel.ServeAsync, CancellationToken.None);
            using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(policy.TimeLimit);
            try
            {
                await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                process.Kill();
                await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
                await (options.Output ?? Console.Out).WriteAsync(await output.ConfigureAwait(false)).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                return new FrogModRunResult(asked, asked, null, TimeLimitCode,
                    string.Create(CultureInfo.InvariantCulture,
                        $"the mod ran past this game's time limit ({policy.TimeLimit.TotalSeconds:0.###} s) and was ended"),
                    build.FromCache);
            }
            await (options.Output ?? Console.Out).WriteAsync(await output.ConfigureAwait(false)).ConfigureAwait(false);
            string errorText = await error.ConfigureAwait(false);
            FrogModRunResult ran = Outcome(asked, build, channel, process.ExitCode, errorText);
            return ran with { GameCalls = channel.Calls, RoundTrips = channel.RoundTrips };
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

    /// <summary>
    /// How a native run ended. Its error is the last "CODE: message" line on standard error with exit code 2, the
    /// line main writes last (a game function's error keeps the game's code, as on the VM).
    /// </summary>
    private static FrogModRunResult Outcome(FrogModRunner asked, NativeBuild build, FrogModHostChannel channel,
        int exitCode, string errorText)
    {
        if (channel.Broken is { } broken)
            return new FrogModRunResult(asked, asked, null, "FLET9001", broken, build.FromCache);
        if (exitCode == 0)
            return new FrogModRunResult(asked, asked, null, null, null, build.FromCache);
        MatchCollection failures = Regex.Matches(errorText, @"^(?<code>[^\s:]+): (?<message>.*)$", RegexOptions.Multiline);
        return failures.Count > 0 && exitCode == 2
            ? new FrogModRunResult(asked, asked, null, failures[^1].Groups["code"].Value,
                failures[^1].Groups["message"].Value.TrimEnd(), build.FromCache)
            : new FrogModRunResult(asked, asked, null, "FLET9001",
                $"the native mod stopped with exit code {exitCode}: {errorText.Trim()}", build.FromCache);
    }

    /// <summary>
    /// A native mod's process: on Windows started confined (<see cref="FrogModWindowsSandbox"/>), elsewhere a plain
    /// process that confines itself first thing (<see cref="ConfinementSource"/>). Either way it has no variable but
    /// what the C runtime needs to start (<c>SystemRoot</c> on Windows), and its input carries only the game's replies
    /// to its calls.
    /// </summary>
    private static IModProcess StartNative(string binary, string folder, long memoryLimit)
    {
        if (OperatingSystem.IsWindows())
            return new SandboxedProcess(FrogModWindowsSandbox.Start(binary, folder, memoryLimit));
        ProcessStartInfo info = new(binary)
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
        Process process = Process.Start(info) ?? throw new FrogPackageException($"Cannot start {binary}.");
        return new PlainProcess(process);
    }

    private interface IModProcess : IDisposable
    {
        StreamReader StandardOutput { get; }
        StreamReader StandardError { get; }
        Stream StandardInput { get; }
        Task WaitForExitAsync(CancellationToken cancellationToken);
        void Kill();
        int ExitCode { get; }
    }

    private sealed class PlainProcess(Process process) : IModProcess
    {
        public StreamReader StandardOutput => process.StandardOutput;
        public StreamReader StandardError => process.StandardError;
        public Stream StandardInput => process.StandardInput.BaseStream;
        public Task WaitForExitAsync(CancellationToken cancellationToken) => process.WaitForExitAsync(cancellationToken);
        public void Kill() => process.Kill(entireProcessTree: true);
        public int ExitCode => process.ExitCode;
        public void Dispose() => process.Dispose();
    }

    [SupportedOSPlatform("windows")]
    private sealed class SandboxedProcess(FrogModWindowsSandbox sandbox) : IModProcess
    {
        public StreamReader StandardOutput => sandbox.StandardOutput;
        public StreamReader StandardError => sandbox.StandardError;
        public Stream StandardInput => sandbox.StandardInput;
        public Task WaitForExitAsync(CancellationToken cancellationToken) => sandbox.WaitForExitAsync(cancellationToken);
        public void Kill() => sandbox.Kill();
        public int ExitCode => sandbox.ExitCode;
        public void Dispose() => sandbox.Dispose();
    }

    /// <summary>
    /// The program's main, appended to the emitted unit: the process confines itself (<see cref="ConfinementSource"/>),
    /// then runs the top-level code and reports its error if any. A process that cannot confine itself runs nothing.
    /// </summary>
    private static string MainSource(string program, long memoryLimit, int batch) =>
        ConfinementSource(memoryLimit) + HostSource(batch) + $$"""

        /* ───── Added by the mod runner: the mod's main. ───── */
        int main(void) {
        #if defined(_WIN32)
            _setmode(_fileno(stdin), _O_BINARY);
            _setmode(_fileno(stderr), _O_BINARY);
        #endif
            if (froglet_mod_confine() != 0) {
                fprintf(stderr, "{{ConfinementCode}}: this system refused to confine the mod's process\n");
                return 2;
            }
            FrogletStatus status = FROGLET_OK;
            {{program}}(&status);
            /* The calls still queued ran before whatever failed after them, so their error is the one to report. */
            FrogletStatus queued = FROGLET_OK;
            froglet_host_flush(&queued);
            if (queued.code != NULL)
                status = queued;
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
    /// The mod's side of its calls into the game (<see cref="FletCCompiler.HostCalls"/>), over the process's standard
    /// error (frames to the game) and input (the game's replies); its output stays its printed text. A frame is
    /// <c>0x1E</c>, a kind, a 32-bit little-endian length and that many bytes:
    /// <list type="bullet">
    /// <item><c>C</c> a call whose result the mod waits for, <c>V</c> a call that returns nothing, queued: a 16-bit name
    /// length, the name in UTF-8, a count, then the values; <c>F</c> (empty) sends the queue and waits.</item>
    /// <item>A value is <c>n</c>; <c>b</c> and a byte; <c>i</c> or <c>f</c> and 8 bytes (an Int, a Float's bits); or
    /// <c>s</c>, a 32-bit count and that many UTF-16 code units, so every string crosses unchanged.</item>
    /// <item>The reply to <c>C</c> and <c>F</c> is <c>r</c> and a value, or <c>e</c>, then the error's code and message,
    /// each a 32-bit length and UTF-8. The error of a queued call is the reply to the next <c>C</c> or <c>F</c>; the game
    /// runs none of the calls queued after it.</item>
    /// </list>
    /// The queue is sent when it holds <paramref name="batch"/> calls or 64 KiB, before a call that returns a value,
    /// before a print and at the end. Text on standard error that is not a frame (the final error, a runtime's
    /// complaint) ends the frames.
    /// </summary>
    private static string HostSource(int batch) => $$"""

        /* ───── Added by the mod runner: calls into the game, over standard error and input. ───── */
        #include <stdio.h>
        #include <stdlib.h>
        #include <string.h>
        #if defined(_WIN32)
        #include <fcntl.h>
        #include <io.h>
        #endif

        #define FROGLET_HOST_BATCH {{batch}}
        #define FROGLET_HOST_QUEUE_BYTES 65536u
        static unsigned char *froglet_host_queue;
        static size_t froglet_host_queued, froglet_host_capacity;
        static int froglet_host_queued_calls;

        static int froglet_host_reserve(size_t more) {
            if (froglet_host_queued + more <= froglet_host_capacity)
                return 1;
            size_t capacity = froglet_host_capacity == 0 ? 4096u : froglet_host_capacity;
            while (capacity < froglet_host_queued + more)
                capacity *= 2;
            unsigned char *grown = (unsigned char *)realloc(froglet_host_queue, capacity);
            if (grown == NULL)
                return 0;
            froglet_host_queue = grown;
            froglet_host_capacity = capacity;
            return 1;
        }

        static void froglet_host_put(const void *bytes, size_t length) {
            memcpy(froglet_host_queue + froglet_host_queued, bytes, length);
            froglet_host_queued += length;
        }

        static void froglet_host_put_le(uint64_t value, int bytes) {
            for (int at = 0; at < bytes; at++)
                froglet_host_queue[froglet_host_queued++] = (unsigned char)(value >> (8 * at));
        }

        static size_t froglet_host_value_size(FrogletValue value) {
            switch (value.kind) {
            case FROGLET_BOOL: return 2;
            case FROGLET_INTEGER: case FROGLET_FLOAT: return 9;
            case FROGLET_STRING: return 5 + 2 * (size_t)froglet_as_text(value)->length;
            default: return 1;
            }
        }

        static void froglet_host_put_value(FrogletValue value) {
            switch (value.kind) {
            case FROGLET_BOOL:
                froglet_host_put("b", 1);
                froglet_host_put_le(froglet_as_bool(value) ? 1u : 0u, 1);
                break;
            case FROGLET_INTEGER:
                froglet_host_put("i", 1);
                froglet_host_put_le(value.payload.bits, 8);
                break;
            case FROGLET_FLOAT:
                froglet_host_put("f", 1);
                froglet_host_put_le(value.payload.bits, 8);
                break;
            case FROGLET_STRING: {
                const FrogletString *text = froglet_as_text(value);
                froglet_host_put("s", 1);
                froglet_host_put_le((uint64_t)text->length, 4);
                for (int64_t index = 0; index < text->length; index++)
                    froglet_host_put_le(froglet_text_unit(text, index), 2);
                break;
            }
            default:
                froglet_host_put("n", 1);
                break;
            }
        }

        /* Queues one frame; 0 when memory or a size runs out. */
        static int froglet_host_frame(char kind, const char *name, int32_t count, const FrogletValue *arguments) {
            size_t name_length = name != NULL ? strlen(name) : 0;
            size_t size = name != NULL ? 3 + name_length : 0;
            for (int32_t index = 0; index < count; index++) {
                if (arguments[index].kind != FROGLET_NULL && arguments[index].kind != FROGLET_BOOL &&
                    arguments[index].kind != FROGLET_INTEGER && arguments[index].kind != FROGLET_FLOAT &&
                    arguments[index].kind != FROGLET_STRING)
                    return 0;
                size += froglet_host_value_size(arguments[index]);
            }
            if (name_length > 0xFFFFu || count > 255 || size > 0x7FFFFFFFu || !froglet_host_reserve(6 + size))
                return 0;
            froglet_host_put("\x1E", 1);
            froglet_host_put(&kind, 1);
            froglet_host_put_le(size, 4);
            if (name != NULL) {
                froglet_host_put_le(name_length, 2);
                froglet_host_put(name, name_length);
                froglet_host_put_le((uint64_t)count, 1);
                for (int32_t index = 0; index < count; index++)
                    froglet_host_put_value(arguments[index]);
            }
            return 1;
        }

        static int froglet_host_send(void) {
            size_t length = froglet_host_queued;
            froglet_host_queued = 0;
            froglet_host_queued_calls = 0;
            if (length == 0)
                return 1;
            return fwrite(froglet_host_queue, 1, length, stderr) == length && fflush(stderr) == 0;
        }

        static int froglet_host_read(void *bytes, size_t length) {
            return length == 0 || fread(bytes, 1, length, stdin) == length;
        }

        static int froglet_host_read_le(uint64_t *value, int bytes) {
            unsigned char buffer[8];
            if (!froglet_host_read(buffer, (size_t)bytes))
                return 0;
            *value = 0;
            for (int at = 0; at < bytes; at++)
                *value |= (uint64_t)buffer[at] << (8 * at);
            return 1;
        }

        static void froglet_host_lost(FrogletStatus *status) {
            froglet_fail(status, "FLET9001", "The game closed the channel of the mod's calls.");
        }

        static FrogletValue froglet_host_read_value(FrogletStatus *status) {
            unsigned char tag;
            uint64_t bits;
            if (!froglet_host_read(&tag, 1)) {
                froglet_host_lost(status);
                return froglet_null();
            }
            switch (tag) {
            case 'n':
                return froglet_null();
            case 'b':
                if (!froglet_host_read_le(&bits, 1)) break;
                return froglet_from_bool(bits != 0);
            case 'i':
                if (!froglet_host_read_le(&bits, 8)) break;
                return froglet_from_i64((int64_t)bits);
            case 'f': {
                if (!froglet_host_read_le(&bits, 8)) break;
                FrogletValue value = froglet_from_i64(0);
                value.payload.bits = bits;
                value.kind = FROGLET_FLOAT;
                return value;
            }
            case 's': {
                uint64_t length;
                if (!froglet_host_read_le(&length, 4)) break;
                if ((int64_t)length > FROGLET_TEXT_MAX_LENGTH) break;
                if (length == 0)
                    return froglet_text_empty();
                uint16_t *units = (uint16_t *)malloc((size_t)length * 2);
                if (units == NULL) {
                    froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A string from the game did not fit in memory.");
                    return froglet_null();
                }
                int wide = 0;
                for (uint64_t index = 0; index < length; index++) {
                    if (!froglet_host_read_le(&bits, 2)) {
                        free(units);
                        froglet_host_lost(status);
                        return froglet_null();
                    }
                    units[index] = (uint16_t)bits;
                    if (bits > 0xFFu)
                        wide = 1;
                }
                FrogletString *text = froglet_text_allocate((int64_t)length, wide, status);
                if (text != NULL) {
                    for (uint64_t index = 0; index < length; index++) {
                        if (wide)
                            froglet_text_wide_units(text)[index] = units[index];
                        else
                            froglet_text_bytes(text)[index] = (uint8_t)units[index];
                    }
                    text->length = (int64_t)length;
                }
                free(units);
                return text != NULL ? froglet_from_text(text) : froglet_null();
            }
            default:
                break;
            }
            froglet_host_lost(status);
            return froglet_null();
        }

        static char *froglet_host_read_text(void) {
            uint64_t length;
            if (!froglet_host_read_le(&length, 4) || length > (1u << 20))
                return NULL;
            char *text = (char *)malloc((size_t)length + 1);
            if (text == NULL || !froglet_host_read(text, (size_t)length)) {
                free(text);
                return NULL;
            }
            text[length] = '\0';
            return text;
        }

        /* The game's reply: a value, or its error put in the status (code and message kept until the end). */
        static FrogletValue froglet_host_reply(FrogletStatus *status) {
            unsigned char kind;
            if (!froglet_host_send() || !froglet_host_read(&kind, 1)) {
                froglet_host_lost(status);
                return froglet_null();
            }
            if (kind == 'r')
                return froglet_host_read_value(status);
            if (kind == 'e') {
                char *code = froglet_host_read_text();
                char *message = code != NULL ? froglet_host_read_text() : NULL;
                if (message == NULL) {
                    free(code);
                    froglet_host_lost(status);
                } else {
                    froglet_fail(status, code, message);
                }
                return froglet_null();
            }
            froglet_host_lost(status);
            return froglet_null();
        }

        void froglet_host_flush(FrogletStatus *status) {
            if (froglet_host_queued_calls == 0)
                return;
            if (!froglet_host_frame('F', NULL, 0, NULL)) {
                froglet_fail(status, FROGLET_OUT_OF_MEMORY, "The mod's calls into the game did not fit in memory.");
                return;
            }
            FrogletValue ignored = froglet_host_reply(status);
            (void)ignored;
        }

        void froglet_host_call_void(const char *name, int32_t count, const FrogletValue *arguments, FrogletStatus *status) {
            if (!froglet_host_frame('V', name, count, arguments)) {
                froglet_fail(status, FROGLET_OUT_OF_MEMORY, "The mod's calls into the game did not fit in memory.");
                return;
            }
            if (++froglet_host_queued_calls >= FROGLET_HOST_BATCH || froglet_host_queued >= FROGLET_HOST_QUEUE_BYTES)
                froglet_host_flush(status);
        }

        FrogletValue froglet_host_call(const char *name, int32_t count, const FrogletValue *arguments, FrogletStatus *status) {
            if (!froglet_host_frame('C', name, count, arguments)) {
                froglet_fail(status, FROGLET_OUT_OF_MEMORY, "The mod's calls into the game did not fit in memory.");
                return froglet_null();
            }
            return froglet_host_reply(status);
        }

        """;

    /// <summary>The process of a native mod could not confine itself, so it ran nothing.</summary>
    public const string ConfinementCode = "FLET6031";

    /// <summary>
    /// <c>froglet_mod_confine()</c>, which a native mod's process calls before any of the mod's code. It is the
    /// generated program's own code, never the mod's, and it can only take rights away.
    /// <list type="bullet">
    /// <item>Linux: no new privileges; an address-space limit of <paramref name="memoryLimit"/> bytes; Landlock (where
    /// the kernel has it) handling every filesystem access and allowing none; then a seccomp filter that lets through
    /// only what a computation and its output need (write, read from standard input where the game's replies come,
    /// memory, futex, signals' return, exit, the clock, random bytes, fstat, close, lseek) and fails every other call
    /// with EPERM: no open, no socket, no exec, no fork, no
    /// ptrace. A call through another ABI (32-bit x86 on x86-64) kills the process; on another architecture than
    /// x86-64 or arm64 the process refuses to run.</item>
    /// <item>macOS: the address-space limit, then the system sandbox's pure-computation profile.</item>
    /// <item>Windows: a process cannot take its own rights away there, so the runner starts it confined
    /// (<see cref="FrogModWindowsSandbox"/>); the process only checks that it is: in an AppContainer and in a job.
    /// Started any other way, it refuses to run.</item>
    /// <item>Any other system: the process refuses to run.</item>
    /// </list>
    /// </summary>
    public static string ConfinementSource(long memoryLimit) => $$"""

        /* ───── Added by the mod runner: the process confines itself before the mod runs. ───── */
        #define FROGLET_MOD_MEMORY_LIMIT {{memoryLimit}}LL
        #if defined(__linux__)
        #include <errno.h>
        #include <stddef.h>
        #include <sys/prctl.h>
        #include <sys/resource.h>
        #include <sys/syscall.h>
        #include <unistd.h>
        #include <linux/audit.h>
        #include <linux/filter.h>
        #include <linux/seccomp.h>
        #if __has_include(<linux/landlock.h>)
        #include <linux/landlock.h>
        #endif

        #if defined(__x86_64__)
        #define FROGLET_MOD_ARCH AUDIT_ARCH_X86_64
        #elif defined(__aarch64__)
        #define FROGLET_MOD_ARCH AUDIT_ARCH_AARCH64
        #endif

        /* Strict C11 hides syscall(); the generated unit's includes come first, so it is declared here as glibc does. */
        long syscall(long number, ...);

        #define FROGLET_MOD_ALLOW(name) \
            BPF_JUMP(BPF_JMP | BPF_JEQ | BPF_K, (name), 0, 1), BPF_STMT(BPF_RET | BPF_K, SECCOMP_RET_ALLOW)

        static void froglet_mod_landlock(void) {
        #if defined(SYS_landlock_create_ruleset) && defined(LANDLOCK_CREATE_RULESET_VERSION)
            long abi = syscall(SYS_landlock_create_ruleset, NULL, 0, LANDLOCK_CREATE_RULESET_VERSION);
            if (abi < 1)
                return; /* No Landlock: seccomp below refuses opening files anyway. */
            struct landlock_ruleset_attr attr = {0};
            attr.handled_access_fs = abi == 1 ? (1ULL << 13) - 1 : abi == 2 ? (1ULL << 14) - 1
                : abi <= 4 ? (1ULL << 15) - 1 : (1ULL << 16) - 1;
            long ruleset = syscall(SYS_landlock_create_ruleset, &attr, sizeof attr, 0);
            if (ruleset < 0)
                return;
            syscall(SYS_landlock_restrict_self, ruleset, 0);
            close((int)ruleset);
        #endif
        }

        static int froglet_mod_confine(void) {
        #if !defined(FROGLET_MOD_ARCH)
            return -1;
        #else
            struct rlimit memory = { (rlim_t)FROGLET_MOD_MEMORY_LIMIT, (rlim_t)FROGLET_MOD_MEMORY_LIMIT };
            if (setrlimit(RLIMIT_AS, &memory) != 0)
                return -1;
            struct rlimit processes = { 0, 0 };
            setrlimit(RLIMIT_NPROC, &processes);
            if (prctl(PR_SET_NO_NEW_PRIVS, 1, 0, 0, 0) != 0)
                return -1;
            froglet_mod_landlock();
            struct sock_filter filter[] = {
                BPF_STMT(BPF_LD | BPF_W | BPF_ABS, offsetof(struct seccomp_data, arch)),
                BPF_JUMP(BPF_JMP | BPF_JEQ | BPF_K, FROGLET_MOD_ARCH, 1, 0),
                BPF_STMT(BPF_RET | BPF_K, SECCOMP_RET_KILL_PROCESS),
                BPF_STMT(BPF_LD | BPF_W | BPF_ABS, offsetof(struct seccomp_data, nr)),
                /* read only from standard input, where the game's replies come (the low word of the first argument). */
                BPF_JUMP(BPF_JMP | BPF_JEQ | BPF_K, SYS_read, 0, 4),
                BPF_STMT(BPF_LD | BPF_W | BPF_ABS, offsetof(struct seccomp_data, args[0])),
                BPF_JUMP(BPF_JMP | BPF_JEQ | BPF_K, 0, 0, 1),
                BPF_STMT(BPF_RET | BPF_K, SECCOMP_RET_ALLOW),
                BPF_STMT(BPF_RET | BPF_K, SECCOMP_RET_ERRNO | (EPERM & SECCOMP_RET_DATA)),
                FROGLET_MOD_ALLOW(SYS_write),
                FROGLET_MOD_ALLOW(SYS_writev),
                FROGLET_MOD_ALLOW(SYS_brk),
                FROGLET_MOD_ALLOW(SYS_mmap),
                FROGLET_MOD_ALLOW(SYS_munmap),
                FROGLET_MOD_ALLOW(SYS_mremap),
                FROGLET_MOD_ALLOW(SYS_mprotect),
                FROGLET_MOD_ALLOW(SYS_madvise),
                FROGLET_MOD_ALLOW(SYS_futex),
                FROGLET_MOD_ALLOW(SYS_rt_sigprocmask),
                FROGLET_MOD_ALLOW(SYS_rt_sigreturn),
                FROGLET_MOD_ALLOW(SYS_getrandom),
                FROGLET_MOD_ALLOW(SYS_clock_gettime),
                FROGLET_MOD_ALLOW(SYS_close),
                FROGLET_MOD_ALLOW(SYS_lseek),
        #if defined(SYS_fstat)
                FROGLET_MOD_ALLOW(SYS_fstat),
        #endif
        #if defined(SYS_newfstatat)
                FROGLET_MOD_ALLOW(SYS_newfstatat),
        #endif
                FROGLET_MOD_ALLOW(SYS_exit),
                FROGLET_MOD_ALLOW(SYS_exit_group),
                BPF_STMT(BPF_RET | BPF_K, SECCOMP_RET_ERRNO | (EPERM & SECCOMP_RET_DATA)),
            };
            struct sock_fprog program = { (unsigned short)(sizeof filter / sizeof filter[0]), filter };
            return prctl(PR_SET_SECCOMP, SECCOMP_MODE_FILTER, &program, 0, 0) == 0 ? 0 : -1;
        #endif
        }
        #elif defined(__APPLE__)
        #include <sys/resource.h>
        #pragma clang diagnostic push
        #pragma clang diagnostic ignored "-Wdeprecated-declarations"
        #include <sandbox.h>
        static int froglet_mod_confine(void) {
            struct rlimit memory = { (rlim_t)FROGLET_MOD_MEMORY_LIMIT, (rlim_t)FROGLET_MOD_MEMORY_LIMIT };
            setrlimit(RLIMIT_AS, &memory);
            char *error = NULL;
            int result = sandbox_init(kSBXProfilePureComputation, SANDBOX_NAMED, &error);
            if (error != NULL)
                sandbox_free_error(error);
            return result;
        }
        #pragma clang diagnostic pop
        #elif defined(_WIN32)
        #define WIN32_LEAN_AND_MEAN
        #include <windows.h>
        #if defined(_MSC_VER)
        #pragma comment(lib, "advapi32.lib")
        #endif
        static int froglet_mod_confine(void) {
            HANDLE token = NULL;
            DWORD container = 0, length = 0;
            BOOL in_job = FALSE;
            if (!OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &token))
                return -1;
            BOOL known = GetTokenInformation(token, TokenIsAppContainer, &container, sizeof container, &length);
            CloseHandle(token);
            if (!known || container == 0)
                return -1;
            return IsProcessInJob(GetCurrentProcess(), NULL, &in_job) && in_job ? 0 : -1;
        }
        #else
        static int froglet_mod_confine(void) { return -1; }
        #endif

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
