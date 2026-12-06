using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
using System.Text;
using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests.SelfHost;

/// <summary>
/// The self-hosted compiler (Tools/FletSelfHost, the C# front end ported to Froglet) against the C# one: both print a
/// canonical dump of the same input (<see cref="FletSelfHostDump"/> here, Tools/FletSelfHost/Dump there), and the two
/// dumps must be equal, malformed input included. The Froglet compiler runs in this process on the virtual machine,
/// through Driver.flet's <c>runList</c>.
/// </summary>
public sealed class FletSelfHostParityTests
{
    /// <summary>Inputs that exercise the lexer's and the parser's error paths, beside the repository's own files.</summary>
    public static TheoryData<string, string> MalformedSources => new()
    {
        { "unterminated-string", "var a = \"unterminated\nvar b = 1;" },
        { "bad-escapes", "var b = \"bad \\q escape and \\$ dollar and \\\\ back \\\" quote \\t tab\";" },
        { "nested-interpolation", "var c = \"interp ${x + \"inner ${y}\"} end ${ {a: 1}[\"a\"] } done\";" },
        { "open-interpolation", "var d = \"open ${x + 1\nvar e = 2;" },
        { "empty-interpolation", "fun f(x) { return \"${}\" + \"${x}\" + \"$notinterp\" + \"\\${not}\"; }" },
        { "integer-overflow", "var e = 99999999999999999999;\nvar m = 9223372036854775807 + 9223372036854775808;" },
        { "units", "var f = 1.5px + 2em + 3rem + 4vw + 5vh + 6% + 7fr + 8ms + 9s + 10min + 11deg + 12rad + 13turn;" },
        { "percent", "var g = 5%2 + 5%foo + 5%(x) + 50% ;" },
        { "number-shapes", "var h = 1.e + 1..2 + 3.25.x + 0.000000000000000000000000000001;" },
        { "unicode-names", "var \u00e9 = \u00fcn\u00efcode + \u6771\u4eac + x\u0661\u0662\u0663 + \u0661\u0662\u0663;" },
        { "operators", "var j = a ?? b ??= c ?. d => e == f != g <= h >= i && j || k .. l;" },
        { "bad-characters", "var k = # ~ ` ^ & | ' \\;" },
        { "unterminated-comment", "var x = 1;\n/* unterminated comment" },
        { "missing-separator", "var a = 1 var b = 2" },
        { "empty-grouped-import", "import a.b.{};\nimport c.{d, e};\nimport f.*;" },
        { "class-member-errors", "class A { 1 + 2; fun f() {} var x = 3 }" },
        { "record-keyword-field", "record R { on: Int, x: Int y: String }" },
        { "enum-errors", "enum E { A(Int, String), B C, fun }" },
        { "interface-errors", "interface I : J, K { var x = 1; fun f(): Int }" },
        { "try-without-catch", "try { f(); }" },
        { "defer-and-throw", "fun f() { defer\nthrow }" },
        { "using-without-initializer", "using (var r) { }" },
        { "missing-block", "if (x) y = 1;\nwhile (true) break;\nfor (i in 0..10 step 2) continue;" },
        { "assignment-target", "f() = 3; a.b = 4; a[1] = 5; (x) = 6;" },
        { "extern-list-count", "extern \"z\" {\n    fun crc(seed: UInt32, bytes: List<UInt8> count UInt32): UInt32\n    fun adler(bytes: List<UInt8> count CULong = [], n: Int): CULong\n    fun bad(bytes: List<UInt8> count)\n}\nextern \"z\" fun one(xs: List<Int32> count Int16, ref out: List<UInt8> count UInt8): Int\nfun notExtern(xs: List<UInt8> count UInt32) {}" },
        { "annotated-extern-block", "@platform(linux)\n@deprecated\nextern \"m\" {\n    fun cos(x: Float): Float\n}\n@platform(windows)\nexport extern \"m\" { fun sin(x: Float): Float }\n@platform(linux)\nextern \"m\" fun tan(x: Float): Float" },
        { "c-style-casts", "var a = (Int) x; var b = (Enemy) thing; var c = (List<Int>) items; var d = (a) - b;" },
        { "nullable-twice", "var x: Int?? = null;" },
        { "if-expression-errors", "var a = if (x) 1; var b = if (x) else 2; var c = if (x)\n  1\nelse\n  2;" },
        { "match-errors", "var r = match (x) { 1 => \"a\", -2 => \"b\", Shape.Circle(r) => r, Point { x, y: 0 } => x, Enemy e => e, + => 0, _ => \"z\" };" },
        { "match-statement", "match (x) {\n  .A => { print(1) }\n  B(_, c) => print(c)\n  Int? n => n\n}" },
        { "when-platform", "when platform {\n  ios, android => 1,\n  _ => 2\n}\nvar v = when platform { web => 1 _ => 2 };" },
        { "annotations", "@allow(FLET2801, reason: \"x\")\n@symbol(\"name\")\n@platform(ios, android)\n@a.b(c = 1, d: 2, e)\nfun f() {}" },
        { "externs", "extern \"m\" fun cos(x: Float): Float as \"cos\" free \"release\"\nextern \"c\" fun g() { }" },
        { "async-await", "async fun f() { var x = await g()?; for await (i in s) { } }\nvar h = async fun() => await x;" },
        { "generics", "fun first<T>(xs: List<T>): T? { return xs[0]; }\nrecord Pair<A, B> { a: A, b: B }\nvar p = Pair<Int, String>(a: 1, b: \"x\");\nvar t = x as Map<String, Int>?;" },
        { "type-parameters-empty", "fun f<>() {}\nenum T<> { A }" },
        { "child-blocks", "Column() {\n  var a = 1\n  ref b = 2\n  while (true) {}\n  if (x) { const c = 3 } else if (y) { f() }\n  for (i in xs) { g(i) }\n}" },
        { "record-with", "var q = p with { a: 2, b: 3 c: 4 };" },
        { "slices", "var s = xs[1:2] + xs[:] + xs[::2] + xs[1:] + xs[:3:1];" },
        { "lambdas", "var f = fun(a: Int, b = 2): Int => a + b;\nvar g = fun(x) { return x; };\nvar h: fun(Int, String): Bool = null;" },
        { "events", "on game.start(a, b) async { }\nevent Hit(damage: Int)\nemit Hit(3)" },
        { "move-and-ref", "var a = move b; var c = ref d; var e = move this;" },
        { "include-and-use", "include \"\" as x\ninclude a.b as c\nuse a.b.c\nexclude d.e\nstrict;" },
        { "strict-header", "strict;\nvar x = 1;" },
        { "newtype", "type UserId = Int\ntype = 3" },
        { "line-continuation", "var a = f(\n  1,\n  2\n)\nvar b = 1 +\n  2\nvar c = g(1\n, 2)" },
        { "unclosed-everything", "fun f( { [ ( \"${" },
        { "keyword-soup", "class struct abstract override static private readonly var const fun init return" },
        { "trailing-garbage", "var x = 1 ) ] }" },
    };

