using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Runs one Froglet program that calls a foreign library on the three tiers — the virtual machine, the typed IL
/// tier and a native binary built by the C backend (the CCMEL runtime) — and gives each run's whole transcript:
/// what the program printed, then <c>ok &lt;result&gt;</c> or <c>error &lt;code&gt;</c>. A foreign-library test
/// asserts the three transcripts are one.
/// </summary>
/// <remarks>
/// The native binary is built with AddressSanitizer and UndefinedBehaviorSanitizer where the C compiler has them
/// (<see cref="ForeignToolchains.SanitizerArguments"/>; MinGW's gcc has neither), UB aborting rather than being
/// reported and carried on from, and always with the runtime's allocation tracking: a Froglet cell still alive
/// once the entry point has returned is a failure (<c>leaked N</c>), as is any sanitizer report. On Linux ASan
/// includes LeakSanitizer, so a C string the emitted code forgot to free fails the run too; macOS has no
/// LeakSanitizer.
/// </remarks>
internal sealed class ForeignLibraryHarness
{
    private readonly Action<FletNativeLibraryOptions> _configure;
    private readonly StringWriter _output = new();

    /// <param name="configure">Maps the program's logical library names to files, as a package manager would.</param>
    /// <param name="nativeLinkArguments">
    /// What the native binary links instead of the host's mapping, when it differs — a Rust staticlib and the
    /// system libraries it needs, where the VM and IL load the cdylib. Null links what the host maps.
    /// </param>
    public ForeignLibraryHarness(Action<FletNativeLibraryOptions>? configure = null,
        IReadOnlyList<string>? nativeLinkArguments = null)
    {
        _configure = configure ?? (_ => { });
        NativeLinkArguments = nativeLinkArguments;
        Host = CreateHost();
    }

    public FletHost Host { get; }

    public IReadOnlyList<string>? NativeLinkArguments { get; }

    /// <summary>
    /// The VM's instruction budget for one <c>kernel</c> call (the IL and C tiers have none); the default unless a
    /// library's own tests do more work in one call, such as hashing.
    /// </summary>
    public long VirtualMachineBudget { get; init; } = FletExecutionOptions.DefaultInstructionBudget;

    public FletHost CreateHost() => new FletHostBuilder()
        .AddModule(new StandardFletModule(_output), exposeGlobally: true)
        .AllowNativeLibraries(_configure)
        .Build();

