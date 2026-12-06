using System.Reflection;
using System.Text;
using Froglet.CodeRun;
using Xunit;

namespace Froglet.CodeRun.Tests;

/// <summary>A workspace of its own under the temporary folder, removed after the test.</summary>
public sealed class Workspace : IDisposable
{
    public Workspace()
    {
        Parent = Path.Combine(Path.GetTempPath(), "coderun-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Parent);
        Root = Path.Combine(Parent, "example");
        Runner = new CodeRunner(Root);
    }

    public string Parent { get; }
    public string Root { get; }
    public CodeRunner Runner { get; }

    public void Dispose()
    {
        if (Directory.Exists(Parent))
            Directory.Delete(Parent, recursive: true);
    }
}

public sealed class CodeRunnerTests : IDisposable
{
    private readonly Workspace _workspace = new();
    private CodeRunner Runner => _workspace.Runner;

    public void Dispose() => _workspace.Dispose();

    private static CodeRunRequest Files(params (string Name, string Text)[] files) =>
        new() { Files = [.. files.Select(file => new CodeRunFile(file.Name, file.Text))] };

    [Fact]
    public void RunsAndCapturesOutput()
    {
        CodeRunResult result = Runner.Run(CodeRunRequest.Of("var total = 0;\nfor (i in 1..4) { total = total + i; }\nprint(\"total\", total);\n"));
        Assert.Equal(CodeRunExitCodes.Success, result.ExitCode);
        Assert.True(result.IsSuccess);
        Assert.Equal("total 6\n", result.Stdout);
        Assert.Equal("", result.Stderr);
        Assert.Null(result.Reason);
        Assert.True(result.Instructions > 0);
        Assert.Null(result.Values);
    }

    [Fact]
    public void ACompileErrorIsLocatedInTheExampleFile()
    {
        CodeRunResult result = Runner.Run(CodeRunRequest.Of("print(1);\nvar x: Int = \"a\";\n"));
        Assert.Equal(CodeRunExitCodes.CompileError, result.ExitCode);
        CodeRunDiagnostic error = Assert.Single(result.Diagnostics, diagnostic => diagnostic.IsError);
        Assert.Equal("compile", error.Phase);
        Assert.Equal("main.flet", error.File);
        Assert.Equal(2, error.Line);
        Assert.StartsWith("FLET", error.Code);
        Assert.True(error.EndLine > error.Line || error.EndColumn > error.Column, "the span has an end");
        Assert.True(error.Length > 0);
        Assert.Equal($"main.flet:2:{error.Column} {error.Code}: {error.Message}\n", result.Stderr);
        Assert.Equal("", result.Stdout);
        Assert.DoesNotContain(_workspace.Root, result.Stderr, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ARuntimeErrorKeepsTheOutputBeforeIt()
    {
        CodeRunResult result = Runner.Run(CodeRunRequest.Of("print(\"before\");\nvar items = [1, 2];\nprint(items[5]);\n"));
        Assert.Equal(CodeRunExitCodes.RuntimeError, result.ExitCode);
        Assert.Equal("before\n", result.Stdout);
        CodeRunDiagnostic error = Assert.Single(result.Diagnostics, diagnostic => diagnostic.Phase == "runtime");
        Assert.Equal("main.flet", error.File);
        Assert.Equal(3, error.Line);
        Assert.StartsWith("main.flet:3:", result.Stderr);
    }

    [Fact]
    public void TheInstructionBudgetStopsALoop()
    {
        CodeRunResult result = Runner.Run(new CodeRunRequest
        {
            Files = [new CodeRunFile("main.flet", "var i = 0;\nwhile (true) { i = i + 1; }\n")],
            InstructionBudget = 50_000,
        });
        Assert.Equal(CodeRunExitCodes.RuntimeError, result.ExitCode);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "FLET5001" && diagnostic.Line == 2);
        Assert.InRange(result.Instructions, 1, 50_001);
    }

    [Fact]
    public void TheDefaultBudgetIsTheSameEverywhere()
    {
        CodeRunResult result = Runner.Run(CodeRunRequest.Of("var i = 0;\nwhile (true) { i = i + 1; }\n"));
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "FLET5001");
        Assert.InRange(result.Instructions, CodeRunLimits.DefaultInstructionBudget - 10, CodeRunLimits.DefaultInstructionBudget + 1);
    }

