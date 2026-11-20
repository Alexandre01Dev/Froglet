using System.Diagnostics;
using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Hosting;
using Froglet.Runtime;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The native backend, tested the only way that means anything: the emitted C is compiled by a real C
/// compiler, the binary is run, and its answer is compared with the virtual machine's.
/// </summary>
/// <remarks>
/// <para>
/// Asserting on the emitted text would test the emitter against itself. What has to hold is that a Froglet
/// program gives the same answer natively as it does interpreted, which only running it can establish — and
/// the same answer includes the same failure: a native binary that overflowed silently where the interpreter
/// reports FLET2003 would pass a test that only compared successful results.
/// </para>
/// <para>
/// These tests need a C compiler on the machine. When there is none they are skipped rather than failed,
/// because a missing clang says nothing about the backend; <see cref="TheEmitterItselfNeedsNoCCompiler"/>
/// keeps a share of the coverage on a machine without one.
/// </para>
/// </remarks>
public sealed class CBackendTests
{
    private static readonly FletHost Host = new FletHostBuilder().Build();

    [Theory]
    // Arithmetic, a loop and a comparison: the shape every other case is built on.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Int checksum = 0;
            Int index = 0;
            while (index < iterations) {
                checksum += (index * 3 + 7) % 1000;
                index += 1;
            }
            return checksum;
        }
        """, 1000)]
    // A call chain, so the emitter is shown to agree across a function boundary and not only inside one.
    [InlineData("""
        fun triple(value: Int): Int { return value * 3; }
        fun shift(value: Int): Int { return triple(value) - 1; }
        fun kernel(iterations: Int): Int {
            Int total = 0;
            Int index = 0;
            while (index < iterations) {
                total += shift(index);
                index += 1;
            }
            return total;
        }
        """, 500)]
    // Integer overflow. The virtual machine evaluates `checked` and reports FLET2003; C would wrap, or
    // rather is entitled to do anything at all, so this case is the whole reason the runtime has helpers.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Int value = 9223372036854775807;
            return value + iterations;
        }
        """, 1)]
    // Division by zero, which is an error in Froglet rather than an infinity or a trap.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            return 10 / (iterations - 3);
        }
        """, 3)]
    // Negation of the most negative integer: the one signed division-adjacent case C leaves undefined.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Int value = -9223372036854775807 - iterations;
            return -value;
        }
        """, 1)]
    // Branching both ways, so a label that is jumped over is emitted as well as one jumped to.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            if (iterations > 10) {
                return iterations * 2;
            }
            return iterations - 2;
        }
        """, 4)]
    public void ANativeBinaryGivesTheSameAnswerAsTheVirtualMachine(string source, long argument)
    {
        if (FindCCompiler() is not { } compiler)
            return;

        BytecodeModule module = Compile(source);
        string expected = RunOnVirtualMachine(module, argument);

        FletCCompilationResult emitted = new FletCCompiler(module).CompileFunction("kernel");
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());

        string actual = BuildAndRun(compiler, emitted, argument);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void TheEmitterItselfNeedsNoCCompiler()
    {
        // Worth its own case: it keeps the emitter covered on a machine with no C compiler, and it pins the
        // two properties the generated unit must have to be compilable at all.
        BytecodeModule module = Compile("""
            fun kernel(iterations: Int): Int { return iterations + 1; }
            """);

        FletCCompilationResult emitted = new FletCCompiler(module).CompileFunction("kernel");
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());
        Assert.Contains("#include \"froglet-rt.h\"", emitted.Source);
        Assert.Contains(emitted.EntryPointName!, emitted.Source);
        Assert.Contains("FROGLET_RT_H", FletCCompiler.RuntimeHeaderSource);
    }

    [Fact]
    public void AFunctionTheBackendCannotEmitIsRefusedWithACodeRatherThanEmittedWrong()
    {
        // The backend's subset is scalars. A refusal has to name what it could not do, because the next
        // piece of work is chosen from these codes — and because a backend that silently emitted something
        // for a string would be worse than one that declines.
        BytecodeModule module = Compile("""
            fun kernel(iterations: Int): String { return "value"; }
            """);

        FletCCompilationResult emitted = new FletCCompiler(module).CompileFunction("kernel");
        Assert.False(emitted.IsSuccess);
        Assert.NotNull(emitted.FailureReason);
        Assert.StartsWith("FLETC15", emitted.FailureReason!.Code);
    }

    [Fact]
    public void ACallerWhoseCalleeCannotBeEmittedIsRefusedToo()
    {
        // Not an arbitrary restriction: a function split between native code and the interpreter would need
        // both to agree on the representation of every live value at the boundary.
        BytecodeModule module = Compile("""
            fun label(): String { return "x"; }
            fun kernel(iterations: Int): Int {
                var text = label();
                return iterations;
            }
            """);

        FletCCompilationResult emitted = new FletCCompiler(module).CompileFunction("kernel");
        Assert.False(emitted.IsSuccess);
        Assert.NotNull(emitted.FailureReason);
    }

    private static BytecodeModule Compile(string source)
    {
        FletCompilationResult compilation = FletCompilation
            // `var` rather than a written type, so the epilogue holds whatever the kernel under test returns.
            .Create($"{source}{Environment.NewLine}var unused = kernel(1);", "backend.flet")
            .Compile(Host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        return compilation.Module!;
    }

    private static string RunOnVirtualMachine(BytecodeModule module, long argument)
    {
        FletVirtualMachine machine = new(module, Host);
        FletExecutionResult initialization = machine.Execute();
        if (!initialization.IsSuccess)
            return $"error {initialization.Error?.Code}";

        FletExecutionResult call = machine.InvokeFunction("kernel", new[] { FletValue.FromInteger(argument) });
        return call.IsSuccess ? $"ok {call.Value.AsInteger()}" : $"error {call.Error?.Code}";
    }

    private static string BuildAndRun(string compiler, FletCCompilationResult emitted, long argument)
    {
        string work = Directory.CreateTempSubdirectory("froglet-c-backend").FullName;
        try
        {
            File.WriteAllText(Path.Combine(work, "froglet-rt.h"), FletCCompiler.RuntimeHeaderSource);
            File.WriteAllText(Path.Combine(work, "kernel.c"), emitted.Source!);

            // The harness prints the same two shapes the virtual machine's result is rendered as, so the
            // comparison is a string equality and not a mapping that could itself be wrong.
            File.WriteAllText(Path.Combine(work, "main.c"), $$"""
                #include "froglet-rt.h"
                #include <stdio.h>
                #include <stdlib.h>
                int64_t {{emitted.EntryPointName}}(int64_t, FrogletStatus *);
                int main(int argc, char **argv) {
                    (void)argc;
                    FrogletStatus status = FROGLET_OK;
                    int64_t result = {{emitted.EntryPointName}}(atoll(argv[1]), &status);
                    if (status.code != NULL) {
                        printf("error %s", status.code);
                        return 0;
                    }
                    printf("ok %lld", (long long)result);
                    return 0;
                }
                """);

            // -Werror on purpose: generated C that warns is generated C that is about to be wrong, and a
            // warning here is a defect in the emitter rather than noise to tolerate.
            string binary = Path.Combine(work, "kernel");
            (int exitCode, string output, string error) build = Execute(
                compiler,
                ["-std=c11", "-Wall", "-Wextra", "-Werror", "-O2", "-I", work,
                    Path.Combine(work, "kernel.c"), Path.Combine(work, "main.c"), "-o", binary, "-lm"],
                work);
            Assert.True(build.exitCode == 0, $"The emitted C did not compile:{Environment.NewLine}{build.error}");

            (int exitCode, string output, string error) run = Execute(binary, [argument.ToString()], work);
            Assert.True(run.exitCode == 0, $"The native binary failed:{Environment.NewLine}{run.error}");
            return run.output.Trim();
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

    private static (int ExitCode, string Output, string Error) Execute(
        string file, string[] arguments, string workingDirectory)
    {
        ProcessStartInfo info = new(file)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (string argument in arguments)
            info.ArgumentList.Add(argument);

        using Process process = Process.Start(info)
            ?? throw new InvalidOperationException($"'{file}' could not be started.");
        string output = process.StandardOutput.ReadToEnd();
        string error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output, error);
    }

    private static string? FindCCompiler()
    {
        foreach (string candidate in (string[])["clang", "gcc", "cc"])
        {
            try
            {
                if (Execute(candidate, ["--version"], Path.GetTempPath()).ExitCode == 0)
                    return candidate;
            }
            catch (Exception exception) when (
                exception is System.ComponentModel.Win32Exception or InvalidOperationException
                    or FileNotFoundException)
            {
                // Not installed, or not executable here; try the next one.
            }
        }

        return null;
    }
}