    public BytecodeModule Compile(string source, string fileName = "foreign.flet")
    {
        FletCompilationResult compilation = FletCompilation.Create(source, fileName).Compile(Host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        return compilation.Module!;
    }

    /// <summary>The three transcripts of <c>kernel(argument)</c>, which must be one; that one is returned.</summary>
    public string RunEverywhere(string source, long argument = 1) => RunEverywhereIn(source, "foreign.flet", argument);

    /// <summary>
    /// <see cref="RunEverywhere"/> for a program compiled as if it were the file <paramref name="path"/>, so its
    /// <c>include</c> lines and the folder's <c>project.pad</c> apply; nothing is written there.
    /// </summary>
    public string RunEverywhereIn(string source, string path, long argument = 1)
    {
        BytecodeModule module = Compile(source, path);
        string vm = RunOnVirtualMachine(module, argument);
        string il = RunOnIl(module, argument);
        Assert.Equal(vm, il);
        string native = RunNatively(module, argument);
        Assert.Equal(vm, native);
        return vm;
    }

    public string RunOnVirtualMachine(BytecodeModule module, long argument)
    {
        _output.GetStringBuilder().Clear();
        using FletVirtualMachine machine = new(module, Host);
        FletExecutionOptions options = new() { InstructionBudget = VirtualMachineBudget };
        FletExecutionResult initialization = machine.Execute(options);
        if (!initialization.IsSuccess)
            return Transcript($"error {initialization.Error?.Code}");
        FletExecutionResult call = machine.InvokeFunction("kernel", [FletValue.FromInteger(argument)], options);
        return Transcript(call.IsSuccess ? Format(call.Value) : $"error {call.Error?.Code}");
    }

    public string RunOnIl(BytecodeModule module, long argument)
    {
        FletIlCompilationResult compiled = new FletIlCompiler(module, Host).CompileFunction("kernel");
        Assert.True(compiled.IsSuccess, compiled.FailureReason);
        _output.GetStringBuilder().Clear();
        try
        {
            object? result = compiled.Function!.Invoke(argument);
            return Transcript(result switch
            {
                long integer => $"ok {integer}",
                bool flag => $"ok {(flag ? "true" : "false")}",
                double number => $"ok {FletValue.FromFloat(number).ToDisplayString()}",
                string text => $"ok {text}",
                null => "ok null",
                _ => $"ok {result}"
            });
        }
        catch (TargetInvocationException exception) when (exception.InnerException is not null)
        {
            return Transcript($"error {IlDynamicOperations.GetExceptionValue(exception.InnerException).AsError().Code}");
        }
    }

    public string RunNatively(BytecodeModule module, long argument)
    {
        string compiler = ForeignToolchains.CCompiler
            ?? throw new InvalidOperationException("A native run needs a C compiler; the test should have skipped.");
        FletCCompilationResult emitted = new FletCCompiler(module, Host).CompileFunction("kernel");
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());
        string returnType = module.Functions.First(function => function.Name == "kernel").ReturnTypeName switch
        {
            "Bool" => "bool",
            _ => "int64_t"
        };
        string print = returnType == "bool"
            ? "printf(\"ok %s\\n\", result ? \"true\" : \"false\");"
            : "printf(\"ok %lld\\n\", (long long)result);";

        return BuildAndRun(compiler, emitted, $$"""
            #include "froglet-rt.h"
            #include <stdio.h>
            #include <stdlib.h>
            {{returnType}} {{emitted.EntryPointName}}(int64_t, FrogletStatus *);
            int main(int argc, char **argv) {
                (void)argc;
                FrogletStatus status = FROGLET_OK;
                {{returnType}} result = {{emitted.EntryPointName}}(atoll(argv[1]), &status);
                fflush(stdout);
                if (froglet_live_cells != 0) {
                    printf("leaked %llu\n", (unsigned long long)froglet_live_cells);
                    return 0;
                }
                froglet_pool_drain();
                if (status.code != NULL) {
                    printf("error %s\n", status.code);
                    return 0;
                }
                {{print}}
                return 0;
            }
            """, [argument.ToString()]);
    }

    // ------------------------------------------------------------------------------------------ whole programs

    /// <summary>
    /// The three transcripts of a whole program, as <c>frog run --vm</c>, <c>--il</c> and <c>--native</c> run it: its
    /// top-level code, then <paramref name="entryFunction"/> when one is named (a project's
    /// <c>startup { function = main }</c>); what it printed, then <c>ok</c> or <c>error &lt;code&gt;</c>. The three must
    /// be one; that one is returned. A program here is what a reader runs: an example of a page or of a folder.
    /// </summary>
    public string RunProgramEverywhereIn(string source, string path, string? entryFunction = null)
    {
        BytecodeModule module = Compile(source, path);
        string vm = RunProgramOnVirtualMachine(module, entryFunction);
        string il = RunProgramOnIl(module, entryFunction);
        Assert.True(vm == il, $"The IL tier printed something else than the VM.{Environment.NewLine}--- vm ---{Environment.NewLine}{vm}{Environment.NewLine}--- il ---{Environment.NewLine}{il}");
        string native = RunProgramNatively(module, entryFunction);
        Assert.True(vm == native, $"The native tier printed something else than the VM.{Environment.NewLine}--- vm ---{Environment.NewLine}{vm}{Environment.NewLine}--- native ---{Environment.NewLine}{native}");
        return vm;
    }

    /// <summary>The program's top-level code, then its entry function, on the virtual machine.</summary>
    public string RunProgramOnVirtualMachine(BytecodeModule module, string? entryFunction)
    {
        _output.GetStringBuilder().Clear();
        using FletVirtualMachine machine = new(module, Host);
        FletExecutionOptions options = new() { InstructionBudget = VirtualMachineBudget };
        FletExecutionResult run = machine.Execute(options);
        if (run.IsSuccess && entryFunction is not null)
            run = machine.InvokeFunction(entryFunction, ReadOnlySpan<FletValue>.Empty, options);
        return Transcript(run.IsSuccess ? "ok" : $"error {run.Error?.Code}");
    }

