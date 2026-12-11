using System.Text.Json;
using Froglet.CodeRun;
using Xunit;

namespace Froglet.CodeRun.Tests;

public sealed class CodeRunExpectationTests
{
    private static CodeRunDiagnostic Error(string code, string severity = "error") =>
        new(code, "message", severity, "compile", "main.flet", 1, 2, 1, 3, 1, 1);

    private static CodeRunResult Result(int exit, string stdout = "", params CodeRunDiagnostic[] diagnostics) =>
        new() { ExitCode = exit, Stdout = stdout, Diagnostics = diagnostics };

    [Fact]
    public void NothingExpectedMeansItRunsAndExitsZero()
    {
        Assert.Null(new CodeRunExpectation().Mismatch(Result(0, "anything\n")));
        Assert.Contains("exits with 1, not 0", new CodeRunExpectation().Mismatch(Result(1, "", Error("FLET1001"))));
        Assert.Contains("FLET1001", new CodeRunExpectation().Mismatch(Result(1, "", Error("FLET1001"))));
    }

    [Fact]
    public void OutputIsComparedWithoutLineEndsAndTrailingBlanks()
    {
        CodeRunExpectation expect = new("a\nb");
        Assert.Null(expect.Mismatch(Result(0, "a  \r\nb\n\n")));
        string? mismatch = expect.Mismatch(Result(0, "a\nc\n"));
        Assert.NotNull(mismatch);
        Assert.Contains("prints something else", mismatch);
        Assert.Contains("a⏎c", mismatch);
        Assert.NotNull(expect.Mismatch(Result(0, " a\nb")));
    }

    [Fact]
    public void ExpectedCodesMustAllBeReported()
    {
        CodeRunExpectation expect = new(Codes: ["FLET1739"], ExitCode: 1);
        Assert.Null(expect.Mismatch(Result(1, "", Error("FLET1739"))));
        Assert.Contains("should report FLET1739, and reported FLET1001", expect.Mismatch(Result(1, "", Error("FLET1001"))));
        Assert.Contains("reported none", expect.Mismatch(Result(1)));
        Assert.Contains("exits with 0, not 1", expect.Mismatch(Result(0, "", Error("FLET1739", "warning"))));
        Assert.Contains("should report FLET2000", new CodeRunExpectation(Codes: ["FLET1739", "FLET2000"]).Mismatch(Result(1, "", Error("FLET1739"))));
    }

    [Fact]
    public void CodesWithoutAnExitAcceptAnyExit()
    {
        CodeRunExpectation expect = new(Codes: ["FLET4000"]);
        Assert.Null(expect.Mismatch(Result(0, "", Error("FLET4000", "warning"))));
        Assert.Null(expect.Mismatch(Result(1, "", Error("FLET4000"))));
    }

    [Fact]
    public void AnExampleThatWasNotRunNeverPasses()
    {
        CodeRunResult notRun = new() { ExitCode = CodeRunExitCodes.NotRunnable, Reason = CodeRunReasons.NotRunnable, Diagnostics = [Error("FLETPG08")] };
        Assert.Contains("not run (not-runnable)", new CodeRunExpectation(ExitCode: 69).Mismatch(notRun));
        CodeRunResult failed = new() { ExitCode = CodeRunExitCodes.HostFailure, Diagnostics = [Error("FLETPG02")] };
        Assert.Contains("runner failed", new CodeRunExpectation(ExitCode: 70).Mismatch(failed));
    }

    [Fact]
    public void AnExpectedExitIsCompared()
    {
        Assert.Null(new CodeRunExpectation(ExitCode: 2).Mismatch(Result(2, "", Error("FLET3001"))));
        Assert.Contains("exits with 0, not 2", new CodeRunExpectation(ExitCode: 2).Mismatch(Result(0)));
    }
}