    /// <summary>
    /// Every input of <see cref="MalformedSources"/> through both compilers at once, the first time a case needs it: a
    /// case then asserts its own file's dumps, as it would have alone, without a run of its own. Null when a run of the
    /// batch failed (the port threw, or runList did not return 0): each case then runs alone, so the failure is reported
    /// by the case it belongs to.
    /// </summary>
    private static readonly Lazy<Dictionary<(string Name, string Source), ModeOutcome[]>?> MalformedBatch = new(() =>
    {
        string directory = Directory.CreateTempSubdirectory("froglet-selfhost").FullName;
        try
        {
            List<(string Name, string Source)> cases = [];
            List<string> files = [];
            foreach (object[] row in MalformedSources)
            {
                (string name, string source) = ((string)row[0], (string)row[1]);
                string path = Path.Combine(directory, name + ".flet");
                File.WriteAllText(path, source, new UTF8Encoding(false));
                cases.Add((name, source));
                files.Add(path);
            }
            ModeOutcome[] outcomes = Compare(files, directory);
            if (outcomes.Any(outcome => outcome.Failure is not null))
                return null;
            Dictionary<(string Name, string Source), ModeOutcome[]> byCase = [];
            for (int index = 0; index < cases.Count; index++)
            {
                int file = index;
                byCase[cases[index]] = [.. outcomes.Select(outcome => outcome with { Differences = [outcome.Differences[file]] })];
            }
            return byCase;
        }
        finally
        {
            DeleteDirectory(directory);
        }
    }, LazyThreadSafetyMode.ExecutionAndPublication);