    /// <summary>The program on the typed IL tier, compiled as a module (its top-level code and the entry function).</summary>
    public string RunProgramOnIl(BytecodeModule module, string? entryFunction)
    {
        FletIlModuleCompilationResult compiled = new FletIlCompiler(module, Host).CompileModule(entryFunction);
        Assert.True(compiled.IsSuccess, "The IL tier refused the program: " + compiled.FailureReason);
        _output.GetStringBuilder().Clear();
        using FletIlCompiledModule program = compiled.Module!;
        string? failure = null;
        try
        {
            program.Initialize();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            failure = program.DescribeFailure(exception is TargetInvocationException { InnerException: { } inner } ? inner : exception,
                "program.flet").Code;
        }
        if (failure is null && entryFunction is not null)
        {
            FletExecutionResult entry = program.InvokeFunction(entryFunction, ReadOnlySpan<FletValue>.Empty);
            if (!entry.IsSuccess)
                failure = entry.Error?.Code;
        }
        return Transcript(failure is null ? "ok" : $"error {failure}");
    }

    /// <summary>
    /// The program as a native binary (<see cref="FletCCompiler.CompileProgram"/>): its top-level code, then the entry
    /// function, then the globals released; a cell still alive after that is a failure, as for a kernel. The binary is
    /// started with <paramref name="arguments"/>, which <c>canon.process.args()</c> reads from its argv.
    /// </summary>
    public string RunProgramNatively(BytecodeModule module, string? entryFunction, IReadOnlyList<string>? arguments = null)
    {
        string compiler = ForeignToolchains.CCompiler
            ?? throw new InvalidOperationException("A native run needs a C compiler (clang, gcc or cc on the PATH).");
        FletCCompilationResult emitted = new FletCCompiler(module, Host).CompileProgram(entryFunction);
        Assert.True(emitted.IsSuccess, "The C backend refused the program: " + emitted.FailureReason);
        string entry = "";
        if (entryFunction is not null)
        {
            // The entry function's C declaration: its return type, and only the status pointer as parameter.
            Match declaration = Regex.Match(emitted.Source!,
                @"^(?:FROGLET_MAYBE_UNUSED\s+)?(?:static\s+)?(?<type>[A-Za-z_][A-Za-z0-9_ \*]*?)\s*\b" +
                Regex.Escape(emitted.EntryFunctionName!) + @"\((?<parameters>[^)]*)\);", RegexOptions.Multiline);
            Assert.True(declaration.Success && declaration.Groups["parameters"].Value.Trim().StartsWith("FrogletStatus", StringComparison.Ordinal)
                && !declaration.Groups["parameters"].Value.Contains(','),
                $"The entry function '{entryFunction}' must take no parameter.");
            // Every function but the top-level entry is static: a caller in the emitted unit itself reaches it, as
            // frog run --native appends its main to the unit.
            string call = declaration.Groups["type"].Value.Trim() == "void"
                ? $"{emitted.EntryFunctionName}(status);"
                : $"(void){emitted.EntryFunctionName}(status);";
            emitted = emitted with
            {
                Source = emitted.Source + $"\nvoid flet_test_entry(FrogletStatus *status);\nvoid flet_test_entry(FrogletStatus *status) {{ {call} }}\n",
            };
            entry = "    if (status.code == NULL)\n        flet_test_entry(&status);\n";
        }
        return BuildAndRun(compiler, emitted, $$"""
            #include "froglet-rt.h"
            #include <stdio.h>
            void {{emitted.EntryPointName}}(FrogletStatus *);
            void flet_program_release(void);
            void flet_test_entry(FrogletStatus *);
            int main(int argc, char **argv) {
                (void)argc;
                (void)argv;
                FrogletStatus status = FROGLET_OK;
                {{emitted.EntryPointName}}(&status);
            {{entry}}    fflush(stdout);
                flet_program_release();
                froglet_collect_cycles();
                if (froglet_live_cells != 0) {
                    printf("leaked %llu\n", (unsigned long long)froglet_live_cells);
                    return 0;
                }
                froglet_pool_drain();
                if (status.code != NULL) {
                    printf("error %s\n", status.code);
                    return 0;
                }
                printf("ok\n");
                return 0;
            }
            """, arguments ?? []);
    }

