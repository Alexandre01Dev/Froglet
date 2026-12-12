using System.Diagnostics;
using Froglet.Mcp.Tests.Harness;
using Xunit;

namespace Froglet.Mcp.Tests;

/// <summary>
/// <c>frog build --lib</c> through the real <c>frog</c>: the files it writes, a C program linked against them, a build
/// that is the same twice, a refusal that names the parameter, and the command line's own rules. The C ABI itself is
/// tested in Froglet.Tests (CLibraryTests); these tests skip, passing, on a machine without a C compiler.
/// </summary>
public sealed class FrogBuildLibTests : IDisposable
{
    private const string Scoring = """
        /// Scores a game.

        /// Ten points a hit, three off a miss.
        export fun score(hits: Int, misses: Int): Int {
            return hits * 10 - misses * 3;
        }
        export fun greet(name: String): String {
            return "Hello, " + name + "!";
        }
        """;

    private readonly TestFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task BuildLibWritesTheHeaderBothLibrariesAndTheSourcesAndACallerLinksThem()
    {
        _folder.Write("scoring.flet", Scoring);
        (int exitCode, string output, string error) = await RunFrog("build", "--lib", "scoring.flet", "--plain");
        if (NoCompiler(exitCode, error))
            return;
        Assert.True(exitCode == 0, output + error);
        Assert.Contains("Built the C library scoring", output);
        Assert.Contains("scoring_score, scoring_greet", output);

        string build = _folder.Full("build");
        string shared = OperatingSystem.IsWindows() ? "scoring.dll" : OperatingSystem.IsMacOS() ? "libscoring.dylib" : "libscoring.so";
        string archive = OperatingSystem.IsWindows() ? "scoring_static.lib" : "libscoring.a";
        foreach (string file in (string[])["scoring.h", archive, shared, "src/scoring.c", "src/scoring.h", "src/froglet-rt.h",
                     "src/froglet-rt-lib.h", "src/froglet-rt.c"])
            Assert.True(File.Exists(Path.Combine(build, file)), $"frog build --lib did not write {file}");
        string header = File.ReadAllText(Path.Combine(build, "scoring.h"));
        Assert.Contains("Ten points a hit, three off a miss.", header);
        Assert.Contains("SCORING_API scoring_status scoring_score(scoring_runtime *runtime, int64_t hits, int64_t misses, int64_t *result);", header);

        if (OperatingSystem.IsWindows() || (Find("cc") ?? Find("clang")) is not { } compiler)
            return;
        _folder.Write("main.c", """
            #include "scoring.h"
            #include <stdio.h>
            int main(void) {
                scoring_runtime *runtime = NULL;
                if (scoring_runtime_create(&runtime) != SCORING_OK)
                    return 1;
                int64_t points = 0;
                scoring_string greeting = { NULL, 0 };
                scoring_score(runtime, 7, 2, &points);
                scoring_greet(runtime, "frog", 4, &greeting);
                printf("%lld %s\n", (long long)points, greeting.utf8);
                scoring_string_free(&greeting);
                scoring_runtime_destroy(runtime);
                return 0;
            }
            """);
        // Against the static library: the program needs nothing else.
        Run(compiler, ["-std=c11", "-Wall", "-Wextra", "-Werror", "-I", build, "main.c", Path.Combine(build, archive), "-o", "static-caller", "-lm"]);
        Assert.Equal("64 Hello, frog!", Run(_folder.Full("static-caller"), []).Trim());
        // Against the shared one, found through an rpath.
        Run(compiler, ["-std=c11", "-I", build, "main.c", "-L", build, "-lscoring", "-Wl,-rpath," + build, "-o", "shared-caller"]);
        Assert.Equal("64 Hello, frog!", Run(_folder.Full("shared-caller"), []).Trim());
    }