    [Theory]
    [MemberData(nameof(MalformedSources))]
    public void AMalformedInputLexesAndParsesAsInCSharp(string name, string source)
    {
        if (MalformedBatch.Value is { } batch && batch.TryGetValue((name, source), out ModeOutcome[]? outcomes))
        {
            AssertOutcomes(outcomes, 1);
            return;
        }
        string directory = Directory.CreateTempSubdirectory("froglet-selfhost").FullName;
        try
        {
            string path = Path.Combine(directory, name + ".flet");
            File.WriteAllText(path, source, new UTF8Encoding(false));
            AssertParity([path], directory);
        }
        finally
        {
            DeleteDirectory(directory);
        }
    }

    [Fact]
    public void EveryFletFileOfTheRepositoryLexesAndParsesAsInCSharp()
    {
        string root = RepositoryRoot();
        List<string> files = Directory.EnumerateFiles(root, "*.flet", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") &&
                           !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .OrderBy(file => file, StringComparer.Ordinal)
            .ToList();
        Assert.NotEmpty(files);
        string directory = Directory.CreateTempSubdirectory("froglet-selfhost").FullName;
        try
        {
            AssertParity(files, directory);
        }
        finally
        {
            DeleteDirectory(directory);
        }
    }

    /// <summary>How many shards <see cref="EveryTestLiteralLexesAndParsesAsInCSharp"/> splits the literal corpus into.</summary>
    private const int LiteralShards = 4;

    public static TheoryData<int> LiteralShardIndexes => [.. Enumerable.Range(0, LiteralShards)];

    /// <summary>The literals, extracted once for all the shards.</summary>
    private static readonly Lazy<List<string>> TestLiterals = new(
        () => FletSelfHostTestLiterals.Extract(Path.Combine(RepositoryRoot(), "Tests", "Froglet.Tests")),
        LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>
    /// Every string literal of the C# tests (<see cref="FletSelfHostTestLiterals"/>), extracted now, so that syntax a new
    /// test writes only inside a string is compared too. About 6,600 files on the virtual machine, each shard's runs
    /// spread over every processor (<see cref="Compare"/>): about a minute a shard on 16 threads, as the machine is
    /// loaded, hence the trait: <c>dotnet test --filter "Category=SelfHostLiterals"</c> runs only this, and
    /// <c>--filter "FullyQualifiedName~SelfHost&amp;Category!=SelfHostLiterals"</c> leaves it out. Shard
    /// <paramref name="shard"/> takes every <see cref="LiteralShards"/>th literal.
    /// </summary>
    [Theory]
    [Trait("Category", "SelfHostLiterals")]
    [MemberData(nameof(LiteralShardIndexes))]
    public void EveryTestLiteralLexesAndParsesAsInCSharp(int shard)
    {
        List<string> literals = TestLiterals.Value;
        Assert.True(literals.Count > 1000, $"Only {literals.Count} literals were found.");
        string directory = Directory.CreateTempSubdirectory("froglet-selfhost-literals").FullName;
        try
        {
            List<string> files = [];
            for (int index = shard; index < literals.Count; index += LiteralShards)
            {
                string path = Path.Combine(directory, $"{index:D5}.flet");
                File.WriteAllText(path, literals[index], new UTF8Encoding(false));
                files.Add(path);
            }
            AssertParity(files, directory);
        }
        finally
        {
            DeleteDirectory(directory);
        }
    }

    /// <summary>Host/UnicodeTables.flet is what <see cref="GenerateUnicodeTables"/> writes from this .NET.</summary>
    [Fact]
    public void TheUnicodeTablesMatchSystemChar()
    {
        string path = Path.Combine(RepositoryRoot(), "Tools", "FletSelfHost", "Host", "UnicodeTables.flet");
        Assert.Equal(GenerateUnicodeTables(), File.ReadAllText(path).Replace("\r\n", "\n"));
    }

    /// <summary>
    /// The text of Host/UnicodeTables.flet: the code units from U+0080 to U+FFFF for which char.IsLetter and
    /// char.IsDigit hold, as inclusive [first, last] pairs (the self-hosted lexer's isLetter and isDigit).
    /// </summary>
    public static string GenerateUnicodeTables()
    {
        static string Ranges(Func<char, bool> test)
        {
            List<string> lines = [];
            List<string> line = [];
            int code = 128;
            while (code <= 0xFFFF)
            {
                if (!test((char)code))
                {
                    code++;
                    continue;
                }
                int first = code;
                while (code + 1 <= 0xFFFF && test((char)(code + 1)))
                    code++;
                line.Add($"{first}, {code}");
                if (line.Count == 8)
                {
                    lines.Add("                " + string.Join(", ", line));
                    line.Clear();
                }
                code++;
            }
            if (line.Count > 0)
                lines.Add("                " + string.Join(", ", line));
            return string.Join(",\n", lines);
        }

        static string Table(string name, string field, Func<char, bool> test) =>
            $"    static fun {name}(): List<Int> {{\n" +
            $"        if (UnicodeTables.{field}.length == 0) {{\n" +
            $"            UnicodeTables.{field} = [\n" + Ranges(test) + "\n            ];\n" +
            "        }\n" +
            $"        return UnicodeTables.{field};\n" +
            "    }\n";

        return "// Generated by FletSelfHostParityTests.GenerateUnicodeTables from the running .NET's System.Char: the code units\n" +
            "// from U+0080 to U+FFFF for which char.IsLetter / char.IsDigit hold, as inclusive [first, last] pairs. Do not edit.\n" +
            "// A class field's default must be a literal (GAPS.md), so each table is filled on first use.\n\n" +
            "export class UnicodeTables {\n" +
            "    static var letters: List<Int> = [];\n" +
            "    static var digits: List<Int> = [];\n\n" +
            Table("letterRanges", "letters", char.IsLetter) + "\n" +
            Table("digitRanges", "digits", char.IsDigit) + "}\n";
    }

    /// <summary>
    /// <paramref name="dump"/> as it reads back from a UTF-8 file, the way the Froglet dump reaches the test. The two
    /// differ only where the dump holds a lone surrogate: the lexer cuts a character outside the BMP (🐸 in a test
    /// literal) into two one-unit BadTokens, whose texts are its halves. A Froglet String reaches the port's own code
    /// only through UTF-8 (Host/Chars.flet, GAPS.md §1), where a lone surrogate is U+FFFD, so the port cannot print it
    /// either. The token's kind, position and length are still compared as they are.
    /// </summary>
    private static string ThroughUtf8(string dump) => Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(dump));

    /// <summary>Dumps every file with both compilers, in both modes, and fails on the first files that differ.</summary>
    private static void AssertParity(IReadOnlyList<string> files, string directory) =>
        AssertOutcomes(Compare(files, directory), files.Count);

    /// <summary>
    /// What <see cref="Compare"/> found in one mode: the failure of one of its runs (the port threw, or runList did not
    /// return 0), else, file by file, where the two dumps differ (null where they agree).
    /// </summary>
    private sealed record ModeOutcome(string Mode, ExceptionDispatchInfo? Failure, string?[] Differences);

    /// <summary>
    /// The assertions of <see cref="AssertParity"/> on what <see cref="Compare"/> found, in its order: the lex runs, the
    /// lex dumps, then the parse runs and dumps.
    /// </summary>
    private static void AssertOutcomes(IEnumerable<ModeOutcome> outcomes, int fileCount)
    {
        foreach (ModeOutcome outcome in outcomes)
        {
            outcome.Failure?.Throw();
            List<string> differing = [.. outcome.Differences.OfType<string>()];
            Assert.True(differing.Count == 0,
                $"{differing.Count} of {fileCount} dumps differ:\n" + string.Join("\n", differing.Take(10)));
        }
    }

    /// <summary>
    /// Dumps every file with both compilers, in both modes, and compares the dumps. The Froglet runs go on at once, each
    /// on a virtual machine of its own: one per mode and per part of the files (<see cref="Partition"/>), as many at a
    /// time as there are processors, the costliest first (parsing a file takes about four times as long as lexing it),
    /// so that the longest run, the port's own parser parsed, does not start last.
    /// </summary>
    private static ModeOutcome[] Compare(IReadOnlyList<string> files, string directory)
    {
        string[] modes = ["lex", "parse"];
        long[] sizes = [.. files.Select(file => new FileInfo(file).Length)];
        List<List<int>> parts = Partition(sizes);
        (int Mode, int Part)[] runs = [.. Enumerable.Range(0, modes.Length)
            .SelectMany(mode => Enumerable.Range(0, parts.Count).Select(part => (Mode: mode, Part: part)))
            .OrderByDescending(run => parts[run.Part].Sum(index => sizes[index] + 256) * (modes[run.Mode] == "parse" ? 4 : 1))];
        ExceptionDispatchInfo?[] failures = new ExceptionDispatchInfo?[modes.Length * parts.Count];
        Parallel.ForEach(Partitioner.Create(runs, EnumerablePartitionerOptions.NoBuffering),
            new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, run =>
            {
                string mode = modes[run.Mode];
                try
                {
                    StringBuilder list = new();
                    foreach (int index in parts[run.Part])
                        list.Append(files[index]).Append('\t').Append(Path.Combine(directory, $"{mode}-{index}.flet.txt")).Append('\n');
                    string listPath = Path.Combine(directory, $"{mode}-list-{run.Part}.txt");
                    File.WriteAllText(listPath, list.ToString());
                    long exitCode = RunSelfHost(listPath, mode, out string output);
                    Assert.True(exitCode == 0, $"runList({mode}) returned {exitCode}: {output}");
                }
                catch (Exception exception)
                {
                    failures[run.Mode * parts.Count + run.Part] = ExceptionDispatchInfo.Capture(exception);
                }
            });

        ModeOutcome[] outcomes = new ModeOutcome[modes.Length];
        for (int mode = 0; mode < modes.Length; mode++)
        {
            string name = modes[mode];
            ExceptionDispatchInfo? failure = failures.Skip(mode * parts.Count).Take(parts.Count).FirstOrDefault(f => f is not null);
            string?[] differences = new string?[files.Count];
            if (failure is null)
            {
                Parallel.For(0, files.Count, index =>
                {
                    string text = File.ReadAllText(files[index], Encoding.UTF8);
                    string expected = ThroughUtf8(
                        name == "lex" ? FletSelfHostDump.Lex(text, files[index]) : FletSelfHostDump.Parse(text, files[index]));
                    string actual = File.ReadAllText(Path.Combine(directory, $"{name}-{index}.flet.txt"), Encoding.UTF8);
                    if (expected != actual)
                        differences[index] = $"{name} {FirstDifference(files[index], expected, actual)}";
                });
            }
            outcomes[mode] = new ModeOutcome(name, failure, differences);
        }
        return outcomes;
    }

    /// <summary>
    /// The indexes of the files of sizes <paramref name="sizes"/> in parts of about the same total size, twice as many
    /// as there are processors (fewer for fewer files), so that the runs share the processors evenly to the end: the
    /// largest file first, each into the part that holds the least so far. Each part keeps the files' order.
    /// </summary>
    private static List<List<int>> Partition(long[] sizes)
    {
        int count = Math.Max(1, Math.Min(sizes.Length, 2 * Environment.ProcessorCount));
        List<List<int>> parts = [.. Enumerable.Range(0, count).Select(_ => new List<int>())];
        long[] totals = new long[count];
        foreach (int index in Enumerable.Range(0, sizes.Length).OrderByDescending(index => sizes[index]))
        {
            int smallest = Array.IndexOf(totals, totals.Min());
            parts[smallest].Add(index);
            totals[smallest] += sizes[index] + 256;
        }
        foreach (List<int> part in parts)
            part.Sort();
        return parts;
    }

    /// <summary>
    /// The first line where two dumps differ, and around the first column where they part: a dump line can be long (a
    /// token's text, a whole file), so its start alone may not show the difference.
    /// </summary>
    internal static string FirstDifference(string path, string expected, string actual)
    {
        string[] expectedLines = expected.Split('\n');
        string[] actualLines = actual.Split('\n');
        int line = 0;
        while (line < expectedLines.Length && line < actualLines.Length && expectedLines[line] == actualLines[line])
            line++;
        string expectedLine = line < expectedLines.Length ? expectedLines[line] : "<end>";
        string actualLine = line < actualLines.Length ? actualLines[line] : "<end>";
        int column = 0;
        while (column < expectedLine.Length && column < actualLine.Length && expectedLine[column] == actualLine[column])
            column++;
        return $"{path} line {line + 1}, column {column + 1}:\n  C#:      " + Window(expectedLine, column) +
               "\n  Froglet: " + Window(actualLine, column);
    }

    private static string Window(string line, int column)
    {
        int start = Math.Max(0, column - 80);
        int end = Math.Min(line.Length, column + 120);
        return (start > 0 ? "..." : "") + line[start..end] + (end < line.Length ? "..." : "");
    }

    /// <summary>
    /// A call of Driver.flet's runList, compiled next to it, and the host it was compiled on. Compiling the port takes
    /// seconds, far longer than a small test's run, and gives the same module every time: it is compiled once per test
    /// run, the first time a test needs it, and every run gets a virtual machine of its own on this module and host.
    /// </summary>
    private static readonly Lazy<(FletHost Host, BytecodeModule Module)> SelfHostProgram =
        new(CompileSelfHost, LazyThreadSafetyMode.ExecutionAndPublication);

    private static (FletHost Host, BytecodeModule Module) CompileSelfHost()
    {
        string selfHost = Path.Combine(RepositoryRoot(), "Tools", "FletSelfHost");
        string driverPath = Path.Combine(selfHost, "parity_driver.flet");
        string source = "import Driver.{runList};\n\nfun parity(listPath: String, mode: String): Int {\n" +
            "    return runList(listPath, mode);\n}\n";
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(RunOutput.Instance), exposeGlobally: true)
            .AllowNativeLibraries()
            .Build();
        FletCompilationResult compilation = FletCompilation.Create(source, driverPath).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        return (host, compilation.Module!);
    }