    [Fact]
    public void OutputIsCappedAndSaysSo()
    {
        CodeRunResult result = Runner.Run(new CodeRunRequest
        {
            Files = [new CodeRunFile("main.flet", "for (i in 0..1000) { print(\"0123456789\"); }\n")],
            OutputLimit = 100,
        });
        Assert.Equal(CodeRunExitCodes.Success, result.ExitCode);
        Assert.True(result.StdoutTruncated);
        Assert.Equal(100, result.Stdout.Length);
        CodeRunDiagnostic warning = Assert.Single(result.Diagnostics, diagnostic => diagnostic.Code == "FLETPG04");
        Assert.Equal("warning", warning.Severity);
        Assert.Equal("", result.Stderr);
    }

    [Fact]
    public void TheDefaultOutputCapIsSixtyFourKibibytes()
    {
        CodeRunResult result = Runner.Run(CodeRunRequest.Of("for (i in 0..20000) { print(\"0123456789\"); }\n"));
        Assert.True(result.StdoutTruncated);
        Assert.Equal(CodeRunLimits.DefaultOutputLimit, result.Stdout.Length);
    }

    [Fact]
    public void ReadsItsStandardInput()
    {
        CodeRunResult result = Runner.Run(CodeRunRequest.Of(
            "var a = readLine();\nvar b = readLine();\nvar c = readLine();\nprint(a, b, c == null);\n", "3\n4\n"));
        Assert.Equal("3 4 true\n", result.Stdout);
    }

    [Fact]
    public void ARunKeepsNeitherItsInputNorItsOutputOnceItIsOver()
    {
        // The next run sets both again, so no run sees the previous one's: what is checked is that the runner, which a
        // page keeps as long as it is open, holds neither a long input nor a long output alive between runs. That is
        // only seen inside the runner.
        CodeRunResult result = Runner.Run(new CodeRunRequest
        {
            Files = [new CodeRunFile("main.flet", "var line = readLine();\nfor (i in 0..1000) { print(line); }\n")],
            Stdin = new string('x', 1000) + "\nnever read\n",
            OutputLimit = CodeRunLimits.MaxOutputLimit,
        });
        Assert.True(result.IsSuccess, result.Stderr);
        Assert.True(result.Stdout.Length > 1000 * 1000, "the output is long");

        CapturedOutput output = Field<CapturedOutput>(Runner, "_output");
        Assert.Equal("", output.Text);
        Assert.False(output.Truncated);
        Assert.InRange(Field<StringBuilder>(output, "_buffer").Capacity, 0, CapturedOutput.KeptCapacity);
        Assert.Same(TextReader.Null, Field<TextReader>(Field<StandardInputModule>(Runner, "_input"), "_input"));
    }

    private static T Field<T>(object owner, string name) =>
        Assert.IsType<T>(owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(owner), exactMatch: false);

    [Fact]
    public void FilesImportEachOther()
    {
        CodeRunResult result = Runner.Run(Files(
            ("main.flet", "import util.{ twice };\nprint(twice(21));\n"),
            ("util.flet", "export fun twice(x: Int): Int { return x * 2; }\n")));
        Assert.True(result.IsSuccess, result.Stderr);
        Assert.Equal("42\n", result.Stdout);
    }

    [Fact]
    public void AnErrorInAnotherFileNamesThatFile()
    {
        CodeRunResult result = Runner.Run(Files(
            ("main.flet", "import util.{ twice };\nprint(twice(21));\n"),
            ("util.flet", "export fun twice(x: Int): Int {\n    return \"no\";\n}\n")));
        Assert.Equal(CodeRunExitCodes.CompileError, result.ExitCode);
        CodeRunDiagnostic error = result.Diagnostics.First(diagnostic => diagnostic.IsError);
        Assert.Equal("util.flet", error.File);
        Assert.Equal(2, error.Line);
        Assert.StartsWith("util.flet:2:", result.Stderr);
    }

