using System.Diagnostics;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Compilation.Foreign;
using Froglet.Hosting;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// <c>Examples/FrogletForeignGlue</c>: one Froglet library over a JVM class on android and a Swift type on ios, built
/// as <c>frog build --lib</c> builds it (the C library, its glue compiled in) and run on this machine by the example's
/// own host program. On the JVM (the JDK's, under <c>-Xcheck:jni</c>, ASan and UBSan) and with Swift on Linux, each
/// run prints exactly its <c>expected-*.txt</c>, which the README shows.
/// </summary>
public sealed partial class ForeignBindingsTests
{
    private static string GlueExample => Path.Combine(RepositoryRoot(), "Examples", "FrogletForeignGlue");

    [Theory]
    [InlineData("android", "froglet_foreign_jni.c", "FrogletBindingsCheck.kt", "FrogletBindingsStaticCheck.java")]
    [InlineData("ios", "FrogletBindings.swift")]
    public void TheGlueExample_ChecksCleanAndGetsItsGlue(string platform, params string[] files)
    {
        (_, IReadOnlyList<FletForeignFile> glue) = GlueExampleLibrary(platform);
        Assert.All(files, name => Assert.Contains(glue, file => file.Name == name));
        Assert.Contains(glue, file => file.Name == "froglet_foreign.h");
    }

    [Fact]
    public void TheGlueExample_OnTheJvm_PrintsItsExpectedOutput()
    {
        string javac = Path.Combine(Jdk, "bin", "javac");
        if (!OperatingSystem.IsLinux() || !File.Exists(javac) || !File.Exists(Path.Combine(Jdk, "lib", "server", "libjvm.so")) ||
            CBackendTests.FindCCompiler() is not { } compiler)
            return;
        string work = WriteGlueExampleLibrary("android");
        try
        {
            string java = Path.Combine(GlueExample, "android", "dev", "froglet", "greeting", "Greeter.java");
            Run(work, javac, "-Xlint:all", "-Werror", "-d", "classes", java,
                Path.Combine(work, "FrogletBindingsStaticCheck.java"));
            Run(work, compiler, "-std=gnu11", "-Wall", "-Wextra", "-Werror", "-O1", "-g", "-fno-omit-frame-pointer",
                "-fsanitize=address,undefined", "-fno-sanitize-recover=undefined", "-DFROGLET_JVM", "-DFROGLET_NO_JNI_ONLOAD",
                "-I.", $"-I{Jdk}/include", $"-I{Jdk}/include/linux", "greeting.c", Path.Combine(GlueExample, "host", "main.c"),
                $"-L{Jdk}/lib/server", "-ljvm", $"-Wl,-rpath,{Jdk}/lib/server", "-lpthread", "-lm", "-o", "host");
            // AddressSanitizer reserves its shadow memory as address space, which a soft 'ulimit -v' would refuse.
            (string output, string errors) = RunHost(work, "ulimit -S -v unlimited 2>/dev/null; exec ./host -Djava.class.path=classes",
                jvm: true);
            Assert.DoesNotContain("WARNING", output + errors, StringComparison.Ordinal);
            Assert.Equal(ExpectedGlueOutput("expected-jvm.txt"), output.ReplaceLineEndings("\n"));
        }
        finally
        {
            Directory.Delete(work, recursive: true);
        }
    }

    [Fact]
    public void TheGlueExample_WithSwift_PrintsItsExpectedOutput()
    {
        if (OperatingSystem.IsWindows() || FindSwiftCompiler() is not { } swiftc)
            return;
        string? toolchainClang = Path.Combine(Path.GetDirectoryName(swiftc)!, "clang") is { } sibling && File.Exists(sibling)
            ? sibling : null;
        if ((toolchainClang ?? CBackendTests.FindCCompiler()) is not { } compiler)
            return;
        string[] sanitizer = toolchainClang is not null ? ["-fsanitize=address", "-fno-omit-frame-pointer"] : [];
        string work = WriteGlueExampleLibrary("ios");
        try
        {
            Run(work, compiler, [.. sanitizer, "-std=c11", "-Wall", "-Wextra", "-Werror", "-O1", "-g", "-I.", "-c", "greeting.c",
                "-o", "greeting.o"]);
            Run(work, compiler, [.. sanitizer, "-std=c11", "-Wall", "-Wextra", "-Werror", "-O1", "-g", "-I.", "-c",
                Path.Combine(GlueExample, "host", "main.c"), "-o", "main.o"]);
            Run(work, swiftc, [
                "-swift-version", "6", "-warnings-as-errors", "-parse-as-library",
                .. (toolchainClang is not null ? (string[])["-sanitize=address"] : []),
                "-import-objc-header", "froglet_foreign.h", "FrogletBindings.swift", Path.Combine(GlueExample, "ios", "Greeter.swift"),
                "main.o", "greeting.o", "-lm", "-o", "host"]);
            (string output, string errors) = RunHost(work, "ulimit -S -v unlimited 2>/dev/null; exec ./host", jvm: false);
            Assert.DoesNotContain("Sanitizer", output + errors, StringComparison.Ordinal);
            Assert.Equal(ExpectedGlueOutput("expected-swift.txt"), output.ReplaceLineEndings("\n"));
        }
        finally
        {
            Directory.Delete(work, recursive: true);
        }
    }