    /// <summary>
    /// Builds the emitted unit, the runtime and <paramref name="mainSource"/> into one binary, with the sanitizers and
    /// the allocation tracking, links what the program needs, runs it with <paramref name="runArguments"/> and gives
    /// what it printed.
    /// </summary>
    private string BuildAndRun(string compiler, FletCCompilationResult emitted, string mainSource, IReadOnlyList<string> runArguments)
    {
        string work = Directory.CreateTempSubdirectory("froglet-foreign-c").FullName;
        try
        {
            File.WriteAllText(Path.Combine(work, "froglet-rt.h"), FletCCompiler.RuntimeHeaderSource);
            File.WriteAllText(Path.Combine(work, "froglet-rt.c"), FletCCompiler.RuntimeSource);
            File.WriteAllText(Path.Combine(work, "kernel.c"), emitted.Source!);
            File.WriteAllText(Path.Combine(work, "main.c"), mainSource);

            string binary = Path.Combine(work, "kernel");
            List<string> arguments =
            [
                "-std=c11", "-Wall", "-Wextra", "-Werror", "-O1", "-g",
                .. ForeignToolchains.SanitizerArguments, "-DFROGLET_TRACK_ALLOCATIONS",
                // The MSVC headers mark getenv and its kind deprecated, which -Werror would make fatal.
                .. (OperatingSystem.IsWindows() ? (string[])["-D_CRT_SECURE_NO_WARNINGS"] : []),
                "-I", work,
                Path.Combine(work, "kernel.c"), Path.Combine(work, "froglet-rt.c"), Path.Combine(work, "main.c"),
                "-o", binary
            ];
            IReadOnlyList<string> linked = NativeLinkArguments ?? Host.NativeLibraries!.GetLinkerArguments(emitted.NativeLibraries);
            arguments.AddRange(linked);
            // libm is part of the C library with MSVC, which has no m.lib; MinGW and the Unix toolchains have one.
            if (!(OperatingSystem.IsWindows() && ForeignToolchains.RustTarget is null))
                arguments.Add("-lm");
            (int exitCode, string _, string error) build = BoundedProcess.Run(compiler, arguments, work);
            Assert.True(build.exitCode == 0,
                $"The emitted C did not compile:{Environment.NewLine}{build.error}{Environment.NewLine}{emitted.Source}");

            (int exitCode, string output, string error) run = BoundedProcess.Run(binary, runArguments, work,
                environment: BoundedProcess.WindowsDllPath(linked));
            Assert.True(run.exitCode == 0,
                $"The native binary failed ({run.exitCode}):{Environment.NewLine}{run.output}{Environment.NewLine}{run.error}");
            Assert.DoesNotContain("runtime error", run.error);
            return run.output.Replace("\r\n", "\n").TrimEnd('\n');
        }
        finally
        {
            try
            {
                Directory.Delete(work, recursive: true);
            }
            catch (IOException)
            {
                // A leftover temporary directory is not a test failure.
            }
        }
    }

    private string Transcript(string result)
    {
        string printed = _output.ToString().Replace("\r\n", "\n");
        return printed + result;
    }

    private static string Format(FletValue value) => value.Kind switch
    {
        FletValueKind.Integer => $"ok {value.AsInteger()}",
        FletValueKind.Bool => $"ok {(value.AsBoolean() ? "true" : "false")}",
        FletValueKind.Null => "ok null",
        _ => $"ok {value.ToDisplayString()}"
    };
}

