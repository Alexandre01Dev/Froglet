using System.Text;
using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.Platforms;
using Froglet.Extensions;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.ProjectSystem;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.Syntax;
using Froglet.Text;
using Xunit;
using Xunit.Abstractions;

namespace Froglet.Tests.SelfHost;

/// <summary>
/// The self-hosted bytecode compiler (Tools/FletSelfHost/Compilation) against the C# one. Both compile the same file
/// the same way, against the same host: what <c>FletCompilation</c> does for a file with no project manifest, on the
/// compilation platform's pass (<c>CompilePlatform</c>) — the entry parsed; the extension pipeline over the host's
/// (empty) package set; the platform selection of a project with no 'platforms' line; the module graph
/// (<see cref="SourceModuleGraphBuilder"/>) with the default standard library; then <see cref="BytecodeCompiler"/> in the
/// gradual edition. Their canonical dumps (<see cref="FletSelfHostModuleDump"/>) must be equal, diagnostics included;
/// a program the port compiled then runs on the C# virtual machine, read back from its dump, and must print what the
/// C# compiler's module prints.
/// </summary>
/// <remarks>
/// A file is skipped, and counted as such, when it needs what the port leaves out: the Froglet side reports one of the
/// FLETSH diagnostics (extension lowering, platform constructs, synthesized source, module providers). Left out on
/// both sides: the manifest, the other targeted platforms' passes and their merge, and host analyzers (the host has
/// none).
/// </remarks>
public sealed class FletSelfHostBytecodeTests(ITestOutputHelper log)
{
    /// <summary>The compilation the port reproduces, in C#: its module (null when it fails) and diagnostics.</summary>
    public static (BytecodeModule? Module, IReadOnlyList<Diagnostic> Diagnostics) Compile(string path, FletHost host)
        => FletSelfHostReference.Compile(SourceText.From(File.ReadAllText(path, Encoding.UTF8), path), host);

    /// <summary>The dump of <see cref="Compile"/>.</summary>
    public static string Reference(string path, FletHost host)
    {
        (BytecodeModule? module, IReadOnlyList<Diagnostic> diagnostics) = Compile(path, host);
        return FletSelfHostModuleDump.Write(module, diagnostics);
    }

    /// <summary>The port's FletHost.load reads every entry of the surface the C# host's tables hold.</summary>
    [Fact]
    public void TheHostSurfaceReadsBack()
    {
        string directory = Directory.CreateTempSubdirectory("froglet-selfhost-host").FullName;
        try
        {
            FletHost host = FletSelfHostHostSurface.CreateHost(TextWriter.Null);
            string surfacePath = Path.Combine(directory, "host-surface.txt");
            string summaryPath = Path.Combine(directory, "summary.txt");
            File.WriteAllText(surfacePath, FletSelfHostHostSurface.Write(host), new UTF8Encoding(false));
            long exitCode = FletSelfHostPaths.RunDriver(
                "hostSurfaceSummary", [FletValue.FromString(surfacePath), FletValue.FromString(summaryPath)], out string output, "CompileDriver");
            Assert.True(exitCode == 0, $"hostSurfaceSummary returned {exitCode}: {output}");
            Assert.Equal(FletSelfHostHostSurface.Summary(host), File.ReadAllText(summaryPath, Encoding.UTF8));
        }
        finally
        {
            FletSelfHostPaths.DeleteDirectory(directory);
        }
    }

    /// <summary>
    /// The dump holds the whole module: read back, it is written again identically, and the module read back prints
    /// what the compiled one prints. Checks the format alone, with the C# compiler on both sides.
    /// </summary>
    [Fact]
    public void TheModuleDumpRoundTrips()
    {
        string root = FletSelfHostPaths.RepositoryRoot();
        List<string> failures = [];
        int count = 0;
        foreach (string path in Directory.EnumerateFiles(Path.Combine(root, "Tests", "Froglet.Corpus", "programs"), "*.flet")
                     .OrderBy(file => file, StringComparer.Ordinal))
        {
            FletHost host = FletSelfHostHostSurface.CreateHost(TextWriter.Null);
            string written = Reference(path, host);
            BytecodeModule? module = FletSelfHostModuleDump.Read(written);
            if (module is null)
                continue;
            count++;
            string diagnostics = written[written.IndexOf("diagnostics ", StringComparison.Ordinal)..];
            string again = FletSelfHostModuleDump.Write(module, []);
            again = again[..again.IndexOf("diagnostics ", StringComparison.Ordinal)] + diagnostics;
            if (again != written)
            {
                failures.Add(FletSelfHostParityTests.FirstDifference(path, written, again));
                continue;
            }
            string? mismatch = CompareRuns(path, module);
            if (mismatch is not null)
                failures.Add(mismatch);
        }
        log.WriteLine($"{count} module(s) round-tripped.");
        Assert.True(count > 0);
        Assert.True(failures.Count == 0, string.Join("\n", failures.Take(10)));
    }

