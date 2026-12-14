using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Froglet.Bytecode;
using Froglet.Compilation.C;
using Froglet.Packages;
using Froglet.ProjectSystem;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The examples of Froglet Canon, in the format of every Froglet example (Froglet.CodeRun/README.md, « Examples »), run
/// as a reader runs them — the whole program on the virtual machine, the typed IL tier and natively, over the frogsys
/// built for this run (<see cref="CanonTests.Canon"/>) — and compared with the output they show:
/// <list type="bullet">
/// <item>the <c>```froglet</c> blocks of <c>Packages/canon/*/README.md</c> and their <c>```output</c> block
/// (frogpkg's format, read by <see cref="FrogRunnableExamples"/>, as for <see cref="PlatformDocExampleTests"/>);</item>
/// <item>the same blocks in the doc comments of <c>Packages/canon/**/*.flet</c> and <c>*.fleti</c>, the <c>///</c>
/// lines read as one Markdown page;</item>
/// <item>the folders of <c>Examples/canon/</c>: a project (<c>project.pad</c> and its startup function), its
/// <c>main.flet</c> and the <c>expected.txt</c> it prints, with <c>example.json</c> for what CodeRun's folders say
/// there (<c>tiers</c>).</item>
/// </list>
/// Every code block of Canon's documentation is such an example: <see cref="EveryCodeBlockOfCanonsDocumentationRuns"/>
/// fails on one without its output. None is skipped. A machine without what frogsys needs fails with the list of it.
/// <para>
/// The word <c>run</c> on a fence is frogpkg's: the package's page offers Run and Edit on that block, and
/// <c>frog publish</c> runs it in the browser's runner before publishing (Docs/FROGPKG.md, « Runnable examples »). A
/// browser runs pure Froglet only, so the blocks of a package that reaches frogsys (it, or a package it uses, declares
/// <c>capabilities ffi</c>) are written <c>```froglet</c> without it; this harness runs them all the same, on the
/// three tiers. <see cref="OnlyThePurePackagesOfferRun"/> keeps the word where it belongs: on every block of a pure
/// package, on none of the others.
/// </para>
/// </summary>
[Collection(CanonCollection.Name)]
public sealed class CanonExampleTests(CanonTests.Canon canon)
{
    /// <summary>The tiers of an example that names none: all three.</summary>
    private static readonly string[] AllTiers = ["vm", "il", "native"];

    // ------------------------------------------------------------------------------------------------- pages

