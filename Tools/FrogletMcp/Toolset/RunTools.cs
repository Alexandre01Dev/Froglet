using System.Text.Json.Nodes;
using Froglet.Diagnostics;
using Froglet.LanguageServer.Mcp.Engine;
using Froglet.LanguageServer.Mcp.Protocol;
using Froglet.ProjectSystem;
using Froglet.Runtime;
using Froglet.Text;

namespace Froglet.LanguageServer.Mcp.Toolset;

internal sealed partial class FrogletToolset
{
    /// <summary>A snippet's default budget: plenty for an example, a runaway loop stops in well under a second.</summary>
    private const long DefaultSnippetBudget = 10_000_000;

    private const int SnippetOutputLimit = 64 * 1024;
    private const int TestOutputLimit = 16 * 1024;

    private static JsonObject DescribeError(FletRuntimeError error, string? displayFile = null)
    {
        JsonObject json = new()
        {
            ["code"] = error.Code,
            ["message"] = error.Message,
        };
        if (!string.IsNullOrEmpty(error.FilePath))
        {
            json["file"] = displayFile ?? error.FilePath;
            json["line"] = error.Position.Line;
            json["column"] = error.Position.Column;
        }
        return json;
    }

    // ───────────────────────────── frog_test ─────────────────────────────

    private McpToolDefinition TestTool() => new(
        "frog_test",
        "Run Froglet tests",
        "Runs a project's tests on the VM, as frog test does: every *_test.flet file under 'path'; in each, every " +
        "top-level function named test, testSomething or test_something without parameters is a test, run on a " +
        "fresh VM after the file's top-level code. A test fails when it raises an error (throw). A test file " +
        "that declares no test function is one test: its top-level code. Returns each test with its output and " +
        "error, and the diagnostics of files that do not compile. Each test has an instruction budget; " +
        (allowNativeLibraries
            ? "native (extern) libraries are allowed, as the server was started with --allow-native."
            : "native (extern) libraries are refused (a test that declares one does not compile: FLET1850) unless " +
              "the server is started with --allow-native."),
        McpSchema.Object(new JsonObject
        {
            ["path"] = McpSchema.String("A project folder or one test file. Default: the server's folder."),
            ["filter"] = McpSchema.String("Only run tests whose name contains this text (case-insensitive)."),
            ["maxInstructions"] = McpSchema.Integer(
                "Instruction budget of each test (default 1000000000, at most 10000000000).", 1, ProjectTests.MaxInstructionBudget),
        }),
        McpSchema.Result(new JsonObject
        {
            ["ok"] = McpSchema.Typed("boolean", "True when every test passed and every test file compiled."),
            ["summary"] = McpSchema.Typed("string"),
            ["passed"] = McpSchema.Typed("integer"),
            ["failed"] = McpSchema.Typed("integer"),
            ["files"] = McpSchema.Typed("integer"),
            ["tests"] = McpSchema.Array(McpSchema.Result(new JsonObject
            {
                ["file"] = McpSchema.Typed("string"),
                ["name"] = McpSchema.Typed("string", "The function, or the file name for a file-level test."),
                ["passed"] = McpSchema.Typed("boolean"),
                ["durationMs"] = McpSchema.Typed("number"),
                ["output"] = McpSchema.Typed("string"),
                ["error"] = RuntimeErrorSchema(),
            }, "file", "name", "passed", "durationMs")),
            ["compileErrors"] = McpSchema.Array(McpSchema.Result(new JsonObject
            {
                ["file"] = McpSchema.Typed("string"),
                ["diagnostics"] = McpSchema.Array(DiagnosticSchema()),
            }, "file", "diagnostics")),
            ["skipped"] = McpSchema.Array(McpSchema.Result(new JsonObject
            {
                ["file"] = McpSchema.Typed("string"),
                ["name"] = McpSchema.Typed("string"),
                ["reason"] = McpSchema.Typed("string"),
            }, "file", "name", "reason")),
        }, "ok", "summary", "passed", "failed", "files", "tests", "compileErrors", "skipped"),
        // On the VM with the standard library alone, a test can compute and print, nothing else: read-only. Native
        // libraries can do anything, so with them the tool says so.
        new McpToolAnnotations(ReadOnly: !allowNativeLibraries, Idempotent: !allowNativeLibraries, OpenWorld: allowNativeLibraries),
        Test);