    /// <summary>Every program of the differential corpus (Tests/Froglet.Corpus/programs), compiled and run.</summary>
    [Fact]
    public void TheCorpusProgramsCompileAndRunAsInCSharp()
    {
        string root = FletSelfHostPaths.RepositoryRoot();
        List<string> files = Directory.EnumerateFiles(Path.Combine(root, "Tests", "Froglet.Corpus", "programs"), "*.flet")
            .OrderBy(file => file, StringComparer.Ordinal)
            .ToList();
        AssertParity(files, run: true);
    }

    [Fact]
    public void BundledParallelSourceCompilesAsInCSharp() =>
        AssertStandalonePrograms("parallel",
        [
            "include std.parallel as p;\nfun square(n: Int): Int { return n * n; }\nprint(p.sumBlocking(1000, square, sequential: false));",
            "import std.parallel.{pool, shutdown};\nconst workers = pool(2);\nshutdown(workers);",
            "include std.parallel as p;\nimport std.parallel.{shutdown};\nconst workers = p.pool(2);\nshutdown(workers);"
        ]);

    [Fact]
    public void JavaExternsCompileAsInCSharp() =>
        AssertStandalonePrograms("java",
        [
            "extern \"java:java.lang.Math\" fun abs(a: Int): Int as \"abs(I)I\"",
            "extern \"java:java.lang.Math\" fun abs(a: Int): Int as \"abs(Q)I\"",
            "extern \"java:java.lang.Math\" fun abs(a: Int): Int as \"abs(D)D\"",
            "extern \"java:java.lang.Math\" fun abs(a: Int): Int as \"abs(I)D\"",
            "extern \"java:java.lang.Math\" fun abs(a: Int): Int as \"abs(II)I\"",
            "extern \"java:java.lang.Integer\" fun parse(a: String): Int as \"parseInt(Ljava/lang/String;)I\"",
            "extern \"java:1bad\" fun f(): Void",
            "extern \"java:a.B\" fun f(a: Bool): Void as \"f(Z)V\""
        ]);

    [Fact]
    public void PlatformAndTargetSelectionsCompileAsInCSharp() =>
        AssertStandalonePrograms("selection",
        [
            "@target(jvm)\nextern \"java:java.lang.Math\" fun abs(a: Int): Int\n",
            "abstract fun engine(): String\n\n@target(jvm)\nfun engine(): String { return \"jvm\" }\n\n@target(native)\nfun engine(): String { return \"native\" }\nprint(engine())",
            "target jvm\n\nexport fun where(): String { return \"jvm only\" }",
            "target native\r\nplatform desktop\r\nprint(7)",
            "var x = when target {\n native => 1\n _ => 0\n}\nprint(x)",
            "var x = when platform {\n mobile => 1\n _ => 0\n}\nprint(x)",
            "when target {\n jvm => { print(1) }\n _ => { print(2) }\n}",
            "@target(web)",
            "fun size(x: Int): Int { return 1 }\nfun size(x: String): Int { return 2 }\n@platform(linux)\nfun size(x: String): Int { return 20 }\nprint(size(1))\nprint(size(\"a\"))",
            "fun size(x: Int): Int { return 1 }\nfun size(x: String): Int { return 2 }\n@target(native)\nfun size(x: Bool): Int { return 3 }\nprint(size(1))",
            "fun f(): Int { return 7 }\n@target(jvm)\nfun f(): Int { return 4 }\nprint(f())",
            "@target(native)\n@platform(desktop)\nfun f(): Int { return 7 }\nprint(f())",
            "@target(native) @platform(android)\nfun f(): Int { return 4 }\nfun f(): Int { return 1 }\nprint(f())"
        ]);