    [Fact]
    public void APreviousExamplesFilesAreGone()
    {
        Assert.True(Runner.Run(Files(
            ("main.flet", "import util.{ twice };\nprint(twice(1));\n"),
            ("util.flet", "export fun twice(x: Int): Int { return x * 2; }\n"))).IsSuccess);
        CodeRunResult second = Runner.Run(CodeRunRequest.Of("import util.{ twice };\nprint(twice(1));\n"));
        Assert.Equal(CodeRunExitCodes.CompileError, second.ExitCode);
        Assert.False(File.Exists(Path.Combine(_workspace.Root, "util.flet")));
    }

    [Fact]
    public void TheClockIsVirtual()
    {
        CodeRunResult first = Runner.Run(CodeRunRequest.Of("print(now());\nvar i = 0;\nwhile (i < 20000) { i = i + 1; }\nprint(now());\n"));
        Assert.True(first.IsSuccess, first.Stderr);
        Assert.Equal("0\n0\n", first.Stdout);
    }

    [Fact]
    public void TheSameExampleGivesTheSameResult()
    {
        const string source = "var m = {\"b\": 2, \"a\": 1, \"c\": 3};\nprint(m);\nprint(0.1 + 0.2);\nprint(1.0 / 3.0);\nprint(2.5 / 100000000.0, 7 / 2);\n";
        CodeRunResult first = Runner.Run(CodeRunRequest.Of(source));
        CodeRunResult second = Runner.Run(CodeRunRequest.Of(source));
        Assert.True(first.IsSuccess, first.Stderr);
        Assert.Equal(first.Stdout, second.Stdout);
        Assert.Equal(first.Instructions, second.Instructions);
    }

    [Fact]
    public void ModulesThatReachOutsideAreNotThere()
    {
        foreach (string source in new[] { "include http;\nprint(1);\n", "import std.process.{ run };\nprint(1);\n" })
        {
            CodeRunResult result = Runner.Run(CodeRunRequest.Of(source));
            Assert.Equal(CodeRunExitCodes.CompileError, result.ExitCode);
        }
    }

    [Fact]
    public void ADeclaredCapabilityIsNotRunNorCompiled()
    {
        CodeRunResult result = Runner.Run(new CodeRunRequest
        {
            Files = [new CodeRunFile("main.flet", "print(\"never\");\n")],
            Capabilities = ["net", "fs"],
        });
        Assert.Equal(CodeRunExitCodes.NotRunnable, result.ExitCode);
        Assert.Equal(CodeRunReasons.NotRunnable, result.Reason);
        Assert.Equal("", result.Stdout);
        CodeRunDiagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal("FLETPG08", diagnostic.Code);
        Assert.Contains("net, fs", diagnostic.Message);
        Assert.False(File.Exists(Path.Combine(_workspace.Root, "never.flet")));
        Assert.Equal("", File.ReadAllText(Path.Combine(_workspace.Root, "main.flet")));
    }

    [Theory]
    [InlineData("../evil.flet")]
    [InlineData("..\\evil.flet")]
    [InlineData("sub/evil.flet")]
    [InlineData("/tmp/evil.flet")]
    [InlineData("C:evil.flet")]
    [InlineData("Evil.flet")]
    [InlineData("evil.txt")]
    [InlineData("evil.flet ")]
    [InlineData(".flet")]
    [InlineData("1evil.flet")]
    [InlineData("con.flet")]
    [InlineData("nul.flet")]
    [InlineData("com1.flet")]
    [InlineData("lpt9.flet")]
    [InlineData("évil.flet")]
    [InlineData("evil\u0000.flet")]
    public void AFileNameThatIsNotAModuleNameIsRefusedBeforeAnythingIsWritten(string name)
    {
        CodeRunResult result = Runner.Run(Files(("main.flet", "print(1);\n"), (name, "print(2);\n")));
        Assert.Equal(CodeRunExitCodes.InvalidExample, result.ExitCode);
        Assert.Equal(CodeRunReasons.Invalid, result.Reason);
        Assert.Equal("FLETPG07", Assert.Single(result.Diagnostics).Code);
        Assert.False(File.Exists(Path.Combine(_workspace.Parent, "evil.flet")));
        Assert.Equal(["main.flet", "project.pad"], Directory.GetFiles(_workspace.Root).Select(Path.GetFileName).Order().ToArray());
        Assert.Equal("", File.ReadAllText(Path.Combine(_workspace.Root, "main.flet")));
    }

