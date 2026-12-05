using System.Diagnostics;
using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Compilation.Foreign;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Kotlin and Swift through <c>extern</c> (FROGLET_SPEC.md §15.4.15): the compiler's checks, the glue
/// <see cref="FletForeignBindings"/> generates — compared to reference files, and the JNI glue run against a real JVM
/// (<c>-Xcheck:jni</c>, under AddressSanitizer and UndefinedBehaviorSanitizer), called directly and from Froglet code
/// compiled to C. The glue is a trust boundary: an exception, a string that is not UTF-8, a null result, a thread the
/// JVM does not know, twenty thousand calls without a leaked local reference. Where a Swift compiler or the Android NDK
/// is found, the Swift shims are built and run on Linux and the JNI glue is compiled for every Android ABI
/// (ForeignBindingsTests.Toolchains.cs); UIKit, a device and the Kotlin compiler stay out of reach. Set
/// FROGLET_BINDINGS_RECORD=1 to rewrite the references.
/// </summary>
public sealed partial class ForeignBindingsTests
{
    private static readonly string Jdk = "/usr/lib/jvm/java-21-openjdk-amd64";

    private static FletCompilationResult Compile(string source, string platform)
    {
        FletHost host = new FletHostBuilder()
            .ForPlatform(platform)
            .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .Build();
        return FletCompilation.Create(source, "<memory>").Compile(host);
    }

    // ---- The compiler ------------------------------------------------------------------------------------------

    [Fact]
    public void AKotlinExtern_NeedsNoNativeLine_AndCallsTheGlueSymbol()
    {
        FletCompilationResult result = Compile(
            "extern \"kotlin:dev.froglet.haptics.FrogletHaptics\" fun vibrate(milliseconds: Int32): Bool\n", "android");
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
        FletExternFunction extern_ = Assert.Single(result.Module!.Externs);
        Assert.Equal("fletkt_dev_froglet_haptics_FrogletHaptics_vibrate", extern_.Symbol);
        Assert.Equal(("kotlin", "dev.froglet.haptics.FrogletHaptics"), (extern_.ForeignLanguage, extern_.ForeignOwner));
        Assert.Equal(["milliseconds"], extern_.ParameterNames);
    }