    [Fact]
    public void InteropHeadersAndBridgeImportsCompileAsInCSharp() =>
        AssertStandalonePrograms("interop",
        [
            "interop python\n",
            "include std\ninterop python\n",
            "interop ruby\nimport ruby \"math\"",
            "include froglet.python\n",
            "import python \"os.path\"\ninclude froglet.python\n",
            "interop python\nimport python \"math\" as m\n",
            "interop java\nimport java \"java.lang.Math\" as math\n"
        ]);

    private void AssertStandalonePrograms(string name, string[] programs)
    {
        string directory = Directory.CreateTempSubdirectory($"froglet-selfhost-{name}").FullName;
        try
        {
            List<string> files = [];
            foreach (string source in programs)
            {
                string path = Path.Combine(directory, $"{name}-{files.Count}.flet");
                File.WriteAllText(path, source, new UTF8Encoding(false));
                files.Add(path);
            }
            AssertParity(files, run: false, requireAll: true);
        }
        finally
        {
            FletSelfHostPaths.DeleteDirectory(directory);
        }
    }

    [Fact]
    public void WorkerFunctionAndChannelOptionsCompileAsInCSharp()
    {
        string directory = Directory.CreateTempSubdirectory("froglet-selfhost-workers").FullName;
        try
        {
            const string Apply = "fun apply(f: worker fun(Int): Int, n: Int): Int { return Worker.spawn(f, n).joinBlocking(); }\n";
            string[] programs =
            [
                Apply + "fun twice(n: Int): Int { return n * 2; }\nprint(apply(twice, 2));",
                Apply + "fun test() { var x = 1; print(apply(fun(n: Int): Int { return n + x; }, 3)); }",
                Apply + "fun test() { var f = fun(n: Int): Int { return n; }; print(apply(f, 3)); }",
                "fun first(tasks: List<worker fun(): Int>): Int { return Worker.spawn(tasks[0]).joinBlocking(); }",
                "fun send(f: worker fun(): Int, c: WorkerChannel<Any>) { c.sendBlocking(f); }",
                "var c = WorkerChannel<Int>(closeWhenIdle: true);",
                "var c = WorkerChannel<Int>(closeWhenIdle: false, capacity: 8);",
                "var c = WorkerChannel<Int>(8, closeWhenIdle: true);",
                "var c = WorkerChannel<Int>(closeWhenIdle: false, closeWhenIdle: true);",
                "var c = WorkerChannel<Int>(closeWhenIdle: 3);"
            ];
            List<string> files = [];
            foreach (string source in programs)
            {
                string path = Path.Combine(directory, $"worker-{files.Count}.flet");
                File.WriteAllText(path, source, new UTF8Encoding(false));
                files.Add(path);
            }
            AssertParity(files, run: false);
        }
        finally
        {
            FletSelfHostPaths.DeleteDirectory(directory);
        }
    }

    [Fact]
    public void FutureCombinatorsCompileAsInCSharp()
    {
        string directory = Directory.CreateTempSubdirectory("froglet-selfhost-combinators").FullName;
        try
        {
            string[] programs =
            [
                """
                async fun run(): Int {
                    List<Int> values = await Future.all([Future.resolved(2), Future.resolved(5)]);
                    String first = await Future.any([Future.resolved("ok")]);
                    print(values, first);
                    return 0;
                }
                run().detach();
                """,
                "async fun f() { String wrong = await Future.all([Future.resolved(1)]); }",
                "fun f() { Future.any(); }",
                "fun f(Future: Any) { Future.all([]); }"
            ];
            List<string> files = [];
            foreach (string source in programs)
            {
                string path = Path.Combine(directory, $"futures-{files.Count}.flet");
                File.WriteAllText(path, source, new UTF8Encoding(false));
                files.Add(path);
            }
            AssertParity(files, run: false);
        }
        finally
        {
            FletSelfHostPaths.DeleteDirectory(directory);
        }
    }

