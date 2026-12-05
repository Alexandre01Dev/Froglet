using System.Diagnostics;
using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Compilation.Foreign;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The glue built with the real toolchains, where this machine has them. Swift runs on Linux too (FROGLET_SWIFTC, or
/// swiftc on the PATH): the <c>@_cdecl</c> shims are compiled in both language modes with warnings as errors, linked
/// with Froglet code compiled to C and called from C, under AddressSanitizer and LeakSanitizer when the toolchain has
/// its own clang. The Android NDK (ANDROID_NDK_HOME or ANDROID_NDK_ROOT) compiles the JNI glue for the four Android ABIs
/// with every warning an error, and links it for the 64-bit ones. Without them these tests return at once, as the JVM
/// test does without a JDK; what they cannot reach is UIKit, a device and the Kotlin compiler.
/// </summary>
public sealed partial class ForeignBindingsTests
{
    private const string SwiftSource = """
        extern "swift:Probe" fun twice(value: Int): Int
        extern "swift:Probe" fun width(value: Int32): Int32
        extern "swift:Probe" fun scale(value: Int, factor: Float): Float
        extern "swift:Probe" fun ratio(value: Float32): Float32
        extern "swift:Probe" fun negate(value: Bool): Bool
        extern "swift:Probe" fun greet(name: String): String
        extern "swift:Probe" fun fail(message: String): Void
        extern "swift:Probe" fun calls(): Int

        fun kernel(x: Int): Int {
            if (x < 0) {
                fail("negative " + str(x))
            }
            return twice(x) + greet("k").length
        }

        var unused = kernel(1)
        """;

    private const string SwiftProbe = """
        struct ProbeError: Error, CustomStringConvertible {
            let text: String
            var description: String { "ProbeError: \(text)" }
        }

        enum Probe {
            nonisolated(unsafe) static var count: Int64 = 0
            static func twice(value: Int64) -> Int64 { count += 1; return value * 2 }
            static func width(value: Int32) -> Int32 { count += 1; return value + 1 }
            static func scale(value: Int64, factor: Double) -> Double { count += 1; return Double(value) * factor }
            static func ratio(value: Float) -> Float { count += 1; return value / 2 }
            static func negate(value: Bool) -> Bool { count += 1; return !value }
            static func greet(name: String) -> String { count += 1; return "hello \(name) 🐸" }
            static func fail(message: String) throws { count += 1; throw ProbeError(text: message) }
            static func calls() -> Int64 { count }
        }
        """;

    private const string NoStringSource = """
        extern "kotlin:dev.froglet.haptics.FrogletHaptics" fun isAvailable(): Bool
        extern "kotlin:dev.froglet.haptics.FrogletHaptics" fun vibrate(milliseconds: Int32): Bool

        fun kernel(x: Int): Int {
            if (isAvailable()) {
                return x
            }
            return 0
        }

        var unused = kernel(1)
        """;

    // ---- Without a toolchain -----------------------------------------------------------------------------------

    [Fact]
    public void TheJniGlue_HasItsStringHelpersOnlyWhereAnExternTakesAString()
    {
        // A C compiler with -Werror refuses an unused static function: a pack whose Kotlin functions take no String
        // must not get the helper converting one.
        string without = JniGlue(NoStringSource);
        Assert.DoesNotContain("fletkt_string", without, StringComparison.Ordinal);
        Assert.DoesNotContain("fletkt_utf16", without, StringComparison.Ordinal);
        Assert.Contains("static char *fletkt_utf8(", without, StringComparison.Ordinal);
        Assert.DoesNotContain("fletkt_string", JniGlue("extern \"kotlin:a.B\" fun name(): String\n"), StringComparison.Ordinal);

        string with = JniGlue(GlueSource);
        Assert.Contains("static jchar *fletkt_utf16(", with, StringComparison.Ordinal);
        Assert.Contains("static jstring fletkt_string(", with, StringComparison.Ordinal);
    }

    [Fact]
    public void ASwiftShim_BindsTheFunctionToAThrowingFunctionValue()
    {
        // A 'try' on a function that does not throw is two warnings per function in the application's build; a value
        // of a throwing function type takes either kind without one, and its annotation checks the whole signature.
        string swift = SwiftShims(SwiftSource);
        Assert.Contains("    let function: (Int64) throws -> Int64 = Probe.twice(value:)\n", swift, StringComparison.Ordinal);
        Assert.Contains("    let function: (Int64, Double) throws -> Double = Probe.scale(value:factor:)\n", swift,
            StringComparison.Ordinal);
        Assert.Contains("    let function: () throws -> Int64 = Probe.calls\n", swift, StringComparison.Ordinal);
        Assert.Contains("    let function: (String) throws -> Void = Probe.fail(message:)\n", swift, StringComparison.Ordinal);
        Assert.Contains("        return strdup(try function(p_name_text))\n", swift, StringComparison.Ordinal);
        Assert.DoesNotContain("try Probe.", swift, StringComparison.Ordinal);
    }

    // ---- Swift, on Linux ---------------------------------------------------------------------------------------

    [Fact]
    public void TheSwiftShims_BuiltInBothLanguageModes_AndCalledFromFrogletCode()
    {
        if (OperatingSystem.IsWindows() || FindSwiftCompiler() is not { } swiftc)
            return;
        // The toolchain's own clang shares Swift's AddressSanitizer runtime; another C compiler builds without it.
        string? toolchainClang = Path.Combine(Path.GetDirectoryName(swiftc)!, "clang") is { } sibling && File.Exists(sibling)
            ? sibling : null;
        if ((toolchainClang ?? CBackendTests.FindCCompiler()) is not { } compiler)
            return;
        bool sanitized = toolchainClang is not null;

        FletCompilationResult compiled = Compile(SwiftSource, "macos");
        Assert.True(compiled.IsSuccess, string.Join("; ", compiled.Diagnostics));
        BytecodeModule module = compiled.Module!;
        FletCCompilationResult emitted = new FletCCompiler(module, CBackendTests.Host).CompileFunction("kernel");
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());

        string work = Directory.CreateTempSubdirectory("froglet-swift").FullName;
        try
        {
            foreach (FletForeignFile file in FletForeignBindings.Generate(module.Externs, "macos"))
                File.WriteAllText(Path.Combine(work, file.Name), file.Content);
            File.WriteAllText(Path.Combine(work, "froglet-rt.h"), FletCCompiler.RuntimeHeaderSource);
            File.WriteAllText(Path.Combine(work, "froglet-rt.c"), FletCCompiler.RuntimeSource);
            File.WriteAllText(Path.Combine(work, "kernel.c"), emitted.Source!);
            File.WriteAllText(Path.Combine(work, "main.c"), SwiftHarness(emitted.EntryPointName!));
            File.WriteAllText(Path.Combine(work, "Probe.swift"), SwiftProbe);

            string[] sanitizer = sanitized ? ["-fsanitize=address", "-fno-omit-frame-pointer"] : [];
            foreach (string unit in (string[])["main", "kernel", "froglet-rt", "froglet_foreign"])
                Run(work, compiler, [.. sanitizer, "-std=gnu11", "-O1", "-g", "-I.", "-c", unit + ".c", "-o", unit + ".o"]);

            string? first = null;
            foreach (string mode in (string[])["5", "6"])
            {
                string harness = "harness" + mode;
                Run(work, swiftc, [
                    "-swift-version", mode, "-warnings-as-errors", "-parse-as-library",
                    .. (sanitized ? (string[])["-sanitize=address"] : []),
                    "-import-objc-header", "froglet_foreign.h", "FrogletBindings.swift", "Probe.swift",
                    "main.o", "kernel.o", "froglet-rt.o", "froglet_foreign.o", "-lm", "-o", harness]);
                (int exit, string output) = Tool(work, "/bin/sh", "-c", $"ulimit -S -v unlimited 2>/dev/null; exec ./{harness}");
                Assert.True(exit == 0, $"{harness} exited with {exit}:\n{output}");
                // LeakSanitizer reports a string the glue returned that nobody freed.
                Assert.DoesNotContain("Sanitizer", output, StringComparison.Ordinal);
                Assert.Equal(first ?? output, output);
                first = output;
            }

            string[] lines = first!.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
            Assert.Contains("twice 42 ok", lines);
            Assert.Contains("width 42 ok", lines);
            Assert.Contains("scale 4.500 ok", lines);
            Assert.Contains("ratio 2.500 ok", lines);
            Assert.Contains("negate 0 ok", lines);
            Assert.Contains("greet hello héllo 🐸 ok", lines);
            Assert.Contains("bad-utf8 (null) FLET3106 Probe.greet: 'name' is not UTF-8", lines);
            Assert.Contains("bad-continuation (null) FLET3106 Probe.greet: 'name' is not UTF-8", lines);
            Assert.Contains("surrogate (null) FLET3106 Probe.greet: 'name' is not UTF-8", lines);
            Assert.Contains("null (null) FLET3106 Probe.greet: 'name' is not UTF-8", lines);
            Assert.Contains("fail FLET3106 Probe.fail threw ProbeError: boom", lines);
            Assert.Contains("loop ok", lines);
            Assert.Contains("kernel 52 ok", lines);
            Assert.Contains("kernel-fail FLET3106 Probe.fail threw ProbeError: negative -1", lines);
            // Swift ran 20 010 times: never for the text the shims refused.
            Assert.Contains("calls 20010 ok", lines);
        }
        finally
        {
            Directory.Delete(work, recursive: true);
        }
    }

    [Theory]
    [InlineData("static func twice(value: Int64) -> Int64", "static func twice(value: Int) -> Int", "5",
        "cannot convert value of type")]
    [InlineData("static func negate(value: Bool)", "static func negate(_ value: Bool)", "6",
        "has no member 'negate(value:)'")]
    [InlineData("static func width(value: Int32)", "@MainActor static func width(value: Int32)", "6",
        "loses global actor 'MainActor'")]
    [InlineData("static func width(value: Int32)", "@MainActor static func width(value: Int32)", "5",
        "MainActor")]
    [InlineData("static func ratio(value: Float) -> Float", "static func ratio(value: Float) async -> Float", "6",
        "async")]
    public void ASwiftFunctionThatDoesNotMatchItsExtern_DoesNotBuild(string declared, string written, string mode,
        string expected)
    {
        // The glue calls the Swift function on the thread that called Froglet, synchronously, with the extern's types
        // and its parameters' names as labels: anything else is the application's compile error, not a run-time one.
        if (OperatingSystem.IsWindows() || FindSwiftCompiler() is not { } swiftc)
            return;
        Assert.Contains(declared, SwiftProbe, StringComparison.Ordinal);
        string work = Directory.CreateTempSubdirectory("froglet-swift-check").FullName;
        try
        {
            BytecodeModule module = Compile(SwiftSource, "macos").Module!;
            foreach (FletForeignFile file in FletForeignBindings.Generate(module.Externs, "macos"))
                File.WriteAllText(Path.Combine(work, file.Name), file.Content);
            File.WriteAllText(Path.Combine(work, "Probe.swift"), SwiftProbe.Replace(declared, written, StringComparison.Ordinal));
            (int exit, string output) = Tool(work, swiftc, "-swift-version", mode, "-warnings-as-errors", "-parse-as-library",
                "-typecheck", "-import-objc-header", "froglet_foreign.h", "FrogletBindings.swift", "Probe.swift");
            Assert.True(exit != 0, output);
            Assert.Contains(expected, output, StringComparison.Ordinal);
            Assert.Contains("FrogletBindings.swift", output, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(work, recursive: true);
        }
    }

    // ---- Android, with the NDK ---------------------------------------------------------------------------------

    [Fact]
    public void TheJniGlue_BuildsForEveryAndroidAbi_WithTheNdk()
    {
        if (FindNdkTools() is not { } bin)
            return;
        string clang = Path.Combine(bin, OperatingSystem.IsWindows() ? "clang.exe" : "clang");
        string readelf = Path.Combine(bin, OperatingSystem.IsWindows() ? "llvm-readelf.exe" : "llvm-readelf");

        foreach ((string name, string source) in (ValueTuple<string, string>[])[("strings", GlueSource), ("no-strings", NoStringSource)])
        {
            FletCompilationResult compiled = Compile(source, "android");
            Assert.True(compiled.IsSuccess, string.Join("; ", compiled.Diagnostics));
            BytecodeModule module = compiled.Module!;
            FletCCompilationResult emitted = new FletCCompiler(module, CBackendTests.Host).CompileFunction("kernel");
            Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());

            string work = Directory.CreateTempSubdirectory("froglet-ndk-" + name).FullName;
            try
            {
                foreach (FletForeignFile file in FletForeignBindings.Generate(module.Externs, "android"))
                    File.WriteAllText(Path.Combine(work, file.Name), file.Content);
                File.WriteAllText(Path.Combine(work, "froglet-rt.h"), FletCCompiler.RuntimeHeaderSource);
                File.WriteAllText(Path.Combine(work, "froglet-rt.c"), FletCCompiler.RuntimeSource);
                File.WriteAllText(Path.Combine(work, "kernel.c"), emitted.Source!);

                // The glue itself, with every warning an error, on the 32-bit ABIs too: jlong, jsize and pointers
                // change size there, and Android's jni.h declares AttachCurrentThread with JNIEnv ** rather than void **.
                foreach (string abi in (string[])["aarch64-linux-android24", "armv7a-linux-androideabi24",
                             "x86_64-linux-android24", "i686-linux-android24"])
                {
                    Run(work, clang, "--target=" + abi, "-std=gnu11", "-fsyntax-only", "-Wall", "-Wextra", "-Wpedantic",
                        "-Wshadow", "-Wconversion", "-Wsign-conversion", "-Werror", "-I.", "froglet_foreign_jni.c");
                }

                // Linked as frog build --lib links it, on the 64-bit ABIs (the C runtime needs __int128): the
                // library exports JNI_OnLoad and fletforeign_set_error, hides the glue's own functions, and its
                // segments are aligned to 16 KB, as Android 15 devices may need.
                foreach (string abi in (string[])["aarch64-linux-android24", "x86_64-linux-android24"])
                {
                    string library = "libglue-" + abi + ".so";
                    Run(work, clang, "--target=" + abi, "-std=c11", "-O2", "-fPIC", "-fvisibility=hidden", "-shared",
                        "-Wl,-z,max-page-size=16384", "-I.", "kernel.c", "froglet-rt.c", "froglet_foreign.c",
                        "froglet_foreign_jni.c", "-lm", "-o", library);
                    string symbols = Run(work, readelf, "--wide", "--dyn-syms", library);
                    string[] exported = symbols.ReplaceLineEndings("\n").Split('\n')
                        .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                        .Where(fields => fields.Length >= 8 && fields[4] == "GLOBAL" && fields[6] != "UND")
                        .Select(fields => fields[7]).ToArray();
                    Assert.Contains("JNI_OnLoad", exported);
                    Assert.Contains("fletforeign_set_error", exported);
                    Assert.DoesNotContain(exported, symbol => symbol.StartsWith("fletkt_", StringComparison.Ordinal));
                    string segments = Run(work, readelf, "--wide", "--program-headers", library);
                    string[] loads = segments.ReplaceLineEndings("\n").Split('\n')
                        .Where(line => line.TrimStart().StartsWith("LOAD", StringComparison.Ordinal)).ToArray();
                    Assert.NotEmpty(loads);
                    Assert.All(loads, line => Assert.EndsWith("0x4000", line.TrimEnd(), StringComparison.Ordinal));
                }
            }
            finally
            {
                Directory.Delete(work, recursive: true);
            }
        }
    }

    // ---- Helpers -----------------------------------------------------------------------------------------------

    private static string JniGlue(string source) =>
        FletForeignBindings.Generate(Compile(source, "android").Module!.Externs, "android")
            .Single(file => file.Name == "froglet_foreign_jni.c").Content;

    private static string SwiftShims(string source) =>
        FletForeignBindings.Generate(Compile(source, "macos").Module!.Externs, "macos")
            .Single(file => file.Name == "FrogletBindings.swift").Content;

    /// <summary>FROGLET_SWIFTC, or swiftc on the PATH.</summary>
    private static string? FindSwiftCompiler()
    {
        if (Environment.GetEnvironmentVariable("FROGLET_SWIFTC") is { Length: > 0 } configured)
            return File.Exists(configured) ? configured : null;
        foreach (string folder in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator))
        {
            if (folder.Length > 0 && Path.Combine(folder, "swiftc") is { } candidate && File.Exists(candidate))
                return candidate;
        }
        return null;
    }

    /// <summary>The NDK's LLVM tools: ANDROID_NDK_HOME or ANDROID_NDK_ROOT, then toolchains/llvm/prebuilt/&lt;host&gt;/bin.</summary>
    private static string? FindNdkTools()
    {
        foreach (string variable in (string[])["ANDROID_NDK_HOME", "ANDROID_NDK_ROOT"])
        {
            if (Environment.GetEnvironmentVariable(variable) is not { Length: > 0 } root)
                continue;
            string prebuilt = Path.Combine(root, "toolchains", "llvm", "prebuilt");
            if (!Directory.Exists(prebuilt))
                continue;
            foreach (string host in Directory.GetDirectories(prebuilt).Order(StringComparer.Ordinal))
            {
                string bin = Path.Combine(host, "bin");
                if (File.Exists(Path.Combine(bin, "clang")) || File.Exists(Path.Combine(bin, "clang.exe")))
                    return bin;
            }
        }
        return null;
    }

    /// <summary>Runs a tool and returns its exit code and output, failing or not; sanitizers report leaks.</summary>
    private static (int Exit, string Output) Tool(string directory, string program, params string[] arguments)
    {
        ProcessStartInfo start = new(program)
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        start.Environment["ASAN_OPTIONS"] = "detect_leaks=1:halt_on_error=1";
        using Process process = Process.Start(start)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromMinutes(3)))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"{program} did not finish.");
        }
        return (process.ExitCode, output.Result + error.Result);
    }

    private static string SwiftHarness(string entry) => $$"""
        #include <stdio.h>
        #include "froglet-rt.h"
        #include "froglet_foreign.h"

        int64_t {{entry}}(int64_t, FrogletStatus *);

        static void report(const char *what, const char *value) {
            FrogletStatus status = FROGLET_OK;
            fletforeign_raise(&status);
            printf("%s%s%s %s%s%s\n", what, value[0] ? " " : "", value, status.code ? status.code : "ok",
                   status.message ? " " : "", status.message ? status.message : "");
        }

        static void text(const char *what, char *result) {
            report(what, result ? result : "(null)");
            fletforeign_free(result);
        }

        int main(void) {
            char value[256];
            snprintf(value, sizeof value, "%lld", (long long)fletsw_Probe_twice(21));
            report("twice", value);
            snprintf(value, sizeof value, "%d", fletsw_Probe_width(41));
            report("width", value);
            snprintf(value, sizeof value, "%.3f", fletsw_Probe_scale(3, 1.5));
            report("scale", value);
            snprintf(value, sizeof value, "%.3f", (double)fletsw_Probe_ratio(5.0f));
            report("ratio", value);
            snprintf(value, sizeof value, "%d", (int)fletsw_Probe_negate(true));
            report("negate", value);

            text("greet", fletsw_Probe_greet("h\xc3\xa9llo"));
            text("bad-utf8", fletsw_Probe_greet("\xff\xfe"));
            text("bad-continuation", fletsw_Probe_greet("\xc3\x28"));
            text("surrogate", fletsw_Probe_greet("\xed\xa0\x80"));
            text("null", fletsw_Probe_greet(NULL));
            fletsw_Probe_fail("boom");
            report("fail", "");

            for (int i = 0; i < 20000; i++)
                fletforeign_free(fletsw_Probe_greet("x"));
            report("loop", "");

            FrogletStatus status = FROGLET_OK;
            int64_t result = {{entry}}(21, &status);
            printf("kernel %lld %s\n", (long long)result, status.code ? status.code : "ok");
            status = FROGLET_OK;
            (void){{entry}}(-1, &status);
            printf("kernel-fail %s %s\n", status.code ? status.code : "ok", status.message ? status.message : "");

            snprintf(value, sizeof value, "%lld", (long long)fletsw_Probe_calls());
            report("calls", value);
            return 0;
        }
        """;
}