    [Theory]
    [InlineData("extern \"kotlin:a.B\" fun f(values: List<Int>): Void\n", "android", "FLET1858")]
    [InlineData("extern \"kotlin:a.B\" fun f(value: Pointer): Void\n", "android", "FLET1858")]
    [InlineData("extern \"kotlin:a.B\" fun f(value: String?): Void\n", "android", "FLET1858")]
    [InlineData("extern \"kotlin:a.B\" fun f(ref value: Int): Void\n", "android", "FLET1858")]
    [InlineData("extern \"swift:B\" fun f(): Pointer\n", "ios", "FLET1858")]
    [InlineData("extern \"kotlin:a.B\" fun f(): String free \"release\"\n", "android", "FLET1858")]
    [InlineData("extern \"kotlin:a.B\" fun f(): Void\n", "ios", "FLET1859")]
    [InlineData("extern \"swift:B\" fun f(): Void\n", "android", "FLET1859")]
    [InlineData("extern \"swift:B\" fun f(): Void\n", "linux", "FLET1859")]
    [InlineData("extern \"kotlin:1bad\" fun f(): Void\n", "android", "FLET1853")]
    public void WhatTheGlueCannotCarry_IsRefused(string source, string platform, string code)
    {
        FletCompilationResult result = Compile(source, platform);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == code);
    }

    [Fact]
    public void ASwiftExtern_OnMacosAndIos()
    {
        foreach (string platform in new[] { "macos", "ios" })
        {
            FletCompilationResult result = Compile("extern \"swift:FrogletHaptics\" fun isAvailable(): Bool\n", platform);
            Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
            Assert.Equal("fletsw_FrogletHaptics_isAvailable", Assert.Single(result.Module!.Externs).Symbol);
        }
    }

    [Fact]
    public void AForeignExtern_IsNoLibraryToLink()
    {
        FletCompilationResult result = Compile(
            "extern \"kotlin:a.B\" fun tap(): Bool\nfun go(): Bool { return tap() }\nvar unused = go()\n",
            "android");
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
        FletCCompilationResult emitted = new FletCCompiler(result.Module!, CBackendTests.Host).CompileFunction("go");
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());
        Assert.Contains(emitted.Externs, declaration => declaration.ForeignLanguage == "kotlin");
        Assert.Empty(emitted.NativeLibraries);
    }

    // ---- The generated glue, against references ---------------------------------------------------------------

    public static TheoryData<string> Platforms() => new() { "android", "ios" };

    [Theory]
    [MemberData(nameof(Platforms))]
    public void TheHapticsExample_GeneratesItsReferenceGlue(string platform)
    {
        string root = RepositoryRoot();
        string entry = Path.Combine(root, "Examples", "FrogletMobileHaptics", "main.flet");
        FletHost host = new FletHostBuilder()
            .ForPlatform(platform)
            .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .Build();
        FletCompilationResult result = FletCompilation.Create(File.ReadAllText(entry), entry).Compile(host);
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
        Assert.Empty(result.Diagnostics);
        IReadOnlyList<FletForeignFile> files = FletForeignBindings.Generate(result.Module!.Externs, platform);
        Assert.NotEmpty(files);

        string expected = Path.Combine(root, "Tests", "Froglet.Tests", "ForeignBindings", "expected", platform);
        if (Environment.GetEnvironmentVariable("FROGLET_BINDINGS_RECORD") == "1")
        {
            Directory.CreateDirectory(expected);
            foreach (FletForeignFile file in files)
                File.WriteAllText(Path.Combine(expected, file.Name), file.Content);
        }
        Assert.Equal(
            Directory.EnumerateFiles(expected).Select(Path.GetFileName).Order(StringComparer.Ordinal),
            files.Select(file => file.Name).Order(StringComparer.Ordinal));
        // The checkout may hold the reference with CRLF (core.autocrlf on Windows); the generator writes LF everywhere.
        foreach (FletForeignFile file in files)
            Assert.Equal(File.ReadAllText(Path.Combine(expected, file.Name)).ReplaceLineEndings("\n"), file.Content);
    }

    [Fact]
    public void AProgramWithoutForeignExterns_GetsNoGlue()
    {
        Assert.Empty(FletForeignBindings.Generate([], "android"));
        FletCompilationResult result = Compile("extern \"kotlin:a.B\" fun f(): Void\n", "android");
        Assert.Empty(FletForeignBindings.Generate(result.Module!.Externs, "ios"));
        Assert.Empty(FletForeignBindings.Generate(result.Module!.Externs, "linux"));
    }

    // ---- The JNI glue on a real JVM ----------------------------------------------------------------------------

    private const string GlueSource = """
        extern "kotlin:dev.froglet.test.Glue" fun twice(value: Int): Int
        extern "kotlin:dev.froglet.test.Glue" fun width(value: Int32): Int32
        extern "kotlin:dev.froglet.test.Glue" fun scale(value: Int, factor: Float): Float
        extern "kotlin:dev.froglet.test.Glue" fun ratio(value: Float32): Float32
        extern "kotlin:dev.froglet.test.Glue" fun negate(value: Bool): Bool
        extern "kotlin:dev.froglet.test.Glue" fun greet(name: String): String
        extern "kotlin:dev.froglet.test.Glue" fun fail(message: String): Void
        extern "kotlin:dev.froglet.test.Glue" fun nothing(): String
        extern "kotlin:dev.froglet.test.Glue" fun calls(): Int

        fun kernel(x: Int): Int {
            if (x < 0) {
                fail("negative " + str(x))
            }
            return twice(x) + greet("k").length
        }

        var unused = kernel(1)
        """;

    private const string JavaGlue = """
        package dev.froglet.test;

        public final class Glue {
            private static long calls;
            public static long twice(long value) { calls++; return value * 2; }
            public static int width(int value) { calls++; return value + 1; }
            public static double scale(long value, double factor) { calls++; return value * factor; }
            public static float ratio(float value) { calls++; return value / 2f; }
            public static boolean negate(boolean value) { calls++; return !value; }
            public static String greet(String name) { calls++; return "hello " + name + " 🐸"; }
            public static void fail(String message) { calls++; throw new IllegalStateException(message); }
            public static String nothing() { calls++; return null; }
            public static long calls() { return calls; }
        }
        """;

    [Fact]
    public void TheJniGlue_OnARealJvm_UnderSanitizers()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists(Path.Combine(Jdk, "lib", "server", "libjvm.so")) ||
            CBackendTests.FindCCompiler() is not { } compiler)
            return;

        FletCompilationResult compiled = Compile(GlueSource, "android");
        Assert.True(compiled.IsSuccess, string.Join("; ", compiled.Diagnostics));
        BytecodeModule module = compiled.Module!;
        FletCCompilationResult emitted = new FletCCompiler(module, CBackendTests.Host).CompileFunction("kernel");
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());

        string work = Directory.CreateTempSubdirectory("froglet-jni").FullName;
        try
        {
            foreach (FletForeignFile file in FletForeignBindings.Generate(module.Externs, "android"))
                File.WriteAllText(Path.Combine(work, file.Name), file.Content);
            File.WriteAllText(Path.Combine(work, "froglet-rt.h"), FletCCompiler.RuntimeHeaderSource);
            File.WriteAllText(Path.Combine(work, "froglet-rt.c"), FletCCompiler.RuntimeSource);
            File.WriteAllText(Path.Combine(work, "kernel.c"), emitted.Source!);
            Directory.CreateDirectory(Path.Combine(work, "src", "dev", "froglet", "test"));
            File.WriteAllText(Path.Combine(work, "src", "dev", "froglet", "test", "Glue.java"), JavaGlue);
            File.WriteAllText(Path.Combine(work, "main.c"), Harness(emitted.EntryPointName!));

            Run(work, Path.Combine(Jdk, "bin", "javac"), "-d", "classes", "src/dev/froglet/test/Glue.java");
            Run(work, compiler, "-std=gnu11", "-O1", "-g", "-fno-omit-frame-pointer",
                "-fsanitize=address,undefined", "-fno-sanitize-recover=undefined", "-DFROGLET_NO_JNI_ONLOAD",
                "-I.", $"-I{Jdk}/include", $"-I{Jdk}/include/linux",
                "main.c", "kernel.c", "froglet-rt.c", "froglet_foreign.c", "froglet_foreign_jni.c",
                $"-L{Jdk}/lib/server", "-ljvm", $"-Wl,-rpath,{Jdk}/lib/server", "-lpthread", "-lm", "-o", "harness");
            // AddressSanitizer reserves its shadow memory as address space, which a test run's soft 'ulimit -v' would
            // refuse: the harness lifts its own soft limit (never the hard one); the JVM's heap is bounded instead.
            string output = Run(work, "/bin/sh", "-c",
                "ulimit -S -v unlimited 2>/dev/null; exec ./harness -Djava.class.path=classes");

            // -Xcheck:jni reports any misuse (an exception left pending, a local reference leaked, a wrong type).
            Assert.DoesNotContain("WARNING", output, StringComparison.Ordinal);
            Assert.DoesNotContain("FATAL", output, StringComparison.Ordinal);
            string[] lines = output.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
            Assert.Contains("early 0 FLET3106 dev.froglet.test.Glue.twice: the Kotlin bridge is not initialized (JNI_OnLoad or fletkt_bridge_init)", lines);
            Assert.Contains("init 0 ok", lines);
            Assert.Contains("twice 42 ok", lines);
            Assert.Contains("width 42 ok", lines);
            Assert.Contains("scale 4.500 ok", lines);
            Assert.Contains("ratio 2.500 ok", lines);
            Assert.Contains("negate 0 ok", lines);
            Assert.Contains("greet hello héllo 🐸 ok", lines);
            Assert.Contains("bad-utf8 (null) FLET3106 dev.froglet.test.Glue.greet: 'name' is not UTF-8", lines);
            Assert.Contains("bad-continuation (null) FLET3106 dev.froglet.test.Glue.greet: 'name' is not UTF-8", lines);
            Assert.Contains("surrogate (null) FLET3106 dev.froglet.test.Glue.greet: 'name' is not UTF-8", lines);
            Assert.Contains("fail FLET3106 dev.froglet.test.Glue.fail threw java.lang.IllegalStateException: boom", lines);
            Assert.Contains("nothing (null) FLET3106 dev.froglet.test.Glue.nothing returned null where its extern declares a String", lines);
            Assert.Contains("loop ok", lines);
            Assert.Contains("thread 10 ok detached 1", lines);
            Assert.Contains("kernel 52 ok", lines);
            Assert.Contains("kernel-fail FLET3106 dev.froglet.test.Glue.fail threw java.lang.IllegalStateException: negative -1", lines);
            // Java ran 20 012 times: never for the call before init nor for the UTF-8 the glue refused.
            Assert.Contains("calls 20012", lines);
        }
        finally
        {
            Directory.Delete(work, recursive: true);
        }
    }

    /// <summary>
    /// FrogletBindingsStaticCheck.java compiles beside static methods and refuses one the glue cannot call statically:
    /// a function of a Kotlin object without @JvmStatic is an instance method, which FrogletBindingsCheck.kt accepts
    /// (checked with Kotlin 2.2 on the PC) and GetStaticMethodID would only refuse at load.
    /// </summary>
    [Fact]
    public void TheStaticCheck_RefusesAMethodTheGlueCannotCallStatically()
    {
        string javac = Path.Combine(Jdk, "bin", "javac");
        if (!File.Exists(javac))
            return;
        FletCompilationResult compiled = Compile(GlueSource, "android");
        Assert.True(compiled.IsSuccess, string.Join("; ", compiled.Diagnostics));
        string check = FletForeignBindings.Generate(compiled.Module!.Externs, "android")
            .Single(file => file.Name == "FrogletBindingsStaticCheck.java").Content;
        // What Kotlin compiles for an object whose function has no @JvmStatic: INSTANCE, and an instance method.
        string instance = JavaGlue
            .Replace("public final class Glue {", "public final class Glue {\n    public static final Glue INSTANCE = new Glue();")
            .Replace("public static long twice(long value)", "public long twice(long value)");
        Assert.NotEqual(JavaGlue, instance);

        foreach ((string glue, bool builds) in (ValueTuple<string, bool>[])[(JavaGlue, true), (instance, false)])
        {
            string work = Directory.CreateTempSubdirectory("froglet-static-check").FullName;
            try
            {
                Directory.CreateDirectory(Path.Combine(work, "dev", "froglet", "test"));
                Directory.CreateDirectory(Path.Combine(work, "froglet", "generated"));
                File.WriteAllText(Path.Combine(work, "dev", "froglet", "test", "Glue.java"), glue);
                File.WriteAllText(Path.Combine(work, "froglet", "generated", "FrogletBindingsStaticCheck.java"), check);
                (int exit, string output) = Tool(work, javac, "-Xlint:all", "-Werror", "-d", "classes",
                    "dev/froglet/test/Glue.java", "froglet/generated/FrogletBindingsStaticCheck.java");
                if (builds)
                {
                    Assert.True(exit == 0, output);
                }
                else
                {
                    Assert.True(exit != 0, "an instance method passed the static check");
                    Assert.Contains("FrogletBindingsStaticCheck.java", output);
                    Assert.Contains("instance method twice(long)", output);
                }
            }
            finally
            {
                Directory.Delete(work, recursive: true);
            }
        }
    }

    private static string Harness(string entry) => $$"""
        #include <jni.h>
        #include <pthread.h>
        #include <stdio.h>
        #include <stdlib.h>
        #include "froglet-rt.h"
        #include "froglet_foreign.h"

        int64_t {{entry}}(int64_t, FrogletStatus *);

        static void report(const char *what, const char *value) {
            FrogletStatus status = FROGLET_OK;
            fletforeign_raise(&status);
            printf("%s%s%s %s%s%s\n", what, value[0] ? " " : "", value, status.code ? status.code : "ok",
                   status.message ? " " : "", status.message ? status.message : "");
        }

        static void *worker(void *argument) {
            JavaVM *vm = argument;
            char value[64];
            snprintf(value, sizeof value, "%lld", (long long)fletkt_dev_froglet_test_Glue_twice(5));
            FrogletStatus status = FROGLET_OK;
            fletforeign_raise(&status);
            JNIEnv *env = NULL;
            int detached = (*vm)->GetEnv(vm, (void **)&env, JNI_VERSION_1_6) == JNI_EDETACHED;
            printf("thread %s %s detached %d\n", value, status.code ? status.code : "ok", detached);
            return NULL;
        }

        int main(int argc, char **argv) {
            char value[256];
            (void)argc;
            snprintf(value, sizeof value, "%lld", (long long)fletkt_dev_froglet_test_Glue_twice(1));
            report("early", value);

            JavaVMOption options[3];
            options[0].optionString = argv[1];
            options[1].optionString = "-Xcheck:jni";
            options[2].optionString = "-Xmx256m";
            JavaVMInitArgs arguments;
            arguments.version = JNI_VERSION_1_8;
            arguments.nOptions = 3;
            arguments.options = options;
            arguments.ignoreUnrecognized = JNI_FALSE;
            JavaVM *vm = NULL;
            JNIEnv *env = NULL;
            if (JNI_CreateJavaVM(&vm, (void **)&env, &arguments) != JNI_OK) {
                puts("no jvm");
                return 2;
            }
            snprintf(value, sizeof value, "%d", fletkt_bridge_init(vm, env));
            report("init", value);

            snprintf(value, sizeof value, "%lld", (long long)fletkt_dev_froglet_test_Glue_twice(21));
            report("twice", value);
            snprintf(value, sizeof value, "%d", fletkt_dev_froglet_test_Glue_width(41));
            report("width", value);
            snprintf(value, sizeof value, "%.3f", fletkt_dev_froglet_test_Glue_scale(3, 1.5));
            report("scale", value);
            snprintf(value, sizeof value, "%.3f", (double)fletkt_dev_froglet_test_Glue_ratio(5.0f));
            report("ratio", value);
            snprintf(value, sizeof value, "%d", (int)fletkt_dev_froglet_test_Glue_negate(true));
            report("negate", value);

            char *text = fletkt_dev_froglet_test_Glue_greet("h\xc3\xa9llo");
            snprintf(value, sizeof value, "%s", text ? text : "(null)");
            fletforeign_free(text);
            report("greet", value);
            text = fletkt_dev_froglet_test_Glue_greet("\xff\xfe");
            snprintf(value, sizeof value, "%s", text ? text : "(null)");
            fletforeign_free(text);
            report("bad-utf8", value);
            text = fletkt_dev_froglet_test_Glue_greet("\xc3\x28");
            snprintf(value, sizeof value, "%s", text ? text : "(null)");
            fletforeign_free(text);
            report("bad-continuation", value);
            text = fletkt_dev_froglet_test_Glue_greet("\xed\xa0\x80");
            snprintf(value, sizeof value, "%s", text ? text : "(null)");
            fletforeign_free(text);
            report("surrogate", value);
            fletkt_dev_froglet_test_Glue_fail("boom");
            report("fail", "");
            text = fletkt_dev_froglet_test_Glue_nothing();
            snprintf(value, sizeof value, "%s", text ? text : "(null)");
            report("nothing", value);

            for (int i = 0; i < 20000; i++)
                fletforeign_free(fletkt_dev_froglet_test_Glue_greet("x"));
            report("loop", "");

            pthread_t thread;
            pthread_create(&thread, NULL, worker, vm);
            pthread_join(thread, NULL);

            FrogletStatus status = FROGLET_OK;
            int64_t result = {{entry}}(21, &status);
            printf("kernel %lld %s\n", (long long)result, status.code ? status.code : "ok");
            status = FROGLET_OK;
            (void){{entry}}(-1, &status);
            printf("kernel-fail %s %s\n", status.code ? status.code : "ok", status.message ? status.message : "");

            printf("calls %lld\n", (long long)fletkt_dev_froglet_test_Glue_calls());
            fletforeign_raise(&status);
            return 0;
        }
        """;

    private static string Run(string directory, string program, params string[] arguments)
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
        // The JVM handles SIGSEGV itself (null checks, safepoints): AddressSanitizer leaves those to it.
        start.Environment["ASAN_OPTIONS"] = "detect_leaks=0:handle_segv=0:allow_user_segv_handler=1:detect_stack_use_after_return=0";
        start.Environment["UBSAN_OPTIONS"] = "print_stacktrace=1:halt_on_error=1";
        using Process process = Process.Start(start)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromMinutes(3)))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"{program} did not finish.");
        }
        string text = output.Result;
        Assert.True(process.ExitCode == 0, $"{Path.GetFileName(program)} exited with {process.ExitCode}:\n{text}\n{error.Result}");
        return text + error.Result;
    }

    private static string RepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Froglet.sln")))
                return directory.FullName;
            directory = directory.Parent;
        }
        throw new DirectoryNotFoundException("Froglet.sln was not found above the test output.");
    }
}