    [Fact]
    public void LiteralArgumentsAndLibrarySyntaxCompileAsInCSharp()
    {
        string directory = Directory.CreateTempSubdirectory("froglet-selfhost-arguments").FullName;
        try
        {
            string[] programs =
            [
                "fun f(xs: List<Int>?) { print(xs); }\nf([1, 2]);\nf([]);",
                "fun f(xs: Map<String, Int>?) { print(xs); }\nf({\"k\": 3});\nf({});",
                "fun f(xs: List<Int>) { print(xs); }\nf([\"wrong\"]);",
                "extern \"kotlin:a.B\" fun f(): String free \"release\"\n",
                "import units.* with syntax\n",
                "import units.one with syntax\n",
                "import units.{one} with syntax\nprint(one());",
                "include units as u with syntax\n",
                "fun f(on: Int): Int { return on; }\nprint(f(on: 9));",
                "fun keep(f: Map<String, worker fun(): Int>) { }",
                "fun make(): worker fun(): Int { return fun(): Int { return 1; }; }"
            ];
            List<string> files = [];
            foreach (string source in programs)
            {
                string path = Path.Combine(directory, $"argument-{files.Count}.flet");
                File.WriteAllText(path, source, new UTF8Encoding(false));
                files.Add(path);
            }
            AssertParity(files, run: false);
        }
        finally
        {
            FletSelfHostPaths.DeleteDirectory(directory);
        }
    }

    /// <summary>A Float sum() adds in eight lanes: the same instructions from both compilers, and the same Float.</summary>
    [Fact]
    public void FloatSumLanesCompileAsInCSharp()
    {
        string directory = Directory.CreateTempSubdirectory("froglet-selfhost-lanes").FullName;
        try
        {
            string path = Path.Combine(directory, "lanes.flet");
            File.WriteAllText(path, """
                List<Float> xs = [0.5, 10000000000000000.0, 1.0, -10000000000000000.0, 0.25, 3.0, 7.5, 0.125, 9.0, 2.0];
                print(str(xs.sum()));
                print(str(xs.map(x -> x * 0.5).sum()));
                print(str(xs.filter(x -> x > 0.0).map(x -> x * 0.5).sum()));
                print(str(xs.take(7).sum()));
                print(str(xs.takeWhile(x -> x > -1.0).sum()));
                List<Int> ns = [1, 2, 3];
                print(str(ns.sum()));
                """, new UTF8Encoding(false));
            AssertParity([path], run: true);
        }
        finally
        {
            FletSelfHostPaths.DeleteDirectory(directory);
        }
    }

    /// <summary>
    /// The contextual <c>compute</c> (wasm-compute): <c>compute fun</c>, <c>export compute fun</c>, the <c>@compute</c>
    /// they stand for, and <c>compute</c> as an ordinary name, compiled and run as the C# compiler does.
    /// </summary>
    [Fact]
    public void TheComputeModifierCompilesAsInCSharp()
    {
        string[] sources =
        [
            """
            compute fun square(x: Float): Float { return x * x; }
            print(str(square(3.0)));
            """,
            """
            export compute fun cube(x: Int): Int { return x * x * x; }
            print(str(cube(4)));
            """,
            """
            @compute
            fun half(x: Float): Float { return x / 2.0; }
            print(str(half(5.0)));
            """,
            """
            Int compute = 3;
            fun twice(value: Int): Int { return value * 2; }
            record Job { compute: Int }
            Job job = Job(compute: twice(compute));
            print(str(job.compute + compute));
            """
        ];
        string directory = Directory.CreateTempSubdirectory("froglet-selfhost-compute").FullName;
        try
        {
            List<string> files = [];
            for (int index = 0; index < sources.Length; index++)
            {
                string path = Path.Combine(directory, $"compute-{index}.flet");
                File.WriteAllText(path, sources[index], new UTF8Encoding(false));
                files.Add(path);
            }
            AssertParity(files, run: true);
        }
        finally
        {
            FletSelfHostPaths.DeleteDirectory(directory);
        }
    }

