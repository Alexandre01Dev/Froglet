using System.Text.Json;
using Froglet.CodeRun;
using Froglet.Hosting;
using Froglet.Packages;

namespace Froglet.Playground.Wasm;

/// <summary>
/// The browser's side of <see cref="CodeRunner"/>: the same compile and run as <c>frog examples check</c> and
/// <c>frog publish</c>, answered in JSON (<see cref="CodeRunJson"/>).
/// </summary>
/// <remarks>
/// <para>
/// The answer is a JSON string rather than a JS object because the JS interop marshals strings and numbers, not object
/// graphs, and one string crossing the boundary costs less than a dozen calls.
/// </para>
/// <para>
/// Exit codes are <see cref="CodeRunExitCodes"/>: 0 success, 1 compile error, 2 runtime error (the instruction budget
/// included: it is FLET5001), 65 a malformed example, 69 a capability the page does not give, 70 when the runner
/// itself failed. The JS side adds 124 when it had to stop a run on the clock and 130 when it was stopped.
/// </para>
/// </remarks>
internal static class PlaygroundRunner
{
    /// <summary>The playground's own default budget; pages pass theirs (<see cref="CodeRunLimits.DefaultInstructionBudget"/>).</summary>
    public const long DefaultInstructionBudget = CodeRunLimits.DefaultInstructionBudget;

    /// <summary>The playground's output cap, in UTF-16 code units (1 MiB of ASCII); runnable examples keep 64 KiB.</summary>
    public const int DefaultOutputLimit = CodeRunLimits.MaxOutputLimit;

    /// <summary>
    /// Where the example's project lives in .NET's in-memory file system: a language server sees the document as
    /// <c>file:///frogpkg/example/main.flet</c>.
    /// </summary>
    internal const string WorkspaceRoot = "/frogpkg/example";

    private static CodeRunner? _runner;

    /// <summary>The workspace: plain until <see cref="LoadPackages"/> gives it packages.</summary>
    private static CodeRunner Runner => _runner ??= new CodeRunner(WorkspaceRoot);

    private static readonly StandardInputModule LanguageServerInput = new();

    /// <summary>The language server's host gets what a run offers beyond the standard library.</summary>
    internal static FletHostBuilder ConfigureHost(FletHostBuilder builder) => CodeRunner.ConfigureHost(builder, LanguageServerInput);

    /// <summary>
    /// Loads a runnable example's packages (FrogRunnableWorkspace): each archive checked against the integrity the
    /// registry published, unpacked into the in-memory file system, so <c>import json</c> resolves as for an installed
    /// package. JSON in: <c>[{ name, version, integrity, archive (base64) }]</c>; JSON out: <c>{ ok, entry, packages }</c>
    /// or <c>{ ok: false, error }</c>. A refusal leaves the playground without packages.
    /// </summary>
    public static string LoadPackages(string json)
    {
        _runner = null;
        try
        {
            List<FrogRunnablePackage> packages = [];
            using (JsonDocument document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 8 }))
            {
                foreach (JsonElement item in document.RootElement.EnumerateArray())
                {
                    packages.Add(new FrogRunnablePackage(
                        item.GetProperty("name").GetString() ?? "",
                        item.GetProperty("version").GetString() ?? "",
                        item.GetProperty("integrity").GetString() ?? "",
                        Convert.FromBase64String(item.GetProperty("archive").GetString() ?? "")));
                }
            }
            CodeRunner runner = new(WorkspaceRoot, packages);
            _runner = runner;
            // The language server learns what the packages declare (their own functions, with signature and doc).
            Lsp.WebLanguageServer.Instance.Packages = Lsp.PackageSymbols.Build(packages.Select(package =>
                (package.Name, package.Version, Froglet.ProjectSystem.FletPackageLayout.PackageDirectory(runner.Root, package.Name))));
            return CodeRunJson.Write(writer =>
            {
                writer.WriteBoolean("ok", true);
                writer.WriteString("entry", runner.EntryPath);
                writer.WriteStartArray("packages");
                foreach (string package in runner.Packages)
                    writer.WriteStringValue(package);
                writer.WriteEndArray();
            });
        }
        catch (Exception exception) when (exception is FrogPackageException or JsonException or FormatException or KeyNotFoundException or InvalidOperationException)
        {
            return CodeRunJson.Write(writer =>
            {
                writer.WriteBoolean("ok", false);
                writer.WriteString("error", exception.Message);
            });
        }
    }

    /// <summary>Compiles without running; the answer carries the diagnostics.</summary>
    public static string Compile(string source) => CodeRunJson.WriteResult(Runner.Compile(CodeRunRequest.Of(source)));

    /// <summary>
    /// Compiles then runs one file, under an instruction budget and an output cap; with <paramref name="traceValues"/>,
    /// the answer also carries <c>values</c>, what each line of the entry file assigned or computed.
    /// </summary>
    public static string Run(string source, string? stdin, long instructionBudget, int outputLimit, bool traceValues = false) =>
        CodeRunJson.WriteResult(Runner.Run(new CodeRunRequest
        {
            Files = [new CodeRunFile(CodeRunLimits.EntryFileName, source)],
            Stdin = stdin,
            InstructionBudget = Math.Min(instructionBudget, CodeRunLimits.MaxInstructionBudget),
            OutputLimit = outputLimit > 0 ? Math.Min(outputLimit, CodeRunLimits.MaxOutputLimit) : DefaultOutputLimit,
            TraceValues = traceValues,
        }));

    /// <summary>
    /// Runs a whole request (<c>froglet-embed/2</c>: several files, input, capabilities, budget), JSON in and out; see
    /// <see cref="CodeRunJson.ReadRequest"/>.
    /// </summary>
    public static string RunRequest(string json)
    {
        CodeRunRequest? request = CodeRunJson.ReadRequest(json, out string? error);
        if (request is null)
        {
            CodeRunDiagnostic diagnostic = new("FLETPG07", error ?? "The request is not valid.", "error", "host",
                CodeRunLimits.EntryFileName, 1, 1, 1, 1, 0, 0);
            return CodeRunJson.WriteResult(new CodeRunResult
            {
                ExitCode = CodeRunExitCodes.InvalidExample,
                Reason = CodeRunReasons.Invalid,
                Stderr = diagnostic.Message + "\n",
                Diagnostics = [diagnostic],
            });
        }
        return CodeRunJson.WriteResult(Runner.Run(request));
    }

    /// <summary>Writes one JSON object through <paramref name="body"/> and returns it as text.</summary>
    internal static string Write(Action<Utf8JsonWriter> body) => CodeRunJson.Write(body);
}