    /// <summary>
    /// A project's own native library (a <c>native</c> block built from C) is copied beside the shared library that
    /// imports it, where a host loading that library by its path finds it; and a second build, which takes it from
    /// frog's build cache, still links it (on Windows through its import library, which the cache keeps with it).
    /// </summary>
    [Fact]
    public async Task TheProjectsOwnNativeLibraryIsCopiedBesideTheSharedLibraryAndLinksFromTheCacheToo()
    {
        _folder.Write("twice/project.pad", """
            project twice {
                include std
                native twice {
                    source = "csrc"
                    files  = ["twice.c"]
                }
            }
            """);
        _folder.Write("twice/csrc/twice.c", """
            #include <stdint.h>
            #if defined(_WIN32)
            __declspec(dllexport)
            #else
            __attribute__((visibility("default")))
            #endif
            int64_t twice_it(int64_t x) { return 2 * x; }
            """);
        _folder.Write("twice/twice.flet", """
            extern "twice" fun twice_it(x: Int): Int
            export fun doubled(x: Int): Int { return twice_it(x); }
            """);
        (int exitCode, string output, string error) = await RunFrogIn("twice", "build", "--lib", "twice.flet", "--name", "doubler", "--shared", "--plain");
        if (NoCompiler(exitCode, error))
            return;
        Assert.True(exitCode == 0, output + error);
        string native = OperatingSystem.IsWindows() ? "twice.dll" : OperatingSystem.IsMacOS() ? "libtwice.dylib" : "libtwice.so";
        Assert.True(File.Exists(_folder.Full("twice/build/" + native)), output);
        Assert.Contains("copied beside it", output);

        // The project's native folder gone, the next install takes the library from the build cache.
        Directory.Delete(_folder.Full("twice/.frog"), recursive: true);
        File.Delete(_folder.Full("twice/build/" + native));
        (exitCode, output, error) = await RunFrogIn("twice", "build", "--lib", "twice.flet", "--name", "doubler", "--shared", "--plain");
        Assert.True(exitCode == 0, output + error);
        Assert.True(File.Exists(_folder.Full("twice/build/" + native)), output);
    }