public sealed class CodeRunExampleReaderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "coderun-reader-" + Guid.NewGuid().ToString("N"));

    public CodeRunExampleReaderTests() => Directory.CreateDirectory(_root);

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
            File.WriteAllText(Path.Combine(folder, name), text);
        return folder;
    }

    [Fact]
    public void AFolderIsAnExample()
    {
        Folder("ch03/loops", ("main.flet", "import util;\r\nprint(1);\r\n"), ("util.flet", "export fun f(): Int { return 1; }\n"),
            ("expected.txt", "1\r\n"), ("stdin.txt", "in\n"), ("notes.md", "not an example\n"));
        CodeRunExampleRead read = Assert.Single(CodeRunExampleReader.Discover(_root));
        Assert.Null(read.Error);
        CodeRunExample example = read.Example!;
        Assert.Equal("ch03/loops", example.Id);
        Assert.Equal(["main.flet", "util.flet"], example.Files.Select(file => file.Name).ToArray());
        Assert.Equal("import util;\nprint(1);\n", example.Files[0].Text);
        Assert.Equal("1\n", example.Expect.Stdout);
        Assert.Equal("in\n", example.Stdin);
        Assert.Equal([CodeRunTiers.Vm], example.Tiers);
        Assert.True(example.Runs);
    }

    [Fact]
    public void ExampleJsonDescribesTheRest()
    {
        Folder("diag/flet1739", ("main.flet", "print(1);\n"), ("example.json", """
            { "id": "diagnostics/FLET1739", "expectExit": 1, "expectCodes": ["FLET1739"], "caps": ["fs"], "tiers": ["vm", "native"],
              "values": false, "run": false, "reason": "needs files", "budget": 2000, "packages": ["paged_list@1.2.0"],
              "expected": "x\r\n", "stdin": "y" }
            """));
        CodeRunExample example = Assert.Single(CodeRunExampleReader.Discover(_root)).Example!;
        Assert.Equal("diagnostics/FLET1739", example.Id);
        Assert.Equal(1, example.Expect.ExitCode);
        Assert.Equal(["FLET1739"], example.Expect.CodeList);
        Assert.Equal(["fs"], example.Capabilities);
        Assert.Equal(["vm", "native"], example.Tiers);
        Assert.False(example.Values);
        Assert.False(example.Run);
        Assert.False(example.Runs);
        Assert.Equal("needs files", example.Reason);
        Assert.Equal(2000, example.Budget);
        Assert.Equal(["paged_list@1.2.0"], example.Packages);
        Assert.Equal("x\n", example.Expect.Stdout);
        Assert.Equal("y", example.Stdin);
    }

    [Theory]
    [InlineData("""{ "tiers": ["wasm"] }""", "tiers")]
    [InlineData("""{ "expectCodes": ["flet1"] }""", "diagnostic code")]
    [InlineData("""{ "expectExit": 300 }""", "exit code")]
    [InlineData("""{ "packages": ["no-version"] }""", "name@version")]
    [InlineData("""{ "caps": ["teleport"] }""", "not a capability")]
    [InlineData("""{ "budget": 999999999999 }""", "instructions")]
    [InlineData("""{ "colour": "red" }""", "Unknown field")]
    [InlineData("""{ "caps": "fs" }""", "wrong type")]
    [InlineData("""{ "values": "no" }""", "wrong type")]
    [InlineData("""{ "id": "" }""", "id")]
    [InlineData("""[1, 2]""", "JSON object")]
    [InlineData("""{ "id": """, "")]
    public void ABrokenDescriptionFailsWhereItIs(string json, string why)
    {
        string folder = Folder("bad", ("main.flet", "print(1);\n"), ("example.json", json));
        CodeRunExampleRead read = Assert.Single(CodeRunExampleReader.Discover(_root));
        Assert.Null(read.Example);
        Assert.NotNull(read.Error);
        Assert.Contains(why, read.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(folder, read.Origin);
    }

    [Fact]
    public void AFolderWithABadFileNameIsBroken()
    {
        Folder("bad", ("main.flet", "print(1);\n"), ("Other.flet", "x"));
        CodeRunExampleRead read = Assert.Single(CodeRunExampleReader.Discover(_root));
        Assert.Contains("not a file name", read.Error);
    }

    [Fact]
    public void ManifestsListExamplesWithTheirFiles()
    {
        File.WriteAllText(Path.Combine(_root, CodeRunExampleReader.ManifestFile), JsonSerializer.Serialize(new
        {
            format = "coderun-examples/1",
            examples = new object[]
            {
                new { id = "a", files = new Dictionary<string, string> { ["main.flet"] = "print(1);\r\n" }, expected = "1" },
                new { id = "b", files = new Dictionary<string, string> { ["main.flet"] = "x", ["../up.flet"] = "y" } },
                new { id = "c" },
            },
        }));
        IReadOnlyList<CodeRunExampleRead> reads = CodeRunExampleReader.Discover(_root);
        Assert.Equal(3, reads.Count);
        Assert.Equal("a", reads[0].Example!.Id);
        Assert.Equal("print(1);\n", reads[0].Example!.Files[0].Text);
        Assert.Equal("1", reads[0].Example!.Expect.Stdout);
        Assert.Contains("not a file name", reads[1].Error);
        Assert.Contains("\"files\"", reads[2].Error);
        Assert.EndsWith("#2", reads[2].Origin);
    }

    [Theory]
    [InlineData("""{ "format": "other", "examples": [] }""")]
    [InlineData("""{ "format": "coderun-examples/1" }""")]
    [InlineData("""not json""")]
    [InlineData("""{"format":"coderun-examples/1","examples":[[[[[[[[[[1]]]]]]]]]]}""")]
    public void ABrokenManifestIsOneFailure(string json)
    {
        CodeRunExampleRead read = Assert.Single(CodeRunExampleReader.ReadManifest(json, "m.json"));
        Assert.Null(read.Example);
        Assert.NotNull(read.Error);
    }

    [Fact]
    public void MarkdownFencesCarryTheirExpectations()
    {
        string markdown = """
            # Title

            ```froglet run
            print("a");
            ```

            ```output
            a
            ```

            ```froglet run expect=FLET1739,FLET1740 exit=1 values=off
            include http;
            ```

            ```froglet run caps=net budget=500
            print(1);
            ```

            ```froglet run norun
            print(2);
            ```

            ```froglet run tiers=vm,il
            print(4);
            ```

            ```froglet run tiers=vm,gpu
            print(5);
            ```

            ```froglet run teleport=yes
            print(3);
            ```

            ```froglet
            not run
            ```
            """;
        IReadOnlyList<CodeRunExampleRead> reads = CodeRunExampleReader.ReadMarkdown("guide.md", markdown);
        Assert.Equal(7, reads.Count);
        CodeRunExample first = reads[0].Example!;
        Assert.Equal("guide.md:3", first.Id);
        Assert.Equal("a", first.Expect.Stdout);
        CodeRunExample second = reads[1].Example!;
        Assert.Equal(["FLET1739", "FLET1740"], second.Expect.CodeList);
        Assert.Equal(1, second.Expect.ExitCode);
        Assert.False(second.Values);
        CodeRunExample third = reads[2].Example!;
        Assert.Equal(["net"], third.Capabilities);
        Assert.Equal(500, third.Budget);
        Assert.False(third.Runs);
        Assert.False(reads[3].Example!.Run);
        Assert.Equal(["vm"], first.Tiers);
        Assert.Equal(["vm", "il"], reads[4].Example!.Tiers);
        Assert.Contains("The tiers are vm, il and native", reads[5].Error);
        Assert.Contains("Unknown word", reads[6].Error);
    }

    [Fact]
    public void SkippedFoldersAreNotSearched()
    {
        Folder(".frog/packages/x", ("main.flet", "print(1);\n"));
        Folder("node_modules/y", ("main.flet", "print(1);\n"));
        Folder("real", ("main.flet", "print(1);\n"));
        Assert.Equal(["real"], CodeRunExampleReader.Discover(_root).Select(read => read.Example!.Id).ToArray());
    }

    [Fact]
    public void AMissingPathIsAFailure()
    {
        CodeRunExampleRead read = Assert.Single(CodeRunExampleReader.Discover(Path.Combine(_root, "nope")));
        Assert.NotNull(read.Error);
    }

    [Fact]
    public void ExamplesRunThroughTheirRequest()
    {
        Folder("one", ("main.flet", "var line = readLine();\nprint(line);\n"), ("stdin.txt", "hello\n"), ("expected.txt", "hello\n"));
        CodeRunExample example = Assert.Single(CodeRunExampleReader.Discover(_root)).Example!;
        using Workspace workspace = new();
        CodeRunResult result = workspace.Runner.Run(example.ToRequest());
        Assert.Null(example.Expect.Mismatch(result));
    }
}