    private async Task<JsonObject> Test(McpToolCall call)
    {
        McpArguments arguments = call.Arguments;
        string target = workspace.Resolve(arguments.String("path") ?? ".");
        string? filter = arguments.String("filter");
        long budget = arguments.Integer("maxInstructions") ?? ProjectTests.DefaultInstructionBudget;

        IReadOnlyList<string> files;
        if (File.Exists(target))
            files = [workspace.ResolveSourceFile(target)];
        else if (Directory.Exists(target))
            files = workspace.SourceFiles(target, FileLimit).Where(FletTestConventions.IsTestFile).ToArray();
        else
            throw new McpToolException($"'{target}' is neither a file nor a folder.");

        JsonArray tests = [];
        JsonArray compileErrors = [];
        JsonArray skipped = [];
        int passed = 0;
        int failed = 0;

        for (int index = 0; index < files.Count; index++)
        {
            call.CancellationToken.ThrowIfCancellationRequested();
            string file = files[index];
            await call.ReportProgressAsync(index, files.Count, Path.GetFileName(file));
            TestFileOutcome outcome = await Task.Run(
                () => ProjectTests.RunFile(file, filter, budget, TestOutputLimit, allowNativeLibraries, call.CancellationToken),
                call.CancellationToken);

            if (!outcome.Compiled)
            {
                Locations locations = new(workspace);
                compileErrors.Add(new JsonObject
                {
                    ["file"] = file,
                    ["diagnostics"] = new JsonArray(outcome.Diagnostics
                        .Where(diagnostic => diagnostic.Severity == FletDiagnosticSeverity.Error)
                        .Take(DefaultDiagnosticLimit)
                        .Select(diagnostic => (JsonNode)locations.Describe(new PlacedDiagnostic(PathOf(diagnostic, file), diagnostic)))
                        .ToArray()),
                });
                continue;
            }

            foreach (string name in outcome.Skipped)
            {
                skipped.Add(new JsonObject
                {
                    ["file"] = file,
                    ["name"] = name,
                    ["reason"] = "A test function takes no parameter.",
                });
            }

            foreach (TestCaseOutcome test in outcome.Cases)
            {
                JsonObject json = new()
                {
                    ["file"] = file,
                    ["name"] = test.Name ?? Path.GetFileName(file),
                    ["passed"] = test.Run.Succeeded,
                    ["durationMs"] = Math.Round(test.Run.Elapsed.TotalMilliseconds, 2),
                };
                if (test.Run.Output.Length > 0)
                    json["output"] = test.Run.Output + (test.Run.OutputTruncated ? "\n[output truncated]" : "");
                if (test.Run.Error is { } error)
                    json["error"] = DescribeError(error);
                tests.Add(json);
                if (test.Run.Succeeded)
                    passed++;
                else
                    failed++;
            }
        }
        if (files.Count > 0)
            await call.ReportProgressAsync(files.Count, files.Count, "done");

        string summary = files.Count == 0
            ? $"No test file (*_test.flet) under {target}."
            : $"{Plural(passed, "test", "tests")} passed, {failed} failed" +
              (compileErrors.Count > 0 ? $", {Plural(compileErrors.Count, "file does", "files do")} not compile" : "") +
              $" ({Plural(files.Count, "test file", "test files")}).";

        return new JsonObject
        {
            ["ok"] = failed == 0 && compileErrors.Count == 0,
            ["summary"] = summary,
            ["passed"] = passed,
            ["failed"] = failed,
            ["files"] = files.Count,
            ["tests"] = tests,
            ["compileErrors"] = compileErrors,
            ["skipped"] = skipped,
        };
    }

    private static string PathOf(Diagnostic diagnostic, string fallback) =>
        string.IsNullOrEmpty(diagnostic.FilePath) || diagnostic.FilePath is ['<', .., '>'] ||
        diagnostic.FilePath.EndsWith(".fletproj", StringComparison.OrdinalIgnoreCase)
            ? fallback
            : Path.GetFullPath(diagnostic.FilePath);

    // ───────────────────────────── frog_verify_snippet ─────────────────────────────

