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
        FrogModPolicy policy,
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
        string source = emitted.Source + MainSource(emitted.EntryPointName!, policy.MaxMemoryBytes);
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
            Task<string> error = process.StandardError.ReadToEndAsync(CancellationToken.None);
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

    /// <summary>
    /// A native mod's process: on Windows started confined (<see cref="FrogModWindowsSandbox"/>), elsewhere a plain
    /// process that confines itself first thing (<see cref="ConfinementSource"/>). Either way it has no variable but
    /// what the C runtime needs to start (<c>SystemRoot</c> on Windows) and its input is at its end.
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
        process.StandardInput.Close();
        return new PlainProcess(process);
    }

    private interface IModProcess : IDisposable
    {
        StreamReader StandardOutput { get; }
        StreamReader StandardError { get; }
        Task WaitForExitAsync(CancellationToken cancellationToken);
        void Kill();
        int ExitCode { get; }
    }

    private sealed class PlainProcess(Process process) : IModProcess
    {
        public StreamReader StandardOutput => process.StandardOutput;
        public StreamReader StandardError => process.StandardError;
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
        public Task WaitForExitAsync(CancellationToken cancellationToken) => sandbox.WaitForExitAsync(cancellationToken);
        public void Kill() => sandbox.Kill();
        public int ExitCode => sandbox.ExitCode;
        public void Dispose() => sandbox.Dispose();
    }

    /// <summary>
    /// The program's main, appended to the emitted unit: the process confines itself (<see cref="ConfinementSource"/>),
    /// then runs the top-level code and reports its error if any. A process that cannot confine itself runs nothing.
    /// </summary>
    private static string MainSource(string program, long memoryLimit) => ConfinementSource(memoryLimit) + $$"""

        /* ───── Added by the mod runner: the mod's main. ───── */
        #include <stdio.h>

        int main(void) {
            if (froglet_mod_confine() != 0) {
                fprintf(stderr, "{{ConfinementCode}}: this system refused to confine the mod's process\n");
                return 2;
            }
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

    /// <summary>The process of a native mod could not confine itself, so it ran nothing.</summary>
    public const string ConfinementCode = "FLET6031";

    /// <summary>
    /// <c>froglet_mod_confine()</c>, which a native mod's process calls before any of the mod's code. It is the
    /// generated program's own code, never the mod's, and it can only take rights away.
    /// <list type="bullet">
    /// <item>Linux: no new privileges; an address-space limit of <paramref name="memoryLimit"/> bytes; Landlock (where
    /// the kernel has it) handling every filesystem access and allowing none; then a seccomp filter that lets through
    /// only what a computation and its output need (write, memory, futex, signals' return, exit, the clock, random
    /// bytes, fstat, close, lseek) and fails every other call with EPERM: no open, no socket, no exec, no fork, no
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