    [Theory]
    [InlineData("com10.flet")]
    [InlineData("console.flet")]
    [InlineData("_private.flet")]
    [InlineData("a1_b2.flet")]
    public void ModuleNamesNearDeviceNamesAreFine(string name) => Assert.True(CodeRunValidation.IsValidFileName(name));

    [Fact]
    public void AFileNameHasAtMostSixtyFourCharactersBeforeItsExtension()
    {
        string longest = new string('a', 64) + ".flet";
        string tooLong = new string('a', 65) + ".flet";
        Assert.True(CodeRunValidation.IsValidFileName(longest));
        Assert.False(CodeRunValidation.IsValidFileName(tooLong));

        Assert.True(Runner.Run(Files(("main.flet", "print(1);\n"), (longest, ""))).IsSuccess);
        CodeRunResult refused = Runner.Run(Files(("main.flet", "print(1);\n"), (tooLong, "")));
        Assert.Equal(CodeRunExitCodes.InvalidExample, refused.ExitCode);
        Assert.False(File.Exists(Path.Combine(_workspace.Root, tooLong)));
    }

    [Fact]
    public void MalformedRequestsAreRefused()
    {
        string big = new('a', CodeRunLimits.MaxFileChars + 1);
        CodeRunRequest[] requests =
        [
            new() { Files = [] },
            Files(("util.flet", "print(1);")),
            Files(("main.flet", "print(1);"), ("main.flet", "print(2);")),
            new() { Files = [.. Enumerable.Range(0, CodeRunLimits.MaxFiles).Select(index => new CodeRunFile($"f{index}.flet", "")).Append(new CodeRunFile("main.flet", ""))] },
            Files(("main.flet", big)),
            new() { Files = [.. Enumerable.Range(0, 5).Select(index => new CodeRunFile(index == 0 ? "main.flet" : $"f{index}.flet", new string('a', CodeRunLimits.MaxFileChars)))] },
            new() { Files = [new CodeRunFile("main.flet", "")], Stdin = new string('a', CodeRunLimits.MaxStdinChars + 1) },
            new() { Files = [new CodeRunFile("main.flet", "")], InstructionBudget = CodeRunLimits.MaxInstructionBudget + 1 },
            new() { Files = [new CodeRunFile("main.flet", "")], OutputLimit = CodeRunLimits.MaxOutputLimit + 1 },
            new() { Files = [new CodeRunFile("main.flet", "")], Capabilities = ["teleport"] },
            new() { Files = [new CodeRunFile("main.flet", "")], Capabilities = [.. Enumerable.Repeat("fs", CodeRunLimits.MaxCapabilities + 1)] },
            new() { Files = [new CodeRunFile("main.flet", null!)] },
            new() { Files = [null!] },
            new() { Files = [new CodeRunFile("main.flet", "")], Capabilities = null! },
        ];
        foreach (CodeRunRequest request in requests)
        {
            CodeRunResult result = Runner.Run(request);
            Assert.Equal(CodeRunExitCodes.InvalidExample, result.ExitCode);
            Assert.Equal("FLETPG07", Assert.Single(result.Diagnostics).Code);
            Assert.EndsWith("\n", result.Stderr);
        }
    }