public sealed class CodeRunJsonTests
{
    [Fact]
    public void ReadsTheEmbedRequest()
    {
        CodeRunRequest request = CodeRunJson.ReadRequest("""
            { "files": { "main.flet": "print(1);", "util.flet": "" }, "stdin": "x", "caps": ["fs"], "budget": 1234, "outputLimit": 99, "trace": true }
            """, out string? error)!;
        Assert.Null(error);
        Assert.Equal(["main.flet", "util.flet"], request.Files.Select(file => file.Name).ToArray());
        Assert.Equal("x", request.Stdin);
        Assert.Equal(["fs"], request.Capabilities);
        Assert.Equal(1234, request.InstructionBudget);
        Assert.Equal(99, request.OutputLimit);
        Assert.True(request.TraceValues);
    }

    [Fact]
    public void ReadsTheOneFileShape()
    {
        CodeRunRequest request = CodeRunJson.ReadRequest("""{ "source": "print(1);" }""", out _)!;
        Assert.Equal("main.flet", Assert.Single(request.Files).Name);
        Assert.False(request.TraceValues);
        Assert.Equal(0, request.InstructionBudget);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{ "files": { "main.flet": 3 } }""")]
    [InlineData("""{ "caps": [1] }""")]
    [InlineData("""{"a":{"b":{"c":{"d":{"e":1}}}}}""")]
    public void RefusesWhatDoesNotParse(string json)
    {
        Assert.Null(CodeRunJson.ReadRequest(json, out string? error));
        Assert.NotNull(error);
    }

    [Fact]
    public void BoundsWhatItReads()
    {
        string files = string.Join(",", Enumerable.Range(0, 100).Select(index => $"\"f{index}.flet\": \"\""));
        CodeRunRequest request = CodeRunJson.ReadRequest($"{{ \"files\": {{ {files} }}, \"budget\": -5, \"outputLimit\": 1e30 }}", out _)!;
        Assert.Equal(CodeRunLimits.MaxFiles + 1, request.Files.Count);
        Assert.NotNull(CodeRunValidation.Problem(request));
        Assert.Equal(0, request.InstructionBudget);
        Assert.Equal(int.MaxValue, request.OutputLimit);
    }

    [Fact]
    public void ReadsOneCapabilityMoreThanAllowedAndNoFurther()
    {
        // A message of another origin may list any number of capabilities: one past the bound is enough to refuse it.
        string caps = string.Join(",", Enumerable.Repeat("\"fs\"", 1000));
        CodeRunRequest request = CodeRunJson.ReadRequest($"{{ \"source\": \"print(1);\", \"caps\": [{caps}] }}", out string? error)!;
        Assert.Null(error);
        Assert.Equal(CodeRunLimits.MaxCapabilities + 1, request.Capabilities.Count);
        Assert.Equal($"The example declares {CodeRunLimits.MaxCapabilities + 1} capabilities; at most {CodeRunLimits.MaxCapabilities}.",
            CodeRunValidation.Problem(request));
    }

    [Fact]
    public void WritesTheResultPagesRead()
    {
        using Workspace workspace = new();
        CodeRunResult result = workspace.Runner.Run(new CodeRunRequest { Files = [new CodeRunFile("main.flet", "var a = 1;\nprint(a);\nprint(<b>);\n")], TraceValues = true });
        using JsonDocument document = JsonDocument.Parse(CodeRunJson.WriteResult(result));
        JsonElement root = document.RootElement;
        Assert.False(root.GetProperty("ok").GetBoolean());
        Assert.Equal(1, root.GetProperty("exitCode").GetInt32());
        JsonElement diagnostic = root.GetProperty("diagnostics")[0];
        foreach (string field in new[] { "code", "message", "severity", "phase", "file", "line", "column", "endLine", "endColumn", "start", "length" })
            Assert.True(diagnostic.TryGetProperty(field, out _), field);
        Assert.Equal("main.flet", diagnostic.GetProperty("file").GetString());
        Assert.False(root.TryGetProperty("reason", out _));

        CodeRunResult ran = workspace.Runner.Run(new CodeRunRequest { Files = [new CodeRunFile("main.flet", "var a = 1;\nprint(\"<b>\", a);\n")], TraceValues = true });
        string json = CodeRunJson.WriteResult(ran);
        Assert.Contains("\"stdout\":\"<b> 1\\n\"", json);
        using JsonDocument ranDocument = JsonDocument.Parse(json);
        Assert.True(ranDocument.RootElement.GetProperty("values").GetArrayLength() > 0);
        Assert.False(ranDocument.RootElement.GetProperty("valuesTruncated").GetBoolean());
    }
}