    /// <summary>
    /// The contextual <c>internal</c>: declarations another module of the project imports as it imports exports, and
    /// <c>internal</c> as an ordinary name, compiled and run as the C# compiler does.
    /// </summary>
    [Fact]
    public void TheInternalModifierCompilesAsInCSharp()
    {
        string directory = Directory.CreateTempSubdirectory("froglet-selfhost-internal").FullName;
        try
        {
            File.WriteAllText(Path.Combine(directory, "helpers.flet"), """
                internal const PREFIX = "n=";
                internal interface Counter { fun next(): Int; }
                internal class Steps : Counter {
                    var at: Int = 0;
                    fun next(): Int { this.at = this.at + 2; return this.at; }
                }
                internal fun make(): Counter { return Steps(); }
                export fun shown(value: Int): String { return PREFIX + str(value); }
                """, new UTF8Encoding(false));
            string[] sources =
            [
                """
                import helpers.{make, shown, Counter};
                Counter counter = make();
                counter.next();
                print(shown(counter.next()));
                """,
                """
                import helpers.*;
                include helpers as h;
                print(h.shown(PREFIX.length) + " " + str(Steps().next()));
                """,
                """
                var internal = 4;
                internal = internal * 2;
                internal fun twice(value: Int): Int { return value * 2; }
                print(str(twice(internal)));
                """
            ];
            List<string> files = [];
            for (int index = 0; index < sources.Length; index++)
            {
                string path = Path.Combine(directory, $"internal-{index}.flet");
                File.WriteAllText(path, sources[index], new UTF8Encoding(false));
                files.Add(path);
            }
            AssertParity(files, run: true);
        }
        finally
        {
            FletSelfHostPaths.DeleteDirectory(directory);
        }
    }

    /// <summary>Every .flet file of the repository outside build outputs, compiled (not run).</summary>
    [Fact]
    public void EveryFletFileOfTheRepositoryCompilesAsInCSharp()
    {
        string root = FletSelfHostPaths.RepositoryRoot();
        string separator = Path.DirectorySeparatorChar.ToString();
        List<string> files = Directory.EnumerateFiles(root, "*.flet", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{separator}bin{separator}") && !file.Contains($"{separator}obj{separator}") &&
                           !file.Contains($"{separator}Ccmel{separator}build{separator}"))
            .OrderBy(file => file, StringComparer.Ordinal)
            .ToList();
        AssertParity(files, run: false);
    }

    public static TheoryData<int> LiteralShardIndexes => FletSelfHostParityTests.LiteralShardIndexes;

    /// <summary>
    /// The test literals of <see cref="FletSelfHostParityTests.EveryTestLiteralLexesAndParsesAsInCSharp"/>, compiled
    /// (not run: a literal is any text, a program that loops or reads files included). Under the same trait and in the
    /// same shards: <c>dotnet test --filter "Category=SelfHostLiterals"</c>.
    /// </summary>
    [Theory]
    [Trait("Category", "SelfHostLiterals")]
    [MemberData(nameof(LiteralShardIndexes))]
    public void EveryTestLiteralCompilesAsInCSharp(int shard)
    {
        List<string> literals = FletSelfHostTestLiterals.Extract(
            Path.Combine(FletSelfHostPaths.RepositoryRoot(), "Tests", "Froglet.Tests"));
        string directory = Directory.CreateTempSubdirectory("froglet-selfhost-bc-literals").FullName;
        try
        {
            List<string> files = [];
            for (int index = shard; index < literals.Count; index += FletSelfHostParityTests.LiteralShards)
            {
                string path = Path.Combine(directory, $"{index:D5}.flet");
                File.WriteAllText(path, literals[index], new UTF8Encoding(false));
                files.Add(path);
            }
            AssertParity(files, run: false);
        }
        finally
        {
            FletSelfHostPaths.DeleteDirectory(directory);
        }
    }