    [Fact]
    public void LimitsAtTheirBoundAreAccepted()
    {
        CodeRunRequest request = new()
        {
            Files = [.. Enumerable.Range(0, CodeRunLimits.MaxFiles).Select(index => new CodeRunFile(index == 0 ? "main.flet" : $"f{index}.flet", "// x\n"))],
            Stdin = new string('a', CodeRunLimits.MaxStdinChars),
            InstructionBudget = CodeRunLimits.MaxInstructionBudget,
            OutputLimit = CodeRunLimits.MaxOutputLimit,
            Capabilities = [],
        };
        Assert.Null(CodeRunValidation.Problem(request));
        Assert.Null(CodeRunValidation.Problem(new CodeRunRequest
        {
            Files = [new CodeRunFile("main.flet", new string(' ', CodeRunLimits.MaxFileChars))],
        }));
        Assert.Null(CodeRunValidation.Problem(new CodeRunRequest
        {
            Files = [.. Enumerable.Range(0, 4).Select(index => new CodeRunFile(index == 0 ? "main.flet" : $"f{index}.flet", new string(' ', CodeRunLimits.MaxFileChars)))],
        }));
    }

    [Fact]
    public void TheWorkspacesOwnManifestStopsTheSearch()
    {
        // A project above the workspace that would refuse everything: it is never read.
        File.WriteAllText(Path.Combine(_workspace.Parent, "project.pad"), "this is not a manifest {{{\n");
        CodeRunResult result = Runner.Run(CodeRunRequest.Of("print(\"inside\");\n"));
        Assert.True(result.IsSuccess, result.Stderr);
        Assert.Equal("inside\n", result.Stdout);
    }

    [Fact]
    public void ValuesAreTracedOnRequest()
    {
        CodeRunResult result = Runner.Run(new CodeRunRequest
        {
            Files = [new CodeRunFile("main.flet", "var total = 0;\nfor (i in 0..3) { total = total + i; }\nprint(total);\n")],
            TraceValues = true,
        });
        Assert.True(result.IsSuccess, result.Stderr);
        Assert.NotNull(result.Values);
        Assert.Contains(result.Values!, value => value.Line == 2 && value.Count >= 3);
    }

    [Fact]
    public void CompileOnlyReportsWithoutRunning()
    {
        CodeRunResult good = Runner.Compile(CodeRunRequest.Of("print(\"x\");\n"));
        Assert.Equal(CodeRunExitCodes.Success, good.ExitCode);
        Assert.Equal("", good.Stdout);
        CodeRunResult bad = Runner.Compile(CodeRunRequest.Of("print(;\n"));
        Assert.Equal(CodeRunExitCodes.CompileError, bad.ExitCode);
        Assert.NotEmpty(bad.Stderr);
        CodeRunResult declared = Runner.Compile(new CodeRunRequest { Files = [new CodeRunFile("main.flet", "print(1);\n")], Capabilities = ["fs"] });
        Assert.Equal(CodeRunExitCodes.NotRunnable, declared.ExitCode);
    }

    [Fact]
    public void ATooDeepProgramFailsAsARuntimeErrorNotAsTheHost()
    {
        CodeRunResult result = Runner.Run(CodeRunRequest.Of("fun down(n: Int): Int { return down(n + 1); }\nprint(down(0));\n"));
        Assert.Equal(CodeRunExitCodes.RuntimeError, result.ExitCode);
    }
}

public sealed class CapturedOutputTests
{
    [Fact]
    public void SingleCharactersPastTheCapAreDroppedAndSaySo()
    {
        // print() writes the space between its arguments one character at a time (Write(char)).
        CapturedOutput output = new();
        output.Reset(3);
        foreach (char character in "abcdef")
            output.Write(character);
        Assert.Equal("abc", output.Text);
        Assert.True(output.Truncated);

        output.Reset(3);
        foreach (char character in "abc")
            output.Write(character);
        Assert.Equal("abc", output.Text);
        Assert.False(output.Truncated);
    }

    [Fact]
    public void ALineEndsWithALineFeedWhateverThePlatform()
    {
        // TextWriter ends a line with Environment.NewLine unless told otherwise: "\r\n" on Windows.
        CapturedOutput output = new();
        output.Reset(100);
        output.WriteLine("a");
        output.WriteLine();
        output.Write('b');
        output.WriteLine(1);
        Assert.Equal("a\n\nb1\n", output.Text);
        Assert.Equal("\n", output.NewLine);
    }
}