    [Fact]
    public async Task TwoBuildsInTwoFoldersAreTheSameBytes()
    {
        _folder.Write("scoring.flet", Scoring);
        (int first, string output, string error) = await RunFrog("build", "--lib", "scoring.flet", "--plain", "-o", "one");
        if (NoCompiler(first, error))
            return;
        Assert.True(first == 0, output + error);
        (int second, output, error) = await RunFrog("build", "--lib", "scoring.flet", "--plain", "--output", "elsewhere/two");
        Assert.True(second == 0, output + error);
        foreach (string file in Directory.EnumerateFiles(_folder.Full("one"), "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(_folder.Full("one"), file);
            Assert.True(File.ReadAllBytes(file).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(_folder.Full("elsewhere/two"), relative))),
                $"{relative} differs between two builds");
        }
    }

    [Fact]
    public async Task StaticOrSharedBuildsOnlyThatOneAndNameChangesThePrefix()
    {
        _folder.Write("scoring.flet", Scoring);
        (int exitCode, string output, string error) = await RunFrog("build", "--lib", "scoring.flet", "--plain", "--static", "--name", "points");
        if (NoCompiler(exitCode, error))
            return;
        Assert.True(exitCode == 0, output + error);
        string[] files = Directory.EnumerateFiles(_folder.Full("build")).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray()!;
        Assert.Equal(OperatingSystem.IsWindows() ? ["points.h", "points_static.lib"] : ["libpoints.a", "points.h"], files);
        Assert.Contains("points_status points_score(points_runtime *runtime", File.ReadAllText(_folder.Full("build/points.h")));
    }

    [Fact]
    public async Task MallocChoosesTheAllocatorTheArchiveCarriesAndRefusesAnUnknownOne()
    {
        // --malloc takes a value (a merge once had to keep it among the value options): mimalloc puts its own object,
        // and its symbols, into the archive; system, the default, leaves them out; anything else is a usage error.
        _folder.Write("scoring.flet", Scoring);
        (int exitCode, string output, string error) = await RunFrog("build", "--lib", "scoring.flet", "--plain", "--static",
            "--malloc", "mimalloc", "-o", "with");
        if (NoCompiler(exitCode, error))
            return;
        Assert.True(exitCode == 0, output + error);
        (int systemCode, output, error) = await RunFrog("build", "--lib", "scoring.flet", "--plain", "--static",
            "--malloc", "system", "-o", "without");
        Assert.True(systemCode == 0, output + error);
        string archive = OperatingSystem.IsWindows() ? "scoring_static.lib" : "libscoring.a";
        string Bytes(string folder) => System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(_folder.Full(Path.Combine(folder, archive))));
        Assert.Contains("mi_malloc", Bytes("with"));
        Assert.DoesNotContain("mi_malloc", Bytes("without"));

        (int unknownCode, _, error) = await RunFrog("build", "--lib", "scoring.flet", "--plain", "--malloc", "jemalloc");
        Assert.Equal(64, unknownCode);
        Assert.Contains("--malloc 'jemalloc' is not an allocator", error);
    }

    [Fact]
    public async Task TheManifestsAllocatorIsTheLibrarysAndMallocWinsOverIt()
    {
        // A library is built on the C library's malloc under auto, on Windows too (a host loads and budgets it); the
        // manifest's allocator = mimalloc puts mimalloc in; --malloc malloc takes it out again.
        _folder.Write("scoring.flet", Scoring);
        (int exitCode, string output, string error) = await RunFrog("build", "--lib", "scoring.flet", "--plain", "--static",
            "-o", "auto");
        if (NoCompiler(exitCode, error))
            return;
        Assert.True(exitCode == 0, output + error);
        _folder.Write("project.pad", "project scoring {\n    allocator = mimalloc\n}\n");
        (int manifestCode, output, error) = await RunFrog("build", "--lib", "scoring.flet", "--plain", "--static", "-o", "manifest");
        Assert.True(manifestCode == 0, output + error);
        (int overrideCode, output, error) = await RunFrog("build", "--lib", "scoring.flet", "--plain", "--static",
            "--malloc", "malloc", "-o", "override");
        Assert.True(overrideCode == 0, output + error);
        string archive = OperatingSystem.IsWindows() ? "scoring_static.lib" : "libscoring.a";
        string Bytes(string folder) => System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(_folder.Full(Path.Combine(folder, archive))));
        Assert.DoesNotContain("mi_malloc", Bytes("auto"));
        Assert.Contains("mi_malloc", Bytes("manifest"));
        Assert.DoesNotContain("mi_malloc", Bytes("override"));

        _folder.Write("project.pad", "project scoring {\n    allocator = jemalloc\n}\n");
        (int unknownCode, output, error) = await RunFrog("build", "--lib", "scoring.flet", "--plain", "-o", "unknown");
        Assert.NotEqual(0, unknownCode);
        Assert.Contains("project.pad:2 'jemalloc' is not an allocator: the allocator of native builds is auto, malloc or mimalloc",
            output + error);
    }

    [Fact]
    public async Task AnExportedClassIsBuiltWithItsMembersAndAMemberThatCannotCrossIsAWarning()
    {
        _folder.Write("geo.flet", """
            export class Point {
                var x: Float = 0.0;
                init(x: Float) {
                    this.x = x;
                }
                @symbol("geo_point_double")
                fun twice(): Float { return this.x * 2.0; }
                fun maybe(value: Int?): Int { return 1; }
            }
            """);
        (int exitCode, string output, string error) = await RunFrog("build", "--lib", "geo.flet", "--plain", "--static");
        if (NoCompiler(exitCode, error))
            return;
        Assert.True(exitCode == 0, output + error);
        Assert.Contains("FLETC1518", output + error);
        Assert.Contains("Point.maybe(value: Int?)", output + error);
        Assert.Contains("1 export left out", output);
        string header = File.ReadAllText(_folder.Full("build/geo.h"));
        Assert.Contains("GEO_API geo_status geo_Point_new(geo_runtime *runtime, double x, geo_Point **result);", header);
        Assert.Contains("GEO_API geo_status geo_point_double(geo_runtime *runtime, geo_Point *self, double *result);", header);
        Assert.Contains("GEO_API geo_status geo_Point_set_x(geo_runtime *runtime, geo_Point *self, double value);", header);
        Assert.DoesNotContain("maybe(geo_runtime", header);
    }

    [Fact]
    public async Task ASignatureThatCannotCrossFailsTheBuildNamingTheParameter()
    {
        _folder.Write("maybe.flet", "export fun pick(value: Int?): Int { return 1; }\n");
        (int exitCode, string output, string error) = await RunFrog("build", "--lib", "maybe.flet", "--plain");
        Assert.Equal(1, exitCode);
        Assert.Contains("cannot be built as a C library", error);
        Assert.Contains("FLETC1515", error);
        Assert.Contains("parameter 'value'", error);
        Assert.False(Directory.Exists(_folder.Full("build")));
    }

    /// <summary>
    /// --page given the web build's page (a module script, froglet-page.js, and no application/froglet script) is
    /// refused before anything is built: it would get the templates and a native host would still run nothing in it,
    /// an empty page with no message. The refusal says so and names the source page beside the entry.
    /// </summary>
    [Fact]
    public async Task APageWithOnlyAModuleScriptIsRefusedNamingTheSourcePage()
    {
        _folder.Write("src/geom.fletx", """
            include std.dom;
            export fun start() { document.body.append(<p>geom</p>); }
            """);
        _folder.Write("src/index.html",
            "<!doctype html>\n<html><body><script type=\"application/froglet\" src=\"geom.fletx\"></script></body></html>\n");
        const string webPage = "<!doctype html>\n<html><body><link rel=\"modulepreload\" href=\"geom.js\">" +
            "<script type=\"module\" src=\"froglet-page.js\" data-froglet=\"geom.js\"></script></body></html>\n";
        _folder.Write("dist/index.html", webPage);
        (int exitCode, _, string error) = await RunFrog("build", "--lib", "--shared", "src/geom.fletx", "--page",
            "dist/index.html", "--plain");
        Assert.Equal(1, exitCode);
        Assert.Contains("is a web page, not a native one", error);
        Assert.Contains("Native page expected, module script found: use ", error);
        Assert.Contains(Path.Combine("src", "index.html"), error);
        Assert.Equal(webPage, File.ReadAllText(_folder.Full("dist/index.html")));
        Assert.False(Directory.Exists(_folder.Full("src/build")));
    }

    [Fact]
    public async Task BuildWithoutLibIsAUsageErrorAndHelpDescribesTheCommand()
    {
        _folder.Write("scoring.flet", Scoring);
        (int exitCode, _, string error) = await RunFrog("build", "scoring.flet", "--plain");
        Assert.Equal(64, exitCode);
        Assert.Contains("frog build --lib", error);

        (int helpCode, string help, string helpError) = await RunFrog("help", "build", "--plain");
        Assert.True(helpCode == 0, help + helpError);
        Assert.Contains("build --lib [file.flet] [--static | --shared] [-o <folder>]", help);
        Assert.Contains("Docs/froglet/c-abi.md", help);
        (_, string overview, _) = await RunFrog("help", "--plain");
        Assert.Contains("build --lib [file.flet]", overview);
    }

    /// <summary>
    /// A project with a site folder (FROGLET_SPEC.md §15.1.3) builds the whole runnable site there in one command: the
    /// library where the host loads it, named after the application's file; the page, carrying the app's title and theme
    /// colours and linking the manifest copied from public/; and the public files, icons in their sub-folder. Sources
    /// in sub-folders import each other by their dotted path from src/.
    /// </summary>
    [Fact]
    public async Task AProjectWithASiteFolderBuildsTheWholeSiteThere()
    {
        _folder.Write("project.pad", """
            project tracker {
                include std
                sources = "src"
                site    = "dist"
                public  = "public"
                app {
                    title            = "Tracker"
                    theme-color      = "#ffffff"
                    theme-color-dark = "#1c1f26"
                }
            }
            """);
        _folder.Write("src/model/greeting.flet", "export fun greeting(): String {\n    return \"Hello\";\n}\n");
        _folder.Write("src/app.fletx", """
            include std.dom;
            include model.greeting as g;
            export fun App(): Node { return <p class="hello">{g.greeting()}</p>; }
            """);
        // (Its native entry, as Scalpel's: what the library exports; App returns a Node, which does not cross the C ABI.)
        _folder.Write("src/app.native.fletx", """
            include std.dom;
            include model.greeting as g;
            export fun start() { print(g.greeting()); }
            """);
        _folder.Write("public/manifest.json", "{\"name\": \"Tracker\"}");
        _folder.Write("public/icons/app-192.png", "png");
        (int exitCode, string output, string error) = await RunFrog("build", "--lib", "src/app.fletx", "--shared", "--plain");
        if (NoCompiler(exitCode, error))
            return;
        Assert.True(exitCode == 0, output + error);
        Assert.Contains("Built the C library app", output);
        Assert.Contains("app_start", output);

        string shared = OperatingSystem.IsWindows() ? "app.dll" : OperatingSystem.IsMacOS() ? "libapp.dylib" : "libapp.so";
        Assert.True(File.Exists(_folder.Full("dist/.lily/froglet/" + shared)), output);
        Assert.Equal("{\"name\": \"Tracker\"}", File.ReadAllText(_folder.Full("dist/manifest.json")));
        Assert.True(File.Exists(_folder.Full("dist/icons/app-192.png")));
        Assert.False(Directory.Exists(_folder.Full("build")), "nothing is written outside the site");
        Assert.False(File.Exists(_folder.Full("src/app.html")), "nothing is written beside the sources");
        string page = File.ReadAllText(_folder.Full("dist/app.html"));
        Assert.Contains("<title>Tracker</title>", page);
        Assert.Contains("<meta name=\"theme-color\" content=\"#ffffff\" media=\"(prefers-color-scheme: light)\">", page);
        Assert.Contains("<meta name=\"theme-color\" content=\"#1c1f26\" media=\"(prefers-color-scheme: dark)\">", page);
        Assert.Contains("<link rel=\"manifest\" href=\"manifest.json\">", page);
        Assert.Contains("src=\"app.fletx\"", page);
    }

    // ---- A MinGW toolchain's runtime (FrogNativeTools.LinkArguments) -----------------------------------------------

    /// <summary>
    /// Counts words in a PersistentMap. Its trie counts bits with __builtin_popcount, which MinGW's gcc compiles as a call
    /// to __popcountdi2 in libgcc_s_seh-1.dll: the DLL scalpel.dll was (a plain Map needs no libgcc).
    /// </summary>
    private const string WordCount = """
        /// How many different words "w0" … "w6" a count of n gives.
        export fun distinct(n: Int): Int {
            var counts = PersistentMap<String, Int>({});
            for (i in 0..n) {
                String word = "w${i % 7}";
                counts = counts.set(word, counts.get(word, 0) + 1);
            }
            return counts.length;
        }
        """;

    /// <summary>
    /// A compiler that builds for MinGW links the library with -static, so the DLL needs no DLL of the toolchain's.
    /// Checked everywhere with a stand-in compiler that says it builds for x86_64-w64-mingw32 and records its command
    /// lines; the next test checks the real DLL on Windows.
    /// </summary>
    [Fact]
    public async Task ForAMinGwCompiler_TheSharedLibraryLinksTheToolchainsRuntimeIn()
    {
        if (OperatingSystem.IsWindows())
            return;
        string compiler = WriteStandInCompiler("x86_64-w64-mingw32");
        // The module the Windows test below builds with MinGW's gcc: compiled to C here on every machine.
        _folder.Write("words.flet", WordCount);
        (int exitCode, string output, string error) = await RunFrog("build", "--lib", "words.flet", "--shared",
            "--cc", compiler, "--plain");
        Assert.True(exitCode == 0, output + error);
        string link = Assert.Single(File.ReadAllLines(_folder.Full("cc.log")), line => line.Contains(" -shared ", StringComparison.Ordinal));
        Assert.Contains(" -static ", link, StringComparison.Ordinal);

        // A compiler for another target links as before.
        File.Delete(_folder.Full("cc.log"));
        compiler = WriteStandInCompiler("x86_64-linux-gnu");
        (exitCode, output, error) = await RunFrog("build", "--lib", "words.flet", "--shared", "--cc", compiler, "--plain");
        Assert.True(exitCode == 0, output + error);
        Assert.DoesNotContain(File.ReadAllLines(_folder.Full("cc.log")), line => line.Contains("-static", StringComparison.Ordinal));
    }

    /// <summary>frog run --native links a program the same way: it runs without MinGW on PATH.</summary>
    [Fact]
    public async Task ForAMinGwCompiler_ANativeProgramLinksTheToolchainsRuntimeIn()
    {
        if (OperatingSystem.IsWindows())
            return;
        string compiler = WriteStandInCompiler("x86_64-w64-windows-gnu");
        _folder.Write("main.flet", "print(6 * 7)\n");
        (int exitCode, string output, string error) = await RunFrog("run", "main.flet", "--native", "--cc", compiler, "--plain");
        Assert.True(exitCode == 0, output + error);
        Assert.Contains("42", output);
        string link = Assert.Single(File.ReadAllLines(_folder.Full("cc.log")), line => line.Contains(" -o ", StringComparison.Ordinal));
        Assert.Contains(" -static ", link, StringComparison.Ordinal);
    }

    /// <summary>
    /// On Windows, with MinGW's gcc (FROGLET_MINGW_CC, else gcc on PATH when it builds for MinGW): every DLL the built
    /// library imports is beside it or in System32, which is where a host that loads it with the safe search order
    /// looks (the CPU renderer's error 126 when libwinpthread-1.dll was neither).
    /// </summary>
    [Fact]
    public async Task OnWindows_ADllBuiltByMinGwImportsNothingButTheSystemsDlls()
    {
        if (!OperatingSystem.IsWindows() || await MinGwCompiler() is not { } compiler)
            return;
        _folder.Write("words.flet", WordCount);
        (int exitCode, string output, string error) = await RunFrog("build", "--lib", "words.flet", "--shared",
            "--cc", compiler, "--plain");
        Assert.True(exitCode == 0, output + error);
        string build = _folder.Full("build");
        IReadOnlyList<string> imports = PeImports.Read(Path.Combine(build, "words.dll"));
        Assert.NotEmpty(imports);
        Assert.All(imports, name => Assert.True(
            File.Exists(Path.Combine(Environment.SystemDirectory, name)) || name.StartsWith("api-ms-win-", StringComparison.OrdinalIgnoreCase) ||
            File.Exists(Path.Combine(build, name)),
            $"words.dll imports {name}, which is neither beside it nor in System32: {string.Join(", ", imports)}"));
        Assert.DoesNotContain(imports, name => name.StartsWith("libgcc", StringComparison.OrdinalIgnoreCase) ||
                                               name.StartsWith("libwinpthread", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// On Windows, with LLVM for Windows' clang (it builds for MSVC): the library is built for MSVC with Visual C++'s
    /// headers, as frog run --native builds a program. Forced to MinGW's target it looked for MinGW's headers, which
    /// LLVM does not ship, and stopped at 'math.h' file not found.
    /// </summary>
    [Fact]
    public async Task OnWindows_LlvmClangBuildsTheDllForMsvc()
    {
        if (!OperatingSystem.IsWindows() || await MsvcClang() is not { } compiler)
            return;
        _folder.Write("words.flet", WordCount);
        (int exitCode, string output, string error) = await RunFrog("build", "--lib", "words.flet", "--shared",
            "--cc", compiler, "--plain");
        Assert.True(exitCode == 0, output + error);
        string build = _folder.Full("build");
        IReadOnlyList<string> imports = PeImports.Read(Path.Combine(build, "words.dll"));
        Assert.DoesNotContain(imports, name => name.StartsWith("libgcc", StringComparison.OrdinalIgnoreCase) ||
                                               name.StartsWith("libwinpthread", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The import reader itself, on a PE file every machine has: this test assembly, which imports mscoree.dll.</summary>
    [Fact]
    public void PeImports_ReadsTheDllsAFileImports()
    {
        Assert.Equal(["mscoree.dll"], PeImports.Read(typeof(FrogBuildLibTests).Assembly.Location));
    }

    /// <summary>
    /// A stand-in C compiler (a shell script): it says it builds for <paramref name="target"/>, records each command line
    /// in cc.log, and writes a program printing 42 wherever -o points.
    /// </summary>
    private string WriteStandInCompiler(string target)
    {
        string log = _folder.Full("cc.log");
        string path = _folder.Write("stand-in-cc", $$"""
            #!/bin/sh
            case "$1" in
                -dumpmachine) echo {{target}}; exit 0 ;;
                --version) echo "stand-in-cc 1.0"; exit 0 ;;
            esac
            echo " $* " >> '{{log}}'
            out=""
            while [ $# -gt 0 ]; do
                if [ "$1" = "-o" ]; then out="$2"; fi
                shift
            done
            if [ -n "$out" ]; then printf '#!/bin/sh\necho 42\n' > "$out"; chmod +x "$out"; fi
            """.ReplaceLineEndings("\n"));
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }

    /// <summary>MinGW's gcc: FROGLET_MINGW_CC, else gcc on PATH when it says it builds for MinGW.</summary>
    private static async Task<string?> MinGwCompiler()
    {
        string? candidate = Environment.GetEnvironmentVariable("FROGLET_MINGW_CC") is { Length: > 0 } configured
            ? configured : Find("gcc.exe");
        if (candidate is null || !File.Exists(candidate))
            return null;
        ProcessStartInfo start = new(candidate, "-dumpmachine") { RedirectStandardOutput = true, UseShellExecute = false };
        using Process process = Process.Start(start)!;
        string target = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        return target.Contains("mingw", StringComparison.OrdinalIgnoreCase) ? candidate : null;
    }

    /// <summary>clang on PATH when it builds for MSVC (LLVM for Windows), else null.</summary>
    private static async Task<string?> MsvcClang()
    {
        string? candidate = Find("clang.exe");
        if (candidate is null || !File.Exists(candidate))
            return null;
        ProcessStartInfo start = new(candidate, "-dumpmachine") { RedirectStandardOutput = true, UseShellExecute = false };
        using Process process = Process.Start(start)!;
        string target = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        return target.Contains("windows-msvc", StringComparison.OrdinalIgnoreCase) ? candidate : null;
    }

    private static bool NoCompiler(int exitCode, string error) =>
        exitCode != 0 && error.Contains("No C compiler", StringComparison.OrdinalIgnoreCase);

    private Task<(int ExitCode, string Output, string Error)> RunFrog(params string[] arguments) =>
        RunFrogIn("", arguments);

    /// <summary>frog run in <paramref name="folder"/>, relative to the test's folder ("" for the folder itself).</summary>
    private async Task<(int ExitCode, string Output, string Error)> RunFrogIn(string folder, params string[] arguments)
    {
        ProcessStartInfo start = new("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = folder.Length == 0 ? _folder.Path : _folder.Full(folder),
        };
        start.ArgumentList.Add(RepositoryLayout.FrogAssemblyPath);
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        // Its own home: frog run --native caches the programs it builds there, never in the user's.
        start.Environment["FROG_HOME"] = _folder.Full("frog-home");
        using Process frog = Process.Start(start)!;
        Task<string> output = frog.StandardOutput.ReadToEndAsync();
        Task<string> error = frog.StandardError.ReadToEndAsync();
        using CancellationTokenSource timeout = new(TimeSpan.FromMinutes(3));
        await frog.WaitForExitAsync(timeout.Token);
        return (frog.ExitCode, await output, await error);
    }

    private string Run(string file, string[] arguments)
    {
        ProcessStartInfo start = new(file)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = _folder.Path,
        };
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        using Process process = Process.Start(start)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromMinutes(2)))
        {
            process.Kill(entireProcessTree: true);
            Assert.Fail($"{Path.GetFileName(file)} did not finish within two minutes.");
        }
        Assert.True(process.ExitCode == 0, $"{Path.GetFileName(file)} failed: {error.Result}{output.Result}");
        return output.Result;
    }

    private static string? Find(string tool) =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Where(directory => directory.Length > 0)
            .Select(directory => Path.Combine(directory, tool))
            .FirstOrDefault(File.Exists);
}