/// <summary>
/// The toolchains and system libraries the foreign-library tests need, looked for once per test run. Nothing
/// is ever installed or downloaded: a test whose toolchain is missing is skipped, with the reason.
/// </summary>
internal static class ForeignToolchains
{
    private static readonly Lazy<string?> CCompilerPath = new(() => FindTool(["clang", "gcc", "cc"]));
    private static readonly Lazy<string?> CppCompilerPath = new(() => FindTool(["clang++", "g++", "c++"]));
    private static readonly Lazy<string?> CargoPath = new(() => FindTool(["cargo"]));

    public static string? CCompiler => CCompilerPath.Value;

    public static string? CppCompiler => CppCompilerPath.Value;

    public static string? Cargo => CargoPath.Value;

    private static readonly Lazy<string?> RustTargetValue = new(ProbeRustTarget);
    private static readonly Lazy<bool> RustTargetInstalledValue = new(ProbeRustTargetInstalled);

    /// <summary>
    /// The target cargo builds the Rust crate for: the host's (null), except on Windows with a MinGW C compiler,
    /// whose linker cannot take the inputs an MSVC staticlib asks for (<c>kernel32.lib</c>,
    /// <c>/defaultlib:msvcrt</c>): there it is the GNU target of the same architecture.
    /// </summary>
    public static string? RustTarget => RustTargetValue.Value;

    private static string? ProbeRustTarget()
    {
        if (!OperatingSystem.IsWindows() || CCompiler is not { } compiler)
            return null;
        try
        {
            (int exitCode, string output, string _) = BoundedProcess.Run(compiler, ["-dumpmachine"], Path.GetTempPath(),
                TimeSpan.FromSeconds(30));
            if (exitCode != 0 || !output.Contains("mingw", StringComparison.OrdinalIgnoreCase))
                return null;
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return null;
        }
        return RuntimeInformation.ProcessArchitecture == Architecture.Arm64
            ? "aarch64-pc-windows-gnullvm"
            : "x86_64-pc-windows-gnu";
    }