    [Theory]
    [InlineData("expected-jvm.txt")]
    [InlineData("expected-swift.txt")]
    public void TheGlueExample_ReadmeShowsWhatEachRunPrints(string expected)
    {
        string readme = File.ReadAllText(Path.Combine(GlueExample, "README.md")).ReplaceLineEndings("\n");
        Assert.Contains("```text\n" + ExpectedGlueOutput(expected) + "```", readme, StringComparison.Ordinal);
    }

    private static string ExpectedGlueOutput(string name) =>
        File.ReadAllText(Path.Combine(GlueExample, name)).ReplaceLineEndings("\n");

    /// <summary>The example's library for <paramref name="platform"/>, compiled as frog build --lib compiles it.</summary>
    private static (FletCLibraryResult Library, IReadOnlyList<FletForeignFile> Glue) GlueExampleLibrary(string platform)
    {
        string entry = Path.Combine(GlueExample, "greeting.flet");
        FletHost host = new FletHostBuilder()
            .ForPlatform(platform)
            .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .Build();
        FletCLibraryResult library = FletCLibrary.CompileSource(File.ReadAllText(entry), entry, "greeting", host,
            out FletCompilationResult compiled, "greeting.flet");
        Assert.True(compiled.IsSuccess, string.Join("; ", compiled.Diagnostics));
        Assert.Empty(compiled.Diagnostics);
        Assert.True(library.IsSuccess, string.Join("; ", library.Diagnostics));
        return (library, FletForeignBindings.Generate(compiled.Module!.Externs, platform));
    }

    /// <summary>
    /// The library's sources in a new folder, as frog build --lib writes them under src/: the glue's C files are part
    /// of the library's one translation unit; the other glue files go to the application.
    /// </summary>
    private static string WriteGlueExampleLibrary(string platform)
    {
        (FletCLibraryResult library, IReadOnlyList<FletForeignFile> glue) = GlueExampleLibrary(platform);
        string work = Directory.CreateTempSubdirectory("froglet-glue-example-" + platform).FullName;
        File.WriteAllText(Path.Combine(work, library.HeaderFileName), library.Header);
        File.WriteAllText(Path.Combine(work, library.SourceFileName), library.Source + string.Concat(glue
            .Where(file => file.Name.EndsWith(".c", StringComparison.Ordinal))
            .Select(file => $"\n#include \"{file.Name}\"\n")));
        foreach ((string file, string text) in FletCLibraryResult.SupportFiles)
            File.WriteAllText(Path.Combine(work, file), text);
        foreach (FletForeignFile file in glue)
            File.WriteAllText(Path.Combine(work, file.Name), file.Content);
        return work;
    }

    /// <summary>Runs the example's host through /bin/sh; its standard output and error, apart.</summary>
    private static (string Output, string Errors) RunHost(string directory, string command, bool jvm)
    {
        ProcessStartInfo start = new("/bin/sh")
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add(command);
        // The JVM handles SIGSEGV itself (null checks, safepoints) and keeps memory to the end: AddressSanitizer leaves
        // those to it there. Swift's run is checked for leaks: a string the glue returned that nobody freed.
        start.Environment["ASAN_OPTIONS"] = jvm
            ? "detect_leaks=0:handle_segv=0:allow_user_segv_handler=1:detect_stack_use_after_return=0"
            : "detect_leaks=1:halt_on_error=1";
        start.Environment["UBSAN_OPTIONS"] = "print_stacktrace=1:halt_on_error=1";
        using Process process = Process.Start(start)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> errors = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromMinutes(3)))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"{command} did not finish.");
        }
        Assert.True(process.ExitCode == 0, $"the host exited with {process.ExitCode}:\n{output.Result}\n{errors.Result}");
        return (output.Result, errors.Result);
    }
}