    private void AssertParity(IReadOnlyList<string> files, bool run, bool requireAll = false)
    {
        Assert.NotEmpty(files);
        string directory = Directory.CreateTempSubdirectory("froglet-selfhost-bc").FullName;
        try
        {
            FletHost host = FletSelfHostHostSurface.CreateHost(TextWriter.Null);
            string surfacePath = Path.Combine(directory, "host-surface.txt");
            File.WriteAllText(surfacePath, FletSelfHostHostSurface.Write(host), new UTF8Encoding(false));

            StringBuilder list = new();
            for (int index = 0; index < files.Count; index++)
                list.Append(files[index]).Append('\t').Append(Path.Combine(directory, $"compile-{index}.txt")).Append('\n');
            string listPath = Path.Combine(directory, "compile-list.txt");
            File.WriteAllText(listPath, list.ToString());

            long exitCode = FletSelfHostPaths.RunDriver(
                "runCompileList", [FletValue.FromString(listPath), FletValue.FromString(surfacePath)], out string output, "CompileDriver");
            Assert.True(exitCode == 0, $"runCompileList returned {exitCode}: {output}");

            List<string> differences = [];
            List<string> skipped = [];
            List<string> runs = [];
            int same = 0;
            for (int index = 0; index < files.Count; index++)
            {
                // As it reads back from UTF-8, as the port's dump does (FletSelfHostParityTests.ThroughUtf8).
                string expected = FletSelfHostParityTests.ThroughUtf8(Reference(files[index], host));
                string actual = File.ReadAllText(Path.Combine(directory, $"compile-{index}.txt"), Encoding.UTF8);
                string? portSkip = NotYetPorted(files[index]) ?? actual.Split('\n').FirstOrDefault(line => line.StartsWith("diag FLETSH", StringComparison.Ordinal));
                if (portSkip is not null)
                {
                    skipped.Add($"{files[index]}: {portSkip}");
                    continue;
                }
                if (expected != actual)
                {
                    differences.Add(FletSelfHostParityTests.FirstDifference(files[index], expected, actual));
                    continue;
                }
                same++;
                if (run && FletSelfHostModuleDump.Read(actual) is { } module)
                {
                    string? mismatch = CompareRuns(files[index], module);
                    if (mismatch is not null)
                        runs.Add(mismatch);
                }
            }

            log.WriteLine($"{files.Count} file(s): {same} identical, {differences.Count} different, {skipped.Count} skipped, " +
                          $"{runs.Count} run(s) differ.");
            foreach (string skip in skipped)
                log.WriteLine("skipped " + skip);
            if (requireAll)
                Assert.Empty(skipped);
            Assert.True(differences.Count == 0 && runs.Count == 0,
                $"{differences.Count} of {files.Count} dumps differ, {runs.Count} run(s) differ:\n" +
                string.Join("\n", differences.Take(10).Concat(runs.Take(10))));
        }
        finally
        {
            FletSelfHostPaths.DeleteDirectory(directory);
        }
    }

    /// <summary>
    /// Why the port is not compared on a file that uses a feature only the C# compiler has so far, or null. The copy
    /// control programs (clone(), deepClone(), clone and readonly parameters, Read&lt;T&gt;) wait for their port
    /// (Docs/froglet/copy-control.md §6).
    /// </summary>
    private static string? NotYetPorted(string path) =>
        Path.GetFileName(path).StartsWith("copy-", StringComparison.Ordinal) &&
        path.Replace('\\', '/').Contains("Froglet.Corpus/programs/", StringComparison.Ordinal)
            ? "copy control is not in the port yet"
            : null;

    /// <summary>Runs the port's module and the C# compiler's module of the same file; null when they print the same.</summary>
    private static string? CompareRuns(string path, BytecodeModule portModule)
    {
        (string Output, string? Error) Run(BytecodeModule module, StringWriter output, FletHost host)
        {
            using FletVirtualMachine machine = new(module, host);
            FletExecutionResult execution = machine.Execute();
            return (output.ToString().ReplaceLineEndings("\n"), execution.Error?.Code);
        }

        StringWriter referenceOutput = new();
        FletHost referenceHost = FletSelfHostHostSurface.CreateHost(referenceOutput);
        (BytecodeModule? reference, _) = Compile(path, referenceHost);
        (string Output, string? Error) expected = Run(reference!, referenceOutput, referenceHost);

        StringWriter portOutput = new();
        (string Output, string? Error) actual = Run(portModule, portOutput, FletSelfHostHostSurface.CreateHost(portOutput));
        if (expected == actual)
            return null;
        return $"run {path}: C# printed {expected.Output.Length} chars (error {expected.Error ?? "none"}), the port's module " +
               $"{actual.Output.Length} chars (error {actual.Error ?? "none"})" +
               FletSelfHostParityTests.FirstDifference("", expected.Output, actual.Output);
    }
}