    /// <summary>Runs Driver.flet's runList on a new virtual machine of <see cref="SelfHostProgram"/>.</summary>
    private static long RunSelfHost(string listPath, string mode, out string output)
    {
        (FletHost host, BytecodeModule module) = SelfHostProgram.Value;
        StringWriter writer = new();
        using RunOutput.Scope capture = RunOutput.CaptureInto(writer);
        using FletVirtualMachine machine = new(module, host);
        // No instruction budget, as `frog run` gives none: the corpus runs to hundreds of millions of instructions.
        FletExecutionOptions unlimited = new() { InstructionBudget = long.MaxValue };
        FletExecutionResult initialization = machine.Execute(unlimited);
        Assert.True(initialization.IsSuccess, initialization.Error?.ToString());
        FletExecutionResult call = machine.InvokeFunction(
            "parity", [FletValue.FromString(listPath), FletValue.FromString(mode)], unlimited);
        output = writer.ToString();
        Assert.True(call.IsSuccess, call.Error?.ToString() + output);
        return call.Value.AsInteger();
    }

    /// <summary>
    /// What the shared host's <c>print</c> writes to: the writer of the run going on in the current thread or async flow
    /// (<see cref="CaptureInto"/>), so that runs going on at once each keep their own output, as when each had a host of
    /// its own. Output outside a run is dropped.
    /// </summary>
    private sealed class RunOutput : TextWriter
    {
        public static readonly RunOutput Instance = new();
        private static readonly AsyncLocal<TextWriter?> Current = new();

        public override Encoding Encoding => Encoding.UTF8;

        public override void Write(char value) => Current.Value?.Write(value);

        public override void Write(string? value) => Current.Value?.Write(value);

        public override void Write(char[] buffer, int index, int count) => Current.Value?.Write(buffer, index, count);

        public static Scope CaptureInto(TextWriter writer)
        {
            TextWriter? previous = Current.Value;
            Current.Value = writer;
            return new Scope(previous);
        }

        public readonly struct Scope(TextWriter? previous) : IDisposable
        {
            public void Dispose() => Current.Value = previous;
        }
    }

    /// <summary>
    /// Removes a temporary directory without letting a failure hide the test's own: a run that stopped between an
    /// fopen and its fclose leaves a file open in this process.
    /// </summary>
    private static void DeleteDirectory(string directory)
    {
        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static string RepositoryRoot()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Froglet.sln")))
                return directory.FullName;
        }
        throw new InvalidOperationException("The repository root was not found above the test assembly.");
    }
}