    private static bool ProbeRustTargetInstalled()
    {
        if (RustTarget is not { } target)
            return true;
        if (FindTool(["rustc"]) is not { } rustc)
            return false;
        try
        {
            (int exitCode, string output, string _) = BoundedProcess.Run(rustc,
                ["--print", "target-libdir", "--target", target], Path.GetTempPath(), TimeSpan.FromSeconds(30));
            string directory = output.Trim();
            return exitCode == 0 && Directory.Exists(directory) && Directory.EnumerateFiles(directory).Any();
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>
    /// The sanitizers of the native runs: ASan and UBSan, UB aborting, where the C compiler builds and runs a
    /// program with them; none where it cannot (MinGW's gcc ships neither). The runtime's allocation tracking
    /// still fails a run that leaks a Froglet cell, and the test <c>NativeRunsAreUnderTheSanitizers…</c> is
    /// skipped with the reason, so a run without them says so.
    /// </summary>
    public static IReadOnlyList<string> SanitizerArguments => CCompiler is { } compiler ? SanitizersFor(compiler) : [];

    /// <summary>The sanitizer flags <paramref name="compiler"/> can build and run with (<see cref="CSanitizers"/>).</summary>
    public static IReadOnlyList<string> SanitizersFor(string compiler) =>
        CSanitizers.For(compiler, "-fsanitize=address,undefined", "-fno-sanitize-recover=all");

    /// <summary>Why a test that needs these cannot run here, or null when it can.</summary>
    public static string? MissingReason(ForeignRequirement requirement)
    {
        List<string> missing = [];
        if (CCompiler is null)
            missing.Add("a C compiler (clang, gcc or cc)");
        if (requirement.HasFlag(ForeignRequirement.CppCompiler) && CppCompiler is null)
            missing.Add("a C++ compiler (clang++ or g++)");
        if (requirement.HasFlag(ForeignRequirement.Cargo) && Cargo is null)
            missing.Add("cargo");
        else if (requirement.HasFlag(ForeignRequirement.Cargo) && !RustTargetInstalledValue.Value)
            missing.Add($"the Rust standard library for {RustTarget} (rustup target add {RustTarget}), the target a MinGW C compiler links");
        if (requirement.HasFlag(ForeignRequirement.Sanitizers) && CCompiler is not null && SanitizerArguments.Count == 0)
            missing.Add($"ASan and UBSan in the C compiler ({CCompiler} builds or runs nothing with them, so the native runs go without them)");
        foreach ((ForeignRequirement flag, string library) in SystemLibraries)
        {
            if (requirement.HasFlag(flag) && !CanLoad(library))
                missing.Add($"the system library '{library}'");
            else if (requirement.HasFlag(flag) && CCompiler is not null && !CanLink(library))
                missing.Add($"a library the C compiler links for '{library}' (-l{library}; with MinGW, lib{library}.dll.a), which the native tier needs");
        }
        return missing.Count == 0 ? null : $"Needs {string.Join(", ", missing)}, not found on this machine.";
    }

    private static readonly (ForeignRequirement Flag, string Library)[] SystemLibraries =
    [
        (ForeignRequirement.Sqlite, "sqlite3"),
        (ForeignRequirement.Zlib, "z"),
        (ForeignRequirement.Curl, "curl")
    ];

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> Linkable = new(StringComparer.Ordinal);

    /// <summary>Whether the C compiler links a program against <paramref name="logicalName"/>, probed once.</summary>
    private static bool CanLink(string logicalName) => Linkable.GetOrAdd(logicalName, library =>
    {
        string work = Directory.CreateTempSubdirectory("froglet-link").FullName;
        try
        {
            string source = Path.Combine(work, "probe.c");
            File.WriteAllText(source, "int main(void) { return 0; }\n");
            FletNativeLibraries libraries = new FletHostBuilder().AllowNativeLibraries().Build().NativeLibraries!;
            return BoundedProcess.Run(CCompiler!, [source, "-o", Path.Combine(work, "probe"),
                .. libraries.GetLinkerArguments([library])], work, TimeSpan.FromSeconds(60)).ExitCode == 0;
        }
        catch (Exception exception) when (
            exception is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return false;
        }
        finally
        {
            try
            {
                Directory.Delete(work, recursive: true);
            }
            catch (IOException)
            {
                // A leftover temporary directory is not a test failure.
            }
        }
    });

    private static bool CanLoad(string logicalName)
    {
        FletNativeLibraries libraries = new FletHostBuilder().AllowNativeLibraries().Build().NativeLibraries!;
        foreach (string candidate in libraries.GetCandidates(logicalName))
        {
            if (NativeLibrary.TryLoad(candidate, out _))
                return true;
        }
        return false;
    }

    internal static string? FindTool(IEnumerable<string> candidates)
    {
        foreach (string candidate in candidates)
        {
            try
            {
                if (BoundedProcess.Run(candidate, ["--version"], Path.GetTempPath(), TimeSpan.FromSeconds(30)).ExitCode == 0)
                    return candidate;
            }
            catch (Exception exception) when (
                exception is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException)
            {
                // Not installed, or not executable here; try the next one.
            }
        }
        return null;
    }
}

/// <summary>What a foreign-library test needs beyond the C compiler every one of them needs.</summary>
[Flags]
internal enum ForeignRequirement
{
    CCompiler = 0,
    CppCompiler = 1,
    Cargo = 2,
    Sqlite = 4,
    Zlib = 8,
    Curl = 16,
    Sanitizers = 32
}

/// <summary>
/// A fact skipped, with the reason, where its toolchain or system library is missing — decided when the tests are
/// discovered, so a machine without cargo reports the Rust tests as skipped rather than passing them silently.
/// </summary>
internal sealed class ForeignFactAttribute : FactAttribute
{
    public ForeignFactAttribute(ForeignRequirement requirement = ForeignRequirement.CCompiler)
    {
        if (ForeignToolchains.MissingReason(requirement) is { } reason)
            Skip = reason;
    }
}

/// <summary>The theory form of <see cref="ForeignFactAttribute"/>.</summary>
internal sealed class ForeignTheoryAttribute : TheoryAttribute
{
    public ForeignTheoryAttribute(ForeignRequirement requirement = ForeignRequirement.CCompiler)
    {
        if (ForeignToolchains.MissingReason(requirement) is { } reason)
            Skip = reason;
    }
}