    private McpToolDefinition VerifySnippetTool() => new(
        "frog_verify_snippet",
        "Compile and run a Froglet snippet",
        "Compiles a complete Froglet program and runs it on the VM, returning what it printed, its result and " +
        "its error. Use it to try an idea or confirm how the language behaves before writing project code. The " +
        "snippet is a file of its own outside any project (the standard library is available; project imports " +
        "and native libraries are not), runs with no file system or network access, and stops after " +
        "'maxInstructions' instructions (default 10000000). Compile errors come back as diagnostics on " +
        "'<snippet>'. " + PositionNote,
        McpSchema.Object(new JsonObject
        {
            ["source"] = McpSchema.String("The program: top-level statements and declarations, as in a .flet file."),
            ["maxInstructions"] = McpSchema.Integer("Instruction budget (default 10000000).", 1, 1_000_000_000),
            ["entry"] = McpSchema.String("A function without parameters to call after the top-level code; its result is returned."),
        }, "source"),
        McpSchema.Result(new JsonObject
        {
            ["ok"] = McpSchema.Typed("boolean", "True when it compiled and ran without error."),
            ["summary"] = McpSchema.Typed("string"),
            ["compiled"] = McpSchema.Typed("boolean"),
            ["diagnostics"] = McpSchema.Array(DiagnosticSchema()),
            ["ran"] = McpSchema.Typed("boolean"),
            ["output"] = McpSchema.Typed("string", "Everything the program printed."),
            ["outputTruncated"] = McpSchema.Typed("boolean"),
            ["result"] = McpSchema.Typed("string", "The value 'entry' returned, displayed."),
            ["error"] = RuntimeErrorSchema(),
            ["budgetExceeded"] = McpSchema.Typed("boolean"),
            ["instructionsExecuted"] = McpSchema.Typed("integer"),
            ["instructionBudget"] = McpSchema.Typed("integer"),
            ["durationMs"] = McpSchema.Typed("number"),
        }, "ok", "summary", "compiled", "diagnostics", "ran", "output", "budgetExceeded", "instructionBudget"),
        new McpToolAnnotations(ReadOnly: true, Idempotent: true),
        VerifySnippet);

    private async Task<JsonObject> VerifySnippet(McpToolCall call)
    {
        McpArguments arguments = call.Arguments;
        string source = arguments.String("source") ?? "";
        long budget = arguments.Integer("maxInstructions") ?? DefaultSnippetBudget;
        string? entry = arguments.String("entry");

        SnippetOutcome outcome = await Task.Run(
            () => ProgramRunner.RunSnippet(source, budget, entry, SnippetOutputLimit), call.CancellationToken);

        Locations locations = new(workspace);
        locations.Remember(outcome.SnippetPath, SourceText.From(source, outcome.SnippetPath));
        JsonArray diagnostics = new(outcome.Diagnostics
            .Take(DefaultDiagnosticLimit)
            .Select(diagnostic =>
            {
                JsonObject json = locations.Describe(new PlacedDiagnostic(outcome.SnippetPath, diagnostic));
                json["file"] = ProgramRunner.SnippetName;
                return (JsonNode)json;
            })
            .ToArray());

        bool compiled = outcome.Run is not null;
        JsonObject result = new()
        {
            ["ok"] = outcome.Run?.Succeeded ?? false,
            ["compiled"] = compiled,
            ["diagnostics"] = diagnostics,
            ["ran"] = compiled,
            ["output"] = outcome.Run?.Output ?? "",
            ["outputTruncated"] = outcome.Run?.OutputTruncated ?? false,
            ["budgetExceeded"] = outcome.Run?.BudgetExceeded ?? false,
            ["instructionBudget"] = budget,
        };
        if (outcome.Run is { } run)
        {
            result["instructionsExecuted"] = run.InstructionsExecuted;
            result["durationMs"] = Math.Round(run.Elapsed.TotalMilliseconds, 2);
            if (run.Result is not null)
                result["result"] = run.Result;
            if (run.Error is { } error)
                result["error"] = DescribeError(error, ProgramRunner.SnippetName);
        }

        int errors = outcome.Diagnostics.Count(diagnostic => diagnostic.Severity == FletDiagnosticSeverity.Error);
        result["summary"] = outcome.Run switch
        {
            null => $"Does not compile: {Plural(errors, "error", "errors")}.",
            { BudgetExceeded: true } => $"Stopped: the budget of {budget} instructions ran out (an endless loop?).",
            { Error: { } failure } => $"Compiled, then failed at run time with {failure.Code}: {failure.Message}",
            { Result: { } value } => $"Ran: {entry} returned {value}.",
            _ => "Compiled and ran without error.",
        };
        return result;
    }
}