    /// <summary>Every <c>```froglet</c> block of the packages' READMEs and of their doc comments.</summary>
    public static TheoryData<string, int> DocumentedExamples()
    {
        TheoryData<string, int> data = new();
        string root = RepositoryRoot();
        foreach (string page in Pages(root))
        {
            int count = Blocks(root, page).Count;
            for (int index = 0; index < count; index++)
                data.Add(page, index);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(DocumentedExamples))]
    public void ADocumentedExample_PrintsItsOutputOnEveryTier(string page, int index)
    {
        FrogRunnableExample example = Blocks(RepositoryRoot(), page)[index];
        string where = $"{page}:{example.Line}";
        Assert.True(example.ExpectedOutput is not null, $"{where}: a ```froglet block needs the ```output block it prints.");
        // tiers= on the fence, as CodeRun reads it (example.json's tiers for a folder): all three when absent.
        string? tiers = example.Arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault(word => word.StartsWith("tiers=", StringComparison.Ordinal));
        Check(where, example.Code, entryFunction: null, example.ExpectedOutput!, arguments: [],
            tiers?["tiers=".Length..].Split(',', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>
    /// Canon's documentation has no code that is not run: each <c>```froglet</c> (or <c>flet</c>) block of a README or of
    /// a doc comment is followed by the output it prints, and every package shows at least one.
    /// </summary>
    [Fact]
    public void EveryCodeBlockOfCanonsDocumentationRuns()
    {
        string root = RepositoryRoot();
        List<string> plain = [];
        foreach (string page in Pages(root))
        {
            foreach (FrogRunnableExample example in Blocks(root, page).Where(example => example.ExpectedOutput is null))
                plain.Add($"{page}:{example.Line}");
        }
        Assert.True(plain.Count == 0, "Code blocks without the ```output block they print:\n" + string.Join('\n', plain));
        string[] silent = [.. Directory.EnumerateDirectories(Path.Combine(root, "Packages", "canon"))
            .Select(Path.GetFileName)
            .Where(package => !Pages(root).Any(page => page.Split('/')[2] == package && Blocks(root, page).Count > 0))
            .Select(package => package!)];
        Assert.True(silent.Length == 0, "Packages of Canon without an example: " + string.Join(", ", silent));
    }

    /// <summary>
    /// frogpkg's Run is offered (<c>```froglet run</c>) on every block of a package a browser can run — no
    /// <c>capabilities</c> line in its <c>project.pad</c> nor in those of the Canon packages it uses, as
    /// <c>frog publish</c> decides — and on no block of the others, which would only show Run greyed out with the
    /// reason. The day a package stops reaching frogsys, this test asks for its blocks to offer Run.
    /// </summary>
    [Fact]
    public void OnlyThePurePackagesOfferRun()
    {
        string root = RepositoryRoot();
        List<string> wrong = [];
        foreach (string page in Pages(root))
        {
            string package = page.Split('/')[2];
            bool pure = IsPure(root, package, []);
            string[] lines = Markdown(root, page).Split('\n');
            for (int line = 0; line < lines.Length; line++)
            {
                if (FenceWords(lines[line]) is not { } words || words.Contains("run") == pure)
                    continue;
                wrong.Add(pure
                    ? $"{page}:{line + 1}: canon.{package} runs in a browser: write ```froglet run"
                    : $"{page}:{line + 1}: canon.{package} reaches frogsys, which a browser cannot run: write ```froglet without run");
            }
        }
        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    /// <summary>Whether a Canon package and the Canon packages it uses declare no capability.</summary>
    private static bool IsPure(string root, string package, HashSet<string> seen)
    {
        if (!seen.Add(package))
            return true;
        string manifest = File.ReadAllText(Path.Combine(root, "Packages", "canon", package, "project.pad"));
        if (Regex.IsMatch(manifest, @"^\s*capabilities\b", RegexOptions.Multiline))
            return false;
        return Regex.Matches(manifest, @"^\s*canon\.(\w+)\s*=", RegexOptions.Multiline)
            .All(dependency => IsPure(root, dependency.Groups[1].Value, seen));
    }

    /// <summary>The words of a <c>```froglet</c> or <c>```flet</c> fence line, or null for any other line.</summary>
    private static string[]? FenceWords(string line)
    {
        string trimmed = line.Trim();
        if (!trimmed.StartsWith("```", StringComparison.Ordinal))
            return null;
        string[] words = trimmed.TrimStart('`').Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words is ["froglet" or "flet", ..] ? words : null;
    }

    // ----------------------------------------------------------------------------------------------- folders

    /// <summary>The folders of <c>Examples/canon</c>: one per package, the pack's, and lines.</summary>
    public static TheoryData<string> FolderExamples()
    {
        TheoryData<string> data = new();
        foreach (string folder in Directory.EnumerateDirectories(Path.Combine(RepositoryRoot(), "Examples", "canon"))
                     .Order(StringComparer.Ordinal))
            data.Add(Path.GetFileName(folder));
        return data;
    }

    [Theory]
    [MemberData(nameof(FolderExamples))]
    public void AnExampleFolder_PrintsItsExpectedFileOnEveryTier(string name)
    {
        string folder = Path.Combine(RepositoryRoot(), "Examples", "canon", name);
        string where = $"Examples/canon/{name}";
        string manifestPath = Path.Combine(folder, FletProjectManifest.DefaultFileName);
        Assert.True(File.Exists(manifestPath), $"{where} has no {FletProjectManifest.DefaultFileName}.");
        FletProjectManifestResult manifest = FletProjectManifest.Parse(File.ReadAllText(manifestPath), manifestPath);
        Assert.True(manifest.IsSuccess, $"{where}: " + string.Join("; ", manifest.Diagnostics));
        FletProjectStartup startup = manifest.Manifest!.Startup
            ?? throw new Xunit.Sdk.XunitException($"{where}: its project.pad names no startup file.");
        string? entry = startup.Kind == FletProjectStartupKind.Function ? startup.Target : null;
        string main = Path.Combine(folder, startup.FilePath);
        string expected = Path.Combine(folder, "expected.txt");
        Assert.True(File.Exists(expected), $"{where} has no expected.txt, the output it prints.");

        Example settings = Example.Read(Path.Combine(folder, "example.json"), where);
        string work = Directory.CreateTempSubdirectory("froglet-canon-example").FullName;
        try
        {
            // An example that reads a folder (lines) gets a copy of its sample, and its arguments name it.
            string sample = Path.Combine(folder, "sample");
            if (Directory.Exists(sample))
                CopyFolder(sample, Path.Combine(work, "sample"));
            string[] arguments = [.. settings.Arguments.Select(word => word.Replace("{work}", work.Replace('\\', '/'), StringComparison.Ordinal))];
            Check(where, File.ReadAllText(main), entry, File.ReadAllText(expected), arguments, settings.Tiers);
        }
        finally
        {
            Directory.Delete(work, recursive: true);
        }
    }

    [Fact]
    public void Lines_HandlesSplitCrLfUnterminatedLinesAndLateBinaryData()
    {
        string work = Directory.CreateTempSubdirectory("froglet-lines").FullName;
        try
        {
            File.WriteAllText(Path.Combine(work, "split.txt"), new string('a', 8191) + "\r\n\t");
            File.WriteAllText(Path.Combine(work, "binary.txt"), new string('\n', 8192) + "\0");
            File.WriteAllText(Path.Combine(work, "empty.md"), "");
            string code = File.ReadAllText(Path.Combine(RepositoryRoot(), "Examples", "canon", "lines", "main.flet"));
            Check("lines", code + """

                fun probe() {
                    var count = Count();
                    walk(args()[0], count, Logger(Level.Warn));
                    print(count.binary);
                    print(count.tallies.length);
                    print(json(sorted(count), "sample", 1));
                }
                """, "probe", """
                1
                2
                {"folder":"sample","extensions":[{"extension":"txt","files":1,"lines":2,"blank":1,"bytes":8194}]}
                """, [work.Replace('\\', '/')], null);
        }
        finally
        {
            Directory.Delete(work, recursive: true);
        }
    }

    // ------------------------------------------------------------------------------------------------ the run

    /// <summary>
    /// Runs one example on each tier it names and compares the transcript with the output it shows: what it printed,
    /// and the run ending well (an error is the transcript's last line, <c>error &lt;code&gt;</c>). A tier it does not
    /// name must refuse it: an example is kept off a tier for the C backend's or typed IL's refusal only (the gaps of
    /// Packages/canon/TODO.md), never to hide a wrong output.
    /// </summary>
    private void Check(string where, string code, string? entryFunction, string expectedOutput,
        IReadOnlyList<string> arguments, IReadOnlyList<string>? tiers)
    {
        if (ForeignToolchains.MissingReason(ForeignRequirement.Cargo) is { } missing)
            Assert.Fail($"{where}: Canon's examples run over frogsys, which this machine cannot build. {missing} {CanonTests.Canon.Requirements}");
        ForeignLibraryHarness harness = canon.Harness();
        BytecodeModule module = harness.Compile(code.ReplaceLineEndings("\n"), canon.EntryPath);
        string expected = Normalize(expectedOutput) + "\nok";
        IReadOnlyList<string> run = tiers ?? AllTiers;
        Assert.True(run.Count > 0 && run.All(tier => AllTiers.Contains(tier)) && run.Contains("vm"),
            $"{where}: the tiers are vm, il and native, the VM among them.");

        using (ProgramArguments.Set(canon, arguments))
        {
            if (run.Contains("vm"))
            {
                string vm = Normalize(harness.RunProgramOnVirtualMachine(module, entryFunction));
                Assert.True(expected == vm, Mismatch(where, "vm", expected, vm));
            }
            if (run.Contains("il"))
            {
                string il = Normalize(harness.RunProgramOnIl(module, entryFunction));
                Assert.True(expected == il, Mismatch(where, "il", expected, il));
            }
            else
            {
                Assert.False(new Froglet.Compilation.Il.FletIlCompiler(module, harness.Host).CompileModule(entryFunction).IsSuccess,
                    $"{where}: typed IL compiles it now; add il to its tiers.");
            }
        }
        if (run.Contains("native"))
        {
            string native = Normalize(harness.RunProgramNatively(module, entryFunction, arguments));
            Assert.True(expected == native, Mismatch(where, "native", expected, native));
        }
        else
        {
            Assert.False(new FletCCompiler(module, harness.Host).CompileProgram(entryFunction).IsSuccess,
                $"{where}: the C backend compiles it now; add native to its tiers.");
        }
    }

    private static string Mismatch(string where, string tier, string expected, string printed) =>
        $"{where} on the {tier} tier prints something else.\n--- expected ---\n{expected}\n--- printed ---\n{printed}";

    /// <summary>Line ends and trailing blanks aside, as CodeRun and frogpkg compare an output.</summary>
    private static string Normalize(string text) =>
        string.Join('\n', text.ReplaceLineEndings("\n").Split('\n').Select(line => line.TrimEnd())).Trim('\n');

    // ----------------------------------------------------------------------------------------------- reading

    /// <summary>The READMEs of the packages, then each source file of theirs, as paths from the repository's root.</summary>
    private static IEnumerable<string> Pages(string root)
    {
        string packages = Path.Combine(root, "Packages", "canon");
        foreach (string package in Directory.EnumerateDirectories(packages).Order(StringComparer.Ordinal))
        {
            string readme = Path.Combine(package, "README.md");
            if (File.Exists(readme))
                yield return Relative(root, readme);
            foreach (string source in Directory.EnumerateFiles(package, "*.*", SearchOption.AllDirectories)
                         .Where(file => file.EndsWith(".flet", StringComparison.Ordinal) || file.EndsWith(".fleti", StringComparison.Ordinal))
                         .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}target{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                         .Order(StringComparer.Ordinal))
                yield return Relative(root, source);
        }
    }

    /// <summary>
    /// The code blocks of a page, read by frogpkg's own reader: every <c>```froglet</c> block, whether its fence offers
    /// Run on the package's page or not (<see cref="OnlyThePurePackagesOfferRun"/>), with the other words of its fence.
    /// </summary>
    private static IReadOnlyList<FrogRunnableExample> Blocks(string root, string page) =>
        FrogRunnableExamples.Extract(page, string.Join('\n', Markdown(root, page).Split('\n').Select(line =>
            FenceWords(line) is { } words && !words.Contains("run")
                ? line[..line.IndexOf('`')] + "```froglet run " + string.Join(' ', words.Skip(1))
                : line)));

    /// <summary>
    /// A page as Markdown: a README as it is; a source file as its doc comments, each <c>///</c> line without the
    /// slashes and the one space after them, and every other line blank, so the line numbers are the file's.
    /// </summary>
    private static string Markdown(string root, string page)
    {
        string text = File.ReadAllText(Path.Combine(root, page)).ReplaceLineEndings("\n");
        if (page.EndsWith(".md", StringComparison.Ordinal))
            return text;
        StringBuilder markdown = new();
        foreach (string line in text.Split('\n'))
        {
            string trimmed = line.TrimStart();
            if (trimmed.StartsWith("///", StringComparison.Ordinal) && !trimmed.StartsWith("////", StringComparison.Ordinal))
            {
                string content = trimmed[3..];
                markdown.Append(content.StartsWith(' ') ? content[1..] : content);
            }
            markdown.Append('\n');
        }
        return markdown.ToString();
    }

    private static string Relative(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');

    private static void CopyFolder(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (string file in Directory.EnumerateFiles(from))
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        foreach (string folder in Directory.EnumerateDirectories(from))
            CopyFolder(folder, Path.Combine(to, Path.GetFileName(folder)));
    }

    private static string RepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Froglet.sln")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new DirectoryNotFoundException("Froglet.sln was not found above the test output.");
    }

    /// <summary>
    /// A folder's <c>example.json</c>, with the fields of CodeRun's folders it uses: <c>tiers</c> (vm, il, native; all
    /// three when absent) and <c>args</c>, the program's arguments (<c>{work}</c> is the folder the example runs in,
    /// where its <c>sample</c> folder is copied).
    /// </summary>
    private sealed record Example(IReadOnlyList<string>? Tiers, IReadOnlyList<string> Arguments)
    {
        public static Example Read(string path, string where)
        {
            if (!File.Exists(path))
                return new Example(null, []);
            using JsonDocument json = JsonDocument.Parse(File.ReadAllText(path));
            List<string>? tiers = null;
            List<string> arguments = [];
            foreach (JsonProperty property in json.RootElement.EnumerateObject())
            {
                switch (property.Name)
                {
                    case "tiers":
                        tiers = [.. property.Value.EnumerateArray().Select(tier => tier.GetString()!)];
                        Assert.True(tiers.All(tier => tier is "vm" or "il" or "native"), $"{where}: the tiers are vm, il and native.");
                        break;
                    case "args":
                        arguments = [.. property.Value.EnumerateArray().Select(word => word.GetString()!)];
                        break;
                    default:
                        Assert.Fail($"{where}: example.json has an unknown field \"{property.Name}\".");
                        break;
                }
            }
            return new Example(tiers, arguments);
        }
    }

    /// <summary>
    /// The program's arguments on the VM and the IL tier, which run in this process: frogsys reads them from
    /// <c>FROGLET_PROGRAM_ARGS</c> (separated by U+001F) when <c>FROGLET_PROGRAM_ARGS_PID</c> is this process's id, as
    /// <c>frog run</c> sets them; none is an empty list, not the test runner's own arguments. Natively they are argv.
    /// </summary>
    private sealed class ProgramArguments(CanonTests.Canon canon) : IDisposable
    {
        public static ProgramArguments Set(CanonTests.Canon canon, IReadOnlyList<string> arguments)
        {
            canon.SetEnvironment("FROGLET_PROGRAM_ARGS", string.Join('\u001F', arguments));
            canon.SetEnvironment("FROGLET_PROGRAM_ARGS_PID", Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
            return new ProgramArguments(canon);
        }

        public void Dispose()
        {
            canon.SetEnvironment("FROGLET_PROGRAM_ARGS", null);
            canon.SetEnvironment("FROGLET_PROGRAM_ARGS_PID", null);
        }
    }
}

/// <summary>
/// The tests over Canon share one frogsys build, and run one after the other: the VM and IL runs read the program's
/// arguments from this process's environment.
/// </summary>
[CollectionDefinition(Name)]
public sealed class CanonCollection : ICollectionFixture<CanonTests.Canon>
{
    public const string Name = "canon";
}
