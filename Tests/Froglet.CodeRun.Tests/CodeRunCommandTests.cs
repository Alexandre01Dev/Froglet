using Froglet.CodeRun;
using Xunit;

namespace Froglet.CodeRun.Tests;

/// <summary>
/// Command examples (CodeRunCommands): the frog commands an example may run and the words it may give them, the files
/// it may hold, how they are read from a folder, a manifest and a Markdown fence, and how their output is compared.
/// frog examples check running them is in Froglet.Registry.Tests' ExamplesCommandTests.
/// </summary>
public sealed class CodeRunCommandTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "coderun-commands-" + Guid.NewGuid().ToString("N"));

    public CodeRunCommandTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private string Folder(string relative, params (string Name, string Text)[] files)
    {
        string folder = Path.Combine(_root, relative);
        Directory.CreateDirectory(folder);
        foreach ((string name, string text) in files)
        {
            string path = Path.Combine(folder, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }
        return folder;
    }

    [Fact]
    public void ACommandLineIsItsWordsWithOrWithoutFrog()
    {
        Assert.Equal(["check", "main.flet"], CodeRunCommands.Parse("frog check  main.flet"));
        Assert.Equal(["explain", "FLET1215"], CodeRunCommands.Parse("explain\tFLET1215"));
        Assert.Empty(CodeRunCommands.Parse("  "));
    }

    [Theory]
    [InlineData("check main.flet")]
    [InlineData("test sum_test.flet --max-instructions=1000")]
    [InlineData("explain FLET1215")]
    [InlineData("lower --map tavern.dlg")]
    [InlineData("check src/a.flet,b.flet")]
    public void TheToolsCommandsAreAllowed(string line) => Assert.Null(CodeRunCommands.Problem(CodeRunCommands.Parse(line)));

    [Theory]
    [InlineData("", "empty")]
    [InlineData("run main.flet", "not a command")]
    [InlineData("publish", "not a command")]
    [InlineData("install left_pad", "not a command")]
    [InlineData("check ../secret.flet", "outside")]
    [InlineData("check a/../../b.flet", "outside")]
    [InlineData("check /etc/passwd", "outside")]
    [InlineData("check --output=/tmp/x", "outside")]
    [InlineData("check ~/x.flet", "character")]
    [InlineData("check C:/x.flet", "character")]
    [InlineData("check a\\b.flet", "character")]
    [InlineData("check $(id)", "character")]
    [InlineData("check a;b", "character")]
    [InlineData("check \"a\"", "character")]
    public void OtherCommandsAndWordsThatLeaveTheFolderAreRefused(string line, string why)
    {
        string? problem = CodeRunCommands.Problem(CodeRunCommands.Parse(line));
        Assert.NotNull(problem);
        Assert.Contains(why, problem, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ACommandHasAtMostSixteenWords()
    {
        Assert.Null(CodeRunCommands.Problem(["check", .. Enumerable.Repeat("a.flet", CodeRunCommands.MaxWords - 1)]));
        Assert.Contains("more than 16", CodeRunCommands.Problem(["check", .. Enumerable.Repeat("a.flet", CodeRunCommands.MaxWords)]));
        Assert.Contains("character", CodeRunCommands.Problem(["check", new string('a', CodeRunCommands.MaxWordLength + 1)]));
    }

    [Theory]
    [InlineData("main.flet", true)]
    [InlineData(".froglet/languages/dialogue/language.json", true)]
    [InlineData("Tavern-2.dlg", true)]
    [InlineData("../x", false)]
    [InlineData("a/./b", false)]
    [InlineData("/abs", false)]
    [InlineData("a//b", false)]
    [InlineData("a\\b", false)]
    [InlineData("con.txt", false)]
    [InlineData("dir/LPT1.flet", false)]
    [InlineData("trailing.", false)]
    [InlineData("sp ace.flet", false)]
    [InlineData("", false)]
    public void ACommandExamplesFilesAreRelativePaths(string path, bool valid) => Assert.Equal(valid, CodeRunCommands.IsValidPath(path));

    [Fact]
    public void ACommandExamplesFilesAreBounded()
    {
        Assert.Null(CodeRunCommands.FilesProblem([new CodeRunFile("a.dlg", "x")]));
        Assert.Contains("twice", CodeRunCommands.FilesProblem([new CodeRunFile("a.dlg", "x"), new CodeRunFile("A.dlg", "y")]));
        Assert.Contains("at most 64", CodeRunCommands.FilesProblem(
            [.. Enumerable.Range(0, CodeRunCommands.MaxFiles + 1).Select(index => new CodeRunFile($"f{index}.flet", ""))]));
        Assert.Contains("1024 K", CodeRunCommands.FilesProblem([new CodeRunFile("a.flet", new string('x', CodeRunCommands.MaxTotalChars + 1))]));
        Assert.Contains("relative path", CodeRunCommands.FilesProblem([new CodeRunFile("../a.flet", "")]));
    }

    [Fact]
    public void TheFolderReadsAsDotAndDurationsMatchAnyDuration()
    {
        Assert.Equal("--> main.flet:1:14 in .", CodeRunCommands.Masked("--> /tmp/x/main.flet:1:14 in /tmp/x", "/tmp/x", durations: false));
        Assert.Equal("main.flet and main.flet", CodeRunCommands.Masked(@"C:\t\x\main.flet and C:/t/x/main.flet", @"C:\t\x\"));
        Assert.Equal("main.flet", CodeRunCommands.Masked("/private/var/f/main.flet", "/var/f"));
        Assert.Equal("ok (N ms)\n1 file · N ms, N ms", CodeRunCommands.Masked("ok (33 ms)\r\n1 file · 1.2 s, 4 ms"));
        // A version, a size or a count is not a duration.
        Assert.Equal("v1.2.3 5 files 12 mss 3 msec", CodeRunCommands.Masked("v1.2.3 5 files 12 mss 3 msec"));
        Assert.Equal("ok (33 ms)", CodeRunCommands.Masked("ok (33 ms)", durations: false));
    }

    [Fact]
    public void ACodeIsReportedAsAWord()
    {
        Assert.True(CodeRunCommands.Reports("error FLET1215: x", "FLET1215"));
        Assert.True(CodeRunCommands.Reports("FLET1215", "FLET1215"));
        Assert.False(CodeRunCommands.Reports("error FLET12150: x", "FLET1215"));
        Assert.False(CodeRunCommands.Reports("XFLET1215", "FLET1215"));
        Assert.False(CodeRunCommands.Reports("nothing", "FLET1215"));
    }

    [Fact]
    public void ACommandsOutputExitAndCodesAreCompared()
    {
        CodeRunExpectation nothing = new();
        Assert.Null(nothing.CommandMismatch(0, "anything"));
        Assert.Contains("exits with 1, not 0", nothing.CommandMismatch(1, "error"));

        CodeRunExpectation codes = new(Codes: ["FLET1215"]);
        Assert.Null(codes.CommandMismatch(1, "error FLET1215: no"));
        Assert.Null(codes.CommandMismatch(0, "warning FLET1215: no"));
        Assert.Contains("should report FLET1215", codes.CommandMismatch(1, "error FLET1001: no"));

        CodeRunExpectation all = new("error FLET4000: no\nerror: 1 of 1 test failed (3 ms)\n", 1, ["FLET4000"]);
        Assert.Null(all.CommandMismatch(1, "error FLET4000: no\nerror: 1 of 1 test failed (40 ms)\n"));
        Assert.Contains("exits with 0, not 1", all.CommandMismatch(0, "error FLET4000: no\nerror: 1 of 1 test failed (40 ms)\n"));

        CodeRunExpectation output = new("ok    a_test.flet › testA (5 ms)\n1 test passed\n  1 file · 1.4 s\n");
        Assert.Null(output.CommandMismatch(0, "ok    a_test.flet › testA (61 ms)  \r\n1 test passed\n  1 file · 362 ms\n\n"));
        string? other = output.CommandMismatch(0, "FAIL  a_test.flet › testA\n");
        Assert.Contains("prints something else, from line 1", other);
        Assert.Contains("FAIL", other);
        Assert.Contains("exits with 2, not 0", output.CommandMismatch(2, "ok    a_test.flet › testA (5 ms)\n1 test passed\n  1 file · 1.4 s\n"));

        // A long output that starts alike: the message shows where it parts, not its start.
        string head = string.Concat(Enumerable.Repeat("error FLET1202: Undefined name 'x'.\n  --> main.flet:5:7\n", 4));
        string? late = new CodeRunExpectation(head + "error: Compilation failed: 2 errors\n").CommandMismatch(0, head + "error: 2 errors in 1 file\n");
        Assert.Contains("from line 9.", late);
        Assert.Contains("expected: error: Compilation failed: 2 errors", late);
        Assert.Contains("printed:  error: 2 errors in 1 file", late);
        // One output stops early: its side is empty from there.
        Assert.Contains("from line 3.", new CodeRunExpectation("a\nb\nc\n").CommandMismatch(0, "a\nb\n"));
    }

    [Fact]
    public void AFolderWithACommandHoldsAllItsFilesAndNeedsNoMainFlet()
    {
        Folder("tools/lower", ("tavern.dlg", "dialogue tavern()\r\n"), (".froglet/languages/dlg/language.json", "{}"),
            ("example.json", """{ "command": "frog lower tavern.dlg", "expectExit": 1, "expectCodes": ["FLW1101"] }"""),
            ("expected.txt", "out\r\n"), ("stdin.txt", "in"), ("bin/skipped.txt", "x"));
        CodeRunExampleRead read = Assert.Single(CodeRunExampleReader.Discover(_root));
        Assert.Null(read.Error);
        CodeRunExample example = read.Example!;
        Assert.Equal("tools/lower", example.Id);
        Assert.True(example.IsCommand);
        Assert.Equal(["lower", "tavern.dlg"], example.Command);
        Assert.Equal("frog lower tavern.dlg", example.CommandLine);
        Assert.Equal([".froglet/languages/dlg/language.json", "tavern.dlg"], example.Files.Select(file => file.Name).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal("dialogue tavern()\n", example.Files.Single(file => file.Name == "tavern.dlg").Text);
        Assert.Equal("out\n", example.Expect.Stdout);
        Assert.Equal("in", example.Stdin);
        Assert.Equal(["FLW1101"], example.Expect.CodeList);
    }

    [Fact]
    public void ACommandIsAlsoAListOfWordsAndAManifestEntry()
    {
        Folder("explain", ("example.json", """{ "command": ["explain", "FLET1215"] }"""));
        Assert.Equal(["explain", "FLET1215"], Assert.Single(CodeRunExampleReader.Discover(_root)).Example!.Command);

        IReadOnlyList<CodeRunExampleRead> reads = CodeRunExampleReader.ReadManifest("""
            { "format": "coderun-examples/1", "examples": [
              { "id": "check", "command": "check src/main.flet", "files": { "src/main.flet": "print(1);" } },
              { "id": "up", "command": "check main.flet", "files": { "../main.flet": "print(1);" } } ] }
            """, "m.json");
        Assert.Equal(["check", "src/main.flet"], reads[0].Example!.Command);
        Assert.Equal("src/main.flet", reads[0].Example!.Files[0].Name);
        Assert.Contains("relative path", reads[1].Error);
    }

    [Theory]
    [InlineData("""{ "command": "" }""", "empty")]
    [InlineData("""{ "command": [] }""", "empty")]
    [InlineData("""{ "command": "publish" }""", "not a command")]
    [InlineData("""{ "command": "check ../x.flet" }""", "outside")]
    [InlineData("""{ "command": 3 }""", "wrong type")]
    [InlineData("""{ "command": "check main.flet", "caps": ["fs"] }""", "takes no caps")]
    [InlineData("""{ "command": "check main.flet", "packages": ["a@1.0.0"] }""", "takes no caps")]
    [InlineData("""{ "command": "check main.flet", "budget": 10 }""", "takes no caps")]
    [InlineData("""{ "command": "check main.flet", "tiers": ["il"] }""", "takes no caps")]
    public void ABrokenCommandFailsWhereItIs(string json, string why)
    {
        Folder("bad", ("main.flet", "print(1);\n"), ("example.json", json));
        CodeRunExampleRead read = Assert.Single(CodeRunExampleReader.Discover(_root));
        Assert.Null(read.Example);
        Assert.Contains(why, read.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AFolderWithAnExampleJsonAndNoMainFletIsAnExampleStill()
    {
        // Without a command it needs its main.flet, and says so where it is.
        string folder = Folder("nomain", ("example.json", "{}"));
        CodeRunExampleRead read = Assert.Single(CodeRunExampleReader.Discover(_root));
        Assert.Equal(folder, read.Origin);
        Assert.Contains("no files", read.Error);
        // An example.json given directly reads its folder.
        Assert.Equal(folder, Assert.Single(CodeRunExampleReader.Discover(Path.Combine(folder, "example.json"))).Origin);
    }

    [Fact]
    public void AMarkdownFenceRunsACommandOnItsBlock()
    {
        string markdown = """
            ```froglet run frog=check,main.flet exit=1 expect=FLET1215
            var x: Int = "a";
            ```

            ```output
            error FLET1215: …
            ```

            ```froglet run frog=lower,tavern.dlg file=tavern.dlg
            dialogue tavern()
            ```

            ```froglet run file=x.flet
            print(1);
            ```

            ```froglet run frog=publish
            print(1);
            ```
            """;
        IReadOnlyList<CodeRunExampleRead> reads = CodeRunExampleReader.ReadMarkdown("tools.md", markdown);
        Assert.Equal(4, reads.Count);
        CodeRunExample check = reads[0].Example!;
        Assert.Equal(["check", "main.flet"], check.Command);
        Assert.Equal("main.flet", Assert.Single(check.Files).Name);
        Assert.Equal(["FLET1215"], check.Expect.CodeList);
        Assert.Equal("error FLET1215: …", check.Expect.Stdout);
        CodeRunExample lower = reads[1].Example!;
        Assert.Equal(["lower", "tavern.dlg"], lower.Command);
        Assert.Equal("tavern.dlg", Assert.Single(lower.Files).Name);
        Assert.Contains("file=", reads[2].Error);
        Assert.Contains("not a command", reads[3].Error);
    }
}
